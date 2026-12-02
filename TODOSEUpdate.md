# TODO Script Extender 2.15.0

Arbeitsplan und Nachweis für die angeforderte Singleplayer-Abnahme. Maßgeblich sind [SEUpdate.md](SEUpdate.md), [AGENTS.md](AGENTS.md) und [AutomatisierungTest.md](AutomatisierungTest.md). Anti-Tamper, die zwei betroffenen Bootstrap-Hooks, Multiplayer und dauerhafte Umstellung der Spielinstallation sind ausgenommen.

## Ausgangsstand und Vorprüfung

- [x] `SEUpdate.md` erneut vollständig gelesen und Workspace-Status sowie Baseline-Provenienz geprüft.
- [x] Ursprünglich geprüfte Installation 2.14.6 (`3ec544b64f1dcb2d53dd467925762f7ea5fcd028`), Baseline 2.14.3 (`4014ca67c96974a5e6d697665baf5351cbfebde6`), Zieltag `v2.15.0` (`40cf03c117abe9f89b07afb2d9040fd5c365b522`, Tree `1fcb7c6353b27ba6109b930e86a6df56c2873561`).
- [x] Offizielles Paket 2.15.0 bezogen. ZIP-SHA-256 `46496078DD85CD93B0A2293F0943E1DA8EA978D5B509ECD89D42AB931545F144`. Der Build-Commit `2e92390b5a508a7fad8f2649e6f77cd6fbfe6689` unterscheidet sich vom Tag nur im Changelog. Paket enthält RedBird 1.6.0.
- [x] Spiel-DLL `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` stimmt mit der Baseline überein. Das Spielverzeichnis stand bei Ausführungsbeginn bereits extern auf 2.15.0. Prüfreferenzen werden deshalb ausdrücklich gesetzt.
- [x] Verwendete Interop-Verträge und Referenzen gegen die beiden offiziellen Pakete prüfen. Release-Hook-Diff und RedBird-Backend getrennt untersuchen. Unveränderten Vanilla-Hash und die gezielten Hook-Spannen am kanonischen Spiel bestätigen.
- [ ] Für einen späteren dauerhaften Wechsel `UpdateForScriptExtender` und `ValidateFast` nach Abschluss der Abnahme ausführen.

## Quelländerungen und Builds

- [x] APIShared erfasst finale Pre-Argumente von Platzierung und Nachbarschaft nach der vollständigen Zustellung als unveränderliche Kopien. Die Kopien gelten für den jeweiligen Aufruf einschließlich seiner Post-Phase. Verschachtelung, Veto und Fehler sauber abgrenzen. BugfixesAndQoL, gemeinsames Lagerbackend und Spectators Entwicklungsdiagnose auf diese Werte umstellen. CastlePlanner als Quelllink-Verbraucher gegenbauen.
- [x] APIShared behält das Verhalten der aktivierten Interpolationsoption für aufbewahrende Abonnenten aufrecht. 2.15 erhält an der konkreten Zustellstelle eine frische Instanz bei aktivierter Option. Die alte Optimierung bleibt auf dem geprüften alten Publisher verfügbar. Logik, bestehende Tests, Dokumentation und Kosten je zugestelltem Ereignis prüfen.
- [x] ConstructionCostsTest kopiert benötigte Projektildaten im Callback. Den mehrdeutigen Lua-AutoTrade-Aufruf durch einen gezielt gestarteten, eigenen AutoTrade-Test gegen die öffentliche 2.15-API ersetzen. Die NLua-Kollision getrennt belegen.
- [x] RedBird 1.6 anhand realer Hookspannen, Trampoline und relevanter Spielbytes prüfen. Bauvorschau, KI-Burgfriedreichweite, Schadensbalken, Spectator, GateRouting und Waterboy verwenden ihre vorhandenen Prüfhilfen. CanarariWood bleibt eine getrennte passive Diagnose. Versionsprüfungen nach belegtem Audit aktualisieren.
- [x] APIShared und Patcher als Paar bauen. BugfixesAndQoL, Spectator, Pathfinding und CastlePlanner gegen passende Referenzen prüfen. Betroffene Testmods separat bauen. Beide Extender-Versionen mit gezielten Prüfungen abdecken. JSON, CRLF, Lifecycle, öffentliche API, Abhängigkeitsmetadaten und Paketgrenzen abgleichen. UiAcceptance für die Abnahme als isolierten Teilbuild erzeugt. Die übrigen LordVariant-Schritte benötigen noch `WorldWallCorner` und `WorldTileInfo` im verfügbaren APIShared-SDK.

