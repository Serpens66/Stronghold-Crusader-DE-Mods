# Pathfinding: offene Dokumentationsfragen und Arbeitsstand

Auftrag 13.12.2026: Restfragen schrittweise abarbeiten, nur statisch mit Binary Ninja; keine Ingame-Tests, keine Modänderungen. Arbeitsindex, kein eigenständiger Vanilla-Beleg. Gesicherte Ergebnisse in registrierte Audit-Dokumente und [Themenzusammenfassung](sem/FBCB9319/knowledge/vanilla/pathing.md) übernehmen. Referenz: [CURRENT.json](CURRENT.json), installierte DLL erneut geprüft: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. Historische Nachweise und publizierte Analyse-Generation bleiben unverändert.

Abschluss: belegte Antwort, anhand vorhandener Evidenz erledigte Altfrage oder konkret abgegrenzte statische Erkenntnisgrenze. Letztere ist keine behauptete Laufzeitklärung. Neue konkrete Unterfragen beim verursachenden Punkt führen.

## Arbeitsliste

| ID | Frage und konkrete Prüfung | Abschlusskriterium | Status |
|---|---|---|---|
| P01 | Verschachtelte Assassinen-Suche: DBC60 -> E2CA0 -> D9C40, Generation, Queue, Head/Tail und Stamps vor/nach innerem Aufruf. Ausgang: APPROACH_LIST_BOUNDS. | Vollständiger relevanter Pfad und gesicherte Speicherwirkung einschließlich verbleibender Vorbedingungen. | Statisch abgeschlossen |
| P02 | Mauer-Kontakte DC3C0: Mehrfachemission pro Standkachel, nach Emission markierter Queue-Eintrag, gewöhnliche Erreichbarkeit von 500 Records. | Kontakt-Loop bytegenau schließen; für 500 gültige Konstruktion/Gegenbeweis oder präzise offene Geometriebedingungen. | Statisch abgeschlossen; UI-Grenze |
| P03 | Befehl36: direkter Fernkampfbefehl in Schleife1 und anschließende Laufposition in Schleife2 von11E960; endgültige Auftragsfelder. | Bedingten Ablauf und Writes bei Route-Erfolg/-Fehler dokumentieren, keinen beobachteten Gameplayfehler behaupten. | Statisch abgeschlossen |
| P04 | Zielkandidatenlisten181340/D1AD0: Aufbau, Erneuerung, Lebens-/Identitäts-/Teamprüfung; Produzent vs Nutzer18E9A0/18C160. | Lebensdauer, bekannte Lade-/Resetwege und konkrete Aktualitätsgrenzen. | Statisch abgeschlossen |
| P05 | Such-Seed Unit+9DC: bekannte Writer außer Spawn, Speicherbreite bei Save/Transfer und Reichweite des15-Bit-Vertrags. | Generatorwerte von übernommenen Speicherwerten unterscheiden; bekannten Writerbereich dokumentieren. | Statisch abgeschlossen |
| P06 | Assassinen-PaarcacheE2CA0: ResetflagM+90 und Gültigkeit gespeicherter PCL-Paare bei Topologie-/Regionsänderung. | Direkte Writer, breite Resetwege und begrenzte Invalidation garantieren oder fehlende Garantien im untersuchten Bereich präzisieren. | Statisch abgeschlossen |
| P07 | SuchzählerM+BC: Reads, Inkremente, Resets und mögliche Verhaltenswirkung. | Begrenztes Instruktions-/Referenzinventar; fehlende direkte Reader nicht als universeller Alias-Ausschluss. | Statisch abgeschlossen |
| P08 | Gebäude-Ringausgabe67E8380/84: Write-before-read, Managerbasis und zulässige Shape-/OrdinalbereicheC0270/DA020. | Vorhandenen Beleg prüfen und noch offene Eingabe-/Ausgabeverträge ergänzen. | Statisch abgeschlossen |
| P09 | Alte Fragen zu89 Stamp-/Distance-Lesern und Wiederaufnahme gegen GROUND_ROUTE_BUILDERS abgleichen. | Erledigte Fragen verlinken; nur konkrete nicht bereits abgedeckte Reader erneut auditieren. | Statisch abgeschlossen |
| P10 | Gruppen-ID im verzögerten Angriffsbefehl12BF0/199C70/11E960: Lebensdauer, Slot-Reuse und Identitätsprüfung. | Tatsächliche Transport-/Ausführungsgrenze und Gruppen-Lifecycle prüfen; kein allgemeiner Protokollsicherheitsaudit. | Statisch abgeschlossen |
| P11 | Repräsentantenabhängige Cursor-Radien und Fehlerpfade8C5F0: fehlende Prüf-/Calleesemantik beim Gebäude-/Bodenangriff. | Bereits vollständige Cursor-CFG nicht duplizieren; konkret fehlende Radius-/Admissionsemantik schließen. | Statisch abgeschlossen |
| P12 | Teilweise verfolgte frühe Angriffsausstiege, insbesondere Wall12055F: Auftrag, Deferred-Move und Seiteneffekte. | Bedingungen und terminaler Feldzustand pro untersuchtem Exit. | Statisch abgeschlossen |
| P13 | Historischer ungemeldeter Richtungsbytewechsel: statische Writer vs tatsächlicher Verursacher des alten Laufs. | Bekannte Writer und fehlende historische Provenienz nennen; keinen rückwirkenden Kausalbeweis erfinden. | Statische Grenze dokumentiert |
| P14 | Portaltypen5/7: gewöhnliche Erzeuger, übernommene Records und historische Bedeutung. | Geschlossene Handler/Migration/Archive abgrenzen; weitere belegte aktuelle Ursprünge oder konkrete Evidenzgrenze. | Statische Grenze dokumentiert |
| P15 | Historischer gesunder Speerträger inAI110: bekannte statische Auslöser und fehlender historischer Zustandsnachweis. | Auslöserliste und für konkrete Zuordnung nötige Felder; kein Laufzeittest. | Statische Grenze dokumentiert |
| P16 | Historische KI-Lagspitzen und aktuelle Kurzfassungen: statische Aufrufgrenzen, verbleibende Laufzeitfragen, Portal-Ankunftsprüfung188340. | Statische vs historische Kosten trennen; verkürzte aktuelle Zusammenfassungen mit vorhandener Evidenz berichtigen. | Statische Grenze dokumentiert |

