# Migration der Spieltests

Ausgangsstand des Hauptrepositories war e845fa4eb8723b013f5266952a9dc2461a094d61. Dieser Bericht beschreibt die lokale Migration vor einem Commit. [Leitfaden](../../../AGENTS/ingame-tests.md) und [Einzelzuordnung](Migration.psv) ergänzen die Abnahme.

## Was aus UiAcceptance erhalten bleibt

Alle 417 JSON-Szenarien aus Testmods/UiAcceptance/scenarios haben weiterhin denselben Dateinamen. Der Zielpfad ergibt sich aus Testmods, der Spalte suite, scenarios und dem Namen mit Endung .json. Der strukturierte Abgleich mit dem Git-Archiv ergab nur die beabsichtigten Umbenennungen UiAcceptance zu InGameTestFramework und Relay.Controls zu Input.Controls. Die 250 SP-, 84 Host- und 83 Client-Dateien enthalten 11.899 Schritte. Zwei Hostphasen verwenden einen gemeinsamen Client.

46 Szenarionamen sind in der untersuchten Entwicklerdokumentation direkt erwähnt. Die Spalte documentReferences erfasst wörtliche Namensnennungen und ist kein Verwendungszähler. Die übrigen Fälle werden auch über Serien, Generatoren oder manuell ausgewählt. Ein fehlender Dokumenttreffer und eine nicht direkt aus JSON aufgerufene Aktion genügen nicht als Löschgrund.

- SP-relay prüft Meldungen aus Entwürfe/PlayerControlRelayTest/src/RelayRuntime.cs. Auswahlsteuerung für andere Fälle liegt jetzt als Input.Controls in der Basis. Die übrigen Relay-Prüfungen bleiben separat.
- SP-skin-visual und SP-skin-compatibility setzen SkinTest voraus. SP-interpolation-retention hat einen eigenen Prüfzweck und verwendet Skin.Configure. Die ersten beiden sind als Entwurf, der letzte als abhängig von einem Entwurf markiert.
- Die drei Jagdvarianten mit protect-lord und der eigenständige InvulnerabilityAcceptance-Test benötigen HumanUnitInvulnerability. Der Entwurfsordner allein belegt keine Stilllegung. Die Abhängigkeit ist nun explizit und die Fälle bleiben per ID abrufbar.
- Der Marker der historischen Bewegungsprüfung steht heute in Pathfinding/src/UnitCommands/Runtime/ManualGroupAdmission.cs. SP-7-bfqol-movemode und die Kontrollvariante liegen deshalb bei Pathfinding. SP-0-discovery prüft zusätzlich Oberfläche und Spectator.
- Ersetzt wurden das alte Plugin, dessen zentraler Registrierungsweg und die bisherigen separaten Akzeptanzstarter. Kein eigenständiges Prüfziel konnte als sicher entbehrlich nachgewiesen werden.

## Erneute Prüfung mit lokalem APIShared 0.102.5

Die Prüfsummenabweichung aus den ursprünglichen Läufen ist behoben. Runtime und Content im Paket entsprachen den Ausgaben aus Debug, während das Manifest die Release-Dateien beschrieb. Die Versionsangabe allein konnte den Unterschied nicht erkennen. Direkte Projektbuilds und Builds über ProjectReference haben jetzt getrennte Ausgabe- und Zwischenverzeichnisse. Der APIShared-Pakettreiber erstellt das vollständige Paket mit Bootstrap und Manifest.

Der lokale Vollbuild mit /workspace /tests:full /nopause /noinstall bestand. Anschließende Debug- und Release-Builds über APISharedTests sowie des Bootstrap-Projekts ließen alle 86 Dateien unter APIShared/BepInEx bytegleich. Die Prüfung des Buildnachweises durch den Workspace-Buildtreiber bestand danach erneut. Die lokale Prüfdokumentation liegt unter .work/a/sdkpair/001. Der erste Versuch in der Sandbox scheiterte an Zugriffsrechten im Workshop-Pakettest, der vollständige Wiederholungslauf steht in build2.log. Der optionale Scan zusätzlicher Friend-Assemblies hatte keine Eingabeliste. Außer APISharedTests bestehen in diesem Stand keine InternalsVisibleTo-Freigaben.