## Singleplayer-Matrix

| Szenario | Nachweis |
| --- | --- |
| Start und Wiederherstellung | Referenz 2.14.6, Kandidat 2.15.0, Hauptmenü, APIShared nach Startup-Cleanup, geladene Mission, fortlaufende Simulationsticks, reguläres Ende und frischer Dump-/Logvergleich. Im begrenzten Testlayout den optionalen Bootstrap dokumentiert deaktivieren und Anti-Tamper aktiv lassen. |
| KI-Lager und Flächenbau | `skirmish-snake2` und `snake2-aiv-toggle`, bestätigte Karte, AIV und Position. Gültige Erweiterung, native Ablehnung ohne Spawn, späteres Pre-Veto und geänderte Felder mit IDs, Lagerzustand und Warteschlange verifizieren. CastlePlanner-Lagerplatzierung im Editor-Smoke prüfen. |
| Projektile und AutoTrade | `costs-callbacks` mit verschiedenen Projektilidentitäten und genau einer bezahlten Buchung. AutoTrade für festgelegten Spieler und Holz mit 20/200 rücklesen. Benachbartes Gut als Kontrolle prüfen. |
| Visuelle Verbraucher | `SP-skin-visual`, sofort lesenden und aufbewahrenden Subscriber vergleichen. Aktivierte und deaktivierte Interpolationsoption prüfen. Ritter-Fortschritt und Entfernung, aktuelle Frames und Marker beobachten. |
| Native Funktionen | Freie und blockierte Kachel in der Bauvorschau, KI-Ziel innerhalb und außerhalb der Burgfriedreichweite, Schaden/Heilung/Entfernung für Balken, `SP-2-spectator-special`, `SP-gate-automation`, `SP-pathfinding` und Waterboy mit freiem und reserviertem Ziel. |
| Editor, Eingabe, Save | Spiegelkopie, erlaubte und abgebrochene Aktion anhand der Kachelzustände prüfen. Pre/Post und blockierten Eingabefall intern auslösen. Testsave laden, Sitzungswechsel und anschließende Ticks prüfen. |

## Testbetrieb und Übergabe

- [x] Vorhandene separate Testmods und APIShared-Automation nutzen. Vorbedingungen deterministisch setzen und prüfen. Fehlende relevante Fälle in den zuständigen Testmods ergänzen.
- [x] Spielstarts auf nicht aktiviertem Win32-Desktop mit `-HiddenDesktop`, ohne globale Eingaben. Layout einmal pro Serie sichern und wiederherstellen. Läufe innerhalb eines Prozesses bündeln, soweit die Welt reproduzierbar zurückgesetzt werden kann. Für nötige Prozesswechsel dieselbe äußere Transaktion verwenden.
- [ ] Laufstatus, Vorbedingungen, Spielzustand und Paketkopien per Hash dokumentieren. Nach einer Minute ohne Fortschritt Logs auswerten. Installationen, Saves und Einstellungen abschließend gegen den Anfangszustand prüfen. Reproduzierbare temporäre Daten nach Abschluss bereinigen.
- [x] Ergebnisse, blockierte Schritte und verbleibende Freigabegrenzen hier eintragen. Das Ergebnis gilt für den geprüften Singleplayer-Stand.

## Nachweis der Umsetzung

