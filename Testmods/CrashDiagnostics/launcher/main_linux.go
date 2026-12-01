package main

import (
	"archive/zip"
	"bufio"
	"context"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"runtime/debug"
	"slices"
	"strconv"
	"strings"
	"syscall"
	"time"
)

const launcherTitle = "Stronghold Crusader mit Diagnose starten"

type installation struct {
	game, prefix, steamRoot string
}

func canonical(path string) string {
	if resolved, err := filepath.EvalSymlinks(path); err == nil {
		return resolved
	}
	return filepath.Clean(path)
}

func installations(home string) []installation {
	steamRoots := []string{filepath.Join(home, ".steam", "steam"), filepath.Join(home, ".steam", "root"),
		filepath.Join(home, ".local", "share", "Steam"),
		filepath.Join(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")}
	if data := os.Getenv("XDG_DATA_HOME"); filepath.IsAbs(data) {
		steamRoots = append(steamRoots, filepath.Join(data, "Steam"))
	}
	seen := make(map[string]bool)
	var result []installation
	for _, root := range steamRoots {
		libraries := []string{root}
		if data, err := readSmall(filepath.Join(canonical(root), "steamapps", "libraryfolders.vdf"), 2*mib); err == nil {
			libraries = append(libraries, vdfValues(string(data), "path")...)
		}
		for _, library := range libraries {
			if !filepath.IsAbs(library) {
				continue
			}
			apps := filepath.Join(canonical(library), "steamapps")
			data, err := readSmall(filepath.Join(apps, "appmanifest_"+appID+".acf"), 256*1024)
			if err != nil {
				continue
			}
			values := vdfValues(string(data), "installdir")
			if len(values) != 1 || values[0] == ".." || values[0] == "." || filepath.Base(values[0]) != values[0] {
				continue
			}
			game := canonical(filepath.Join(apps, "common", values[0]))
			info, err := os.Stat(filepath.Join(game, gameExe))
			if err != nil || !info.Mode().IsRegular() || seen[game] {
				continue
			}
			seen[game] = true
			result = append(result, installation{game, filepath.Join(apps, "compatdata", appID, "pfx"), canonical(root)})
		}
	}
	return result
}

func procStatus(pid int) (state, start string, err error) {
	data, err := os.ReadFile(filepath.Join("/proc", strconv.Itoa(pid), "stat"))
	if err != nil {
		return "", "", err
	}
	state, start, valid := processStat(string(data))
	if !valid {
		return "", "", errors.New("ungueltiger /proc-Status")
	}
	return state, start, nil
}

func mappedExecutable(procRoot, exe string) bool {
	maps, err := os.Open(filepath.Join(procRoot, "maps"))
	if err != nil {
		return false
	}
	defer maps.Close()
	scanner := bufio.NewScanner(io.LimitReader(maps, 2*mib))
	for scanner.Scan() {
		line := scanner.Text()
		if i := strings.IndexByte(line, '/'); i >= 0 && line[i:] == exe {
			return true
		}
	}
	return false
}

func gameProcesses(installs []installation) ([]process, error) {
	entries, err := os.ReadDir("/proc")
	if err != nil {
		return nil, err
	}
	var found []process
	for _, entry := range entries {
		pid, err := strconv.Atoi(entry.Name())
		if err != nil || !entry.IsDir() {
			continue
		}
		procRoot := filepath.Join("/proc", entry.Name())
		info, err := entry.Info()
		if err != nil || info.Sys().(*syscall.Stat_t).Uid != uint32(os.Getuid()) {
			continue
		}
		args, err := os.ReadFile(filepath.Join(procRoot, "cmdline"))
		if err != nil {
			continue
		}
		argv0 := strings.Trim(strings.SplitN(string(args), "\x00", 2)[0], "\"")
		argv0 = strings.ReplaceAll(argv0, "\\", "/")
		if !strings.EqualFold(filepath.Base(argv0), gameExe) {
			continue
		}
		state, start, err := procStatus(pid)
		if err != nil || state == "Z" || state == "X" {
			continue
		}
		cwd, _ := os.Readlink(filepath.Join(procRoot, "cwd"))
		for _, install := range installs {
			exe := filepath.Join(install.game, gameExe)
			if canonical(cwd) == install.game || argv0 == exe || mappedExecutable(procRoot, exe) {
				if nextState, nextStart, err := procStatus(pid); err == nil && nextStart == start && nextState != "Z" && nextState != "X" {
					found = append(found, process{pid, start, state, install.game})
				}
				break
			}
		}
	}
	return found, nil
}

func openTarget(target string) error {
	for _, command := range [][]string{{"xdg-open", target}, {"gio", "open", target}} {
		opener := exec.Command(command[0], command[1:]...)
		if err := opener.Start(); err != nil {
			continue
		}
		exited := make(chan error, 1)
		go func() { exited <- opener.Wait() }()
		select {
		case err := <-exited:
			if err == nil {
				return nil
			}
		case <-time.After(300 * time.Millisecond):
			return nil
		}
	}
	return fmt.Errorf("Dateimanager bzw. Steam-Link konnte nicht geoeffnet werden: %s", target)
}

func showError(message string) {
	fmt.Fprintln(os.Stderr, message)
	for _, command := range [][]string{{"zenity", "--error", "--title", launcherTitle, "--text", message},
		{"kdialog", "--title", launcherTitle, "--error", message}, {"notify-send", launcherTitle, message}} {
		if err := exec.Command(command[0], command[1:]...).Run(); err == nil {
			return
		}
	}
}

func processProtonLog(game process) string {
	root := filepath.Join("/proc", strconv.Itoa(game.PID))
	for _, fd := range []string{"2", "1"} {
		path, err := os.Readlink(filepath.Join(root, "fd", fd))
		if err != nil || !filepath.IsAbs(path) || filepath.Base(path) != "steam-"+appID+".log" {
			continue
		}
		state, start, err := procStatus(game.PID)
		if err == nil && start == game.Start && !processEnded(game.Start, start, state, false) {
			return path
		}
	}
	return ""
}

func freshAttachments(home string, install installation, since, observedUntil, crashFilesUntil time.Time, windowsPID int, session, processLog string) []attachment {
	files := sessionFiles(session)
	logName := "steam-" + appID + ".log"
	proton := []string{processLog, filepath.Join(home, logName)}
	flatpakHome := canonical(filepath.Join(home, ".var", "app", "com.valvesoftware.Steam"))
	if strings.HasPrefix(install.steamRoot, flatpakHome+string(filepath.Separator)) {
		proton = append(proton, filepath.Join(flatpakHome, logName))
	}
	if dir := os.Getenv("PROTON_LOG_DIR"); filepath.IsAbs(dir) {
		proton = append(proton, filepath.Join(dir, "steam-"+appID+".log"))
	}
	seen := make(map[string]bool)
	add := func(path, name string, limit int64, tail bool, until time.Time) {
		if path == "" || seen[path] || len(files) >= 200 {
			return
		}
		info, err := os.Lstat(path)
		if err == nil && info.Mode().IsRegular() && !info.ModTime().Before(since) && !info.ModTime().After(until) {
			seen[path] = true
			files = append(files, attachment{path: path, name: name, max: limit, tail: tail})
		}
	}
	for i, file := range proton {
		add(file, fmt.Sprintf("linux/proton-%d.log", i+1), 2*mib, true, observedUntil)
	}
	extender := filepath.Join(install.game, "BepInEx", "crashdumps")
	entries, _ := os.ReadDir(extender)
	for _, entry := range entries {
		name := entry.Name()
		if windowsPID > 0 && strings.HasPrefix(name, "SHCDESE-crash-") &&
			strings.Contains(name, fmt.Sprintf("-pid%d-tid", windowsPID)) &&
			(strings.HasSuffix(name, ".dmp") || strings.HasSuffix(name, ".log")) {
			if session != "" {
				if info, err := os.Stat(filepath.Join(session, "extender", name)); err == nil && info.Mode().IsRegular() {
					continue
				}
			}
			add(filepath.Join(extender, name), "windows/extender/"+name, 24*mib, false, crashFilesUntil)
		}
	}
	users, _ := os.ReadDir(filepath.Join(install.prefix, "drive_c", "users"))
	for i, user := range users {
		if !user.IsDir() {
			continue
		}
		profile := filepath.Join(install.prefix, "drive_c", "users", user.Name(), "AppData")
		player := filepath.Join(profile, "LocalLow", "Firefly Studios", "Stronghold Crusader Definitive Edition", "Player.log")
		add(player, fmt.Sprintf("windows/Player-%d.log", i+1), 12*mib, true, observedUntil)
		crashes := filepath.Join(profile, "Local", "Temp", "Firefly Studios", "Stronghold Crusader Definitive Edition", "Crashes")
		dirs, _ := os.ReadDir(crashes)
		for j, dir := range dirs {
			if !dir.IsDir() || !strings.HasPrefix(dir.Name(), "Crash_") {
				continue
			}
			for _, name := range []string{"crash.dmp", "error.log", "Player.log"} {
				add(filepath.Join(crashes, dir.Name(), name), fmt.Sprintf("windows/unity-%d-%d/%s", i+1, j+1, name), 24*mib, false, crashFilesUntil)
			}
		}
	}
	return files
}

func collectCoreMetadata(dir string, run observation) bool {
	if run.PID == 0 {
		return false
	}
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	bootID, err := os.ReadFile("/proc/sys/kernel/random/boot_id")
	if err != nil {
		return false
	}
	cmd := exec.CommandContext(ctx, "coredumpctl", "--no-pager", "--since=@"+strconv.FormatInt(run.StartedUTC.Unix(), 10),
		"--until=@"+strconv.FormatInt(run.ObservedUTC.Unix()+5, 10), "info", strconv.Itoa(run.PID),
		"_BOOT_ID="+strings.ReplaceAll(strings.TrimSpace(string(bootID)), "-", ""),
		"COREDUMP_UID="+strconv.Itoa(os.Getuid()))
	cmd.Env = append(os.Environ(), "LC_ALL=C")
	pipe, err := cmd.StdoutPipe()
	if err != nil || cmd.Start() != nil {
		return false
	}
	data, readErr := io.ReadAll(io.LimitReader(pipe, 256*1024))
	pipe.Close()
	if cmd.Wait() != nil || readErr != nil || len(data) == 0 {
		return false
	}
	return os.WriteFile(filepath.Join(dir, "linux-crash.txt"), data, 0600) == nil
}

func collectKernelMessages(dir string, run observation) bool {
	if run.PID <= 0 {
		return false
	}
	pattern := kernelPIDPattern(run.PID)
	match := regexp.MustCompile(pattern)
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, "journalctl", "--no-pager", "--boot", "--dmesg",
		"--since=@"+strconv.FormatInt(run.StartedUTC.Unix(), 10),
		"--until=@"+strconv.FormatInt(run.ObservedUTC.Unix()+1, 10),
		"--grep="+pattern, "--reverse", "--lines=256")
	pipe, err := cmd.StdoutPipe()
	if err != nil || cmd.Start() != nil {
		return false
	}
	bounded := &io.LimitedReader{R: pipe, N: 512 * 1024}
	scanner := bufio.NewScanner(bounded)
	var matched strings.Builder
	const limit = 256 * 1024
	const truncated = "\nWeitere Kernelmeldungen wurden durch das Aufnahmelimit ausgelassen.\n"
	capped := false
	for scanner.Scan() {
		line := scanner.Text()
		if !match.MatchString(line) {
			continue
		}
		if matched.Len()+len(line)+1 > limit-len(truncated) {
			capped = true
			break
		}
		matched.WriteString(line)
		matched.WriteByte('\n')
	}
	pipe.Close()
	waitErr := cmd.Wait()
	if matched.Len() == 0 {
		return false
	}
	if capped || bounded.N == 0 || waitErr != nil || scanner.Err() != nil {
		matched.WriteString(truncated)
	}
	return os.WriteFile(filepath.Join(dir, "linux-kernel.txt"), []byte(matched.String()), 0600) == nil
}

func collectOOMMessages(dir string, run observation) bool {
	if run.Scope == "" {
		return false
	}
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, "journalctl", "--no-pager", "--boot", "--unit=systemd-oomd.service",
		"--since=@"+strconv.FormatInt(run.StartedUTC.Unix(), 10),
		"--until=@"+strconv.FormatInt(run.ObservedUTC.Add(5*time.Second).Unix(), 10),
		"--grep="+regexp.QuoteMeta(filepath.Base(run.Scope)), "--lines=512")
	pipe, err := cmd.StdoutPipe()
	if err != nil || cmd.Start() != nil {
		return false
	}
	var matched strings.Builder
	scanner := bufio.NewScanner(io.LimitReader(pipe, 512*1024))
	scope := filepath.Base(run.Scope)
	for scanner.Scan() {
		line := scanner.Text()
		if strings.Contains(line, scope) && matched.Len()+len(line)+1 <= 128*1024 {
			matched.WriteString(line)
			matched.WriteByte('\n')
		}
	}
	pipe.Close()
	waitErr := cmd.Wait()
	return waitErr == nil && scanner.Err() == nil && matched.Len() > 0 &&
		os.WriteFile(filepath.Join(dir, "linux-oomd.txt"), []byte(matched.String()), 0600) == nil
}

