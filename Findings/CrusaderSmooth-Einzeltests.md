# Einzeltests der vier Performance-Funktionen

30. Dezember 2026. Diese Messungen ergänzen den [ersten Vergleich](CrusaderSmooth-Performance.md). Die damalige Kamera wechselte ihre Zielposition einmal pro Simulationstick. Das reicht für eine Aussage über schnelle Bildwechsel nicht aus.

## Messaufbau

Beide Worktrees auf `feature/smooth-perf`. Basis Mods `ba28bc14a513bef7e1d6b6f9920218780a23296c`, APIShared `756ea48da009af21826504ed9c914c9e9ff3dae6`. Getestet wurde der lokale Arbeitsstand einschließlich der Erweiterungen der Suite `Testmods/PerformanceAcceptance`. APIShared 0.127.5 und BugfixesAndQoL 1.0.289 stimmen mit den letzten im ersten Bericht dokumentierten DLL-Prüfsummen überein. Script Extender 2.15.2 und Fixes 1.31.1. Kein zusätzlicher Speed-&-Input-Hybrid. Das SDK und die Plugins wurden unabhängig von den parallelen Chats bereitgestellt.

- Einzelspieler auf einem Hintergrunddesktop. Für Kamera und Zonen jeweils `test_stresstest5.sav`, Karte 800 × 800, Radar 796, Zoom 0,7, 1280 × 720, Zieltempo 90. Nach jedem Laden 90 Aufwärmticks. Der Kontrolllauf verwendet bereits die bestehende Minikartenoption mit 100 ms. Maske 0 deaktiviert die vier neuen Verfahren. Die Masken 1, 2, 4 und 8 aktivieren jeweils genau eine Funktion. Alle Messfenster benutzen dieselben Beobachter.
- FPS messen die Frequenz des Framework-Aufrufs vor dem Rendern. Die Zeit zwischen solchen Aufrufen enthält Wartezeiten. Sie misst keine Eingabelatenz und keine reine GPU-Zeit. p99 benennt die Framezeit, die rund 99 % der Bilder unterschreiten. Die Tabellen mitteln die Einzelwerte der gleich langen Messfenster einschließlich der jeweiligen Perzentile. Ticks/s messen den Fortschritt der Simulation. Schwankende Last und einzelne lange Ticks können vor allem kurze Fenster stark beeinflussen.
- Für die große Fahrt legt die Kamera ihre Position anhand der verstrichenen Echtzeit vor jedem Bild fest. 20 Querbahnen mit 19 durchgängigen Verbindungen zwischen den Bahnen, 39,35 s je Fahrt, horizontal 200 Spalten des isometrischen Rasters pro Sekunde. Die Simulation läuft währenddessen weiter. Ein anderes Tempo der Simulation ändert die Fahrtdauer nicht. Die Bewegung geht direkt über die Spielkamera, ohne Betriebssystemeingaben. Sie bildet die Renderarbeit einer schnellen Kamerafahrt ab, nicht die komplette Eingabeverarbeitung beim Scrollen am Bildschirmrand.
- Pro Ladevorgang zuerst 10 s ruhende Kamera am Beginn der Route, dann die Erstfahrt, anschließend nach Rückkehr zum Ausgangspunkt und 700 ms Pause dieselbe Strecke nochmals. Das erste Stillstandsfenster ist am Kartenrand. Vorher geladene Bereiche bleiben erhalten. „Erstfahrt“ meint die erste ganze Route nach dem Laden.
- Die Abdeckung zählt die Vereinigung der vom Spiel gemeldeten Aktualisierungsrechtecke, begrenzt auf 400 Spalten und 800 Zeilen. Die spielbare Raute im 800er-Koordinatensystem hat versetzte Zeilen. Das Raster ist ein Indikator für die erreichte Fläche, keine pixelgenaue Sichtbarkeitsprüfung. Die ursprüngliche Aufgabe verlangte eine Fahrt über die ganze Karte. Die Route erreicht beide Kartenenden auf beiden Achsen. Kleine Randbereiche sind in der Messung nicht vollständig erfasst.

## Kachelvorbereitung

