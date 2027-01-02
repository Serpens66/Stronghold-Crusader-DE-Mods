# Burgwachen und Steintransport der KI

Stand 29.12.2026 auf `ucpde_public`. Die beiden eigenständigen Entwürfe für [K26 und K33](CrusaderDE-devCara-Vergleich.md) stecken in [BugfixesAndQoL](../BugfixesAndQoL/src/AI/Fixes/AiCastleLogistics.cs). Beide sind standardmäßig aus. Der Host wählt sie vor dem Spiel einzeln. Beide registrieren getrennte Verfügbarkeitsprüfungen für den Multiplayer. Der [Multiplayer-Test](#multiplayer-und-belagerung-mit-turmverlust) bestätigt den synchronen Ablauf. Nach der [Korrektur](#nachprüfung-der-korrektur) erreichten in beiden Belagerungstests alle 14 Wachen ihre Posten.

## K33 · KI-Verteidiger gleichmäßig verteilen

Die vorhandene Importkorrektur erhält Wachplätze aus dem Burgplan. Die bisherige Rollenvergabe entscheidet weiter, wer überhaupt Burgwache wird. Der neue Schritt verteilt anschließend freie Soldaten zwischen vorhandenen Gruppen derselben Truppenart. Er benötigt keine Profile oder Dateien von CrynCara.

1. Alle zwei Simulationsticks kommt eine Kombination aus Spieler und Klasse an die Reihe. Bei acht Spielerplätzen und 15 stationären Klassen beträgt der Abstand je Kombination 240 Ticks. Ohne aktivierte Option entfällt die Suche.
2. Maßgeblich ist die Reihenfolge der belegten AIV-Felder. Ein leerer Eintrag zwischen zwei Positionen verschiebt die zweite Gruppe nicht. Der Abgleich prüft Eigentümer, Gruppen-ID und globale Identität. Die Rollen 164 bis 167 werden ausgespart. Damit bleiben auch bei arabischen Schwertkämpfern die beiden nachfolgenden Rollen nutzbar.
3. Der größte ausgleichbare Unterschied ab zwei Soldaten gewinnt. Beide Posten müssen auf derselben gültigen Wegekomponente liegen. Am Ziel muss ein passendes Gruppenmitglied auf demselben Gebäude oder bei einem freien Wachplatz höchstens zwei Kacheln entfernt stehen. Eine verwaiste Gruppe blockiert andere mögliche Paare nicht.
4. Abgegeben wird höchstens ein lebender, ruhender Burgverteidiger. Der Filter berücksichtigt Bewegung, Angriffszustand, Angriffsziele und Feindabstand bis zwölf Kacheln. Andere Rollen und gemischte Gruppen scheiden aus. Die Mod wechselt die Gruppenzuordnung über den Extender. Die normale Gruppenbewegung übernimmt das Spiel. Bleibt der Soldat nach der Zuweisung gruppenlos, versucht die Mod ihn der Ausgangsgruppe zurückzugeben.
5. Während der Bergfriedverteidigung pausiert die gesamte Verteilung. Sobald kein Gruppenwechsel mehr möglich ist, kann pro Durchgang eine ruhende Bodenwache in drei bis vier Kacheln Entfernung einen Einzelbefehl zum eigenen besetzten Posten erhalten. Turmdächer sind davon ausgenommen. Lehnt der Extender den Marsch ab, wird der vorherige Ruhezustand wiederhergestellt, sofern Identität und gesetzter Zustand noch stimmen.

**Abgrenzung zu xCara_DefenderBalanceDE.** Die Grundoption ergänzt die vorhandenen Gruppen. Mit der [optionalen Erweiterung](UcpDE-KI-Wiederaufbau.md) kann die KI auch einen leeren Wachposten neu besetzen. Verwaiste Soldaten außerhalb der Gruppen holt sie weiterhin nicht zurück. Die Mod lässt die zusätzlichen Plätze von Fixes oberhalb der ersten zehn unangetastet. Dafür berücksichtigt sie keine getrennten, über Sonderverbindungen erreichbaren Komponenten. Der Kampfstatus wird zum Entscheidungszeitpunkt geprüft. Eine längere Ruhezeit wird nicht gespeichert. Im Einzelspieler wurde ein fehlender Platz simuliert. Im Multiplayer zerstörten Ritter einen besetzten Turm.

## K26 · Ochsenjoche nach Bedarf bauen

Die bestehende Ablagekorrektur bleibt für den Standort zuständig. Der neue Schritt bewertet beim regulären Bauentscheid die aktuell verknüpfte Steinablage und das erste eigene Vorratslager. Als Entfernung dient der größere der beiden Koordinatenabstände in Kacheln. Das ist eine Schätzung, die Umwege durch Hindernisse nicht erfasst.

| Abstand | Zweites Joch ab insgesamt | Drittes Joch ab insgesamt |
|---|---:|---:|
| Unter 20 Kacheln | 25 Steinen | 62 Steinen |
| 20 bis 44 Kacheln | 21 Steinen | 42 Steinen |
| Ab 45 Kacheln | 13 Steinen | 32 Steinen |

Für das dritte Joch wird die wartende Menge zuerst ganzzahlig durch zwei geteilt. Die interne Schwelle muss dann strikt überschritten werden. So ergeben sich zum Beispiel aus der Schwelle 15 mindestens 32 Steine. Die mittlere Entfernung bleibt unverändert. Die Multiplayer-Kennung für den Transport lautet jetzt `ai-ox-demand-v2`.

Ein Bruch ohne Joch hat Vorrang, auch bei leerer Ablage. Sonst gewinnt die höchste positive Differenz zwischen ganzzahligem Quotienten und Schwelle. Bei Gleichstand gewinnt die kleinere Gebäude-ID. Die Grenzen sind drei Joche pro Bruch und zehn pro KI. Alle bestehenden Joche zählen zur Gesamtgrenze. Der Rückverweis vom Joch zum Bruch zählt für dessen Versorgung. Ohne freien Zuordnungsplatz gibt es keinen weiteren Antrag. Bei ungültigem Vorratslager bleibt das Originalergebnis bestehen.

Im Unterschied zum UcpDE-Ansatz mit eigener Vorberechnung erfolgt die Suche nur beim Bauentscheid. Ein Durchlauf über die Gebäude genügt. Unterhalb des Gesamtlimits sind höchstens neun Joche zugeordnet, also hat spätestens einer der ersten zehn geeigneten Brüche keines. Die Mod ersetzt keine Bauplatzprüfung, versetzt keine Joche und reißt auch nach Verlust eines Bruchs nichts automatisch ab. Das schont laufende Lieferungen, kann aber ungenutzte Joche zurücklassen. Die Schwellen sind Versuchswerte.

## Nachweis im Spiel

[SP-ai-castle](../Testmods/RuntimeAiAcceptance/scenarios/SP-ai-castle.json) und [Testcode](../Testmods/RuntimeAiAcceptance/src/CastleSteps.cs) verwenden `test_dustynoattack2.sav`. Der Test setzt beide Optionen vor dem Laden und prüft zunächst ihre ausgeschalteten Standardwerte. Er läuft über die gemeinsame Tests.ps1-Warteschlange auf einem Hintergrunddesktop. Für eine Wiederholung das Szenario mit `Tests.ps1 build -Test SP-ai-castle` bauen und über `Tests.ps1 run -Test SP-ai-castle` mit dem zugehörigen API- und Pluginstand starten. Zum Pluginlayout gehören Extender, Fixes und das gebaute BugfixesAndQoL. Der Tester stellt APIShared und die Testsuiten bereit.

**Wachen.** Zwei freie Gruppen der ersten KI, zehn neu erzeugte Bogenschützen, sechs Kacheln Abstand, AIV-Felder 0 und 4. Erst nach echter Initialisierung der Einheiten beginnt die Prüfung. Mit simuliertem Feindkontakt und danach mit entferntem Ziel blieb es jeweils bei 8:2. Zwei kontrollierte Aufrufe des produktiven Tickhandlers ergaben 7:3 und 6:4. Die laufende Simulation erreichte ohne weiteren Testaufruf 5:5. Alle drei gewechselten Schützen erreichten den Zielbereich von zwei Kacheln. Das prüft auch die Bewegung nach dem Gruppenwechsel.

**Transport.** Die zweite KI hatte drei echte Brüche und neun Joche. Im pausierten Spiel variierte der Test für Bruch 68 die Zuordnungen, Ablagekoordinaten und den Bestand, rief die native Entscheidung auf und stellte die Werte anschließend wieder her. Die Tabelle zeigt das Ergebnis, das die Bauphase erhält.

| Zugeordnete Joche | Blöcke | Entfernung | Anforderung |
|---:|---:|---|---|
| 3 | 100 | Ursprünglicher Standort | Keine |
| 1 | 20 | 8 | Keine |
| 1 | 31 | 8 | Bruch 68 |
| 1 | 20 | 53 | Bruch 68 |
| 1 | 0 | 53 | Keine |
| 0 | 0 | 53 | Bruch 68 |

**Fehler aus den Vorläufen.** Im ersten Aufbau waren die Soldaten noch nicht vollständig initialisiert. Außerdem umfasste der installierte Sprung drei Wiederherstellungsbefehle. Nach deren Ausführung enthielten die Register bereits Werte des Aufrufers. Dadurch kam trotz richtiger Berechnung zunächst die unveränderte Entscheidung beim Spiel an. Der finale Hook prüft alle 15 Bytes, wertet Spieler und Feldadresse vor den drei Befehlen aus und setzt Rückgabe und Ziel gemeinsam. Details stehen in der [nativen Baseline](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_GUARDS_OX_DEMAND.md).

### Prüfstand

- Code `5926fefc8f68e9c2362562e804cb9bcac131bf4b`, Test `f3b572ede8b924ffea0c4aea42a891d5de29e350`.
- SHCDE-SE 2.15.2.0, Fixes 1.31.1.0, APIShared 0.127.5 bei `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`. BugfixesAndQoL 1.0.279, lokaler Debug-Build, SHA-256 `F98CB3B783B45833A3A6461DADCDECAE8FDF6113DF8DA3D6B5C1B0B642670832`.
- Build, Quellgrenzen für 528 Laufzeitdateien und 3.618 Einstellungsprüfungen bestanden. Der Framework-Build meldete einen Mono.Cecil-Versionskonflikt als Warnung. Die Prüfung der verwendeten Spielmember und die Spieltests bestanden.
- Lauf `da9b6307b0e848e38f97c0123a6bcca0` bestand mit fünf Transportfällen. Abschlusslauf `83a537bd6fe14e87b3c382b534d2adeb` bestand mit allen sechs Fällen. Plugins und Einstellungen wurden jeweils wiederhergestellt und geprüft.

## Multiplayer und Belagerung mit Turmverlust

Auf zwei PCs liefen beide Optionen zusammen. Der Host aktivierte sie vor dem Spiel. Beide Seiten prüften die Einstellungswerte sowie die Freigabe beider Funktionen im Multiplayer. Die Testreihe nutzte die private Lobby auf `4spielerkarte.map`, die Schlange auf Platz 3, feste Startpositionen 0/2/1 und die vorgebaute Burg. Der Client war mit der KI verbündet. Beide Rechner richteten dieselbe Testwelt an festen Simulationsticks ein. Die Spielstände der beiden Rechner wurden alle 25 Ticks anhand der protokollierten Werte verglichen. Diese Stichproben decken nicht den vollständigen Spielspeicher ab.

### K26 · Auswahl des Steinbruchs auf beiden Rechnern

Der Test errichtete einen echten Steinbruch mit Ablage und ein Ochsenjoch. Für die Entscheidung bei Tick 350 änderte er kurzzeitig Zuordnung, Koordinaten und Vorrat, rief die native Bauentscheidung auf und stellte die Werte im selben Tick wieder her. Die fünf Ergebnisse waren auf Host und Client identisch.

| Joche | Blöcke | Entfernung | Anforderung |
|---:|---:|---:|---|
| 1 | 20 | 8 | Keine |
| 1 | 31 | 8 | Steinbruch 67 |
| 1 | 20 | 53 | Steinbruch 67 |
| 1 | 0 | 53 | Keine |
| 0 | 0 | 53 | Steinbruch 67 |

Die Dreiergrenze wurde separat im Einzelspieler geprüft. Der Aufbau mit vorgegebenem Rückstau erlaubt keine Aussage darüber, wie viel Stein eine KI über einen längeren Zeitraum ausliefert.

### K33 · Angriff auf den besetzten Turm

Im [Nahkampf-Szenario](../Testmods/MultiplayerAcceptance/scenarios/MP-castle-host.json) standen zwei Armbrustschützen auf dem Turm und acht bzw. zwei auf zwei Bodenposten. Der Test setzte Gruppen und Startpositionen. Die Verteilung und die Bewegung liefen danach ohne manuellen Aufruf der Mod. Der Test erteilte 32 feindlichen Rittern einen regulären Angriffsbefehl. Die Lebenspunkte des Turms und die Verluste der Truppen wurden ausschließlich vom Spiel bestimmt.

| Tick | Beobachtung auf beiden PCs |
|---:|---|
| 1.087 | 5:5 am Boden. Alle drei gewechselten Schützen erreichten den zweiten Posten. |
| 1.520 | Angriff auf Turm 66 mit 1.200 Lebenspunkten. Beide Turmwachen waren auf dem Dach. |
| 1.634 | Erster Schaden, 1.194 Lebenspunkte übrig. |
| 2.400 | Der Turm hat noch 48 Lebenspunkte. |
| 2.445 | Der Turm fällt. Von den zehn ursprünglichen Bodenwachen lebt noch eine. |
| 2.945 | Kein Wechsel einer überlebenden Bodenwache in die Turmgruppe während der 500 Ticks nach dem Verlust. |

Lauf `paired-9467d9144846` bei Teststand `920ef54c868eff729fc8b7b4dce1fdfd36f328ee`. Host 29/29 Schritte, Client 21/21. Alle 122 gemeinsamen Beobachtungen von Tick 25 bis 3.050 und alle 30 szenariospezifischen Protokolleinträge stimmten überein. Zusätzliche Client-Stichproben nach dem Verlassen des Hosts sind nicht mitgezählt. Für einen erneuten Ausgleich war eine einzige überlebende Wache zu wenig.

### K33 · Erneuter Ausgleich nach dem Verlust

Der erste Reserveversuch `paired-8a0e37b443ec` zeigte die Grenze der Ausgangslage. Der Turm fiel bei Tick 2.403, die zehn Bodenwachen überlebten, verließen aber ihre Plätze. Vier neue Schützen verstärkten bei Tick 2.923 die erste Gruppe. Bis Tick 4.154 blieb es bei 9:5. Am Ende war keiner der 14 am vorgesehenen Posten. Alle 172 gemeinsamen Stichproben und alle 42 Testeinträge waren identisch. Der Fall belegt keinen Ausgleich während der laufenden Bedrohung.

Das [Reserve-Szenario](../Testmods/MultiplayerAcceptance/scenarios/MP-castle-reserve-host.json) verwendet deshalb einen weiter vorgeschobenen Turm. Die Ritter bekommen nach dem Fall einen Rückzugsbefehl zum eigenen Bergfried. Die beiden Bodenposten liegen auf einer gemeinsamen Wegekomponente. Die vom Spiel gespeicherte dritte Position bleibt während der Prüfung die Kachel des zerstörten Turms. Der Test legt keine Ersatzgruppe für sie an. Er prüft für jeden Schützen Gruppenmitgliedschaft und Standort anhand von Einheiten-ID und globaler Identität. Als angekommen gilt ein Soldat höchstens zwei Kacheln vom eigenen Posten entfernt, gemessen in beiden Achsen.

Lauf `paired-4d7541fd9cb0` ergab auf beiden PCs folgende Werte.

| Tick | Beobachtung |
|---:|---|
| 1.064 | Die Bodenposten sind mit 5:5 besetzt. |
| 1.630 | Erster Treffer auf den Turm. |
| 2.374 | Turmverlust und Rückzugsbefehl. Beide Bodengruppen sind vollständig. |
| 2.894 | Vier zusätzliche Schützen erzeugen den Unterschied 9:5. |
| 3.120 | 8:6 zugeordnet, 12 von 14 im Zielbereich. |
| 3.360 | 7:7 zugeordnet, 13 von 14 im Zielbereich. |
| 7.375 | Weiter 7:7 und nur 13 im Zielbereich. Die Ankunftsprüfung scheitert. |

301 von 301 gemeinsamen Stichproben und sämtliche 88 zusätzlichen Einträge waren identisch. Die Mod ordnete keinem der 14 die zerstörte Turmposition zu. Die vollständige Ankunft wurde nicht erreicht.

Die Wiederholung `paired-85eaf25c821e` fügte nur Einzelprotokolle der Schützen hinzu. Aufbau, Grenzwerte und Testbedingungen blieben gleich. Erster Treffer, Turmverlust und Verstärkung erfolgten wieder bei Tick 1.630, 2.374 und 2.894. Bei Tick 3.360 waren die Gruppen 8:6 verteilt. Bei Tick 3.511 erreichten alle 14 ihre beiden Posten mit 7:7. Host 29/29, Client 21/21, gemeinsame Stichproben 146/146, Testeinträge 54/54 identisch. Die verspätete oder fehlende Ankunft aus dem vorigen Lauf ließ sich hier nicht reproduzieren.

Der unveränderte Kontrolllauf `paired-3e834b771cce` bestätigte alle 14 Ankünfte bei Tick 3.262. Bei Tick 3.120 war der Zwischenstand 8:6. Host 29/29, Client 21/21, gemeinsame Stichproben 135/135, Testeinträge 51/51 identisch.

**Bewertung.** In den drei Versuchen am vorgeschobenen Turm gelang die Zuordnung 7:7 dreimal, die vollständige Ankunft zweimal. Das Kriterium für die Ankunft blieb unverändert. Beim fehlgeschlagenen Lauf fehlen die Einzelpositionen. Ob der vierzehnte Schütze am alten Posten blieb, sich knapp außerhalb des Prüfradius befand oder einen anderen Befehl ausführte, ist offen. Die zwei erfolgreichen Wiederholungen belegen keine Fehlerbehebung. Zwischen den Läufen wurde ausschließlich der Test geändert.

Alle fünf Gefechte mit Turmverlust zusammen ergaben 876 übereinstimmende gemeinsame Stichproben und 265 identische Testeinträge. Das ist ein Befund zur Synchronität. In zwei dieser fünf Gefechte scheiterte die Ankunftsprüfung auf beiden Rechnern.

### Reproduktion und Grenzen

Die [Testschritte](../Testmods/MultiplayerAcceptance/src/PairedCastleSteps.cs) gehören zu MultiplayerAcceptance. Beide Fälle benutzen dieselbe DLL wie der oben dokumentierte Einzelspielertest. Teststand für die Reserve mit Einzelprotokollen ist `8ed5351226c9c53183673d7d353f3d872baff195`. Für die Ausführung im Worktree steht `$api` für das BepInEx-Verzeichnis von APIShared und `$layout` für die drei Pluginordner 000shcdese, fixes und BugfixesAndQoL_Serp unter einem gemeinsamen Stammverzeichnis. Der Paarläufer ergänzt Testpakete und APIShared.

```powershell
./Tests.ps1 doctor -Json
./Tests.ps1 status -Json
foreach ($test in 'MP-castle-host','MP-castle-reserve-host') {
    ./Tests.ps1 build -Test $test -ApiRoot $api
    ./Tests.ps1 run -Test $test -PluginLayout $layout -ApiRoot $api -Timeout 620 -Json
}
```

Der erste Hoststart hing vor der Lobby. Im ersten Aufbau prüfte der Test fälschlich die Geländehöhe statt der Dachmarkierung. Beide Vorläufe sind aus der Kampfwertung ausgeschlossen. Die späteren Läufe prüften vor dem Angriff, dass zwei lebende Wachen der Turmgruppe auf dem Gebäude standen. Die Bilder beider Rechner wurden gesichtet. Beim Host war der Turmkopf teilweise außerhalb des Bildausschnitts. Maßgeblich für die Belegung waren deshalb die Simulationsdaten.

Der Angriff ist ein kontrollierter Belagerungstest. Die Gegner wurden vom Test aufgestellt und auf den Turm angesetzt. Die KI wählte weder das Angriffsziel noch die anfängliche Truppenstärke. Die Wachwechsel, der Kampf, der Schaden und der Verlust des Turms liefen in der echten Simulation. Beim Vergleich der Protokolle zählen nur gemeinsame Ticks. Meldungen des Paarläufers über Desyncs oder Modfehler blieben auf beiden Seiten aus.

### K33 nach Turmverlust am 29.12.2026

**Warum 9:5 bestehen blieb.** Im [Druckszenario](../Testmods/MultiplayerAcceptance/scenarios/MP-castle-pressure-host.json) steht der Turm wieder nahe an der Burg. In beiden Gegenproben mit dem alten Modstand `068057a1d1877dd54813bca97f2186fe46618786` fiel er bei Tick 2.403. Die vier Verstärkungen kamen bei 2.923. Während der Bergfriedverteidigung waren bei 3.360 alle 14 von ihren Bodenposten abgezogen. Erst bei 4.203 erhielten die Ritter den Rückzugsbefehl. Bei 5.040 war die Alarmphase beendet, bei 6.960 waren alle wieder am Posten.

- `paired-4a1870ccbce1` endete bei 10.804 mit 9:5 und 14 Ankünften. Alle 438 gemeinsamen Stichproben und 248 Ereignisse stimmten überein. Allein die Rückkehr zum Posten löste den Ausgleich also nicht aus.
- `paired-72051f59ca82` endete bei 10.804 mit 9:5 und 13 Ankünften. Alle 438 gemeinsamen Stichproben und 367 Ereignisse stimmten überein. Die Einzelprotokolle zeigten bei 8.640 für die neun Schützen der größeren Gruppe weiterhin Fernkampfziele, obwohl die Schützen ruhten und kein Marsch oder Nahkampf aktiv war. Die bisherige Prüfung schloss sie deshalb alle aus.

**Warum ein Schütze fehlte.** Im zweiten Lauf stand Einheit 164 mit globaler ID 1666 ab der Stichprobe bei 7.680 auf (364,262). Ihr Marschziel war diese Kachel. Der zugehörige Posten lag bei (365,265). Der [native Gruppenbefehl](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_GUARDS_OX_DEMAND.md#returning-after-a-siege) überspringt Einheiten bis einschließlich vier Kacheln Abstand. Der Test verlangt weiterhin höchstens zwei. Das erklärt den beobachteten Stillstand. Für den älteren Einzelfall mit 7:7 und nur 13 Ankünften fehlen genaue Koordinaten.

**Entscheidung.** Die native Bergfriedverteidigung hat Vorrang. Nach dem Alarm kann ein gespeichertes Fernkampfziel bei Ruhezustand 1 oder 2 und einem Feindabstand über 512 Rohwerten den Wechsel nicht mehr blockieren. Der Wert ist eine vorsichtige zusätzliche Sicherheitsmarge für diesen Sonderfall. Die Mod löscht kein Ziel. Schießende, marschierende oder im Nahkampf gebundene Wachen bleiben ausgeschlossen. Der Einzelbefehl betrifft nur zurückgebliebene, bewegliche Bodenwachen derselben Wegekomponente mit besetztem Zielposten. Die MP-Kennung für den Abgleich wechselt auf `ai-post-balance-v2`.

### Nachprüfung der Korrektur

Mod `de2fb2ba9ab4adbf390fd546949904cf54c873bb`, Tests `cd002a4f4e16d84f7a80fe237583df3214c6a290`, APIShared `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`. Debug-DLL SHA-256 `CB925292671F5D3CBD30822D1DBFF013953256ED2C34EAA036FF3F89168C5CC3`. Build, SharedBoundaries und 3.609 Einstellungsprüfungen bestanden.

| Test | Beobachtung | Vergleich Host und Client |
|---|---|---|
| SP-ai-castle · `c675ccbe9f1c4c529a74115af9693ab9` | Bei simuliertem Alarm kein Eingriff. Danach 8:2 über 6:4 auf 5:5. Drei Versetzte und der drei Kacheln entfernte Schütze kamen an. | Einzelspieler 4/4 |
| MP-castle-pressure-host · `paired-9178c795a64e` | Turmverlust 2.403, Rückzugsbefehl 4.203. Während des Alarms unverändert 9:5. Bei 7.440 dann 8:6, bei 7.680 bereits 7:7 und bei 7.710 alle 14 angekommen. | 315/315 Stichproben, 281/281 Ereignisse identisch |
| MP-castle-reserve-host · `paired-c447f04b848f` | Turmverlust und Rückzugsbefehl 2.374. Einheit 159 stand bei 2.894 und noch bei 3.360 auf (306,323) statt (303,323). Bei 3.360 bereits 7:7 mit 13 Ankünften, bei 3.393 alle 14 angekommen. | 141/141 Stichproben, 54/54 Ereignisse identisch |

Beide MP-Läufe bestanden auf dem Host mit 29/29 und auf dem Client mit 21/21 Schritten. Der Zielradius blieb bei zwei Kacheln. Die Bilder beider PCs wurden gesichtet. Die gemeinsame Warteschlange bestätigte die Wiederherstellung der Installationen. Für eine Wiederholung mit dem oben beschriebenen Layout zuerst `SP-ai-castle` separat bauen und starten. Dann die Multiplayer-Suite über `./Tests.ps1 build -Test MP-castle-pressure-host -ApiRoot $api` bauen und beide Fälle gemeinsam ausführen.

```powershell
./Tests.ps1 run -Test 'MP-castle-pressure-host,MP-castle-reserve-host' -PluginLayout $layout -ApiRoot $api -Timeout 1200 -Json
```

### K33 · Zwei Angriffe und ein Resync

[MP-castle-repeat-host](../Testmods/MultiplayerAcceptance/scenarios/MP-castle-repeat-host.json) verwendet die Drucksituation zweimal in derselben Partie. Mit dem Teststand `4082889a3a1e549afacd760fdf7b846c11370c4f` und dem Mod `de2fb2ba9ab4adbf390fd546949904cf54c873bb` bestand Lauf `paired-834fe58fe5d5` auf dem Host mit 32/32, auf dem Client mit 25/25 Schritten. Der Test stellt die Türme, die Besatzungen, die Verstärkungen und die Ritter bereit und löst die Angriffe aus. Er belegt weder autonomen Wiederaufbau noch die selbstständige Neugründung einer verwaisten Gruppe.

| Tick | Beobachtung |
|---:|---|
| 2.403 | Der erste besetzte Turm fällt. |
| 2.923 | Vier Verstärkungen ergeben 9:5. |
| 3.016 | MakeDesync löst auf dem Client genau eine kontrollierte Korrektur des Einheitenzustands aus. Beide Rechner melden den Abschluss. Der Client bestätigt die Wiederherstellung der Lebenspunkte. |
| 7.710 | 7:7 und alle 14 Bodenwachen angekommen. |
| 7.785 | Der erste Turm steht mit neuer globaler Identität 3741 am alten Platz. Ein weiterer Turm hat Identität 3742. |
| 8.310 / 8.330 | Auf beiden Dächern stehen je zwei lebende Armbrustschützen. Die zweite Angriffswelle greift den zusätzlichen Turm an. |
| 9.182 / 9.202 | Der zweite Turm fällt nach Treffern. Zwei weitere Verstärkungen ergeben 9:7. |
| 12.464 | Alle 16 stehen im Zweikachelradius, je acht pro Posten. Der Ersatzbau steht noch. |

Alle 505 gemeinsamen Beobachtungen von Tick 25 bis 12.625 und alle 293 Szenarioereignisse waren identisch. Bilder vor und nach Wiederaufbau auf beiden PCs geprüft. Die Dachbelegung ist über Identitäten und Gebäudekacheln geprüft, weil das Hostbild die Dächer teilweise abschneidet. Die Rücksicherung auf beiden PCs wurde verifiziert. Zum Nachstellen zusätzlich `MakeDesync_Serp` in das isolierte Pluginlayout aufnehmen und `MP-castle-repeat-host` wie oben über Tests.ps1 bauen und ausführen.

### K33 · Speichern bei laufender Umverteilung

Die neuen [Pikeniere](../Testmods/RuntimeAiAcceptance/scenarios/SP-guard-pike.json) und [arabischen Schleuderer](../Testmods/RuntimeAiAcceptance/scenarios/SP-guard-slinger.json) beginnen im gleichen geladenen Gefecht jeweils mit 8:2. Der Test stößt zwei Verteilungsschritte an und pausiert bei 6:4, speichert, wechselt ins Hauptmenü und lädt mit den gespeicherten Einstellungen in eine neue Sitzung. Beide Gruppengrößen und die Identitäten und Typen der zehn lebenden Soldaten werden vor und nach dem Laden geprüft. Danach folgt kein manueller Aufruf der Verteilung mehr. Der Test verlangt 5:5, die physische Ankunft aller drei Versetzten sowie die Rückkehr des drei Kacheln entfernten Nachzüglers.

| Fall | Lauf | Ergebnis |
|---|---|---|
| Pikeniere | `eabbc4d5c78f4eb4b72359a488e1b157` | 7/7 |
| Arabische Schleuderer | `2b1c6f6466414345950ef01d85cf128e` | 7/7 |
| Bogenschützen ohne erneutes Laden | `22e9aa49964b4c8d9b245d314a3ae71d` | 4/4 |

Im Vorlauf fand das Testmodul die inzwischen öffentliche Lademethode über seine Suche nach privaten Methoden nicht. Der Test ruft jetzt direkt `GameSteps.LoadSave` auf. Die Aufrufe von `SaveWorld` und `LoadWorld` werden mit dem vorhandenen Militärtest geteilt.

### K26 · Messung der tatsächlich abgelieferten Steine

Der [Transporttest](../Testmods/RuntimeAiAcceptance/src/TransportSteps.cs) zählt das Extender-Ereignis `OnQuarryOxDropOffStone` für die Ochsen des untersuchten Spielers. An dieser Stelle wurde [je ein Stein abgegeben](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_GUARDS_OX_DEMAND.md#counting-delivered-stone). Die Liefermenge ist die Summe aller Ochsen des Spielers. Der Lagerbestand allein wäre wegen Handel und Verbrauch irreführend. Rückstau und aktuelle Jocharbeiter werden alle 20 Simulationsticks einschließlich Anfangs- und Endpunkt erfasst. Baukosten sind Neubauten laut globalen Gebäude-IDs mal fünf Holz laut Kostenabfrage. Bereits vorhandene Joche zählen nicht als Neubauten.

**Lange Wege.** Der Test lädt `test_dustynoattack2.sav` pausiert. Bei Spieler 2 verbleibt je eines von drei Jochen an den drei Brüchen. Alle starten mit 15 Steinen je Ablage. Die Abstände zum ersten Warenlager betragen 50, 60 und 58 Kacheln, gemessen als größere Achsendifferenz. Über 12.000 Ticks baut die KI die Joche selbst nach. Es wird kein Stein nachgefüllt. Zu Beginn können Ochsen schon unterwegs sein. Die ersten zwölf Lieferungen traten auch ohne frühere Neubauten auf.

Im ungeschützten Vorlauf ging ein Bruch nach rund 4.200 Ticks verloren, im nächsten Vergleich bei 3.820. Ein Bündnis der beiden KIs brachte die Simulation zum Stillstand. Diese Versuche sind aus der Wertung ausgeschlossen. Der Test entfernt daher in der lokalen Testpartie alle 100 Ticks gegnerische Kampfeinheiten im Umkreis von 32 Kacheln um die Brüche. Die Anzahl der Eingriffe variiert. Dadurch bleibt die Messung ein kontrollierter Vergleich mit möglichen Einflüssen durch den übrigen Spielverlauf. Die neun Brucharbeiter und die 13 erfassten Türme und Tore waren jeweils am Ende vorhanden. Das belegt keine Beschleunigung des Burgbaus.

| Regel für lange Wege | Steine bei 8.000 / 12.000 | Ø Jocharbeiter | Ø Rückstau / Ende | Neue Joche / Holz | Lauf |
|---|---:|---:|---:|---:|---|
| Option aus | 48 / 84 | 5,82 | 87,58 / 129 | 6 / 30 | `85d55e81311841c4852a96ac7c738e35` |
| Bisher 12 / 12 | 84 / 96 | 7,37 | 75,20 / 100 | 6 / 30 | `4b02048b583e4eadae6ae1e0e548e8e8` |
| Versuch 12 / 18 | 84 / 84 | 6,44 | 82,93 / 115 | 5 / 25 | `22ee5ff09e4a4c89a839830c5d704a12` |
| Versuch 12 / 15 | 84 / 96 | 6,87 | 80,37 / 104 | 6 / 30 | `421b8b0ea0da49998230cdea91cca103` |

**Entscheidung für lange Wege.** Das erste zusätzliche Joch wird in den dynamischen Varianten bereits bei Tick 100 erfasst, bei deaktivierter Option erst bei 1.360. Der Zwischenwert 15 für das dritte Joch bewahrt in diesem Versuch den Liefergewinn und senkt die mittlere Bindung gegenüber 12 um etwa einen halben Arbeiter. Der mittlere Rückstau wächst dabei um rund fünf Steine. 18 spart einmalig fünf Holz, verliert aber den Vorsprung bei den Lieferungen am Messende. Die Kontrollvariante mit deaktivierter Option bleibt im Mittel am sparsamsten beim Personaleinsatz. Es gibt keinen Beleg dafür, dass die höhere Liefermenge bei jeder KI und jeder Wegführung zu erwarten ist.

**Kurzer Weg.** Auf `4spielerkarte.map` startet die Partie mit den Plätzen 0 und 1 und dem KI-Eintrag 1. Das Szenario setzt einen zusätzlichen Bruch mit 26 Steinen auf der Ablage. Das Spiel baut die Joche selbst. Im ersten Versuch ließ die zu großzügige Freiflächenprüfung keinen Platz zu. Der korrigierte Aufbau prüft die freie Fläche und die tatsächlich entstandene Strecke von 13 Kacheln. In allen drei Kurzstreckenläufen lag der Bruch bei (383,263), das Lager bei (402,282), der AIV-Slot war 1. Für den Abstand zählt die Ablage. Die KI errichtete auch außerhalb des Testbruchs ein Joch. Liefermenge, Arbeitskräfte und Holz beziehen sich daher auf den Spieler, der Rückstau auf den Testbruch.

| Regel für kurze Wege | Steine bei 6.000 / 8.000 | Ø Jocharbeiter | Ø Rückstau / Ende | Neue Joche / Holz | Lauf |
|---|---:|---:|---:|---:|---|
| Option aus | 24 / 36 | 2,71 | 23,26 / 22 | 3 / 15 | `b4e510ffa4474a4e889fa20a2bf16dce` |
| Bisher 30 / 30 | 12 / 24 | 2,16 | 29,21 / 36 | 3 / 15 | `4c5ab75f15f34717ad2cdb4e7d2d7398` |
| Neu 24 / 30 | 24 / 36 | 2,71 | 23,47 / 23 | 3 / 15 | `ee1f35d8d15f4051b1b48ec63d51deeb` |

Das zweite Joch am Testbruch war mit der alten Regel erst bei Tick 5.040 erfasst, nach der Anpassung schon bei 540. Der frühere Bau kostet mehr Arbeitszeit als die bisherige Modregel, vermeidet aber bei gleichen Holzkosten den gemessenen Lieferrückstand gegenüber der Kontrollpartie. Die Regel für ein drittes Joch auf kurzen Wegen bleibt unverändert. Die Bilder der drei Aufbauten wurden gesichtet. Abstände und Zuordnung wurden in der Simulation geprüft. Eine natürliche Standortentscheidung war nicht Gegenstand dieses Tests.

**Nachstellen.** Für beide Paare die gleiche Modkonfiguration mit Extender und Fixes verwenden. Die Testfälle selbst schalten die Option vor dem Spiel ein oder aus. Die aktuelle Fassung bildet die Zeilen „Option aus“ und die gewählten Schwellen 24 / 30 und 12 / 15 ab. Für die früheren Werte die damalige DLL bzw. den früheren Modstand verwenden. Der Versuch 12 / 18 unterscheidet sich auf langen Wegen nur durch die Schwelle für das dritte Joch. Die alte Vergleichs-DLL war `de2fb2ba9ab4adbf390fd546949904cf54c873bb`. Die Zwischenvarianten wurden lokal gebaut und nicht als zusätzliche Spieloptionen übernommen.

```powershell
./Tests.ps1 build -Test SP-ox-base -ApiRoot $api
./Tests.ps1 run -Test 'SP-ox-base,SP-ox-dynamic' -PluginLayout $layout -ApiRoot $api -Timeout 620 -Json
./Tests.ps1 run -Test 'SP-ox-near-base,SP-ox-near-dynamic' -PluginLayout $layout -ApiRoot $api -Timeout 620 -Json
./Tests.ps1 run -Test 'SP-guard-pike,SP-guard-slinger,SP-ai-castle' -PluginLayout $layout -ApiRoot $api -Timeout 620 -Json
```

### Abschlussprüfung auf ucpde_public

Mod `b7e48972ad627323cd79eb287ed97d025c7ce2f9`, Tests `f2458a9320f2c2f5a1ef004f5fbdc308e822d930`, APIShared `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`. Die Debug-DLL hatte SHA-256 `CE5A238E82E1E39175A5DF6EFF69556822532844049D68B6018F8F7383C34727`, die lokale Eingabe `test_dustynoattack2.sav` den SHA-256 `0DBCE9B0BDCA8759839592E27CF53B65DD116C014320457F4E68E6E22F88406A`. Modbuild, SharedBoundaries und 3.609 Einstellungsprüfungen bestanden.

Die endgültige DLL bestätigte die Langstreckenmessung mit 12 / 15 in Lauf `7105ce0643684ad7b82abc298b702c93` mit identischer Liefermenge, Arbeiterbindung und identischem Rückstau. Der kurze Weg bestand mit 16/16, der lange mit 5/5 Schritten. Der Grenzwerttest `04b55f59de6548efb9ea9d5b1f6afafb` prüfte zusätzlich die Übergänge der drei Entfernungsbereiche, die Rundung für das dritte Joch und den Wachwechsel mit 4/4 Schritten. Die SP-Installationen wurden wiederhergestellt.

Im abschließenden Multiplayer-Kontrolllauf `paired-cd2d07e68527` wählten beide PCs bei einem Joch und 24 wartenden Steinen keinen weiteren Bau, bei 25 den Testbruch 67. Alle 144 gemeinsamen Stichproben und alle 54 Testereignisse stimmten überein. Nach Turmverlust erreichten die 14 Wachen bei Tick 3.393 den Zielbereich mit 7:7. Host 29/29, Client 21/21. Die Messung der abgelieferten Mengen erfolgte im Einzelspieler. Im Multiplayer wurden die Bauentscheidungen und die gleichzeitige Ausführung der Verteidigerverteilung verglichen.

### Bewertung und verbleibende Grenzen

Beide Optionen bleiben standardmäßig aus. Für K26 gibt es nun Messwerte zu Liefermenge, Rückstau, Baukosten und Arbeitszeit. Sie stammen aus je einem Aufbau pro Entfernungsklasse mit kurzen und langen Wegen. Die mittlere Klasse ist nur über ihre Grenzwerte geprüft. Weitere Karten mit langen Umwegen und Arbeitskräftemangel wären für eine allgemeine Balanceempfehlung sinnvoll.

K33 überstand zwei Angriffe in einer Partie, einen gezielten Resync und getrennte Speicherprüfungen. Die automatische Neubesetzung einer komplett verwaisten Gruppe hat einen [eigenen Prüfaufbau](UcpDE-KI-Wiederaufbau.md). Eine ganze Kampagne, der Karteneditor und der gleichzeitige Betrieb mit CrynCaras eigenen Eingriffen sind offen.
