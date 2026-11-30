package main

import (
	"archive/zip"
	"bufio"
	"context"
	"encoding/json"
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

const (
	optionalFree = 1024 * mib
	minimumFree  = 128 * mib
)

func freeBytes(dir string) uint64 {
	var stat syscall.Statfs_t
	if syscall.Statfs(dir, &stat) != nil {
		return 0
	}
	return stat.Bavail * uint64(stat.Bsize)
}

func reserveMemoryJournal(dir string) (*memoryJournal, error) {
	if freeBytes(dir) < minimumFree+coreBudget {
		return nil, errors.New("Zu wenig freier Speicherplatz fuer die Diagnose. Das Spiel wurde nicht gestartet.")
	}
	file, err := os.OpenFile(filepath.Join(dir, "memory.journal"), os.O_CREATE|os.O_EXCL|os.O_RDWR, 0600)
	if err != nil {
		return nil, err
	}
	err = syscall.Fallocate(int(file.Fd()), 0, 0, coreBudget)
	if errors.Is(err, syscall.EOPNOTSUPP) || errors.Is(err, syscall.ENOSYS) {
		var block [32 * 1024]byte
		err = nil
		for offset := 0; offset < coreBudget && err == nil; offset += len(block) {
			_, err = file.Write(block[:])
		}
	}
	if err == nil {
		err = file.Sync()
	}
	if err != nil {
		file.Close()
		return nil, err
	}
	return &memoryJournal{file: file}, nil
}

func readNumbers(path string) map[string]uint64 {
	data, err := readSmall(path, 16*1024)
	if err != nil {
		return nil
	}
	result := make(map[string]uint64)
	for _, line := range strings.Split(string(data), "\n") {
		fields := strings.Fields(line)
		if len(fields) < 2 {
			continue
		}
		if n, err := strconv.ParseUint(fields[1], 10, 64); err == nil {
			result[strings.TrimSuffix(fields[0], ":")] = n
		}
	}
	return result
}

func valueOf(values map[string]uint64, key string) *uint64 {
	if n, ok := values[key]; ok {
		return &n
	}
	return nil
}

func readProcessMemory(dir string, detailed bool) memoryValues {
	status := readNumbers(filepath.Join(dir, "status"))
	memory := memoryValues{
		RSS: valueOf(status, "VmRSS"), Anon: valueOf(status, "RssAnon"),
		File: valueOf(status, "RssFile"), Swap: valueOf(status, "VmSwap"),
	}
	if detailed {
		rollup := readNumbers(filepath.Join(dir, "smaps_rollup"))
		memory.PSS = valueOf(rollup, "Pss")
	}
	return memory
}

func steamScope(pid int) string {
	data, err := readSmall(filepath.Join("/proc", strconv.Itoa(pid), "cgroup"), 16*1024)
	if err != nil {
		return ""
	}
	for _, line := range strings.Split(string(data), "\n") {
		group, ok := strings.CutPrefix(line, "0::")
		if !ok || !strings.HasPrefix(group, "/") || filepath.Clean(group) != group {
			continue
		}
		for path := group; path != "/"; path = filepath.Dir(path) {
			name := filepath.Base(path)
			if strings.HasPrefix(name, "app-") && strings.HasSuffix(name, ".scope") &&
				slices.Contains(strings.FieldsFunc(name, func(r rune) bool { return r == '-' || r == '.' }), appID) {
				return path
			}
		}
	}
	return ""
}

func cgroupKiB(path string) *uint64 {
	data, err := readSmall(path, 128)
	if err != nil {
		return nil
	}
	value, err := strconv.ParseUint(strings.TrimSpace(string(data)), 10, 64)
	if err != nil {
		return nil
	}
	value /= 1024
	return &value
}

func groupMembers(root string, gamePID int, previous map[int]memberMemory, sample *memorySample) map[int]memberMemory {
	const maxProcesses, maxDirectories, maxTop = 320, 32, 4
	top := make([]memberMemory, 0, maxTop+1)
	var limited bool
	current := make(map[int]memberMemory)
	seen := make(map[int]bool)
	pending := []string{root}
	directories := 0
	for len(pending) > 0 && directories < maxDirectories && len(seen) < maxProcesses {
		path := pending[0]
		pending = pending[1:]
		directories++
		file, err := os.Open(filepath.Join(path, "cgroup.procs"))
		if err != nil {
			limited = true
		} else {
			reader := bufio.NewScanner(io.LimitReader(file, 8192))
			for reader.Scan() {
				if len(seen) == maxProcesses {
					limited = true
					break
				}
				pid, err := strconv.Atoi(reader.Text())
				if err != nil || pid <= 0 || seen[pid] {
					continue
				}
				seen[pid] = true
				if pid == gamePID {
					continue
				}
				_, start, err := procStatus(pid)
				if err != nil {
					limited = true
					continue
				}
				proc := filepath.Join("/proc", strconv.Itoa(pid))
				memory := readProcessMemory(proc, false)
				comm, _ := readSmall(filepath.Join(proc, "comm"), 32)
				_, again, err := procStatus(pid)
				if err != nil || start != again || memory.RSS == nil {
					limited = true
					continue
				}
				sample.MembersRead++
				name := strings.Map(func(r rune) rune {
					if r < 32 || r > 126 || r == '<' || r == '>' || r == '&' {
						return '?'
					}
					return r
				}, strings.TrimSpace(string(comm)))
				member := memberMemory{pid, start, name, memory}
				current[pid] = member
				if prior, ok := previous[pid]; ok && prior.Start == start {
					delta := increase(footprint(prior.Memory), footprint(memory))
					if delta > sample.LeaderDelta {
						sample.LeaderDelta, sample.LeaderPID, sample.LeaderName = delta, pid, name
					}
				}
				top = append(top, member)
				slices.SortStableFunc(top, func(a, b memberMemory) int {
					if footprint(a.Memory) > footprint(b.Memory) {
						return -1
					}
					if footprint(a.Memory) < footprint(b.Memory) {
						return 1
					}
					return 0
				})
				if len(top) > maxTop {
					top = top[:maxTop]
				}
			}
			limited = limited || reader.Err() != nil
			file.Close()
		}
		dir, err := os.Open(path)
		if err != nil {
			limited = true
			continue
		}
		entries, err := dir.ReadDir(128)
		dir.Close()
		limited = limited || err != nil && err != io.EOF || len(entries) == 128
		for _, entry := range entries {
			if !entry.IsDir() {
				continue
			}
			if len(pending)+directories == maxDirectories {
				limited = true
				break
			}
			pending = append(pending, filepath.Join(path, entry.Name()))
		}
	}
	sample.Top = top
	sample.MemberLimit = limited || len(pending) > 0 || len(seen) == maxProcesses
	return current
}

func sampleMemory(game process, scope string, detailed bool, helpers *map[int]memberMemory) memorySample {
	proc := filepath.Join("/proc", strconv.Itoa(game.PID))
	s := memorySample{Game: readProcessMemory(proc, detailed)}
	system := readNumbers("/proc/meminfo")
	s.Available, s.Total, s.SwapFree = valueOf(system, "MemAvailable"), valueOf(system, "MemTotal"), valueOf(system, "SwapFree")
	if psi, err := readSmall("/proc/pressure/memory", 4096); err == nil {
		for _, field := range strings.Fields(string(psi)) {
			if raw, ok := strings.CutPrefix(field, "total="); ok {
				if n, err := strconv.ParseUint(raw, 10, 64); err == nil {
					s.Pressure = &n
				}
				break
			}
		}
	}
	if scope != "" {
		root := filepath.Join("/sys/fs/cgroup", scope)
		s.Group = cgroupKiB(filepath.Join(root, "memory.current"))
		s.GroupSwap = cgroupKiB(filepath.Join(root, "memory.swap.current"))
		if detailed {
			*helpers = groupMembers(root, game.PID, *helpers, &s)
		}
	}
	return s
}

func (j *memoryJournal) zipCore(archive *zip.Writer) error {
	records := min(j.next, recentSlots)
	for _, section := range []struct {
		name         string
		base, width  int
		start, count uint64
	}{
		{"Speicher-aktuell.jsonl", 0, recentWidth, j.next - records, records},
		{"Speicher-Verlauf.jsonl", minuteBase, minuteWidth, 0, uint64(j.ranges)},
		{"Speicher-Eckpunkte.jsonl", eventBase, recentWidth, 0, 8},
	} {
		entry, err := archive.Create(section.name)
		if err != nil {
			return err
		}
		if err := j.export(entry, section.base, section.width, section.start, section.count); err != nil {
			return err
		}
		if section.base == minuteBase && j.pending.Count > 0 {
			if err := json.NewEncoder(entry).Encode(j.pending); err != nil {
				return err
			}
		}
	}
	for i, name := range []string{"erster-Anstieg", "staerkster-Anstieg", "letzter-Anstieg"} {
		if j.incidents[i].count == 0 {
			continue
		}
		entry, err := archive.Create("Speicher-" + name + ".jsonl")
		if err != nil {
			return err
		}
		if err := j.export(entry, incidentBase+i*incidentWidth, recentWidth, 0, uint64(j.incidents[i].count)); err != nil {
			return err
		}
	}
	report, err := archive.Create("Speicher-Bericht.txt")
	if err != nil {
		return err
	}
	_, err = fmt.Fprintf(report, "Speicherwerte in KiB. Fehlende Felder waren nicht lesbar.\nMesswerte: %d, aktuell im Archiv: %d, Zusammenfassungen: %d (Fenster bis %d s).\nEckpunkte in Speicher-Eckpunkte.jsonl: Start, Spielspitze, letzter Messwert, erste Auffaelligkeit, staerkstes Wachstum, letzte Auffaelligkeit, Gruppenspitze, groesster Hilfsprozess-Anstieg. Fehlende Ereignisse werden ausgelassen.\nZeitstempel UTC Unix-Sekunden.\nAuffaelligkeiten: %d. Groesster beobachteter Anstieg (Spiel oder Gruppe): %d KiB.\nRSS kann gemeinsam genutzten Speicher enthalten. Die Prozessgruppe ist eine unabhaengige Messung.\n",
		j.next, records, j.ranges, j.window, j.growthCount, j.bestGrowth)
	if err != nil {
		return err
	}
	if j.peak.Game.RSS != nil {
		if _, err := fmt.Fprintf(report, "Spiel RSS+Swap: Beginn %d, Spitze %d um %s, zuletzt %d.\n",
			footprint(j.first.Game), footprint(j.peak.Game), time.Unix(j.peak.UTC, 0).UTC(), footprint(j.last.Game)); err != nil {
			return err
		}
	}
	if j.groupPeak.Group != nil {
		if _, err := fmt.Fprintf(report, "Steam-Prozessgruppe RAM+Swap: Beginn %d, Spitze %d um %s, zuletzt %d.\n",
			groupFootprint(j.first), groupFootprint(j.groupPeak), time.Unix(j.groupPeak.UTC, 0).UTC(), groupFootprint(j.last)); err != nil {
			return err
		}
	} else {
		if _, err := fmt.Fprintln(report, "Keine lesbaren Gesamtwerte einer zugeordneten Steam-Prozessgruppe."); err != nil {
			return err
		}
	}
	if j.helperPeak.LeaderDelta > 0 {
		_, err = fmt.Fprintf(report, "Groesste gemessene Zunahme zwischen zwei Hilfsprozessmessungen: PID %d (%s), %d KiB um %s.\n",
			j.helperPeak.LeaderPID, j.helperPeak.LeaderName, j.helperPeak.LeaderDelta, time.Unix(j.helperPeak.UTC, 0).UTC())
	}
	return err
}

func warnMemory(dir string) {
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	_ = exec.CommandContext(ctx, "notify-send", launcherTitle,
		"Sehr wenig RAM verfuegbar. Bitte Spielstand sichern. Diagnoseordner: "+dir).Run()
}

func (j *memoryJournal) writeStatus(dir string, run observation) error {
	core := struct {
		State              string
		ObservedUTC        time.Time
		StartedUTC         time.Time
		PID                int
		StartTicks, BootID string
	}{run.State, run.ObservedUTC, run.StartedUTC, run.PID, run.ProcessStartTicks, run.BootID}
	if err := writeSlot(j.file, identityBase, recentWidth, core); err != nil {
		return err
	}
	if run.State != "process-running" {
		if err := j.file.Sync(); err != nil {
			return err
		}
	}
	_ = writeJSON(filepath.Join(dir, "linux-observation.json"), run)
	return nil
}
