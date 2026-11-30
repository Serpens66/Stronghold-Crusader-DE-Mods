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

func matchesMemoryTrace(path string, windowsPID int, run observation) bool {
	if windowsPID <= 0 || !existsRegular(path) {
		return false
	}
	f, err := os.Open(path)
	if err != nil {
		return false
	}
	defer f.Close()
	var slot [256]byte
	if _, err := io.ReadFull(f, slot[:]); err != nil {
		return false
	}
	prefix := "pid=" + strconv.Itoa(windowsPID) + ",started="
	text, ok := strings.CutPrefix(string(slot[:]), prefix)
	if !ok {
		return false
	}
	date, _, ok := strings.Cut(text, ",")
	if !ok {
		return false
	}
	start, err := time.Parse(time.RFC3339Nano, date)
	return err == nil && !start.Before(run.StartedUTC.Add(-2*time.Second)) && !start.After(run.ObservedUTC)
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
	sawHeader               bool
	longLine                bool
	pluginBytes, routeBytes int
	omitted                 int
	role, phase             string
	windowsPID              int
	managedShutdown         bool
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
		got := make([]byte, len(l.start.tail))
		if _, err := f.ReadAt(got, l.start.size-int64(len(got))); err == nil && bytes.Equal(got, l.start.tail) {
			l.offset = l.start.size
		}
	}
	if l.info != nil && (!os.SameFile(info, l.info) || info.Size() < l.offset) {
		l.offset, l.longLine = 0, false
		l.sawHeader = false
	}
	l.info = info
	if _, err := f.Seek(l.offset, io.SeekStart); err != nil {
		return
	}
	reader := bufio.NewReaderSize(f, 8192)
	var consumed int
	for consumed < 512*1024 {
		line, err := reader.ReadSlice('\n')
		if err != nil && err != bufio.ErrBufferFull {
			break
		}
		n := len(line)
		consumed += n
		l.offset += int64(n)
		if err == bufio.ErrBufferFull {
			l.longLine = true
			continue
		}
		if l.longLine {
			l.longLine = false
			continue
		}
		text := strings.TrimRight(string(line), "\r\n")
		header := strings.Contains(text, ":   BepInEx] BepInEx ") && strings.Contains(text, " - Stronghold Crusader Definitive Edition")
		if header {
			l.sawHeader = true
			l.appendLine(pluginBase, text, &l.pluginBytes)
		}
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
			l.windowsPID, _ = strconv.Atoi(strings.TrimSpace(raw))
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
