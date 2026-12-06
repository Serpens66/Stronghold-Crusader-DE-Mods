package main

import (
	"archive/zip"
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"time"
)

const (
	coreBudget    = 16 * mib
	recentWidth   = 1024
	recentSlots   = 3600
	minuteWidth   = 256
	minuteSlots   = 4 * mib / minuteWidth
	minuteBase    = 4 * mib
	eventBase     = 8 * mib
	incidentBase  = eventBase + 64*1024
	incidentHalf  = 120
	incidentWidth = 2 * incidentHalf * recentWidth
)

// Missing values are nil. Absolute memory values are in KiB.
type memoryValues struct {
	RSS  *uint64 `json:"rss,omitempty"`
	Anon *uint64 `json:"anon,omitempty"`
	File *uint64 `json:"file,omitempty"`
	PSS  *uint64 `json:"pss,omitempty"`
	Swap *uint64 `json:"swap,omitempty"`
}

type memberMemory struct {
	PID    int          `json:"pid"`
	Start  string       `json:"start"`
	Name   string       `json:"name"`
	Memory memoryValues `json:"memory"`
}

type memorySample struct {
	Kind        string         `json:"kind,omitempty"`
	UTC         int64          `json:"utc"`
	Game        memoryValues   `json:"game"`
	Group       *uint64        `json:"group,omitempty"`
	GroupSwap   *uint64        `json:"groupSwap,omitempty"`
	Available   *uint64        `json:"available,omitempty"`
	Total       *uint64        `json:"total,omitempty"`
	SwapFree    *uint64        `json:"swapFree,omitempty"`
	Pressure    *uint64        `json:"pressureTotalUS,omitempty"`
	Top         []memberMemory `json:"top,omitempty"`
	MemberLimit bool           `json:"memberLimit,omitempty"`
	MembersRead int            `json:"membersRead,omitempty"`
	LeaderDelta uint64         `json:"helperGrowthKiB,omitempty"`
	LeaderPID   int            `json:"helperPid,omitempty"`
	LeaderName  string         `json:"helperName,omitempty"`
}

type memoryRange struct {
	From       int64  `json:"from"`
	Until      int64  `json:"until"`
	Min        uint64 `json:"min"`
	Max        uint64 `json:"max"`
	MaxAt      int64  `json:"maxAt"`
	GroupMax   uint64 `json:"groupMax,omitempty"`
	GroupMaxAt int64  `json:"groupMaxAt,omitempty"`
	Count      int    `json:"count"`
}

type memoryJournal struct {
	file                                 *os.File
	next                                 uint64
	ranges                               int
	window                               int64
	pending                              memoryRange
	first, peak, last                    memorySample
	groupPeak, helperPeak                memorySample
	firstGrowth, strongest, latestGrowth memorySample
	growthCount                          uint64
	bestGrowth                           uint64
	previous                             memorySample
	burstUntil                           time.Time
	burstReady                           time.Time
	warned                               bool
	incidents                            [3]memoryIncident
}

type memoryIncident struct {
	count int
	until time.Time
}

func (j *memoryJournal) startIncident(index int, now time.Time) error {
	base := incidentBase + index*incidentWidth
	recent := min(j.next, incidentHalf)
	var slot [recentWidth]byte
	for i := uint64(0); i < recent; i++ {
		source := ((j.next - recent + i) % recentSlots) * recentWidth
		if _, err := j.file.ReadAt(slot[:], int64(source)); err != nil {
			return err
		}
		if _, err := j.file.WriteAt(slot[:], int64(base)+int64(i)*recentWidth); err != nil {
			return err
		}
	}
	j.incidents[index] = memoryIncident{int(recent), now.Add(2 * time.Minute)}
	return nil
}

func writeSlot(f *os.File, offset int64, width int, value any) error {
	data, err := json.Marshal(value)
	if err != nil {
		return err
	}
	if len(data) >= width {
		return fmt.Errorf("measurement exceeds %d-byte record", width)
	}
	var slot [recentWidth]byte
	for i := range slot[:width] {
		slot[i] = ' '
	}
	copy(slot[:], data)
	slot[width-1] = '\n'
	_, err = f.WriteAt(slot[:width], offset)
	return err
}

func fitSample(s memorySample) memorySample {
	for len(s.Top) > 0 {
		data, err := json.Marshal(s)
		if err == nil && len(data) < recentWidth {
			break
		}
		s.Top = s.Top[:len(s.Top)-1]
		s.MemberLimit = true
	}
	return s
}

func (j *memoryJournal) flushRange() error {
	if j.pending.Count == 0 {
		return nil
	}
	if j.ranges == minuteSlots {
		var pair [2 * minuteWidth]byte
		for i := 0; i < j.ranges; i += 2 {
			_, err := j.file.ReadAt(pair[:], int64(minuteBase+i*minuteWidth))
			if err != nil {
				return err
			}
			var a, b memoryRange
			if err := json.Unmarshal(pair[:minuteWidth], &a); err != nil {
				return err
			}
			if err := json.Unmarshal(pair[minuteWidth:], &b); err != nil {
				return err
			}
			a.Until, a.Count = b.Until, a.Count+b.Count
			a.Min = min(a.Min, b.Min)
			if b.Max > a.Max {
				a.Max, a.MaxAt = b.Max, b.MaxAt
			}
			if b.GroupMax > a.GroupMax {
				a.GroupMax, a.GroupMaxAt = b.GroupMax, b.GroupMaxAt
			}
			if err := writeSlot(j.file, int64(minuteBase+(i/2)*minuteWidth), minuteWidth, a); err != nil {
				return err
			}
		}
		j.ranges /= 2
		j.window *= 2
	}
	err := writeSlot(j.file, int64(minuteBase+j.ranges*minuteWidth), minuteWidth, j.pending)
	if err == nil {
		j.ranges++
		j.pending = memoryRange{}
	}
	return err
}

