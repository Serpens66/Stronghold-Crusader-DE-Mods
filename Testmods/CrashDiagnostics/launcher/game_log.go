package main

import (
	"archive/zip"
	"bufio"
	"bytes"
	"io"
	"os"
	"strconv"
	"strings"
	"time"
)

const (
	identityBase = 12 * mib
	pluginBase   = identityBase + 512*1024
	routeBase    = identityBase + 1024*1024
	logRegion    = 512 * 1024
)

type logStart struct {
	size int64
	tail []byte
}

const memoryTraceHeaderBytes = 256

type memoryTraceStart struct {
	observed bool
	header   [memoryTraceHeaderBytes]byte
}

func rememberMemoryTrace(path string) memoryTraceStart {
	var start memoryTraceStart
	info, err := os.Lstat(path)
	if os.IsNotExist(err) {
		start.observed = true
		return start
	}
	if err != nil || !info.Mode().IsRegular() {
		return start
	}
	file, err := os.Open(path)
	if err != nil {
		return start
	}
	defer file.Close()
	_, err = io.ReadFull(file, start.header[:])
	start.observed = err == nil
	return start
}

func captureMemoryTrace(path string, before memoryTraceStart, windowsPID int, run observation) []byte {
	if !existsRegular(path) {
		return nil
	}
	f, err := os.Open(path)
	if err != nil {
		return nil
	}
	defer f.Close()
	info, err := f.Stat()
	if err != nil || !info.Mode().IsRegular() || info.Size() < memoryTraceHeaderBytes || info.Size() > mib {
		return nil
	}
	data := make([]byte, info.Size())
	if _, err := io.ReadFull(f, data); err != nil {
		return nil
	}
	header := data[:memoryTraceHeaderBytes]
	if before.observed && bytes.Equal(header, before.header[:]) || windowsPID <= 0 && !before.observed {
		return nil
	}
	raw, ok := strings.CutPrefix(string(header), "pid=")
	pidText, text, found := strings.Cut(raw, ",started=")
	pid, pidErr := strconv.Atoi(pidText)
	if !ok || !found || pidErr != nil || pid <= 0 || windowsPID > 0 && pid != windowsPID {
		return nil
	}
	date, _, ok := strings.Cut(text, ",")
	start, err := time.Parse(time.RFC3339Nano, date)
	if !ok || err != nil || start.Before(run.StartedUTC) || start.After(run.ObservedUTC) {
		return nil
	}
	var checked [memoryTraceHeaderBytes]byte
	if _, err := f.ReadAt(checked[:], 0); err != nil || !bytes.Equal(checked[:], header) {
		return nil
	}
	return data
}

func rememberLog(path string) logStart {
	f, err := os.Open(path)
	if err != nil {
		return logStart{}
	}
	defer f.Close()
	info, err := f.Stat()
	if err != nil || !info.Mode().IsRegular() {
		return logStart{}
	}
	size := info.Size()
	tail := make([]byte, min(128, size))
	if _, err := f.ReadAt(tail, size-int64(len(tail))); err != nil {
		return logStart{}
	}
	return logStart{size, tail}
}

type gameLogEvidence struct {
	path                    string
	store                   *os.File
	start                   logStart
	info                    os.FileInfo
	offset                  int64
	sessionOffset           int64
	anchor                  []byte
	sessionPrefix           []byte
	pidLine                 []byte
	pidOffset               int64
	sawHeader               bool
	frozen                  bool
	tailUnavailable         bool
	longLine                bool
	pluginBytes, routeBytes int
	omitted                 int
	role, phase             string
	windowsPID              int
	managedShutdown         bool
}

func matchesAt(file *os.File, offset int64, expected []byte) bool {
	if len(expected) == 0 {
		return true
	}
	got := make([]byte, len(expected))
	_, err := file.ReadAt(got, offset)
	return err == nil && bytes.Equal(got, expected)
}

func (l *gameLogEvidence) matchesRun(file *os.File) bool {
	return matchesBefore(file, l.offset, l.anchor) &&
		matchesAt(file, l.sessionOffset, l.sessionPrefix) && matchesAt(file, l.pidOffset, l.pidLine)
}

func (l *gameLogEvidence) tail() []byte {
	if !l.sawHeader || l.tailUnavailable || l.offset <= l.sessionOffset {
		return nil
	}
	file, err := os.Open(l.path)
	if err != nil {
		return nil
	}
	defer file.Close()
	info, err := file.Stat()
	if err != nil || !os.SameFile(info, l.info) || !l.matchesRun(file) {
		return nil
	}
	start := max(l.sessionOffset, l.offset-2*mib)
	data := make([]byte, l.offset-start)
	if _, err := file.ReadAt(data, start); err != nil ||
		!l.matchesRun(file) || !bytes.HasSuffix(data, l.anchor[len(l.anchor)-min(len(l.anchor), len(data)):]) {
		return nil
	}
	return data
}

func (l *gameLogEvidence) advance(line []byte) {
	if l.sawHeader && len(l.sessionPrefix) < 4096 {
		l.sessionPrefix = append(l.sessionPrefix, line[:min(len(line), 4096-len(l.sessionPrefix))]...)
	}
	l.offset += int64(len(line))
	if len(line) >= 128 {
		l.anchor = append(l.anchor[:0], line[len(line)-128:]...)
		return
	}
	keep := min(len(l.anchor), 128-len(line))
	copy(l.anchor, l.anchor[len(l.anchor)-keep:])
	l.anchor = append(l.anchor[:keep], line...)
}

