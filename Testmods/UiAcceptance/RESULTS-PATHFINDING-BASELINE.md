# Pathfinding Baseline – Ingame-Läufe vom 14.12.2026

Die Einzelspielerserie 077 schloss mit **16 von 16 bestandenen Szenarien und
758 von 758 bestandenen Schritten** ab. Der Runner bestätigte die Wiederherstellung
des Hosts und das Ende des Spielprozesses. Das [Paketinventar](../../.work/a/grp-accept-run/077/identity.json)
enthält die verwendeten DLL-Hashes. Die Einzelspiele liefen auf inaktiven
Win32-Desktops. [Rückstellnachweis](../../.work/a/grp-accept-run/077/result.json)

| Testfrage | Szenario | Beobachtung |
|---|---|---|
| PF-T08 | Candidate Snapshot | 26/26 Schritte bestanden. Besitzer 1, Akteur 61/1088. In Tick 719/Phase 11 war der lebende Akteur gelistet. In Tick 720/Phase 12 blieb der tote Akteur gelistet. In Tick 769/Phase 61 war die alte Identität aus der Liste entfernt. Der Listenstand ist damit belegt. Die Auswahl des Ziels durch den nativen Verbraucher bleibt offen. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-baseline-candidate-snapshot_LogOutput.log) |
| PF-T11 / ABW-01 | Slotlose Leiterabwehr | 25/25 Schritte bestanden. Die ungestörte Kontrolle erreichte das Ziel. Der Kletterer 57/1371750 war in Tick 1243 an Leiter 55/1371729 gebunden. In Tick 1464 waren Leiter und Kletterer im Fallzustand. Die private Leiter war abgebaut, der Kletterer trug die Todesmarke bei vollen HP und der Verteidiger 56/1371749 blieb unbeschädigt. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-baseline-ladder-defense_LogOutput.log) |
| PF-T06 / PF-T10 | Gebäudeaufträge im Editor | 30/30 Schritte bestanden. Die positiven Gebäudeaufträge 36 und 9 trafen dieselbe Hütte in ihren getrennten Fällen (je 1000 → 965 HP). Der Turmfall zeigte den Bodencursor und verzeichnete zwei Geschosse. Die blockierten Fälle und der Bewegungsauftrag des ausgeschlossenen Ritters entsprachen den Prüfungen. Die internen Dispatcherschleifen und die vollständige Radiusmatrix waren außerhalb des Laufs. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-baseline-building-orders_LogOutput.log) |
| PF-T02 | Speerträger im Editor | 7/7 Schritte bestanden. Der Test erfasste Akteur 1/1 über 1.600 Ticks ohne Identitätsverlust. Weder ein Zustand AI110 noch ein vorgeschlagener AI110-Store trat auf. Der historische Ablauf blieb in diesem Kontrollfall unreproduziert. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-spearman-provenance_LogOutput.log) |
| PF-T17 | Bewegtes Ziel über Leiter, Einzelspieler | 26/26 Schritte bestanden. Verteidiger 74/1371751 betrat die Leiter, landete auf der Krone und lebte nach dem 300-Tick-Fenster noch. Vier Folgeaufträge nach der Landung wurden angenommen. Die genaue Zielzuweisung und ein Treffer mit 60.000 → 59.925 HP wurden beim selben Akteur bestätigt. Der Test begrenzte den weiteren Schaden danach. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-baseline-moving-target_LogOutput.log) |
| PF-T03 | Performance beim Angriff auf bewegte Ziele | 29/29 Schritte bestanden. Bei 2.501 Ausgewählten dauerte die erste Auftragsverarbeitung 7,501 ms mit Assassin als Anführer und 35,426 ms mit Begleiter als Anführer. Die drei bzw. zwei Folgeaufträge benötigten 46,359 ms bzw. 46,475 ms insgesamt. Der Treffernachweis war vorhanden. Es handelt sich um Laufzeiten dieses Aufbaus, ohne Zählung der inneren nativen Sucharbeit. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-moving-attack-perf_LogOutput.log) |
| PF-T03 / PF-T13 | Graben-Leiter-Angriff | 28/28 Schritte bestanden. Ein Einzelkämpfer und eine Gruppe aus 25 Kämpfern betraten den Graben und erzielten den Treffer am vorgesehenen Gebäude. Für 25 ausgewählte Einheiten gab es 25 Zuweisungen und 25 Pläne. Erster Dispatch im Einzeltest 98,720 ms, in der danach gestarteten Gruppe 19,149 ms. Die Reihenfolge und der fehlende gleichartige Wiederholungslauf begrenzen den Vergleich. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-moat-ladder-perf_LogOutput.log) |
| PF-T04 / PF-T17 | Angriffe auf bewegte und erhöhte Ziele | 41/41 Schritte bestanden. Die Variante mit regulärer Zielgesundheit zeigte denselben Verteidiger über den Leiterwechsel, vier angenommene Folgeaufträge und tatsächlichen Kronenschaden (15.000 → 14.925 HP). Das Szenario zeichnet die innere verschachtelte Assassin-Suche und deren Suchpuffer nicht auf. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-attack-unit-targets_LogOutput.log) |
| PF-T05 / PF-T12 | KI-eigene Gruppen im Karteneditor | 30/30 Schritte bestanden. Drei Bewegungs- und zwei Angriffsfälle für die KI-eigene Auswahl, Kontrollen für KI-Ruhe und die Rückstellung des aktiven Spielers waren erfolgreich. Die konkrete Mehrfachkontakt-Ausgabe des nativen Suchers wird dabei nicht gemessen. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-editor-groups_LogOutput.log) |
| PF-T07 / PF-T12 | Formation und Warteschlange | 67/67 Schritte bestanden. Dazu gehören die Formationsvarianten, Stoppen, Ersetzen, Tod, Teilen/Zusammenführen und Patrouillenkontrollen. Die Beobachtung belegt keine Neubelegung desselben Tribe-Slots mit noch ausstehendem Auftrag. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-queue-formation_LogOutput.log) |
| PF-T08 / PF-T10 / PF-T17 | Angriffsmatrix | 63/63 Schritte bestanden. Fünf Ziel-Lebensdauerfälle bestanden, darunter reguläre Slot-Neubelegung und Shift-Angriffe auf tote bzw. neu belegte Slots. Die G17-Diagnosen für Turm- und Torhausdächer lieferten ihre protokollierten Zustände. Diese Proben prüfen die sichtbaren Aufträge und Spielzustände. Die native Kandidatenlistennutzung wäre eine separate Beobachtung. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-attack-matrix_LogOutput.log) |
| PF-T09 / PF-T13 / PF-T14 | Tore, Assassinen und Truppen | 122/122 Schritte bestanden. Mit der Erreichbarkeitsregel schlossen die Eingang- und Umwegfälle. Das Tor blieb beim isolierten Gegner offen und schloss in der Gegenprobe. Der Assassin-Aufstieg wurde nach dem Laden korrekt fortgesetzt. Die Torprobe misst die Spielwirkung. Die interne Nutzung einzelner Paare im Reachability-Cache bleibt offen. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-gates-assassins-troops_LogOutput.log) |
| PF-T11 / PF-T14 | Editor-Leitern und Persistenz | 30/30 Schritte bestanden. Fünf angelegte Leitern wurden gespeichert und im Editor mit intakten nativen Routen wieder geladen. Die fünf Endpunktpaare erschienen anschließend im Gefecht als installierte slotlose Einträge. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-editor-ladders_LogOutput.log) |
| PF-T11 / PF-T12 / PF-T13 | Routenketten | 150/150 Schritte bestanden. Die vier GRP-05-Fälle `a-fight-ground-group`, `a-fight-ladder-single`, `a-fight-ladder-group` und `b-fight-ladder-single` waren erfolgreich. Hinzu kamen die vorgesehenen Mehrfachübergänge über Gräben, Leitern und Tore mit Bewegungs- und Gruppenprüfungen. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-route-chains_LogOutput.log) |
| PF-T11 | 750 Einheiten und auf der Karte angelegte Leitern | 38/38 Schritte bestanden. Je drei Massenbefehle im Editor und im Gefecht erreichten den vorgesehenen Prüfschluss, einschließlich Wiederholung und doppeltem Mauerring. Im Gefecht waren die Überlauffälle am Leiterfuß aktiv. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-mass-authored-ladders_LogOutput.log) |
| PF-T12 / PF-T14 | Gruppenpatrouillen | 46/46 Schritte bestanden. Die Fälle mit bereits laufenden bzw. wartenden Aufträgen sowie Speichern, Wiederladen und Prüfung der Patrouille bestanden. [Log](../../.work/a/grp-accept-run/077/grp-SP-pathfinding-group-patrol_LogOutput.log) |

