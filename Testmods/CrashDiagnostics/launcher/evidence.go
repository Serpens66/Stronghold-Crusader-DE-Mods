package main

import (
	"archive/zip"
	"bytes"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"io/fs"
	"os"
	"path/filepath"
	"slices"
	"strconv"
	"strings"
	"time"
)

const appID = "3024040"
const gameExe = "Stronghold Crusader Definitive Edition.exe"
const mib = 1024 * 1024
const finalArchiveLimit = 48 * mib

type process struct {
	PID     int
	Start   string
	State   string
	GameDir string
}

type observation struct {
	SchemaVersion      int
	RunID              string
	StartedUTC         time.Time
	ObservedUTC        time.Time
	State              string
	PID                int
	ProcessStartTicks  string
	BootID             string
	Scope              string
	GameDir            string
	ControlGroup       string
	WindowsPID         int
	ProtonLog          string
	Role               string
	ManagedShutdown    bool
	LatestDiagnostic   string
	LogEvidenceOmitted int
	Session            string
	Notes              []string
}

func existsRegular(path string) bool {
	info, err := os.Lstat(path)
	return err == nil && info.Mode().IsRegular()
}

func kernelPIDPattern(pid int) string {
	id := strconv.Itoa(pid)
	return "Killed process " + id + " \\(|(^|[[:space:],])pid=" + id + "([[:space:],]|$)|\\[" + id + "\\]: (segfault|trap)"
}

func processStat(data string) (state, start string, ok bool) {
	end := strings.LastIndex(data, ") ")
	if end < 0 {
		return "", "", false
	}
	fields := strings.Fields(data[end+2:])
	if len(fields) < 20 {
		return "", "", false
	}
	if _, err := strconv.ParseUint(fields[19], 10, 64); err != nil {
		return "", "", false
	}
	return fields[0], fields[19], true
}

func processEnded(initialStart, observedStart, state string, gone bool) bool {
	return gone || (observedStart != "" && (observedStart != initialStart || state == "Z" || state == "X"))
}

func vdfValues(data, key string) []string {
	var values []string
	for _, line := range strings.Split(data, "\n") {
		line = strings.TrimSpace(line)
		prefix := "\"" + key + "\""
		if !strings.HasPrefix(line, prefix) {
			continue
		}
		value := strings.TrimSpace(strings.TrimPrefix(line, prefix))
		if decoded, err := strconv.Unquote(value); err == nil {
			values = append(values, decoded)
		}
	}
	return values
}

type sessionInfo struct {
	SchemaVersion     int
	ProcessSessionID  string
	ProcessID         int
	ProcessStartedUTC time.Time
}

func findSession(root string, since, until time.Time) (string, int) {
	entries, _ := os.ReadDir(root)
	var path string
	var pid int
	for _, entry := range entries {
		if !entry.IsDir() {
			continue
		}
		dir := filepath.Join(root, entry.Name())
		data, err := readSmall(filepath.Join(dir, "session.json"), 512*1024)
		if err != nil {
			continue
		}
		var s sessionInfo
		if json.Unmarshal(data, &s) != nil || s.SchemaVersion != 1 ||
			s.ProcessID <= 0 || len(s.ProcessSessionID) != 32 ||
			s.ProcessStartedUTC.Before(since) || s.ProcessStartedUTC.After(until) {
			continue
		}
		if path != "" {
			return "", 0 // Ambiguous. Never pick a different run's files.
		}
		path, pid = dir, s.ProcessID
	}
	return path, pid
}

func readSmall(path string, limit int64) ([]byte, error) {
	info, err := os.Lstat(path)
	if err != nil {
		return nil, err
	}
	if !info.Mode().IsRegular() || info.Size() > limit {
		return nil, fmt.Errorf("unsupported file or size: %s", filepath.Base(path))
	}
	file, err := os.Open(path)
	if err != nil {
		return nil, err
	}
	defer file.Close()
	return io.ReadAll(io.LimitReader(file, limit))
}