func capture(home, dir string, install installation, run observation, processLog string, journal *memoryJournal, gameLog *gameLogEvidence, traceBefore memoryTraceStart) error {
	session, windowsPID := findSession(filepath.Join(install.game, "BepInEx", "CrashDiagnostics"), run.StartedUTC, run.ObservedUTC)
	run.Session = filepath.Base(session)
	if session == "" {
		run.Session = ""
		run.Notes = append(run.Notes, "Keine eindeutig zugeordnete CrashDiagnostics-Sitzung gefunden.")
	}
	if gameLog != nil {
		if !gameLog.readForCapture() {
			run.Notes = append(run.Notes, "BepInEx-Log ist am Ende unvollstaendig gelesen. Ungepruefte Zeilen wurden ausgelassen.")
		}
		if windowsPID == 0 {
			windowsPID = gameLog.windowsPID
		}
		run.Role, run.LatestDiagnostic, run.LogEvidenceOmitted = gameLog.role, gameLog.phase, gameLog.omitted
		run.ManagedShutdown = gameLog.managedShutdown
		if !gameLog.sawHeader {
			run.Notes = append(run.Notes, "Kein eindeutig neuer BepInEx-Start im beobachteten Log.")
		}
	}
	files := []attachment{{path: filepath.Join(dir, "linux-observation.json"), name: "linux-observation.json", max: 64 * 1024}}
	memoryTrace := filepath.Join(install.game, "BepInEx", "CrashDiagnostics.Memory.csv")
	trace := captureMemoryTrace(memoryTrace, traceBefore, windowsPID, run)
	if len(trace) == 0 && existsRegular(memoryTrace) {
		run.Notes = append(run.Notes, "Mono-/Unity-Speicherdatei konnte diesem Lauf nicht sicher zugeordnet werden.")
	}
	if run.State == "process-ended" {
		hasCore := collectCoreMetadata(dir, run)
		hasKernel := collectKernelMessages(dir, run)
		hasOOM := collectOOMMessages(dir, run)
		if hasCore {
			files = append(files, attachment{path: filepath.Join(dir, "linux-crash.txt"), name: "linux-crash.txt", max: 256 * 1024})
		} else {
			run.Notes = append(run.Notes, "Kein lesbarer Linux-Coredump-Datensatz fuer diesen PID und Zeitraum.")
		}
		if hasKernel {
			files = append(files, attachment{path: filepath.Join(dir, "linux-kernel.txt"), name: "linux-kernel.txt", max: 256 * 1024})
		}
		if hasOOM {
			files = append(files, attachment{path: filepath.Join(dir, "linux-oomd.txt"), name: "linux-oomd.txt", max: 128 * 1024})
		} else {
			run.Notes = append(run.Notes, "Keine lesbare passende systemd-oomd-Meldung; fehlende Journalrechte oder Treffer sind moeglich.")
		}
		if !hasCore && !hasKernel && !hasOOM && !run.ManagedShutdown {
			run.Notes = append(run.Notes, "Keine Belege fuer die Ursache des Linux-Prozessendes gefunden.")
		}
	}
	crashFilesUntil := run.ObservedUTC
	if run.State == "process-ended" {
		// An independent crash handler can finish after the game process exits.
		crashFilesUntil = minTime(time.Now().UTC(), run.ObservedUTC.Add(10*time.Second))
	}
	var all []attachment
	if run.State != "process-running" && freeBytes(dir) >= optionalFree {
		all = freshAttachments(home, install, run.StartedUTC, run.ObservedUTC, crashFilesUntil, windowsPID, session, processLog)
		if gameLog != nil && gameLog.sawHeader {
			logTail := gameLog.tail()
			if len(logTail) == 0 {
				run.Notes = append(run.Notes, "BepInEx-Logauszug konnte dem beobachteten Start nicht sicher zugeordnet werden.")
			} else {
				all = append(all, attachment{name: "windows/LogOutput-tail.log", max: 2 * mib, tail: true, snapshot: logTail})
			}
		}
		slices.SortStableFunc(all, func(a, b attachment) int {
			priority := func(name string) int {
				if strings.HasSuffix(name, ".dmp") || strings.HasSuffix(name, "error.log") ||
					strings.Contains(name, "/extender/") || strings.HasSuffix(name, "/report.txt") {
					return 0
				}
				if name == "windows/LogOutput-tail.log" {
					return 1
				}
				if strings.HasPrefix(name, "linux/proton-") {
					return 2
				}
				return 3
			}
			return priority(a.name) - priority(b.name)
		})
	} else if run.State != "process-running" {
		run.Notes = append(run.Notes, "Optionale Anhaenge wegen wenig freiem Plattenplatz ausgelassen.")
	}
	if run.State != "process-running" && !slices.ContainsFunc(all, func(file attachment) bool { return strings.HasPrefix(file.name, "linux/proton-") }) {
		run.Notes = append(run.Notes, "Kein Proton-Log fuer diesen Lauf vorhanden.")
	}
	if err := writeJSON(files[0].path, run); err != nil {
		return err
	}
	name := "Diagnose.zip"
	if run.State == "process-running" {
		name = "Diagnose-Spiel-laeuft.zip"
	}
	if session != "" {
		for _, name := range []string{"startup-network.log", "inventory.json", "session.json"} {
			path := filepath.Join(session, name)
			if info, err := os.Lstat(path); err == nil && info.Mode().IsRegular() {
				files = append(files, attachment{path: path, name: "windows/" + name, max: 512 * 1024})
			}
		}
	}
	limit := int64(32 * mib)
	if run.State == "process-running" {
		limit = 16 * mib
	}
	if freeBytes(dir) < uint64(minimumFree)+8*mib {
		return errors.New("Zu wenig freier Plattenplatz fuer das ZIP. Die Kerndaten liegen im Diagnoseordner.")
	}
	_, err := zipEvidenceBounded(filepath.Join(dir, name), append(files, all...), limit, func(archive *zip.Writer) error {
		if err := journal.zipCore(archive); err != nil {
			return err
		}
		if gameLog != nil {
			if err := gameLog.export(archive); err != nil {
				return err
			}
		}
		if len(trace) != 0 {
			entry, err := archive.Create("windows/Speicher-Mono-Unity.csv")
			if err != nil {
				return err
			}
			if _, err := entry.Write(trace); err != nil {
				return err
			}
		}
		return nil
	})
	return err
}

