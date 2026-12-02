# TODO Script Extender 2.15.0

Arbeitsplan und Nachweis für die angeforderte Singleplayer-Abnahme. Maßgeblich sind [SEUpdate.md](SEUpdate.md), [AGENTS.md](AGENTS.md) und [AutomatisierungTest.md](AutomatisierungTest.md). Anti-Tamper, die zwei betroffenen Bootstrap-Hooks, Multiplayer und dauerhafte Umstellung der Spielinstallation sind ausgenommen.

## Ausgangsstand und Vorprüfung

- [x] `SEUpdate.md` erneut vollständig gelesen und Workspace-Status sowie Baseline-Provenienz geprüft.
- [x] Ursprünglich geprüfte Installation 2.14.6 (`3ec544b64f1dcb2d53dd467925762f7ea5fcd028`), Baseline 2.14.3 (`4014ca67c96974a5e6d697665baf5351cbfebde6`), Zieltag `v2.15.0` (`40cf03c117abe9f89b07afb2d9040fd5c365b522`, Tree `1fcb7c6353b27ba6109b930e86a6df56c2873561`).
- [x] Offizielles Paket 2.15.0 bezogen. ZIP-SHA-256 `46496078DD85CD93B0A2293F0943E1DA8EA978D5B509ECD89D42AB931545F144`. Der Build-Commit `2e92390b5a508a7fad8f2649e6f77cd6fbfe6689` unterscheidet sich vom Tag nur im Changelog. Paket enthält RedBird 1.6.0.
- [x] Spiel-DLL `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` stimmt mit der Baseline überein. Das Spielverzeichnis stand bei Ausführungsbeginn bereits extern auf 2.15.0. Prüfreferenzen werden deshalb ausdrücklich gesetzt.
- [ ] Verwendete Interop-Verträge und tatsächlich geladene Referenzen belegen. Release-Hook-Diff und RedBird-Backend getrennt untersuchen. Für einen späteren dauerhaften Wechsel `UpdateForScriptExtender` und `ValidateFast` vorbereiten. Ghidra anhand der tatsächlichen geänderten Eingänge entscheiden.

## Quelländerungen und Builds

- [ ] APIShared erfasst finale Pre-Argumente von Platzierung und Nachbarschaft nach der vollständigen Zustellung als unveränderliche Kopien. Die Kopien gelten für den jeweiligen Aufruf einschließlich seiner Post-Phase. Verschachtelung, Veto und Fehler sauber abgrenzen. BugfixesAndQoL, gemeinsames Lagerbackend und Spectators Entwicklungsdiagnose auf diese Werte umstellen. CastlePlanner als Quelllink-Verbraucher gegenbauen.
- [ ] APIShared behält das Verhalten der aktivierten Interpolationsoption für aufbewahrende Abonnenten aufrecht. 2.15 erhält an der konkreten Zustellstelle eine frische Instanz bei aktivierter Option. Die alte Optimierung bleibt auf dem geprüften alten Publisher verfügbar. Logik, bestehende Tests, Dokumentation und Kosten je zugestelltem Ereignis prüfen.
- [ ] ConstructionCostsTest kopiert benötigte Projektildaten im Callback. Den mehrdeutigen Lua-AutoTrade-Aufruf durch einen gezielt gestarteten, eigenen AutoTrade-Test gegen die öffentliche 2.15-API ersetzen. Die NLua-Kollision getrennt belegen.
- [ ] RedBird 1.6 anhand realer Hookspannen, Trampoline und relevanter Spielbytes prüfen. Bauvorschau, KI-Burgfriedreichweite, Schadensbalken, Spectator, GateRouting und Waterboy verwenden ihre vorhandenen Prüfhilfen. CanarariWood bleibt eine getrennte passive Diagnose. Versionsprüfungen nach belegtem Audit aktualisieren.
- [ ] APIShared und Patcher als Paar bauen. BugfixesAndQoL, Spectator, Pathfinding und CastlePlanner gegen passende Referenzen prüfen. Betroffene Testmods separat bauen. Beide Extender-Versionen mit gezielten Prüfungen abdecken. JSON, CRLF, Lifecycle, öffentliche API, Abhängigkeitsmetadaten und Paketgrenzen abgleichen.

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

