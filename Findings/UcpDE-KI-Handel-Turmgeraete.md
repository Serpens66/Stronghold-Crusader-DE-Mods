# K16 und K52 · Verkauf, Wiederaufbau und Turmgeräte

Die beiden Optionen in BugfixesAndQoL sind auf `ucpde_public` standardmäßig aus. Der Host legt sie vor dem Spiel fest. Die [Übersicht](UcpDE-Integration.md) ordnet sie den übrigen Versuchen zu.

## K16 · KI-Verkaufsreserven

Die Option `AiReserves` setzt den Schutz gegen übermäßige KI-Einkäufe voraus. Der zusätzliche Werkstatteinkauf bleibt unabhängig schaltbar. [SaleReserves.cs](../BugfixesAndQoL/src/AI/Market/SaleReserves.cs) registriert einen Beitrag beim Verkaufsdienst von APIShared. Das vermeidet einen zweiten Eingriff an der Verkaufsstelle.

- Die KI ermittelt aus dem AIV den höchsten aktuellen Steinpreis eines noch fehlenden Turms. Auch ein als gebaut geführter, inzwischen zerstörter Turm zählt. Ein vorhandener intakter Turm am Ziel nimmt den Bedarf wieder aus der Rechnung. Die Reserve wächst nicht mit der Zahl späterer Türme.
- Für Holz, Eisen, Weizen, Mehl, Hopfen und Bier gilt das Ziel der aktiven Verbraucher. Bei einer stillgelegten Werkstatt entfällt ihr Anteil. Eine höhere vorhandene Reserve bleibt erhalten.
- Der Schutz gilt für die benötigte Menge. Es gibt keine Sperrfrist auf sämtliche gekauften Waren. Ein wieder freier Überschuss darf verkauft werden. Unter 200 Gold, bei sehr geringer Beliebtheit, im letzten Gefecht, bei Holznot oder ausdrücklichem Komplettverkauf greift die zusätzliche Rücklage nicht.
- [WorkshopTrade.cs](../BugfixesAndQoL/src/AI/Market/WorkshopTrade.cs) lässt offene Aufträge vorgehen. Sonst hat der fehlende Stein Vorrang vor zusätzlichen Werkstatteinkäufen. Die KI prüft Einzelpreis und Paketpreis und behält mindestens 200 Gold oder die höhere Lordreserve. Der Auftrag existiert nur während der Kaufentscheidung. Auch bei einer Teillieferung zählt beim nächsten Versuch der tatsächliche Vorrat.

Bei 40 Stein Baukosten, zwei Steinen im Lager, 300 Gold, 250 Gold Mindestreserve und einem angenommenen Einzelpreis von sieben Gold wären zunächst sieben Steine bezahlbar. Die neun Steine im Lager bleiben geschützt. Für weitere Käufe muss wieder genug Geld da sein.

## K52 · Mehr KI-Turmgeräte

[Die Erweiterung](../BugfixesAndQoL/src/AI/Fixes/AiTowerEngines.cs) nutzt die zusätzlichen Planplätze sechs bis zehn für Mangonellen und Ballisten. Plätze eins bis fünf bleiben unter Kontrolle des Spiels. Die Bauplätze für Bodenmaschinen mit Zelten und eigener Fertigstellung sind ausgenommen. BuildingLimit nimmt KI-Spieler ausdrücklich von seiner Platzierungsregel aus. Hier gelten die Zahl der geplanten Plätze, höchstens zehn je Art, und ein Gerät pro Dach für die Zusatzkäufe.

Das Ziel muss ein aufrechtes, erhöhtes Dach eines eigenen großen Turms sein. Die ersten fünf Positionen beider Arten haben Vorrang. Bei doppelten Zusatzpositionen entscheidet die Reihenfolge der Geräteart und dann die Position. Bestehende Geräte werden über die aktuelle Dachbelegung wiedererkannt. Fremde oder andere Geräte blockieren einen Kauf.

