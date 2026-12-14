# Pathfinding: offene Dokumentationsfragen und Arbeitsstand

Auftrag 13.12.2026: Restfragen schrittweise abarbeiten, nur statisch mit Binary Ninja; keine Ingame-Tests, keine Modänderungen. Arbeitsindex, kein eigenständiger Vanilla-Beleg. Gesicherte Ergebnisse in registrierte Audit-Dokumente und [Themenzusammenfassung](sem/FBCB9319/knowledge/vanilla/pathing.md) übernehmen. Referenz: [CURRENT.json](CURRENT.json), installierte DLL erneut geprüft: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. Historische Nachweise und publizierte Analyse-Generation bleiben unverändert.

Abschluss: belegte Antwort, anhand vorhandener Evidenz erledigte Altfrage oder konkret abgegrenzte statische Erkenntnisgrenze. Letztere ist keine behauptete Laufzeitklärung. Neue konkrete Unterfragen beim verursachenden Punkt führen.

## Arbeitsliste

| ID | Frage und konkrete Prüfung | Abschlusskriterium | Status |
|---|---|---|---|
| P01 | Verschachtelte Assassinen-Suche: DBC60 -> E2CA0 -> D9C40, Generation, Queue, Head/Tail und Stamps vor/nach innerem Aufruf. Ausgang: APPROACH_LIST_BOUNDS. | Vollständiger relevanter Pfad und gesicherte Speicherwirkung einschließlich verbleibender Vorbedingungen. | Statisch abgeschlossen |
| P02 | Mauer-Kontakte DC3C0: Mehrfachemission pro Standkachel, nach Emission markierter Queue-Eintrag, gewöhnliche Erreichbarkeit von 500 Records. | Kontakt-Loop bytegenau schließen; für 500 gültige Konstruktion/Gegenbeweis oder präzise offene Geometriebedingungen. | Statisch abgeschlossen; UI-Grenze |
| P03 | Befehl 36: direkter Fernkampfbefehl in Schleife 1 und anschließende Laufposition in Schleife 2 von 11E960; endgültige Auftragsfelder. | Bedingten Ablauf und Writes bei Route-Erfolg/-Fehler dokumentieren, keinen beobachteten Gameplayfehler behaupten. | Statisch abgeschlossen |
| P04 | Zielkandidatenlisten 181340/D1AD0: Aufbau, Erneuerung, Lebens-/Identitäts-/Teamprüfung; Produzent vs Nutzer 18E9A0/18C160. | Lebensdauer, bekannte Lade-/Resetwege und konkrete Aktualitätsgrenzen. | Statisch abgeschlossen |
| P05 | Such-Seed Unit+9DC: bekannte Writer außer Spawn, Speicherbreite bei Save/Transfer und Reichweite des 15-Bit-Vertrags. | Generatorwerte von übernommenen Speicherwerten unterscheiden; bekannten Writerbereich dokumentieren. | Statisch abgeschlossen |
| P06 | Assassinen-Paarcache E2CA0: Resetflag M+90 und Gültigkeit gespeicherter PCL-Paare bei Topologie-/Regionsänderung. | Direkte Writer, breite Resetwege und begrenzte Invalidation garantieren oder fehlende Garantien im untersuchten Bereich präzisieren. | Statisch abgeschlossen |
| P07 | Suchzähler M+BC: Reads, Inkremente, Resets und mögliche Verhaltenswirkung. | Begrenztes Instruktions-/Referenzinventar; fehlende direkte Reader nicht als universeller Alias-Ausschluss. | Statisch abgeschlossen |
| P08 | Gebäude-Ringausgabe 67E8380/84: Write-before-read, Managerbasis und zulässige Shape-/Ordinalbereiche C0270/DA020. | Vorhandenen Beleg prüfen und noch offene Eingabe-/Ausgabeverträge ergänzen. | Statisch abgeschlossen |
| P09 | Alte Fragen zu 89 Stamp-/Distance-Lesern und Wiederaufnahme gegen GROUND_ROUTE_BUILDERS abgleichen. | Erledigte Fragen verlinken; nur konkrete nicht bereits abgedeckte Reader erneut auditieren. | Statisch abgeschlossen |
| P10 | Gruppen-ID im verzögerten Angriffsbefehl 12BF0/199C70/11E960: Lebensdauer, Slot-Reuse und Identitätsprüfung. | Tatsächliche Transport-/Ausführungsgrenze und Gruppen-Lifecycle prüfen; kein allgemeiner Protokollsicherheitsaudit. | Statisch abgeschlossen |
| P11 | Repräsentantenabhängige Cursor-Radien und Fehlerpfade 8C5F0: fehlende Prüf-/Calleesemantik beim Gebäude-/Bodenangriff. | Bereits vollständige Cursor-CFG nicht duplizieren; konkret fehlende Radius-/Admissionsemantik schließen. | Statisch abgeschlossen |
| P12 | Teilweise verfolgte frühe Angriffsausstiege, insbesondere Wall 12055F: Auftrag, Deferred-Move und Seiteneffekte. | Bedingungen und terminaler Feldzustand pro untersuchtem Exit. | Statisch abgeschlossen |
| P13 | Historischer ungemeldeter Richtungsbytewechsel: statische Writer vs tatsächlicher Verursacher des alten Laufs. | Bekannte Writer und fehlende historische Provenienz nennen; keinen rückwirkenden Kausalbeweis erfinden. | Writer offen; historische Diagnose geprüft |
| P14 | Portaltypen 5/7: gewöhnliche Erzeuger, übernommene Records und historische Bedeutung. | Geschlossene Handler/Migration/Archive abgrenzen; weitere belegte aktuelle Ursprünge oder konkrete Evidenzgrenze. | Altversionen/Korpus geprüft; Benennung offen |
| P15 | Historischer gesunder Speerträger in AI110: bekannte statische Auslöser und fehlender historischer Zustandsnachweis. | Auslöserliste und für konkrete Zuordnung nötige Felder; kein Laufzeittest. | Eintrittsursache offen; Provenienz geprüft |
| P16 | Historische KI-Lagspitzen und aktuelle Kurzfassungen: statische Aufrufgrenzen, verbleibende Laufzeitfragen, Portal-Ankunftsprüfung 188340. | Statische vs historische Kosten trennen; verkürzte aktuelle Zusammenfassungen mit vorhandener Evidenz berichtigen. | Archivkosten zugeordnet; aktuelle Messung offen |

