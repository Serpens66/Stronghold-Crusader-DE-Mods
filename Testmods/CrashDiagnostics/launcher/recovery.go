package main

import (
	"archive/zip"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
)

type recoveryCheckpoint struct {
	Run                                      observation
	Next                                     uint64
	Ranges                                   int
	Window                                   int64
	Pending                                  memoryRange
	First, Peak, Last, GroupPeak, HelperPeak memorySample
	GrowthCount, BestGrowth                  uint64
	Incidents                                [3]int
	PluginBytes, RouteBytes                  int
	SettingsIncomplete                       bool
}

func checkpointRecovery(dir string, run observation, journal *memoryJournal, log *gameLogEvidence) error {
	state := recoveryCheckpoint{
		Run: run, Next: journal.next, Ranges: journal.ranges, Window: journal.window,
		Pending: journal.pending, First: journal.first, Peak: journal.peak, Last: journal.last,
		GroupPeak: journal.groupPeak, HelperPeak: journal.helperPeak,
		GrowthCount: journal.growthCount, BestGrowth: journal.bestGrowth,
		PluginBytes: log.pluginBytes, RouteBytes: log.routeBytes,
		SettingsIncomplete: log.settingsIncomplete,
	}
	for i, incident := range journal.incidents {
		state.Incidents[i] = incident.count
	}
	if err := journal.file.Sync(); err != nil {
		return err
	}
	return writeJSON(filepath.Join(dir, "recovery.json"), state)
}

func (c recoveryCheckpoint) openJournal(dir string) (*memoryJournal, *gameLogEvidence, error) {
	if c.Ranges < 0 || c.Ranges > minuteSlots || c.PluginBytes < 0 || c.PluginBytes > logRegion ||
		c.RouteBytes < 0 || c.RouteBytes > logRegion || c.Run.RunID == "" {
		return nil, nil, fmt.Errorf("ungueltiger Diagnose-Zwischenstand")
	}
	for _, count := range c.Incidents {
		if count < 0 || count > 2*incidentHalf {
			return nil, nil, fmt.Errorf("ungueltiger Zeitbereich im Diagnose-Zwischenstand")
		}
	}
	path := filepath.Join(dir, "memory.journal")
	info, err := os.Lstat(path)
	if err != nil || !info.Mode().IsRegular() || info.Size() != coreBudget {
		return nil, nil, fmt.Errorf("Speicherjournal fuer Wiederherstellung fehlt")
	}
	file, err := os.Open(path)
	if err != nil {
		return nil, nil, err
	}
	journal := &memoryJournal{
		file: file, next: c.Next, ranges: c.Ranges, window: c.Window, pending: c.Pending,
		first: c.First, peak: c.Peak, last: c.Last, groupPeak: c.GroupPeak, helperPeak: c.HelperPeak,
		growthCount: c.GrowthCount, bestGrowth: c.BestGrowth,
	}
	for i, count := range c.Incidents {
		journal.incidents[i].count = count
	}
	return journal, &gameLogEvidence{store: file, pluginBytes: c.PluginBytes, routeBytes: c.RouteBytes,
		settingsDir: dir, settingsIncomplete: c.SettingsIncomplete}, nil
}

// Called only while holding the same launcher lock used to start a new run.
func recoverInterrupted(root string, bepinexCandidates ...string) (string, error) {
	return recoverInterruptedWith(root, nil, bepinexCandidates...)
}

func recoverInterruptedWith(root string, augment func(dir string, run *observation) []attachment, bepinexCandidates ...string) (string, error) {
	for _, slot := range []string{"Aufnahme-1", "Aufnahme-2"} {
		dir := filepath.Join(root, slot)
		info, err := os.Lstat(dir)
		if err != nil || !info.IsDir() || !existsRegular(filepath.Join(dir, ".launcher-owned")) ||
			existsRegular(filepath.Join(dir, "Diagnose.zip")) {
			continue
		}
		status := filepath.Join(dir, "linux-observation.json")
		latest := readRunObservation(status)
		data, err := readSmall(filepath.Join(dir, "recovery.json"), 64*1024)
		var saved recoveryCheckpoint
		if os.IsNotExist(err) {
			if latest.RunID == "" || latest.PID <= 0 {
				continue
			}
			// The process observation is committed before the first periodic
			// checkpoint. Its identity still permits recovery of crash files.
			saved.Run = latest
		} else if err != nil {
			return "", err
		} else if err := json.Unmarshal(data, &saved); err != nil {
			return "", err
		}
		journal, log, err := saved.openJournal(dir)
		if err != nil {
			return "", err
		}
		defer journal.file.Close()
		for _, bepinex := range bepinexCandidates {
			_ = checkpointManaged(dir, bepinex, saved.Run.RunID)
		}
		if latest.RunID == saved.Run.RunID && latest.PID == saved.Run.PID &&
			latest.BootID == saved.Run.BootID && latest.ProcessStartTicks == saved.Run.ProcessStartTicks &&
			latest.State == "process-ended" && !latest.ObservedUTC.Before(saved.Run.ObservedUTC) {
			latest.ManagedShutdown = latest.ManagedShutdown || saved.Run.ManagedShutdown
			if latest.WindowsPID == 0 {
				latest.WindowsPID = saved.Run.WindowsPID
			}
			saved.Run = latest
			saved.Run.Notes = append(saved.Run.Notes, "Prozessende erkannt. Der Starter wurde beim Abschluss des Archivs unterbrochen.")
		} else {
			saved.Run.State = "launcher-interrupted"
			saved.Run.Notes = append(saved.Run.Notes, "Starter wurde unterbrochen. Prozessende ist in dieser Aufnahme nicht beobachtet.")
		}
		files := []attachment{{path: status, name: "linux-observation.json", max: 64 * 1024}}
		if augment != nil {
			files = append(files, augment(dir, &saved.Run)...)
		}
		log.addSettingsNotes(&saved.Run)
		if saved.Run.State == "process-ended" {
			for _, name := range []string{"linux-crash.txt", "linux-kernel.txt", "linux-oomd.txt"} {
				path := filepath.Join(dir, name)
				if existsRegular(path) {
					files = append(files, attachment{path: path, name: name, max: 256 * 1024})
				}
			}
		}
		if err := writeJSON(status, saved.Run); err != nil {
			return "", err
		}
		_, err = zipEvidenceBounded(filepath.Join(dir, "Diagnose.zip"),
			files, finalArchiveLimit,
			func(archive *zip.Writer) error {
				if err := journal.zipCore(archive); err != nil {
					return err
				}
				if err := log.export(archive); err != nil {
					return err
				}
				return zipManaged(archive, dir, saved.Run)
			})
		if err != nil {
			return "", err
		}
		return dir, nil
	}
	return "", nil
}

func readRunObservation(path string) observation {
	var run observation
	if data, err := readSmall(path, 64*1024); err == nil {
		if json.Unmarshal(data, &run) == nil {
			return run
		}
	}
	return observation{}
}