- [ ] Vorhandene separate Testmods und APIShared-Automation nutzen. Vorbedingungen deterministisch setzen und prüfen. Fehlende relevante Fälle in den zuständigen Testmods ergänzen.
- [ ] Spielstarts auf nicht aktiviertem Win32-Desktop mit `-HiddenDesktop`, ohne globale Eingaben. Layout einmal pro Serie sichern und wiederherstellen. Läufe innerhalb eines Prozesses bündeln, soweit die Welt reproduzierbar zurückgesetzt werden kann. Für nötige Prozesswechsel dieselbe äußere Transaktion verwenden.
- [ ] Laufstatus, Vorbedingungen, Spielzustand und Paketkopien per Hash dokumentieren. Nach einer Minute ohne Fortschritt Logs auswerten. Installationen, Saves und Einstellungen abschließend gegen den Anfangszustand prüfen. Reproduzierbare temporäre Daten nach Abschluss bereinigen.
- [ ] Ergebnisse, blockierte Schritte und verbleibende Freigabegrenzen hier eintragen. Das Ergebnis gilt für den geprüften Singleplayer-Stand.

## Nachweis der Umsetzung

- [x] Platzierungssnapshots und Verbraucher umgesetzt. Je Extender-Version bestanden drei APIShared-Fälle, der öffentliche API-Baselinevergleich und 236 DeferredStorage-Prüfungen. Der Desktop-Aufruf des tatsächlich gepatchten Adjazenz-Wrappers bestätigt spätere Pre-Änderung, Post-Ergebnis und Abbruchpfad.
- [x] Interpolation in beiden Extender-Versionen mit je 13 Desktop-Tests geprüft. Mit aktiviertem 2.15-Kompatibilitätspfad gemessen 32 Byte pro Zustellung im x64-Desktop-CLR. Für Unity liegen noch keine Framezeitdaten vor.
- [x] RedBird 1.6.0 offline geprüft. Bauvorschau 3481 Prüfungen, KI-Burgfriedreichweite 106 Prüfungen, GateRouting jeweils 158720 Prüfungen auf 1.5 und 1.6, Spectator mit drei realen Einstiegsspannen, Schadensbalken mit drei realen Stub-Generatoren auf beiden Backends und Waterboy mit der ausgewählten sowie zwei historischen Versionen.
- [x] ConstructionCostsTest mit beiden Extender-Versionen, AutoTradeTest mit 2.15 sowie PrebuiltAiStorageTest mit `skirmish-placement-snapshots` gegen beide Versionen kompiliert. Der isolierte NLua-Test belegt die Überschreibung des Vier-Argument-Exports. `SP-skin-visual` um Prüfung der EventArgs-Lebensdauer ergänzt.
- [x] Transaktionsprüfungen für den Hintergrundrunner bestanden. Per `-WithoutApiBootstrap` kann das zusammengehörige APIShared-Testpaket bei deaktiviertem Bootstrap-Startpfad eingesetzt werden. Die bereits vorhandene Config-Sicherung stellt den vorherigen Status wieder her.
- [ ] Singleplayer-Matrix im Spiel ausführen. Spielstarts sind bis zur Rückmeldung des Nutzers pausiert, weil er selbst mit 2.14.6 testet.
- [ ] Vor distributiven Verbraucherbuilds APIShared-Paket mit Vollnachweis erstellen. Die Projekt-Prüfung behandelt das für diese Offline-Integration mit `/tests:none` erzeugte Paket als reduzierten Entwicklungsbuild. Bei der späteren Freigabe die neue Platzierungs-API mit ihrer tatsächlichen APIShared-Version deklarieren.

Der reguläre Extender und die Spiellayouts wurden in dieser Ausführung noch nicht verändert.
