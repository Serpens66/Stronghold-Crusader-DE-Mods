# DesyncTest: nativer Vertrag

Referenz für CrusaderDE.dll ist SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Die Backend- und Assembler-Hashes in `NativeHooks` sind Offline-Buildnachweise für den geprüften Script Extender 2.15.0.

Im Spiel gelten die geprüften Hook-Spannen, Relokationen und Patchformen. Bei Missionsstart werden die publizierten Spannen gegen die Livebytes abgeglichen. Der Mitschnitt nennt die tatsächlich geladenen Backend- und Assembler-Hashes.

## Codeziele

Die exakten Bytes, Längen und Namen stehen in `NativeHooks.Sites`; `tools/Audit-Native.py` prüft sie gegen die installierte DLL und alle eingehenden Referenzen der ausgewählten Rohbaseline. Das Buildprotokoll enthält die vollständige Instruktionsliste. Registervertrag an Dispatch-Callsites: Tabellenbasis R15, R12 oder R14 plus RAX*8; originale Handler erhalten keine ausdrücklichen Argumente, ihr Ergebnis wird hier nicht konsumiert. Der Wrapper ruft das tatsächliche Liveziel genau einmal über die native Windows-x64-ABI auf. Die Chore-Tabelle kann verwaltete Thunks enthalten, etwa Extenders Chore 106. Der Direktaufruf benötigt weder eine Umwandlung dieser Zeiger in einen eigenen Delegate-Typ noch einen Cache der Handlertabelle. Nichtvolatile Register und Windows-x64-Stackvertrag bleiben erhalten. Nach der ersetzten Call-Instruktion werden die verdrängten Originalinstruktionen unverändert wieder ausgeführt; dort benötigte Flags entstehen wie zuvor. Kein RedBird-Context-Callback mit ungeklärten Flag-/XMM-Annahmen.

| RVA | Länge | Besitzer/Vertrag |
|---|---:|---|
| `0x22020` | 19 | Prüfsummenbuilder `void(manager,int)`; Post nur wenn Guard/Aufschub vor Original Berechnung zulassen |
| `0xD1AD0` | 17 | Scheduler `void(manager)`; zusätzliche Proben nach genau einem Originalaufruf |
| `0x1F5F0` | 14 | Feldtransfer `void(manager,field,length,scheduled,unpack)`; Pufferoffset noch vor Original, nur lesende Kopien |
| `0x86480` | 19 | DLL_ReceiveChore `int(player,data,length)`; identisches Rückgabeergebnis, Rohdatenaufnahme ohne Simulationsthreadannahme |
| `0x190B30` | 15 | Arbeitersuche `int(unitManager,ushort role,int building,int player,int ordinal)`; R9D ist der Spieler, der nullbasierte Arbeitsplatz ist das fünfte ABI-Argument. Ergebnis im EAX ist 0 oder der gewählte Unit-Slot. |
| `0xBB3D0` | 15 | Gebäudeeingang `int(buildingManager,int building,int oneBasedOrdinal,int expansion)`. Ergebnis 0 ohne Ziel, 1 für regulären Zugang, 2 für Fallback. Die Arbeiterprobe nutzt ihren Arbeitersuchkontext. Die Kandidatenprobe erhält hier einen eigenen Kontext für alle Ochsenstände. |
| `0xBB56A`, `0xBB784`, `0xBB967` | 15, 14, 15 | Jeweils vor dem originalen Flags-Lesezugriff nach Berechnung der effektiven Höhe in EDI. Tile aus R15D/R15D/EBP, Gebäudehöhe aus R12D/R12D/`[rsp+0x3C]`, Keep-Region aus EBP in Durchläufen 1/2. |
| `0xBB583`, `0xBB79C`, `0xBB97C` | 15, 15, 14 | Originale Argumente und Aufruf von `0x107160` laufen vor der Beobachtung. AL wird vor dem ursprünglichen TEST gelesen und wiederhergestellt. |
| `0xBB5D2`, `0xBB7E1` | 21, 21 | Originale Argumente einschließlich Stack-Argument und Aufruf von `0xE2610` laufen vor der Beobachtung. EAX wird vor dem ursprünglichen TEST gelesen und wiederhergestellt. |
| `0xB4D08`, `0xC92BD` | 16, 21 | Argumente für den Aufruf von `0xBB3D0` bei Gebäudebau und Zugangsprüfung. Der Ersatz ruft das ursprüngliche Ziel genau einmal mit denselben Argumenten auf und gibt dessen Ergebnis unverändert zurück. |
| `0x7C0A0` | 18 | Gesamter Terrain-Durchlauf `void(tileManager)`. Beobachtet den nativen Dirty-Bereich vor dem Aufruf und dieselben Slots nach der Rückkehr, einschließlich des BFQoL-Tail-Hooks in `0x7C8EE`. Überschreibt den Tail nicht. |
| `0x1F88B` | 14 | Tatsächlicher Pending-Dispatch über `[R15+RAX*8]` |
| `0x23A98` | 17 | Lokaler Pack-Dispatch über `[R12+RAX*8]` |
| `0x23B85` | 19 | Lokaler Immediate-Dispatch einschließlich Vorgängerstore und Opcode-Lesen; Ende `0x23B98` ist externes Sprungziel, deshalb niemals ab `0x23B94` 14 Byte überschreiben |
| `0x2400F` | 17 | Remote-Measure-Dispatch über `[R14+RAX*8]` |
| `0x24084` | 15 | Remote-Immediate-Dispatch; nachfolgender Cleanup-Call wird erhalten/relokiert |
| `0x1BFAD` | 18 | Forced-Run-Logger-Call, fünf ABI-Argumente inklusive Stackargument; Originalziel `0x1A4A50` (`RET 0`) wird genau einmal aufgerufen |

