# Pathfinding: vorgemerkte Ingame-Tests

Die ausgeführten Tests stehen im [Ingame-Ergebnisprotokoll](../../Testmods/UiAcceptance/RESULTS-PATHFINDING-BASELINE.md). Die Fragen unten beschreiben den vorgesehenen Nachweis und seine Grenzen.

Stand: 14.12.2026. **Planung und teilweise Codevorbereitung; kein Test dieses Dokuments wurde in diesem Auftrag gestartet.** Der Nutzer bevorzugt Offline-Auswertung und erlaubt Spieltests erst später. Die [Analyse-Arbeitsliste](PATHFINDING_WORKLIST.md) und die verlinkten Audits enthalten den bereits belegten Stand. Diese Datei ist kein Vanilla-Nachweis und keine Behauptung, dass alle genannten Mods fehlerhaft sind.

Die Liste sammelt die Laufzeitfragen dieses Baseline-Auftrags und einschlägige noch offene Pathfinding-Abnahmen. Historische Abnahmen können inzwischen überholt sein: vor einem späteren Lauf aktuellen Quell-/Paketstand, [Anforderungen](../../Pathfinding/Anforderungen.md), vorhandene Szenarien und Belege abgleichen. Bereits bewiesene statische Verträge nicht erneut durch einen Spieltest beweisen wollen. Historische Ursachen und neue Reproduktionen getrennt halten: ein neuer Lauf kann einen Mechanismus zeigen, aber einen nicht aufgezeichneten alten Ablauf nicht rückwirkend identifizieren.

## Vorgehen: offline zuerst

1. Vorhandene Logs, Save-/Map-Dateien, Git-Quellen und gespeicherte Zustandsdaten auswerten. Hashes, Lebensdauer und Identitäten zuordnen. Bisherige Erfolge mit ihrem tatsächlichen Umfang anerkennen.
2. Noch offene Formeln, Zweige, Datenverträge und Geometrie statisch mit Binary Ninja und kanonischen Bytes schließen. Dateiformate und vorhandene Datensätze offline lesen; keine Live-Prozessabfrage und kein Spielstart für diesen Auftrag.
3. Nur die danach fehlende Laufzeitfrage testen. Ausgangslage selbst festlegen und nachweisen. Unpassende Fixture, vorzeitig gestorbenes Ziel oder fehlende Diagnose sind kein Gegenbeweis.
4. Für jeden Lauf Quelle/Branch/Commit beziehungsweise Arbeitsstand, native/managed Identität, tatsächlich geladene Pakete, Save/Map-Hash, Settings, Session/Peers, Eingaben und kompakte Rohbelege aufbewahren. Beobachtung, Fehler und Erfolg getrennt klassifizieren; fehlende Reproduktion bleibt unentschieden.

