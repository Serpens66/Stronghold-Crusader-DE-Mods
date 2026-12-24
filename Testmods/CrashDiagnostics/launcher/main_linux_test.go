package main

import (
	"archive/zip"
	"errors"
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"slices"
	"testing"
	"time"
)

func TestOOMDMatchesKilledGroupOrAncestorOnly(t *testing.T) {
	const scope = "/user.slice/user-1000.slice/user@1000.service/app.slice/session.scope"
	match := regexp.MustCompile(oomdKillPattern(scope + "/game"))
	for _, line := range []string{
		"systemd-oomd[90]: Killed " + scope + "/game due to memory pressure",
		"systemd-oomd[90]: Killed " + scope + " due to swap used",
	} {
		if !match.MatchString(line) {
			t.Errorf("missed matching event: %s", line)
		}
	}
	for _, line := range []string{
		"Killed " + scope + "-other due to memory pressure for " + scope,
		"Cgroup " + scope + " pressure high",
		"Killed /user.slice due to swap used",
	} {
		if match.MatchString(line) {
			t.Errorf("attributed unrelated event: %s", line)
		}
	}
}

func TestGameExitArchiveKeepsLateDumpAndBothLogs(t *testing.T) {
	home, dir := t.TempDir(), t.TempDir()
	t.Setenv("PATH", t.TempDir()) // Use captured test evidence, never the host journal.
	install := installation{game: filepath.Join(home, "game"), prefix: filepath.Join(home, "prefix")}
	const id = "22cc0cc619b74800b047c478aaa05e60"
	ended := time.Now().UTC().Add(-20 * time.Second)
	run := observation{SchemaVersion: 2, RunID: id, State: "process-ended", StartedUTC: ended.Add(-time.Hour), ObservedUTC: ended, PID: 50}
	bep := filepath.Join(install.game, "BepInEx")
	player := filepath.Join(install.prefix, "drive_c", "users", "steamuser", "AppData", "LocalLow",
		"Firefly Studios", "Stronghold Crusader Definitive Edition", "Player.log")
	dump := filepath.Join(bep, "crashdumps", "SHCDESE-crash-test-pid308-tid9.dmp")
	for path, content := range map[string]string{
		filepath.Join(bep, managedSources[0].file): fmt.Sprintf("%-511s\n", "pid=308,started=2026-12-04T18:05:53Z,run="+id+",utc,monoUsed"),
		filepath.Join(bep, managedSources[1].file): "run=" + id + ",protocol=" + diagnosticProtocol + ",dll=" + diagnosticVersion + "\n",
		filepath.Join(dir, savedBepInExTail):       "BepInEx end",
		filepath.Join(dir, "linux-oomd.txt"):       "matching test journal evidence",
		player:                                     "Unity end",
		dump:                                       "Extender dump",
	} {
		if err := os.MkdirAll(filepath.Dir(path), 0700); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(path, []byte(content), 0600); err != nil {
			t.Fatal(err)
		}
	}
	if err := os.Truncate(dump, 9*mib); err != nil {
		t.Fatal(err)
	}
	for _, path := range []string{dump, player} {
		stamp := ended.Add(8 * time.Second)
		if err := os.Chtimes(path, stamp, stamp); err != nil {
			t.Fatal(err)
		}
	}
	journal, err := reserveMemoryJournal(dir)
	if err != nil {
		t.Fatal(err)
	}
	defer journal.file.Close()
	if err := capture(home, dir, install, run, "", journal, nil); err != nil {
		t.Fatal(err)
	}
	archive, err := zip.OpenReader(filepath.Join(dir, "Diagnose.zip"))
	if err != nil {
		t.Fatal(err)
	}
	defer archive.Close()
	for _, name := range []string{"windows/Speicher-Mono-Unity.csv", "windows/Mono-Ereignisse.log", "windows/LogOutput-tail.log",
		"windows/Player-1.log", "windows/extender/" + filepath.Base(dump), "linux-oomd.txt"} {
		file, err := archive.Open(name)
		if err != nil {
			t.Errorf("missing %s: %v", name, err)
		} else {
			file.Close()
		}
	}
}