Je vier gewertete Ladevorgänge pro Zustand. `SP-perf-tilesA` läuft aus, an, `SP-perf-tilesB` an, aus. `SP-perf-warm` beginnt mit einem vollständigen, nicht gewerteten Durchgang ohne Vorbereitung. Dann folgen aus, an, an, aus. Während der 16 gewerteten Fahrten erfasste der Test 319.191 bis 319.200 von 320.000 Rasterpositionen (99,75 % gerundet), 7.360 bis 7.554 Positionswechsel pro Fahrt und Kameramittelpunkte von X=28 bis 767 und Y=33 bis 772. Bei Stillstand blieben Position und Aktualisierungsrechteck konstant.

| Situation | Vorbereitung | FPS | Ticks/s | p95 ms | p99 ms | Frames >8,33 ms | Frames >16,67 ms | Kachelzeit ms/Bild | Vorbereitet |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Stillstand | Aus | 296,25 | 29,46 | 3,94 | 4,70 | 6,25 | 4,50 | 0,0100 | 0 |
| Stillstand | An | 296,00 | 29,21 | 3,98 | 4,80 | 6,50 | 5,00 | 0,0185 | 0 |
| Erste Fahrt | Aus | 257,47 | 26,91 | 5,72 | 8,09 | 89,25 | 28,00 | 0,1757 | 0 |
| Erste Fahrt | An | 258,31 | 26,62 | 5,61 | 7,98 | 83,25 | 29,00 | 0,1881 | 297.366 |
| Wiederholung | Aus | 287,53 | 25,08 | 4,63 | 6,87 | 61,00 | 27,50 | 0,0181 | 0 |
| Wiederholung | An | 285,35 | 24,27 | 4,76 | 7,16 | 71,50 | 28,75 | 0,0332 | 10.215 |

„Vorbereitet“ zählt tatsächlich gelöschte Dirty-Einträge des zusätzlichen Durchgangs. Eine Position kann mehrfach aktualisiert werden. Der Beobachter kostet pro gezähltem Eintrag ebenfalls Arbeit. Die Kachelzeit umfasst die Methode `endTileRefresh` einschließlich ihrer Hooks. Die Zahl der langen Frames ist pro Zeitfenster gemittelt, daher nur innerhalb derselben Situation direkt vergleichbar.

**Reihenfolgeeffekt.** Die Erstfahrt erreichte im ersten Prozess 249,79 FPS ohne und 262,05 FPS mit Vorbereitung. Im zweiten Prozess waren es 251,20 FPS mit und 261,07 FPS ohne. In beiden Fällen war die zweite Ladung schneller. Nach separatem Aufwärmen lagen die Erstfahrten bei 259,52 gegen 260,00 FPS, p99 bei 7,84 gegen 7,77 ms. Bei den Wiederholungsfahrten drehte sich der Unterschied nach dem Aufwärmen sogar um (286,01 gegen 287,21 FPS). Die Stichprobe erlaubt keine sichere Rangfolge für so kleine Effekte.

**Folgerung.** Auf der ersten Fahrt gibt es einen kleinen, unsteten Vorteil für die Bildrate (+0,33 %) und die mäßig langen Frames. Die größeren Ausreißer über 16,67 ms werden nicht konsistent seltener. Bei ruhender Kamera kostet bereits das Suchen zusätzliche Zeit, obwohl nach der Beruhigungsphase keine Kacheln vorbereitet wurden. In dieser Ausführung im Testmodul belassen. Diese Bewertung betrifft die lokale Variante mit 12 Randspalten und 64 Einträgen pro Bild. Sie lässt sich nicht auf alle Vorladestrategien oder auf die fremde DLL übertragen.

## Zonenscan

`SP-perf-zones` mit vier Ladevorgängen in der Reihenfolge aus, an, an, aus. Je 8 s ohne Zone, mit einer registrierten 4×4-Zone und nach deren Entfernung. Im aktiven Fenster wurden insgesamt 790 von 790 Scans je Variante ausgeführt. Bei aktivierter Optimierung entfielen vor der Registrierung alle 616 und nach der Entfernung alle 750 Aufrufe des Originalkörpers. Ein Eintritt oder Austritt einer konkreten Einheit wurde nicht erzwungen.

