# Vanilla-Optimierung SHCDE

Ergebnisse zur Render- und Simulationsleistung von SHCDE. Stand des Abgleichs mit dem Quellcode und vorhandenen Testprotokollen ist der 06.12.2026. Die Messwerte stammen aus den jeweils genannten Spielständen, Versionen und Testläufen.

## Kurzfazit

- Beim Herauszoomen begrenzte in der gemessenen Szene der Unity-Main-Thread die FPS. Viele sichtbare Unity-Objekte und Wechsel zwischen TeamColour-Sheets erhöhten die Kosten pro Frame. Auf großen Karten begrenzten zudem Minimap-Aufbau und lange Gruppenbefehle den Simulationsdurchsatz.
- Die ursprünglichen V1/V5/V9/V7-Fassungen erreichten zusammen rund **+35 % FPS in der Pause und +38 % im laufenden Spiel**. V13 verbesserte später den Tick-Durchsatz auf der großen Testkarte. Die Zahlen gelten für die unten dokumentierten Messungen.
- [Bestätigte und umgesetzte Verbesserungen](#bestätigte-und-umgesetzte-verbesserungen) · [Getestet und verworfen](#getestet-und-verworfen) · [Offene TODOs](#offene-todos)

## Ergebnis auf einen Blick

Historische PerfFixTest-Messung mit Script Extender 2.14.3 in `test_dustyFPS2.sav`, maximal herausgezoomt (Zoom 0.25), 1920×1080.

| Stand | FPS pausiert | FPS laufend | Draw Calls | größter Ruckler (laufend) |
|---|---|---|---|---|
| Vanilla + Script Extender | 132 | 124.5 | ~1 805 | 85–173 ms |
| + V1, V5, V9 | 143 (+8 %) | 139 (+12 %) | ~1 805 | 18–32 ms |
| + V7 | **~179 (+35 %)** | **~172 (+38 %)** | **~840 (−54 %)** | < 25 ms |

Die Werte sind Mittel bzw. typische Werte aus mehreren automatisierten Läufen. Zwischen getrennten Läufen streuen die FPS durch Fremdlast auf dem PC deutlich (identische Läufe: 133–173 FPS). Belastbar sind deshalb nur Vergleiche im selben Lauf oder abwechselnde Wiederholungen.

## Bestätigte und umgesetzte Verbesserungen

| Maßnahme | Umsetzung und Nachweis |
|---|---|
| **V1 – Minimap-Bindung wiederverwenden** | BugfixesAndQoL überspringt das erneute Binden derselben Textur an Noesis. Die ursprüngliche Messung ergab −0,5 bis −1,4 ms pro Frame. Im Release-Lauf vom 13.11.2026 bestätigte das Log einen übersprungenen Aufruf. [Implementierung][v1-code] |
| **V5 – Merit-Daten und Achievement-Werte bei belegter Spielsperre** | BugfixesAndQoL liefert Merit-Snapshots je Sitzung und stellt Achievement-Schreibzugriffe bei Bedarf zurück. Die frühere Messung zeigte weniger sperrbedingte Bildhänger. Der Release-Lauf vom 13.11.2026 protokollierte die Installation der überarbeiteten Brücke und des Merit-Patches. [Merit-Code][v5-code], [Achievement-Code][achievement-code], [Regressionstests][merit-tests] |
| **V7 – Gemeinsame Texturseiten für Teamfarben** | BugfixesAndQoL bündelt 13 Sheets auf vier Seiten. Im ursprünglichen Vergleich sanken die Draw Calls um rund 54 %, die FPS stiegen um 23–25 %. Ein Sprite-Override wurde in der Testfassung geprüft. Der Release-Lauf vom 13.11.2026 bestätigte die Bündelung von 111.492 Sprites. Automatik startet ab 8 GB VRAM, explizites Einschalten ab 6 GB. [Implementierung][v7-code], [VRAM-Regeln][v7-policy] |
| **V9 – Interpolationsereignis des Script Extenders** | APIShared verwendet beim älteren Extender Ereignisargumente für geprüfte Empfänger wieder. Der Release-Lauf vom 13.11.2026 protokollierte die Installation der abgesicherten Fassung. Beim gepoolten Pfad von SE 2.15.0 schützt eine frische Kopie je zugestellter Benachrichtigung Empfänger, die das Argument behalten. Im isolierten .NET-Test kostete diese Kopie zusätzlich 32 Byte pro Aufruf. [Implementierung][v9-code], [Tests][v9-tests], [Versionsverhalten und Messung][v9-docs] |
| **V13 – Minimap seltener neu zeichnen** | BugfixesAndQoL zeichnet im Normalfall höchstens alle 100 ms neu. Kamera-, Größen- und Zoomänderungen lösen bei der nächsten Ausführung ein sofortiges Neuzeichnen aus. Die Release-Nachmessung ergab 143,4 und 144,0 Ticks/s ohne Frames über 50 ms. Das Log bestätigte auch, dass ein alter Puffer beim Upload übersprungen wurde. [Implementierung][v13-code], [Tests][v13-tests], [Vanilla-Audit][v13-audit] |
| **V14 – Exakte Abfrage der Gruppenmitglieder** | BugfixesAndQoL verarbeitet die Mitgliedsbits wortweise. Der Maschinentest verglich die Antworten mit dem Original. In den dokumentierten Läufen sanken typische Gruppenbefehl-Spitzen von 250–280 auf 200–235 ms. [Implementierung][v14-code], [Maschinentest][v14-tests] |
| **Einmaliger Durchlauf für die Gruppen-Zulassungsprüfung** | Pathfinding prüft die Gruppenmitglieder in einem Durchlauf, sofern die geprüften nativen Funktionen übereinstimmen und der Performance-Schalter aktiv ist. Diagnose-Builds vergleichen mit dem Original. [Implementierung][flood-code], [Vertrag][flood-contract] |
| **Ankermasken beim Laden aufbauen** | Pathfinding schließt den ersten Maskenaufbau in einem Tick während des Ladens ab. Damit entfällt im ersten Kartenlauf die Wartephase auf schrittweise aufgebaute Startmasken. [Implementierung][anchor-code] |
| **Assassinen-Gruppenfelder wiederverwenden** | Pathfinding berechnet gemeinsame Rückwärtsfelder, nutzt passende Felder bis zu 400 Ticks weiter und validiert jede veröffentlichte Route. Auf `test_stresstest5.sav` sank der Stillstand mit Gruppenfeldern von 59 auf 18,4 s pro 120 s. Der anschließende Lauf mit Wiederverwendung erreichte 81,9 Ticks/s und 349 ms maximale Tick-Lücke. [Implementierung][assassin-code], [Vertrag][assassin-contract], [Veröffentlichungstests][assassin-tests] |
| **Messautomatisierung nach PerfProbe übernommen** | PerfProbe lädt Spielstände, stellt Zoom und Tempo ein und erfasst Frame- und Tickstatistik. Die ursprünglichen PerfFixTest-Proben bleiben historisch dokumentiert. [Messautomatisierung][perffix-automation] |

Die Release-Läufe vom 13.11.2026 belegen die integrierten Fassungen im Gesamtpaket. Historische Einzelmessungen und isolierte Tests stehen bei der jeweiligen Maßnahme. Die Rohprotokolle der Release-Läufe liegen lokal unter `.work/a/perf-release/001/results` (`fixed-ref-1_LogOutput.log`, `fixed-ref-2_LogOutput.log`), der Bericht unter `.work/a/perf-release/001/Ergebnis.txt`.

## Warum DE beim Herauszoomen langsam ist

- **Aufbau:** Der alte HD-Code läuft nativ als Simulation weiter. Unity ist nur Darstellungsschicht. Pro Sim-Tick liefert die native DLL einen Änderungsstrom (Kacheln, Gebäude, Einheiten). Der Main-Thread bildet ihn auf Unity-Objekte ab:
  - eine Tilemap pro Bildschirmzeile (Boden und Gebäude);
  - ein `SpriteRenderer`-GameObject je Einheitenteil, bis zu 7 pro Einheit.
- **Engpass:** Bei ~1 800 Draw Calls liegen ~8–9 ms pro Frame im Main-Thread, überwiegend in Unitys eigener Arbeit: Sichtbarkeit, Sortierung, Bündelung, Zeichenbefehle. Die verwaltete Spiellogik kostet nur ~1 ms. Die GPU hat Reserven, die Simulation begrenzt die FPS nicht.
- **Draw-Call-Ursachen** (Zoom 0.25, ohne V7):

| Bruch zwischen sortierten Nachbarn | Anteil | Behebbar? |
|---|---|---|
| Einheit aus einem anderen TeamColour-Sheet (eigenes Material je Sheet) | 60 % | ja, durch V7 |
| Zeilen-Tilemap (eigener Renderer pro Zeile) | 30 % | nein, die Tiefensortierung hängt daran |
| andere Materialart (normal ↔ TeamColour ↔ Foliage, Cutoff-Stufe) | 9 % | nein, fachlich nötig |
| andere Textur bei gleichem Material | < 1 % | nicht lohnend |

- **Nach V7** kosten die Einheiten pro Objekt, nicht pro Eckpunkt oder Bilddetail (V10/V11). Mehr FPS gäbe es nur mit weniger Unity-Objekten, siehe V12.

## Technische Details zu V1, V5, V7 und V9

Diese vier Maßnahmen begannen als verwaltete clientseitige Eingriffe im Testmod PerfFixTest. Dort standen ihre Schalter unter `[Features]` (Namen in Klammern). Die produktiven Fassungen liegen in BugfixesAndQoL und APIShared.

### V1 – Minimap nicht bei jedem Tick neu binden (`RadarRebindSkip`)

- **Problem:** `MainViewModel.TestRadarMap` erzeugt bei jedem Sim-Tick (~40/s, auch pausiert) ein neues `Noesis.TextureSource` für dieselbe Minimap-Textur und bindet es neu. Das kostet 0.9–3.8 ms pro Aufruf und bis ~110 KB Allokation.
- **Lösung:** Der Aufruf wird übersprungen, solange dieselbe Texturinstanz gebunden ist. Die Minimap aktualisiert sich weiter, weil der Upload in dieselbe GPU-Textur schreibt. Eine neue Textur (Kartenwechsel, Rotation) wird normal gebunden.
- **Wirkung:** `ApplyRadarMap` sinkt von 100–180 auf ~5 ms pro Sekunde, die regelmäßigen 1–4-ms-Spitzen verschwinden.

### V5 – Merit-Daten nicht blockierend lesen (`MeritDataLockCache`)

- **Problem:** Hält ein langer Sim-Tick (siehe Sim-Spike) `EngineInterface.threadLock`, wartet der GUI-Check in `EngineInterface.GetMeritData` bis zum Ende des Ticks. Das Bild friert dabei 260–380 ms ein.
- **Lösung:** Ist der Lock belegt, bekommt der Aufrufer eine Kopie des höchstens 3 s alten letzten Ergebnisses; sonst läuft Vanilla. Die Werte (Rang und Bündnisstatus je Spieler) werden nur gelesen und ändern sich langsam.
- **Wirkung:** keine Main-Thread-Freezes mehr während langer Sim-Ticks.

**Überarbeitung in BugfixesAndQoL, in den Release-Läufen vom 13.11.2026 installiert:**
Ein erfolgreicher `TryEnter` wird bis zum Finalizer gehalten. Bei belegter
Sperre wird eine unabhängige Kopie des letzten Ergebnisses derselben Sitzung
geliefert, auch jenseits von drei Sekunden. Drei Sekunden sind eine
diagnostizierte Altersgrenze; nur der Erstbezug ohne Snapshot bleibt synchron.
Bedarf wird im bestehenden `run`-Sperrbereich nach erfolgreicher nativer
Verarbeitung vor der Pufferveröffentlichung bedient; weitere benötigte
Aktualisierungen sind auf einen Versuch je Sekunde begrenzt. Laden,
Missionsende und Deaktivierung invalidieren die Sitzungszuordnung.

Der ebenfalls blockierende Main-Thread-Schreiber `SetAchData` verwendet bei
belegter Sperre ein vollständiges, sitzungsgebundenes Food/Wood/Weapons-Tupel.
Neuere Tupel ersetzen ältere. Übertragung erfolgt bei freier Sperre oder im
nächsten tatsächlich betretenen `run` vor `DLL_RunTick`; vor nativem Speichern
wird zwingend übertragen. Fremde Threads und Aufrufe außerhalb einer Sitzung
bleiben synchron. Integerargumente und native Konvertierung bleiben erhalten.
Beide Änderungen folgen BFQoLs bestehender Client-Option für Vanilla-
Performanceoptimierungen; keine neue öffentliche API oder native Hookstelle.
Die Managed-IL-Anker werden vor Aktivierung geprüft.

### V9 – Interpolationsereignis des Script Extenders (`InterpolateEventReuse`)

- **Problem:** Der Extender (2.14.3) erzeugt vor `GameMap.interpChimp` für jede Einheit und jeden Frame ein neues `UnitUnityVisualInterpolateEventArgs`. Das sind ~450 000 Objekte bzw. 10–14 MB pro Sekunde, die größte Allokationsquelle im Spiel.
- **Lösung:** APIShared verwendet für nachweislich rein lesende Empfänger ein internes Objekt wieder. Unmittelbar vor dem ersten unbekannten oder speichernden Empfänger wird für diese Auslieferung ein frisches Objekt erzeugt; alle folgenden Empfänger erhalten dasselbe frische Objekt. Verschachtelte Hook-Aufrufe und andere Threads allokieren wie bisher. Unbekannte Codeverträge verhindern die Aktivierung.
- **Bisher gemessene Wirkung:** Allokation in `lerpChimps` sank mit der früheren Implementierung auf ~1–3 MB/s, mit weniger GC-Spitzen. Die Zahlen sind historische Messungen, keine Messung der überarbeiteten Absicherung.
- **Absicherung für den älteren Extender-Pfad:** APIShared prüft den Empfänger direkt bei der Auslieferung in einer privaten Kopie der geprüften R3-Schleife. `finally` gibt das Argument am Ende der Benachrichtigung frei. Die Installation dieser Fassung ist im Release-Lauf vom 13.11.2026 protokolliert.
- **SE 2.15.0:** Der Extender verwendet intern bereits einen Pool. APIShared kopiert für aktive Abonnenten je zugestellter Benachrichtigung einmal, damit Empfänger das Argument behalten können. Der isolierte Test vom 02.12.2026 maß dafür 32 zusätzliche Byte pro Aufruf. Die historischen FPS- und Allokationsgewinne oben beziehen sich auf die frühere Fassung. [Versionsverhalten und Messung][v9-docs]

### V7 – TeamColour-Sheets auf gemeinsame Seiten (`SheetMerge`)

- **Problem:** 60 % der Draw Calls entstehen, weil benachbarte Einheiten aus verschiedenen der 13 TeamColour-Sheets stammen. Jedes Sheet hat seine Teamfarben-Maske im Material, also ein eigenes Material.
- **Lösung:**
  - Einmal direkt nach dem Laden der Sprites im Hauptmenü werden die 13 Sheets und ihre Masken per GPU-Kopie auf vier passend zugeschnittene Direct3D-11-Texturseiten gelegt. Die Speicherprüfung verwendet den freien Windows-Commit, den verfügbaren RAM und das aktuelle DXGI-Budget des Spieladapters.
  - Je Seite gibt es 7 Materialien (Cutoff-Stufen).
  - Alle Sprites werden mit gleichem Rechteck, Pivot und **Original-Polygon** neu erzeugt (`SpriteDataAccessExtensions`; `Sprite.OverrideGeometry` wird zur Laufzeit abgelehnt).
  - Sprites und Materialien werden in `spriteLoader` und an vorhandenen Renderern immer gemeinsam ersetzt.
  - GM-Dateien, die ein Asset-Mod verändert hat, bleiben unverändert.
- **Bild:**
  - Off-screen-Vergleich von 5 460 Sprite-/Cutoff-Kombinationen: 99,3 % der Pixel identisch, der Rest weicht um 1–2 Farbstufen ab.
  - Im Spielbild gibt es vorher/nachher im selben Lauf keine sichtbaren Abweichungen.
  - Die Zeichenreihenfolge ist durch die `sortingOrder`-Blöcke je Kartenzeile festgelegt (siehe Anhang); Gebäude und Einheiten können nicht gleichrangig sein, V7 ändert ihre Reihenfolge nicht.
- **Wirkung:** Draw Calls ~1 805 → ~840, FPS pausiert 145 → 178–180, laufend ~139 → ~172 (+23–25 %).
- **Kosten:** Im Starttest vom 14.12.2026 belegten die vier Seiten 1.280 MiB zusätzlich (2.440 → 3.720 MiB). Das vierte Sheet passt jetzt auf 8192². Der frühere Aufbau mit vier Seiten à 16384² belegte 1.664 MiB zusätzlich. Die Original-Sheets bleiben für die Tilemaps geladen (siehe Verworfen).
- **Asset-Mods:** getestet mit einem Sprite-Override (Extender-Beispielmod): Die betroffene GM-Datei wird übersprungen, das Bild bleibt korrekt, +21 % FPS. Atlas-Overrides laufen über dieselbe Überspring-Logik, sind aber nicht im Spiel getestet.
- **Robustheit:** Bei fehlender Unterstützung, zu wenig Speicherreserve oder einem Fehler vor der Veröffentlichung verwendet das Spiel seine Originalsprites. Der Logeintrag `SPRITE_SHEET_MERGE_BUDGET` enthält die gemessenen Budgets und den geschätzten Restbedarf.

## Getestet und verworfen

| Ansatz | Ergebnis | Grund |
|---|---|---|
| Zoom, FPS-Limit oder VSync ändern | – | Nutzervorgabe: keine akzeptierte Lösung |
| **V10 LOD** bei weitem Zoom | Detailarten einzeln ausgeblendet: Reiter/Zweitteil 180, Gebäudeanimationen 180, Mauer-Füllstücke 184, Fliegendes/Orgs 174–178 FPS; Kontrolle 169–179 | kein Gewinn über das Rauschen. Nur das Ausblenden aller Einheitenkörper bringt viel (+31 %), das wäre aber kein LOD mehr. Schatten sind Teil der Einheiten-Sprites. |
| **V11** Sprite-Polygone durch Rechtecke ersetzen | Eckpunkte 182 900 → 167 700, FPS +2–5 % als Obergrenze (mit Bildfehlern) | Die meisten Eckpunkte stammen von den Tilemaps; Einheiten kosten pro Objekt, nicht pro Eckpunkt |
| Graphics Jobs unter D3D11 (`gfx-enable-gfx-jobs=1`) | pausiert 137–153 statt 133–173, laufend 126–136 statt 136–162 | kein Gewinn, laufend eher langsamer |
| **D3D12** (`-force-d3d12`) + native Graphics Jobs | pausiert 208–276 FPS (+30–60 %), laufend 113–208 (stark schwankend) | Die Noesis-Oberfläche (Leiste, Schreiber, Rahmen) wird nicht gezeichnet. Das HUD kostet unter D3D11 nichts messbar, der Gewinn ist also echt. Die Ursache liegt im geschlossenen nativen D3D12-Pfad von `Noesis.dll`: Umstellen der Bildquellen auf den funktionierenden `TextureSource`-Weg hilft nicht; Format und Mip-Anzahl sind nicht die Ursache. Per Mod nicht vertretbar reparierbar. |
| D3D12 ohne Graphics Jobs | pausiert 116, laufend 88 | langsamer, HUD fehlt ebenfalls |
| Vulkan (`-force-vulkan`) | startet nicht | nicht im Spiel-Build enthalten |
| V7: Original-Sheets nach dem Zusammenlegen freigeben | spart ~1,1 GB, zerstört aber Mauern und Türme | Zeilen-Tilemaps halten Original-Sprites dieser Sheets; Unity lädt freigegebene Texturen dafür nicht nach |
| Nativen **Sim-Spike** beheben | einzelne Ticks ~450–490 ms | Ursache: Ein KI-Gruppenbefehl berechnet im selben Tick für jede Einheit eine Route (A*-Suche mit Budget bis 400 000). Verteilen oder Kürzen ändert die Simulation (MP-Synchronität, KI-Verhalten); ein schnellerer Pfadfinder bräuchte einen nativen Hook, den APIShared bereits belegt. Das Bild läuft dabei weiter; den Freeze behebt V5. |
| V2 `lerpChimps` entschlacken | ~0.2 ms Restsockel nach V9 | Vanilla-Anteil steckt in `interpChimp`, das der Extender detourt (überlappender Hook) |
| V3 `GetComponent` cachen | ~0.04 ms pro Frame | Transpiler über 23 Stellen lohnt nicht |
| V4 Maus-/Tile-Berechnung cachen | ≤ 0.15 ms pro Frame | Risiko veralteter Hover-Anzeigen |
| V8 statische Sprites zu Zeilen-Meshes | nur 0–8 % der Sprites sind über 5 s unverändert | Statisches liegt schon in den Tilemaps |
| Zeilen-Tilemaps zusammenlegen | – | Tiefensortierung zwischen Kacheln und Einheiten hängt daran |
| Minimap-Upload überspringen, Plain-Atlas, dichteres Packen, Renderer spaltenweise abschalten | jeweils < 1 % bzw. nicht möglich | kein Nutzen bzw. Sheets voll |
| Inkrementellen GC aktivieren | – | bereits aktiv |
| Native Sim-/Renderschleife umschreiben | – | zu riskant, begrenzt die FPS nicht |
| Vanilla-Einzelsuche für Assassinen pauschal überspringen | im Versuch 0,9–1,4 s statt 3,7–4,3 s je Welle | Die Rekonstruktion liefert einen von der Veröffentlichung verwendeten Wert. Das pauschale Überspringen änderte den Vertrag. Der produktive Gruppenpfad hat eigene Validierung und Veröffentlichung. [Gruppenfeldvertrag][assassin-contract] |
| Kompaktere Knotendaten im nativen Assassinen-Kern | 18.000 Zufallssuchen exakt, Laufzeiten 3.068 und 3.183 ms | kein Geschwindigkeitsgewinn |
| Assassinen-Gruppenroute mit unterer Kostenschranke prüfen | 46 % abgelehnt | Schranke bei größeren Formationen zu lose |
| Exakte Landmarken-A* als Standard für Assassinen-Gruppen | kostenoptimal, rund 0,5 ms je Mitglied | zu teuer für den Normalfall |
| Native Feinddistanzsuche mit exakten Divisionsabkürzungen (G1/G2) | Offline-Vergleich rund 7–29 % langsamer | tatsächlicher Hook und Dispatch machten die Rechenersparnis zunichte. [Offline-Untersuchung][offline-pathfinding] |

## Simulationsdurchsatz auf großen Karten (23.10.2026)

Messung `test_stresstest4.sav` (8 KI, größte Karte, Speed 300, Zoom 0.5, nur SE + PerfProbe): **88–97 Ticks/s**, Sim-Thread ~10,4–11,2 ms pro Tick. Die Simulation erreicht damit auf dieser Karte schon in Vanilla nur ~90–95 Ticks/s; Spielgeschwindigkeiten über ~90 bringen dort auch ohne Mods kaum etwas.

| angeforderte Speed | nur SE | SE + APIShared + BFQoL |
|---|---|---|
| 90 | 89,1 | 87,6 |
| 150 | 93,1 | 86,0 |
| 300 | 92,4–97,2 | 84,6–90,7 |

Die kurzen FPS-Einbrüche (nur SE: ~80–99 Frames > 50 ms pro Minute) entstehen, wenn lange Sim-Ticks (KI-Gruppenwegsuche, 150–200 ms) den Main-Thread über `EngineInterface.threadLock` blockieren; mit BFQoLs Vanilla-Performance-Optionen (V1/V5) sind es 0, ohne sie 73.

| Anteil Sim-Thread | Funktion | Befund |
|---|---|---|
| ~41 % | `0xF5A40` | **Minimap-Aufbau** (Blattfunktion ohne Aufrufe), bei jedem `DLL_RunTick` (`0x86B9B`), auch pausiert. Er zeichnet das Minimap-Bild um die Kamera neu (Argumente `radarMap`, Bildschirmmitte, `radarMapWidth/Height`, `radarZoom`). Die Kosten hängen von der Größe der Minimap bzw. Karte ab, nicht vom Zoom der Hauptansicht. |
| ~17 % | `0x41D60` | Sichtkachel-Renderer (siehe BFQoL A2). |
| ~8 % | `0x18C160`, `0x19CBE0`, `0x182B00` | Einheitenlogik, nicht weiter untersucht. |

**`0xF5A40` – Minimap-Aufbau (Audit 23.10.2026, statisch und Disassembly, Native `FBCB9319…`):**

- **Arbeit pro Tick:**
  - Er läuft über das 800-Zeilen-Kachelraster (Rotationsvarianten über `0x1860AD40C`).
  - Pro Minimap-Pixel liest er verstreut Kachelindex, Einheit auf der Kachel (`0x184C559B0` → Einheitenrecord mit Diplomatie-Tabelle `0x1837EDF3C` für die Farbe), Kachel-Flags (`0x1848F71B0`, `0x184A312B0`, `0x18485A770`, `0x184DDD350`, `0x184EC82B0`, `0x184F64CF0`) und Farbtabellen.
  - Bei einer Minimap-Textur von 496×496 sind das rund 250 000 Pixel pro Tick mit Cache-Fehlzugriffen in mehreren MB großen Tabellen.
  - Bei ~95 Ticks/s ergibt das plausibel die gemessenen ~4 ms pro Tick.
- **Gegenprobe ohne Sampler:**
  - In der Pause kostet ein `EngineInterface.run` weiterhin 5,1–6,5 ms, im laufenden Spiel 6,6–6,9 ms (Läufe G0d/H11a, 40 Ticks/s).
  - Die eigentliche Simulation macht also nur ~1 ms pro Tick aus. Der Rest sind Darstellungsdurchläufe, die auch pausiert laufen, vor allem `0xF5A40` und `0x41D60`.
- **Schreibziele (vollständig, 27 Speicherschreibbefehle außerhalb des Stacks):**
  - 26 × in das `radarMap`-Argument (`r12`): Minimap-Pixel als ARGB und der weiße Kamerarahmen (`0xFFFFFFFF`). Leser ist nur der verwaltete `MemoryBuffers.MemBuffer.radarMap` → `GameMap.processTestMap` → `ApplyRadarMap` (Textur-Upload).
  - 1 × (`0x1800F64B7`) in die Klicktabelle `*(0x183496220+0x70)`, Minimap-Pixel → Kachelindex (`0x271000` Bytes, angelegt von `0xF6F80` bei `ResizeRadarMapBuffer`, 1030). Einziger Leser: `0xF6F20` bei `RadarClicked` (1028). Er setzt nur die Kamera (`0x50220` auf das Ansichtsobjekt `0x183A11DC0`).
  - Weder `retData` noch globale Variablen werden beschrieben. Alle Schreibbefehle laufen über `r12` (`radarMap`) bzw. den Tabellenzeiger aus `+0x70`.
- **Einordnung: reine Darstellung.**
  - Kein Simulationszustand und keine MP-relevanten Daten. Die Funktion ist deterministisch über den jeweiligen Tickzustand, aber niemand in der Simulation liest ihre Ausgabe.
  - Eine *exakte* Wiederverwendung ist nicht möglich: Die Minimap zeigt Einheitenbewegungen jedes Ticks.
  - Ein **verlustbehaftetes Drosseln** wäre technisch zulässig und rein clientseitig. Gemeint ist, `0xF5A40` nur jeden n-ten Tick auszuführen. Folgen:
    - Die Minimap hinkt bis zu n-1 Ticks hinterher.
    - Die Klicktabelle folgt der Kamera ebenso verzögert.
    - Der Main-Thread darf Puffer ohne frisches Minimap-Bild nicht hochladen, sonst wechseln alte Pufferinhalte ab.
  - Erwarteter Gewinn bei n = 4: bis ~1,4-facher maximaler Tick-Durchsatz.
  - **Umgesetzt als V13 in BugfixesAndQoL.** Host-Einstellung „Minikarte seltener neu zeichnen“, Standard an, Intervall 100 ms. Der Detour verwendet die verstrichene Zeit. Änderungen an Kamera, Größe oder Zoom und eine Tick-Pause über 1 s lösen beim nächsten Aufruf eine Aktualisierung aus. Für übersprungene Puffer bleibt `GameMap.lastRadarMap` beim vorherigen Bild. Vorab im inzwischen entfernten Testmod `RadarThrottleTest` erprobt. [Implementierung][v13-code]
  - **Nachmessung V13** (BugfixesAndQoL normaler Build, alle Mods, gleiche Bedingungen, Läufe `V13A`/`V13B`): 143,4 / 144,0 Ticks/s, 0 Frames > 50 ms.
  - **Messung** (`test_stresstest4.sav`, Speed 215, Zoom 0.5, gepinnt, alle Mods, je 2 Läufe abwechselnd): ohne Testmod 89,6 / 82,0 Ticks/s; `IntervalMs=50` 161,6 / 127,3; `IntervalMs=500` 147,1 / 148,8. Gezeichnet wurde ~18,5- bzw. ~2-mal pro Sekunde. FPS und Frames > 50 ms unverändert gut (0). 50 und 500 ms liegen innerhalb der Streuung; der Gewinn ist mit +55–80 % deutlich größer als die statische Schätzung (+30–50 %), vermutlich weil auch die Cache-Verdrängung der folgenden Phasen entfällt.
- Fremder Code, der zwischen den nativen Phasen viel Speicher berührt, verlangsamt `0xF5A40` messbar über Cache-Verdrängung (BFQoL-Torhausabfrage vorher: +0,3–0,5 ms pro Tick).
- Details: Baseline `knowledge/RADAR_PASS_F5A40.md`.

**Gesamtes Modpack gegen nur SE (23.10.2026, 22:38–22:48, Läufe `C1SE`…`C3ALLP` unter `.work/a/bfqol-perf/001/results`):** `test_stresstest4.sav`, Speed 215, Zoom 0.5, gepinnt (`-AffinityMask 0xFFFF`), 60 s Laufphase, abwechselnd. „Alle“ = alle 14 installierten Plugins inklusive Fixes 1.29.0, BFQoL normaler Build.

| Variante | Ticks/s | FPS Lauf | Frames > 50 ms | Tick-Lücken > 100 ms | Menü bereit |
|---|---|---|---|---|---|
| nur SE (`C1SE`, `C2SE`) | 97,0 / 95,6 | 168 / 154 | 97 / 101 | 1 / 1 | 12,3–12,7 s |
| alle (`C1ALL`, `C2ALL`) | 88,9 / 89,7 | 229 / 221 | 0 / 0 | 1 / 2 | 19,6–19,7 s |

- Das Modpack kostet ~7,6 % Tick-Durchsatz, beseitigt aber die Frame-Hänger (BFQoL V1/V5). Speed 215 ist in beiden Varianten unerreichbar.
- Sampler-Zuordnung (`C3ALLP`, inner): Vanilla 92 % (`run`-Hülle 80,4 % + ohne Mod-Frame 11,6 %), BFQoL-Builder-Hülle 2,35 % (Vanilla-Zeit). Mod-Code zusammen ~5,7 %, kein einzelner Posten über 0,45 %: BFQoL- und ExtraFeatures-Torhausabfrage je ~0,4 %, `APIShared.UnitAccess.TryGetById` 0,36 %, Fixes-Belagerungs-KI 0,24 %, BFQoL `TribePlayerSnapshot.Matches` (Tribe-Freshness pro Tick) 0,21 %.
- ExtraFeatures prüft bei der Torhausabfrage seit 23.10.2026 zuerst die Vanilla-Reichweite (`Shared.GatehouseQueryUnitIdPolicy.IsWithinVanillaCloseRange`, gemeinsam mit BFQoL) und erst danach den Pfadverbindungs-Scan über alle Einträge: ExtraFeatures-Anteil 1,06 % → ~0,67 % (Nutzertest mit DEVDIAG gegen `C3ALLP`, daher nur Richtwert).
- In diesem Lauf entfielen bei langen Sim-Ticks (100–200 ms) 15–25 % der Assassinen-Wegsuche `0xD9C40` auf die APIShared-Richtungsfilter-Stubs. Alle beobachteten Builder-Aufrufe hatten einen aktiven Filterkontext (DEVDIAG `gate.search.scoped` = `uc.builder`, 219/s). Die damalige Schätzung für eine billigere Slot-Auflösung lag bei rund 0,2 % der Simulationszeit. Im November erhielten zwei der Filteradapter günstigere Registervergleiche. Der isolierte Effekt dieser Änderung wurde dabei nicht gemessen. [Aktueller Filtercode][direction-filter]
- Der damals größte Hebel für den Tick-Durchsatz, der Minimap-Aufbau `0xF5A40`, wurde danach mit V13 umgesetzt und erneut gemessen.

## Gruppenbefehle großer Armeen (02.–03.11.2026)

- **Befund** (`test_stresstest5.sav`, 9.988 Einheiten, KI-Gruppen bis ~600 Mitglieder, Läufe `ai-lag-*` unter `Testmods/MoatMove/.local/runs`): Vanilla allein (nur SE) hat 24 Simulationsschritte über 100 ms bis 1,75 s. Neben den Assassinen-Suchen `0xD9C40` und Bodensuchen belegt dort Vanillas Mitgliederabfrage `0x119F90` bis zu 71 % eines Schritts: Sie sucht bei jedem Aufruf die Mitgliedsbits von vorn, und `0x11B520` geht je Befehl etwa sechsmal alle Mitglieder darüber durch.
- **MoatMove-Ankermasken auf diesem Save** (Momentaufnahme 02.11.2026, MoatMove-Ankermodus als DEVDIAG-Build, BugfixesAndQoL, PerfProbe-Sampler mit `SimOutsideRun`, 52 s nach dem Laden): Alle 200 Spielticks dauerte ein Simulationsschritt lang (KI-Gruppenbefehle bis 593 Mitglieder).
  - Solange die Ankermasken entstanden (4.096 Knoten je Tick, ~28 s für 8 Spieler), fiel jeder Gruppenbefehl auf eine Vanilla-Suche je Mitglied zurück: 3.651, 2.746 und 2.943 ms (`maskPendingMoves` 33, 11, 42). Etwa 62 % Eigenzeit lagen in `0xDA5EF`/`0xDAB1D` unter BugfixesAndQoLs Hülle um `0xF4930`, etwa 25 % in BugfixesAndQoLs `edgeHooks[index]`-Stubs bei `0xDA783`/`0xDACB2` (zugeordnet über Stubadresse und -größe aus dem SE-Log).
  - Mit fertigen Masken ~240–290 ms je 200 Ticks, überwiegend MoatMoves eigene Ankerarbeit (`mma_query`, `LiveEdge`, `TryAuditFallbackPathCore`, BugfixesAndQoL `TryGetTraversalEdge`, `HashSet<int>.Contains`, `0x119F90`). DEVDIAG und der 1-kHz-Sampler blähen das auf.
  - Der erste Maskenaufbau wurde in MoatMove in die Ladephase vorgezogen. Der aktuelle Pathfinding-Code übernimmt dieses Verhalten für Kartenstart und Save-Laden. [Implementierung][anchor-code]
- **V14 – exakte Mitgliederabfrage (umgesetzt in BugfixesAndQoL, `src/VanillaPerformance/TribeMemberLookup*.cs`):** Inline-Hook am Einstieg von `0x119F90`; überspringt gesetzte Bits wortweise (64 Bit) statt Bit für Bit, gleiche Antworten (Maschinentest gegen eine Kopie des Originalcodes). Hängt am Schalter der Vanilla-Optimierungen, kein Mehrspielerabgleich nötig. Gemessen mit allen Mods: Gruppenbefehl-Spitzen 250–280 → 200–235 ms (`ai-lag-base-1` → `ai-lag-fix-1`).
- **Assassinen-Armeen:** Eine KI-Gruppe mit 1.148 Assassinen über die Kartenhälfte kostet in Vanilla eine frische Breitensuche `0xD9C40` je Mitglied (~2,4 ms je Mitglied). Diese Suche zu überspringen, wenn BugfixesAndQoL die gewichtete Route bereitstellt, ist **nicht** verhaltensgleich: `0xE1640` berechnet aus Vanillas Route `+0x94`, und davon hängt ab, ob die gewichtete Route veröffentlicht wird (Native-Baseline `SIM_TICK_SPIKE_PATHING.md`). Daher nicht umgesetzt (geprüft 02.11.2026; der Versuch verkürzte eine Welle auf 0,9–1,4 s statt 3,7–4,3 s). Ebenso nicht umgesetzt: MoatMove ohne Bodenabfrage für Assassinen-Bauten über Regionen hinweg, weil deren Unerreichbarkeit nur gemessen, nicht bewiesen war.
- **Rest der Assassinen-Wellen** (Momentaufnahme 02.11.2026, BugfixesAndQoL-DevDiag-Lauf `ai-share-dd-1`, Zähler `bfqol.assassin.share.*`): Jede Anfrage einer Welle hat ein eigenes Ziel, und kein Paar aus Start und Ziel wiederholt sich. 92 % der Ziele liegen im selben 8×8-Feld, 78 % der Starts wiederholen sich. Jede gewichtete Suche expandiert im Mittel ~41.000 Knoten; das ergibt in Release ~1 ms je Mitglied.
  - Ein Ergebnisspeicher bringt also nichts. Ein gemeinsames Distanzfeld je Befehl liefert zwar gleich teure, bei gleich langen Wegen aber nicht dieselben Routen. Die Route ergibt sich aus der Expansionsreihenfolge der Bucket-A\* zu genau diesem Ziel; das wäre eine Verhaltensänderung und braucht die Entscheidung des Nutzers.
  - Kompaktere Knotendaten im nativen Kern (ein 16-Byte-Datensatz statt sechs Arrays) waren exakt (18.000 Zufallssuchen ohne Abweichung), aber nicht schneller (3.068 gegen 3.183 ms) und wurden verworfen.
- **Ursache der Mod-Lags auf diesem Save** (Momentaufnahme 03.11.2026, Plugin-Eingrenzung je 60–90 s, PerfProbe-Zähler `assassinSearches` = Pfadmanager `+0xBC`):
  - Nur SE: 1.023 Assassinen-Suchen, ein Stillstand von 2,4 s. SE + Fixes + BugfixesAndQoL + MoatMove: 4.450 Suchen in 60 s; alle Mods: 7.156 Suchen in 90 s. Mit dem Fixes-Mod allein gibt die KI alle ~5 s große Bodenbefehle (2,1–3,0 s Stillstand, 96 % in `0xDA5EF`); mit BugfixesAndQoL ähnlich (2,5–3,5 s).
  - Mit MoatMove werden diese Bodenbefehle billig; die Partie erreicht dann die Belagerungsphase, in der die KI ihre ~1.100 Assassinen alle ~6–8 s neu befiehlt (`move/NoChange`). Pro Mitglied lief Vanillas `0xD9C40` (findet das Ziel, ~208.000 Felder, ~2,4 ms) plus BugfixesAndQoLs Suche: 4–5,5 s je Welle, 59–64 s Stillstand in 120 s.
  - Nebenbefund: Der Rahmen der Einzelveröffentlichung prüfte `+0x94` schon während der Suche, also mit dem Wert der vorigen Rekonstruktion; dadurch blieben ~78 % der Assassinen ohne gewichtete Route.
- **Gruppenfelder für Assassinen-Gruppenbefehle** (ursprünglich BugfixesAndQoL, 03.11.2026, heute Pathfinding): ein natives Rückwärtsfeld je Bewegungsbefehl, je Mitglied Abstieg plus A\* zum eigenen Platz und direkte Veröffentlichung der validierten Route. Im Spiel gegen die exakte Route desselben Mitglieds: 41 % gleich, 13 % ≤ 1 %, 30 % ≤ 5 %, 16 % ≤ 10 %, keine über 10 % (`grp-dd-5`). Release `grp-rel-1` (120 s): Stillstand 59 → 18,4 s, längste Tick-Lücke 4,2 → 0,45 s, 46 → 74,5 Ticks/s. [Implementierung][assassin-code], [Vertrag][assassin-contract]
  - Wiederholte KI-Befehle: `0x11B520` plant ein Mitglied nur neu, wenn sich sein Formationsplatz oder sein Wegzustand geändert hat (`d34/d36 != b20/b22` oder `b4e != 2`); gleiche Anfragen im selben Tick machten nur 2,4 % aus. Folgebefehle an dasselbe Ziel verwenden ihr Feld bis zu 400 Ticks weiter (umgesetzt 03.11.2026; ~1/3 der Befehle), ebenso Einzelanfragen nach Kämpfen an einen so beantworteten Platz (auf `test_stresstest5` traten keine auf). Release `reuse-rel-1`: 74,5 → 81,9 Ticks/s, längste Tick-Lücke 447 → 349 ms.
  - Eine Gruppenroute wird einmal vollständig validiert, beim Bereitstellen (umgesetzt 03.11.2026); die Veröffentlichung folgt direkt ohne Spielcode dazwischen und prüft nur die Einheitenidentität. Die Validierung machte ~9 % einer Welle aus.
  - Verworfen: eine Qualitätsschranke `dist[start] − dist[slot]` (zu lose bei Formationen bis 32 Felder um das Ziel, lehnte 46 % ab) und die exakte Landmarken-A\* als Normalfall (kostenoptimal, aber ~0,5 ms je Mitglied; nach der Qualitätsmessung entfernt, die Tests vergleichen mit der exakten Einzelsuche).

## Offene TODOs

### Weitere Optimierungen und Messungen

- [ ] **V12 – eigener Einheiten-Renderer.** Einen Prototyp für eine Einheitenart gegen die aktive V7-Fassung messen. Die Idee ist ein Mesh je sichtbarer Kartenzeile für bislang rund 3.000 einzelne `SpriteRenderer`, mit V7-Seitenmaterial und parallel erzeugter Geometrie. Der Gewinn von 20–30 % ist eine Schätzung aus dem Versuch, alle Einheitenkörper auszublenden (+31 %). Für den Prototyp sind Tiefensortierung, Animation, Auswahl und Mausabfrage sowie Mod-Anbindungen an die Renderer zu prüfen.
- [ ] **Restkosten großer Gruppenbefehle messen.** Aktuellen Release-Stand auf `test_stresstest5.sav` profilieren. Die frühere Frage nach Kosten je 200 Ticks und dem Anteil der Kanten-Hooks ohne Ankermodus stammt aus einem MoatMove-Diagnoselauf. Für Pathfinding zusätzlich unabhängige Assassinen-Einzelsuchen außerhalb der Gruppenfelder und die Häufung großer Felder im selben Tick erfassen. Offline-Vergleiche des Produktionskerns und synthetische Gruppenlast wurden bereits durchgeführt. [Pathfinding-TODO][pathfinding-todo], [Offline-Untersuchung][offline-pathfinding]
- [ ] **Ladephase profilieren.** Die historischen Messpunkte erneut zuordnen und auf vermeidbare Arbeit prüfen. Gemessen wurden rund 300 ms in `EngineInterface.LoadSaveFile`, 800 ms in `NoesisView.OnGUI` nach dem Laden und 2,4 s in `FatControler.Update` beim Wechsel vom Hauptmenü auf die Karte.

### Ausstehende Spiel- und Kompatibilitätstests

- [ ] **V7 – Sicht- und Kompatibilitätsprüfung.** Mehrere Spielstände visuell prüfen. Atlas-Overrides und das Foliage-Begleitplugin des AtlasBuilders im Spiel testen. Auf Grafikkarten mit wenig VRAM bzw. maximaler Texturgröße unter 16.384 prüfen, ob die erwartete Einstellung greift und das Bild korrekt bleibt. Der Sprite-Override der ursprünglichen Testfassung ist bereits abgedeckt. [Implementierung][v7-code], [VRAM-Regeln][v7-policy]
- [ ] **V9 – Ingame-A/B-Messung mit Script Extender 2.15.0.** Bei gleicher Szene und gleichen Abonnenten die Wirkung des APIShared-Schalters auf Allokationen, GC-Spitzen und Framezeiten messen. Die isolierte Kopiermessung vom 02.12.2026 und die Release-Läufe mit der früheren Fassung liegen bereits vor. [Versionsverhalten und Messung][v9-docs]
- [ ] **V13 – manuelle Minimap-Sichtprüfung.** Aktualisierung und Klickverhalten bei Kamerabewegung, Rotation und Größen-/Zoomwechsel im Spiel ansehen. Der Tick-Durchsatz und das Fernhalten alter Puffer vom Upload sind bereits durch Lauf und Log belegt. [Implementierung][v13-code], [Vanilla-Audit][v13-audit]

## Anhang

### Messgrundlage

- Spiel: Native `CrusaderDE.dll` `FBCB9319…31E2`, Managed `Assembly-CSharp.dll` `BC8B6A39…D789`, Unity 2021.3.45f2, URP 2D (SRP Batcher und Dynamic Batching an), Mono, D3D11 mit Render-Thread, Graphics Jobs aus, inkrementeller GC aktiv.
- Messrechner: RTX 4090, Ryzen 9 7950X3D, 1920×1080 Fullscreen-Window. Ausnahme: die HUD-/D3D12-Vergleichsläufe, beide Varianten bei 3840×2160.
- Installation: Script Extender 2.14.3, `PerfProbe` (DEVDIAG) und `PerfFixTest`; bewusst ohne APIShared und weitere Mods.
- Messzeitraum: 2026-10-20. Die Werte sind Momentaufnahmen für diese Versionen; bei neuen Spiel- oder Extender-Versionen neu messen.

### Messverfahren

- **Automatisierung** (seit 23.10.2026 in PerfProbe, [PerfProbeAutomation.DevDiag.cs](Testmods/PerfProbe/src/PerfProbeAutomation.DevDiag.cs), `[Automation]` in `PerfProbe_Serp.cfg`, standardmäßig aus, nur im DEVDIAG-Build): Hauptmenü → Spielstand laden → 80 Sim-Ticks → Zoom bis `TargetZoom` bzw. Grenze → native Pause halten → laufen lassen → Spiel beenden. Die Frame-Statistik je Phase misst die Automatisierung selbst. Die Bereitschaft wird ohne APIShared erkannt, damit nichts das Ergebnis verfälscht. `AutomationOnly = true` installiert keine anderen PerfProbe-Hooks, Sampler oder Extras (Basislauf „nur SE“; entspricht dem früheren PerfFixTest mit allen Fixes aus, Logmarker `PERFPROBE_AUTOMATION_ONLY`).
- **Lauf-Skript** [Testmods/PerfProbe/tools/Run-Automation.ps1](Testmods/PerfProbe/tools/Run-Automation.ps1):
  - `-Label`, `-OutputDirectory`, `-Config "Abschnitt.Schlüssel=Wert;…"` (abschnittsgenau, z. B. `Automation.RunSeconds=60;Sampler.Enabled=true`), `-AutomationOnly`;
  - `-AffinityMask` (Prozess auf feste Kerne, z. B. `0xFFFF`);
  - `-BootConfig "key=value;…"` (`boot.config` vorübergehend, byte-genau wiederhergestellt);
  - `-LaunchArgs` (Direktstart der exe, braucht vorübergehend `steam_appid.txt`).
  - Es sichert `LogOutput.log`, `Player.log` und den Pause-Screenshot und setzt `[Automation]` danach zurück.
  - Vor jedem Start wartet es, bis der vorige Spielprozess samt Crash-Handler beendet ist.
- **Vergleiche im selben Lauf (historisch, PerfFixTest):** Proben unter `[Probes]` schalteten in der Pause um und maßen Fenster für Fenster, mit Kontrollfenstern und Screenshots vorher/nachher. Beschreibung im Anhang „Stillgelegter Testmod PerfFixTest“.

### Sortierung je Kartenzeile (49er-Block)

| Offset | Inhalt |
|---|---|
| +0 | Zeilen-Tilemap (Boden, Gebäude) |
| +1, +16…+40 | Gebäudeanimationen |
| +2 | Mauer-Füllstücke |
| +3, +41 | Pixies |
| +4…+7 | Orgs |
| +8…+14 bzw. +42…+48 | Einheitenteile (mit `layerDelay` +34) |
| +15…+17 | Fliegendes |

Formel: `-20000 + Zeile*49 + Offset`. Lebensbalken können auf 32767 liegen. Gleichstände gibt es nur zwischen gleichartigen Teilen derselben Zeile; Unity ordnet sie nach Material.

### Texturen und Materialien

- `Unlit/TeamColour`: 13 Sheets (`body1/2/4/5/6/7/8/12/13/14/15/16Sprites` je 8192² BC7, `anims1Sprites` 8192×4096) mit gleich großen DXT1-Masken (`_TeamMask` im Material), 7 Materialien je Sheet (`_SpriteCutoff`), zusammen 111 492 Sprites, überwiegend Tight-Mesh.
- `Unlit/Foliage`: `treeSprites`. Normal (`Sprite-Unlit-Default`): u. a. `AllTileSprites` (Kacheln, Gebäude).
- Script-Extender-Atlanten haben pro GM-Gruppe eine eigene Textur und ein eigenes Material; jeder Asset-Mod erhöht also die Zahl der Materialien. Farb- und Maskentextur müssen dasselbe Layout haben.
- Die GM-Gruppenzuordnung steht maschinenlesbar in `Helpers/AtlasBuilder/atlas-contract SHOM/atlas_contract/loader_groups.json`.

### Nativer Sim-Spike

Aufrufkette laut Stack-Sampler (PerfProbe `simSample`):

`DLL_RunTick` (`0x86680`) → KI-Spieler-Scheduler (`0x2AE40`) → KI-Militärroutine → Gruppenbewegungsbefehl (`0x11B520`) → Einzel-Wegsuche (`0x196280`) → Pfadfinder (`0xF4930`).

Details stehen in der Native-Baseline unter `knowledge/SIM_TICK_SPIKE_PATHING.md`.

### Messwerkzeuge

- **PerfProbe** (`Testmods/PerfProbe`, nur `build.bat /devdiag`): Zeitmessung der Kernmethoden und des Sim-Ticks, Render-Snapshots (Draw Calls, SetPass), Engine-Recorder, Draw-Call-Census, Sweep über Unity-Callbacks, Allokationen, Ruckler-Zeilen mit Kontext, Stack-Sampler für lange Sim-Ticks (`simSample`, RVAs mit `query.ps1 function <RVA>` auflösen).
- **Automatisierung in PerfProbe:** Log-Marker `AUTOMATION … phase=`, `framestats`, `tickstats`, `nativecounters`, `gcstats`, `result PASS|FAIL`.

### Stillgelegter Testmod PerfFixTest

Am 23.10.2026 entfernt. Letzter vollständiger Quellstand: Commit `a7978899f`, Ordner `Testmods/PerfFixTest`. Wiederherstellen bei Bedarf mit `git checkout a7978899f -- Testmods/PerfFixTest`. Die Proben setzten das damalige Assembly-CSharp `BC8B6A39…` voraus.

- **Fixes** (`[Features]`): `RadarRebindSkip` (V1), `MeritDataLockCache` (V5), `InterpolateEventReuse` (V9) und `SheetMerge` (V7). V1, V5 und V7 leben überarbeitet in BugfixesAndQoL (`src/VanillaPerformance`), V9 in APIShared (`src/ScriptExtenderFixes/InterpolateEvent`). Die Testfassung von V9 war ein Transpiler auf `ManagedHookManager.GameMap_InterpChimpHook`. Er ersetzte die eine Allokation durch eine wiederverwendete Instanz, nur beim äußersten Aufruf auf dem Main-Thread. Bewusst gab es kein Präfix und keinen Finalizer, weil deren try/finally-Hülle bei ~3000 Aufrufen pro Frame messbar bremste.
- **Automatisierung** (`[Automation]`): nach PerfProbe übernommen. Neu ist `AutomationOnly`; die probebezogenen Teile entfielen (Mid-Pause-Umschaltung, zwei Screenshots, `features(…)` in den Logzeilen).
- **Proben** (`[Probes]`, alle nur messend, nur in der gehaltenen Pause):
  - `SheetMergeProbe` (Hauptmenü): GPU-Grenzen (max. Texturgröße, CopyTexture, BC7/DXT1, VRAM), Tight-Mesh-Anteil, Prüfung „alle Mesh-Ecken im Sprite-Rect“ (Voraussetzung, weil `Sprite.OverrideGeometry` nur Ecken im Rect annimmt) und eine zeitgemessene GPU-Kopie eines BC7-Sheets auf eine 16384²-Seite.
  - `SheetMergeMidPause`/`SheetMergeControl`: V7 mitten in der Pause anwenden bzw. nur so tun. Statistik und Screenshot jeweils vorher/nachher.
  - `SheetMergeRenderCheck`: Ausgewählte Sprites werden off-screen pixelgenau gerendert, je Cutoff-Stufe mit Original- bzw. Seiten-Sprite und Material und mit nicht-weißer Tönung (Teamfarben-Maske), und die Pixel verglichen. Damit trennt die Probe echte Renderfehler von reinen Reihenfolgeänderungen. Ergebnis siehe V7.
  - `LodProbe`: Bestand je Detailkategorie (aus Vanillas `GameMap`-Objekt-Dictionaries, nicht aus Sortieroffsets), dann je Kategorie ein Fenster mit `renderer.enabled = false` und exakter Wiederherstellung. Kontrollfenster am Anfang und Ende. Liefert die Obergrenze eines LOD-Gewinns.
  - `QuadProbe` (braucht V7): Tight-Meshes werden durch das 4-Ecken-Begrenzungsrechteck ersetzt. Je Sprite wird off-screen geprüft, ob das verlustfrei ist. Gemessen werden die Fenster Kontrolle, alle Quads, nur verlustfreie Quads und Kontrolle.
  - `HudProbe`: alle `NoesisView` für ein Fenster aus (Kosten des HUD, getrennt vom D3D12-Effekt).
  - `NoesisProbe`/`NoesisSingleMip`: Liste der Texturen, die `NoesisTextureProvider.UpdateTextures` an Noesis übergibt (Format, Mips, nativer Zeiger). Ein Transpiler testete Mip-Anzahl 1 (D3D12-HUD-Hypothese). Der Extender hookt `GetTextureInfo`, nicht `UpdateTextures`, daher gab es keine Überlappung.
  - `NoesisRebindProbe`: `BitmapImage`-Quellen von `Image`/`ImageBrush` werden durch `TextureSource` um dieselbe Unity-Textur ersetzt (der Weg, der unter D3D12 rendert, wie die Minimap). Screenshots vorher/nachher; die Szene wird nicht zurückgesetzt.
- **Nativer Zählerzugriff** (übernommen): Pfadmanager `base+0x60AD660`, `+0x78` fehlgeschlagene Routenrekonstruktionen, `+0x74` PCL-Neuaufbauten. Nur lesend und mit Prüfung der Imagegröße.

[v1-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/src/VanillaPerformance/RadarRebindOptimization.cs
[v5-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/src/VanillaPerformance/MeritDataLockOptimization.cs
[achievement-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/src/VanillaPerformance/AchievementDataOptimization.cs
[merit-tests]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/tests/MeritDiagnostics/Test-MeritDiagnostics.ps1
[v7-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/src/VanillaPerformance/SpriteSheetMergeOptimization.cs
[v7-policy]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/src/VanillaPerformance/SpriteSheetMergeMode.cs
[v9-code]: https://github.com/SHCDE-APIShared/APIShared/blob/bd27ff142fb21d977c9fcf2df9e688ee8af69f9d/src/ScriptExtenderFixes/InterpolateEvent/InterpolateEventReuseRuntime.cs
[v9-tests]: https://github.com/SHCDE-APIShared/APIShared/blob/bd27ff142fb21d977c9fcf2df9e688ee8af69f9d/tests/APISharedTests/InterpolateEventReuseTests.cs
[v9-docs]: https://github.com/SHCDE-APIShared/APIShared/blob/bd27ff142fb21d977c9fcf2df9e688ee8af69f9d/docs/SCRIPT_EXTENDER_FIXES.md#interpolation-event-reuse
[v13-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/src/VanillaPerformance/MinimapRefreshThrottle.cs
[v13-tests]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/tests/ModOptions.Tests/RadarThrottleTests.cs
[v13-audit]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/RADAR_PASS_F5A40.md
[v14-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/src/VanillaPerformance/TribeMemberLookupOptimization.cs
[v14-tests]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/BugfixesAndQoL/tests/TribeMemberLookup.Tests/Program.cs
[flood-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/src/UnitCommands/Native/TribeFloodMembership.cs
[flood-contract]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/UpdateToNewDLL.md#one-pass-flood-member-check-2026-10-30-srcunitcommandsnativetribefloodmembershipcs
[anchor-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/src/Engine/AnchorRouting.cs#L1012-L1024
[assassin-code]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/src/Assassins/AssassinPathfindingRuntime.cs#L1208
[assassin-contract]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/UpdateToNewDLL.md#group-fields-of-assassin-group-moves-2026-11-03-initially-contract-0x01000002
[assassin-tests]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/tests/AssassinPathfinding.Tests/RuntimePublicationTests.cs
[perffix-automation]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Testmods/PerfProbe/src/PerfProbeAutomation.DevDiag.cs
[direction-filter]: https://github.com/SHCDE-APIShared/APIShared/blob/bd27ff142fb21d977c9fcf2df9e688ee8af69f9d/src/Pathfinding/GateRoutes/Native/DirectionFilterAdapterEmitter.cs#L294
[pathfinding-todo]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/src/TODO.md#g6-assassinen--unabhängige-restanfragen-untersuchen
[offline-pathfinding]: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/906021c592d50fa63c10f0d32d8775efb9361c4e/Pathfinding/Findings/OfflineOptimization.md