Für Chore 41 liest die Feldprobe in Phase 0 das Ziel-DWORD aus dem geplanten
Puffer beim Entpacken an Offset 0. Das folgende Byte enthält die
Rückerstattung beziehungsweise den Graben-Sentinel. Beide Felder landen
auch in Light im Ring. Der registrierte Mauerbeobachter erhält den Zielwert
vor dem ersten Weltzugriff des Handlers und nach Rückkehr desselben
Dispatchs. Die Zuordnung bleibt bei verschachtelten Dispatchs threadlokal.

Mit konfiguriertem `LightTrace` erfasst der Rückkehrpunkt des Schedulers
die ausgewählten Unit-Slots und den Zustand des Simulationszufalls.
`0x7530` schreibt das Simulationswort bei `0x856A6D0+2` und schaltet den
Tabellencursor bei `+0x9C48` weiter. Das separate Wort bei `+0` gilt nicht
als gemeinsamer Spielzustand. Die Dispatch-Probe liest vor und nach
Chore 25, 28, 41 und 106 dieselben zwei Werte und liest die dabei
tatsächlich entpackten Felder. Für die beobachteten Einheiten erfasst sie
Lebenspunkte, Befehl und Bewegungsfortschritt einschließlich des benutzten
Pfadpräfixes sowie PCL-ID aus `0x50EC690`, Logikflags und Höhe auf
aktueller, nächster und Zielkachel. Der Schlüssel enthält Tick, Slot und
Global-ID im Datensatz, sodass eine Neubelegung im Vergleich sichtbar wird.
Die Stichprobe läuft für höchstens 16 gewählte Slots ohne Vollscan.

Einstiegsdetours erzwingen das echte NativeX64-Absolute-Schema mit genau dokumentierter verdrängter Länge; unveränderte Livebytes, Trampolin/Hookentry und Patchform werden geprüft. Inline-Hooks verlangen genau die dokumentierte Spanne. Alle Hooks werden vor Missionsbeginn installiert und behalten Prozesslebensdauer. Moduswechsel verändern nur den logischen Zustand.

Das Fixture führt die sechs produktiven Inline-Generatoren mit echten verdrängten Instruktionen aus. Nur externe Callees und RIP-Daten werden durch eigene Testgrenzen ersetzt. Zusätzlich wird die ursprüngliche native Hashroutine ohne DLL-Initialisierung aus ihrem positionunabhängigen Code ausgeführt und gegen die verwaltete Nachbildung verglichen. Die vier vollständigen nativen Spielfunktionen sind dadurch nicht als Gesamtverhalten im Spiel abgenommen.