Die KI prüft pro Tick höchstens einen Zusatzplatz für einen Spieler. Ein Platz kommt alle 80 Ticks an die Reihe. Die Kaufverzögerung des Lords bestimmt die periodischen Kaufgelegenheiten. Das unterscheidet sich vom fortlaufenden Zähler der ersten fünf Plätze. Ein gerade wieder aufgebauter Turm kann bei der nächsten Gelegenheit schon berücksichtigt werden. Seit dem [gemeinsamen Belagerungstest mit K55](UcpDE-KI-Belagerung.md) prüft der Zusatzdurchlauf bei jedem Umlauf zuerst freie Ingenieure auf demselben Dach. Die reguläre Suche läuft weiterhin alle 40 Umläufe.

Beim Aufruf der originalen Geräteverwaltung ist genau ein Planplatz sichtbar. Die ursprüngliche Zeile, das Ziel und alle vier Anzahlen werden im `finally` wiederhergestellt. Damit bleibt die Grenze des nativen Zustandsfelds gewahrt. Der reguläre Spielstand enthält Plan und Geräte, eine zweite Liste von Gerätekennungen entfällt.

## Prüfaufbau

[MP-engines-host](../Testmods/MultiplayerAcceptance/scenarios/MP-engines-host.json) verwendet die Karte 4spielerkarte.map, feste Startplätze, zwei Menschen und einen KI-Lord. [Die Testlogik](../Testmods/MultiplayerAcceptance/src/PairedAutoTowerSteps.cs) ergänzt das DoNothing-AIV um zwei benachbarte große Türme. Markt und Ingenieursgilde entstehen auf geprüften freien Flächen mit Anschluss an den Bergfried. Die Test-KI hat eine Geräteverzögerung von einem Durchlauf, damit die erste Balliste sicher vor der letzten Verteidigungsphase entsteht. Sie gibt der KI zwei gleichlautende Ballistenplätze auf dem Zieldach, senkt den Lagerbestand auf zwei Steine und die Verkaufsgrenze auf einen Stein. Der Feind greift mit 32 Rittern an. Das Spiel muss den Neubau über den regulären kostenpflichtigen Bauaufruf ausführen.

[MP-engine-save-host](../Testmods/MultiplayerAcceptance/scenarios/MP-engine-save-host.json) ergänzt Speichern und Laden zwischen Verlust und Wiederaufbau. Nach der ersten Wiederbesetzung beschießt der Test dieselbe Position mit vom Spiel simulierten Katapultsteinen. Der erste Verlust entsteht hier durch einen gezielten tödlichen Treffer über die Schadensfunktion. Dadurch können die Ritter die Ruine nicht im selben Zug weiter beschädigen. Die folgenden Katapultgeschosse erzeugt der Test direkt über die Projektilfunktion. Die KI entscheidet über Rücklagen, Käufe und Neubau.

## Prüfergebnisse

### Speichern, Ruine und zweite Belagerung

Im Paarlauf `paired-2df4b525d32d` bestanden 52 Schritte auf dem Host und 37 auf dem Client. Die beiden Logkopien enthalten dieselben Buchungen, Kennungen und Zeitpunkte. Die Gebäudenummer 30 blieb trotz Wechsel der globalen Kennung erhalten.

| Tick | Nachweis auf beiden Rechnern |
|---|---|
| 1220 | Balliste 1108 auf dem Turm 1010. |
| 1520–1522 | Der Treffer zerstörte den Turm. Die Ruine 1119 blieb stehen. |
| Vor dem Speichern | Kauf von 33 Steinen für 462 Gold, Restgold 38.598. Bei 35 Steinen erhöhte K16 die effektive Verkaufsreserve von 6 auf 35. |
| 1659 / 1673 | Der Host löste das Speichern aus. Nach dem Laden erkannte der Test eine neue Sitzung mit noch sieben Verzögerungsschritten. |
| 2075–2077 | Die Ruine blieb bis unmittelbar vor dem Neubau stehen. Regulärer AIV-Schritt 9, `FreeOrForced=0`, Steine 35 auf 0, neue Kennung 1130. |
| 2100–2313 | Balliste 1131. Die Wache 1069 erreichte das Dach bei 2194. Zwei Wachen verblieben auf dem Spenderturm. |
| 2686–2881 | Der Turm fiel nach 20 Schüssen. Ruine 1589 blieb bis Tick 2881 nachweisbar. Die KI kaufte 35 Steine für 490 Gold. Während der Wiederaufbauphase löste der Test drei weitere Schüsse aus. |
| 3227–3538 | Neubau 1688 für 35 Steine. Balliste 1699 bei 3300, Wache 1068 auf dem Dach bei 3419. Nach 120 stabilen Beobachtungen war jedes Dach mit einer Wache besetzt. |

