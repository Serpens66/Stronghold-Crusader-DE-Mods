# Spielstände im Modpack – Prüfstand 19.12.2026

Geprüfter lokaler Arbeitsstand auf Modpack `develop` ab `ab3232353c284ebba82f703d0dca5c5625fe3531` und APIShared `dev/Serpens66` ab `80c5a1e7ae8bcfea9f36a6b36cee109f6f29e9a2`, jeweils einschließlich der Änderungen dieses Auftrags. Die Ausgangsfassung der Registry stimmt mit APIShared `develop` bei `f9c7d005115bef90908ed30aecdd4bd8356361c2` überein. Spielversion V2.8.2, SHCDE-SE 2.15.2.0, CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.

## Umfang

[Speicherwege und Nachweise](../Shared/Tools/Validation/SaveContracts.psv) führt je Stelle die Quelle, Zustandsregel und den Testbezug. 24 versionierte Registrierungen, 18 direkte Extender-Aufrufe einschließlich der Adapter, vier Slot-Nutzer und zwei indirekte Nutzer für Baukosten und Gerbereien. Das sind 48 Stellen, keine Anzahl gleichzeitig aktiver Mods. Die übrigen durchsuchten Modquellen enthalten keinen eigenen Aufruf dieser Art. Das beweist keine vollständige Rekonstruierbarkeit jedes internen Zustands.

Der erste geprüfte Stand wurde als Modpack `3431c73a792b4c52cf8100a19094e9b08e7964ca` und APIShared `8074b317a91c6695a42a480aa21a6ee23ebd5cc4` auf GitHub gesichert. Die nachfolgenden Prüfungen umfassen zusätzlich Pathfinding 0.1.35 und ExtraFeatures 1.0.147. Der Katalog enthält jetzt für alle 48 Stellen einen Testbezug. Die frühere Ausnahme für 25 reine Quellprüfungen entfällt.

## Neue Teilnehmer aufnehmen