## Datenziele und Feldbasen

Alle Adressen sind relativ zum geladenen Modul; absolute Adressen in Pseudocode nicht direkt verwenden. Der Modulbereich muss mindestens bis zum exklusiven Ende `0x88E4F1C` reichen (Manager plus Feldcursor und dessen vier Byte).

- Chore-Manager `0x8574320`; Timer-/Kartentick `0x3665F58`; Handlertabelle `0x2C7A30` (Liveziele werden verwendet).
- Manager: Phase `+0x84CCC`, Pending-Slot `+0x84CC8`, unscheduled Puffer `+0x84CD8`, Feldoffset `+0x370BF8`. Pendingkapazität 500, Stride `0x500`, Payload `+0xB0C09+slot*0x500`, maximale normale Payload `0x4EC`, unscheduled Feldgrenze 180000.
- Pending-Record: Ziel-/Ausführungstick `+0xB0BF8`, Spieler `+0xB0BFC`, Opcode `+0xB0C00`, Befehlskennung `+0xB0C04`. Ausgeführter Spieler nach nativer Remap-Funktion über Manager `+0x36FA4C`; lokaler Prüfsummenslot `+0x36FA50`.
- `DLL_ReceiveChore` reicht die übergebenen inneren Bytes an `0x23E70` weiter; erst dort entsteht der äußere FIFO-Record aus Länge, Sender und Payload. Normale innere Opcodes 2..120 besitzen Opcode an Byte 0, uint24-Plantick an Byte 1..3 und int32-Befehlskennung an Byte 4..7. Die Eingangsbeobachtung liest nur diesen mitgelieferten Puffer. Sonder-/Kompressionspfade behalten Rohdaten und bekommen keine erfundene normale Befehlskennung. Dies ist Eingang am Export, keine Bestätigung einer erfolgreichen FIFO-Einreihung.
- Prüfsummen: Guards `+0xDA8`, `+0x279FA4`; Prüftick `+0x14D0E4+player*4`, Kategorien `+0x14D108+player*56`, Flags `+0x14D34C`, Unitchecksums `+0x14F0CC+(player*10000+unitId)*4`, Resync-State `+0xDAC`.
- `UnitChecksumTable` (Format-2-Ereignistyp 14) kopiert direkt nach dem bereits auditierten Builderaufruf die 9.999 little-endian `uint32` der lokalen Spielertabelle, beginnend bei Slot 1. Regulärer Prüfpunkt und Reparaturprüfpunkt behalten Phasen 10 und 13. Die Kopie verwendet denselben laufenden Guard, den gleichen geprüften Datenbereich und den vorhandenen Aufnahmering.
- `WorkerAssignment` (Typ 15, Phase 11) nutzt optional den vorhandenen Scheduler-Nachlauf. `GameUnitManager` bei RVA `0x67E8400` liefert die exklusive nächste Slot-ID. Die Absicht eines einzelnen Schreibzugriffs lässt sich aus der nachgelagerten Beobachtung allein nicht ableiten. Das 28-Byte-Layout ist `uint32` Global-ID, `uint32` Arbeitsstätten-Global-ID, dann zehn `uint16` für Typ, vorgemerkten Typ, Arbeitsstätten-Slot, KI-Zustand, Arbeitsmodus, Lebenszustand, aktuelle X/Y und Ziel-X/Y. Stufen 0, 1 und 2 stehen für Aufnahme, Änderung und Verlassen der Probe.
- `BuildingChecksumTable` (Typ 16) kopiert 3.999 `uint32` aus `manager+0x1A6F0C+(player*4000+slot)*4` in Phasen 10 und 13. Kategorieindex 1 steht für Gebäude, geprüft am nativen Maschinenpfad `0x221B0..0x22282`. `BuildingSnapshot` (27) deckt in beiden Phasen alle Slots in acht unabhängigen Blöcken ab. Anfang und Ende des Slotbereichs stehen im Frame-Header. Je Slot mit Status, Global-ID oder nativer Prüfsumme enthält der Block die Slotnummer und die in `BuildingSnapshots.cs` angegebenen Rohfelder aus `0x64CCC0C+slot*0x32C`. Alte Aufnahmen können stattdessen `BuildingState` (17) enthalten. Die Probe verändert keine nativen Maskierungsbytes.
- `DependencyLink` (28) liest nach dem Scheduler Übergänge in Ochsen- und Ingenieurverknüpfungen. Der Ingenieur-Prüfpfad `0x14AED0` vergleicht das Strukturziel +0x332 und die gespeicherte ID +0x9C mit der aktuellen Gebäudedatenzeile. Ochsen erhalten die Produktionsverknüpfung +0x334/+0x364 im Gebäudepfad `0xAD180`. `OxEntrance` (29) beobachtet den vorhandenen Zugangshook `0xBB3D0` für alle Ochsenstände, auch für Aufrufer außerhalb der Erzeugungsroutine. Der Datensatz enthält Zustand und Zugang vor und nach dem Aufruf sowie dessen Rückgabewert.
- `OxCandidate` (30) identifiziert jede tatsächlich geprüfte Kachel über Suchaufruf, Suchdurchlauf und Schritt. Aus den nativen Kandidatenregistern und dem Gebäudemanager-Scratch `+0x31B7D0/+0x31B7D4` folgen Kachel und Koordinaten. Datenanker sind Flags `0x48F71B0`, Höhe `0x4DDD350`, Struktur `0x4B6AA50`, Region `0x50EC690`, Vegetationsslot `0x4ACE010` und Vegetationstyp `0x332DE440+slot*0x9C+0x6A`. Die Effektivhöhe stammt direkt aus EDI nach dem originalen Offsetpfad `0xC07C0`. Bei einem passenden Gebäude ist die native Höhentoleranz in allen drei Durchläufen 16. Die ersten beiden Durchläufe können `0xE2610` und den Typ-Bypass `0x2E4FE0` nutzen. Der dritte verlangt eine von null verschiedene Kachelregion. Der Analyzer kontrolliert die aus den beobachteten Prüfwerten abgeleitete Entscheidung gegen den tatsächlichen Ausgang der gesamten Suche.
- Im deaktivierten Pfad lesen die neuen Inline-Stubs nur den eigenen Bedarfszähler und führen die verdrängten Instruktionen aus. Der aktive Pfad erhält die Integer-Register, die Flags und die Win64-Stackausrichtung. `Audit-Native.py` prüft die Innenkanten der gesamten Funktion und bestätigt, dass sie keine SIMD-Register verwendet. Die Maschinenfixture prüft die aktive und inaktive Ausführung, Argumentregister und den erhaltenen Rückgabewert.
- Der reguläre Prüfsummenpfad `0x22020` nimmt Logikflags, Rohhöhe, Strukturbelegung, Vegetationsbelegung und Kachel-PCL in Kartenkategorie 6 auf (Index ab null). Die Portalprüfsumme beginnt bei `0x60AF684` und umfasst 200 Records zu je `0x204` Bytes. Die in `0xE2610` verwendete obere Portal-Slotgrenze steht dagegen bei `0x60AD660`. Ein gleicher Checkpoint zeigt Übereinstimmung der Aggregate zu diesem Zeitpunkt. Er grenzt weder zwischenzeitliche Änderungen ein noch beweist er Gleichheit einzelner Suchkandidaten.
- `WorkerDecision` (18) und `WorkerEntrance` (19) verwenden Phase 11, Gebäude-Slot und Global-ID; Command und Planned enthalten Rolle und nullbasierten Arbeitsplatz. Stage zählt beobachtete Eingangssuchen. Die sechs little-endian int32 im Payload enthalten Rückgabe, Zugangsordinal, Ausdehnung, Suchcursor und die nach dem Original gespeicherten X/Y. Die drei letzten Werte stammen aus dem Gebäuderecord bei `+0xFC/+0xFE/+0x100`. `0x190B30` ruft den Zugang nach Wahl eines Bauern mit Arbeitsplatz+1 auf. Bei Erfolg folgt eine zweite Suche mit Ordinal 1, daher wird jede Rückgabe einzeln erfasst.
- Die verlängerte `WorkerEntrance`-Form verwendet dieselben Inline-Stellen wie die Ochsenprobe. EBP enthält dort in den regulären Durchläufen die tatsächliche Referenzregion, einschließlich der Ersetzung durch installierte Fixes-Hooks. Im Fallback gibt es keinen solchen EBP-Wert. Der Mitschnitt hält dafür die Kontexteinheit aus `0x9302C4` und ihre Positionsregion bei Suchbeginn fest. Reguläre `0xE2610`-Rückgaben werden direkt beobachtet. Das Ergebnis des gesamten Aufrufs bleibt auch im Fallback verfügbar. Die Erweiterung speichert pro Zugangssuche genau 60 zusätzliche Bytes. Kandidatenschritte werden im Speicher zu Zählern und einer Prüfsumme zusammengefasst. Das bisherige 24-Byte-Layout bleibt lesbar.
- `WorkerInputs` (20) rekonstruiert beim ersten Eintritt in die Zugangssuche den ersten passenden Slot anhand Vanillas Slotreihenfolge und der fünf Felder `+0x88/+0x8A/+0x92/+0x29C/+0x2BC`. Danach werden die erste native Entscheidung samt X/Y und der vom Original gelieferte Slot mit Rolle, Zustand und Arbeitsstättenidentität erfasst. Ein leerer Zugang belegt den abgelehnten Eintritt. Aus ihm lassen sich die einzelnen Terrain-, Höhen- und PCL-Absagen innerhalb der Suche nicht ableiten.
- `TerrainDelta` (21) und `TerrainCoverage` (22) lesen den Guard `tileManager+0x204E62C`, Dirty-Zeilen `0x60AD680/684`, den ersten Packed-Index `0x402FF28+row*12` und die sequentiellen Zählwerte `tileManager+0x6400+row*4`. Gültig sind 800 Zeilen und 320800 Slots. Die vorhandenen Terrain-Layer werden nur gelesen. Die Ansicht `+0x204E66C` ist Kontext. Die statische Überprüfung des gesamten Laufs und des Tail-Fixes steht im Vertrag von Bugfixes and QoL.
- `CommandBuildingDelta` (23) und `CommandCoverage` (24) gelten nur im tatsächlichen Chore-106-Ausführungszweig. Die Gebäudeprobe liest ausschließlich Alive/Typ, Besitzer, Global-ID, XY, Tile-ID, Zugang, Arbeiterzahlen, Gesundheit, verknüpften Steinstapel und Steine. Die Vegetationsprobe orientiert sich an den Stores von Apple Blight (`0xC2C30`): die zwei angrenzenden Dwords `0x32DE440 + slot*0x9C + 0xA4/+0xA8`. Die Beobachtung ist auf die 4000 im Extender belegten Records begrenzt. Slot 0 wird gelesen, da der native direkte Index auch null ergeben kann. Die zusammengehörigen Nutzdaten bleiben im `Field`-Ereignis. Andere Felder oder Mod-Zustände erfordern eigene Beobachtung.
- Wire-Recordbasis für Slot 0 `0x67E8A58`, Stride `0x490`; Pfadbasis für Slot 0 `0x7338278`, Stride 1000. Die native Prüfung erfasst IDs 1..9999. Die Extender-Sicht beginnt jeweils vier Byte nach dem Wire-Record; Global-ID raw `+0x98` entspricht `GameUnit.r_GlobalId +0x94`.
- Hashstart raw `+0x8C`, Länge `0x404`; maskierte acht Byte raw `+0x41C`; separate Pfaddaten 1000 Byte; zusätzliche uint32 raw `+0x3C`, `+0x40`, `+0x44`. Native Bytebehandlung ist signed, Wortbildung/Rotation modulo uint32. Die Diagnose schreibt kein Maskierungsbyte.
- Die nativen Handler für Chore 54, 56, 67 sind `0x15170`, `0x15710`, `0x16E40`. Sie werden nicht separat gepatcht. Beim eingehenden Unit-ID-Feld wird die ID aus dem bereits vorhandenen Wirepuffer gelesen, bevor Vanilla die global gespeicherte Ziel-ID oder die lokale Erhaltungsmarkierung ändert. Empfangsbytes des folgenden Records werden separat vor Anwendung kopiert; finaler Record/Pfad erst nach originalem Handlerabschluss.