func matchesBefore(file *os.File, offset int64, expected []byte) bool {
	if len(expected) == 0 {
		return offset == 0
	}
	var got [128]byte
	_, err := file.ReadAt(got[:len(expected)], offset-int64(len(expected)))
	return err == nil && bytes.Equal(got[:len(expected)], expected)
}

func (l *gameLogEvidence) appendLine(base int, line string, used *int) {
	if *used+len(line)+1 > logRegion {
		l.omitted++
		return
	}
	n, err := l.store.WriteAt([]byte(line+"\n"), int64(base+*used))
	if err != nil {
		l.omitted++
		return
	}
	*used += n
}

func (l *gameLogEvidence) export(archive *zip.Writer) error {
	for _, file := range []struct {
		name       string
		base, size int
	}{
		{"plugins.log", pluginBase, l.pluginBytes}, {"paketrouten.log", routeBase, l.routeBytes},
	} {
		if file.size == 0 {
			continue
		}
		entry, err := archive.Create(file.name)
		if err != nil {
			return err
		}
		if _, err := io.Copy(entry, io.NewSectionReader(l.store, int64(file.base), int64(file.size))); err != nil {
			return err
		}
	}
	return nil
}

func (l *gameLogEvidence) read() {
	l.scan(512 * 1024)
}

func (l *gameLogEvidence) readForCapture() bool {
	l.scan(4 * mib)
	if l.frozen || l.info == nil {
		return true
	}
	info, err := os.Stat(l.path)
	return err == nil && os.SameFile(info, l.info) && info.Size() <= l.offset
}

func (l *gameLogEvidence) scan(limit int) {
	if l.frozen {
		return
	}
	f, err := os.Open(l.path)
	if err != nil {
		return
	}
	defer f.Close()
	info, err := f.Stat()
	if err != nil || !info.Mode().IsRegular() {
		return
	}
	if l.info == nil && l.start.size > 0 && info.Size() >= l.start.size {
		if matchesBefore(f, l.start.size, l.start.tail) {
			l.offset = l.start.size
			l.anchor = append(l.anchor[:0], l.start.tail...)
		}
	}
	if l.info != nil && (!os.SameFile(info, l.info) || !l.matchesRun(f)) {
		if l.sawHeader {
			l.frozen, l.tailUnavailable = true, true
			return
		}
		l.offset, l.longLine, l.anchor = 0, false, nil
	}
	l.info = info
	if _, err := f.Seek(l.offset, io.SeekStart); err != nil {
		return
	}
	reader := bufio.NewReaderSize(f, 8192)
	var consumed int
	for consumed < limit {
		line, err := reader.ReadSlice('\n')
		if err != nil && err != bufio.ErrBufferFull {
			break
		}
		n := len(line)
		consumed += n
		if err == bufio.ErrBufferFull {
			l.advance(line)
			l.longLine = true
			continue
		}
		if l.longLine {
			l.advance(line)
			l.longLine = false
			continue
		}
		text := strings.TrimRight(string(line), "\r\n")
		header := strings.Contains(text, ":   BepInEx] BepInEx ") && strings.Contains(text, " - Stronghold Crusader Definitive Edition")
		if header {
			if l.sawHeader {
				l.frozen = true
				break
			}
			l.sawHeader = true
			l.sessionOffset = l.offset
			l.appendLine(pluginBase, text, &l.pluginBytes)
		}
		lineOffset := l.offset
		l.advance(line)
		if !l.sawHeader {
			continue
		}
		if strings.Contains(text, ":   BepInEx] Loading [") {
			l.appendLine(pluginBase, text, &l.pluginBytes)
		}
		if strings.Contains(text, "Dynamically registered packet type") ||
			strings.Contains(text, "PACKET_ROUTE_AGREEMENT") || strings.Contains(text, "STABLE_PACKET_ROUTE") {
			l.appendLine(routeBase, text, &l.routeBytes)
		}
		if _, raw, ok := strings.Cut(text, "GAME PROCESS ID: "); ok {
			if pid, err := strconv.Atoi(strings.TrimSpace(raw)); err == nil && pid > 0 && l.windowsPID == 0 {
				l.windowsPID = pid
				l.pidOffset = lineOffset
				l.pidLine = append(l.pidLine[:0], line...)
			}
		}
		if _, raw, ok := strings.Cut(text, "mode=CoopTrail multiplayer=True host="); ok {
			value, _, _ := strings.Cut(raw, " ")
			switch strings.Trim(value, ";,") {
			case "True":
				l.role = "Host"
			case "False":
				l.role = "Client"
			}
		}
		if strings.Contains(text, "Crash Diagnostics]") &&
			(strings.Contains(text, "MISSION kind=") || strings.Contains(text, "MEMORY_MISSION ")) {
			l.phase = text
			if _, raw, ok := strings.Cut(text, "MEMORY_MISSION "); ok {
				fields := strings.SplitN(raw, ",", 3)
				if len(fields) == 3 && fields[0] != "0" {
					switch fields[1] {
					case "True":
						l.role = "Host"
					case "False":
						l.role = "Client"
					}
				}
			}
		}
		if strings.Contains(text, "Crash Diagnostics]") && strings.Contains(text, "MEMORY_MANAGED_SHUTDOWN") {
			l.managedShutdown = true
		}
	}
}
