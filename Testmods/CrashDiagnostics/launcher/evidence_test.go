package main

import (
	"archive/zip"
	"io"
	"math/rand"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestCrashZipKeepsTextAlongsideAFullSizeDump(t *testing.T) {
	root := t.TempDir()
	path := filepath.Join(root, "Diagnose.zip")
	dump := filepath.Join(root, "crash.dmp")
	file, err := os.Create(dump)
	if err != nil {
		t.Fatal(err)
	}
	// Incompressible data must also fit without evicting the textual evidence.
	_, copyErr := io.CopyN(file, rand.New(rand.NewSource(42)), 24*mib)
	if err := file.Close(); err != nil || copyErr != nil {
		t.Fatalf("dump fixture: %v %v", err, copyErr)
	}
	notes, err := zipEvidence(path, []attachment{
		{path: dump, name: "windows/crash.dmp", max: 24 * mib},
		{name: "windows/excess.dmp", max: mib, snapshot: []byte{1}},
		{name: "windows/LogOutput-tail.log", max: 2 * mib, tail: true, snapshot: make([]byte, 2*mib)},
		{name: "windows/Player-1.log", max: 2 * mib, tail: true, snapshot: make([]byte, 2*mib)},
		{name: "linux-oomd.txt", max: 1024, snapshot: []byte("process group killed")},
	})
	if err != nil {
		t.Fatal(err)
	}
	archive, err := zip.OpenReader(path)
	if err != nil {
		t.Fatal(err)
	}
	defer archive.Close()
	sizes := make(map[string]uint64)
	for _, file := range archive.File {
		sizes[file.Name] = file.UncompressedSize64
	}
	if sizes["windows/crash.dmp"] != 24*mib || sizes["windows/LogOutput-tail.log"] != 2*mib ||
		sizes["windows/Player-1.log"] != 2*mib || sizes["linux-oomd.txt"] == 0 ||
		sizes["windows/excess.dmp"] != 0 || len(notes) != 1 || !strings.Contains(notes[0], "windows/excess.dmp") {
		t.Fatalf("crash archive did not respect independent evidence quotas: %v, %v", sizes, notes)
	}
}

func TestRecoveryFindsCrashEvidenceBeforeFirstPeriodicCheckpoint(t *testing.T) {
	root := t.TempDir()
	now := time.Now().UTC()
	dir, err := nextRunDirectory(root, now)
	if err != nil {
		t.Fatal(err)
	}
	file, err := os.Create(filepath.Join(dir, "memory.journal"))
	if err != nil {
		t.Fatal(err)
	}
	if err := file.Truncate(coreBudget); err != nil {
		file.Close()
		t.Fatal(err)
	}
	if err := file.Close(); err != nil {
		t.Fatal(err)
	}
	run := observation{SchemaVersion: 2, RunID: strings.Repeat("a", 32), PID: 100,
		GameDir: filepath.Join(root, "game"), StartedUTC: now, ObservedUTC: now, State: "process-running"}
	if err := writeJSON(filepath.Join(dir, "linux-observation.json"), run); err != nil {
		t.Fatal(err)
	}
	recovered, err := recoverInterruptedWith(root, func(savedDir string, saved *observation) []attachment {
		if savedDir != dir || saved.RunID != run.RunID || saved.GameDir != run.GameDir || saved.State != "launcher-interrupted" {
			t.Fatalf("the recovery lost the original run identity: %s %+v", savedDir, saved)
		}
		return []attachment{
			{name: "windows/Player-1.log", max: 1024, snapshot: []byte("late crash")},
		}
	})
	if err != nil || recovered != dir {
		t.Fatalf("failed to restore the early run: %s %v", recovered, err)
	}
	archive, err := zip.OpenReader(filepath.Join(dir, "Diagnose.zip"))
	if err != nil {
		t.Fatal(err)
	}
	defer archive.Close()
	log, err := archive.Open("windows/Player-1.log")
	if err != nil {
		t.Fatal(err)
	}
	defer log.Close()
	payload, err := io.ReadAll(log)
	if err != nil || string(payload) != "late crash" {
		t.Fatalf("recovered crash evidence is incorrect: %q, %v", payload, err)
	}
}

func TestProcStatAndVDF(t *testing.T) {
	fields := append([]string{"S"}, make([]string, 18)...)
	for i := 1; i < len(fields); i++ {
		fields[i] = "0"
	}
	fields = append(fields, "12345")
	state, start, ok := processStat("21 (with spaces and ) chars) " + strings.Join(fields, " "))
	if !ok || state != "S" || start != "12345" {
		t.Fatalf("wrong process identity: %q %q %t", state, start, ok)
	}
	if _, _, ok := processStat("21 (exited) Z"); ok {
		t.Fatal("accepted incomplete stat")
	}
	paths := vdfValues("\"path\"\t\t\"/my library/Steam\"\n\"path2\" \"/not-a-library\"", "path")
	if len(paths) != 1 || paths[0] != "/my library/Steam" {
		t.Fatalf("unexpected Steam paths: %v", paths)
	}
}

func TestProcessEndEvidence(t *testing.T) {
	for _, row := range []struct {
		state, start string
		gone, ended  bool
	}{
		{"S", "123", false, false},
		{"T", "123", false, false},
		{"Z", "123", false, true},
		{"R", "321", false, true},
		{"", "", true, true},
		{"", "", false, false},
	} {
		if got := processEnded("123", row.start, row.state, row.gone); got != row.ended {
			t.Errorf("%+v: got process-ended = %v", row, got)
		}
	}
}

func TestSessionIdentityAndCapture(t *testing.T) {
	root := t.TempDir()
	now := time.Now().UTC()
	makeSession := func(name string, started time.Time) string {
		t.Helper()
		dir := filepath.Join(root, name)
		if err := os.Mkdir(dir, 0700); err != nil {
			t.Fatal(err)
		}
		if err := writeJSON(filepath.Join(dir, "session.json"), sessionInfo{1, strings.Repeat("a", 32), 42, started}); err != nil {
			t.Fatal(err)
		}
		return dir
	}
	makeSession("earlier", now.Add(-time.Hour))
	current := makeSession("current", now)
	if path, pid := findSession(root, now.Add(-time.Second), now.Add(time.Second)); path != current || pid != 42 {
		t.Fatalf("wrong session: %s %d", path, pid)
	}
	makeSession("concurrent", now)
	if path, _ := findSession(root, now.Add(-time.Second), now.Add(time.Second)); path != "" {
		t.Fatal("ambiguous sessions were not rejected")
	}

	status := filepath.Join(root, "linux-observation.json")
	for _, state := range []string{"steam-start-requested", "process-running", "process-ended"} {
		if err := writeJSON(status, observation{SchemaVersion: 1, State: state}); err != nil {
			t.Fatal(err)
		}
		output := filepath.Join(root, "snapshot.zip")
		files := append([]attachment{{path: status, name: "linux-observation.json", max: 3000}}, sessionFiles(current)...)
		files = append(files, attachment{path: filepath.Join(root, "missing"), name: "missing.dmp", max: 12})
		notes, err := zipEvidence(output, files)
		if err != nil || len(notes) != 1 || !strings.Contains(notes[0], "missing.dmp") {
			t.Fatalf("snapshot evidence: %v %v", notes, err)
		}
		z, err := zip.OpenReader(output)
		if err != nil {
			t.Fatal(err)
		}
		entry, err := z.Open("linux-observation.json")
		if err != nil {
			z.Close()
			t.Fatal(err)
		}
		entry.Close()
		z.Close()
	}
}