- [x] Platzierungssnapshots und Verbraucher umgesetzt. Je Extender-Version bestanden drei APIShared-Fälle, der öffentliche API-Baselinevergleich und 236 DeferredStorage-Prüfungen. Der Desktop-Aufruf des tatsächlich gepatchten Adjazenz-Wrappers bestätigt spätere Pre-Änderung, Post-Ergebnis und Abbruchpfad.
- [x] Interpolation in beiden Extender-Versionen mit je 13 Desktop-Tests geprüft. Mit aktiviertem 2.15-Kompatibilitätspfad gemessen 32 Byte pro Zustellung im x64-Desktop-CLR. Für Unity liegen noch keine Framezeitdaten vor.
- [x] RedBird 1.6.0 offline geprüft. Bauvorschau 3481 Prüfungen, KI-Burgfriedreichweite 106 Prüfungen, GateRouting jeweils 158720 Prüfungen auf 1.5 und 1.6, Spectator mit drei realen Einstiegsspannen, Schadensbalken mit drei realen Stub-Generatoren auf beiden Backends und Waterboy mit der ausgewählten sowie zwei historischen Versionen.
- [x] ConstructionCostsTest mit beiden Extender-Versionen, AutoTradeTest mit 2.15 sowie PrebuiltAiStorageTest mit `skirmish-placement-snapshots` gegen beide Versionen kompiliert. Der isolierte NLua-Test belegt die Überschreibung des Vier-Argument-Exports. `SP-skin-visual` um Prüfung der EventArgs-Lebensdauer ergänzt.
- [x] Transaktionsprüfungen für den Hintergrundrunner bestanden. Per `-WithoutApiBootstrap` kann das zusammengehörige APIShared-Testpaket bei deaktiviertem Bootstrap-Startpfad eingesetzt werden. Die bereits vorhandene Config-Sicherung stellt den vorherigen Status wieder her.
- [ ] Singleplayer-Matrix im Spiel ausführen. Der Nutzer hat die Hintergrundtests freigegeben.
- [x] APIShared 0.83.0 mit `/tests:full /noinstall` erstellt. Build- und Paarprüfung sowie `Test-ConsumerPackage.ps1` bestanden. BugfixesAndQoL benötigt für die neue Platzierungs-API APIShared 0.83.0. Spectator 0.2.11 behält für den normalen Build APIShared 0.79.3 als Mindestversion. Die neue Platzierungs-API wird dort nur im Entwicklungsdiagnose-Build verwendet.

Die Hintergrundläufe setzen temporäre Spiellayouts ein. Der AutoTrade-Lauf hat die Wiederherstellung der Plugin-Dateien und Einstellungen verifiziert.


## Versionsstand und Ingame-Ergebnisse

- APIShared 0.83.0, BugfixesAndQoL 1.0.254 und Spectator 0.2.11. BugfixesAndQoL deklariert APIShared 0.83.0 und Spectator APIShared 0.79.3. Die bisherigen Extender-Mindestversionen bleiben bestehen.
- Testpakete: ConstructionCostsTest 0.1.2, PrebuiltAiStorageTest 0.1.1, UiAcceptance 0.1.1, Lua-Testmod 0.1.2 und neuer AutoTradeTest 0.1.0.
- AutoTrade unter 2.15.0 bestanden. Spieler 1: Holz (aktiv, 20, 200) und Hopfen-Kontrolle (aktiv, 3, 19). Spielstart auf inaktivem Desktop, anschließende Wiederherstellung verifiziert. Nachweis `.work/t/se215live/003/35f51e8de37f`.
- Erstes Startlog zeigte zwei weitere Kompatibilitätsthemen. Sieben Editor-Pinseloperationen verwenden nun Helfermethoden. Der Projektil-Wrapper enthält einen direkten Pfad ohne Abonnenten und einen gepoolten Pfad mit finally. APIShared muss beide Änderungen an den betroffenen WorldMutation- und Baukosten-Interzeptionen berücksichtigen.