## Fortschrittsprotokoll

- 13.12.2026: Inventur gegen Themenindex, aktuelle Zusammenfassung und historische Audits. P01/P02, P03 und P04/P05 unabhängig zur statischen Belegprüfung aufgeteilt; Metadaten und Themenzusammenfassung zentral. Änderungen anderer Chats bleiben erhalten. Keine Spielprozesse gestartet.

## P06–P09: gemeinsam genutzter Zustand abgeschlossen

Beleg: [PATH_SEARCH_STATE_LIFETIME](sem/FBCB9319/knowledge/PATH_SEARCH_STATE_LIFETIME.md), neue vollständige Binary-Ninja-Captures und unabhängige kanonische Bytes.

- **P06:** Regulärer Flag-Reset bei CE19E, direkt vor Portalrefresh in der berechtigten Simulationsphase. Nächste geeignete Anfrage initialisiert alle 20 Slots. Geprüfte Regions-/Grid-/Portalhelfer bieten keinen unmittelbaren zusätzlichen Reset. Kein nachgewiesener Laufzeitfehler und keine universelle Alias-Aussage.
- **P07:** Reset bei D84CD, Inkrement bei D9D50 pro zugelassener Suchinvokation. Kein Knoten-/Zeitmaß; kein verhaltenssteuernder Leser im abgegrenzten Inventar etabliert. Berechnete/externe Leser bleiben ausdrücklich außerhalb des Beweises.
- **P08:** Output liegt im Gebäudemanager. Beide DA020-Schleifen schreiben durch C0270 vor Verwendung; intervenierende Suchhelfer verändern diese beiden Felder nicht. Shape-Arme 1..13; Count-Index 14 ist keine Garantie für einen entsprechenden Shape-Arm. Die frühere Frage ist im relevanten Approach-Aufrufpfad geschlossen.
- **P09:** Die 89 Readerfamilien sind bereits in GROUND_ROUTE_BUILDERS auditiert; der spätere offene Vermerk war überholt. Konkrete verschachtelte Scratch-Überschreibung wird separat unter P01 behandelt.

## P13–P16: statisch belegbar und historisch nicht rekonstruierbar

