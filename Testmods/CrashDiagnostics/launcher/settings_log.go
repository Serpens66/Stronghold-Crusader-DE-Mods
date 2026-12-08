package main

import (
	"archive/zip"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
)

const (
	settingsLogName   = "modsettings.log"
	settingsLogLimit  = mib
	settingsLineLimit = 256 * 1024
)

type settingsLogBlock struct {
	session int64
	total   int
	mods    map[string]bool
	data    []byte
}

func (l *gameLogEvidence) collectSettingsLine(line string) {
	if l.settingsDir == "" {
		return
	}
	prefix, body, ok := strings.Cut(line, "] ")
	if !ok {
		return
	}
	_, owner, ok := strings.Cut(prefix, ":")
	if !ok || strings.TrimSpace(owner) != "APIShared" {
		return
	}
	if strings.HasPrefix(body, "[") {
		_, body, ok = strings.Cut(body, "] ")
		if !ok {
			return
		}
	}
	marker, payload, _ := strings.Cut(body, " ")
	if marker != "MODSETTINGS_BEGIN" && marker != "MODSETTINGS" {
		return
	}
	var row struct {
		Schema  int    `json:"schema"`
		Session int64  `json:"session"`
		Total   *int   `json:"mods"`
		Mod     string `json:"mod"`
	}
	if marker == "MODSETTINGS_BEGIN" {
		l.settingsBlock = nil
		l.settingsIncomplete = true
		if json.Unmarshal([]byte(payload), &row) != nil || row.Schema != 1 || row.Session <= 0 ||
			row.Total == nil || *row.Total < 0 || *row.Total > 512 {
			return
		}
		l.settingsBlock = &settingsLogBlock{session: row.Session, total: *row.Total, mods: make(map[string]bool)}
	} else {
		block := l.settingsBlock
		if block == nil || json.Unmarshal([]byte(payload), &row) != nil ||
			row.Schema != 1 || row.Session != block.session || row.Mod == "" || block.mods[row.Mod] {
			return
		}
		block.mods[row.Mod] = true
	}
	block := l.settingsBlock
	if len(block.data)+len(line)+1 > settingsLogLimit {
		l.settingsBlock = nil
		return
	}
	block.data = append(block.data, line...)
	block.data = append(block.data, '\n')
	if len(block.mods) == block.total {
		l.settingsBlock = nil
		l.settingsIncomplete = writeAtomic(filepath.Join(l.settingsDir, settingsLogName), block.data) != nil
	}
}

func (l *gameLogEvidence) addSettingsNotes(run *observation) {
	if l.settingsDir == "" {
		return
	}
	if l.settingsIncomplete {
		run.Notes = append(run.Notes, "Juengster MODSETTINGS-Block unvollstaendig oder nicht sicherbar. Falls vorhanden, enthaelt modsettings.log den letzten vollstaendigen Block.")
	} else if !existsRegular(filepath.Join(l.settingsDir, settingsLogName)) {
		run.Notes = append(run.Notes, "Kein vollstaendiger MODSETTINGS-Startblock dieses Laufs im BepInEx-Log erfasst.")
	}
}

func zipSettings(archive *zip.Writer, dir string) error {
	if dir == "" {
		return nil
	}
	path := filepath.Join(dir, settingsLogName)
	info, err := os.Lstat(path)
	if err != nil || !info.Mode().IsRegular() || info.Size() > settingsLogLimit {
		return nil
	}
	return zipCoreFile(archive, path, settingsLogName, info.Size())
}