- Baukosten-Projektiltest unter APIShared 0.83.0 und Extender 2.15.0 bestanden. Drei rohe Projektilspawns, genau ein bezahlter Brazier mit 12 Gold und eine korrekte Erstattung. `WORLD_MUTATIONS_READY: available=All` im selben Start. Nachweis `.work/t/se215live/005/debe3f4d2191`.
- Die angepassten Editor- und Baukosten-Wrapper bestanden die gezielten Desktop-Tests mit 2.14.6 und 2.15.0.
- Pitch-/Grabenziehung war wegen der alten RedBird-Dateibindung in 2.15 deaktiviert. Die Startprüfung bindet weiterhin an die geprüfte Spiel-DLL und verifiziert die konkrete Hook-Spanne samt erzeugtem Code. Je RedBird-Version bestanden 32 native Fälle und 266 Protokollprüfungen. Mit 2.15 meldete BugfixesAndQoL `PITCH_MOAT_LINE_NATIVE_READY` und `PITCH_MOAT_LINE_READY`.
- Die gezielten 2.15-Interpolationsläufe bestanden je 14 von 14 Schritten. Mit aktivierter Option blieben zwei Benachrichtigungen aus verschiedenen Frames lesbar. Mit deaktivierter Option waren beide nach der Zustellung geleert. Beide Läufe bestätigten die Entfernung der Einheit. Nachweise unter `.work/t/se215follow/001/evidence/SP-interpolation-*-se215`. Die getrennte Skin- und Vorschauprüfung steht noch aus. Der ältere Skin-Lauf stoppte beim Warten auf bemalten Turm und Schwertkämpfer.
- Der vorhandene SkinTest-Build zeigt im Spiel tatsächlich einen ersetzten Turm und Schwertkämpfer. Für den weitergehenden Vorschau-Test fehlt ihm der im aktuellen Test erwartete PaintEvents-Beobachtungspfad. Der aktuelle SkinTest-Quellstand lässt sich gegen den vorliegenden APIShared-Stand wegen fehlender LayerPaint- und PaintLayer-Member nicht vollständig bauen.
- Der kombinierte Editor- und Save-Smoke-Test bestand 19 von 19 Schritten auch nach Ergänzung der CastlePlanner-Ressourcen und beider Pathfinding-Nativbibliotheken. Die Torautomatik bestand alle 56 Schritte mit ExtraFeatures. Die erste Serie mit fehlenden Layoutkomponenten liegt unter `.work/t/se215ui/001`, der korrigierte Lauf unter `.work/t/se215follow/001/evidence`.
- `SP-spectator-power-cancel` bestand 39 Schritte. Der Test bestätigte Abbruch, Akteurwechsel, jeweils eine Ausführung der gezielten und sofortigen Kräfte sowie das Verwerfen einer offenen Auswahl beim Save-Wechsel. Der ältere allgemeine Spectator-Lauf hat in der aktiven Steuerungsart die falsche Maustaste für die Macht gesendet und ist hierfür kein Verhaltensnachweis.
- `SP-pathfinding` bestand 42 Schritte mit tatsächlichen Bewegungs- und Warteschlangenbefehlen, 300 Ticks im Assassin-Save, Editor und Einstellungsseite. Die Einstellungsprüfung liegt jetzt am Ende des Szenarios, damit der vorherige Lobby-Ausgang die Save-Tests nicht blockiert. Nachweise für beide Szenarien unter `.work/t/se215follow/001/final`.
- `SP-SE215-editor-height-brush` bestand alle vier Schritte. Der erlaubte Strich erhöhte die Kachel von 8 auf 9 mit `Pre → Begin → Complete → Post → Batch`. Die separate Kachel blieb beim abgebrochenen Strich auf 8 und meldete `Pre → Post → Batch`. Nachweis `.work/t/se215follow/001/brush-retry`.
- Unter dem offiziellen Referenzpaket 2.14.6 mit passendem Extender-Patcher bestand `SP-interpolation-retention` alle 14 Schritte. Hauptmenü, Skirmish, 100 Ticks, Erhalt der Benachrichtigung, Entfernung der Einheit und reguläres Ende sind in `.work/t/se215follow/001/reference` belegt.
- `SP-1-pause-inputs` bestand alle 22 Schritte. Die Noesis-Texteingabe, der Perspektivwechsel und fünf geordnete Spectator-Aktionen im pausierten Save waren erfolgreich. Nachweis `.work/t/se215follow/001/input`.
- `skirmish-placement-snapshots` bestand gegen 2.15 mit Fixes-unabhängigem Layout. Die natürliche Snake2-Lagerablehnung blieb ohne Spawn. Zwei validierte Brunnenplätze `(259,395)` und `(260,395)` belegen die spätere Koordinatenänderung beim Veto, ein separates Veto ohne Änderung und einen erlaubten Bau am ursprünglichen Platz. Nachweis `.work/t/se215live/008/a7192fea5088`.
- `snake2-aiv-toggle` bestand mit CastlePlanner und dem vorhandenen Fixes 1.31.0 in drei aufeinanderfolgenden Skirmishes. Die Lagerteile waren bei aktiviertem Fix 4/4, bei deaktiviertem Fix 0/4 und nach Reaktivierung wieder 4/4. Die Prüfsumme von Fixes' Snake5-AIV blieb gleich. Nachweis `.work/t/se215live/009/89c868969e01`.
- BFQ 1.0.254 bestand 3247 Prüfungen für Modsettings und Ressourcen. Spectator 0.2.11 bestand die kompilierten Vertrags- und Oberflächenprüfungen. Der APIShared-Vollbuild umfasste 1682 bestandene Runtime-Testfälle und einen übersprungenen optionalen Friend-Consumer-Test neben weiteren Testprojekten. Nachweis `.work/t/se215follow/001/api-full-retry.log`.
- Die 2.15-Startlogs enthalten native Fehlerberichte aus der Mono-Startphase, nach denen dieselben Prozesse Hauptmenü, laufende Simulation und Testende erreichten. Der Vectored Exception Handler schreibt beim ersten beobachteten Fehler und lässt anschließend die normale Ausnahmebehandlung weiterlaufen. Die Berichte sind deshalb getrennt vom tatsächlichen Prozessende zu bewerten.
- Die alten generierten Paketordner der Verbraucher gelten bis zur Freigabe als voriger Stand. Die neuen Buildartefakte wurden für die Abnahme separat zusammengestellt und Build-, Plugin- und Changelog-Versionen miteinander abgeglichen. Der letzte Testlauf bestätigte die Wiederherstellung der Plugin-Dateien, Einstellungen und Spielstände.

