package main

import (
	"archive/zip"
	"bytes"
	"crypto/rand"
	"encoding/binary"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"hash/fnv"
	"io"
	"os"
	"path/filepath"
	"time"
)

const (
	diagnosticVersion  = "0.1.10"
	diagnosticProtocol = "1"
	requestFile        = "CrashDiagnostics.Request.txt"
	monoAllocationFile = "CrashDiagnostics.Allocations.bin"
)

type managedSource struct {
	file, entry string
	max         int64
	header      func(string) []byte
}

var managedSources = []managedSource{
	{"CrashDiagnostics.Memory.csv", "windows/Speicher-Mono-Unity.csv", mib,
		func(id string) []byte { return []byte(",run=" + id + ",utc,") }},
	{"CrashDiagnostics.Events.log", "windows/Mono-Ereignisse.log", mib / 4,
		func(id string) []byte {
			return []byte("run=" + id + ",protocol=" + diagnosticProtocol + ",dll=" + diagnosticVersion)
		}},
	{monoAllocationFile, "windows/Mono-Allokationen.bin", 6 * mib,
		func(id string) []byte { return []byte("CDMONO1," + id + "\n") }},
}

func writeDiagnosticRequest(bepinex, id string, started time.Time) error {
	return writeAtomic(filepath.Join(bepinex, requestFile), []byte(
		diagnosticProtocol+","+id+","+started.Format(time.RFC3339Nano)+"\n"))
}

func newRunID() (string, error) {
	var id [16]byte
	if _, err := rand.Read(id[:]); err != nil {
		return "", err
	}
	return hex.EncodeToString(id[:]), nil
}

func writeAtomic(path string, data []byte) error {
	return copyAtomic(path, bytes.NewReader(data), int64(len(data)))
}

func copyAtomic(path string, from io.Reader, size int64) error {
	tmp, err := os.CreateTemp(filepath.Dir(path), ".status-*")
	if err != nil {
		return err
	}
	defer os.Remove(tmp.Name())
	_, copyErr := io.CopyN(tmp, from, size)
	closeErr := tmp.Close()
	if err := errors.Join(copyErr, closeErr); err != nil {
		return err
	}
	return os.Rename(tmp.Name(), path)
}

// Each run owns its checkpoint files. A source from another game start cannot
// overwrite a valid checkpoint, even if a newer game recreates the source.
func checkpointManaged(dir, bepinex, id string) []string {
	var notes []string
	for _, source := range managedSources {
		if err := checkpointManagedFile(dir, bepinex, id, source); err != nil {
			notes = append(notes, source.entry+": "+err.Error())
		}
	}
	return notes
}

func checkpointManagedFile(dir, bepinex, id string, source managedSource) error {
	path := filepath.Join(bepinex, source.file)
	old := filepath.Join(dir, source.file)
	info, err := os.Lstat(path)
	if errors.Is(err, os.ErrNotExist) {
		return errors.New("noch keine Quelldatei")
	}
	if err != nil || !info.Mode().IsRegular() || info.Size() > source.max {
		return errors.New("Quelldatei nicht lesbar oder ausserhalb des Limits")
	}
	if previous, err := os.Lstat(old); err == nil && previous.Mode().IsRegular() &&
		previous.Size() == info.Size() && previous.ModTime().Equal(info.ModTime()) {
		return nil
	}
	file, err := os.Open(path)
	if err != nil {
		return err
	}
	defer file.Close()
	var header [512]byte
	n, err := file.ReadAt(header[:min(int64(len(header)), info.Size())], 0)
	if err != nil && err != io.EOF {
		return err
	}
	firstLine := header[:n]
	end := bytes.IndexByte(firstLine, '\n')
	if end < 0 {
		return errors.New("noch keine vollstaendige Startkennung")
	}
	firstLine = firstLine[:end+1]
	expected := source.header(id)
	if (source.file == "CrashDiagnostics.Memory.csv" && !bytes.Contains(firstLine, expected)) ||
		(source.file != "CrashDiagnostics.Memory.csv" && !bytes.HasPrefix(firstLine, expected)) {
		return errors.New("Startkennung und DLL stimmen nicht mit der Aufnahme ueberein")
	}
	// Copy the header we verified, not a potentially overwritten header from
	// another start. Reject a replacement detected before publication.
	var suffix [512]byte
	input := io.MultiReader(bytes.NewReader(header[:n]), io.NewSectionReader(file, int64(n), info.Size()-int64(n)))
	pending := old + ".pending"
	defer os.Remove(pending)
	if err := copyAtomic(pending, input, info.Size()); err != nil {
		return err
	}
	latest, err := os.Lstat(path)
	if err != nil || !os.SameFile(info, latest) {
		return errors.New("Quelldatei wurde waehrend der Aufnahme ersetzt")
	}
	read, err := file.ReadAt(suffix[:len(firstLine)], 0)
	if err != nil || read != len(firstLine) || !bytes.Equal(firstLine, suffix[:read]) {
		return errors.New("Quelldatei gehoert inzwischen zu einem anderen Start")
	}
	if err := os.Chtimes(pending, info.ModTime(), info.ModTime()); err != nil {
		return err
	}
	return os.Rename(pending, old)
}