1. Festlegen, wer den Zustand besitzt und ob ein APIShared-Dienst ihn bereits speichert. Zum Beispiel verwendet BuildingCosts die Zahlungsbelege von HumanConstructionCosts. Einen zweiten eigenen Datensatz dafür zu schreiben würde zwei konkurrierende Quellen schaffen.
2. Für eigenen Zustand einen stabilen Bezeichner, Formatversion, kleinste lesbare Version und Eintragsnamen festlegen. Registrierung und Scope nach dem [APIShared-Vertrag](https://github.com/SHCDE-APIShared/APIShared/blob/8074b317a91c6695a42a480aa21a6ee23ebd5cc4/docs/SAVE_DATA.md#capturing-active-simulation-work) wählen. Pflichtzustand erst nach erfolgreicher Registrierung aktivieren. Vor Freigabe den Laufweg für Speicherstand, Karteneditor und Multiplayer separat prüfen. Eine Speicherregistrierung richtet keine Resync-Übertragung ein.
3. Das Beispiel [KnightPending](../ExtraFeatures/src/KnightDismountRuntime.Save.cs) zeigt Restzeit und erneute Bindung von Reservierungen. Im Capture keine laufenden Aufträge stornieren, keine Zahlung wiederholen und keine Live-Daten filtern. Die Kopie filtern. Für einen ersetzten Auftrag alte Herkunft zurücksetzen. Beim Laden die Partiekennung prüfen. Direktes erneutes Speichern vor dem ersten Tick muss auch gestufte Daten enthalten.
4. Eine Zeile pro Aufruf in `SaveContracts.psv` eintragen. Das Format ist `Source|Route|Invariant|Evidence`. Pfade relativ zum Workspace angeben. Routen sind `versioned`, `extender`, `slot`, `payments`, `building` und `critical`. Neue Helfer im Detektor und seinem Negativtest ergänzen. Für normale Tests den Testpfad angeben. Für einen Fall im gemeinsamen Läufer den exakten Namen anschließen, etwa `Shared/Tests/SaveContracts.Tests/Program.cs#Pathfinding climbing orders`. Den Fall in [Program.cs](../Shared/Tests/SaveContracts.Tests/Program.cs) anmelden und die Zustandswerte prüfen. Bei einem neuen Mod dessen gebautes Paket in die Modulliste aufnehmen.
5. Leere, aktive, abgeschlossene, abgebrochene und ersetzte Aufträge sowie eine ungültige Zuordnung prüfen. Für neue Formate auch alte, fehlende, beschädigte und zu neue Daten prüfen. Ein vollständiger Fortsetzungstest vergleicht die Welt nach dem ersten Folgeschritt mit dem ununterbrochenen Lauf.

Nach dem Bauen der aktuellen Pakete im Workspace mit .NET 10 und dem installierten Script Extender aus dem Modpack-Stamm ausführen. Für abweichende Spielpfade `-GameDirectory` setzen.

```powershell
& ./Shared/Tools/Validation/Test-SaveContracts.ps1 -SelfTest -RunParticipants
```

Die reguläre Vorprüfung liest Quellpfade und Aufrufzahlen. Der Selbsttest prüft fehlende und doppelte Registrierungen sowie fehlende Testnachweise. Der zusätzliche Schalter startet einen separaten Prozess mit den gebauten DLLs. Er vergleicht die tatsächlich bestandenen Fälle mit den im Katalog benannten Fällen. Die übrigen 23 Verweise gehören zu eigenständigen Testprogrammen und Spielszenarien und müssen dort ausgeführt werden. Eine veraltete DLL testet alten Code. Die Quellprüfung erfasst bekannte Aufrufmuster unter `src`, keine beliebigen indirekten Aufrufe. Die Verhaltenstests verwenden teilweise Reflection auf interne Typen. Nach einer Umbenennung müssen die betroffenen Adapter angepasst werden.

## Nachprüfung der 25 Stellen

Alle 25 benannten Tests bestanden. Die Fälle prüfen jeweils eine konkrete Eigenschaft. Zum Beispiel prüft der KI-Zieltest ungültige und abgelaufene Einträge ohne native Weltabfragen, der Kartentest die Abgrenzung zu Spielständen und der Gerbereitest die Wiederverwendung einer Gebäudenummer. Sie bilden keine vollständige Simulation aller Übergänge. Ergänzend liefen die bestehenden Tests für Trail-Daten (120), RandomEvents (259), Jagd (1.357), ältere Gesundheitsdaten (4.367), Starttruppen sowie Torhäuser, Seuchen und Verteidigungsaufträge. Die Pathfinding-Engine-Suite prüfte 311 echte Laufzeitmethoden. Die UI-Prüfung folgt den aktuellen Trail-Containern bis zum zugehörigen Raster.

**Bestätigter Fehler in Pathfinding 0.1.34.** Beim erneuten Speichern vor dem ersten Tick war der geladene Kletterauftrag noch nicht in der aktiven Liste. Der alte Writer lieferte null Aufträge. Der Test mit der gebauten DLL schlug fehl. In 0.1.35 werden die für diese Partie vorbereiteten Aufträge einschließlich ihrer Zielzuordnung mitgeschrieben. Neue Befehle übernehmen die geladenen Aufträge vor der Änderung. Beim Missionsende wird der zugehörige Zwischenspeicher verworfen. Die Gegenprobe erhält beide Einträge bytegenau und verwirft eine verkürzte Zielzuordnung. Die Übergabe an den Writer wurde isoliert nachgestellt. Die Gegenprobe im Spiel ist unten dokumentiert.

**Befehle unmittelbar nach dem Laden.** In ExtraFeatures 1.0.146 suchte „Stopp“ nur in der aktiven Liste. Vor dem ersten Tick lagen die geladenen Aufträge separat. Ein weiterer Auftrag konnte bereits die aktive Liste ändern, während Capture noch ausschließlich die geladenen Daten schrieb. 1.0.147 übernimmt diese Daten vor der Änderung. Die lokale Auswahl liest bei einem ausstehenden Netzwerkbefehl nur die sortierten Daten. Erst der synchronisierte Befehl übernimmt die Reservierungen. Die ExtraFeatures-Suite (8.841 Prüfungen) prüft dabei insbesondere die Auswahl anhand von Spieler und globaler Einheitennummer, einschließlich leerer und fremder Einträge. Die Befehlsreihenfolge wurde am Code geprüft. Der Stopp-Befehl wurde im Einzelspieler geprüft. Der Netzwerkbefehl für diesen Sonderfall ist nicht durch den allgemeinen Multiplayer-Speichertest abgedeckt.

### Mods ohne eigene Registrierung in der Liste

| Mod | Beobachteter Bezug |
| --- | --- |
| BuildingLimit | Modsettings, keine zusätzliche eigene Archivregistrierung gefunden |
| CastlePlanner | Deaktiviert beim Laden die erneute native Burgplatzierung |
| CheatMod | Modsettings und Eingriffe in die laufende Welt |
| ExtendedData | Die untersuchten Trail- und Kartenhandler liegen in APIShared |
| ExtremePowers | Modsettings, keine zusätzliche eigene Archivregistrierung gefunden |
| SerpsModsHost | Schließt den Host explizit aus den automatisch gespeicherten Modsettings aus |
| UnitCosts | Modsettings und native Rekrutierung, Pferdebindung im Rittertest geprüft |
| UnitLimit | Modsettings und prozesslokale Reservierungen. Beim Laden bindet ExtraFeatures die Reservierung erneut. |

## Reproduktion und Verhalten

- Der gemeinsame Steinbedarf behielt die Einheit eines früheren Munitionsauftrags beim Wechsel auf Baumaterial. Der Test in `AiMarket.Tests/Native` reproduzierte vor der Korrektur den Validierungsfehler. Der Produktionspfad ersetzt die Herkunft mit dem neuen Auftrag. Die gemeinsame Erfassung für Spielstand, Checkpoint und Reparatur verwendet denselben Datensatz. Der strenge Leser blieb unverändert. Ein erneuter Versuch im alten Build hat keine garantierte Erfolgsquote.
- Die Burggrabenprüfung scheiterte vor der Änderung an der Deaktivierung durch reine Abfrage. Inaktive Abfragen und fehlgeschlagene Filter lassen den Live-Puffer bestehen. Fehler werden an APIShared gemeldet. Die bestehende Registrierung bleibt optional.
- Bei Ritterumwandlungen ersetzt `KnightPending` den Save-Hook mit Stornierung und verzögertem Speichern. Der neue Eintrag ist für aktuelle Spielstände atomar. Ältere Spielstände ohne Eintrag starten ohne ausstehende Umwandlung. Nur beim Laden einer passenden Mission werden Reservierungen erneut gebunden. Bei ungültiger Zuordnung greift der Stornopfad. Die alten Netzwerkbefehle bleiben lesbar.
- Die Registry vergleicht die unveränderliche Teilnehmerliste per Referenz. Bei Erweiterung prüft sie die Zahl der betroffenen Pflichtteilnehmer erneut. Das setzt die bestehende reine Erweiterung der Liste voraus. Keine neue Tick-Abfrage oder Warteschlange. Während einer unvollständigen nativen Änderung, etwa einer offenen Rettungsoperation, bleiben die bestehenden Sperren wirksam. Eine Überlappung mit einem regulären Spielstand wurde im Test nicht beobachtet. Beschädigte, nicht lesbare oder fehlende Pflichtdaten können einen Schreibvorgang weiterhin verhindern.

## Verifikation

APIShared mit `build.bat /nopause /noinstall /source:working /tests:full` und prozesslokalem `DOTNET_TieredCompilation=0`. Ohne diese Einstellung schlug ein bereits vor der Änderung vorhandener Null-Allokationstest bei isoliertem Lauf fehl. 1.017 Core-Tests bestanden. APISharedTests meldete 2.242 bestanden und einen übersprungenen Test (`ScannedFriendConsumersBindOnlyPinnedInternals`). Native KI-Markt-Tests, 6.528 Burggrabenprüfungen, 8.840 ExtraFeatures-Prüfungen, Rettungssuite, 8.108 ModOptions-Prüfungen und 3.552 AutoSend-Prüfungen bestanden. Die Pathfinding-Suite `Movement.Tests` lief mit dem Modverzeichnis als Arbeitsverzeichnis fehlerfrei durch.

Auf dem getrennten Desktop mit den Test-DLLs und dem übrigen installierten Modpack liefen die folgenden UiAcceptance-Szenarien.

| Szenario | Ergebnis | Beobachtung |
| --- | --- | --- |
| SP-extra-features-production-save | 32/32 | Manuell, Quick- und Autosave mit erneutem Laden, Produktionsfortschritt und Neustart. Schrittzeiten 747, 670 und 656 ms einschließlich Testaufwand. |
| SP-worker-production-editor | 10/10 | Produktionszustand im Editor |
| SP-horse-pending-save | 25/25 | Pausiert nach 2,25 von 15 Simulationssekunden. Archiv direkt geöffnet, Einheit 1097, Stall 1094, Platz 1, 2.250.000 Zeiteinheiten. Nach Laden gleicher Fortschritt, Abschluss und Gold 5.000 → 4.925. |

Die Spieltests decken keinen erzwungenen KI-Auftragswechsel und kein Absteigen mit offener Reservierung ab. Die folgenden Läufe verwenden UiAcceptance 0.1.57, Pathfinding 0.1.35 und ExtraFeatures 1.0.147.

### Gegenproben im Spiel vom 19.12.2026

- [SP-horse-stop-restored](../Testmods/GameplayAcceptance/scenarios/SP-horse-stop-restored.json), Lauf `bbf6f471304c4dbdaa8d0dc79c342aba`, 23/23. Gespeichert bei 2.250.000 Zeiteinheiten. Beim Stopp war der bezahlte Auftrag noch vorgemerkt. Der Spielbefehl für Einheit 1099 leerte beide Listen und erstattete 75 Gold auf 5.000. Danach liefen 100 weitere Ticks.
- [SP-pathfinding-climb-resave](../Testmods/PathfindingAcceptance/scenarios/SP-pathfinding-climb-resave.json), Lauf `3c80b8ab852b4538a2736071073c11e5`, 33/33. Bei Missionsstart hatte der erste Versuch bereits aktive Aufträge (in der Messung Tick 190 statt 187). Deshalb pausiert der Test schon beim Ereignis `NativeLoaded`. Vor dem zweiten Speichern, danach und nach dem Laden der zweiten Datei lag der Tick jeweils bei 186, mit fünf vorgemerkten und null aktiven Aufträgen. Der Datensatz umfasste beide Male 409 Bytes. Alle zehn Angreifer erreichten das ursprüngliche Gebäude 1047 und beschädigten es. Wie beim normalen Ladetest erhält das Testgebäude seine erhöhte Haltbarkeit erst nach den ersten 20 Ticks.
- [MP-save-round-trip](../Testmods/MultiplayerAcceptance/scenarios/MP-save-round-trip-host.json), Lauf `paired-69bedd742621`, zwei Menschen in einer privaten Partie. Das Speichern gelang auf beiden Rechnern. Die ZIP-Prüfung beider Anhänge war fehlerfrei. Alle 37 gemeinsamen Einträge waren bytegleich, einschließlich `AIMarketPendingDemand`. Nur beim Host vorhanden waren `APIShared-SavegameModSettings` und `serp-randomevents-state`. RandomEvents übernimmt im Multiplayer den Initialisierungszustand des Hosts. Beim Laden in einer zweiten Lobby im selben Prozess erreichte der Host Tick 192 aus dem Archiv. Der Client erhielt den Seed, meldete innerhalb von 30 Sekunden keinen Missionsstart und der Host erreichte die geforderten 240 Folgeticks nicht. Der Lauf ist fehlgeschlagen. Es gab keinen erneuten Capture-Fehler des KI-Markts.
- Neustart beider Spiele, Lauf `paired-885528f7b3ee`, Host 8/8 und Client 7/7. Der Paired-Runner hat die beiden Originaldateien unter einem temporären gemeinsamen Namen geladen. SHA-256 Host `00023ed09a50c2b6f9b839260b344db392eb25f98a4eeb493ffca6aaa40fdb0e`, Client `204e6b5ea3b1b4e8937676a2284eff993717cb86dc0ca0f24e2825f817d3827b`. Beide erreichten Archivtick 192, bestätigten die lokale Spielerzuordnung 1 und 2, verließen den Verbindungsbildschirm und simulierten 240 weitere Ticks. Für diesen Versuch war zusätzlich der inaktive Testmod MakeDesync für den Folgelauf installiert. Diese Gegenprobe belegt die Lesbarkeit der Dateien. Sie isoliert keine Ursache für den ersten Hänger.
- [MP-save-six Host](../Testmods/MultiplayerAcceptance/scenarios/MP-save-six-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-save-six-client.json), Lauf `paired-341e4d481319`, Host 37/37, Client 24/24. Beide Seiten mit MakeDesync und dem vollständigen Testlayout. Auf `AcrossTheStream.map` spielten zwei Menschen und sechs Wölfe mit festen Startplätzen. Bei aktivem Überkauf-Fix wartete der Host 1.200 Ticks. Nach dem Speichern verließ zuerst der Host die Partie. Die nächste Lobby öffnete erst nach Bestätigung des Clients. Nach der Bereitschaft wartete der Host fünf Sekunden vor dem Laden.
  - Beide ZIP-Anhänge bestanden die CRC-Prüfung. Alle 38 gemeinsamen Einträge stimmten bytegenau überein. Nur das Hostarchiv enthielt zusätzlich die gemeinsamen Mod-Einstellungen. Der Eintrag `_SE_ModData_AIMarketPendingDemand.msgpack` war auf beiden Seiten 1.156 Bytes lang. Der Abschnitt `ledger` enthielt nach `AMD1` zwölf Zeilen zu 92 Bytes, je zwei für die Spieler 3 bis 8. Das belegt einen aktiven Markt beim Speichern. Ein konkreter Wechsel von einem Munitionsauftrag zu einer anderen Quelle wurde nicht erzwungen.
  - Beide Seiten erreichten Archivtick 1.212. Nach 240 weiteren Ticks löste der Testclient einen kontrollierten Einheiten-Resync aus. Beide Seiten bestätigten den Abschluss bei Tick 1.608. Die Lebenspunkte des Lords entsprachen wieder dem Sollwert von 150.000. Weitere 180 Ticks und die Prüfung der gespeicherten Einstellung bestanden. Der Läufer prüft die Spielschritte automatisch. Der zusätzliche Bytevergleich und die Auszählung der Marktaufträge erfolgten separat an den archivierten Dateien.
- Wiederholung des ursprünglichen Zwei-Spieler-Szenarios, Lauf `paired-e8515759dfb3`, Host 30/30 und Client 22/22. Unveränderte Schritte von `MP-save-round-trip`, diesmal mit UiAcceptance 0.1.57 und dem inaktiven MakeDesync. Beide luden im selben Prozess bei Tick 192 und simulierten danach 240 Ticks. Dieselben 37 gemeinsamen Mod-Einträge stimmten innerhalb dieses Paars bytegenau überein. Wie beim ersten Versuch war die KI-Marktliste mangels KI leer. Aus diesen Läufen folgt keine belastbare Fehlerwahrscheinlichkeit. Diese ersten Gegenproben betreffen private Mehrspieler-Gefechte. Die Kampagnenprüfung folgt im nächsten Abschnitt.

### Untersuchung des sporadischen Ladehängers am 19.12.2026

Modpack `83e9e48e0c5ce7ce7623942df1c035865c8c7d64`, APIShared `8074b317a91c6695a42a480aa21a6ee23ebd5cc4`. Der Testmod wurde im Laufe der Untersuchung erweitert. Die beiden Rechner speicherten in privaten Steam-Lobbys jeweils ihre eigenen Dateien und luden sie anschließend im selben Spielprozess. MakeDesync war bei diesen Versuchen nicht installiert.

| Versuch | Laufkennungen im Paired-Runner | Ergebnis |
| --- | --- | --- |
| Unverändertes Szenario aus dem ersten Fehlerlauf | `77031aa3e609` | Host 30/30, Client 22/22 |
| Koop-Kampagne, Mission 1 | `c5880f01ad98` | Host 33/33, Client 24/24 |
| Passive Beobachtung des Clients nach Bereitmeldung | `d5f1190ea4b9`, `b118a14d1668`, `ccaac08f2a0c` | Alle drei bestanden |
| Client verlässt die erste Partie mindestens 20 Sekunden vor dem Host | `de299b855617` | Bestanden |
| Host wartet vor dem Laden zusätzlich 250, 750 bzw. 2.500 ms | `e2349b0e51ea`, `c06f919955f0`, `5ab8f0317f08` | Alle drei bestanden |
| Client nach lokaler Bestätigung einmalig 2.200 ms verzögert | `69bdb23cc911` | Frühes Paket empfangen und später erfolgreich verarbeitet |

**Koop-Kampagne.** [Host](../Testmods/TrailsAcceptance/scenarios/MP-coop-save-host.json) und [Client](../Testmods/TrailsAcceptance/scenarios/MP-coop-save-client.json) über den Paired-Runner starten. Beide prüften den Spielmodus `CoopTrail`, die angepasste Mission 1, zwei echte menschliche Spieler und zwei importierte Burgvarianten für die erste KI. Nach 180 Ticks speicherte der Host. Die 38 gemeinsamen Archiveinträge waren bytegleich, beide ZIP-Prüfungen fehlerfrei. Der Host hatte zusätzlich die Einstellungen und RandomEvents. Das Spiel öffnete nach dem Verlassen selbst eine neue Koop-Lobby. Beide erreichten beim Laden Tick 188 auf den Spielerplätzen 1 und 2, verließen den Verbindungsbildschirm und bestätigten nach 240 Ticks die gespeicherte Mission sowie deaktivierten automatischen Handel. Ein Missionssieg und das Freischalten der Folgemission waren nicht Gegenstand des Tests.

Zwei Vorversuche scheiterten im Testablauf. In `6d073605d2e7` fehlte vor dem Speichern die erwartete Logzeile zur Startbestätigung, obwohl beide Seiten den richtigen Missionskontext hatten. In `77e7c0e72922` gelang das Speichern. Der Test erwartete danach das Hauptmenü und versuchte wiederholt, die automatisch geöffnete Lobby zu verlassen. Der neue Test prüft die Mission direkt, folgt der zurückgegebenen Lobby und verändert den separaten Test der Startbestätigung nicht.

**Eingrenzung.** Beim ursprünglichen Fehler `69bedd742621` erhielt der Client das Startpaket vom Typ 2. Die Meldung `SE_LOBBY_HANDSHAKE` wies beim Ablauf der Frist eine vorgemerkte Nachricht, keine Wiedergabe und Sitzung 0 aus. Der Client erreichte keinen `MISSION_ANCHOR` für das Laden. Der Host hatte den archivierten Tick erreicht. Der verwaltete Spielcode veröffentlicht den Dateinamen über das Steam-Lobbyfeld `start`. Die Lobby übernimmt diesen Wert bei der Aktualisierung. Anschließend sucht `FRONT_Multiplayer.Update` den Dateikopf und ruft `Platform_Multiplayer.StartSave` auf. Die APIShared-Freigabe und das Startpaket laufen separat. Der frühere Fehlerlog belegt nicht, welchen Wert Steam beim Client lieferte oder ob die Oberfläche die Aktualisierung verarbeitete.

Im verzögerten Gegenversuch stand der Dateiname bereits in Steam, während der lokale Lobbywert noch leer war. Auch hier traf das Paket vor dem Kartenwechsel ein. APIShared spielte es nach Beginn der Sitzung 2 einmal ab. Die künstliche Verzögerung wurde nach dem Versuch aus dem Testmod entfernt. Eine frühe Nachricht allein erklärt den Hänger daher nicht. Die 30 Sekunden sind die beobachtete Wartefrist. Für eine Änderung der Frist oder ein zweites Auslösen des Ladens gibt es keinen Nachweis.

**Erneute Diagnose.** UiAcceptance 0.1.58 enthält `Mp.AwaitReload`. Der Schritt beobachtet in der bereits betretenen Lobby bei Zustandsänderungen den gemeldeten und lokal übernommenen Startwert, die Lobbyzuordnung, den Ladezustand und die Szene. Er klickt keine Dialoge weg. Im Fehlerfall die Zeilen `MP_RELOAD`, `SE_LOBBY_HANDSHAKE`, `SAVE_SETTINGS_CONFIRMED` und `MISSION_ANCHOR` beider Rechner gegenüberstellen. Die Funktion ist nur im Testmod verfügbar. Bis zur Klärung beide Spiele vollständig neu starten und das ursprüngliche Dateipaar erneut laden, wie in `885528f7b3ee` geprüft. Der sporadische Ladefehler bleibt offen.

## Messungen

`AtomicSaveScalesAcrossParticipants` nutzt die echte Registry mit simuliertem Extender und 20 Wiederholungen. Bei 20.000 Nutzbytes ergaben sich folgende Mittelwerte in ms für Erfassung und Auslieferung. Die Teilnehmer simulieren keine Netzwerkpakete.

| Teilnehmer | Vorher | Nachher | Wiederholung |
| ---: | ---: | ---: | ---: |
| 1 | 0,0392 | 0,0393 | 0,0503 |
| 10 | 0,0864 | 0,0691 | 0,0580 |
| 50 | 0,8544 | 0,1285 | 0,0864 |
| 100 | 2,2020 | 0,1969 | 0,1321 |
| 200 | 8,4666 | 0,3934 | 0,2051 |

Bei 50 Teilnehmern mit 20.000, 200.000 und 2.000.000 Nutzbytes wurden 103.800, 643.800 und 6.043.800 Bytes pro Vorgang zugewiesen. Die Laufzeiten betrugen 0,0864, 0,5304 und 3,8508 ms. Separate Messungen der Engine-Sperre, Wartezeit, Dateiüberprüfung, GC-Pausen und des Prozessspeichers fehlen.

PerfProbe im Automationsmodus bei 1280 × 720, gleicher Einzelspielerstand `test_dustyFPS2.sav` (SHA-256 `E8F684E2AB0692F6781AB5FD3992E11DFA0A56A8A773D19C73622107283978DB`), Zoom 0,175, 12 Sekunden Pause und 18 Sekunden Spiel. A ist die vorhandene Installation, B ersetzt APIShared, BugfixesAndQoL und ExtraFeatures. Dieser Vergleich isoliert die Registry nicht.

| Lauf | FPS Pause | FPS Spiel | Frame p95 ms | Ticks/s | längste Ticklücke ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| A1 | 168,7 | 59,4 | 24,721 | 154,6 | 71,2 |
| B1 | 164,6 | 62,3 | 23,954 | 156,1 | 70,9 |
| A2 | 168,3 | 59,3 | 24,276 | 159,5 | 72,1 |
| B2 | 171,9 | 58,6 | 24,204 | 155,3 | 72,7 |

Kein wiederholter Einbruch im Spielbetrieb. Diese Läufe messen keine Speicherpause. Die Testergebnisse erlauben keine Aussage über die Häufigkeit des ursprünglichen Fehlers.
