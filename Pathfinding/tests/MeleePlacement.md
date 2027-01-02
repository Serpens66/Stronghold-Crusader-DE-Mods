# Pathfinding 0.1.39 – Nahkampf und Mauerplätze

## Messung am 24.12.2026

Ausgangsstand `f5265d0db88efc237bc6a4babc189ce1b766b812`, installierte Pathfinding.dll 0.1.38 mit SHA-256 `6000FCC1578721D78F038F7D7A0E23270CA2F62D6C8508086CF70AAA9AB7F6D6`. APIShared 0.102.6 und CrusaderDE.dll `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Die Tests verwenden test_pathfinding.map, Script Extender und BugfixesAndQoL. Der Testläufer protokolliert die einzelnen Eingaben und prüft die Rücksicherung.

Die Szenarien `SP-pathfinding-placement-perf-assassins` und `SP-pathfinding-placement-perf-building` über Tests.ps1 mit dem jeweiligen PluginLayout ausführen. Die erste Messung pro Größe separat auswerten. Je 30 weitere Klicks pro Größe, erst die Referenz und danach die geänderte Variante. Die Assassinen greifen auf die Mauer bei (373,400) im Editor zu. Die Streitkolbenträger erhalten einen Gebäudebefehl hinter den Leitern in einer Partie. Die Messungen betreffen die Befehlsübernahme bis zum äußeren Post-Ereignis. Das Erreichen der Ziele wird separat geprüft.

| Gruppe | Build | Erster Klick ms | Median ms | P95 ms | Maximum ms | Median Platzvergabe ms | Median längster Klickframe ms |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 32 Assassinen | 0.1.38 | 66,32 | 29,65 | 36,04 | 54,82 | 10,53 | 33,45 |
| 32 Assassinen | 0.1.39 | 53,74 | 19,70 | 36,99 | 39,35 | 0,41 | 18,40 |
| 100 Assassinen | 0.1.38 | 50,37 | 47,67 | 60,38 | 76,79 | 10,95 | 51,78 |
| 100 Assassinen | 0.1.39 | 34,21 | 37,71 | 51,09 | 60,22 | 0,48 | 41,44 |
| 200 Assassinen | 0.1.38 | 72,56 | 71,61 | 85,68 | 105,83 | 11,13 | 78,39 |
| 200 Assassinen | 0.1.39 | 69,02 | 64,54 | 79,27 | 99,78 | 4,52 | 67,67 |
| 750 Streitkolbenträger | 0.1.38 | 102,25 | 53,35 | 90,53 | 92,73 | – | 57,48 |
| 750 Streitkolbenträger | 0.1.39 | 106,42 | 50,98 | 72,28 | 83,14 | – | 56,43 |

Die erste Implementierung mit getrennter Rückwärtssuche für jeden Gebäudeplatz brauchte im Median 88,80 ms. Die erneute Messung mit gemeinsamem Anlauf und geprüften gerichteten Anschlusswegen ergab 50,98 ms. Die Einzelmessungen des ersten Klicks und das P95 bei 32 zeigen, dass einzelne Klicks weiterhin länger dauern können. Die Medianwerte der Hover-Framezeiten lagen in allen Gruppen zwischen 3,35 und 3,47 ms.

## Prüfgrenzen

Auf der isolierten Testmauer gibt es 101 Kacheln einschließlich Treppen. Bei 200 Assassinen lagen alle 101 oberen Endpositionen exakt auf dem jeweiligen Marker. 99 weitere Einheiten erhielten eigene Bodenplätze. Am Ende des Laufs nach 4500 Ticks standen 95 auf Boden und vier auf einer anderen Mauer. Die Prüfung der Endpositionen bleibt fehlgeschlagen. Der Nachweis der nativen Leerlaufbewegung innerhalb von zwei Kacheln um einen Marker belegt keine exakte Belegung. Ein eigener Test mit 200 gleichzeitig verfügbaren oberen Plätzen steht aus.

Die Messreihen wurden nach Build getrennt durchgeführt. Für die Mauer gilt der Stand vor der abschließenden Optimierung der Angriffsrouten. Keine Aussage über andere Rechner, langfristigen Speicherbedarf oder alle Kombinationen von Übergängen.

## Ingame-Nachweise

Geprüfte Pathfinding.dll mit SHA-256 `2300423A8C6359BB45929BB2F529273AD508FB23FA8C192CBB08DF3E7ECBCA94`. Die native Code-Sektion beider Hilfsbibliotheken entspricht der des vollständigen Builds. Die Zeitstempel des Linkers unterscheiden sich.

- `SP-pathfinding-melee-direct-repeat` und `SP-pathfinding-melee-spread-repeat` auf freiem Feld mit wechselnder Auswahlreihenfolge und Wartezeit. Aktiv in zehn von zehn Durchläufen 750 verschiedene Urheber von Nahkampftreffern am gewählten Ziel, 16 Kontaktplätze mit 46 oder 47 Einheiten. Ausgeschaltet in zehn von zehn Durchläufen 750 eindeutige Plätze, davon 16 Angriffsaufträge. Die ausgeschaltete Variante prüft Treffer nur bis zum ersten Schadensereignis.
- `SP-pathfinding-melee-building-spread` hinter Leitern zweimal 750 Zuweisungen und Schaden am Zielgebäude, 642 bzw. 651 verschiedene Marker. Im aktiven Modus 12 Plätze mit 62 oder 63 Angreifern. Der Gebäudetest weist keinen Treffer jedes einzelnen Angreifers nach.
- `SP-pathfinding-attack-unit-ladder-transition` und `MP-pathfinding-target-ladder-host` für einen verfolgten Gegner beim Regionswechsel. Host 18 und Client 10 Prüfschritte bestanden. Getrennte Prüfung der 750er-Verteilung im Mehrspieler steht aus.
- `SP-pathfinding-climb-resave-placed` mit zweimaligem Laden und vier vorgemerkten Angriffen auf ein Gebäude, 26 Schritte einschließlich des zweiten Ladens bestanden. Das separate Szenario mit einer im selben Prozess neu erstellten Karte kam nicht über die Kartenauswahl hinaus.
- `SP-pathfinding-shift-blocked-attack` mit 26 Schritten und `SP-pathfinding-attack-matrix` mit 63 Schritten bestanden. Der Grabenaufbau der Angriffsserie wurde weiter von der Festung entfernt. Die Prüfung aller Felder blieb erhalten.

## Gruppenangriffe von Assassinen ab 0.1.40

Geprüfte Pathfinding.dll 0.1.40 mit SHA-256 `9E8B8C67A987518BF912C443CA168091DBCBF5636FCCE4BA47C75E141453C04C`. Auf test_pathfinding.map ohne aufgestellte Leitern mit dem gleichen Startbereich und 200 Assassinen je Zieltyp testen. In `SP-pathfinding-assassin-attack-perf` ist das Ziel die Hütte bei (369,396). In `SP-pathfinding-assassin-unit-perf` steht ein feindlicher Schwertkämpfer auf der anderen Seite der Mauer. Die beiden Szenarien messen vom Klick bis zum Post-Ereignis. Den ersten Klick getrennt erfassen und aus den nächsten 30 den Median sowie den 29. sortierten Wert als P95 bestimmen. Der letzte Befehl läuft bis zum Schadensnachweis weiter.

| Ziel | Stand | Erster Klick ms | Median ms | P95 ms |
| --- | --- | ---: | ---: | ---: |
| Hütte | 0.1.39 | 378,5 | 336,3 | 369,2 |
| Hütte | 0.1.40 | 68,6 | 22,9 | 37,5 |
| Hütte | 0.1.41 | 67,0 | 23,0 | 35,5 |
| Schwertkämpfer | 0.1.39 | 282,1 | 216,0 | 240,3 |
| Schwertkämpfer | 0.1.40 | 59,5 | 17,9 | 38,5 |
| Schwertkämpfer | 0.1.41 | 57,8 | 18,1 | 22,9 |

Bei der Hütte blieben alle 200 Zielbindungen erhalten, zwölf Plätze mit 16 oder 17 Angreifern, Gesundheit von 20000 auf 19930. Beim Schwertkämpfer trafen alle 200 Assassinen, verteilt auf 16 Plätze mit 12 oder 13 Angreifern. Die Messreihen wurden getrennt durchgeführt. Der Vergleich betrifft die Befehlsübernahme. Einheitenangriffe verwenden eine eigene Zeitmessung ohne die Methodeninstrumentierung des Gebäudetests.

Dieselben Belegungen, Trefferzahlen beim Einheitenangriff und derselbe Gebäudeschaden wurden mit 0.1.41 (Pathfinding.dll SHA-256 `7E7FC45A99A23A630E352E5875C2BF7FDAC87F6A6B76D19108615A344917A858`, APIShared 0.102.6) erneut gemessen. Die beiden Läufe belegen keine allgemeine Verbesserung der P95-Zeit. Beim Gebäude misst der Test die Auftragsbindung jedes Mitglieds und den Gesamtschaden, keine individuellen Treffer.

Die Tests in AssassinPathfinding.Tests verwenden zusätzlich zwei isolierte Kacheln in beiden Richtungen. Move und Angriff müssen nur für den echten Kletterübergang einen positiven Gruppennachweis liefern. Eine gewöhnliche Verbindung, der gesperrte Vorratslager-Übergang, ein anderes Ziel, eine fremde Gruppe und ein nachträgliches Veto dürfen ihn nicht liefern. FriendlyMoatMovement.Tests kontrolliert den Start bei Next2 und die Trennung von Cursor, Leiterprüfung und Befehlszulassung.

## Endpositionen und Mehrspieler ab 0.1.42

`SP-pathfinding-assassin-slots` misst auf test_pathfinding.map die zusammenhängende Mauerfläche am Ziel (373,400). Von 200 Assassinen müssen 101 ihren jeweils eigenen Platz oben einnehmen. Die übrigen 99 müssen ihren eigenen Bodenmarker tatsächlich besuchen. Die Endpositionen müssen auf erreichbarem Boden liegen und eindeutig bleiben. Nach dem Besuch darf die native Kollisionsauflösung die Einheit versetzen. Die Serie enthält zusätzlich 32, 33, 34, 100, 101 und 102 Einheiten und variiert bei 200 die Auswahlreihenfolge und Klickdauer.

Der Vergleich mit 0.1.41 ergab 101 korrekte Mauerpositionen. Vier weitere Assassinen standen nach der nativen Kollisionsauflösung auf einer anderen Mauer. Der erste Korrekturversuch hielt alle 99 am Boden, ließ aber zweimal eine Doppelbelegung zu. Die Suche prüft jetzt die Belegbarkeit des Zielplatzes getrennt von der Begehbarkeit des Weges. Die Regression in ManualRecoveryHarness prüft einen belegten Anfang von 24 Feldern.

`MP-pathfinding-assassins-host` und der zugehörige Client verwenden Back to Back.map mit zwei menschlichen Gegnern. Beide erzeugen im gleichen Simulationstick einen geschlossenen Mauerring, einen stationären gegnerischen Schwertkämpfer und 200 Assassinen auf der anderen Seite. Der Test ruft den nativen Angriffsbefehl auf beiden Rechnern synchron auf. Er prüft die Simulation, nicht die Übertragung eines einzelnen Mausklicks. Die beiden OBSERVE-Zeilen pro Rechner enthalten die Zielplätze je Einheit sowie die IDs der tatsächlichen Angreifer und den Tick des letzten Ersttreffers. Vergleiche beide Protokolle ab dem Feld `tick=` einschließlich der IDs. Ein Schadensereignis derselben Einheit zählt nur einmal.

Geprüft mit APIShared 0.102.6 und Pathfinding 0.1.42, SHA-256 der Pathfinding.dll `133413638145D0DEFC6B750D6A2C4948FDA0EDF7A93DBA241F7B089713A0BA2B`. Der Einzelspieler bestätigte alle 29 Schritte. Bei allen zehn 200er-Befehlen standen 101 Assassinen exakt auf den 101 Mauerzielen. Alle 99 übrigen Einheiten besuchten ihre Bodenmarker und standen am Ende auf 99 verschiedenen Bodenfeldern, davon 59 bis 64 auf dem ursprünglichen Marker. Bei 32, 33, 34, 100 und 101 Einheiten standen alle exakt auf ihren Mauerzielen, bei 102 blieben 101 oben. In der Mehrspielerpartie waren die 200 Zuweisungen auf 16 Kontaktplätze bei Tick 261 und die 200 Treffer-IDs bei Tick 1067 auf beiden Rechnern identisch. Host 20 und Client 10 Schritte bestanden.
