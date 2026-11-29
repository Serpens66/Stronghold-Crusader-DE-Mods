package main

import (
	"bufio"
	"context"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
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
			files = append(files, attachment{path, name, limit, tail})
		}
	}
	for i, file := range proton {
		add(file, fmt.Sprintf("linux/proton-%d.log", i+1), 24*mib, true, observedUntil)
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
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, "journalctl", "--no-pager", "--boot", "--dmesg",
		"--since=@"+strconv.FormatInt(run.StartedUTC.Unix(), 10),
		"--until=@"+strconv.FormatInt(run.ObservedUTC.Unix()+1, 10))
	pipe, err := cmd.StdoutPipe()
	if err != nil || cmd.Start() != nil {
		return false
	}
	pid := strconv.Itoa(run.PID)
	scanner := bufio.NewScanner(io.LimitReader(pipe, 4*mib))
	var matched []string
	for scanner.Scan() {
		line := scanner.Text()
		if strings.Contains(line, "Killed process "+pid+" (") || strings.Contains(line, "pid="+pid+",") ||
			strings.Contains(line, "["+pid+"]: segfault") || strings.Contains(line, "["+pid+"]: trap") {
			matched = append(matched, line)
		}
	}
	pipe.Close()
	if cmd.Wait() != nil || scanner.Err() != nil || len(matched) == 0 {
		return false
	}
	return os.WriteFile(filepath.Join(dir, "linux-kernel.txt"), []byte(strings.Join(matched, "\n")+"\n"), 0600) == nil
}

func capture(home, dir string, install installation, run observation, processLog string) error {
	session, windowsPID := findSession(filepath.Join(install.game, "BepInEx", "CrashDiagnostics"), run.StartedUTC, run.ObservedUTC)
	run.Session = filepath.Base(session)
	if session == "" {
		run.Session = ""
		run.Notes = append(run.Notes, "Keine eindeutig zugeordnete CrashDiagnostics-Sitzung gefunden.")
	}
	files := []attachment{{filepath.Join(dir, "linux-observation.json"), "linux-observation.json", 64 * 1024, false}}
	if run.State == "process-ended" {
		if collectCoreMetadata(dir, run) {
			files = append(files, attachment{filepath.Join(dir, "linux-crash.txt"), "linux-crash.txt", 256 * 1024, false})
		} else {
			run.Notes = append(run.Notes, "Kein lesbarer Linux-Crashdatensatz fuer diesen PID und Zeitraum. Ursache des Prozessendes offen.")
		}
		if collectKernelMessages(dir, run) {
			files = append(files, attachment{filepath.Join(dir, "linux-kernel.txt"), "linux-kernel.txt", 256 * 1024, false})
		}
	}
	crashFilesUntil := run.ObservedUTC
	if run.State == "process-ended" {
		// An independent crash handler can finish after the game process exits.
		crashFilesUntil = minTime(time.Now().UTC(), run.ObservedUTC.Add(10*time.Second))
	}
	all := freshAttachments(home, install, run.StartedUTC, run.ObservedUTC, crashFilesUntil, windowsPID, session, processLog)
	if !slices.ContainsFunc(all, func(file attachment) bool { return strings.HasPrefix(file.name, "linux/proton-") }) {
		run.Notes = append(run.Notes, "Kein Proton-Log fuer diesen Lauf vorhanden.")
	}
	if err := writeJSON(files[0].path, run); err != nil {
		return err
	}
	name := "Diagnose.zip"
	if run.State == "process-running" {
		name = "Diagnose-Spiel-laeuft.zip"
	}
	_, err := zipEvidence(filepath.Join(dir, name), append(files, all...))
	return err
}

func minTime(a, b time.Time) time.Time {
	if a.Before(b) {
		return a
	}
	return b
}

func observe(home, dir string, installs []installation, run observation) error {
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
	processLog := processProtonLog(game)
	status := filepath.Join(dir, "linux-observation.json")
	if err := writeJSON(status, run); err != nil {
		return err
	}
	request := filepath.Join(dir, ".snapshot-request")
	for {
		state, start, err := procStatus(game.PID)
		if processEnded(game.Start, start, state, errors.Is(err, os.ErrNotExist)) {
			run.State, run.ObservedUTC = "process-ended", time.Now().UTC()
			if err := writeJSON(status, run); err != nil {
				return err
			}
			time.Sleep(3 * time.Second) // Give Wine-side collectors time to flush.
			return capture(home, dir, install, run, processLog)
		}
		if err != nil {
			run.State, run.ObservedUTC = "process-observation-lost", time.Now().UTC()
			run.Notes = append(run.Notes, fmt.Sprintf("Spielprozess ist nicht mehr beobachtbar: %v", err))
			return capture(home, dir, install, run, processLog)
		}
		if os.Remove(request) == nil {
			run.ObservedUTC = time.Now().UTC()
			if err := capture(home, dir, install, run, processLog); err != nil {
				_ = os.WriteFile(filepath.Join(dir, "Aufnahmefehler.txt"), []byte(err.Error()+"\n"), 0600)
			}
		}
		time.Sleep(350 * time.Millisecond)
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
	root := filepath.Join(data, "SerpsMods", "CrashDiagnostics")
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
		if err != nil || filepath.Dir(string(path)) != root || !strings.HasPrefix(filepath.Base(string(path)), "Lauf-") {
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
	dir, err := os.MkdirTemp(root, "Lauf-"+run.StartedUTC.Format("20060102-150405")+"-")
	if err != nil {
		return err
	}
	if err := os.WriteFile(active, []byte(dir), 0600); err != nil {
		return err
	}
	defer os.Remove(active)
	if err := os.WriteFile(filepath.Join(dir, "Bei-einem-Freeze.txt"), []byte(
		"Wenn das Spiel haengt, die Startdatei noch einmal oeffnen. Dadurch wird ein Zwischenarchiv erstellt. Das Spiel bleibt offen.\n"+
			"Nach dem Ende ist Diagnose.zip das vollstaendige Paket des Starters. Das Archiv kann Logdaten und Speicherfragmente enthalten. Bitte nur gezielt weitergeben.\n"), 0600); err != nil {
		return err
	}
	if err := writeJSON(filepath.Join(dir, "linux-observation.json"), run); err != nil {
		return err
	}
	err = openTarget("steam://rungameid/" + appID)
	if err == nil {
		err = observe(home, dir, installs, run)
	}
	if err != nil {
		errorFile := filepath.Join(dir, "Aufnahmefehler.txt")
		_ = os.WriteFile(errorFile, []byte(err.Error()+"\n"), 0600)
		status := filepath.Join(dir, "linux-observation.json")
		_, _ = zipEvidence(filepath.Join(dir, "Diagnose-unvollstaendig.zip"), []attachment{
			{status, "linux-observation.json", 64 * 1024, false},
			{errorFile, "Aufnahmefehler.txt", 64 * 1024, false},
		})
	}
	_ = openTarget(dir)
	return err
}

func main() {
	if err := launch(); err != nil {
		showError(err.Error())
		os.Exit(1)
	}
}