## Zwei-PC-Multiplayer

Im Paarlauf 234 bestätigten beide Spiele den echten Multiplayer-Modus. Host
18/18 und Client 10/10 Schritte bestanden. Beide protokollierten in der Kontrolle
Verteidiger 26/1371674 mit Landung bei Tick 806. Im Angriff landete Verteidiger
52/1371704 auf beiden PCs bei Tick 1316. Beide erfassten den Treffer und vier
angenommene Folgeaufträge bei Abschluss in Tick 1360. Die bisherigen
Einzelspielertests mit verlängertem Zielschutz und der reguläre Paarlauf sind
getrennte Testvarianten. [Host-Log](../../.work/a/paired/234/host.log)
[Client-Log](../../.work/a/paired/234/client.log)

Der Vergleich bestätigte beide gemeinsamen Beobachtungen. Pakete,
Einstellungen und Spielstände wurden auf beiden PCs verifiziert
wiederhergestellt. [Paarergebnis](../../.work/a/paired/234/result.json)

## Oberflächen und Gefahren

| Testfrage | Szenario | Beobachtung |
|---|---|---|
| PF-T13 | Oberflächenmatrix | Bestanden. Im geschlossenen Ring blieb der berittene Beduine ohne angenommenen Weg. Der Speerträger erhielt als Fußkontrolle einen Weg mit erhöhtem Abschnitt und traf am Ziel ein. [Log](../../.work/a/pf-baseline-followup/001/surface-matrix/ded2dc64167d/LogOutput.log) |
| PF-T13 | Oberflächenmatrix, schnelle Einzelwege aus | Bestanden. Der Gruppenpfad und die Kontrollen im geschlossenen Ring erfüllten ihre Weg- und Ankunftserwartungen bei deaktivierter Einzelbeschleunigung. [Log](../../.work/a/pf-baseline-followup/001/surface-groups-no-singles/ecc6c424e822/LogOutput.log) |
| PF-T13 | Routenform am Boden | Bestanden. Ein Einzel- und ein Gruppenauftrag ergaben jeweils 45 Pfadschritte mit 7 Richtungswechseln. Beide Einheiten trafen an ihren vorgesehenen Endkacheln ein. [Log](../../.work/a/pf-baseline-followup/001/ground-route-shape/5bcacc9bc0d9/LogOutput.log) |
| PF-T13 / PF-T14 | Natürlicher Routenkorridor im geladenen Spielstand | Bestanden. Arbeiter 1083/8631 nahm die neue Tätigkeit für Hof 1167/12597 auf. Seine frische Route hatte 273 Schritte, mit maximal 11,206 Kacheln Abweichung im geprüften Teilstück. Der Test beobachtete die natürliche Auftragsvergabe und den erzeugten Weg. Die erzwungenen Speerträger-Vergleiche bestanden auch die Ankunftsprüfung. [Log](../../.work/a/pf-baseline-followup/001/natural-route-corridor/0fef48190a1c/LogOutput.log) |
| PF-T15 | Feuer-/Pestmatrix | Fehlgeschlagen bei der Testbereinigung. Feuer- und Pestflucht bestanden. Im dritten Fall begann das begrenzte Warten in Tick 1910 und endete bei noch aktivem Feuer in Tick 1992 wie vorgesehen. Danach meldete die Prüfung `Original movement case bytes were not restored`. Die vier folgenden Fälle wurden separat angesetzt. Die Paket- und Einstellungsrückstellung des Runners war erfolgreich. [Log](../../.work/a/pf-baseline-followup/001/hazard-matrix/e6441e4df953/LogOutput.log) |
| PF-T15 | Unbegrenztes Warten vor Feuer | Bestanden. Der Soldat ging nach Ende der Gefahr weiter, kam an und der Test stellte den ursprünglichen Zustand wieder her. [Log](../../.work/a/pf-baseline-followup/001/fire-wait-unlimited/040f77202afd/LogOutput.log) |
| PF-T15 | Begrenztes Warten vor Pest | Bestanden. Der Soldat brach den Weg in Tick 224 bei noch aktiver Gefahr ab. Die Bereinigung bestand. [Log](../../.work/a/pf-baseline-followup/001/plague-wait-bounded/fd3ebe2df20a/LogOutput.log) |
| PF-T15 | Unbegrenztes Warten vor Pest | Bestanden. Nach Ende der Gefahr setzte der Soldat den Weg fort und kam an. Die Bereinigung bestand. [Log](../../.work/a/pf-baseline-followup/001/plague-wait-unlimited/682c994a415d/LogOutput.log) |
| PF-T15 | Pestimmuner Lord | Bestanden. Der immune Lord überquerte die Pestfläche, während der Kontrollsoldat vor der Sperre wartete. Die Bereinigung bestand. [Log](../../.work/a/pf-baseline-followup/001/plague-immune-crossing/06c7b3230c46/LogOutput.log) |
| PF-T15 | Begrenztes Warten vor Feuer, frisches Gefecht | Bestanden. Der Soldat brach den Weg in Tick 232 bei noch aktiver Gefahr ab. Dieselbe Rückstellprüfung bestand hier. Die Wiederholung prüfte ausdrücklich den Unterschied zur gemeinsamen Fallfolge. [Log](../../.work/a/pf-baseline-followup/001/fire-wait-bounded/083653d5c860/LogOutput.log) |