## Fortschrittsprotokoll

- 13.12.2026: Inventur gegen Themenindex, aktuelle Zusammenfassung und historische Audits. P01/P02, P03 und P04/P05 unabhängig zur statischen Belegprüfung aufgeteilt; Metadaten und Themenzusammenfassung zentral. Änderungen anderer Chats bleiben erhalten. Keine Spielprozesse gestartet.

## P06–P09: gemeinsam genutzter Zustand abgeschlossen

Beleg: [PATH_SEARCH_STATE_LIFETIME](sem/FBCB9319/knowledge/PATH_SEARCH_STATE_LIFETIME.md), neue vollständige Binary-Ninja-Captures und unabhängige kanonische Bytes.

- **P06:** Regulärer Flag-Reset beiCE19E, direkt vor Portalrefresh in der berechtigten Simulationsphase. Nächste geeignete Anfrage initialisiert alle20Slots. Geprüfte Regions-/Grid-/Portalhelfer bieten keinen unmittelbaren zusätzlichen Reset. Kein nachgewiesener Laufzeitfehler und keine universelle Alias-Aussage.
- **P07:** Reset beiD84CD, Inkrement beiD9D50 pro zugelassener Suchinvokation. Kein Knoten-/Zeitmaß; kein verhaltenssteuernder Leser im abgegrenzten Inventar etabliert. Berechnete/externe Leser bleiben ausdrücklich außerhalb des Beweises.
- **P08:** Output liegt im Gebäudemanager. BeideDA020-Schleifen schreiben durchC0270 vor Verwendung; intervenierende Suchhelfer verändern diese beiden Felder nicht. Shape-Arme1..13; Count-Index14 ist keine Garantie für einen entsprechenden Shape-Arm. Die frühere Frage ist im relevanten Approach-Aufrufpfad geschlossen.
- **P09:** Die89Readerfamilien sind bereits inGROUND_ROUTE_BUILDERS auditiert; der spätere offene Vermerk war überholt. Konkrete verschachtelte Scratch-Überschreibung wird separat unterP01 behandelt.

