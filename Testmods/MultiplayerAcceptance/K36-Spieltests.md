# K36 im Multiplayer reproduzieren

Der [Feldzugbericht](../../Findings/UcpDE-KI-Feldzug.md) enthält Paketstände, beobachtete Ticks, Grenzen und Ergebnisse. Für einen neuen Lauf den tatsächlichen Stand prüfen.

| Fragestellung | Host-Test |
|---|---|
| Unterbrochener Leiterauftrag und einzelner vorgegebener Marsch | MP-campladder-host |
| Autonome Vierergruppe, zwei Leitern oder nicht kletterfähiges Mitglied | MP-campswarm-host, MP-campduo-host, MP-campheavy-host |
| Leiter fällt während des Aufstiegs aus | MP-camploss-host |
| Echte Warteliste vor Verlust, Umleitung und Ankunft | MP-campqueue-host |
| Neue Gruppe nach Verlust in laufender Belagerung | MP-campwave-host |

## Reihenfolge

1. Im eigenen Worktree arbeiten. Das externe SDK-Paket besteht aus dem vollständigen Verzeichnis `plugins/APIShared_Serp` und dem zugehörigen `patchers/APIShared.DependencyBootstrap.dll` unter demselben Stamm. Bei parallelen Builds eine eigene stabile Paketkopie mit den WorkPaths-Helfern anlegen. Ein anderer Worktree allein verhindert keine Änderungen am SDK.
2. Isoliertes Plugin-Layout mit 000shcdese, fixes, BugfixesAndQoL_Serp und Pathfinding_Serp vorbereiten. Die Queue ergänzt Testmodule und SDK. Den passenden Client startet der Paarlauf.
3. Im Worktree mit demselben SDK für alle drei Schritte ausführen.

```powershell
$test = 'MP-campqueue-host'
./Tests.ps1 doctor -ApiRoot $sdk -Json
./Tests.ps1 build -Test $test -ApiRoot $sdk
./Tests.ps1 run -Test $test -ApiRoot $sdk -PluginLayout $layout -Timeout 1050 -Json
```

4. Bei wartendem Auftrag die ausgegebene ID mit `./Tests.ps1 wait -Job $id -Seconds 45 -Json` weiterverfolgen. Keine erneuten Builds der verwendeten Module während der Wartezeit. Bei leerem runner.log und null abgeschlossenen Fällen das Feld detail des eigenen Auftrags in der gemeinsamen Queue prüfen. Bei `Changed inputs while queued` die veränderten Eingaben identifizieren, stabilisieren, erneut validieren und neu einreihen.
5. Schrittstatus, Rücksicherung und die kopierten Host- und Clientbelege prüfen. In beiden Player-Logs den Teil nach `CAMPAIGN ` in Originalreihenfolge vergleichen. Keine Sortierung, keine Entfernung doppelter Meldungen. Bilder beider Rechner ansehen. Verwendete Paketprüfwerte vor dem Aufräumen sichern.

## Fehlerquellen im Spiel

- Eine leere KI-Rolle ist keine Selbstverständlichkeit. Das Profil bildet eine reguläre Sturmgruppe. SiegeStorm2 bleibt der Probe vorbehalten. Vor einer erneuten Zuweisung Gruppennummer und globale Kennung kontrollieren. Die Folgewelle wird vom Test bereitgestellt.
- Im Erzeugungstick können Einheiten noch nicht kampfbereit sein. Bei dieser Karte und Saladin lagen Sammelaktualisierungen bei xx26. Ein 40-Tick-Vorlauf über diese Grenze kann bereits laufende Einheiten liefern. Den nächsten passenden K36-Durchlauf wählen und den Istzustand prüfen. Die beobachteten Tickzahlen sind keine allgemeine Regel für andere Spieler oder Karten.
- Geschlossener Mauerring, Außenkomponente, tatsächliche Leiterendpunkte und Innenweg über die Treppe getrennt bestätigen. Die Zielkachel des Auftrags kann vom Ausstieg abweichen. Die allgemeine Komponentenabfrage kann trotz funktionierender Leiter negativ bleiben.
- Bei zwei Leitern nach tatsächlichem Eintritt pro globaler Einheitenkennung prüfen. Für den Verlust während des Kletterns müssen beide Leitern belegt sein. Für den Wartetest den Träger vor dem ersten Aufstieg entfernen, sobald an beiden Leitern Wartende nachgewiesen sind.
- Die 108 Kämpfer sind auf die 50 Plätze je Leiter in Pathfinding 0.1.51 abgestimmt. Bei geänderten Kapazitäten zuerst die Belegung messen. `WaitingNode != null`, `Reserved == false` und `Climbing == false` belegen den Warteplatz. Der [Beobachter](src/PairedCampaignRelay.cs) liest interne Pathfinding-Felder ausschließlich im Simulationstick. Bei einer geänderten Datenstruktur die Probe gegen den geladenen Stand prüfen.
- Nach dem Verlust sind eine neue Zuordnung, ein erneuter Warteplatz, der Eintritt in den Kletterzustand und der Ausstieg verschiedene Beobachtungen. Kein zweiter Testbefehl an die Gruppe. Eine Innenposition allein könnte auch durch eine Bresche entstanden sein.