## Hashbindung, Fallback und Updates

Code und Daten sind für diesen Prototyp bewusst gemeinsam hashgebunden. Es existiert noch keine unabhängige, doppelt belegte Ableitung sämtlicher Manager-/Recordfelder für unbekannte Images. Daher kein scheinbar versionsunabhängiger Pattern-Fallback, der trotz passender Funktion einen falschen Datenvertrag erlauben würde. Bei unbekanntem Native-Hash bleibt der Kern aus und meldet `DESYNC_CORE_UNAVAILABLE`. Bei Liveabweichung/Registrykonflikt ebenfalls fail-closed; bereits veröffentlichte Hooks bleiben verwurzelt und inaktiv. Kein Runtime-Unpatch.

Für ein Update die vollständige Kette RunTick → Simulation/Scheduler → Summenvergleich → Resync-Start → Kategorien-/Detailvergleich → blockweise Übertragung → Empfang/Erhaltungsregeln → Abschluss/Timeouts erneut prüfen. Normaler, lokaler unmittelbarer und entfernter unmittelbarer Dispatch müssen erhalten bleiben. Neue Strukturwerte nie allein aus einem Displacement übernehmen. Ein erfolgreicher Kompiliervorgang ersetzt diese Nachweise nicht.

Die statisch belegte Vier-Byte-Basisdifferenz präzisiert das ältere Aufgeben-Dossier: dessen strukturrelative Offsets sind kein Wire-Record-Offset. Historische Aufgeben-Traces bleiben unverändert; neue Pakete dokumentieren ihre Basis ausdrücklich. Aktuelle Slotzustände werden bei jeder Aufnahme neu gelesen.

