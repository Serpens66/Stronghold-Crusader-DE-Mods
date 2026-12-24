package main

import (
	"archive/zip"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestCheckpointKeepsTheMatchedRunAcrossRestart(t *testing.T) {
	run, bepinex := t.TempDir(), t.TempDir()
	const id = "22cc0cc619b74800b047c478aaa05e60"
	source := managedSources[0]
	write := func(header string) {
		t.Helper()
		if err := os.WriteFile(filepath.Join(bepinex, source.file), []byte(header), 0600); err != nil {
			t.Fatal(err)
		}
	}
	write("pid=308,started=2026-12-04T18:05:53Z,utc,monoUsed\n")
	if err := checkpointManagedFile(run, bepinex, id, source); err == nil {
		t.Fatal("an old DLL without a run identifier was accepted")
	}
	current := fmt.Sprintf("%-511s\n1,2\n", "pid=308,started=2026-12-04T18:05:53Z,run="+id+",utc,monoUsed")
	write(current)
	if err := checkpointManagedFile(run, bepinex, id, source); err != nil {
		t.Fatal(err)
	}
	if pid := checkpointWindowsPID(run, id); pid != 308 {
		t.Fatalf("nonce-bound source supplied Windows PID %d instead of 308", pid)
	}
	if pid := checkpointWindowsPID(run, strings.Repeat("3", len(id))); pid != 0 {
		t.Fatalf("other run supplied Windows PID %d", pid)
	}
	write(strings.Replace(current, id, strings.Repeat("3", len(id)), 1) + "3,4\n")
	if err := checkpointManagedFile(run, bepinex, id, source); err == nil {
		t.Fatal("a restart replaced the saved data of the previous run")
	}
	data, err := os.ReadFile(filepath.Join(run, source.file))
	if err != nil || string(data) != current {
		t.Fatalf("previous checkpoint was lost: %v", err)
	}
}

func TestInterruptedLauncherRecoversCoreFiles(t *testing.T) {
	root, bepinex := t.TempDir(), t.TempDir()
	now := time.Now().UTC()
	dir, err := nextRunDirectory(root, now)
	if err != nil {
		t.Fatal(err)
	}
	file, err := os.Create(filepath.Join(dir, "memory.journal"))
	if err != nil {
		t.Fatal(err)
	}
	defer file.Close()
	if err := file.Truncate(coreBudget); err != nil {
		t.Fatal(err)
	}
	journal := &memoryJournal{file: file, window: 60}
	rss := uint64(900 * 1024)
	if _, err := journal.record(now, memorySample{Game: memoryValues{RSS: &rss}}); err != nil {
		t.Fatal(err)
	}
	log := &gameLogEvidence{store: file}
	const id = "22cc0cc619b74800b047c478aaa05e60"
	for _, source := range managedSources[:2] {
		content := append([]byte{}, source.header(id)...)
		if err := os.WriteFile(filepath.Join(bepinex, source.file), append(content, '\n'), 0600); err != nil {
			t.Fatal(err)
		}
		if err := checkpointManagedFile(dir, bepinex, id, source); err != nil {
			t.Fatal(err)
		}
	}
	if err := checkpointRecovery(dir, observation{RunID: id, State: "process-running", StartedUTC: now, ObservedUTC: now}, journal, log); err != nil {
		t.Fatal(err)
	}
	if err := file.Close(); err != nil {
		t.Fatal(err)
	}
	allocations := managedSources[2]
	if err := os.WriteFile(filepath.Join(bepinex, allocations.file), append(allocations.header(id), make([]byte, 4096)...), 0600); err != nil {
		t.Fatal(err)
	}
	terminal := observation{SchemaVersion: 2, RunID: id, State: "process-ended", StartedUTC: now, ObservedUTC: now.Add(time.Second)}
	if err := writeJSON(filepath.Join(dir, "linux-observation.json"), terminal); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(dir, "linux-oomd.txt"), []byte("process-group exit proof"), 0600); err != nil {
		t.Fatal(err)
	}
	got, err := recoverInterrupted(root, bepinex)
	if err != nil || got != dir {
		t.Fatalf("failed to restore run: %s %v", got, err)
	}
	z, err := zip.OpenReader(filepath.Join(dir, "Diagnose.zip"))
	if err != nil {
		t.Fatal(err)
	}
	defer z.Close()
	for _, name := range []string{"Speicher-aktuell.jsonl", "windows/Speicher-Mono-Unity.csv", "windows/Mono-Ereignisse.log",
		"windows/Mono-Allokationen.bin", "linux-oomd.txt", "Diagnose-Status.json"} {
		entry, err := z.Open(name)
		if err != nil {
			t.Fatal(err)
		}
		if name == "Diagnose-Status.json" {
			var metadata struct {
				ProcessState string
				DLLConfirmed bool
				Managed      []struct{ Status string }
			}
			if err := json.NewDecoder(entry).Decode(&metadata); err != nil || metadata.ProcessState != "process-ended" ||
				!metadata.DLLConfirmed || len(metadata.Managed) != 3 || !strings.HasPrefix(metadata.Managed[2].Status, "enthalten, unvollstaendig:") {
				t.Fatalf("misleading recovery status: %+v %v", metadata, err)
			}
		}
		entry.Close()
	}
	if next, err := recoverInterrupted(root); next != "" || err != nil {
		t.Fatalf("recovered same run again: %s %v", next, err)
	}
}