func TestCaptureLateCrashFilesAndObservedProtonLog(t *testing.T) {
	home := t.TempDir()
	install := installation{game: filepath.Join(home, "game"), prefix: filepath.Join(home, "prefix"),
		steamRoot: filepath.Join(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")}
	t.Setenv("PROTON_LOG_DIR", "")
	ended := time.Now().UTC().Truncate(time.Second)
	extender := filepath.Join(install.game, "BepInEx", "crashdumps")
	unity := filepath.Join(install.prefix, "drive_c", "users", "steamuser", "AppData", "Local", "Temp",
		"Firefly Studios", "Stronghold Crusader Definitive Edition", "Crashes", "Crash_Test")
	flatpakLog := filepath.Join(home, ".var", "app", "com.valvesoftware.Steam", "steam-"+appID+".log")
	customLog := filepath.Join(home, "custom-log-dir", "steam-"+appID+".log")
	for file, timestamp := range map[string]time.Time{
		filepath.Join(extender, "SHCDESE-crash-test-pid42-tid9.dmp"): ended.Add(time.Second),
		filepath.Join(extender, "SHCDESE-crash-test-pid43-tid9.dmp"): ended.Add(time.Second),
		filepath.Join(unity, "crash.dmp"):                            ended.Add(2 * time.Second),
		filepath.Join(unity, "error.log"):                            ended.Add(8 * time.Second),
		flatpakLog:                                                   ended.Add(-time.Second),
		customLog:                                                    ended.Add(-time.Second),
	} {
		if err := os.MkdirAll(filepath.Dir(file), 0700); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(file, nil, 0600); err != nil {
			t.Fatal(err)
		}
		if err := os.Chtimes(file, timestamp, timestamp); err != nil {
			t.Fatal(err)
		}
	}
	files := freshAttachments(home, install, ended.Add(-time.Minute), ended, ended.Add(3*time.Second), 42, "", customLog)
	for _, name := range []string{
		"windows/extender/SHCDESE-crash-test-pid42-tid9.dmp", "windows/unity-1-1/crash.dmp", "linux/proton-1.log", "linux/proton-3.log",
	} {
		if !slices.ContainsFunc(files, func(f attachment) bool { return f.name == name }) {
			t.Errorf("missing %s from %v", name, files)
		}
	}
	if len(files) != 4 {
		t.Fatalf("included late or unrelated evidence: %v", files)
	}
}

func TestFindSecondSteamLibrary(t *testing.T) {
	home := t.TempDir()
	t.Setenv("XDG_DATA_HOME", filepath.Join(home, "xdg"))
	for _, relative := range []string{".local/share/Steam", ".var/app/com.valvesoftware.Steam/.local/share/Steam"} {
		t.Run(relative, func(t *testing.T) {
			apps := filepath.Join(home, relative, "steamapps")
			library := t.TempDir()
			secondary := filepath.Join(library, "steamapps")
			game := filepath.Join(secondary, "common", "Local Test")
			for _, directory := range []string{game, apps} {
				if err := os.MkdirAll(directory, 0700); err != nil {
					t.Fatal(err)
				}
			}
			vdf := "\"libraryfolders\"\n{\n\"1\"\n{\n\"path\" \"" + library + "\"\n}\n}\n"
			for path, data := range map[string]string{
				filepath.Join(apps, "libraryfolders.vdf"):             vdf,
				filepath.Join(secondary, "appmanifest_"+appID+".acf"): "\"installdir\" \"Local Test\"\n",
				filepath.Join(game, gameExe):                          "",
			} {
				if err := os.WriteFile(path, []byte(data), 0600); err != nil {
					t.Fatal(err)
				}
			}
			defer os.Remove(filepath.Join(apps, "libraryfolders.vdf"))
			found := installations(home)
			if len(found) != 1 || found[0].game != game || found[0].prefix != filepath.Join(secondary, "compatdata", appID, "pfx") {
				t.Fatalf("secondary library not found: %#v", found)
			}
		})
	}
}

func TestObservedProcessNormalAndAbruptExit(t *testing.T) {
	for _, abrupt := range []bool{false, true} {
		name := "normal"
		if abrupt {
			name = "abrupt"
		}
		t.Run(name, func(t *testing.T) {
			dir := t.TempDir()
			duration := "1"
			if abrupt {
				duration = "15"
			}
			child := exec.Command("sleep", duration)
			child.Dir = dir
			child.Args[0] = filepath.Join(dir, gameExe)
			protonLog := filepath.Join(dir, "steam-"+appID+".log")
			protonOutput, err := os.Create(protonLog)
			if err != nil {
				t.Fatal(err)
			}
			defer protonOutput.Close()
			child.Stderr = protonOutput
			if err := child.Start(); err != nil {
				t.Fatal(err)
			}
			defer func() {
				if child.ProcessState == nil {
					_ = child.Process.Kill()
					_ = child.Wait()
				}
			}()
			found, err := gameProcesses([]installation{{game: dir}})
			if err != nil || len(found) != 1 || found[0].PID != child.Process.Pid {
				t.Fatalf("live child not identified: %#v %v", found, err)
			}
			if log := processProtonLog(found[0]); log != protonLog {
				t.Errorf("redirected Proton log not identified: %q", log)
			}
			state, start, err := procStatus(child.Process.Pid)
			if err != nil || processEnded(found[0].Start, start, state, false) {
				t.Fatal("live process was classified as ended")
			}
			var helpers map[int]memberMemory
			sample := sampleMemory(found[0], "", true, &helpers)
			if sample.Game.RSS == nil || sample.Available == nil {
				t.Fatal("the living process and system have no measurable memory data")
			}
			if abrupt {
				if err := child.Process.Kill(); err != nil {
					t.Fatal(err)
				}
			}
			waited := make(chan error, 1)
			go func() { waited <- child.Wait() }()
			select {
			case err := <-waited:
				if (err != nil) != abrupt {
					t.Fatalf("unexpected child result: %v", err)
				}
			case <-time.After(5 * time.Second):
				_ = child.Process.Kill()
				<-waited
				t.Fatal("test child failed to exit")
			}
			state, start, err = procStatus(child.Process.Pid)
			if !processEnded(found[0].Start, start, state, errors.Is(err, os.ErrNotExist)) {
				t.Fatalf("ended child still classified as live: %q %q %v", state, start, err)
			}
		})
	}
}