func writeJSON(path string, value any) error {
	data, err := json.MarshalIndent(value, "", "  ")
	if err != nil {
		return err
	}
	tmp, err := os.CreateTemp(filepath.Dir(path), ".status-*")
	if err != nil {
		return err
	}
	defer os.Remove(tmp.Name())
	_, err = tmp.Write(append(data, '\n'))
	closeErr := tmp.Close()
	if err != nil {
		return err
	}
	if closeErr != nil {
		return closeErr
	}
	return os.Rename(tmp.Name(), path)
}

type attachment struct {
	path, name string
	max        int64
	tail       bool
	snapshot   []byte
}

type recoveryRequired struct{ dir string }

func (e *recoveryRequired) Error() string {
	return fmt.Sprintf("Die neueste Diagnose hat kein fertiges ZIP. Verschiebe diesen Aufnahmeordner vor einem neuen Diagnosestart an einen sicheren Ort: %s", e.dir)
}

func hasUnexportedEvidence(path string) bool {
	for _, name := range []string{"Diagnose-unvollstaendig.zip", "Diagnose-Spiel-laeuft.zip", "linux-crash.txt", "linux-kernel.txt", "linux-oomd.txt"} {
		if existsRegular(filepath.Join(path, name)) {
			return true
		}
	}
	if data, err := readSmall(filepath.Join(path, "linux-observation.json"), 64*1024); err == nil {
		var run observation
		if json.Unmarshal(data, &run) == nil && run.PID > 0 {
			return true
		}
	}
	// A zero-filled reservation alone is not a recorded run.
	journal, err := os.Open(filepath.Join(path, "memory.journal"))
	if err != nil {
		return !errors.Is(err, os.ErrNotExist)
	}
	defer journal.Close()
	var first [1]byte
	_, err = io.ReadFull(journal, first[:])
	return err != nil || first[0] != 0
}

func zipEvidence(destination string, files []attachment) ([]string, error) {
	return zipEvidenceBounded(destination, files, finalArchiveLimit, nil)
}

func attachmentPriority(name string) int {
	switch {
	case name == "linux-observation.json" || name == "Aufnahmefehler.txt" ||
		name == "linux-crash.txt" || name == "linux-kernel.txt" || name == "linux-oomd.txt":
		return 0
	case strings.HasSuffix(name, "/LogOutput-tail.log") || strings.HasSuffix(name, "/LogOutput.log"):
		return 1
	case strings.HasPrefix(name, "windows/Player-") || strings.HasSuffix(name, "/Player.log"):
		return 2
	case strings.HasSuffix(name, ".dmp") || name == "session/emergency.bin":
		return 4
	default:
		return 3
	}
}

type boundedWriter struct {
	writer io.Writer
	left   int64
}

func (w *boundedWriter) Write(data []byte) (int, error) {
	if int64(len(data)) > w.left {
		return 0, fmt.Errorf("archive output limit reached")
	}
	n, err := w.writer.Write(data)
	w.left -= int64(n)
	return n, err
}

