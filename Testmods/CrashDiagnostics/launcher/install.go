package main

import (
	"archive/zip"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strings"
)

const (
	diagnosticPlugin = "CrashDiagnostics_Serp"
	installerWorkDir = ".CrashDiagnostics-install"
	installLimit     = 24 * 1024 * 1024
)

// Set to Base64 by the Go source generated from the matching build's plugin files.
var diagnosticPayload string

var diagnosticBinaries = []string{
	"CrashDiagnostics.dll", "CrashDiagnostics.pdb",
	"CrashDiagnostics.Native.dll", "CrashDiagnostics.Native.pdb",
	"CrashDiagnostics.Collector.exe", "CrashDiagnostics.Collector.pdb",
}

func diagnosticEntries(payload string) ([]*zip.File, error) {
	archive, err := zip.NewReader(strings.NewReader(payload), int64(len(payload)))
	if err != nil {
		return nil, err
	}
	allowed := map[string]bool{"info.json": true, "Installation.txt": true}
	for _, name := range diagnosticBinaries {
		allowed[name] = true
	}
	var total uint64
	var manifest *zip.File
	var managed, native bool
	for _, entry := range archive.File {
		name := entry.Name
		if !allowed[name] || !entry.Mode().IsRegular() || entry.UncompressedSize64 > installLimit-total {
			return nil, fmt.Errorf("ungueltiger Paketeintrag: %q", name)
		}
		delete(allowed, name)
		total += entry.UncompressedSize64
		switch name {
		case "CrashDiagnostics.dll":
			managed = entry.UncompressedSize64 > 0
		case "CrashDiagnostics.Native.dll":
			native = entry.UncompressedSize64 > 0
		case "info.json":
			manifest = entry
		}
	}
	if !managed || !native || manifest == nil || manifest.UncompressedSize64 > 4096 {
		return nil, errors.New("Diagnose-DLL oder Paketinformationen fehlen")
	}
	reader, err := manifest.Open()
	if err != nil {
		return nil, err
	}
	defer reader.Close()
	data, err := io.ReadAll(io.LimitReader(reader, 4097))
	if err != nil {
		return nil, err
	}
	var identity struct{ GUID, Version string }
	if json.Unmarshal(data, &identity) != nil || identity.GUID != diagnosticPlugin || identity.Version != diagnosticVersion {
		return nil, fmt.Errorf("Starter und eingebautes Diagnosepaket passen nicht zusammen (erwartet %s)", diagnosticVersion)
	}
	return archive.File, nil
}

func directoryPresent(path string) (bool, error) {
	info, err := os.Lstat(path)
	if errors.Is(err, os.ErrNotExist) {
		return false, nil
	}
	if err != nil {
		return false, err
	}
	if !info.IsDir() || info.Mode()&os.ModeSymlink != 0 {
		return false, fmt.Errorf("%s ist kein regulaerer Ordner", path)
	}
	return true, nil
}

func writeDiagnosticEntry(dir string, entry *zip.File) error {
	reader, err := entry.Open()
	if err != nil {
		return err
	}
	defer reader.Close()
	file, err := os.OpenFile(filepath.Join(dir, entry.Name), os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0644)
	if err != nil {
		return err
	}
	written, copyErr := io.Copy(file, io.LimitReader(reader, int64(entry.UncompressedSize64)+1))
	if copyErr == nil && written != int64(entry.UncompressedSize64) {
		copyErr = fmt.Errorf("Dateigroesse passt nicht: %s", entry.Name)
	}
	return errors.Join(copyErr, file.Close())
}

func restoreDiagnosticInstall(work, target string) error {
	entries, err := os.ReadDir(work)
	if err != nil {
		return err
	}
	for _, entry := range entries {
		if !entry.IsDir() || (entry.Name() != "next" && entry.Name() != "previous") {
			return fmt.Errorf("unerwartete Datei im Diagnose-Installationsordner: %s", entry.Name())
		}
	}
	installed, err := directoryPresent(target)
	if err != nil {
		return err
	}
	previous := filepath.Join(work, "previous")
	hasBackup, err := directoryPresent(previous)
	if err != nil {
		return err
	}
	if hasBackup && !installed {
		if err := os.Rename(previous, target); err != nil {
			return err
		}
	} else if hasBackup {
		if err := os.RemoveAll(previous); err != nil {
			return err
		}
	}
	return os.RemoveAll(filepath.Join(work, "next"))
}

func removeLooseDiagnosticFiles(plugins string) error {
	entries, err := os.ReadDir(plugins)
	if err != nil {
		return err
	}
	for _, entry := range entries {
		for _, name := range diagnosticBinaries {
			if strings.EqualFold(entry.Name(), name) {
				if entry.IsDir() {
					return fmt.Errorf("alte Diagnose-Datei ist ein Ordner: %s", entry.Name())
				}
				if err := os.Remove(filepath.Join(plugins, entry.Name())); err != nil {
					return err
				}
				break
			}
		}
	}
	return nil
}

func installDiagnostic(game string) error {
	if len(diagnosticPayload) > base64.StdEncoding.EncodedLen(installLimit) {
		return errors.New("eingebautes Diagnosepaket ist zu gross")
	}
	payload, err := base64.StdEncoding.DecodeString(diagnosticPayload)
	if err != nil {
		return fmt.Errorf("eingebautes Diagnosepaket kann nicht gelesen werden: %w", err)
	}
	return installDiagnosticPayload(game, string(payload))
}

func installDiagnosticPayload(game, payload string) error {
	entries, err := diagnosticEntries(payload)
	if err != nil {
		return fmt.Errorf("Diagnosepaket %s ist ungueltig: %w", diagnosticVersion, err)
	}
	bepinex := filepath.Join(game, "BepInEx")
	plugins := filepath.Join(bepinex, "plugins")
	for _, path := range []string{bepinex, plugins} {
		present, err := directoryPresent(path)
		if err != nil {
			return err
		}
		if !present {
			return errors.New("BepInEx fehlt. Bitte zuerst dein normales Modpack installieren")
		}
	}
	work := filepath.Join(bepinex, installerWorkDir)
	present, err := directoryPresent(work)
	if err != nil {
		return err
	}
	if !present {
		if err := os.Mkdir(work, 0755); err != nil {
			return err
		}
	}
	defer os.Remove(work)
	target := filepath.Join(plugins, diagnosticPlugin)
	if err := restoreDiagnosticInstall(work, target); err != nil {
		return err
	}
	next, previous := filepath.Join(work, "next"), filepath.Join(work, "previous")
	if err := os.Mkdir(next, 0755); err != nil {
		return err
	}
	defer os.RemoveAll(next)
	for _, entry := range entries {
		if err := writeDiagnosticEntry(next, entry); err != nil {
			return err
		}
	}
	installed, err := directoryPresent(target)
	if err != nil {
		return err
	}
	if installed {
		if err := os.Rename(target, previous); err != nil {
			return err
		}
	}
	if err := os.Rename(next, target); err != nil {
		if installed {
			return errors.Join(err, os.Rename(previous, target))
		}
		return err
	}
	if err := os.RemoveAll(previous); err != nil {
		return err
	}
	return removeLooseDiagnosticFiles(plugins)
}