func amount(value *uint64) uint64 {
	if value == nil {
		return 0
	}
	return *value
}

func footprint(m memoryValues) uint64      { return amount(m.RSS) + amount(m.Swap) }
func groupFootprint(s memorySample) uint64 { return amount(s.Group) + amount(s.GroupSwap) }
func increase(before, after uint64) uint64 {
	if after > before {
		return after - before
	}
	return 0
}

func (j *memoryJournal) record(now time.Time, s memorySample) (bool, error) {
	s.UTC = now.Unix()
	s = fitSample(s)
	if j.next == 0 {
		j.first, j.peak, j.window = s, s, 60
	}
	j.last = s
	if footprint(s.Game) > footprint(j.peak.Game) {
		j.peak = s
	}
	if s.Group != nil && (j.groupPeak.UTC == 0 || groupFootprint(s) > groupFootprint(j.groupPeak)) {
		j.groupPeak = s
	}
	if s.LeaderDelta > j.helperPeak.LeaderDelta {
		j.helperPeak = s
	}
	if err := writeSlot(j.file, int64(j.next%recentSlots)*recentWidth, recentWidth, s); err != nil {
		return false, err
	}
	j.next++
	if j.pending.Count > 0 && s.UTC-j.pending.From >= j.window {
		if err := j.flushRange(); err != nil {
			return false, err
		}
	}
	value := footprint(s.Game)
	if j.pending.Count == 0 {
		j.pending = memoryRange{From: s.UTC, Min: value, Max: value, MaxAt: s.UTC}
	}
	j.pending.Until = s.UTC
	j.pending.Count++
	j.pending.Min = min(j.pending.Min, value)
	if value > j.pending.Max {
		j.pending.Max, j.pending.MaxAt = value, s.UTC
	}
	if group := groupFootprint(s); group > j.pending.GroupMax {
		j.pending.GroupMax, j.pending.GroupMaxAt = group, s.UTC
	}
	if err := writeSlot(j.file, eventBase+8*recentWidth, minuteWidth, j.pending); err != nil {
		return false, err
	}
	critical := s.Available != nil && s.Total != nil && *s.Available < max(512*1024, *s.Total/20)
	const growthThreshold = 256 * 1024
	if j.previous.UTC == 0 {
		j.previous = s
	}
	var growth uint64
	if j.previous.Game.RSS != nil && s.Game.RSS != nil {
		growth = increase(footprint(j.previous.Game), value)
	}
	if j.previous.Group != nil && s.Group != nil {
		growth = max(growth, increase(groupFootprint(j.previous), groupFootprint(s)))
	}
	if s.UTC-j.previous.UTC >= 5*60 || growth >= growthThreshold {
		j.previous = s
	}
	for i := range j.incidents {
		incident := &j.incidents[i]
		if incident.count == 0 || !now.Before(incident.until) || incident.count >= 2*incidentHalf {
			continue
		}
		offset := incidentBase + i*incidentWidth + incident.count*recentWidth
		if err := writeSlot(j.file, int64(offset), recentWidth, s); err != nil {
			return false, err
		}
		incident.count++
	}
	if growth >= growthThreshold || critical && !j.warned {
		j.growthCount++
		if j.firstGrowth.UTC == 0 {
			j.firstGrowth = s
			if err := j.startIncident(0, now); err != nil {
				return false, err
			}
		}
		if j.strongest.UTC == 0 || growth > j.bestGrowth {
			j.strongest, j.bestGrowth = s, growth
			if err := j.startIncident(1, now); err != nil {
				return false, err
			}
		}
		j.latestGrowth = s
		if err := j.startIncident(2, now); err != nil {
			return false, err
		}
		if !now.Before(j.burstReady) {
			j.burstUntil, j.burstReady = now.Add(2*time.Minute), now.Add(3*time.Minute)
		}
	}
	growthEvents := [...]struct {
		kind   string
		sample memorySample
	}{
		{"start", j.first}, {"game-peak", j.peak}, {"last", j.last}, {"first-growth", j.firstGrowth},
		{"strongest-growth", j.strongest}, {"latest-growth", j.latestGrowth}, {"group-peak", j.groupPeak}, {"helper-growth", j.helperPeak},
	}
	for i, event := range growthEvents {
		if event.sample.UTC != 0 {
			event.sample.Kind = event.kind
			if err := writeSlot(j.file, int64(eventBase+i*recentWidth), recentWidth, fitSample(event.sample)); err != nil {
				return false, err
			}
		}
	}
	notify := critical && !j.warned
	j.warned = j.warned || critical
	if growth >= growthThreshold || notify {
		if err := j.file.Sync(); err != nil {
			return false, err
		}
	}
	return notify, nil
}

// Export committed records in chronological order without loading the journal.
func (j *memoryJournal) export(w io.Writer, base, width int, first, count uint64) error {
	var slot [recentWidth]byte
	for i := uint64(0); i < count; i++ {
		index := first + i
		if base == 0 {
			index %= recentSlots
		}
		if _, err := j.file.ReadAt(slot[:width], int64(base)+int64(index)*int64(width)); err != nil {
			return err
		}
		if record := bytes.TrimSpace(slot[:width]); len(record) > 0 && record[0] != 0 {
			if base == 0 {
				var sample struct{ UTC int64 }
				if json.Unmarshal(record, &sample) != nil || sample.UTC > j.last.UTC {
					continue // A newer slot may have overwritten an old sample before a recovery checkpoint.
				}
			}
			if _, err := w.Write(append(record, '\n')); err != nil {
				return err
			}
		}
	}
	return nil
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