func zipEvidenceBounded(destination string, files []attachment, limit int64, core func(*zip.Writer) error) ([]string, error) {
	tmp, err := os.CreateTemp(filepath.Dir(destination), ".zip-*")
	if err != nil {
		return nil, err
	}
	defer os.Remove(tmp.Name())
	defer tmp.Close()
	output := &boundedWriter{tmp, limit}
	archive := zip.NewWriter(output)
	if core != nil {
		if err := core(archive); err != nil {
			return nil, err
		}
	}
	if err := archive.Flush(); err != nil {
		return nil, err
	}
	// Reserve ZIP headers, pending deflate output and the notes. Budget optional
	// attachments by input size so incompressible crash dumps still fit.
	available := max(0, output.left-mib)
	textLeft := int64(8 * mib)
	dumpLeft := int64(24 * mib)
	seen := make(map[string]bool)
	var notes []string
	files = slices.Clone(files)
	slices.SortStableFunc(files, func(a, b attachment) int { return attachmentPriority(a.name) - attachmentPriority(b.name) })
	for _, candidate := range files {
		if seen[candidate.name] {
			continue
		}
		var err error
		length := int64(len(candidate.snapshot))
		var modified time.Time
		if candidate.snapshot == nil {
			info, err := os.Lstat(candidate.path)
			if err != nil || !info.Mode().IsRegular() {
				notes = append(notes, candidate.name+": nicht lesbar oder keine regulaere Datei")
				continue
			}
			length, modified = info.Size(), info.ModTime()
		}
		if length > candidate.max && !candidate.tail {
			notes = append(notes, fmt.Sprintf("%s: %d Bytes, Dateigroessenlimit erreicht (%s)", candidate.name, length, candidate.path))
			continue
		}
		budget := &textLeft
		if attachmentPriority(candidate.name) == 4 {
			budget = &dumpLeft
		}
		count := min(length, candidate.max, *budget, available)
		if count == 0 && length > 0 || count < min(length, candidate.max) && !candidate.tail {
			notes = append(notes, fmt.Sprintf("%s: %d Bytes, Archivlimit erreicht (%s)", candidate.name, length, candidate.path))
			continue
		}
		var source io.ReadSeeker
		var file *os.File
		if candidate.snapshot != nil {
			source = bytes.NewReader(candidate.snapshot)
		} else {
			file, err = os.Open(candidate.path)
			if err != nil {
				notes = append(notes, candidate.name+": nicht lesbar")
				continue
			}
			source = file
		}
		if length > count {
			_, err = source.Seek(length-count, io.SeekStart)
			notes = append(notes, candidate.name+": nur das Ende der Datei wurde uebernommen")
		}
		if err == nil {
			header := &zip.FileHeader{Name: candidate.name, Method: zip.Deflate}
			if !modified.IsZero() {
				header.SetModTime(modified)
			}
			var entry io.Writer
			entry, err = archive.CreateHeader(header)
			if err != nil {
				if file != nil {
					file.Close()
				}
				return nil, err
			}
			_, err = io.CopyN(entry, source, count)
			seen[candidate.name] = true
		}
		if file != nil {
			file.Close()
		}
		if err != nil {
			notes = append(notes, candidate.name+": Datei aenderte sich waehrend der Aufnahme oder konnte nicht vollstaendig gelesen werden")
		}
		*budget -= count
		available -= count
	}
	entry, err := archive.Create("Aufnahmehinweise.txt")
	if err == nil {
		_, err = fmt.Fprintln(entry, strings.Join(notes, "\n"))
	}
	if err != nil {
		return nil, err
	}
	if err := archive.Close(); err != nil {
		return nil, err
	}
	if err := tmp.Sync(); err != nil {
		return nil, err
	}
	if err := tmp.Close(); err != nil {
		return nil, err
	}
	return notes, os.Rename(tmp.Name(), destination)
}

func sessionFiles(session string) []attachment {
	if session == "" {
		return nil
	}
	var files []attachment
	_ = filepath.WalkDir(session, func(path string, entry fs.DirEntry, err error) error {
		if err != nil || path == session {
			return nil
		}
		rel, err := filepath.Rel(session, path)
		if err != nil {
			return nil
		}
		rel = filepath.ToSlash(rel)
		if entry.IsDir() {
			switch rel {
			case "logs", "extender", "breadcrumbs":
				return nil
			default:
				return fs.SkipDir
			}
		}
		if len(files) >= 160 || !entry.Type().IsRegular() {
			return nil
		}
		switch rel {
		case "session.json", "inventory.json", "observer-status.json", "images.json", "native-sites.json",
			"collector.log", "collector-status.txt", "report.txt", "startup-network.log",
			"emergency.bin", "trail.bin", "trail.previous.bin", "code-maps.bin":
			files = append(files, attachment{path: path, name: "session/" + rel, max: 48 * mib})
		default:
			parent := strings.Split(rel, "/")[0]
			ext := strings.ToLower(filepath.Ext(rel))
			if strings.Count(rel, "/") == 1 && (parent == "logs" || parent == "extender" || parent == "breadcrumbs") &&
				(ext == ".log" || ext == ".txt" || ext == ".dmp") {
				files = append(files, attachment{path: path, name: "session/" + rel, max: 24 * mib})
			}
		}
		return nil
	})
	return files
}

