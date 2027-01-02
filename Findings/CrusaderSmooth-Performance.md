# Crusader Smooth und Speed & Input im Vergleich

## Ausgangspunkt

Beide Worktrees liegen auf `feature/smooth-perf`. Ausgangsstände sind Mods `ba28bc14a513bef7e1d6b6f9920218780a23296c` und APIShared `756ea48da009af21826504ed9c914c9e9ff3dae6`. Die Messung bezieht sich auf den lokalen Arbeitsstand.

- [Crusader Smooth 1.2.0 von Poe67](https://www.nexusmods.com/strongholdcrusaderdefinitiveedition/mods/316?tab=description) gab den Anstoß für Auswahl, Kartenrand und Minikarte. Siehe auch die Credits in beiden Projekten.
- [CrynCara, Speed & Input](https://github.com/CrynCara/CrusaderDE-dev) lieferte die Idee für den leeren Zonenscan. Der lokal geprüfte Dev-Klon steht auf `64cfe60b6893b1e10feb6304f1e0ff8ec9c73c1b`.
- Getestete Spieldateien (SHA-256) sind CrusaderDE.dll `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` und Assembly-CSharp.dll `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`.
- Spielstand `test_stresstest5.sav` mit SHA-256 `62D623AB104505F7B7B22A231FA5D1735EE6195D4EEBEB0D577B6ECF063D7053`. Der Spielstand ist lokal vorhanden und wird nicht mitgeliefert.

## Abgrenzung zu CrynCaras Arbeit

- `IdleTriggers.cs` prüft dieselbe Collection. Bei einer Zusammenführung reicht der gemeinsame Prefix in APIShared. Ohne Zonen entfallen der Durchlauf und die temporäre Menge. Bei registrierten Zonen laufen die originale Eintritts- und Austrittslogik weiter. Die Prüfung gilt für jeden Aufruf und hat keinen zwischengespeicherten Zustand pro Karte.
- `SpeedPart.cs` ersetzt in `EngineInterface.run` unter anderem den Aufruf von `CopyPlayStateStruct`. `State.Copy` verwendet beim Neuaufbau weiter diese Methode und kopiert im schnellen Pfad einen gespeicherten Zustand. Die hier getestete Lösung behält die ursprüngliche Kopie mit den vorhandenen Extender-, Audio- und Reparatur-Hooks. Sie verändert nur die zwei Auswahllängen beim Aufbau. Bei einer wiederverwendeten Kopie lässt sich die Einsparung nicht nochmals anrechnen. Fremde Leser müssen sich an `numSelectedChimps` halten.
- Für die Minikarte greifen in Speed & Input der native Aufrufer und der Upload über `FrameStart` ineinander. Die gemeinsame Lösung nutzt den bestehenden APIShared-Radar-Hook. Ein weiterer Taktgeber am Aufrufer würde die Logik überlagern. Im gemeinsamen Code sollten die Anforderungen bei APIShared registriert werden. Die Taktung nach Simulationsschritten hat Vorrang. Alte Registrierungen behalten sofortige Kamerawechsel.
- Der Kachelversuch bearbeitet nur ausstehende Randspalten bereits aktiver Zeilen im Anschluss an die sichtbaren Aktualisierungen. Die sichtbare Arbeit wird nie gekürzt. Ein Zeitlimit von rund 0,33 ms und maximal 64 vorbereitete Kacheln begrenzen die erste Schleife. Eine einzelne Aktualisierung und der zweite Durchgang können darüber hinausgehen.

## Messverfahren

`Tests.ps1` mit isoliertem APIShared-Vollbuild, Script Extender 2.15.2, Fixes 1.31.1, BugfixesAndQoL und InGameTestFramework mit der Suite `PerformanceAcceptance`. Alle Varianten im selben Testaufbau. Maske 0 enthält die bisherigen Optimierungen einschließlich der 100-ms-Minimap-Einstellung. Die Beobachter und die installierten Hooks bleiben auch im Kontrolllauf aktiv. Der Vergleich misst den Unterschied beim Einschalten der Funktionen. Er misst weder reines Vanilla noch den Mehrpreis für das Installieren aller Hooks.

Pro Fenster frischer Ladevorgang, Karte 800, Radar 796, Zoom 0,7, 1280 × 720 auf einem eigenen Windows-Desktop. Spieltempo 90, nach 90 Aufwärmticks je 540 Simulationsticks. Die Kamera fährt eine dreieckförmige Strecke mit 180 Ticks Periodendauer und 45 Kacheln Auslenkung auf beiden Spielachsen. Alle Tests im Einzelspieler, ohne globale Eingaben. Ticks/s bezieht sich auf den Extender-Tick. FPS und Perzentile beziehen sich auf die Abstände der Framework-Frames. Die Zeiten der Hooks umfassen ihre Instrumentierung und mögliche Wartezeiten. GC steht für die Änderung von GC.CollectionCount(0). Radar zählt Sequenzschritte der angezeigten Projektion.

## Einzelvergleiche

Masken 1 für Zonenscan, 2 für Auswahl, 4 für Kachelvorbereitung, 8 für Minikarte. Addition kombiniert die Funktionen. Auftrag `1c43d136243b4c30bb4045f566c71c01` vom 30.12.2026 mit `SP-perf-forward` und `SP-perf-reverse`. Beide Prozesse bestanden jeweils 38 Schritte. Der erste Block beginnt mit 0, der zweite mit 15.

| Maske | Ticks/s | FPS | p95 ms | p99 ms | max ms | GC | Scan ms/Tick | Kacheln ms/Frame | Vorbereitet | Radar |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 0 | 27.23 | 292.47 | 4.503 | 6.006 | 21.277 | 13 | 0.43269 | 0.01688 | 0 | 538 |
| 1 | 27.72 | 292.93 | 4.371 | 5.878 | 23.27 | 12 | 0.00086 | 0.017 | 0 | 537 |
| 2 | 27.08 | 293.05 | 4.48 | 5.788 | 24.952 | 10 | 0.44329 | 0.01686 | 0 | 538 |
| 4 | 26.46 | 292.82 | 4.365 | 5.898 | 22.024 | 11 | 0.43424 | 0.03957 | 6096 | 538 |
| 8 | 31.64 | 292.54 | 4.29 | 5.878 | 23.281 | 12 | 0.42155 | 0.01797 | 0 | 214 |
| 15 | 30.9 | 292.01 | 4.372 | 6.161 | 24.637 | 10 | 0.00084 | 0.03545 | 6096 | 211 |
| 15 | 29.79 | 289.3 | 4.395 | 7.065 | 18.827 | 12 | 0.00079 | 0.03639 | 6096 | 211 |
| 8 | 31.02 | 294.2 | 4.247 | 5.482 | 19.488 | 10 | 0.42697 | 0.01822 | 0 | 217 |
| 4 | 25.61 | 291.23 | 4.481 | 6.124 | 22.96 | 15 | 0.45482 | 0.04006 | 6096 | 538 |
| 2 | 26.22 | 292.14 | 4.421 | 5.95 | 25.08 | 13 | 0.44256 | 0.01965 | 0 | 539 |
| 1 | 26.08 | 291.43 | 4.432 | 6.148 | 24.827 | 13 | 0.00093 | 0.02113 | 0 | 538 |
| 0 | 26.38 | 291.52 | 4.462 | 6.057 | 24.137 | 12 | 0.45215 | 0.0197 | 0 | 538 |

Die Prozentangaben vergleichen die arithmetischen Mittel der jeweils beiden Durchsätze. Die Kontrollwerte selbst liegen rund 3 % auseinander. Kleine Abweichungen sind mit zwei Wiederholungen kein verlässlicher Geschwindigkeitsnachweis.

- **Zonen**. Der gemessene Aufwand sank von 0,44242 auf 0,00089 ms/Tick. Der Durchsatz stieg im Mittel um 0,35 %, mit unterschiedlichem Vorzeichen in beiden Läufen. Das Testmodul legte beim Aufwärmen eine echte Zone an und entfernte sie erst nach einem Originalaufruf. Ohne Zonen entfielen alle 540 Scans pro Fenster.
- **Auswahl**. Im Mittel −0,58 % Durchsatz und 11,5 gegenüber 12,5 Speicherbereinigungen. Der Allokationszähler lieferte 0 und ist nicht auswertbar. Die Nutzdatenersparnis errechnet sich aus zwei int-Arrays mit je 10.000 statt n Elementen, also 8 × (10.000 − n) Bytes pro Kopie. Die Längen 0, 1, 128, 9.999 und 10.000 wurden separat am Konstruktor geprüft. Bei den echten Kopien wurden die belegten Einträge gegen das Quellarray geprüft. Diese Prüfungen ersetzen keine Bedienungstests mit großen Truppenauswahlen. Die Option `[Performance] CompactSelectionStorage` bleibt in BugfixesAndQoL standardmäßig aus. Sie setzt zusätzlich die lokalen Vanilla-Optimierungen voraus. Bei ausgeschalteter Option installiert der reguläre Mod die beiden Transpiler nicht.
- **Kacheln**. Beide Male 6.096 vorbereitete Einträge. Die Zeit in endTileRefresh stieg von 0,0183 auf 0,0398 ms pro Frame. Der Durchsatz sank um 2,87 %. Für die langsamen Frames ist kein konsistenter Vorteil sichtbar. Der Versuch liegt daher nur in der Testsuite.
- **Minikarte**. 31,33 gegenüber 26,805 Ticks/s (+16,88 %), im Mittel 215,5 statt 538 Projektionsschritte. Die vorhandene Host-Option erlaubt nun bei anhaltenden kleinen Kamerabewegungen das Gruppieren bis zum 33-ms-Intervall. Eine Aktualisierung erfordert weiter einen Aufruf des Spiels. Die Zeit ist keine garantierte maximale Anzeigelatenz. Der erste Schritt, der Stillstand mit ausstehender Bewegung, Sprünge, Zoom, Drehung und Pause bleiben von der Gruppierung ausgenommen.
- **Alle vier**. +13,21 % Durchsatz, p99 im Mittel 6,61 statt 6,03 ms. Der zusätzliche Kachelaufwand lohnt sich hier nicht.

## Zweite Messreihe nach der Auswahl

`SP-perf-final`, Auftrag `f89ef4d993884cb29e7a809f9e858f69`, 38 Schritte bestanden. Die Kachelvorbereitung wurde ins Testmodul verschoben und in dieser Reihe deaktiviert. Die Suite installiert beim Start auch die optionalen Hooks für alle Kontrollfenster und setzt die Funktionen pro Messfenster gezielt. Maske 9 entspricht den vorgesehenen aktiven Funktionen bei eingeschalteter Minikartenoption, Maske 11 schaltet zusätzlich die kompakten Arrays ein.

| Maske | Ticks/s | FPS | p95 ms | p99 ms | max ms | GC | Scan ms/Tick | Kacheln ms/Frame | Vorbereitet | Radar |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 0 | 27.31 | 292.87 | 4.446 | 5.995 | 24.368 | 13 | 0.44185 | 0.01746 | 0 | 538 |
| 9 | 30.33 | 292.35 | 4.311 | 5.88 | 23.745 | 11 | 0.00085 | 0.01852 | 0 | 210 |
| 11 | 29.75 | 292.12 | 4.295 | 5.845 | 26.111 | 10 | 0.00088 | 0.02152 | 0 | 221 |
| 11 | 29.89 | 293.02 | 4.315 | 5.557 | 24.359 | 9 | 0.00088 | 0.02085 | 0 | 214 |
| 9 | 31.4 | 292.93 | 4.257 | 5.803 | 24.118 | 12 | 0.00087 | 0.0203 | 0 | 207 |
| 0 | 26.15 | 290.95 | 4.519 | 6.255 | 24.047 | 13 | 0.46187 | 0.01945 | 0 | 539 |

Die Kontrollfenster erreichten 26,73 Ticks/s und 291,91 FPS. Mit Zonenscan-Optimierung und Minikartenänderung waren es 30,865 Ticks/s (+15,47 %) und 292,64 FPS. Das mittlere p95 sank von 4,48 auf 4,28 ms. Die beiden Fenster mit kleinen Arrays erreichten 29,82 Ticks/s (+11,56 % gegenüber 0) und jeweils 43.200.000 Bytes weniger Array-Nutzdaten bei 540 leeren Auswahlen. Die Zahl der Speicherbereinigungen sank von 11,5 auf 9,5 gegenüber Maske 9. Der Vergleich misst keinen dauerhaft geringeren Speicherverbrauch. Zwischen den Reihen kann sich die Systemlast ändern. Insbesondere lässt sich aus dem höheren Einzelwert der Minikarte in der ersten Reihe kein Nachteil durch den Zonenscan ableiten.

Lokale Prüfsummen (SHA-256) im abschließenden Lauf

- APIShared 0.127.5 `71554F90531FD5EE0DF9BC0799AF5AD4228B42AD93118CF011A77813D847DB25`
- BugfixesAndQoL 1.0.289 `37CBF064025BFF5A635B53C5CC2F34383C0B626FF08A355115610BC8C9E9B439`

## Kompatibilitätslauf

`SP-perf-compat`, Auftrag `7b9e9743a0444867b6502966c65e88fa`, 14 Schritte bestanden. Das zweite Layout enthielt zusätzlich den lokalen Hybrid aus `.work/a/speed-input/001/hybrid`, Speed & Input 0.5.0 mit SHA-256 `A312FFB3167A6B2121BD3160DA23A614A55A683E1DB5082374908275F3E318D7`. Der Hybrid ist ein älterer Integrationsstand. Das Protokoll bestätigt die Registrierung der Eingabe- und Ticksteuerung, den Einbau der sechs Puffer, den eigenen Zonenscan-Prefix und die Registrierung beim gemeinsamen Radar. Das ist ein Funktionstest bei Tempo 90. Der beschleunigte Pfad oberhalb 90 wurde nicht geprüft.

- 180 Ticks mit Maske 9 ergaben 178 Projektionsschritte, 180 übersprungene Scans und 180 korrekte Kopien.
- 180 Ticks mit Maske 11 ergaben 179 Projektionsschritte, 180 übersprungene Scans und 180 korrekte kompakte Kopien.
- Das praktisch tickgenaue Neuzeichnen passt zur Vorrangregel für die vorhandenen Anforderungen. Der Hybrid registriert seine eigene Tickvorgabe und kennt die neue Freigabe über `SetPanInterval` noch nicht. In einer gemeinsamen Fassung die optische Taktung für normale Geschwindigkeit an einer Stelle entscheiden, die Zustimmung anderer Nutzer respektieren und die beschleunigte Simulation getrennt messen. Die beiden Prefixe am Trigger-Manager durch den gemeinsamen ersetzen. Für die Kombination lässt sich aus dieser kurzen Prüfung kein Geschwindigkeitsgewinn ableiten.

## Nachstellen und Grenzen

1. Im separaten Worktree APIShared mit `build.bat /workspace /tests:full /nopause /noinstall` bauen. BugfixesAndQoL gegen das zugehörige SDK bauen und mit Script Extender und Fixes in einem eigenen temporären Pluginlayout bereitstellen. APIShared und das Testframework stellt der Runner bereit.
2. `./Tests.ps1 doctor -Json`, `./Tests.ps1 validate -Suite PerformanceAcceptance` und `./Tests.ps1 build -Suite PerformanceAcceptance` ausführen. Die verschachtelten Worktrees verwenden die gemeinsame Warteschlange des äußeren Workspace.
3. Jeweils `./Tests.ps1 run -Test SP-perf-final -PluginLayout <Layout> -Timeout 780 -Json` mit der gewünschten Testkennung verwenden. Für die Einzelvergleiche `SP-perf-forward,SP-perf-reverse` angeben. Für `SP-perf-compat` den Hybrid ins separate zweite Layout legen und dessen Registrierung im Log prüfen. `PERF_SETUP` und `PERF_RESULT` aus den zugehörigen LogOutput.log auswerten. Die ursprünglichen Einzelläufe hatten die Kachelvorbereitung noch im Mod. Im aktuellen Stand stellt die Testsuite dieselbe Logik bereit.
4. Alle fünf Spielstarts einschließlich Probelauf meldeten verifizierte Wiederherstellung. 136 Schritte bestanden. Die gezielten UI- und Hook-Prüfungen liefen ohne Konfliktbefund. Im APIShared-Vollbuild wurde `ScannedFriendConsumersBindOnlyPinnedInternals` übersprungen. Warnungen zur Assemblyauflösung bei MSBuild und zum R3-Typscan von HarmonyX traten auf. Es gab keine gemeldeten Fehler der getesteten Funktionen.

Aussagebereich ist diese Kamerafahrt im Einzelspieler. Keine Messung der Eingabeverzögerung, keine Sichtprüfung auf Grafikfehler, kein Test mit zwei Spielern, im Editor oder mit allen Fremdmods. Die zweiteilige API-Erweiterung vor dem Zusammenführen gegen den dann aktuellen Entwicklungsstand erneut prüfen. Kein Merge oder Release aus diesem Versuch.
