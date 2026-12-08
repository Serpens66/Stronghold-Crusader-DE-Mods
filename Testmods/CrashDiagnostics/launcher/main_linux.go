package main

import (
	"archive/zip"
	"bufio"
	"context"
	"crypto/sha256"
	"encoding/hex"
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

const launcherTitle = "Stronghold Crusader mit Diagnose starten " + diagnosticVersion

func removeLegacyStarter() error {
	self, err := os.Executable()
	if err != nil {
		return nil
	}
	for _, name := range []string{"Stronghold Crusader mit Diagnose starten", "Stronghold Crusader mit Diagnose starten 0.1.5",
		"Stronghold Crusader mit Diagnose starten 0.1.6", "Stronghold Crusader mit Diagnose starten 0.1.7",
		"Stronghold Crusader mit Diagnose starten 0.1.8"} {
		if err := removeKnownStarter(filepath.Join(filepath.Dir(self), name)); err != nil {
			return err
		}
	}
	return nil
}

func removeKnownStarter(path string) error {
	info, err := os.Lstat(path)
	if errors.Is(err, os.ErrNotExist) || err == nil && (!info.Mode().IsRegular() || info.Size() > 12*mib) {
		return nil
	}
	if err != nil {
		return err
	}
	file, err := os.Open(path)
	if err != nil {
		return err
	}
	hash := sha256.New()
	_, copyErr := io.Copy(hash, io.LimitReader(file, 12*mib))
	closeErr := file.Close()
	if err := errors.Join(copyErr, closeErr); err != nil {
		return err
	}
	switch hex.EncodeToString(hash.Sum(nil)) {
	case "4448bbe814bb1a7ae3dc6736d62f6fb64ef3cbd65eb72fe87297ef86773da68d",
		"0aa6762c73783eba37948c478cf618c5ca2bd60a08af26dde43e29bfe8bdc5be",
		"7ae9e8e7b649760e9eabb6e7b06213287a2cd8bca41b3596345c11b71d1a9bfa",
		"b490412971559cc277218cdbb30d2830fd423a5a503250821f19e626df9ff22c",
		"c8e4d81415857676cbbeb8d67b2a1376448ba09d608ef2be92a95531c492fb22",
		"f56cf0892d3d7b0203d9a99d41ea7f765882034409add4eeeab553bb464c59d6":
		latest, err := os.Lstat(path)
		if err == nil && os.SameFile(info, latest) {
			return os.Remove(path)
		}
	}
	return nil
}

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
	crashTimes := make(map[string]time.Time)
	add := func(path, name string, limit int64, tail bool, until time.Time) {
		if path == "" || seen[path] || len(files) >= 200 {
			return
		}
		info, err := os.Lstat(path)
		if err == nil && info.Mode().IsRegular() && !info.ModTime().Before(since) && !info.ModTime().After(until) {
			seen[path] = true
			files = append(files, attachment{path: path, name: name, max: limit, tail: tail})
			if strings.HasSuffix(name, ".dmp") {
				crashTimes[name] = info.ModTime()
			}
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
		add(player, fmt.Sprintf("windows/Player-%d.log", i+1), 2*mib, true, crashFilesUntil)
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
	// Startup dumps can share the crashing process's Windows PID. Use the
	// available dump budget for the newest files before older first-chance faults.
	slices.SortStableFunc(files, func(a, b attachment) int { return crashTimes[b.name].Compare(crashTimes[a.name]) })
	return files
}

func journalBoot(run observation) string {
	if run.BootID == "" {
		return "--boot"
	}
	return "--boot=" + run.BootID
}

func collectCoreMetadata(dir string, run observation) bool {
	if run.PID == 0 {
		return false
	}
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	bootID := run.BootID
	if bootID == "" {
		data, err := readSmall("/proc/sys/kernel/random/boot_id", 128)
		if err != nil {
			return false
		}
		bootID = strings.TrimSpace(string(data))
	}
	cmd := exec.CommandContext(ctx, "coredumpctl", "--no-pager", "--since=@"+strconv.FormatInt(run.StartedUTC.Unix(), 10),
		"--until=@"+strconv.FormatInt(run.ObservedUTC.Unix()+5, 10), "info", strconv.Itoa(run.PID),
		"_BOOT_ID="+strings.ReplaceAll(bootID, "-", ""),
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
	cmd := exec.CommandContext(ctx, "journalctl", "--no-pager", journalBoot(run), "--dmesg",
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

func oomdKillPattern(group string) string {
	if !strings.HasPrefix(group, "/") || filepath.Clean(group) != group {
		return ""
	}
	var paths []string
	for ; group != "/" && filepath.Base(group) != "user.slice"; group = filepath.Dir(group) {
		paths = append(paths, regexp.QuoteMeta(group))
	}
	if len(paths) == 0 {
		return ""
	}
	return "(^|[[:space:]])Killed[[:space:]]+(" + strings.Join(paths, "|") + ")([[:space:]]|$)"
}

func collectOOMMessages(dir string, run observation) bool {
	group := run.ControlGroup
	if group == "" {
		group = run.Scope
	}
	pattern := oomdKillPattern(group)
	if pattern == "" {
		return false
	}
	match := regexp.MustCompile(pattern)
	since := run.ObservedUTC.Add(-20 * time.Second)
	if since.Before(run.StartedUTC) {
		since = run.StartedUTC
	}
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, "journalctl", "--no-pager", journalBoot(run), "--unit=systemd-oomd.service",
		"--since=@"+strconv.FormatInt(since.Unix(), 10),
		"--until=@"+strconv.FormatInt(run.ObservedUTC.Add(5*time.Second).Unix(), 10),
		"--grep="+pattern, "--lines=512")
	pipe, err := cmd.StdoutPipe()
	if err != nil || cmd.Start() != nil {
		return false
	}
	var matched strings.Builder
	scanner := bufio.NewScanner(io.LimitReader(pipe, 512*1024))
	for scanner.Scan() {
		line := scanner.Text()
		if match.MatchString(line) && matched.Len()+len(line)+1 <= 128*1024 {
			matched.WriteString(line)
			matched.WriteByte('\n')
		}
	}
	pipe.Close()
	waitErr := cmd.Wait()
	return waitErr == nil && scanner.Err() == nil && matched.Len() > 0 &&
		os.WriteFile(filepath.Join(dir, "linux-oomd.txt"), []byte(matched.String()), 0600) == nil
}

func collectSystemEvidence(dir string, run *observation) []attachment {
	var files []attachment
	for _, source := range []struct {
		name, missing string
		max           int64
		collect       func(string, observation) bool
	}{
		{"linux-crash.txt", "Kein lesbarer Linux-Coredump-Datensatz fuer diesen PID und Zeitraum.", 256 * 1024, collectCoreMetadata},
		{"linux-kernel.txt", "Keine lesbare passende Kernelmeldung.", 256 * 1024, collectKernelMessages},
		{"linux-oomd.txt", "Keine lesbare passende systemd-oomd-Meldung; fehlende Journalrechte oder Treffer sind moeglich.", 128 * 1024, collectOOMMessages},
	} {
		path := filepath.Join(dir, source.name)
		if existsRegular(path) || source.collect(dir, *run) {
			files = append(files, attachment{path: path, name: source.name, max: source.max})
		} else {
			run.Notes = append(run.Notes, source.missing)
		}
	}
	if len(files) == 0 && !run.ManagedShutdown {
		run.Notes = append(run.Notes, "Keine Belege fuer die Ursache des Linux-Prozessendes gefunden.")
	}
	return files
}

func savedGameLog(dir string) []attachment {
	path := filepath.Join(dir, savedBepInExTail)
	if !existsRegular(path) {
		return nil
	}
	return []attachment{{path: path, name: "windows/LogOutput-tail.log", max: 2 * mib, tail: true}}
}

func captureCrashAttachments(home, dir string, install installation, run *observation, session string) []attachment {
	files := savedGameLog(dir)
	if install.game == "" {
		run.Notes = append(run.Notes, "Steam-Bibliothek des Laufs nicht mehr eindeutig verfuegbar. Nur gesicherte Dateien uebernommen.")
		return files
	}
	deadline := run.ObservedUTC.Add(crashFileWindow)
	until := minTime(time.Now().UTC(), deadline)
	found := freshAttachments(home, install, run.StartedUTC, until, until, run.WindowsPID, session, run.ProtonLog)
	if !slices.ContainsFunc(found, func(file attachment) bool { return strings.HasPrefix(file.name, "linux/proton-") }) {
		run.Notes = append(run.Notes, "Kein Proton-Log fuer diesen Lauf vorhanden.")
	}
	if run.WindowsPID == 0 {
		run.Notes = append(run.Notes, "Windows-PID fehlt. Extender-Crashdateien konnten nicht zugeordnet werden.")
	}
	if !slices.ContainsFunc(found, func(file attachment) bool { return strings.HasPrefix(file.name, "windows/Player-") }) {
		run.Notes = append(run.Notes, "Kein passendes Unity-Spielprotokoll fuer diesen Lauf gefunden.")
	}
	return append(files, found...)
}

const crashFileWindow = 10 * time.Second

func recoveredCrashAttachments(home string, installs []installation, dir string, run *observation) []attachment {
	if pid := checkpointWindowsPID(dir, run.RunID); pid > 0 {
		run.WindowsPID = pid
	}
	var install installation
	for _, candidate := range installs {
		if candidate.game == run.GameDir {
			install = candidate
			break
		}
	}
	if run.State != "process-ended" {
		boot, _ := readSmall("/proc/sys/kernel/random/boot_id", 128)
		if run.BootID != "" && run.BootID == strings.TrimSpace(string(boot)) {
			state, start, err := procStatus(run.PID)
			if err == nil && !processEnded(run.ProcessStartTicks, start, state, false) {
				return savedGameLog(dir)
			}
		}
	}
	// If the starter vanished too, the last observation is the only timestamp.
	// Search a short window around it without making up an exit time or signal.
	time.Sleep(time.Until(run.ObservedUTC.Add(crashFileWindow)))
	return append(collectSystemEvidence(dir, run), captureCrashAttachments(home, dir, install, run, "")...)
}

func capture(home, dir string, install installation, run observation, processLog string, journal *memoryJournal, gameLog *gameLogEvidence) error {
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
		gameLog.addSettingsNotes(&run)
	}
	files := []attachment{{path: filepath.Join(dir, "linux-observation.json"), name: "linux-observation.json", max: 64 * 1024}}
	run.Notes = append(run.Notes, checkpointManaged(dir, filepath.Join(install.game, "BepInEx"), run.RunID)...)
	if pid := checkpointWindowsPID(dir, run.RunID); pid > 0 {
		windowsPID = pid
	}
	run.WindowsPID, run.ProtonLog = windowsPID, processLog
	if err := checkpointGameLog(dir, gameLog); err != nil {
		run.Notes = append(run.Notes, "BepInEx-Logauszug konnte nicht gesichert werden: "+err.Error())
	}
	var all []attachment
	if run.State == "process-ended" {
		files = append(files, collectSystemEvidence(dir, &run)...)
		all = captureCrashAttachments(home, dir, install, &run, session)
	} else if run.State != "process-running" {
		all = captureCrashAttachments(home, dir, install, &run, session)
	} else {
		all = savedGameLog(dir)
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
	limit := int64(finalArchiveLimit)
	if run.State == "process-running" {
		limit = 16 * mib
	}
	if freeBytes(dir) < uint64(minimumFree)+uint64(limit) {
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
		return zipManaged(archive, dir, run)
	})
	return err
}

func minTime(a, b time.Time) time.Time {
	if a.Before(b) {
		return a
	}
	return b
}

func observe(home, dir string, installs []installation, run observation, journal *memoryJournal, starts map[string]logStart) error {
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
	run.GameDir = install.game
	run.ControlGroup = processControlGroup(game.PID)
	run.Scope = steamScope(run.ControlGroup)
	if bootID, err := readSmall("/proc/sys/kernel/random/boot_id", 128); err == nil {
		run.BootID = strings.TrimSpace(string(bootID))
	}
	processLog := processProtonLog(game)
	run.ProtonLog = processLog
	bepinex := filepath.Join(install.game, "BepInEx")
	start, prepared := starts[install.game]
	if !prepared {
		run.Notes = append(run.Notes, "Steam hat eine andere Installation gestartet. Die gestartete Kopie des Spiels wurde nicht fuer die Diagnose eingerichtet.")
		go notifyDiagnostic("Steam hat eine andere Spielinstallation gestartet. Bitte das Modpack in der von Steam verwendeten Kopie prüfen.")
	}
	gameLog := &gameLogEvidence{path: filepath.Join(bepinex, "LogOutput.log"), settingsDir: dir,
		store: journal.file, start: start, frozen: !prepared}
	if err := journal.writeStatus(dir, run); err != nil {
		return err
	}
	request := filepath.Join(dir, ".snapshot-request")
	var nextSample, nextDetailed, nextCheckpoint time.Time
	var helpers map[int]memberMemory
	warned := !prepared
	checkpointReported := false
	for {
		state, start, err := procStatus(game.PID)
		if processEnded(game.Start, start, state, errors.Is(err, os.ErrNotExist)) {
			run.State, run.ObservedUTC = "process-ended", time.Now().UTC()
			if err := journal.writeStatus(dir, run); err != nil {
				return err
			}
			// Unity's separate crash handler may finish writing after Wine's
			// game process ends. Collect across the whole advertised window.
			time.Sleep(time.Until(run.ObservedUTC.Add(crashFileWindow)))
			return capture(home, dir, install, run, processLog, journal, gameLog)
		}
		if err != nil {
			run.State, run.ObservedUTC = "process-observation-lost", time.Now().UTC()
			_ = journal.writeStatus(dir, run)
			run.Notes = append(run.Notes, fmt.Sprintf("Spielprozess ist nicht mehr beobachtbar: %v", err))
			return capture(home, dir, install, run, processLog, journal, gameLog)
		}
		now := time.Now()
		if !now.Before(nextSample) {
			if run.Scope == "" {
				if current := processControlGroup(game.PID); current != "" {
					run.ControlGroup = current
					run.Scope = steamScope(current)
				}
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
		if !now.Before(nextCheckpoint) {
			_ = checkpointManaged(dir, bepinex, run.RunID)
			if pid := checkpointWindowsPID(dir, run.RunID); pid > 0 {
				run.WindowsPID = pid
			} else if run.WindowsPID == 0 {
				run.WindowsPID = gameLog.windowsPID
			}
			if err := checkpointGameLog(dir, gameLog); err != nil && !checkpointReported {
				run.Notes = append(run.Notes, "BepInEx-Logauszug konnte nicht gesichert werden: "+err.Error())
				checkpointReported = true
			}
			run.ObservedUTC = now.UTC()
			run.Role, run.LatestDiagnostic, run.LogEvidenceOmitted = gameLog.role, gameLog.phase, gameLog.omitted
			run.ManagedShutdown = gameLog.managedShutdown
			if err := checkpointRecovery(dir, run, journal, gameLog); err != nil && !checkpointReported {
				run.Notes = append(run.Notes, "Zwischenstand konnte nicht gesichert werden: "+err.Error())
				checkpointReported = true
			}
			nextCheckpoint = now.Add(5 * time.Second)
			if !warned && now.Sub(run.StartedUTC) >= 60*time.Second &&
				!existsRegular(filepath.Join(dir, "CrashDiagnostics.Events.log")) {
				warned = true
				go notifyDiagnostic("Die Diagnose-DLL hat den Start nicht bestätigt. Bitte Spiel beenden, Modpack prüfen und den Starter erneut öffnen.")
			}
		}
		if os.Remove(request) == nil {
			run.ObservedUTC = time.Now().UTC()
			if err := capture(home, dir, install, run, processLog, journal, gameLog); err != nil {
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
	if freeBytes(root) < minimumFree+finalArchiveLimit {
		return errors.New("Zu wenig freier Plattenplatz fuer das Diagnose-ZIP. Vorhandene Aufnahmen bleiben erhalten.")
	}
	bepinexCandidates := make([]string, 0, len(installs))
	for _, install := range installs {
		bepinexCandidates = append(bepinexCandidates, filepath.Join(install.game, "BepInEx"))
	}
	recovered, err := recoverInterruptedWith(root, func(dir string, run *observation) []attachment {
		return recoveredCrashAttachments(home, installs, dir, run)
	}, bepinexCandidates...)
	if err != nil {
		return err
	}
	if recovered != "" {
		return openTarget(recovered)
	}
	running, err := gameProcesses(installs)
	if err != nil {
		return err
	}
	if len(running) != 0 {
		return errors.New("Das Spiel laeuft bereits. Bitte normal beenden und danach die Diagnosedatei erneut oeffnen.")
	}
	runID, err := newRunID()
	if err != nil {
		return err
	}
	run := observation{SchemaVersion: 2, RunID: runID, StartedUTC: time.Now().UTC(), State: "steam-start-requested"}
	run.ObservedUTC = run.StartedUTC
	if freeBytes(root) < minimumFree+coreBudget+8*mib+2*settingsLogLimit+finalArchiveLimit {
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
	starts := make(map[string]logStart)
	var prepErrors []error
	for _, install := range installs {
		bepinex := filepath.Join(install.game, "BepInEx")
		if !existsRegular(filepath.Join(bepinex, "core", "BepInEx.dll")) {
			continue
		}
		if freeBytes(bepinex) < minimumFree+16*mib {
			prepErrors = append(prepErrors, fmt.Errorf("%s: zu wenig freier Plattenplatz fuer den Diagnosemod", install.game))
			continue
		}
		if err := installDiagnostic(install.game); err != nil {
			prepErrors = append(prepErrors, fmt.Errorf("%s: %w", install.game, err))
			continue
		}
		starts[install.game] = rememberLog(filepath.Join(bepinex, "LogOutput.log"))
	}
	if len(starts) == 0 {
		if err := errors.Join(prepErrors...); err != nil {
			return err
		}
		return errors.New("Das installierte Modpack wurde nicht gefunden. Bitte zuerst SerpsMods einrichten und danach den Diagnose-Starter erneut öffnen.")
	}
	if err := removeLegacyStarter(); err != nil {
		run.Notes = append(run.Notes, "Der alte Starter neben dieser Datei konnte nicht entfernt werden: "+err.Error())
	}
	run.StartedUTC = time.Now().UTC()
	for game := range starts {
		bepinex := filepath.Join(game, "BepInEx")
		if err := writeDiagnosticRequest(bepinex, run.RunID, run.StartedUTC); err != nil {
			prepErrors = append(prepErrors, fmt.Errorf("%s: %w", game, err))
			delete(starts, game)
			continue
		}
		defer os.Remove(filepath.Join(bepinex, requestFile))
	}
	if len(starts) == 0 {
		return errors.Join(prepErrors...)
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
			}, 24*mib, func(archive *zip.Writer) error {
				if err := journal.zipCore(archive); err != nil {
					return err
				}
				if err := zipSettings(archive, dir); err != nil {
					return err
				}
				return zipManaged(archive, dir, run)
			})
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