Der normale Einstieg Tests.ps1 build konnte die Basis, alle 14 Fachmodule und alle 24 eigenständigen API-Projekte mit der Standardauswahl neu bauen. Die Protokolle stehen in allmodules.log und allapi.log unter .work/a/sdkpair/001. Der abschließende Aufruf von Tests.ps1 doctor in Windows PowerShell bestätigte die drei Paketdateien, den Quellnachweis, alle 583 Einträge und eine freie Warteschlange.

Die erneuten Spieltests verwendeten die Standardauswahl ohne -ApiRoot. Die Spiellogs bestätigen bei allen drei Starts APIShared 0.102.5 und die Runner bestätigen die Rücksicherung. Unter .work/t/ingame/008 bestand SP-mod-keybind-options mit zwei Schritten im minimalen Layout. Unter .work/t/ingame/009 bestanden AutoTradeTest.autotrade und SP-11-tooltip-sizing in derselben Serie. Spectator 0.2.13 wurde aus den lokalen Quellen gegen das aktuelle Paket in einem isolierten Layout gebaut. Die Prüfung umfasst das Laden des Spielstands und alle 13 Schritte der Tooltip-Prüfung. Ein erster Spectator-Build während der noch unvollständigen Paketierung wurde von der SDK-Prüfung abgewiesen. Mit dem fertigen Paket bestanden die reguläre Paketprüfung und die kompilierten Spectator-Verträge. Für MP fehlte weiterhin die Rückmeldung des Client-Wächters.

## Ursprüngliche Prüfung und Grenzen

Die Framework-Basis, 14 Modulprojekte und 24 eigenständige API-Testprojekte wurden gebaut. Die Prüfung per Mono.Cecil verwendete die installierte Assembly-CSharp.dll. Das SDK zum Kompilieren war das lokale APIShared-Projekt auf cc3b600627d29f8e3861bfd384a9523c7a0b3c0f. Dessen Runtime 0.102.5 stimmte beim Startversuch nicht mit dem Manifest überein. Alle Spielstarts nutzten daher das geprüfte Paar APIShared 0.101.0 aus dem Develop-Cache auf 7ca0d6cdce1a7357918227a15ac1b56f3dd28c01. Keine Manifestkorrektur. Spiel-DLL SHA256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.

Lokale Nachweise liegen unter .work/a/framework/001 (build4.log, api-final.log, cli-build.log) und .work/t/ingame jeweils im Laufordner mit runner.log und Einzelbelegen. Die Vorläufe 001 und 002 stoppten vor dem Spielstart bei der Arrayverarbeitung von Windows PowerShell bzw. der Prüfsumme. Die Arraybehandlung ist korrigiert und die Paketprüfung greift vor dem Einreihen.

| Lauf | Geprüftes Verhalten | Ergebnis |
|---|---|---|
| 003 | SmokeMenu und SmokeModules, zwei Starts mit derselben Reservierung und vier Modulen beim zweiten Start | 2 von 2, Rücksicherung bestätigt |
| 004 | SP-mod-keybind-options, wartender Auftrag hinter 003 | 2 Schritte bestanden |
| 005 | AutoTradeTest.autotrade mit Script Extender und APIShared | PASS |
| 006 | SmokeActive, unabhängiger Worker, Registrierung aller zwölf aktiven Fachmodule im selben Prozess | Hauptmenü erreicht und beendet |
| 007 | AutoTradeTest.autotrade aus isoliertem Paket und SP-11-tooltip-sizing mit Spectator | PASS und 13 Schritte bestanden |

Alle sieben Spielstarts erfolgten auf separaten Desktops. Keine globalen Eingaben. Die vollständige Rücksicherung wurde jeweils bestätigt. Die Registrierung im Hauptmenü belegt keine fachliche Abnahme einer Suite. Für die offenen Fachfälle über Tests.ps1 show die Voraussetzungen prüfen, ein passendes Layout vorbereiten und einzeln starten. Den Mehrspielerweg zuerst mit einem kurzen Host-Client-Paar überprüfen, sobald der Client-Wächter verfügbar ist. Manuelle Beobachtung und die zweiphasige Save-Übergabe separat abnehmen.

## Stand je Fachbereich

Die Zahlen sind ein Migrationsstand. Das aktuelle Verzeichnis wird durch Tests.ps1 list erzeugt. Werkzeug-Einträge dokumentieren Spezialwege ohne automatische Bewertung.