## Präzisierungen aus dem Code-Review vom 30.10.2026

Der Chore-56-Handler `0x15710` setzt im Packzweig die globale Phase von 1 auf 0, bevor er `0x1F5F0` aufruft. Feldereignisse verwenden deshalb den am Dispatch-Einstieg gesicherten Kontext mit threadlokaler, verschachtelungssicherer Wiederherstellung. Die Übertragungsrichtung stammt zusätzlich direkt aus dem fünften Argument des Feldhelpers. Ein globaler Phasenwert mitten im Handler beweist keine Empfangsausführung.

Im Aufnahmeformat 2 bleibt der binäre Header 80 Byte groß. Diagnosephase 10 bezeichnet den regulären Prüfsummenaufruf mit Builderargument 0, Phase 13 den Resync-Aufruf mit Argument 1; das Argument steht zusätzlich in `Checksum.Stage`. Phase 11 bleibt die zusätzliche Deep-Probe, Phase 12 der Forced Run. `WorldUnit.Stage` 0/1 bezeichnet Record/Pfad. Bei `Field` ist `Stage` der Wire-Offset und `Global` die Übertragungsrichtung, 0=packen, 1=entpacken; dieses Feld ist bei diesem Ereignistyp keine Global-ID. Manifest und Frame deklarieren Format 2, damit alte mehrdeutige Aufnahmen nicht unter neuer Bedeutung interpretiert werden.

Reguläre und Resync-Aufnahmen desselben Ticks werden getrennt erfasst. Wiederholte identische Tick-/Phasen-/Objekt-Schlüssel bleiben ohne zusätzlichen gemeinsamen Checkpointvertrag mehrdeutig; die Offline-Auswertung überspringt deren Zustandsvergleich. Reparatur-Endpunkte sind operationslokale Belege und werden nicht allein aufgrund desselben Ticks als gemeinsame Weltaufnahmen verglichen.