| Phase | µs je Aufruf aus / an | Ticks/s aus / an |
|---|---:|---:|
| Ohne Zonen | 399,65 / 0,77 | 38,47 / 38,48 |
| Eine Zone | 397,60 / 394,94 | 49,34 / 49,34 |
| Wieder leer | 389,59 / 0,78 | 46,29 / 46,85 |

Der direkte Zeitgewinn von rund 0,39–0,40 ms pro leerem Aufruf ist klar. Der Tickdurchsatz steigt in diesen kurzen Phasen nicht verlässlich. Die Messung spricht für die gemeinsame Abkürzung in APIShared.

## Minikarte bei Bewegung

Bei `SP-perf-radar` blieb die Kamera 10 s stehen, fuhr für 16 s einmal über die Karte und zurück, dann in 4 s dieselbe Strecke. Zum Schluss folgten nach 350 ms Pause 5 s ohne Bewegung. Bei der langsameren Fahrt sank die Zahl der Schritte der angezeigten Radarprojektion von 475 auf 213 pro Messfenster. Bei ruhender Kamera zu Beginn waren es 40 gegenüber 39,5. Im kurzen schnellen Fenster liefen je nach Versuch nur 24 bis 168 Simulationsticks. Dessen Durchsatz ist als Vergleich zu instabil.

Deshalb folgte `SP-perf-pan` mit der gleichen langen Route wie beim Kacheltest. Die Kachelvorbereitung blieb aus. Reihenfolge beider Tests jeweils aus, an, an, aus. Die Zahl der Radaraktualisierungen wird über die Sequenz der angezeigten Projektion erfasst. Sie zählt keine Aufrufe einer Renderfunktion, die keine neue Projektion veröffentlicht.

| Situation | Ticks/s aus / an | FPS aus / an | p99 ms aus / an | Radar aus / an |
|---|---:|---:|---:|---:|
| Stillstand | 31,64 / 40,83 | 296,17 / 296,75 | 4,87 / 4,69 | 38 / 43,5 |
| Erste Fahrt | 28,46 / 30,20 | 259,20 / 263,07 | 7,93 / 7,69 | 1.082 / 477 |
| Wiederholung | 26,73 / 30,94 | 289,23 / 289,00 | 6,69 / 6,49 | 1.023 / 480 |

In vier gleich langen Fahrten pro Variante waren es zusammen 4.210 gegenüber 1.914 Radaraktualisierungen (−54,5 %), 4.344 gegenüber 4.812 Ticks (+10,8 %) und 43.166 gegenüber 43.453 Frames (+0,7 %). Pro 100 Simulationsticks entspricht das 96,9 gegenüber 39,8 Aktualisierungen. Die Reduktion der Radararbeit wiederholt sich bei beiden Durchfahrten. Der Unterschied beim Tickdurchsatz beträgt +6,1 % auf der Erstfahrt und +15,7 % auf der Wiederholungsfahrt. Er ist mit Vorsicht zu interpretieren. Bereits im unbewegten Anfangsfenster gab es große Durchsatzunterschiede, obwohl die Gruppierung nur bei Bewegung greift. Diese Differenz im Stillstand ist kein belegter Gewinn der Funktion. Die bestehende Freigabe über APIShared beibehalten, den Prozentwert nicht verallgemeinern.

## Auswahlarrays

Der Stressspielstand ergab keine geeigneten eigenen Truppen. Im neuen `SP-perf-selection` startet deshalb ein Einzelspielergefecht auf `4spielerkarte.map` mit DoNothing und den Startpositionen 0 und 1. Auf dem Simulationsthread werden 128 eigene Bogenschützen auf freien Feldern nahe dem Burgtor angelegt und geprüft. In derselben Partie wechselt der Test in der Reihenfolge aus, an, an, aus je zwischen 0, 1, 128 und wieder 0 ausgewählten Einheiten. Jeweils 6 s pro Messfenster, Tempo 90. Die Konstruktoren und die Kopiermethode sind in beiden Varianten instrumentiert. Im normalen Spiel installiert der Mod die optionalen Transpiler nur bei eingeschalteter Option.