func minTime(a, b time.Time) time.Time {
	if a.Before(b) {
		return a
	}
	return b
}

type gameEvidenceStart struct {
	log   logStart
	trace memoryTraceStart
}

func observe(home, dir string, installs []installation, run observation, journal *memoryJournal, starts map[string]gameEvidenceStart) error {
	deadline := time.Now().Add(3 * time.Minute)
	var game process
	for time.Now().Before(deadline) {
		found, err := gameProcesses(installs)
		if err != nil {
			return err
		}
		if len(found) > 1 {
			return errors.New("Mehrere Spielprozesse gefunden. Die Diagnose kann sie keinem einzelnen Start zuordnen.")
		}
		if len(found) == 1 {
			game = found[0]
			break
		}
		time.Sleep(350 * time.Millisecond)
	}
	if game.PID == 0 {
		return errors.New("Steam hat innerhalb von drei Minuten keinen passenden Spielprozess gestartet.")
	}
	var install installation
	for _, candidate := range installs {
		if candidate.game == game.GameDir {
			install = candidate
			break
		}
	}
	run.State, run.PID, run.ProcessStartTicks = "process-running", game.PID, game.Start
	run.ObservedUTC = time.Now().UTC()
	run.Scope = steamScope(game.PID)
	if bootID, err := readSmall("/proc/sys/kernel/random/boot_id", 128); err == nil {
		run.BootID = strings.TrimSpace(string(bootID))
	}
	processLog := processProtonLog(game)
	baseline := starts[install.game]
	gameLog := &gameLogEvidence{path: filepath.Join(install.game, "BepInEx", "LogOutput.log"), store: journal.file, start: baseline.log}
	if err := journal.writeStatus(dir, run); err != nil {
		return err
	}
	request := filepath.Join(dir, ".snapshot-request")
	var nextSample, nextDetailed time.Time
	var helpers map[int]memberMemory
	for {
		state, start, err := procStatus(game.PID)
		if processEnded(game.Start, start, state, errors.Is(err, os.ErrNotExist)) {
			run.State, run.ObservedUTC = "process-ended", time.Now().UTC()
			if err := journal.writeStatus(dir, run); err != nil {
				return err
			}
			time.Sleep(3 * time.Second) // Give Wine-side collectors time to flush.
			return capture(home, dir, install, run, processLog, journal, gameLog, baseline.trace)
		}
		if err != nil {
			run.State, run.ObservedUTC = "process-observation-lost", time.Now().UTC()
			_ = journal.writeStatus(dir, run)
			run.Notes = append(run.Notes, fmt.Sprintf("Spielprozess ist nicht mehr beobachtbar: %v", err))
			return capture(home, dir, install, run, processLog, journal, gameLog, baseline.trace)
		}
		now := time.Now()
		if !now.Before(nextSample) {
			if run.Scope == "" {
				run.Scope = steamScope(game.PID)
			}
			detailed := !now.Before(nextDetailed)
			sample := sampleMemory(game, run.Scope, detailed, &helpers)
			observedState, observedStart, err := procStatus(game.PID)
			if err == nil && !processEnded(game.Start, observedStart, observedState, false) {
				warn, recordErr := journal.record(now, sample)
				if recordErr != nil {
					return recordErr
				}
				if warn {
					go warnMemory(dir)
				}
			}
			nextSample = now.Add(5 * time.Second)
			if now.Before(journal.burstUntil) {
				nextSample = now.Add(time.Second)
			}
			if detailed {
				nextDetailed = now.Add(5 * time.Second)
			}
			if detailed {
				gameLog.read()
			}
		}
		if os.Remove(request) == nil {
			run.ObservedUTC = time.Now().UTC()
			if err := capture(home, dir, install, run, processLog, journal, gameLog, baseline.trace); err != nil {
				_ = os.WriteFile(filepath.Join(dir, "Aufnahmefehler.txt"), []byte(err.Error()+"\n"), 0600)
			}
		}
		time.Sleep(200 * time.Millisecond)
	}
}