- **P13, statische Erkenntnisgrenze:** [GROUND_ROUTE_BUILDERS](sem/FBCB9319/knowledge/GROUND_ROUTE_BUILDERS.md) protokolliert am historischen Tile 153501 den Wechsel F1→F5 ohne D90D0. [DIRECTION_FINALIZATION](sem/FBCB9319/knowledge/DIRECTION_FINALIZATION.md) belegt zusätzliche ungemeldete Gegenkanten-Writes; weitere bekannte Writer sind D86F0,D8CE0,E0530/E06F0/E0770,E6250 und Gridtransfer. Es fehlt ein konkreter schreibender Instruktionszeiger samt Vorherzustand/Callstack. Statisch mögliche Writer ersetzen diesen Kausalbeleg nicht. Ohne neue Laufzeitbeobachtung nicht zuzuordnen; kein Test gestartet.
- **P14, statische Erkenntnisgrenze:** [PORTAL_LEGACY_TYPES](sem/FBCB9319/knowledge/PORTAL_LEGACY_TYPES.md) schließt drei identifizierte normale Allocator-Calls (nur1/3/4), Handler5/7, versionierte Migration und vollständige Recordübernahme. Ein zusätzlicher Datenxref ist Unwindmetadata. Ohne weiteren realen Creator, passendes archiviertes Programm oder belegten historischen Datensatz bleiben gewöhnlicher aktueller Ursprung und historische Bedeutung 5/7 unbestimmt. Keine Legacy-only-/Unerreichbarkeitsbehauptung.
- **P15, statische Erkenntnisgrenze:** [UNIT_LOAD_PLACEMENT_CONTRACTS](sem/FBCB9319/knowledge/UNIT_LOAD_PLACEMENT_CONTRACTS.md#ai110-can-end-a-full-health-spearman) unterscheidet PCL0-Retirement nach Alter/Retry, ungültige Koordinaten, bedingte Bewegungsfehler, bestimmte State101-Enden, Todanimation, Disband und Playercleanup. AI110→life3 benötigt keinen HP-Abzug. Für Zuordnung der alten Beobachtung fehlen unmittelbar vor Zustandswechsel PCL/Terrain, Alter/Retry, Life/Selectable/Killed/Slotflag,Triberolle/Global und auslösender Aufruf. Volle HP+AI110+life3 beweist keinen konkreten Ursprung. Keine Modkorrektur daraus abgeleitet.
- **P16, statisch abgeschlossen mit historischer Grenze:** [SIM_TICK_SPIKE_PATHING](sem/FBCB9319/knowledge/SIM_TICK_SPIKE_PATHING.md#ai-rally-stack-fragments-and-order-cardinality-2026-12-13-vanilla-facts) ordnet beide Unwindfragmente zu und begrenzt Rally auf 22 Storage-Slot-Vorkommen pro Helferaufruf. Gruppenaufrufe, Mitglieder, Routensuchen und verbrauchteKnoten sind verschiedene Zählgrößen. Wiederholte historische Bursts und exakte Kosten bleiben ohne damalige Population/Calls/Budgets nicht rekonstruierbar. Die verkürzte 188340-Zeile ist korrigiert: Flags 0 UND (Portal 0 ODER RequestedXY=CurrentXY).

## P01/P03/P04/P05/P12: neue Audits übernommen

- **P01:** [APPROACH_NESTED_SEARCH](sem/FBCB9319/knowledge/APPROACH_NESTED_SEARCH.md) schließt tatsächliches Überschreiben des gemeinsamen Scratch samt fehlendem Rollback bei beiden Suchausgängen. Die abgeschlossene P02-Geometrie und ihre UI-Grenze stehen im Folgeabschnitt.
- **P03/P12:** [BUILDING_ATTACK_ORDER_OVERLAP](sem/FBCB9319/knowledge/BUILDING_ATTACK_ORDER_OVERLAP.md) belegt bedingte Doppeladmission und terminale Writes, ohne einen Gameplayfehler zu behaupten. Wall 12055F ist ein Return1 bei effektivem Approachcount0 nach möglichen direkten Belagerungsbefehlen.
- **P04/P05:** [TARGET_CACHE_LIFECYCLE](sem/FBCB9319/knowledge/TARGET_CACHE_LIFECYCLE.md) schließt bekannte Snapshot-Filter, Erneuerungsphasen und Init-/Legacy-/Save-/Transferwege. Seed-Generatordomäne und vollständige Recordübernahme sind getrennt. Beliebige externe/indirekte Writer bleiben außerhalb der Aussage.
- Elternreview: neue Funktions-/Instruktionsbelege unabhängig gegen kanonische PE-Bytes geprüft; Capturefehler/Analyse-Pending/Pagination kontrolliert. [Kompakter Nachweis](sem/FBCB9319/binja/pathfinding-worklist-review.json).

## P10: verzögerte Gruppenidentität abgeschlossen

[TRIBE_ORDER_IDENTITY](sem/FBCB9319/knowledge/TRIBE_ORDER_IDENTITY.md) trennt Queue-/Quellspieleridentität, Gruppen-Slot/GlobalId und Angriffszielidentität. Der 15-Byte-Payload bindet die Gruppe über Slot, ohne ursprüngliche GlobalId. Bekannte Allokation, Mitgliedschaftsprüfungen, Bereinigung und Slotfreigabe sind belegt. Ein tatsächlich verspätet auf eine Ersatzgruppe angewandter normaler Spielerauftrag ist damit nicht bewiesen.

## P02: Geometrie statisch abgeschlossen, UI-/Laufzeitgrenze benannt

[Geometrie-Folgeaudit](sem/FBCB9319/knowledge/APPROACH_NESTED_SEARCH.md#p02-follow-up-constructor-admissible-low-stair-contact-geometry-2026-12-13): Der native Einzelkachel-Erzeuger kann Boden8/Flags 0 und niedrige Treppe 24/Flags 0x900 liefern. Die geprüften Richtungs-/Regionsregeln verbinden diese Flächen. Ein Paritätsmuster ergibt im Radius 10 insgesamt 441 Queuekoordinaten, darunter 221 bzw. 220 Bodenstände mit je 4 gültigen Feindkontakten:884 bzw. 880 Kontaktmöglichkeiten vor Kapazitätsbegrenzung. Daher liefern diese nativen Eingaberegeln keine allgemeine Grenze unter 500. Eine zweite unabhängige Prüfung bestätigte Höhe, Richtungen, PCL, Owner-/Validatorbedingungen und Rechnung.

Die bisher fehlende kompatible Kontaktgeometrie ist damit auf Ebene der nativen Datenverträge belegt. Ein gewöhnlicher UI-Bauvorgang für das ganze Muster, eine reale Befehlsausführung, Häufigkeit auf Karten und sichtbare Spielfolgen wurden nicht bewiesen oder getestet. Insbesondere folgt aus Erreichen des Producer-Caps allein kein Crash. Die passende offene Grenze steht ausdrücklich im Audit; kein Mod wurde geändert.

## P11: Cursor-Radien und Fehlerpfad abgeschlossen

[BUILDING_CURSOR_RADII_FALLBACK](sem/FBCB9319/knowledge/BUILDING_CURSOR_RADII_FALLBACK.md) dokumentiert alle vorher fehlenden Typ-Radien samt Messpunkten. Die ältere pauschale Gebäudezentrum-Angabe ist präzisiert. Der mode5-Distanzfehlerpfad kann nach einer eigenen Mausdistanzprüfung Bodenangriffsfeedback liefern; erst ein akzeptierter Release erzeugt den bereits bekannten Move plus AttackHere-Auftrag. Distanzablehnung und gemeinsames Veto bleiben getrennt. Die vollständige Cursor-CFG wurde nicht erneut aufgebaut. Aktuelle Pathfinding-/Präsentationszusammenfassung und historische Nachträge sind konsistent ergänzt.

## Zwischenstand nach dem ersten statischen Durchgang

Alle 16 Punkte sind bearbeitet. Zwölf Punkte wurden im jeweiligen statischen Umfang beantwortet oder mit vorhandener Evidenz abgeglichen; bei P13–P16 ist die fehlende historische Evidenz bzw. historische Bedeutung ausdrücklich dokumentiert. Die UI-Erzeugbarkeit des P02-Gesamtmusters und reale Auswirkungen einzelner bedingter Verträge bleiben davon getrennte Grenzen. Diese Einstufung war ein Zwischenstand; der Folgeauftrag prüft vorhandene Archive, Quellen und Altversionen gezielt weiter. Offene historische Fragen bleiben als solche bestehen.

Sechs neue registrierte Vanilla-Audits, ergänzte historische Nachträge und aktuelle Zusammenfassungen verbinden die Ergebnisse mit ihren Binary-Ninja-/PE-Belegen. Die abschließende unabhängige Prüfung und die Baseline-Prüfung sind im Elternreview bzw. im Abschlussbericht benannt. Keine Modänderungen, Builds oder Spieltests dieses Auftrags; alle eigenen Binary-Ninja-Ansichten sind geschlossen.

## Folgeauftrag: weitere Offline-Auswertung und spätere Tests

Auftrag: verbleibende Offline-Möglichkeiten ausschöpfen; notwendige Ingame-Tests ausdrücklich für später vormerken, jetzt keine ausführen. Die [Testliste](PATHFINDING_INGAME_TESTS.md) enthält 17 konkrete Prüfungen mit Ausgangslage, Messwerten, Abschlusskriterien und vorgeschalteter Offline-Arbeit. Bedingte Fälle ohne realen Ausgangsbeleg sind keine pauschale Pflicht zu Spieltests.

- **P13:** Historischer Bytewächter über Git wiedergefunden; er vergleicht Bytekopien in Chunks und zählt Änderungen, zeichnet aber keinen nativen Store/Stack auf. Die konkrete alte Schreibursache bleibt offen. Neuer Beobachtungsauftrag PF-T01; statische Writer-Verträge sind bereits bekannt.
- **P15:** Die tatsächlichen Run013-Metadaten und Quellen des damaligen Beobachters sind wiedergefunden, der ursprüngliche Rohlogordner aktuell nicht. Beobachteter Endzustand und aufgezeichnete Felder reichen nicht für die erste AI110-Zuweisung. Nachweis: neuer historischer Anhang in [UNIT_LOAD_PLACEMENT_CONTRACTS](sem/FBCB9319/knowledge/UNIT_LOAD_PLACEMENT_CONTRACTS.md). PF-T02 muss deshalb einen neuen ersten Übergang erfassen; er würde die alte Ursache nicht rückwirkend beweisen.
- **P16:** Erhaltenes `ai-lag-se-1`-Log gegen sein Aufbewahrungsmanifest gehasht und neu ausgewertet. 24 eindeutige langsame Sim-Run-Ereignisse im gesamten Log, 21 zwischen den protokollierten Laufphasenmarkern; Phasen und überlappende Frame-/Tick-/Lockfenster getrennt. Event32: 1751,9ms mit 78,8% D9C40-Samples; Event77: 305,8ms mit 71,0% 119F90-Samples. Die Kostenschwerpunkte sind damit konkret zugeordnet; exakte Gruppen-/Such-/Knotenzahlen und aktuelle Releasekosten bleiben getrennte Fragen für PF-T03. Belege: [Offline-Recovery](sem/FBCB9319/binja/historical-pathing-recovery.json), [Auditnachtrag](sem/FBCB9319/knowledge/SIM_TICK_SPIKE_PATHING.md#retained-run-evidence-re-evaluated-2026-12-13-vanilla-facts).

### P14: ältere Programme und Karten jetzt tatsächlich offline geprüft

Der [Portal-Nachtrag](sem/FBCB9319/knowledge/PORTAL_LEGACY_TYPES.md#historical-images-and-local-archive-census-2026-12-13-vanilla-facts) vergleicht den aktuellen DE-Stand, die vorhandene ältere DE-DLL 17F8DD4A und den aus einem bestehenden Ghidra-Archiv exportierten HD-Stand 3BB0A8C1. Alle besitzen bereits echte 5/7-Handler. Die belegten HD-Allocator-Aufrufer liefern ebenfalls nur 4/3/1; reine Kommentarnamen wurden nicht in historische Bedeutung umgedeutet. Fehlende BN-Funktionserkennung im HD-Image ist durch tatsächliche Rohbytes und vorhandene GZF-Referenzen abgegrenzt, nicht als fehlender Code gewertet.

Die gezielte Map-/Save-Auswertung wurde für die vorhandenen dokumentierten Header korrigiert und wiederholt: 7324 Pfade, 6031 nicht erkannte/unterstützte Header, 1293 dekodierte Pfadinstanzen mit 848 unterschiedlichen Inhalten und 445 Aliasen. Alle 848 Portal-Sektionen 1031 dekodiert, keine Parserfehler, keine aktiven Typen5/7. Positive Records: 6 vom Typ1, 141 vom Typ3 und 838 vom Typ4; pro Snapshot gezählt. Der Negativbefund gilt nur für diese 848 Inhalte. Ein weiterer echter Creator, ein anderer relevanter Originalprogrammstand oder ein realer Record fehlt weiterhin für die historische Benennung. Dafür ist kein pauschaler Ingame-Test sinnvoll; PF-T16 bleibt bedingt bei neuem Ausgangsbeleg.

[Elternprüfung](sem/FBCB9319/binja/historical-pathing-parent-review.json) bestätigt Versionshashes, Rohbytes, die drei HD-Aufrufargumente, Korpus-/Quellhashes und Bereinigung. Temporäre EXE und Ghidra-Projekt sind entfernt; alle eigenen BN-Ansichten sind geschlossen. Nur Offline-Auswertung und Dokumentation, keine Modänderungen und keine neuen Spieltests.