func nextRunDirectory(root string, now time.Time) (string, error) {
	// Only the two explicitly owned slots are candidates for reclamation.
	type slot struct {
		path     string
		time     time.Time
		finished bool
	}
	var used []slot
	var available string
	for i := 1; i <= 2; i++ {
		path := filepath.Join(root, fmt.Sprintf("Aufnahme-%d", i))
		info, err := os.Lstat(path)
		if errors.Is(err, os.ErrNotExist) {
			available = path
			continue
		}
		if err != nil {
			return "", err
		}
		if !info.IsDir() {
			return "", errors.New("Ungueltiger Diagnoseordner")
		}
		marker, err := readSmall(filepath.Join(path, ".launcher-owned"), 128)
		if err != nil {
			return "", fmt.Errorf("Diagnoseordner ohne Besitznachweis: %s", path)
		}
		created, err := time.Parse(time.RFC3339Nano, string(marker))
		if err != nil {
			return "", err
		}
		archive, err := os.Lstat(filepath.Join(path, "Diagnose.zip"))
		used = append(used, slot{path, created, err == nil && archive.Mode().IsRegular()})
	}
	if available == "" {
		slices.SortFunc(used, func(a, b slot) int {
			if a.finished != b.finished {
				if a.finished {
					return 1
				}
				return -1
			}
			return a.time.Compare(b.time)
		})
		available = used[0].path
		if !used[0].finished && used[1].finished && used[0].time.After(used[1].time) && hasUnexportedEvidence(available) {
			return "", &recoveryRequired{available}
		}
		if err := removeOwnedRun(available); err != nil {
			return "", err
		}
	}
	if err := os.Mkdir(available, 0700); err != nil {
		return "", err
	}
	if err := os.WriteFile(filepath.Join(available, ".launcher-owned"), []byte(now.Format(time.RFC3339Nano)), 0600); err != nil {
		_ = os.Remove(available)
		return "", err
	}
	return available, nil
}

func removeOwnedRun(path string) error {
	dir, err := os.Open(path)
	if err != nil {
		return err
	}
	entries, err := dir.ReadDir(64)
	dir.Close()
	if err != nil && err != io.EOF {
		return err
	}
	if len(entries) == 64 {
		return fmt.Errorf("Unerwartete Dateien in %s", path)
	}
	for _, entry := range entries {
		name := entry.Name()
		if !entry.Type().IsRegular() {
			return fmt.Errorf("Unbekannter Eintrag in %s: %s", path, name)
		}
		switch name {
		case ".launcher-owned", ".snapshot-request", "memory.journal", "linux-observation.json", "recovery.json", savedBepInExTail, settingsLogName,
			"CrashDiagnostics.Memory.csv", "CrashDiagnostics.Events.log", "CrashDiagnostics.Allocations.bin",
			"CrashDiagnostics.Memory.csv.pending", "CrashDiagnostics.Events.log.pending", "CrashDiagnostics.Allocations.bin.pending",
			"linux-crash.txt", "linux-kernel.txt", "linux-oomd.txt", "Bei-einem-Freeze.txt", "Aufnahmefehler.txt",
			"Diagnose.zip", "Diagnose-Spiel-laeuft.zip", "Diagnose-unvollstaendig.zip":
		default:
			if !strings.HasPrefix(name, ".status-") && !strings.HasPrefix(name, ".zip-") {
				return fmt.Errorf("Unbekannte Datei in %s: %s", path, name)
			}
		}
	}
	return os.RemoveAll(path)
}
