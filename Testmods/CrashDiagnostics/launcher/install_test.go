package main

import (
	"archive/zip"
	"bytes"
	"encoding/base64"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func testDiagnosticPayload(t *testing.T, version, extra string) string {
	t.Helper()
	files := []struct{ name, content string }{
		{"CrashDiagnostics.dll", "matching managed diagnostic"},
		{"CrashDiagnostics.Native.dll", "matching native diagnostic"},
		{"info.json", fmt.Sprintf(`{"GUID":%q,"Version":%q}`, diagnosticPlugin, version)},
	}
	if extra != "" {
		files = append(files, struct{ name, content string }{extra, "unexpected"})
	}
	var data bytes.Buffer
	archive := zip.NewWriter(&data)
	for _, file := range files {
		header := &zip.FileHeader{Name: file.name, Method: zip.Store}
		header.SetMode(0644)
		entry, err := archive.CreateHeader(header)
		if err != nil {
			t.Fatal(err)
		}
		if _, err := entry.Write([]byte(file.content)); err != nil {
			t.Fatal(err)
		}
	}
	if err := archive.Close(); err != nil {
		t.Fatal(err)
	}
	return data.String()
}

func makeInstallerFixture(t *testing.T) (game, plugins, target string) {
	t.Helper()
	game = t.TempDir()
	plugins = filepath.Join(game, "BepInEx", "plugins")
	target = filepath.Join(plugins, diagnosticPlugin)
	if err := os.MkdirAll(target, 0755); err != nil {
		t.Fatal(err)
	}
	writeFixture(t, filepath.Join(target, "CrashDiagnostics.dll"), "previous managed diagnostic")
	return
}

func writeFixture(t *testing.T, path, value string) {
	t.Helper()
	if err := os.WriteFile(path, []byte(value), 0644); err != nil {
		t.Fatal(err)
	}
}

func checkFile(t *testing.T, path, value string) {
	t.Helper()
	data, err := os.ReadFile(path)
	if err != nil || string(data) != value {
		t.Fatalf("%s: wanted %q, got %q (%v)", path, value, data, err)
	}
}

func checkAbsent(t *testing.T, path string) {
	t.Helper()
	if _, err := os.Lstat(path); !os.IsNotExist(err) {
		t.Fatalf("expected absence of %s, got %v", path, err)
	}
}

func TestDiagnosticInstallerReplacesOldPackage(t *testing.T) {
	game, plugins, target := makeInstallerFixture(t)
	writeFixture(t, filepath.Join(target, "CrashDiagnostics.Collector.exe"), "obsolete")
	writeFixture(t, filepath.Join(plugins, "crashdiagnostics.dll"), "loose duplicate")
	writeFixture(t, filepath.Join(plugins, "OtherMod.dll"), "keep this plugin")
	writeFixture(t, filepath.Join(game, "BepInEx", "CrashDiagnostics.Memory.csv"), "keep previous evidence")
	originalPayload := diagnosticPayload
	t.Cleanup(func() { diagnosticPayload = originalPayload })
	diagnosticPayload = base64.StdEncoding.EncodeToString([]byte(testDiagnosticPayload(t, diagnosticVersion, "")))
	for i := 0; i < 2; i++ {
		if err := installDiagnostic(game); err != nil {
			t.Fatal(err)
		}
		checkFile(t, filepath.Join(target, "CrashDiagnostics.dll"), "matching managed diagnostic")
		checkFile(t, filepath.Join(target, "CrashDiagnostics.Native.dll"), "matching native diagnostic")
		checkFile(t, filepath.Join(plugins, "OtherMod.dll"), "keep this plugin")
		checkFile(t, filepath.Join(game, "BepInEx", "CrashDiagnostics.Memory.csv"), "keep previous evidence")
		checkAbsent(t, filepath.Join(target, "CrashDiagnostics.Collector.exe"))
		checkAbsent(t, filepath.Join(plugins, "crashdiagnostics.dll"))
		checkAbsent(t, filepath.Join(game, "BepInEx", installerWorkDir))
	}
}

func TestDiagnosticInstallerRejectsInvalidPayloadBeforeReplacement(t *testing.T) {
	for name, payload := range map[string]string{
		"old manifest version": testDiagnosticPayload(t, "0.1.4", ""),
		"duplicate file":       testDiagnosticPayload(t, diagnosticVersion, "CrashDiagnostics.dll"),
		"unscoped path":        testDiagnosticPayload(t, diagnosticVersion, "../OtherMod.dll"),
		"broken written entry": strings.Replace(testDiagnosticPayload(t, diagnosticVersion, ""), "matching managed diagnostic", "corrupt! managed diagnostic", 1),
	} {
		t.Run(name, func(t *testing.T) {
			game, plugins, target := makeInstallerFixture(t)
			if err := installDiagnosticPayload(game, payload); err == nil {
				t.Fatal("accepted invalid embedded ZIP")
			}
			checkFile(t, filepath.Join(target, "CrashDiagnostics.dll"), "previous managed diagnostic")
			checkAbsent(t, filepath.Join(plugins, "OtherMod.dll"))
			checkAbsent(t, filepath.Join(game, "BepInEx", installerWorkDir))
		})
	}
}

func TestDiagnosticInstallerRecoversInterruptedSwap(t *testing.T) {
	game, _, target := makeInstallerFixture(t)
	work := filepath.Join(game, "BepInEx", installerWorkDir)
	if err := os.MkdirAll(filepath.Join(work, "next"), 0755); err != nil {
		t.Fatal(err)
	}
	if err := os.Rename(target, filepath.Join(work, "previous")); err != nil {
		t.Fatal(err)
	}
	corrupt := strings.Replace(testDiagnosticPayload(t, diagnosticVersion, ""), "matching managed diagnostic", "corrupt! managed diagnostic", 1)
	if err := installDiagnosticPayload(game, corrupt); err == nil {
		t.Fatal("accepted invalid embedded ZIP")
	}
	checkFile(t, filepath.Join(target, "CrashDiagnostics.dll"), "previous managed diagnostic")
	checkAbsent(t, work)
	if err := installDiagnosticPayload(game, testDiagnosticPayload(t, diagnosticVersion, "")); err != nil {
		t.Fatal(err)
	}
	checkFile(t, filepath.Join(target, "CrashDiagnostics.dll"), "matching managed diagnostic")
	checkAbsent(t, work)
}

func TestDiagnosticInstallerDoesNotFollowLinkedDirectory(t *testing.T) {
	game, plugins, target := makeInstallerFixture(t)
	outside := t.TempDir()
	writeFixture(t, filepath.Join(outside, "CrashDiagnostics.dll"), "outside game directory")
	if err := os.Rename(target, filepath.Join(plugins, "unrelated")); err != nil {
		t.Fatal(err)
	}
	if err := os.Symlink(outside, target); err != nil {
		t.Skipf("symlink creation unavailable: %v", err)
	}
	if err := installDiagnosticPayload(game, testDiagnosticPayload(t, diagnosticVersion, "")); err == nil {
		t.Fatal("accepted a linked installation directory")
	}
	checkFile(t, filepath.Join(outside, "CrashDiagnostics.dll"), "outside game directory")
}