Spätere Ausführung folgt [AutomatisierungTest.md](../../AutomatisierungTest.md), [Hintergrundtest-Regeln](../../AGENTS/shell-windows.md#spieltests-im-hintergrund-ohne-störung-des-nutzers), [Performance](../../AGENTS/performance.md) und bei Bedarf [Multiplayer](../../AGENTS/multiplayer-network.md). Vorhandene Testmods/UiAcceptance/PerfProbe verwenden, neue Szenarien gegebenenfalls in einem eigenen Testmod. Keine Tests in Hauptmods einbauen. Eingabegeräte-Freigabe, gesicherte Einstellungen/Spielstände, störungsarmer Start und anschließende Wiederherstellung beim späteren Testauftrag konkret prüfen. Diese Vormerkliste startet weder Runner noch Client-Wächter.

## Übersicht

Status aller Einträge: **vorgemerkt, jetzt nicht ausführen**. „Bedingt“ bezeichnet einen Test, dessen gültiger Ausgangsfall erst offline gefunden werden muss.

| ID | Priorität | Frage | Bezug |
|---|---|---|---|
| PF-T01 | Hoch | Welcher tatsächliche Writer ändert Richtungsbytes ohne Kachelmeldung? | P13 |
| PF-T02 | Hoch | Welcher erste Übergang versetzt einen gesunden Speerträger nach AI110? | P15 |
| PF-T03 | Hoch | Welche aktuellen KI-Befehle und Suchaufrufe verursachen die langen Simulationsschritte? | P16 |
| PF-T04 | Hoch | Welche Spielauswirkung hat die verschachtelte Assassin-Suche im Angriffsflood? | P01 |
| PF-T05 | Hoch, großer Fall bedingt | Sind Mehrfachkontakte über reguläre Gelände-/Mauererzeugung erreichbar und wie werden die Ergebnisse verwendet? | P02 |
| PF-T06 | Hoch | Was folgt im Spiel aus der bedingten Feuer-/Anlaufüberlappung bei Befehl36? | P03/P12 |
| PF-T07 | Mittel, bedingt | Überlebt ein regulär eingereihter Auftrag Gruppenfreigabe und Slot-Neubelegung? | P10 |
| PF-T08 | Mittel | Wie wirkt die zeitversetzte Kandidatenlisten-Erneuerung auf tatsächliche Zielaufnahme? | P04/P05 |
| PF-T09 | Mittel | Wird ein Reachability-Paar nach einer realen Topologieänderung vor dem nächsten Reset wieder benutzt? | P06 |
| PF-T10 | Hoch | Stimmen sichtbarer Cursor, Messpunkt, Fallback und wirklich gesendeter Befehl überein? | P11 |
| PF-T11 | Hoch | Slotlose/native Leitern: Bewegung, Verteidigung, Belegung und Welt-Restore | bestehende Mod-Abnahmen |
| PF-T12 | Hoch | Shift/Stop/Patrouille und bereits kämpfende Gruppenmitglieder | bestehende Mod-Abnahmen |
| PF-T13 | Mittel | Tatsächlich durchlaufene Höhen-, Graben- und Geländeschritte samt rollenabhängigen Nacharbeiten | bestehende Mod-Abnahmen |
| PF-T14 | Hoch | Save/Load, Editor und echter Zweirechner-MP für die relevanten Wegfindungsfälle | übergreifend |
| PF-T15 | Mittel, bedingt | Feuer/Pest und zulässige Kombinationen mit Wegfindungsfunktionen | bestehende Mod-Abnahmen |
| PF-T16 | Niedrig, bedingt | Reale Portalrecords der Typen5/7: Existenz und tatsächliche Verwendung | P14 |
| PF-T17 | Hoch | Angriffsfortsetzung bei bewegtem Ziel über einen Leiter-/PCL-Übergang | aktuelle Anforderungen |

## PF-T01: Richtungsbyte-Writer

- **Vorher offline:** bekannte Writer und Aufrufer aus [DIRECTION_FINALIZATION](sem/FBCB9319/knowledge/DIRECTION_FINALIZATION.md) abgleichen; alte Beobachtung F1→F5 und Herkunft des damaligen Bytewächters prüfen. Eine spätere Bytekopie allein enthält keine Writer-Identität.
- **Späterer Ausgangsfall:** kleiner bestimmter Tor-/Mauerabschnitt; Öffnen/Schließen, Umbau und Reparatur getrennt. Beobachtete Kachel sowie Nachbarn mit Richtung, Höhe, Flags, Gebäude-/Portalidentität und Tick vor/nach Änderung erfassen. Falls für den wirklichen Writer eine zusätzliche native Diagnose nötig ist, erst dessen konkreten Vertrag auditieren.
- **Abschluss:** tatsächlichen Store beziehungsweise eindeutig zugeordneten Writer-Aufruf samt Vorherzustand belegen; Meldung und nachfolgende Cache-Erneuerung zuordnen. Ein reiner Zeitvergleich liefert keine eindeutige Schreibursache.

## PF-T02: gesunder Speerträger und AI110

- **Vorher offline:** [UNIT_LOAD_PLACEMENT_CONTRACTS](sem/FBCB9319/knowledge/UNIT_LOAD_PLACEMENT_CONTRACTS.md) und die erhaltenen Run013-Metadaten/Runner sowie den Sekundäraudit prüfen; der ursprüngliche Run013-Rohtrace fehlt weiterhin. Alte Fixture-Quellen sind ohne Paketidentität kein Beweis des tatsächlich ausgeführten Beobachters.
- **Späterer Ausgangsfall:** neue kontrollierte Einheit mit stabiler Slot-/GlobalId; Spawn, Initialisierung, erster Laufauftrag und eventueller Zustandswechsel durchgehend verfolgen. Vor dem ersten AI110: PCL, Kachelflags/Höhe, Erstellungsalter, Retry, Selectable/Killed, AI/ResumeAI, Auftrag, Tribe/Global, HP und auslösenden Aufrufer sichern.
- **Abschluss:** den ersten Eintritt und den anschließenden terminalen Ablauf für dieselbe Identität erklären. Nur Lösch-Pre plus volle HP reicht nicht. Keine alte historische Ursache behaupten, wenn lediglich eine neue Variante reproduziert wurde.

## PF-T03: KI-Lag und tatsächliche Sucharbeit

- **Vorher offline:** vorhandene Logintervalle, Phasen und Unwindfragmente aus [SIM_TICK_SPIKE_PATHING](sem/FBCB9319/knowledge/SIM_TICK_SPIKE_PATHING.md) auswerten. Überlappende Frame-/Lock-/Tickfenster nicht addieren; Stichproben sind keine Aufruf- oder Knotenzähler.
- **Späterer Ausgangsfall:** identischer Save/Settings/Speed für Basis und relevanten aktuellen Modstand, zunächst ohne aufwendige Diagnose; für Kostenvergleiche abwechselnde Läufe. Danach gezielt einzelne Bursts mit Simulationsaufruf-ID, KI-Spieler/Phase, Tribe-/Memberidentitäten, Ziel/Formation, tatsächlichen Suchstarts/-fortsetzungen, Budgetverbrauch und Rekonstruktionsfehlern korrelieren. Lade-/Warmup-/Pausephasen trennen.
- **Abschluss:** konkrete langsame Aufrufe erklären und Mess-/Sampler-Eigenkosten benennen. Keine universelle 200-Tick- oder Sekundenkadenz aus einer historischen Messung ableiten; Ticks/s allein trennt Overhead und geändertes Spielverhalten nicht.

## PF-T04: verschachtelte Assassin-Suche

- **Vorher offline:** [APPROACH_NESTED_SEARCH](sem/FBCB9319/knowledge/APPROACH_NESTED_SEARCH.md) liefert Speicherwirkung und beide Rückwege. Prüfen, ob ein vorhandener Map-/Zustandsdatensatz die echte verschachtelte Branch zulässt.
- **Späterer Ausgangsfall:** Assassin-Gruppe, tatsächlicher Unit-Angriff mit abweichenden Komponenten und innerem Suchaufruf; Cache-Treffer, initialisierter Sucherfolg und initialisierter Suchfehlschlag getrennt. Generation, Head/Tail, Queue-/Stamp-Zuordnung und fertige Kontakte vor/nach Rückkehr aufzeichnen.
- **Abschluss:** erreichbare Befehlskette und konkrete Folgen für Aufnahme, Route und Zielkontakt zeigen. Der bekannte Scratch-Write allein beweist weder einen Hänger noch einen beobachteten Spielfehler.

## PF-T05: Mauer-/Treppenkontakte

- **Vorher offline:** Konstruktorbedingungen, Richtungen/PCL und Kapazitätsvertrag prüfen. Die belegte Konstruktor-Geometrie ist nicht automatisch ein gewöhnlicher kompletter UI-Bauvorgang.
- **Späterer Ausgangsfall:** zuerst kleiner regulär erzeugter Abschnitt mit zwei gleichzeitig gültigen Kontakten an einem Stand. Erzeugungsweg, Owner/Team, Gebäudelayer, Queue und ausgegebene Records erfassen. Einen großen Kapazitätsfall erst aufnehmen, wenn eine reguläre Erzeugung des vollständigen Musters belegt ist; keine künstlich überschriebenen Native-Arrays als normale Partie werten.
- **Abschluss:** mehrfache Kontaktaufnahme und anschließende Auswahl/Bewegung anhand der gleichen Records erklären. Producer-Cap, spätere Sentinel-Verwendung und sichtbares Verhalten getrennt bewerten; ein Absturz ist kein erforderliches Erfolgskriterium.

## PF-T06: Gebäudeangriff mit Befehl36

- **Vorher offline:** [BUILDING_ATTACK_ORDER_OVERLAP](sem/FBCB9319/knowledge/BUILDING_ATTACK_ORDER_OVERLAP.md) sowie Cursor-Fallback prüfen. Ein direkter Dispatcherfall und die Erzeugbarkeit durch eine echte Eingabe sind verschiedene Fragen.
- **Späterer Ausgangsfall:** gemischte Gruppe aus Fern- und Nahkämpfern; Tor/Turm sowie gewöhnliches Gebäude als Kontrolle; Mitgliedsreihenfolge und nichtleere Anlaufliste festhalten. Zuerst den tatsächlich erzeugten Payload-Befehl feststellen. Falls der Cursor stattdessen einen Bodenangriff sendet, diesen Fall nicht als Befehl36 ausgeben.
- **Abschluss:** beide Schleifen, terminale Auftrags-/Ziel-/Bewegungsfelder und nachfolgendes Laufen/Feuern/Schaden zuordnen. Routenerfolg und -fehler getrennt; ignorierter Rückgabewert allein ist kein bewiesener Gameplayfehler.
- **Zusätzliche P12-Wall-Kontrolle:** voll bemannte Belagerungsgruppe ohne normalen Anlaufbedarf. Direkten Wandauftrag23, effektiven Anlaufcount0 und Dispatcherreturn1 ohne nachfolgende Kandidatenerzeugung erfassen; anschließend tatsächliche Zielaufnahme/Angriff/Schaden beobachten. Dispatchererfolg und realer Angriff sind getrennte Ergebnisse.

## PF-T07: verzögerter Auftrag und Tribe-Slot

- **Vorher offline:** [TRIBE_ORDER_IDENTITY](sem/FBCB9319/knowledge/TRIBE_ORDER_IDENTITY.md), Queue-Reihenfolge und reale Slot-Lebensdauer auswerten. Erst normale Verzögerungs-/Freigabesequenzen prüfen.
- **Späterer Ausgangsfall:** tatsächlich eingereihter gewöhnlicher Auftrag, danach reguläre Gruppenänderung/-auflösung und gegebenenfalls echte Wiederverwendung desselben Slots. Queue-/Absender-/Ausführungskennung sowie alte/neue Tribe-GlobalId protokollieren; keine willkürlichen Rohpakete oder direkt umgeschriebenen Gruppenfelder als Reproduktion ausgeben.
- **Abschluss:** entweder reale Weiterleitung an eine neue Identität zeigen oder im getesteten Ablauf die verhindernde Reihenfolge erklären. Eine erfolglose Reproduktion beweist keine universelle Unmöglichkeit.

## PF-T08/PF-T09: Cache-Gültigkeit im echten Ablauf

- **Vorher offline:** [TARGET_CACHE_LIFECYCLE](sem/FBCB9319/knowledge/TARGET_CACHE_LIFECYCLE.md) und [PATH_SEARCH_STATE_LIFETIME](sem/FBCB9319/knowledge/PATH_SEARCH_STATE_LIFETIME.md) sind die Verträge. Vorhandene Snapshot-/Save-Daten bevorzugen; 15-Bit-Spawnwerte nicht pauschal für transportierte Seeds voraussetzen.
- **PF-T08 später:** Spawn/Tod, Mount-/Besitzer-/Teamwechsel einzeln zwischen echten Listenrebuilds auslösen; Liste/Count/Globals, Schedulerphase, Live-Position und tatsächliche Zielannahme beobachten. Zeitpunkt und laufende Identität müssen zusammenpassen.
- **PF-T09 später:** erreichbare/unzugängliche PCL-Paare mit natürlicher Tor-/Geländeänderung prüfen; Flagreset, lazy Initialisierung, Treffer/Miss und nächste reale Anfrage im gleichen Simulationsablauf zuordnen.
- **Abschluss:** tatsächlich genutzten alten/neuen Zustand belegen und Auswirkung beschreiben. Fehlende Sofortinvalidierung ist nicht ohne weiteres ein fehlerhaftes Suchergebnis.

## PF-T10: Cursor, Reichweite und tatsächlicher Auftrag

- **Vorher offline:** Tabellen, Messpunkte und Gleichheitsgrenzen aus [BUILDING_CURSOR_RADII_FALLBACK](sem/FBCB9319/knowledge/BUILDING_CURSOR_RADII_FALLBACK.md) auswerten. Erwartete Werte aus dem Originalvertrag ableiten, nicht aus einer nachgeschriebenen Annahme.
- **Späterer Ausgangsfall:** feste Repräsentantentypen, unterschiedliche reale Footprints, Tor/Turm/gewöhnliches Gebäude; Positionen direkt unter, auf und über der relevanten Grenze. Mode1/Mode5, Maus-Tile, Begin versus Mittelpunkt und gemeinsames Veto getrennt. Bild, Feedback-Detail und tatsächlich erzeugten Auftrag zusammen erfassen.
- **Abschluss:** Building- versus Ground-Fallback und Move+AttackHere-Folge belegen. Ein positiver nativer Probeaufruf ersetzt weder echte Eingabe-/Releaseprüfung noch sichtbare Darstellung.

## PF-T11–PF-T15/PF-T17: Abnahmen der aktuellen Mods

Diese Einträge verweisen auf lebende Anforderungen statt einen alten Offenstatus unveränderlich festzuschreiben. Vor Ausführung bereits vorhandene Erfolge/Standänderungen berücksichtigen und passende Szenarien wiederverwenden.

- **PF-T11 Leitern:** [Anforderungen](../../Pathfinding/Anforderungen.md) und [Mod-Zusammenfassung](sem/FBCB9319/knowledge/mods/pathing.md) abgleichen: native/slotlose Leitern, Gruppen ohne verbesserte manuelle Befehle, KI/Verteidigung, mehr als eine volle Leiter, gespeicherte/native Teilnehmer und Editor-Restore. Die aktuellen Anforderungen führen bereits bestandene SP-Abnahmen047/048 für manuelle/Editor-Leitern und Routenketten (048:150 Schritte); diese nicht pauschal als ungetestet behandeln. Offen bleiben gezielt ABW-01/Verteidigung, die tatsächlich noch unbelegten Vollbelegungs-/nativen Teilnehmer-/Save-/MP-Fälle und begründete Regressionen. Abschluss an realen Teilnehmern, physischem Auf-/Abstieg und anschließender Route festmachen, nicht allein an Cursor/PCL.
- **PF-T12 Aufträge:** offene Shift-/Stop-/Auswahlwechsel-/Split-Merge-/Patrouillenfälle sowie GRP-05 für kämpfende Mitglieder übernehmen. Vor und nach Kampf/Stop Auswahl, Tribeidentität, Queue, Auftrag und spätere Zielankunft prüfen; ausgeschlossene Mitglieder als eigene Erwartung führen.
- **PF-T13 Gelände/Rollen:** [OfflineImplementation](../../Pathfinding/Findings/OfflineImplementation.md) und relevante Rettungs-Abnahme abgleichen. Echte Höhenübergänge, Graben-/Ufer-/Brückenbewegung, große Profile, Verzögerung und Save-Restore; bei Arbeitern benötigte Job-/Stair-Postprozessoren prüfen. Erfolgreicher Route-Return ist keine physische Ankunft und kein fortgesetzter Produktionszyklus.
- **PF-T14 Persistenz/MP:** die tatsächlich betroffenen Fälle speichern/laden und im Editor sowie echten Host-/Clientspiel prüfen. Datenstände und Tickverlauf vergleichen, lokale Anzeige von gemeinsamem Zustand trennen. Client-Erreichbarkeit, Artefakte und Regeln zum Teststart erst beim späteren Auftrag klären; jetzt weder Verbindung noch Wächter starten. Vergleichsläufe mit identischen Paketen/Settings und nachgewiesenen menschlichen Peers.
- **PF-T15 Gefahren/Kombinationen:** offene gültige Kombinationsmatrix und reale Höhenfälle für Feuer/Pest aus aktuellen Anforderungen übernehmen. Bestehende Produktfreigaben beachten; gesperrte produktive Funktionen nicht als normale Variante freischalten. Normale Basis, freigegebene Modvariante und isolierte Testdiagnose getrennt auswerten.
- **PF-T17 Ziel über Komponentengrenze:** die noch offene Fortsetzung aus den aktuellen Anforderungen gezielt wiederholen. Verteidigeridentität muss bis nach dem Leiter-/PCL-Wechsel erhalten und lebend bleiben; Erstauftrag, jede Fortsetzung, Positionsvorhersage, Kontakt und Schaden derselben Identität nachweisen. Vorzeitiger Ziel-Tod erklärt keine fehlende oder erfolgreiche Verfolgung. Erst tragfähiger SP-Nachweis, dann passender MP-Fall. Ergänzende G17-Kontrollen für stehende Ziele auf Turm-/Torhausdächern getrennt vom bereits bestätigten Keepdach-Fall (Lauf053) führen: native Höhen-/Kontaktregeln und aktuelle Modgrenze festhalten, ohne daraus ungefragt eine Funktionserweiterung abzuleiten.

## PF-T16: Portaltypen5/7 nur mit realer Ausgangsevidenz

Zuerst vorhandene Maps/Saves, alte Programmstände und historische Quellen offline auswerten. Falls ein wirklich vorhandener Record beziehungsweise Creator gefunden wird, später dessen Lebensdauer, Owner/Identität, Refresh und reale Querung im passenden Programmstand beobachten. Ein künstlich eingesetzter Typwert beweist weder einen normalen Creator noch die historische Bedeutung. Ohne solchen Ausgangsbeleg bleibt dies ein bedingter Untersuchungswunsch, kein zwingender Spieltest und keine Aufforderung, beliebige Legacy-Zustände zu erzeugen.

## Pflege und spätere Ergebnisablage

Vorbereitung vom 14.12.2026: [Testcode, Methodenwahl und Offline-Prüfungen](../../Testmods/UiAcceptance/TESTING-PATHFINDING-BASELINE.md) sowie [Zuordnung aller 17 Fragen](../../Testmods/UiAcceptance/pathfinding-baseline-tests.json). Drei gezielte Szenarien für Speerträger-Provenienz, Gebäude-/Cursor-Aufträge und geschützte Zielverfolgung ergänzt; vorhandene Szenarien wiederverwendet. Mehrere Fragen brauchen weiterhin zusätzliche native Beobachtung oder einen echten Ausgangsfall. „Vorbereitet“ bedeutet ausdrücklich keinen Spielnachweis; kein Spieltest wurde in diesem Vorbereitungsauftrag gestartet.

Zu einem späteren Lauf Test-ID, tatsächliche Voraussetzungen, Szenario-/Laufpfad, Versionen, Ergebnis und offene Grenze nachtragen. Status unterscheiden: geplant, vorbereitet, ausgeführt/auswertbar, bestanden, bestätigter Fehler, nicht reproduziert, ungeeignete Ausgangslage. Native neue Fakten in den passenden Vanilla-Audit übernehmen; Mod-Abnahmen getrennt in Mod-/Testdokumentation pflegen. Die historischen Originalbelege unverändert erhalten.
