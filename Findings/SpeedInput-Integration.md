# Speed & Input mit APIShared und BugfixesAndQoL

31. Dezember 2026. **Trigger und Minikarte gemeinsam einsetzen. Kompakte Auswahlarrays als Option behalten.** Die geringere Datenmenge ist auch mit CrynCaras beschleunigtem Zustandswechsel messbar. Die [Einzeltests](CrusaderSmooth-Einzeltests.md) behandeln zusätzlich aktive Triggerzonen und Kachelvorbereitung. Die Kachelvorbereitung bleibt außerhalb der Laufzeitmods.

## Zusammenspiel

- APIShared übernimmt den einzigen produktiven Prefix für GameTriggerManager.Update. Er liest die aktuelle Zonensammlung bei jedem Aufruf. Bei vorhandenen Zonen bleibt die Originalfunktion zuständig. ScriptExtenderFixes.SkipEmptyTriggerScan in APIShared kann das Verfahren abschalten. Speed & Input respektiert seine bisherige Option SkipIdleTriggerScan. Bei false fordert es über RequireFullScan bis zum Neustart vollständige Durchläufe an.
- Speed & Input stimmt bei aktivem MinimapDecoupleUpTo90 der Bündelung kleiner Kamerabewegungen zu. Die vorhandene Grenze von 16 normalen SP-Ticks bleibt bestehen. BugfixesAndQoL meldet bei eingeschalteter Minikartenoption 100 ms an. Alle im jeweiligen Modus beteiligten Anfragen müssen der Bündelung zustimmen. Bei fortlaufender Bewegung darf das angezeigte Bild bis zum nächsten fälligen Update hinterherlaufen (Zielintervall 33 ms zuzüglich Frame-Taktung). Bild und Klicktabelle gehören zur gleichen Aktualisierung. Stopp mit Restversatz, Sprung, Drehung und Zoom erzwingen eine Neuzeichnung. Bei beschleunigtem SP bleibt das bisherige Verfahren erhalten.
- In MP setzt Speed & Input keinen neuen Zeitgeber. Dort steuert die aktive BugfixesAndQoL-Option die Bündelung. Alte SDKs ohne die neuen Dienste erhalten eine Warnung. Dann fehlen die jeweilige Optimierung und insbesondere der frühere lokale Trigger-Prefix von Speed & Input. Die drei Arbeitsstände gemeinsam ausliefern.
- Grundlage sind [CrynCaras Speed & Input](https://github.com/CrynCara/CrusaderDE) und Ideen aus [Crusader Smooth von Poe67](https://www.nexusmods.com/strongholdcrusaderdefinitiveedition/mods/316?tab=description). Die Credits stehen auch in den beteiligten Projekten.

## Auswahlarrays im Einzelspieler

Auf 4spielerkarte.map mit 128 eigenen Bogenschützen je Profil vier Blöcke in der Reihenfolge normal, kompakt, kompakt, normal. In jedem Block 0, 1, 128, 0 ausgewählte Einheiten für je drei Sekunden. ID-Abgleich vor den Fenstern und Datenvergleich bei jeder echten Kopie. Nur die Test-Suite schaltet die Option innerhalb einer Partie um. Die Werte zeigen normal → kompakt. FPS und p99 sind Mittelwerte der acht Fenster je Variante, GC die Summe der Generation-0-Zählerdifferenzen.

| Profil | echte Kopien | weniger Arraydaten je Sekunde | GC | FPS | p99 in ms |
|---|---:|---:|---:|---:|---:|
| Tempo 90 | 2.164 → 2.161 | 7,17 MB | 20 → 16 | 293,27 → 294,76 | 5,50 → 5,04 |
| Tempo 900, Standard | 21.639 → 21.631 | 71,75 MB | 57 → 22 | 281,63 → 292,40 | 8,48 → 5,64 |
| Tempo 900, Wiederverwendung | 6.990 → 7.077 | 23,48 MB | 32 → 20 | 290,91 → 294,86 | 6,10 → 5,16 |

Die Simulation hielt jeweils das Solltempo annähernd. Keine Abweichungen bei den geprüften Kopien. Die Ersparnis berechnet sich aus zwei int-Arrays, 8 × (10.000 − tatsächliche Länge) Byte pro realer Kopie. Sie beschreibt vermiedene Array-Nutzdaten, keine Messung des gesamten Speicherverbrauchs. Im gespielten Standardprofil exportierte Speed & Input bei Tempo 900 jeden Schritt. Mit testweise auf false gesetztem ExportOnDemandOnlySpectator wurden 14.681 bzw. 14.593 Zustände wiederverwendet. Diese Zähler umfassen auch die kurzen Übergänge an den Fenstergrenzen. Die Einstellung wurde im Test zurückgesetzt. Der Versuch empfiehlt keine Änderung dieser für Mauszeigerdaten relevanten Einstellung.

Die kurzen Messungen erlauben keine allgemeine FPS-Prognose. Der stärkste Befund ist die geringere Allokation bei hohem Tempo. Performance.CompactSelectionStorage bleibt in BugfixesAndQoL standardmäßig aus. Drittmods, die direkt auf freie Plätze bis Index 9.999 zugreifen, könnten mit verkürzten Arrays scheitern.

## Multiplayer

Reale private Partie auf Back to Back.map mit unterschiedlichen lokalen Kamerabewegungen. Je Rechner vier Fenster zu 360 Ticks mit 0, 33, 33, 0 ms Freigabe zur Bündelung. Die übrigen Minikartenregeln blieben aktiv. In jeder Variante liefen 720 Simulationsticks je Rechner. FPS aus Gesamtbildern pro Gesamtzeit.

| Gerät | Minikartenupdates | Änderung | FPS | Ticks/s |
|---|---:|---:|---:|---:|
| Host | 712 → 251 | −64,7 % | 287,8 → 292,3 | 75,15 → 74,70 |
| Client | 658 → 285 | −56,7 % | 153,1 → 152,4 | 75,25 → 74,65 |

Beide Rechner blieben im echten MP. Beide übersprangen jeweils 1.440 leere Triggerdurchläufe. Der beschleunigte SP-Pfad blieb inaktiv. Keine fehlerhaften Daten bei 2.912 Auswahlkopien mit Standardlängen. Host 16/16 und Client 11/11 Schritte bestanden. Die geringere Anzahl an Aktualisierungen ist deutlich. Ein durchgängiger FPS-Vorteil auf beiden Rechnern ist nicht belegt. Geprüft wurde eine kurze Partie ohne erzwungenen Resync, ohne aktiven Zonenwechsel und ohne kompakte Arrays. Keine Messung von Eingabelatenz oder visueller Qualität.

## Schnelle Kamerafahrt im Einzelspieler

Vier Ladevorgänge von test_stresstest5.sav, Karte 800 × 800, Zoom 0,7, Radar 796, Zieltempo 90. Reihenfolge aus, an, an, aus. Je zehn Sekunden Stillstand und zweimal 39,35 Sekunden Fahrt über 20 Bahnen wie in den Einzeltests. Jede Fahrt erfasste mindestens 319.137 von 320.000 Positionen des isometrischen Rasters. Zwei Fenster je Tabellenwert, Mittelwerte für Geschwindigkeiten und Perzentile, Summen für Aktualisierungen.

| Abschnitt | Ticks/s aus → an | FPS aus → an | p99 in ms aus → an | Minikartenupdates aus → an |
|---|---:|---:|---:|---:|
| Stillstand | 36,03 → 39,48 | 294,81 → 295,61 | 5,34 → 5,13 | 84 → 89 |
| Erste Fahrt | 28,79 → 31,55 | 198,19 → 226,82 | 11,01 → 9,73 | 2.205 → 952 |
| Wiederholung | 29,38 → 34,55 | 270,37 → 274,51 | 7,85 → 7,65 | 2.231 → 1.015 |

Über die Fahrten zusammen sank die Zahl der Aktualisierungen von 4.436 auf 1.967 (−55,7 %), bei 4.578 bzw. 5.204 Ticks. Pro 100 Ticks sind das 96,9 → 37,8. Die FPS lagen bei der Erstfahrt um 14,4 % und bei Wiederholung um 1,5 % höher. Bereits ohne Bewegung schwankte der Durchsatz stark. Die Bündelung greift dort nicht. Aus dem beobachteten Tickgewinn lässt sich daher kein verlässlicher allgemeiner Geschwindigkeitsgewinn ableiten.

## Reproduktion und Nachweise

Drei getrennte Arbeitsstände auf feature/smooth-perf mit lokalen Änderungen. Basen und SHA-256 der getesteten DLLs folgen.

| Projekt | Commit der Basis | DLL |
|---|---|---|
| Meine Mods, BugfixesAndQoL 1.0.289 | ba28bc14a513bef7e1d6b6f9920218780a23296c | 37CBF064025BFF5A635B53C5CC2F34383C0B626FF08A355115610BC8C9E9B439 |
| APIShared 0.127.5 | 756ea48da009af21826504ed9c914c9e9ff3dae6 | ED3FE0BF1791F50FEAB1A6F231B3564F316C5D0C73795CB84ADAF4D861EE3C5C |
| CrusaderDExCara, Speed & Input 0.6.0 | 5bc54953f8323026aefc4d6595c3c5ca2853fb83 | B7945DC82BB68AE0E5A4955F7FBC30803FFDFE794B7AB145C7E4CAA2F970BC37 |

Das isolierte Layout enthält Script Extender 2.15.2, Fixes 1.31.1, BugfixesAndQoL und Speed & Input. Das Framework stellt das lokale APIShared-Paar und die Testmodule bereit. Vollständiger APIShared-Build, dann Speed & Input mit ApiSharedDir und DirectoryBuildTargetsPath aus demselben Worktree bauen. Im Mods-Worktree `./Tests.ps1 doctor -Json`, `./Tests.ps1 validate -Suite PerformanceAcceptance`, `./Tests.ps1 build -Suite PerformanceAcceptance`, dann je Test `./Tests.ps1 run -Test <Kennung> -PluginLayout <Layout> -Timeout 1200 -Json`. Die Tests liefen über die mit den aktiven Projektchats abgestimmte Warteschlange auf Hintergrunddesktops. Alle Aufträge meldeten die Wiederherstellung der Installation.

- SP-perf-combo-normal 04ec208d99274310aa7ff05961956bf2
- SP-perf-combo-fast 417969dd049942caa6cd36217eca6e51
- SP-perf-combo-reuse ec03611b622344f39634f630a09a6754
- SP-perf-combo-pan 5e9a00ceec0e481a87bccaf35f879003
- MP-perf-joined-host mit MP-perf-joined-client paired-6947916f3a6f

[Messfenster als CSV](SpeedInput-Integration.csv). SP-Masken enthalten 1 für den Triggerpfad, 2 für kompakte Arrays und 8 für die Bündelung von Kamerabewegungen. MP verwendet direkt pan in Millisekunden. Die Messung zählt angezeigte Minikartenbilder über die Sequenznummer. FPS sind Aufrufe des Frameworks vor dem Rendern. Die Messreihen isolieren die Zusatzwirkung der Bündelung bzw. der Arrays bei aktiver Triggeroptimierung. Sie messen keinen Gesamtgewinn gegenüber Vanilla.
