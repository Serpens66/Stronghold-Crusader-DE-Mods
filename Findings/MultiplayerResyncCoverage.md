# Multiplayer-Resync für gespeicherte Modzustände

Ursprüngliche Quellprüfung vom 12. Dezember 2026 für die Vanilla-DLL mit SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Die Tabelle beschreibt den geprüften Codepfad. Laufzeitabnahme setzt Nachweise
am ersten spielwirksamen Leser auf beiden Peers voraus.

Stand der Automatik und der MP-Nachweise vom 16. Dezember 2026.
Für neue Verbraucher siehe die [Anleitung zur Registrierung](../APIShared/docs/MULTIPLAYER_RESYNC.md).
Die nachstehenden offenen Integrationen betreffen einzelne Systeme und
deren Abnahme. Eine erfolgreiche Übertragung allein belegt noch keine
korrekte Weiterverarbeitung in jedem Mod.

## Aktuelle Übernahmegrenzen

Bei gewöhnlichen Providern liest der Client seine Vergleichsdaten am Start von
Chore 54. Der Host erfasst seine autoritativen Daten an der Abschlussgrenze.
Frühe Provider erfassen einen bereits eingefrorenen Hostzustand. Beide Varianten
bereiten gegen die reparierte Welt vor und veröffentlichen vor dem nächsten
Tick. Einige Besitzer schalten ihren fertigen Zustand erst im nachgelagerten
Chore-67-Callback sichtbar. [Resync-Vertrag](../APIShared/docs/THIRD_PARTY_GUIDE.md#host-authoritative-mod-data-during-repair)

| Zustand | Abdeckung und erster relevanter Leser |
|---|---|
| KI-Militär | Gemeinsamer Ersatz für Rollenschutz, Quoten-Mirror, Pionierhistorie, Aufträge und offene Arbeit. Erster Quotenleser und nächste Gruppenzuweisung prüfen. Der Raw-Restore beim Laden hat weiterhin eine eigene frühe Grenze. [KI-Militär](../APIShared/docs/AI_MILITARY.md#multiplayer-repair) |
| Einheitenvarianten und Bauzahlungen | Variantenmarker werden gegen Einheit und Variantenkatalog geprüft. Zahlungsbelege werden für ihre registrierten Besitzer gemeinsam ersetzt. Die nächste Variantenabfrage und eine echte Erstattung prüfen. [Einheitenidentität](../APIShared/src/Units/Identity/UnitIdentityRuntime.cs) · [Bauzahlungen](../APIShared/src/Buildings/ConstructionCosts/HumanConstructionCosts.Resync.cs) |
| Health | Host-Ledger einschließlich Basiswerten, angewendeten Skalierungen und ausstehenden Zeilen gegen die reparierten Unit- und Building-Identitäten prüfen. Der Save-Vergleich erkennt auch Unterschiede, die schon in der nativen Welt vorliegen. Nächste HP-Initialisierung oder Skalierung prüfen. [Health-Provider](../APIShared/src/Health/HealthRuntime.Resync.cs) |
| BuildingStates und Jagd | Pro BuildingStates-Tabelle ausdrücklich registrierter Ersatz. Fleischstatus erfasst den privaten Zustand bereits verarbeiteter Beute. Wildtier-Ursprünge verwenden eine Frühaufnahme. Nächsten Handwerkerabruf, Beuteabruf und Respawn prüfen. [BuildingStates](../APIShared/src/Buildings/State/BuildingStates.Resync.cs) · [Beute](../APIShared/src/Wildlife/HuntablePreyRuntime.Resync.cs) · [Wildtier-Ursprünge](../ImprovedHunters/src/WildlifeRespawnFeature.cs) |
| AutoSend | Hostregeln werden vorbereitet und am Abschluss aktiviert. Fälligkeit, Empfänger und genau eine Folgebuchung prüfen. [AutoSend](../BugfixesAndQoL/src/AutoSend/AutoSendRuntime.cs) |
| Vorkommen, Zinnen, Graben und Bäume | Private Historie gegen die reparierte Welt prüfen. TreeRespawn nutzt einen vor dem Austausch erfassten Zustand im gewöhnlichen Provider. Crenels stellt die validierte Historie erst im Abschluss-Callback für die Verbraucher bereit. Nächsten Mauerabbau, Zinnenwechsel, Grabeneingriff oder Baum-Respawn prüfen. [Vorkommen](../BugfixesAndQoL/src/WallDeposits/DepositRestoration.cs) · [Zinnen](../BugfixesAndQoL/src/Crenels/CrenelRuntime.cs) · [Graben](../BugfixesAndQoL/src/MoatTerrain/TerrainHistory.cs) · [Bäume](../ExtraFeatures/src/TreeRespawnRuntime.cs) |
| Rettung und Bewegung | TrappedUnitRescue friert Zustand vor dem nativen Austausch ein. SlotlessLadder ersetzt aktive Leiterfälle. AssassinClimb und TroopMovement haben eigene Provider für ihren Laufzeitzustand. Nächste Rettung, Leiterbewegung, Kletterphase und Bewegungskadenz prüfen. [Rettung](../BugfixesAndQoL/src/TrappedUnitRescue/TrappedUnitRescueFeature.Resync.cs) · [Leitern](../Pathfinding/src/UnitCommands/Ladders/SlotlessLadderMultiplayer.cs) · [Assassinen](../Pathfinding/src/Assassins/AssassinClimbRuntime.cs) · [Kadenz](../Pathfinding/src/TroopMovement/TroopMovementFixRuntime.cs) |
| KI-Ziele und KI-Markt | AiEngage bereitet Zielhistorie vor und übernimmt sie im Abschluss. AI Market übernimmt das Host-Ledger gegen die reparierten Kaufzellen. Der Kauf des identischen Vierer-Restauftrags nach einer echten Reparatur ist auf zwei PCs belegt. Ein abweichendes Markt-Ledger und der nächste Zielauftrag bleiben eigene Prüffälle. [AiEngage](../BugfixesAndQoL/src/AI/Engage/AiEngageTargetPersistence.cs) · [AI-Markt](../BugfixesAndQoL/docs/AiMarketNativeContract.md) |
| KI-Verteidigungsaufbau | Hostzustand umfasst bekannte Zielorte, Zerstörungs- und Verzögerungszeiten, frühere AIV-Aufbauschritte und die Reihenfolge der Schadensüberwachung. Der Ersatz ist vor dem ersten Timer-Leser bereit. Einen während der Reparatur ausstehenden Wiederaufbau auf zwei PCs prüfen. [Wiederaufbau](../ExtraFeatures/src/AIDefenseRepairRuntime.Resync.cs) |
| Bewegungsscheduler | Ein Record verbindet Fast-Befehle, Bewegungsfälle, Auftragsreihenfolge und Fortsetzung von Warte-Policies. Native Identitäten werden vor der Veröffentlichung geprüft. Die Shift-Warteschlange liest den Ersatz vor dem Scheduler-Tick. Offene Suchläufe beginnen auf dem reparierten Terrain erneut. [Fast-Bewegung](../Pathfinding/src/Engine/MovementCaseResync.cs) |
| Private Granary- und Armory-Bestände | Ein gemeinsamer Ersatz verbindet Lagerbelegung, Ledger und Replay-Information mit der benötigten Kapazität. Die Vorbereitung verifiziert die referenzierten nativen Gebäude. Der Prüfpunkt für reine Lagerabweichungen steht aus. [Lager-Provider](../APIShared/src/Economy/Storage/NativeStorageRuntime.Resync.cs) |
| Marktpreise und AutoTrade | Chore 61 repariert die Preistabelle und die AutoTrade-Werte je Ware. Private Basis- und Fremdpreisdaten sowie die KI-Preisprojektion kommen vom Host. Die globale AutoTrade-Freigabe hat einen eigenen Runtime-Record für effektives natives Gate und bestätigte Entscheidung. [Marktpreise](../APIShared/src/Economy/MarketPriceModifiers.cs) · [AutoTrade](../APIShared/src/Economy/AutoTrade.cs) |
| Weitere Weltfortsetzung | RandomEvents, Starttruppenschutz, Torhausautomation, Krankheitsträger, Wasserträger-Ziele, Gebäudepause, Plague-Popularität und Mana-Regeneration haben eigene Provider. Mana verwendet Frühaufnahme. Den ersten Termin, Schutztest, Statuswechsel oder Verbrauch des reparierten Zustands prüfen. |

## Offene Integrationen

- **Produktion und Lager.** WorkerProduction und WeaponProduction erweitern
  Chore 56 und 57 sowie deren Prüfsummen. Der gemeinsame Commit mit privaten
  Lageransprüchen, Sequenzen und Belegen fehlt. Die MP-Freigabe für gepoolte
  Produktion hängt davon ab. Stockpile-Sektoren haben weiterhin ihren eigenen
  SP-/Editor-Vertrag.
- **FastMovementScheduler.** Die erste Ausführung eines offenen Hostbefehls
  und der Ersatz des konkurrierenden Clientbefehls sind auf zwei PCs
  nachgewiesen. Der tatsächliche Neustart einer unterbrochenen Suche und
  der native Chore-Nachlauf stehen als eigene Zwei-PC-Fälle aus.
- **Marktpreisbasen und AutoTrade.** Der erste Preisleser und die erste
  Handelsentscheidung brauchen einen Laufzeitnachweis. Für die globale
  Freigabe steht der Hostabgleich am Ladeversuch bereit. `6.0` und `7.1`
  enthalten keinen AutoTrade-Record. Der abweichende Wert wird derzeit
  durch isolierte Tests des Protokolls und der Auflösung abgedeckt.
- **Frühes Laden.** Spielerslot und Archivherkunft bleiben lokal.
  KI-Militär und AutoTrade haben eine vom lokalen Archiv getrennte Hostbereitstellung.
  Ein späterer Resync ersetzt die Prüfung vor dem ersten spielwirksamen Leser nicht.

Der native AutoTrade-Schalter liegt bei `0x87ECAC0`. Setup und Laden besitzen
Schreibpfade dorthin. Die gesichteten Vanilla-Transportziele der Reparatur
54–67 enthalten diese Adresse nicht. Der Runtime-Provider übernimmt daher
die effektive Host-Freigabe gemeinsam mit der bestätigten Entscheidung und
prüft beim Vorbereiten die native Schreibstelle und den Missionsmodus.
`AutoTrade.TryGetPermission` vergleicht die veröffentlichte Entscheidung
mit der aktiven Mission, dem Modus und dem nativen Schalter. Der frühe
Ladepfad wendet einen bestätigten Hostwert vor der ersten Handelsphase an.

## Automatischer Start einer nativen Reparatur

Die [Automatik](../APIShared/src/Multiplayer/MultiplayerResyncTrigger.cs) ist
im regulären Build aktiv. Bei `ResyncState<T>` ist der Vergleich eingebaut.
Eigene Codecs melden dafür `checkpoint` und `automatic: true` an. Ein
Prüfpunkt ohne diese Freigabe dient nur der Diagnose.

Der Host vergleicht alle 200 Simulationsticks die vollständigen Berichte
derselben Welt und Reparaturgeneration. Derselbe automatische Record muss
beim selben Peer zweimal in Folge vom Host abweichen. Die Bestätigung
`RESYNC_DRIFT_CONFIRMED` merkt den Start vor. Die tatsächliche Anforderung
erfolgt am regulären Vergleichspunkt von Vanilla bei übereinstimmenden
nativen Berichten. Eine native Abweichung hat Vorrang. Der Host prüft
unter anderem die aktuellen Teilnehmer, den freien Queue-Platz und das
Zeitfenster bis zum nächsten Prüfpunkt. Eine veraltete Anforderung verfällt.

Nach einer automatischen Anforderung sperrt APIShared weitere automatische
Versuche für die gesamte laufende Welt. `RESYNC_DRIFT_PERSISTS` meldet
fortbestehende Abweichungen. Erst zwei aufeinanderfolgende vollständige
Prüfpunkte mit Gleichstand bei allen automatischen Records und allen Peers
heben die Sperre auf. Eine neue Abweichung muss wieder zweimal bestätigt
werden. Vanilla kann weiterhin selbst eine Reparatur anstoßen.
[Prüfpunktlogik](../APIShared/src/Multiplayer/MultiplayerResyncDataRuntime.Checkpoints.cs) ·
[Native Start- und Abschlussgrenzen](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/DESYNC_CAPTURE.md#native-resync-start-and-empty-category-set-2026-12-13-vanilla-facts)

Die frühere Überlegung eines eigenen Engine-Halts wurde verworfen.
Ein kompletter Halt würde auch den Vanilla-Heartbeat unterbrechen.
APIShared nutzt die vorhandene Reparatur mit Chore 54, 55 und 67.
Der gemeinsame Abschluss wartet auf alle zugelassenen Teilnehmer.

## Abnahmedaten

### Automatischer Start und Vorrang von Vanilla

- [Reine Mod-Abweichung](../Testmods/MultiplayerAcceptance/scenarios/MP-mod-drift-host.json),
  Paarlauf 251. Die Peers reparierten auf Tick 824 einen abweichenden
  Vier-Byte-Datensatz bei leeren nativen Sektorflags. Die unmittelbar danach
  erneut erzeugte Abweichung blieb bis zur absichtlich wiederhergestellten
  Übereinstimmung bestehen. Der Host meldete die unterdrückte Wiederholung.
  Erst nach der Übereinstimmung und einer neuen bestätigten Abweichung folgte
  eine zweite Reparatur auf Tick 2816. Beide Peers simulierten danach
  weitere 1050 Ticks ohne zusätzliche Reparatur.
- [Gleichzeitige native Abweichung](../Testmods/MultiplayerAcceptance/scenarios/MP-mixed-repair-host.json),
  Paarlauf 250. Der Client erzeugte den nativen Fehler vor der zweiten
  Mod-Stichprobe. Beide Peers führten auf Tick 816 genau eine Reparatur aus.
  Der Host erfasste eine native Sektorabweichung. Die native Reparatur stellte
  den Clientwert wieder her und umfasste auch den abweichenden Mod-Datensatz.

Der [Auswertungstest](../Testmods/InGameTestFramework/tools/Test-PairedModDriftEvidence.ps1)
liest das Ergebnis und beide archivierten Player-Logs eines Paarlaufs. Er
prüft Reparaturanzahl, identische Ticks, Hostwert, übertragene Bytes,
Sektorflags, Fortsetzung und die fallbezogenen Nachweise. Beispielaufrufe
aus dem Workspace in Windows PowerShell:

```powershell
& 'Testmods/InGameTestFramework/tools/Test-PairedModDriftEvidence.ps1' -RunDirectory '.work/a/paired/251'
& 'Testmods/InGameTestFramework/tools/Test-PairedModDriftEvidence.ps1' -RunDirectory '.work/a/paired/250'
```

Die bestehenden Host- und Client-Szenarien lassen sich mit
`Testmods/InGameTestFramework/tools/Run-Paired.ps1` erneut ausführen. Die Auswertung
zählt ausgeführte Reparaturgrenzen und prüft das beobachtete Ergebnis. Eine
paketgenaue Zählung des ausgehenden Chore 54 erfordert einen Wire-Trace.

### Große Übertragung und Verlassen am 15. Dezember 2026

- Im [Großlastszenario](../Testmods/MultiplayerAcceptance/scenarios/MP-large-repair-host.json)
  (Paarlauf 256) stimmten zunächst 135 MiB überein. Nur der abweichende
  Vier-Byte-Record wurde übertragen. Bei der zweiten gezielten Abweichung
  übertrug eine einzige weitere Reparatur zehn Records mit 141.557.764 Byte
  (135 MiB plus vier Byte). Beide Peers setzten die Partie fort. Der Client
  zeigte wegen der Aufrundung 136 MiB an. Die Dauer von rund zehn Minuten
  ist ein Messwert dieses Aufbaus. Die Frist von 90 Sekunden betrifft
  ausbleibenden Fortschritt eines noch nicht fertigen Teilnehmers.
- Auf beiden PCs ließ sich die Verlassen-Bestätigung im ESC-Menü abbrechen.
  Alle 19 Spielschritte bestanden. Der Gesamtlauf scheiterte bei der
  Rücksicherung, weil Vanilla beide Autosaves überschrieben hatte.
  Beide Originale wurden aus Kopien mit den zuvor erfassten SHA-256-Werten
  wiederhergestellt. Die beiden Langtests deaktivieren nun Autosaves in
  ihrer Testlobby.
- In Lauf 257 blieb nach dem Client-Ausstieg die Hostmission offen.
  Der korrigierte [Abbruchpfad](../APIShared/src/Economy/WorkerProductionWorldSafety.cs)
  wechselt bei einem terminalen Resync-Fehler ins Hauptmenü.
  Im [Wiederholungstest](../Testmods/MultiplayerAcceptance/scenarios/MP-resync-exit-client.json)
  (Paarlauf 259) bestätigte der Client nach mindestens 2 MiB den Ausstieg.
  Beide Seiten erreichten das Hauptmenü ohne Commit oder erfolgreichen
  Reparaturabschluss. Der Host meldete den erwarteten Teilnehmerwechsel.
  Alle 17 Schritte und die Rücksicherung bestanden.
- Die Tests riefen die Funktionen des normalen ESC-Menüs direkt auf.
  Sie prüften weder die physische Taste noch einen bestätigten Host-Ausstieg
  oder eine echte Partie mit mehr als zwei menschlichen Teilnehmern.
  Der Resync-Balken selbst dient ausschließlich der Anzeige.

### Frühere Abnahmen

Im Paarlauf 220 ersetzte der Client seinen veralteten FastMovement-Befehl
durch den 240-Byte-Hostrecord. Host und Client protokollierten dieselben
nativen Akteur- und Gruppenidentitäten, dasselbe Ziel und den Abschluss bei
Tick 408. Auf Tick 409 wurde der Hostbefehl auf beiden Seiten genau einmal
nativ ausgeführt. Die Testfixture verwendet eine freie Bewegungsstrecke.

Im Paarlauf 227 hatten beide PCs denselben KI-Auftrag mit einem verbrauchten
Speer und vier offenen Speeren an beiden Reparaturgrenzen auf Tick 6416.
Der nächste erfolgreiche Speerkauf kaufte und verbuchte auf beiden PCs
genau diese vier Speere auf Tick 10754 mit dem erwarteten Goldabzug.
Die Markt-Ledger waren bei Beginn bereits gleich. [Markt-Abnahmedaten](../Testmods/AIMarketAcceptance/Findings/ResyncPairedAcceptance.md#nachweise-und-ergebnisentscheidung)

Im Paarlauf vom 13. Dezember 2026 wurden native Einheiten-Teilreparaturen
auf beiden Peers bei Tick 208 und 608 abgeschlossen. Der Client-Lord hatte
danach jeweils wieder seine erwarteten Trefferpunkte. Beide Seiten meldeten
13 Provider-Records und keine angeforderten Payloads. Die Marktsonde bestätigte
an den einzelnen Callbacks unveränderte Kaufzellen und Gutschriften. In diesem
Test war kein Fünferauftrag mit Rest 4 aktiv. Der Lauf belegt die gemeinsame
Reparaturgrenze bei passenden Modzuständen. Die alte Runner-Auswertung zählte
die absichtlichen MakeDesync-Meldungen als unerwartet. Die korrigierte
Auswertung akzeptiert dieselben archivierten Zeilen und meldet zusätzliche
Reparaturen oder fehlgeschlagene Marktprüfungen weiterhin als Fehler.

`6.0` bleibt Negativkontrolle. Im Originalpaar `7.1` unterscheidet sich die
Auftragshistorie durch den Hosteintrag `Idle` für Gruppe 4430, Global-ID 3981,
Spieler 6. Die nachgeprüften nativen Global-ID-Differenzen betreffen 25 lebende
Einheiten und Gebäude 1036. Health bildet 24 dieser Einheiten und das Gebäude
ab. Einheit 3034 hat auf beiden Seiten keine Health-Zeile. Die Health-IDs passen
zum jeweiligen nativen Archiv. Ein KI-Record-Commit darf diese IDs nicht ändern.
Der verursachende Writer und die Reihenfolge der Abweichungen sind ohne
beidseitigen Trace offen. Der kompilierte frühe KI-Validator akzeptierte die
vier Originalrecords offline. Der semantische Vergleich fand `6.0` gleich und
`7.1` unterschiedlich. Die native Save-Sektion 1051 enthält in beiden Paaren
den lokalen Slot 1 auf dem Host und Slot 2 auf dem Client.

Im ersten Paarlauf mit `7.1` verifizierte und übernahm der Client den
4483-Byte-KI-Record desselben Ladeversuchs vor dem nativen Ladetick 55068.
Beide Save-Prüfungen waren erfolgreich. Der Testablauf hatte den Client
bereits bei einem vorübergehenden Ready-Hinweis beendet. Der Testwächter
beendete dessen verbliebenen Prozess. Der anschließende Kontrolllauf `6.0`
bestand auf beiden PCs einschließlich der ersten 35 Ticks am Archiv-Tick
212864 ohne KI-Transfer. Der Runner stellt das Layout wieder her und prüft
die ursprünglichen Save-Inventare.

Im Wiederholungslauf 218 meldeten Host und Client den Ladetick 55068. Der
Client verifizierte und übernahm erneut den 4483-Byte-Record vor diesem
Ladeanker. Die Prüfung der Ladeansicht bestätigte auf beiden PCs das Ende
der Verbindungsanzeige und die aktiven Slots 1 und 2. Beide bestanden die
ersten 35 beobachteten Ticks und beendeten das Spiel regulär. Ein nativer
Resync wurde auf beiden Peers mit 15 passenden Provider-Records und ohne
erneute Payload-Übertragung abgeschlossen. Welche nativen IDs repariert
wurden, wurde dabei nicht gemessen.

Der laufende Runner hatte noch den alten PowerShell-5.1-Parser für die
deutsche Ready-Meldung geladen. Die korrigierte Regex wurde unter Windows
PowerShell mit beiden archivierten Logs geprüft und akzeptiert die bekannte
Wartemeldung. Eine permanente Ablehnung oder eine andere Fehlermeldung
bleibt ein Testfehler. Beide Plugin-Layouts und Save-Inventare wurden
verifiziert wiederhergestellt.
