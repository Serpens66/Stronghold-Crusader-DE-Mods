package main

import (
	"archive/zip"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestSettingsArchiveKeepsLatestCompleteBlockAfterRotationAndRecovery(t *testing.T) {
	root, game := t.TempDir(), t.TempDir()
	now := time.Now().UTC()
	dir, err := nextRunDirectory(root, now)
	if err != nil {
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
	const header = "[Message:   BepInEx] BepInEx 5 - Stronghold Crusader Definitive Edition\n"
	const prefix = "[Info   : APIShared] [2026-12-07 19:49:14.247] "
	begin := func(session, count int) string {
		return fmt.Sprintf("%sMODSETTINGS_BEGIN {\"schema\":1,\"session\":%d,\"mods\":%d}\n", prefix, session, count)
	}
	row := func(session int, mod, value string) string {
		return fmt.Sprintf("%sMODSETTINGS {\"schema\":1,\"session\":%d,\"mod\":%q,\"player\":{\"example\":%q}}\n",
			prefix, session, mod, value)
	}
	path := filepath.Join(game, "LogOutput.log")
	if err := os.WriteFile(path, []byte(header+begin(99, 1)+row(99, "PreviousRun", "old")), 0600); err != nil {
		t.Fatal(err)
	}
	log := &gameLogEvidence{path: path, settingsDir: dir, store: store, start: rememberLog(path)}
	appendLog := func(text string) {
		t.Helper()
		file, err := os.OpenFile(path, os.O_APPEND|os.O_WRONLY, 0600)
		if err != nil {
			t.Fatal(err)
		}
		_, err = file.WriteString(text)
		file.Close()
		if err != nil {
			t.Fatal(err)
		}
	}
	appendLog(header + begin(1, 1) + row(1, "FirstMission", "first"))
	long := row(2, "ExtendedData_Serp", strings.Repeat("x", 21*1024))
	mod := row(2, "BugfixesAndQoL_Serp", "client value")
	appendLog(begin(2, 2) + long + row(1, "WrongSession", "wrong") + long + "[Warning: APIShared] MODSETTINGS_READ_FAILED example\n")
	log.read()
	original, err := os.ReadFile(filepath.Join(dir, settingsLogName))
	if err != nil || !strings.Contains(string(original), "FirstMission") || !log.settingsIncomplete {
		t.Fatalf("duplicate/mismatched rows committed an incomplete block: %v", err)
	}
	appendLog(mod + begin(3, 2) + row(3, "Incomplete", "discard") + strings.Repeat("irrelevant log spam\n", 120000))
	if !log.readForCapture() {
		t.Fatal("buffered log was not drained")
	}
	want := begin(2, 2) + long + mod
	if tail := log.tail(); long == "" || strings.Contains(string(tail), "ExtendedData_Serp") {
		t.Fatal("fixture did not push the settings block out of the BepInEx tail")
	}
	if err := os.Rename(path, path+".old"); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(path, []byte(header+begin(1, 1)+row(1, "DifferentProcess", "wrong")), 0600); err != nil {
		t.Fatal(err)
	}
	log.read()
	run := observation{SchemaVersion: 2, RunID: strings.Repeat("a", 32), State: "process-running", PID: 50}
	if err := checkpointRecovery(dir, run, &memoryJournal{file: store}, log); err != nil {
		t.Fatal(err)
	}
	for _, mode := range []string{"normal", "recovery"} {
		name := filepath.Join(dir, "Diagnose-Test.zip")
		if mode == "normal" {
			_, err = zipEvidenceBounded(name, nil, finalArchiveLimit, log.export)
		} else {
			name = filepath.Join(dir, "Diagnose.zip")
			_, err = recoverInterrupted(root)
		}
		if err != nil {
			t.Fatal(err)
		}
		z, err := zip.OpenReader(name)
		if err != nil {
			t.Fatal(err)
		}
		entry, err := z.Open(settingsLogName)
		if err != nil {
			z.Close()
			t.Fatal(err)
		}
		got, err := io.ReadAll(entry)
		entry.Close()
		z.Close()
		if err != nil || string(got) != want {
			t.Fatalf("%s archive has wrong settings block: bytes=%d error=%v", mode, len(got), err)
		}
	}
}