| Suite | Typ | Einträge | Technischer Stand | Ingame-Nachweis |
|---|---|---:|---|---|
| AIBuildDiagnoseTest | tool | 1 | Katalog | Spezialweg |
| AiBuildingAccessTest | api | 11 | gebaut | offen |
| AiGroupAdmissionTest | api | 14 | gebaut | offen |
| AIMarketAcceptance | api | 2 | gebaut | offen |
| AiRaidRecruitmentTest | api | 1 | gebaut | offen |
| AiSiegeCrewTest | api | 10 | gebaut | offen |
| AivLobbyPresetTest | tool | 1 | Katalog | Spezialweg |
| AssassinKeepTest | api | 25 | gebaut | offen |
| AttackHereAcceptance | framework | 3 | gebaut | 006 nur geladen |
| AutoLoadSave | tool | 1 | Katalog | Spezialweg |
| AutomationProbeAcceptance | api | 2 | gebaut | offen |
| AutoTradeTest | api | 1 | gebaut | 005, 007 |
| CanarariWoodTest | tool | 1 | Katalog | Spezialweg |
| CastlePlannerAcceptance | framework | 5 | JSON geprüft | offen |
| CastlePlannerRotationTest | api | 8 | gebaut | offen |
| ConstructionCostsTest | api | 8 | gebaut | offen |
| CrashDiagnostics | api | 3 | gebaut | offen |
| CrenelSiegeAcceptance | api | 2 | gebaut | offen |
| CustomLords | tool | 1 | Katalog | Spezialweg |
| DependencyBootstrapProbe | tool | 1 | Katalog | Spezialweg |
| DesyncTest | tool | 1 | Katalog | Spezialweg |
| DrawbridgeEditorProbe | api | 2 | gebaut | offen |
| EconomyAcceptance | framework | 5 | gebaut | 006 nur geladen |
| GameplayAcceptance | framework | 16 | gebaut | 006 nur geladen |
| GameStateProbe | tool | 1 | Katalog | Spezialweg |
| HudOverlayTest | api | 1 | gebaut | offen |
| ImprovedHuntersAcceptance | framework | 81 | gebaut | 006 nur geladen |
| InGameTestFramework | framework | 0 | gebaut | 003, 004, 006, 007 |
| InvulnerabilityAcceptance | api | 1 | gebaut | offen |
| LocalResyncAcceptance | api | 1 | gebaut | offen |
| LordVariantsAcceptance | framework | 4 | gebaut | 006 nur geladen |
| MainViewModelInitProbe | tool | 1 | Katalog | Spezialweg |
| MakeDesync | tool | 1 | Katalog | Spezialweg |
| MultiplayerAcceptance | framework | 97 | gebaut | 006 nur geladen |
| PathfindingAcceptance | framework | 112 | gebaut | 006 nur geladen |
| PathfindingHazardTest | api | 8 | gebaut | offen |
| PathfindingLoadTest | api | 13 | gebaut | offen |
| PathfindingSurfaceTest | api | 4 | gebaut | offen |
| PerfProbe | tool | 1 | Katalog | Spezialweg |
| PingAcceptance | framework | 9 | gebaut | 006 nur geladen |
| PrebuiltAiStorageTest | api | 4 | gebaut | offen |
| RandomEventsAcceptance | framework | 5 | JSON geprüft | offen |
| RandomEventsFortificationTest | api | 2 | gebaut | offen |
| RelayAcceptance | framework | 1 | gebaut | offen |
| RuleConsumerProbe | tool | 1 | Katalog | Spezialweg |
| RuntimeAiAcceptance | framework | 5 | gebaut | 006 nur geladen |
| SharedDetourAcceptance | api | 2 | gebaut | offen |
| SkinAcceptance | framework | 3 | gebaut | offen |
| SlotlessLadder | api | 22 | gebaut | offen |
| SpectatorAcceptance | framework | 14 | gebaut | 006, 007 |
| StartupPerformanceDiagnostic | tool | 1 | Katalog | Spezialweg |
| StockpileCargoSaveTest | api | 1 | gebaut | offen |
| TrailsAcceptance | framework | 45 | gebaut | 006 nur geladen |
| TroopActionButtonTest | tool | 1 | Katalog | Spezialweg |
| UiAcceptance | framework | 12 | gebaut | 004, 006 |
| VanillaQoLTest | tool | 1 | Katalog | Spezialweg |
| WallAbrissProbe | tool | 1 | Katalog | Spezialweg |
| WindowsMemoryDiagnostics | tool | 1 | Katalog | Spezialweg |
| WorkshopLoadProbe | tool | 1 | Katalog | Spezialweg |
