package main

import (
	"bytes"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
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

func TestRotationPreservesNewestUnexportedEvidence(t *testing.T) {
	root := t.TempDir()
	now := time.Now()
	old, err := nextRunDirectory(root, now)
	if err != nil {
		t.Fatal(err)
	}
	archive := filepath.Join(old, "Diagnose.zip")
	if err := os.WriteFile(archive, []byte("complete"), 0600); err != nil {
		t.Fatal(err)
	}
	recent, err := nextRunDirectory(root, now.Add(time.Minute))
	if err != nil {
		t.Fatal(err)
	}
	raw := filepath.Join(recent, "memory.journal")
	if err := os.WriteFile(raw, []byte("{recorded data}"), 0600); err != nil {
		t.Fatal(err)
	}
	_, err = nextRunDirectory(root, now.Add(2*time.Minute))
	var recovery *recoveryRequired
	if !errors.As(err, &recovery) || recovery.dir != recent || !existsRegular(raw) || !existsRegular(archive) {
		t.Fatalf("the newest unexported recording and prior archive must both survive: %v", err)
	}
}

func TestLogEvidencePinsFirstRun(t *testing.T) {
	const header = "[Message:   BepInEx] BepInEx 5 - Stronghold Crusader Definitive Edition\n"
	const original = header + "GAME PROCESS ID: 42\n"
	const following = header + "GAME PROCESS ID: 43\n[Info   :Crash Diagnostics] MEMORY_MANAGED_SHUTDOWN\n"
	for _, mode := range []string{"append", "truncate", "same-suffix"} {
		t.Run(mode, func(t *testing.T) {
			dir := t.TempDir()
			path := filepath.Join(dir, "LogOutput.log")
			originalRun := original
			if mode == "same-suffix" {
				originalRun += strings.Repeat("x", 128) + "\n"
			}
			if err := os.WriteFile(path, []byte(originalRun), 0600); err != nil {
				t.Fatal(err)
			}
			store, err := os.Create(filepath.Join(dir, "journal"))
			if err != nil {
				t.Fatal(err)
			}
			defer store.Close()
			probe := gameLogEvidence{path: path, store: store}
			probe.read()
			source := following
			if mode == "append" {
				source = original + following
			}
			if mode == "same-suffix" {
				source = strings.Replace(originalRun, "42", "43", 1) + "[Info   :Crash Diagnostics] MEMORY_MANAGED_SHUTDOWN\n"
			}
			if err := os.WriteFile(path, []byte(source), 0600); err != nil {
				t.Fatal(err)
			}
			probe.read()
			if probe.windowsPID != 42 || probe.managedShutdown {
				t.Fatalf("a new launch changed the original evidence: pid=%d shutdown=%v", probe.windowsPID, probe.managedShutdown)
			}
			want := original
			if mode != "append" {
				want = ""
			}
			if string(probe.tail()) != want {
				t.Fatal("BepInEx tail contains data from the wrong launch")
			}
		})
	}
}

func TestMemoryTraceWithoutBepInExPID(t *testing.T) {
	path := filepath.Join(t.TempDir(), "CrashDiagnostics.Memory.csv")
	now := time.Now().UTC()
	run := observation{StartedUTC: now, ObservedUTC: now.Add(time.Minute)}
	absent := rememberMemoryTrace(path)
	writeTrace := func(at time.Time) {
		t.Helper()
		if err := os.WriteFile(path, []byte(fmt.Sprintf("%-255s\n", "pid=42,started="+at.Format(time.RFC3339Nano)+",utc,mono")), 0600); err != nil {
			t.Fatal(err)
		}
	}
	writeTrace(now.Add(time.Second))
	if captureMemoryTrace(path, absent, 0, run) == nil {
		t.Fatal("fresh trace discarded when disk logging is disabled")
	}
	previous := rememberMemoryTrace(path)
	if captureMemoryTrace(path, previous, 0, run) != nil {
		t.Fatal("reused an unchanged trace")
	}
	if captureMemoryTrace(path, memoryTraceStart{}, 0, run) != nil {
		t.Fatal("accepted a trace without a baseline or verified PID")
	}
	if captureMemoryTrace(path, absent, 43, run) != nil {
		t.Fatal("accepted a conflicting PID")
	}
	writeTrace(run.ObservedUTC.Add(time.Second))
	if captureMemoryTrace(path, absent, 0, run) != nil {
		t.Fatal("accepted a trace from the next launch")
	}
}

func TestFinalLogDrainIncludesCrashAfterRegularReadLimit(t *testing.T) {
	dir := t.TempDir()
	path := filepath.Join(dir, "LogOutput.log")
	const header = "[Message:   BepInEx] BepInEx 5 - Stronghold Crusader Definitive Edition\n"
	const crash = "[Error   :Game] crash before exit\n"
	data := header + strings.Repeat(strings.Repeat("x", 1023)+"\n", 768) + crash
	if err := os.WriteFile(path, []byte(data), 0600); err != nil {
		t.Fatal(err)
	}
	store, err := os.Create(filepath.Join(dir, "journal"))
	if err != nil {
		t.Fatal(err)
	}
	defer store.Close()
	probe := gameLogEvidence{path: path, store: store}
	probe.read()
	if bytes.HasSuffix(probe.tail(), []byte(crash)) {
		t.Fatal("fixture did not exceed the periodic limit")
	}
	if !probe.readForCapture() || !bytes.HasSuffix(probe.tail(), []byte(crash)) {
		t.Fatal("terminal crash line was not included after the final drain")
	}
}

func TestKernelPatternMatchesOnlySelectedPID(t *testing.T) {
	match := regexp.MustCompile(kernelPIDPattern(42))
	for line, expected := range map[string]bool{
		"kernel: Out of memory: Killed process 42 (game.exe)": true,
		"kernel: oom-kill:task=game.exe,pid=42,uid=1000":      true,
		"kernel: game.exe[42]: segfault at 0":                 true,
		"kernel: Killed process 142 (other.exe)":              false,
		"kernel: notpid=42, unrelated":                        false,
		"kernel: task=other,pid=420,uid=1000":                 false,
	} {
		if match.MatchString(line) != expected {
			t.Errorf("wrong match: %s", line)
		}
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