func zipManaged(archive *zip.Writer, dir string, run observation) error {
	type sourceStatus struct {
		Entry  string
		Status string
	}
	var result []sourceStatus
	for _, source := range managedSources {
		status := "fehlt: keine passende Aufzeichnung gesichert"
		path := filepath.Join(dir, source.file)
		info, err := os.Lstat(path)
		if err == nil && info.Mode().IsRegular() && info.Size() <= source.max {
			if err := zipCoreFile(archive, path, source.entry, info.Size()); err != nil {
				return err
			}
			status = "enthalten"
			if source.file == monoAllocationFile {
				status = monoAllocationStatus(path, run.RunID, info.Size())
			}
		}
		result = append(result, sourceStatus{source.entry, status})
	}
	entry, err := archive.Create("Diagnose-Status.json")
	if err != nil {
		return err
	}
	return json.NewEncoder(entry).Encode(struct {
		Launcher, Protocol, RunID, ProcessState string
		DLLConfirmed                            bool
		Managed                                 []sourceStatus
		Notes                                   []string
	}{diagnosticVersion, diagnosticProtocol, run.RunID, run.State,
		result[0].Status == "enthalten" && result[1].Status == "enthalten", result, run.Notes})
}

// Match the native v1 journal layout and the offline reader. Retain the raw
// evidence even when initialization was interrupted before the first commit.
func monoAllocationStatus(path, run string, size int64) string {
	const fileBytes = 4096 + 4*(1536*768) + 4096*64
	const identitySize, headerSize = 64, 256
	const incomplete = "enthalten, unvollstaendig: "
	if size != fileBytes {
		return incomplete + "falsche Groesse des nativen Journals"
	}
	file, err := os.Open(path)
	if err != nil {
		return incomplete + "natives Journal nicht lesbar"
	}
	defer file.Close()

	var data [identitySize + 2*headerSize]byte
	if _, err := io.ReadFull(file, data[:]); err != nil {
		return incomplete + "Header des nativen Journals nicht lesbar"
	}
	identity := "CDMONO1," + run + "\n"
	if len(identity) != 41 || string(data[:41]) != identity ||
		bytes.Count(data[41:identitySize], []byte{0}) != identitySize-41 {
		return incomplete + "falsche Kennung des nativen Journals"
	}
	var sequence, writerError uint64
	for offset := identitySize; offset < len(data); offset += headerSize {
		header := data[offset : offset+headerSize]
		current := binary.LittleEndian.Uint64(header[8:16])
		if current <= sequence || binary.LittleEndian.Uint32(header[16:20]) != fileBytes ||
			binary.LittleEndian.Uint32(header[20:24]) == 0 {
			continue
		}
		hash := fnv.New64a()
		_, _ = hash.Write(header[8:])
		if hash.Sum64() == binary.LittleEndian.Uint64(header[:8]) {
			sequence = current
			writerError = binary.LittleEndian.Uint64(header[80:88])
		}
	}
	if sequence == 0 {
		return incomplete + "kein bestaetigter Header des nativen Schreibers"
	}
	if writerError != 0 {
		return fmt.Sprintf("%sFehlercode %d des nativen Schreibers", incomplete, writerError)
	}
	return "enthalten"
}

func zipCoreFile(archive *zip.Writer, path, name string, size int64) error {
	file, err := os.Open(path)
	if err != nil {
		return err
	}
	defer file.Close()
	entry, err := archive.Create(name)
	if err != nil {
		return err
	}
	if _, err := io.CopyN(entry, file, size); err != nil {
		return fmt.Errorf("%s: %w", name, err)
	}
	return nil
}