Der Versuch prüft den Wiederaufbau bei laufendem Beschuss. Die Trefferwirkung nach der Zerstörung wurde nicht für jedes Geschoss einzeln nachgewiesen. Die KI musste in diesem Versuch keine feindlichen Ritter vom Bergfried abwehren. Die kürzere Wartezeit ist daher kein Nachweis einer geänderten Verzögerung.

### Erweiterter Speichertest mit belegtem zehntem Platz

Der Abschlusslauf `paired-f8cccced2f23` mit [Teststand 9b30ceafd](../Testmods/MultiplayerAcceptance/src/PairedAutoTowerSteps.cs) prüft zusätzlich eine Mangonelle auf dem zehnten Platz des zweiten Dachs. Er verlangt bei jedem Verlust einen eigenen erfolgreichen Kauf über die genaue Fehlmenge und eine bis zum ersten Wiederaufbau erhaltene Ruine. Erneut bestanden 52 Host- und 37 Clientschritte.

| Beobachtung | Erster Verlust | Zweiter Verlust |
|---|---|---|
| Turmverlust | Tick 1521 | Tick 2735 |
| Nachgewiesene Ruine | 1121 von 1522 bis 2067 | 1623 von 2736 bis 2930 |
| Steinkauf | 33 für 462 Gold | 35 für 490 Gold |
| Neuer Turm | 1133 bei 2069 | 1709 bei 3269 |
| Balliste | 1109 → 1134 | 1134 → 1729 |
| Wache auf dem Dach | Tick 2243 | Tick 3419 |
| Mangonelle auf dem zweiten Dach | 1110 | 1110 |

Der Host speicherte bei 1651, die neue Sitzung war bei 1665 sichtbar. Die ursprüngliche Mangonelle blieb über den Ladevorgang und beide Wiederaufbauten erhalten. Die Testlogik prüft alle 20 Ticks die Identität und das Dach. Die beiden Ballisteneinträge sechs und zehn zeigen bewusst auf dasselbe Dach. Der Versuch prüft somit den höchsten Planindex und Doppelbelegung. Eine Burg mit zehn gleichzeitig aktiven Geräten je Art oder die tatsächliche Besatzung und Schussleistung der Geräte wurden nicht untersucht.

### Angriff mit 32 Rittern

Im Lauf `paired-829cfcac58ed` meldeten Host und Client 43 bzw. 29 erfolgreiche Schritte, keine fehlgeschlagenen oder übersprungenen Spielschritte. Die Ritter griffen bei Tick 1520 an, verursachten ab 1606 Schaden und zerstörten Turm 1010 bei 2726. Eine bleibende Ruine wurde hier nicht beobachtet. Die zusätzliche Beschaffung wartete während der letzten Verteidigungsphase. Bei Tick 12105 kaufte die KI 33 Steine für 462 Gold, Restgold 31.898. Die Verkaufsschwelle stieg von 6 auf 35. Bei 12505 wurden die 35 Steine für den Neubau verbucht. Bei 12506 stand Turm 1309, bei 12580 die neue Balliste 1314. Wache 1069 wechselte bei 12740, erreichte das Dach bei 12801 und blieb bis zur Abschlussprüfung bei 12920. Die ursprüngliche Balliste 1111 existierte nicht mehr auf dem Dach.