| Ausgewählt | Ersparnis je Kopie | Ticks/s aus / an | FPS aus / an | p99 ms aus / an |
|---|---:|---:|---:|---:|
| 0 | 80.000 Bytes | 89,83 / 89,83 | 295,85 / 296,02 | 5,08 / 4,73 |
| 1 | 79.992 Bytes | 89,63 / 89,70 | 295,50 / 295,93 | 5,04 / 4,89 |
| 128 | 78.976 Bytes | 89,84 / 89,82 | 295,66 / 296,36 | 5,08 / 4,97 |

Die IDs der Auswahl wurden vor jedem Fenster über `LocalSelectionAPI.TryCapture` abgeglichen. In 4.315 normalen und 4.316 kompakten Kopien gab es keine Abweichung der ausgewählten IDs oder Typen von den jeweiligen Eingabedaten. Die Ersparnis errechnet sich aus den tatsächlichen Arraylängen und zwei int-Werten pro Platz. Zusammen 344.166.488 Bytes weniger neu angelegte Array-Nutzdaten während 48,04 s mit der Funktion. Keine Aussage über die Größe des dauerhaft belegten Arbeitsspeichers. Die Zahl der Aufrufe der Speicherbereinigung laut `GC.CollectionCount(0)` sank von 44 auf 37 in den Messfenstern. Beide Varianten erreichten das eingestellte Tempo. Wegen des möglichen Risikos für Mods, die feste Arraygrößen annehmen, weiter optional lassen.

**Abweichung im Prüfaufbau.** Der direkte Extender-Abruf `GetSelectedChimps()` meldete in diesem Gefecht auch bei deaktivierter Optimierung 0, obwohl die abgeschlossenen Spielzustände 1 bzw. 128 ausgewählte Einheiten mit den erwarteten IDs enthielten. Ursache offen. Die direkte Abfrage ist im Protokoll zum Vergleich erhalten. Die zwei abgebrochenen Vorversuche (fehlende eigene Truppen, dann unpassende Prüfung über diesen Abruf) sind nicht in die Messwerte eingegangen.

## Nachweise und Wiederholung

[Einzelmessungen als CSV](CrusaderSmooth-Einzeltests.csv) mit 83 Fenstern, davon drei ausdrücklich als Aufwärmphase markiert. Spalten mit Zeiten in ms, außer `sec` (Sekunden) und `scanUs` (Mikrosekunden). `over8`, `over16`, `over33` und `over50` zählen Bilder über 8,33 / 16,67 / 33,33 / 50 ms. `saved` zählt Bytes. `covered` zählt Rasterpositionen. Die Beobachter an den Simulationsaufrufen und der Hauptthread grenzen die Fenster unabhängig ab. Daher können sich Tick- und Kopienzahl an einer Grenze um eins unterscheiden.

| Suite PerformanceAcceptance | Tests.ps1-Auftrag |
|---|---|
| SP-perf-tilesA | e4d589c722ad44fe8aef0906e0cc63fc |
| SP-perf-tilesB, SP-perf-radar, SP-perf-zones | b6879699384a4635a0189674c5aa2be1 |
| SP-perf-warm | bf89b4f9776e4a27bd276e87ce78e50b |
| SP-perf-pan | 86ca88753b3d47fa951c9a2ddfc47597 |
| SP-perf-selection | dd6b4f6ca514490d9c67e5bf2b2f347f |

Mit dem Setup aus dem ersten Bericht `./Tests.ps1 doctor -Json`, `./Tests.ps1 validate -Suite PerformanceAcceptance`, `./Tests.ps1 build -Suite PerformanceAcceptance` und für die obigen Kennungen jeweils `./Tests.ps1 run -Test <Kennung> -PluginLayout <Layout> -Timeout 780 -Json`. Alle sieben gewerteten Szenarien bestanden insgesamt 152 Schritte. Die gemeinsame Warteschlange wurde mit den aktiven Projektchats abgestimmt. Alle Aufträge einschließlich der abgebrochenen Vorversuche meldeten Wiederherstellung. Es wurden weder Eingabelatenz noch Grafikfehler, Multiplayer oder die Kombination mit fremden Mods neu geprüft.