## P13–P16: statisch belegbar und historisch nicht rekonstruierbar

- **P13, statische Erkenntnisgrenze:** [GROUND_ROUTE_BUILDERS](sem/FBCB9319/knowledge/GROUND_ROUTE_BUILDERS.md) protokolliert am historischen Tile153501 den WechselF1→F5 ohneD90D0. [DIRECTION_FINALIZATION](sem/FBCB9319/knowledge/DIRECTION_FINALIZATION.md) belegt zusätzliche ungemeldete Gegenkanten-Writes; weitere bekannte Writer sindD86F0,D8CE0,E0530/E06F0/E0770,E6250 undGridtransfer. Es fehlt ein konkreter schreibender Instruktionszeiger samt Vorherzustand/Callstack. Statisch mögliche Writer ersetzen diesen Kausalbeleg nicht. Ohne neue Laufzeitbeobachtung nicht zuzuordnen; kein Test gestartet.
- **P14, statische Erkenntnisgrenze:** [PORTAL_LEGACY_TYPES](sem/FBCB9319/knowledge/PORTAL_LEGACY_TYPES.md) schließt drei identifizierte normale Allocator-Calls (nur1/3/4), Handler5/7, versionierte Migration und vollständige Recordübernahme. Ein zusätzlicher Datenxref istUnwindmetadata. Ohne weiteren realen Creator, passendes archiviertes Programm oder belegten historischen Datensatz bleiben gewöhnlicher aktueller Ursprung und historische Bedeutung5/7 unbestimmt. Keine Legacy-only-/Unerreichbarkeitsbehauptung.
- **P15, statische Erkenntnisgrenze:** [UNIT_LOAD_PLACEMENT_CONTRACTS](sem/FBCB9319/knowledge/UNIT_LOAD_PLACEMENT_CONTRACTS.md#ai110-can-end-a-full-health-spearman) unterscheidet pathlosePCL0-Retirement nach Alter/Retry, ungültigeKoordinaten, bedingteBewegungsfehler, bestimmteState101-Enden, Todanimation, Disband undPlayercleanup. AI110→life3 benötigt keinenHP-Abzug. Für Zuordnung der alten Beobachtung fehlen unmittelbar vor Zustandswechsel PCL/Terrain, Alter/Retry,Life/Selectable/Killed/Slotflag,Triberolle/Global und auslösender Aufruf. VolleHP+AI110+life3 beweist keinen konkreten Ursprung. Keine Modkorrektur daraus abgeleitet.
- **P16, statisch abgeschlossen mit historischer Grenze:** [SIM_TICK_SPIKE_PATHING](sem/FBCB9319/knowledge/SIM_TICK_SPIKE_PATHING.md#ai-rally-stack-fragments-and-order-cardinality-2026-12-13-vanilla-facts) ordnet beideUnwindfragmente zu und begrenzt Rally auf22 Storage-Slot-Vorkommen pro Helferaufruf. Gruppenaufrufe, Mitglieder, Routensuchen und verbrauchteKnoten sind verschiedene Zählgrößen. Wiederholte historische Bursts und exakte Kosten bleiben ohne damalige Population/Calls/Budgets nicht rekonstruierbar. Die verkürzte188340-Zeile ist korrigiert: Flags0 UND (Portal0 ODER RequestedXY=CurrentXY).

## P01/P03/P04/P05/P12: neue Audits übernommen

- **P01:** [APPROACH_NESTED_SEARCH](sem/FBCB9319/knowledge/APPROACH_NESTED_SEARCH.md) schließt tatsächliches Überschreiben des gemeinsamen Scratch samt fehlendem Rollback bei beiden Suchausgängen. Die abgeschlossene P02-Geometrie und ihre UI-Grenze stehen im Folgeabschnitt.
- **P03/P12:** [BUILDING_ATTACK_ORDER_OVERLAP](sem/FBCB9319/knowledge/BUILDING_ATTACK_ORDER_OVERLAP.md) belegt bedingte Doppeladmission und terminale Writes, ohne einen Gameplayfehler zu behaupten. Wall12055F ist einReturn1 bei effektivemApproachcount0 nach möglichen direkten Belagerungsbefehlen.
- **P04/P05:** [TARGET_CACHE_LIFECYCLE](sem/FBCB9319/knowledge/TARGET_CACHE_LIFECYCLE.md) schließt bekannte Snapshot-Filter, Erneuerungsphasen undInit-/Legacy-/Save-/Transferwege. Seed-Generatordomäne und vollständige Recordübernahme sind getrennt. Beliebige externe/indirekte Writer bleiben außerhalb der Aussage.
- Elternreview: neue Funktions-/Instruktionsbelege unabhängig gegen kanonischePE-Bytes geprüft; Capturefehler/Analyse-Pending/Pagination kontrolliert. [Kompakter Nachweis](sem/FBCB9319/binja/pathfinding-worklist-review.json).

## P10: verzögerte Gruppenidentität abgeschlossen

[TRIBE_ORDER_IDENTITY](sem/FBCB9319/knowledge/TRIBE_ORDER_IDENTITY.md) trennt Queue-/Quellspieleridentität, Gruppen-Slot/GlobalId und Angriffszielidentität. Der15-Byte-Payload bindet die Gruppe überSlot, ohne ursprünglicheGlobalId. Bekannte Allokation, Mitgliedschaftsprüfungen, Bereinigung undSlotfreigabe sind belegt. Ein tatsächlich verspätet auf eine Ersatzgruppe angewandter normaler Spielerauftrag ist damit nicht bewiesen.

## P02: Geometrie statisch abgeschlossen, UI-/Laufzeitgrenze benannt

[Geometrie-Folgeaudit](sem/FBCB9319/knowledge/APPROACH_NESTED_SEARCH.md#p02-follow-up-constructor-admissible-low-stair-contact-geometry-2026-12-13): Der native Einzelkachel-Erzeuger kann Boden8/Flags0 und niedrige Treppe24/Flags900 liefern. Die geprüften Richtungs-/Regionsregeln verbinden diese Flächen. Ein Paritätsmuster ergibt im Radius10 insgesamt441 Queuekoordinaten, darunter221 bzw220 Bodenstände mit je4 gültigen Feindkontakten:884 bzw880 Kontaktmöglichkeiten vor Kapazitätsbegrenzung. Daher liefern diese nativen Eingaberegeln keine allgemeine Grenze unter500. Eine zweite unabhängige Prüfung bestätigte Höhe, Richtungen, PCL, Owner-/Validatorbedingungen und Rechnung.

Die bisher fehlende kompatible Kontaktgeometrie ist damit auf Ebene der nativen Datenverträge belegt. Ein gewöhnlicher UI-Bauvorgang für das ganze Muster, eine reale Befehlsausführung, Häufigkeit auf Karten und sichtbare Spielfolgen wurden nicht bewiesen oder getestet. Insbesondere folgt aus Erreichen desProducer-Caps allein kein Crash. Die passende offene Grenze steht ausdrücklich im Audit; kein Mod wurde geändert.

## P11: Cursor-Radien und Fehlerpfad abgeschlossen

[BUILDING_CURSOR_RADII_FALLBACK](sem/FBCB9319/knowledge/BUILDING_CURSOR_RADII_FALLBACK.md) dokumentiert alle vorher fehlenden Typ-Radien samt Messpunkten. Die ältere pauschale Gebäudezentrum-Angabe ist präzisiert. Der mode5-Distanzfehlerpfad kann nach einer eigenen Mausdistanzprüfung Bodenangriffsfeedback liefern; erst ein akzeptierter Release erzeugt den bereits bekannten Move plusAttackHere-Auftrag. Distanzablehnung und gemeinsames Veto bleiben getrennt. Die vollständige Cursor-CFG wurde nicht erneut aufgebaut. Aktuelle Pathfinding-/Präsentationszusammenfassung und historische Nachträge sind konsistent ergänzt.