Der Runner markierte diesen Auftrag nach den erfolgreichen Spielschritten als fehlgeschlagen. Der Client quittierte das Szenario und begann das Beenden, doch der Wächter musste den Spielprozess der Clientinstallation nach der Wartezeit stoppen. Beide Inventare wurden verifiziert wiederhergestellt.

**Abschlusslauf am 30.12.2026** · `paired-cb1b01be0dd8` bestand mit 43 Host- und 29 Clientschritten einschließlich regulärem Ende und geprüfter Rücksicherung. Die KI kaufte bei 12105 die fehlenden 33 Steine für 462 Gold und behielt 35.493 Gold. Die Reserve stieg von 6 auf 35. Beide Rechner meldeten bei 12506 den Neubau 1308, bei 12580 den Ersatz der Balliste 1108 durch 1312 und bei 12826 die Ankunft der Wache 1069. Die 120. stabile Beobachtung erfolgte bei 12945. Die Bildkontrolle beider Rechner ergänzt die Logbelege. Der Bildausschnitt zeigt nicht durchgehend das ganze Dach.

### Vorversuche und Grenzen

- In `paired-d0dedc8478a3` und `paired-540b596bc728` fehlte bei der Prüfung die Gilde. In `paired-9a8037acb793` fiel die erste vorgesehene Geräteprüfung mit dem Angriff zusammen. Der spätere Lauf zeigte für Tick 1610 die letzte Verteidigungsphase 8. Das Testprofil ermöglicht deshalb bereits vor dem Angriff einen Kauf.
- `paired-df8f2830c37c` scheiterte am Vergleich einzelner Kacheln. `paired-f4e4aede79ba` zeigte das korrekte Dach trotz einer Abweichung von (421,268) auf (422,269). Die Auswertung zählt Geräte auf dem gesamten Dach.
- In `paired-87940bd3897e` war der Markt ab der Messung bei Tick 2400 verschwunden. Es blieb bei zwölf Kaufentscheidungen. Die KI erkannte den Bedarf von 35 und hatte schließlich eine Bestellung über 33, konnte sie ohne Markt aber nicht ausführen. Die Ursache des Marktverlusts ist ungeklärt. K16 ersetzt keinen fehlenden Markt.
- `paired-c38b9d13f09e` erreichte wegen eines clientseitigen Timeouts beim Kartenstart keinen Simulationstick. Ein weiterer Auftrag wurde vor Spielstart wegen eines zwischenzeitlichen Neubaus des Testmoduls verworfen. Die Folgeaufträge nutzten die neu geprüften Eingaben.

### Reproduktion

Testcommit `9b30ceafdd5d2c8bf8c6442361781edbfc909c36`. Laufzeitcommit `785049ccd94ad4490f53aad533b1ce20c04f49b2`, BugfixesAndQoL.dll SHA-256 `E30A03F00F01364E85CC13CCEE67B38A69C8A3198F15C1751B55890D5B127156`. Isoliertes APIShared `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, DLL SHA-256 `D27B1EE2B4D71C1BF9CE8F1D9C833553AE159824D8BB4D0B948AA0A23B5A9D8C`. Spiel-DLL `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.

Je Fall `Tests.ps1 doctor -ApiRoot <SDK-BepInEx>`, dann `Tests.ps1 build -Test <Host-ID> -ApiRoot <SDK-BepInEx>` und `Tests.ps1 run -Test <Host-ID> -PluginLayout <Layout> -ApiRoot <SDK-BepInEx> -Timeout 620 -Json`. Das Layout enthält Script Extender, Fixes und BugfixesAndQoL. Die Suite stellt das Testmodul bereit. Die AIV-Prüfsummen der Vorversuche mit eingebauten Handelsgebäuden sind nicht auf den Abschlussaufbau mit Prüfsumme `F784D031F210FA48` übertragbar.

339.177 Prüfungen der Handelslogik, 3.844 Einstellungsprüfungen, Host-/Client-Vorgaben, öffentliche Spielreferenzen, Quellgrenzen und Suite-Validierung bestanden. Der Abgleich der nativen Dokumentation meldete vor und nach der Ergänzung dieselben 15 älteren Fehler.
