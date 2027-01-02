# Gemeinsamer Ingame-Test nach Übernahme in die Entwicklungsbranches

31. Dezember 2026. **Triggeroptimierung und Minikartenbündelung übernommen.** Kompakte Auswahlarrays bleiben in BugfixesAndQoL unter `Performance.CompactSelectionStorage` optional und standardmäßig aus. Drittmods könnten feste Arraylängen erwarten. Die Kachelvorbereitung ist ausschließlich im Testmodul enthalten.

Die [Umsetzung und der erste Vergleich](SpeedInput-Integration.md) dokumentieren die Zuständigkeiten sowie die Beiträge von [CrynCara](https://github.com/CrynCara/CrusaderDE) und [Poe67](https://www.nexusmods.com/strongholdcrusaderdefinitiveedition/mods/316?tab=description). Die folgenden Messungen betreffen die in die aktuellen Branches übertragenen Änderungen.

## Multiplayer mit erzwungenem Resync

Private Partie auf Back to Back.map mit entgegengesetzten Kamerafahrten. Die Kamera- und Hook-Prüfungen liefen vor und nach dem Resync. Je Phase und Gerät vier Messfenster mit je 360 Ticks. Ohne und mit Bündelung waren die übrigen Minikartenregeln identisch.

- Auf dem Client verringerte MakeDesync bei Tick 1904 die Lebenspunkte eines Lords von 150.000 auf 149.999.
- Beide Geräte meldeten Start und Abschluss genau einer Reparatur bei Tick 2016. Der Host benötigte 683 ms und der Client 780 ms. Der Client bestätigte anschließend exakt 150.000 Lebenspunkte und `restored=True`.
- APIShared meldete beidseitig 19 übereinstimmende Datensätze und null angeforderte Datensätze. Der Test belegt die native Reparatur und den Abgleich der Moddaten. Er erzwang keine Übertragung divergierender privater Moddaten.
- Host 21/21, Client 17/17 Schritte bestanden. Je Gerät 2.880 leere Triggerdurchläufe übersprungen. Ein produktiver Trigger-Prefix, kein beschleunigter SP-Pfad im MP, keine Abweichung bei 5.771 geprüften Auswahlkopien mit normalen Arraylängen.

| Minikartenupdates je 720 Ticks | Ohne Bündelung | Mit Bündelung |
|---|---:|---:|
| Host vor Resync | 711 | 246 |
| Host nach Resync | 711 | 246 |
| Client vor Resync | 665 | 264 |
| Client nach Resync | 672 | 271 |

## Auswahltests im Einzelspieler

Je Profil normale → kompakte Arrays, acht Messfenster pro Variante mit 0, 1 oder 128 ausgewählten Einheiten. Keine Datenabweichung bei 61.676 Kopien. Die Arrayersparnis beschreibt vermiedene Nutzdaten der beiden int-Arrays. GC zählt Speicherbereinigungen der Generation 0. Die FPS sind Mittelwerte der Fenster.

| Profil | weniger Arraydaten je Sekunde | GC | FPS |
|---|---:|---:|---:|
| Tempo 90 | 7,18 MB | 22 → 19 | 293,05 → 294,55 |
| Tempo 900 | 71,79 MB | 58 → 22 | 284,50 → 294,09 |
| Tempo 900, Wiederverwendung | 23,43 MB | 31 → 21 | 291,40 → 294,56 |

## Kamerafahrten im Einzelspieler

Vier Ladevorgänge von test_stresstest5.sav auf der 800 × 800 großen Karte. Zieltempo 90, Radar 796, Zoom 0,7. Reihenfolge aus, an, an, aus. Je zehn Sekunden Stillstand und zwei Fahrten über je 39,35 Sekunden auf 20 Bahnen. Mittelwerte der Fenster und Summen der Aktualisierungen.

| Abschnitt | Ticks/s aus → an | FPS aus → an | p99 in ms aus → an | Minikartenupdates aus → an |
|---|---:|---:|---:|---:|
| Stillstand | 30,94 → 36,38 | 296,05 → 295,90 | 4,90 → 4,73 | 74 → 85 |
| Erste Fahrt | 28,68 → 31,86 | 224,13 → 214,38 | 9,40 → 10,28 | 2.190 → 985 |
| Wiederholung | 25,41 → 29,77 | 273,59 → 279,20 | 7,77 → 7,07 | 1.948 → 941 |

Während der Fahrt sank die Zahl der Minikartenupdates von 4.138 auf 1.926 (−53,5 %), je 100 Ticks von 97,2 auf 39,7. Die FPS lagen bei der Erstfahrt um 4,4 % niedriger, bei Wiederholung um 2,1 % höher. Der frühere FPS-Gewinn auf der ersten Fahrt ließ sich nicht reproduzieren. Auch bei ruhender Kamera schwankte der Durchsatz deutlich. Der belastbare Befund ist die Verringerung der Minikartenarbeit. Ein durchgängiger FPS-Vorteil ist nicht belegt.

## Getestete Arbeitsstände

Lokale Änderungen auf den unten angegebenen Basen. Der APIShared-Stand wurde nach dem Vollbuild um 02:47 Uhr für den Test isoliert. Spätere Änderungen anderer Chats an der Fortsetzung von Spielständen sind nicht Gegenstand dieses Laufs.

| Projekt und Branch | Git-Basis | SHA-256 der DLL |
|---|---|---|
| BugfixesAndQoL 1.0.289 auf develop | 9ad2da67d94b0d3e893f13f0e31e66c53cf80815 | 059CCD7A0943B468DA401990E7564739D6D22AA75658C5429B9FC753984F3126 |
| APIShared 0.127.7 auf dev/Serpens66 | 2d96433290f70dd73cd8ec53b0f9f53750dc19a8 | DACEB66D4D4927587E324B3DA00184D7E726E564FF553F44BAC329463E3BF7AA |
| Speed & Input 0.6.0 auf codex/shared-true-game-speed | 5bc54953f8323026aefc4d6595c3c5ca2853fb83 | 59328A57DB863CF5CD8B6CFA2336A015C46C08418D3AA0B862A2B95D3FA768D9 |

Das Layout enthielt außerdem Script Extender 2.15.2 und Fixes 1.31.1. Nur für MP kam MakeDesync 0.2.2 hinzu. APIShared-Vollbuild mit /workspace /tests:full /nopause /noinstall, APISharedTests mit 2.337 bestandenen Tests und einem übersprungenen Test (ScannedFriendConsumersBindOnlyPinnedInternals). Test-SharedBoundaries für BugfixesAndQoL nach Ergänzung des Vertrags für AdvantageRuntime bestanden. BugfixesAndQoL direkt mit MSBuild in Debug, Speed & Input in Release. Tests.ps1 doctor sowie validate und build für PerformanceAcceptance bestanden.

Für die Wiederholung im Mods-Workspace `./Tests.ps1 run -Test <Kennung> -ApiRoot <SDK-BepInEx> -PluginLayout <Layout> -Timeout 1200 -Json` verwenden. Die vier SP-Kennungen lassen sich als kommaseparierte Serie ausführen. Die gemeinsame Warteschlange meldete beide Aufträge als bestanden und die Installationen als wiederhergestellt.

- MP-perf-resync-host mit MP-perf-resync-client, paired-3560a9023a61
- SP-perf-combo-normal, c853039a8d9348a881131acb7805b7d5
- SP-perf-combo-fast, 44aba4ece18941a086a78721d42a06e8
- SP-perf-combo-reuse, c1fc9a9e29ae4d5ea615018ed9e18173
- SP-perf-combo-pan, ab48a871d1474587a9e3eafb2344a24d

[Alle Einzelmessungen](SpeedInput-Resync.csv). Masken wie im ersten Vergleich. Es wurden weder Eingabelatenz noch Bildqualität oder beliebige Drittmods geprüft.
