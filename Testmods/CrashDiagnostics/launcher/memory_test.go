package main

import (
	"bytes"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestMemoryJournalKeepsStartPeakAndNewest(t *testing.T) {
	dir := t.TempDir()
	path := filepath.Join(dir, "memory.journal")
	f, err := os.Create(path)
	if err != nil {
		t.Fatal(err)
	}
	defer f.Close()
	if err := f.Truncate(coreBudget); err != nil {
		t.Fatal(err)
	}
	journal := memoryJournal{file: f}
	start := time.Unix(1_000_000, 0)
	base, peak := uint64(512*1024), uint64(2*1024*1024)
	game := memorySample{Game: memoryValues{RSS: &base}}
	for i := 0; i <= minuteSlots+50; i++ {
		sample := game
		if i == 16 {
			sample.Game.RSS = &peak
		}
		if _, err := journal.record(start.Add(time.Duration(i)*time.Minute), sample); err != nil {
			t.Fatal(err)
		}
	}
	if journal.window <= 60 || journal.first.UTC != start.Unix() || journal.firstGrowth.UTC != start.Add(16*time.Minute).Unix() ||
		amount(journal.peak.Game.RSS) != peak {
		t.Fatalf("start, growth or peak missing after compaction: %+v", journal)
	}
	for i := 1; i <= recentSlots+60; i++ {
		now := start.Add(time.Duration(minuteSlots+50)*time.Minute + time.Duration(i)*time.Second)
		if _, err := journal.record(now, game); err != nil {
			t.Fatal(err)
		}
	}
	var result bytes.Buffer
	if err := journal.export(&result, 0, recentWidth, journal.next-recentSlots, recentSlots); err != nil {
		t.Fatal(err)
	}
	lines := strings.Split(strings.TrimSpace(result.String()), "\n")
	var first, last memorySample
	if len(lines) != recentSlots || json.Unmarshal([]byte(lines[0]), &first) != nil ||
		json.Unmarshal([]byte(lines[len(lines)-1]), &last) != nil || last.UTC-first.UTC != recentSlots-1 {
		t.Fatalf("wrong recent window: %d rows, %d–%d", len(lines), first.UTC, last.UTC)
	}
	if info, err := f.Stat(); err != nil || info.Size() != coreBudget {
		t.Fatalf("journal exceeded reservation: %v %v", info, err)
	}
	var early bytes.Buffer
	if err := journal.export(&early, incidentBase, recentWidth, 0, uint64(journal.incidents[0].count)); err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(early.String(), "\"utc\":1000960") {
		t.Fatal("the first growth window was lost after the rolling buffer wrapped")
	}
}

func TestArchiveLimitPreservesPreviousExport(t *testing.T) {
	path := filepath.Join(t.TempDir(), "Diagnose.zip")
	if err := os.WriteFile(path, []byte("previous"), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err := zipEvidenceBounded(path, nil, 1, nil); err == nil {
		t.Fatal("archive exceeded the output limit")
	}
	if data, err := os.ReadFile(path); err != nil || string(data) != "previous" {
		t.Fatalf("previous export lost: %q %v", data, err)
	}
	entries, err := os.ReadDir(filepath.Dir(path))
	if err != nil || len(entries) != 1 {
		t.Fatalf("temporary archive was left behind: %v %v", entries, err)
	}
}

func TestLogEvidenceStartsAtNewSessionAndSurvivesLongLines(t *testing.T) {
	dir := t.TempDir()
	path := filepath.Join(dir, "LogOutput.log")
	header := "[Message:   BepInEx] BepInEx 5 - Stronghold Crusader Definitive Edition\n"
	old := header + "[Info   :   BepInEx] Loading [Old 1]\n"
	if err := os.WriteFile(path, []byte(old), 0600); err != nil {
		t.Fatal(err)
	}
	store, err := os.Create(filepath.Join(dir, "memory.journal"))
	if err != nil {
		t.Fatal(err)
	}
	defer store.Close()
	if err := store.Truncate(coreBudget); err != nil {
		t.Fatal(err)
	}
	probe := gameLogEvidence{path: path, store: store, start: rememberLog(path)}
	data := old + header + strings.Repeat("x", 13000) + "\n[Info   :   BepInEx] Loading [New 1]\n" +
		"[Info   :  SHCDE-SE] Dynamically registered packet type 'Test' with ID: 123\n" +
		"[Warning:Pathfinding] mode=CoopTrail multiplayer=True host=False\n"
	if err := os.WriteFile(path, []byte(data), 0600); err != nil {
		t.Fatal(err)
	}
	probe.read()
	plugins := make([]byte, probe.pluginBytes)
	_, err = store.ReadAt(plugins, pluginBase)
	if err != nil || strings.Contains(string(plugins), "Old") || !strings.Contains(string(plugins), "New") || probe.role != "Client" {
		t.Fatalf("new run was not identified: %s %s %v", plugins, probe.role, err)
	}
	routes := make([]byte, probe.routeBytes)
	if _, err := store.ReadAt(routes, routeBase); err != nil || !bytes.Contains(routes, []byte("with ID: 123")) {
		t.Fatalf("missing route evidence: %q %v", routes, err)
	}
}

func TestRotationPreservesCompletedArchiveUntilReplacementExists(t *testing.T) {
	root := t.TempDir()
	at := time.Now()
	first, err := nextRunDirectory(root, at)
	if err != nil {
		t.Fatal(err)
	}
	archive := filepath.Join(first, "Diagnose.zip")
	if err := os.WriteFile(archive, []byte("complete"), 0600); err != nil {
		t.Fatal(err)
	}
	second, err := nextRunDirectory(root, at.Add(time.Minute))
	if err != nil || second == first {
		t.Fatalf("wrong second slot: %s %v", second, err)
	}
	for i := 2; i < 8; i++ {
		slot, err := nextRunDirectory(root, at.Add(time.Duration(i)*time.Minute))
		if err != nil || slot != second || !existsRegular(archive) {
			t.Fatalf("unfinished run displaced the last archive: %s %v", slot, err)
		}
	}
	if err := os.WriteFile(filepath.Join(second, "Diagnose.zip"), []byte("new"), 0600); err != nil {
		t.Fatal(err)
	}
	slot, err := nextRunDirectory(root, at.Add(8*time.Minute))
	if err != nil || slot != first || existsRegular(archive) {
		t.Fatalf("rotation did not reuse oldest slot: %s %v", slot, err)
	}
}

func TestRotationPreservesUnrecognizedFiles(t *testing.T) {
	dir := t.TempDir()
	at := time.Now()
	old, err := nextRunDirectory(dir, at)
	if err != nil {
		t.Fatal(err)
	}
	if _, err := nextRunDirectory(dir, at.Add(time.Second)); err != nil {
		t.Fatal(err)
	}
	manual := filepath.Join(old, "player-copy.zip")
	if err := os.WriteFile(manual, []byte("manual copy"), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err := nextRunDirectory(dir, at.Add(2*time.Second)); err == nil || !existsRegular(manual) {
		t.Fatal("rotation removed or ignored an unrecognized player file")
	}
}