Die Gefahrenläufe aktivieren Optionen vorübergehend im Testmod. Sie belegen
die beobachteten Zustände in der Diagnosewelt. Alle sieben Fälle haben einen
bestätigten Verhaltensnachweis. Die gemeinsame Fallfolge behält ihren
Fehlstatus wegen der Rückstellprüfung nach dem dritten Fall. Die genaue
Abweichung der serialisierten Zustände wurde im Lauf nicht protokolliert.
[Rückstellung der Spezialserie](../../.work/a/pf-baseline-followup/001/specialized-result-run2.json)
[Rückstellung der vier Einzeltests](../../.work/a/pf-baseline-followup/001/hazard-result-remaining.json)
[Rückstellung der Feuer-Gegenprobe](../../.work/a/pf-baseline-followup/001/fire-wait-bounded-driver.log)

## Offene Laufzeitfragen

- PF-T01: Für den Richtungsbyte-Writer fehlt eine Aufzeichnung des tatsächlichen Schreibbefehls.
- PF-T02: Der erste Übergang nach AI110 und sein Aufrufer bleiben offen.
- PF-T03–PF-T06: Innere Sucharbeit, verschachtelter Assassin-Suchpuffer, native Mehrfachkontakt-Ausgabe sowie beide Dispatcherschleifen und der Siege-Kontrollfall brauchen eigene Beobachter bzw. Aufbauten.
- PF-T07 und PF-T16: Für Warteschlange und Tribe-Slot fehlt eine belegte reguläre Neubelegung im relevanten Zeitfenster. Für Portaltypen 5/7 fehlt ein echter Datensatz oder Erzeuger.
- PF-T08–PF-T10: Nutzung der Kandidatenliste und des Reachability-Caches durch die jeweiligen Verbraucher sowie die vollständige Cursor-Radiusmatrix sind offen.
- PF-T11–PF-T15: Die Einzelergebnisse oben decken die genannten Geometrien und Modi ab. Weitere Belegungs-, Auswahl-, Profil-, Persistenz- und Gefahrenkombinationen bleiben im Vorbereitungskatalog aufgeführt.