## Vollständiges Modpack im lokalen Singleplayer

- 02.12.2026: Host und alle 13 Release-Mods als verschachteltes lokales Paket mit APIShared 0.83.0, Script Extender 2.15.0 und Fixes 1.31.0 geprüft. Die 931 Dateien der enthaltenen Mods stimmten in Größe und SHA-256 mit dem Paketmanifest überein. Spectator 0.2.11 meldete im Release-Build und im Manifest APIShared 0.79.3 als Mindestversion.
- Der Host registrierte 13 von 13 Mods. Alle 53 Singleplayer-Prüfschritte bestanden. Der Lauf bestätigt die geladenen Modversionen einschließlich ExtendedData 1.0.32, ein Skirmish mit festen Startpositionen und 200 Simulationsticks, den Wechsel der Torautomatik, den erlaubten und abgebrochenen Höhenpinsel sowie das Laden eines Saves mit 100 weiteren Ticks.
- Das Testlayout ließ den optionalen APIShared-Bootstrap aus. Plugin-Dateien, Patcher, Einstellungen und Spielstände wurden wiederhergestellt und geprüft. Paketmanifest und Spielprotokoll liegen unter `.work/t/se215pack/001/layout/SerpsMods_Serp/serps-modpack.json` und `.work/t/se215packrun/001/results/SP-se215-complete-pack-se215`.

## Offene Singleplayer-Nachweise

- Skin-Vorschau und Ritteranzeige mit zugehörigem SDK-Stand im Spiel prüfen. Der Grafik-PR hat einen separaten Entwicklungsstand mit historischen Nachweisen (`APISharedLordGraphicsPR141` in `.work/INDEX.json`). Für den hier geprüften APIShared-Stand sind die Interpolationsdaten, ihre Lebensdauer und die Entfernung der Einheit abgenommen.
- Ausführungsfälle für Bauvorschau, KI-Burgfriedreichweite, Schadensbalken und Waterboy im Spiel nachholen. Die realen Stubs und Hook-Verträge sind durch die Offline-Matrix belegt. Bei der Editorprüfung stehen noch die Spiegelkopie und die unabhängigen Eingabe-Pre/Post-Fälle aus.

## Nach der Singleplayer-Abnahme – Anti-Tamper

- [ ] Script Extender 2.15 überwacht jetzt auch PrepareAllAndCheckCompatibility und RegisterAssetModCore. Der installierte APIShared-Bootstrap setzt IL-Hooks auf beide Methoden. Betroffen sind die Korrektur falsch fehlender verschachtelter Plugin-Abhängigkeiten und SteamAppDependencies für Assetmods.
- [ ] Nach Abschluss der übrigen Arbeiten die Überschneidung getrennt prüfen. Anti-Tamper kann bei einem Treffer den Spielprozess beenden. Ob der konkrete Mono-/MonoMod-Stand den Treffer beim normalen Spielstart auslöst, ist offen. Die temporären Singleplayer-Layouts mit ausgelassenem APIShared-Bootstrap liefern dafür keinen Nachweis.
- [ ] Einen unterstützten Ersatz für beide Bootstrap-Funktionen bewerten und die allgemeine Freigabe erst nach einer Entscheidung darüber prüfen.
