package main

import (
	"archive/zip"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestLogSnapshotYieldsBudgetToCrashDump(t *testing.T) {
	root := t.TempDir()
	path := filepath.Join(root, "Diagnose.zip")
	notes, err := zipEvidence(path, []attachment{
		{name: "windows/crash.dmp", max: 7 * mib, snapshot: make([]byte, 7*mib)},
		{name: "windows/LogOutput-tail.log", max: 2 * mib, tail: true, snapshot: make([]byte, 2*mib)},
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
	if sizes["windows/crash.dmp"] != 7*mib || sizes["windows/LogOutput-tail.log"] != mib || len(notes) != 1 {
		t.Fatalf("the log consumed part of the dump's budget: %v, %v", sizes, notes)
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