func launch() error {
	home, err := os.UserHomeDir()
	if err != nil {
		return err
	}
	data := os.Getenv("XDG_DATA_HOME")
	if !filepath.IsAbs(data) {
		data = filepath.Join(home, ".local", "share")
	}
	root := filepath.Join(data, "SerpsMods", "CrashDiagnostics", "Linux")
	if err := os.MkdirAll(root, 0700); err != nil {
		return err
	}
	lock, err := os.OpenFile(filepath.Join(root, "launcher.lock"), os.O_CREATE|os.O_RDWR|syscall.O_NOFOLLOW, 0600)
	if err != nil {
		return err
	}
	defer lock.Close()
	active := filepath.Join(root, "active")
	if err := syscall.Flock(int(lock.Fd()), syscall.LOCK_EX|syscall.LOCK_NB); err != nil {
		if !errors.Is(err, syscall.EWOULDBLOCK) {
			return err
		}
		path, err := readSmall(active, 4096)
		if err != nil || filepath.Dir(string(path)) != root ||
			(filepath.Base(string(path)) != "Aufnahme-1" && filepath.Base(string(path)) != "Aufnahme-2") {
			return errors.New("Diagnose startet bereits. Bitte kurz warten und erneut oeffnen.")
		}
		dir := string(path)
		if err := os.WriteFile(filepath.Join(dir, ".snapshot-request"), nil, 0600); err != nil {
			return err
		}
		return openTarget(dir)
	}
	installs := installations(home)
	if len(installs) == 0 {
		return errors.New("Steam-Installation von Stronghold Crusader Definitive Edition wurde nicht gefunden.")
	}
	running, err := gameProcesses(installs)
	if err != nil {
		return err
	}
	if len(running) != 0 {
		return errors.New("Das Spiel laeuft bereits. Bitte normal beenden und danach die Diagnosedatei erneut oeffnen.")
	}
	run := observation{SchemaVersion: 1, StartedUTC: time.Now().UTC(), State: "steam-start-requested"}
	run.ObservedUTC = run.StartedUTC
	if freeBytes(root) < minimumFree+coreBudget {
		return errors.New("Zu wenig freier Speicherplatz fuer die Diagnose. Das Spiel wurde nicht gestartet.")
	}
	dir, err := nextRunDirectory(root, run.StartedUTC)
	if err != nil {
		var recovery *recoveryRequired
		if errors.As(err, &recovery) {
			_ = openTarget(recovery.dir)
		}
		return err
	}
	journal, err := reserveMemoryJournal(dir)
	if err != nil {
		return err
	}
	defer journal.file.Close()
	if err := os.WriteFile(active, []byte(dir), 0600); err != nil {
		return err
	}
	defer os.Remove(active)
	if err := os.WriteFile(filepath.Join(dir, "Bei-einem-Freeze.txt"), []byte(
		"Wenn das Spiel haengt, die Startdatei noch einmal oeffnen. Dadurch wird ein Zwischenarchiv erstellt. Das Spiel bleibt offen.\n"+
			"Nach dem Ende ist Diagnose.zip das vollstaendige Paket des Starters. Das Archiv kann Logdaten und Speicherfragmente enthalten. Bitte nur gezielt weitergeben.\n"), 0600); err != nil {
		return err
	}
	if err := journal.writeStatus(dir, run); err != nil {
		return err
	}
	starts := make(map[string]gameEvidenceStart)
	for _, install := range installs {
		starts[install.game] = gameEvidenceStart{
			rememberLog(filepath.Join(install.game, "BepInEx", "LogOutput.log")),
			rememberMemoryTrace(filepath.Join(install.game, "BepInEx", "CrashDiagnostics.Memory.csv")),
		}
	}
	err = openTarget("steam://rungameid/" + appID)
	if err == nil {
		err = observe(home, dir, installs, run, journal, starts)
	}
	if err != nil {
		errorFile := filepath.Join(dir, "Aufnahmefehler.txt")
		_ = os.WriteFile(errorFile, []byte(err.Error()+"\n"), 0600)
		status := filepath.Join(dir, "linux-observation.json")
		if freeBytes(dir) >= minimumFree+8*mib {
			_, _ = zipEvidenceBounded(filepath.Join(dir, "Diagnose-unvollstaendig.zip"), []attachment{
				{path: status, name: "linux-observation.json", max: 64 * 1024},
				{path: errorFile, name: "Aufnahmefehler.txt", max: 64 * 1024},
			}, 8*mib, journal.zipCore)
		}
	}
	_ = openTarget(dir)
	return err
}

func main() {
	debug.SetMemoryLimit(24 * mib)
	if err := launch(); err != nil {
		showError(err.Error())
		os.Exit(1)
	}
}
