package main

import (
	"archive/zip"
	"encoding/json"
	"fmt"
	"io"
	"io/fs"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"
)

const appID = "3024040"
const gameExe = "Stronghold Crusader Definitive Edition.exe"
const mib = 1024 * 1024

type process struct {
	PID     int
	Start   string
	State   string
	GameDir string
}

type observation struct {
	SchemaVersion     int
	StartedUTC        time.Time
	ObservedUTC       time.Time
	State             string
	PID               int
	ProcessStartTicks string
	Session           string
	Notes             []string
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
}

func zipEvidence(destination string, files []attachment) ([]string, error) {
	tmp, err := os.CreateTemp(filepath.Dir(destination), ".zip-*")
	if err != nil {
		return nil, err
	}
	defer os.Remove(tmp.Name())
	defer tmp.Close()
	archive := zip.NewWriter(tmp)
	var notes []string
	remaining := int64(192 * mib)
	for _, candidate := range files {
		info, err := os.Lstat(candidate.path)
		if err != nil || !info.Mode().IsRegular() {
			notes = append(notes, candidate.name+": nicht lesbar oder keine regulaere Datei")
			continue
		}
		length := info.Size()
		if length > candidate.max && !candidate.tail {
			notes = append(notes, candidate.name+": Dateigroessenlimit erreicht")
			continue
		}
		count := min(length, candidate.max, remaining)
		if count < min(length, candidate.max) {
			notes = append(notes, candidate.name+": Archivlimit erreicht")
			continue
		}
		source, err := os.Open(candidate.path)
		if err != nil {
			notes = append(notes, candidate.name+": nicht lesbar")
			continue
		}
		if length > count {
			_, err = source.Seek(length-count, io.SeekStart)
			notes = append(notes, candidate.name+": nur das Ende der Datei wurde uebernommen")
		}
		if err == nil {
			header := &zip.FileHeader{Name: candidate.name, Method: zip.Deflate}
			header.SetModTime(info.ModTime())
			var entry io.Writer
			entry, err = archive.CreateHeader(header)
			if err != nil {
				source.Close()
				return nil, err
			}
			_, err = io.CopyN(entry, source, count)
		}
		source.Close()
		if err != nil {
			notes = append(notes, candidate.name+": Datei aenderte sich waehrend der Aufnahme oder konnte nicht vollstaendig gelesen werden")
		}
		remaining -= count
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
			files = append(files, attachment{path, "session/" + rel, 48 * mib, false})
		default:
			parent := strings.Split(rel, "/")[0]
			ext := strings.ToLower(filepath.Ext(rel))
			if strings.Count(rel, "/") == 1 && (parent == "logs" || parent == "extender" || parent == "breadcrumbs") &&
				(ext == ".log" || ext == ".txt" || ext == ".dmp") {
				files = append(files, attachment{path, "session/" + rel, 24 * mib, false})
			}
		}
		return nil
	})
	return files
}
