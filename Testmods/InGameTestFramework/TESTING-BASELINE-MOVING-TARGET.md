# PF-T17: vorbereitete Fortsetzungsprobe

Stand: 14.12.2026. **Nur vorbereitet; noch kein neuer Spielnachweis.**

Szenario: `scenarios/SP-pathfinding-baseline-moving-target.json`. Es verwendet
die vorhandene `TargetLadderReference`-/`PrepareTargetLadder`-Geometrie und
getrennte Kontroll- und Angriffsphasen. Hier ist ein Gefecht bewusst geeigneter
als ein Editorlauf: geprüft werden reguläre feindliche Tribe-Angriffe und
deren Fortsetzung. Ein Editornachweis allein ersetzt diesen Pfad nicht.

Der Controller bestätigt unterschiedliche Boden-/Kronenkomponenten, eine
Leiter mit feindlichem Zugang, dieselbe Unit-ID/Global-ID beim Betreten und
Verlassen sowie den Erstauftrag während des Aufstiegs. Der Erstauftrag wird
über die vorhandene native Tribe-API erteilt. Dies ist kein Nachweis eines
echten HUD-Klicks oder von Windows-Eingaben.

Die neue optionale Schutzvariante betrifft ausschließlich die erzeugten,
anschließend entfernten Testakteure. Nach Initialisierung erhält der
Verteidiger über vorhandene Extender-APIs 60.000 Lebenspunkte. Der erste
tatsächliche Nahkampfschaden auf der Krone bleibt möglich und muss mit
derselben Verteidigeridentität sowie beiden Akteuren auf der Krone belegt
werden. Erst danach blockiert der Test weiteren Nahkampfschaden gegen diesen
Verteidiger. Der angreifende Testakteur wird ebenfalls vor Fremdschaden
geschützt. Die unveränderten nativen Bewegungs-/Auftragspfade bleiben aktiv;
der Lauf bewertet weder normale Tötungsdauer noch normales Kampfgleichgewicht.

Nach der Landung bleibt ein vollständiges Fenster von 300 Simulationsticks
offen. PASS braucht echten Kronenschaden, eine genaue Zielzuweisung beim
Kontakt oder eine akzeptierte Folgezuweisung und den noch lebenden selben
Verteidiger am Ende. Ein alter Erstauftrag allein genügt nicht. Alle nativen
Wiederholungsaufträge werden weiter vor/nach der Landung gezählt. Wenn die
bestehende Einheitenorder ohne Tribe-Neuversand weiterläuft, wird das als
`existing-unit-order` ausgewiesen; ein Neuversand wird nicht künstlich erzwungen.

Der neue Ergebnisbeleg heißt `PATHFINDING_BASELINE_TARGET_CONTINUATION`, der
HP-Eingriff `PATHFINDING_BASELINE_TARGET_HEALTH`. Die bestehenden
`PATHFINDING_TARGET_LADDER_*`-Belege erhalten die Details. Bestehende Szenarien
verwenden weiterhin den ursprünglichen Modus ohne diese Schutzvariante.

Offline-Grenztests: `dotnet run --project
Testmods/InGameTestFramework/tests/MovingTargetProof/Proof.Tests.csproj -c Release`.
Zehn Fälle prüfen unter anderem fehlende Landung, verlorene Identität,
abgelehnten Erstauftrag, bloß unterdrückten Schaden, alte Zielzuweisung und
ein verkürztes Beobachtungsfenster. Sie prüfen den Auswertungsvertrag und
ersetzen den späteren Spielnachweis nicht.

Später nur über den vorhandenen gesicherten Hintergrundrunner starten;
Pluginpakete und persönliche Einstellungen sichern/wiederherstellen und
vorher andere testende Chats abstimmen. Erst einen auswertbaren SP-Lauf
abschließen, danach die vorhandenen echten Host-/Client-Leiterszenarien
gezielt erweitern. Jetzt wurden weder Spiel noch Client/Wächter gestartet.
