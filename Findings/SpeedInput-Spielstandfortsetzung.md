# Speed & Input mit Spielstandfortsetzung im Einzel- und Mehrspieler

31. Dezember 2026. **Speichern, Laden und die erzwungene Reparatur gelangen. Host und Client blieben im Kontrolllauf synchron. Der geladene Spielverlauf weicht später von einer ununterbrochenen Partie ab.** Der Vergleich mit Lauf 614 ohne Speed & Input zeigt dieselben wesentlichen Abweichungen. Das grenzt die Ursache ein, belegt aber keine vollständige Ursachenkette.

## Einzelspieler

- SP-fauna auf testanimals.map, 34/34 Schritte. Zweimal speichern, weiterspielen, zum Menü zurückkehren, laden und erneut weiterspielen. Die gespeicherten Vorteilseinstellungen 1 und 4 wurden korrekt wiederhergestellt. Lord 2 hatte zunächst 135.000/135.000, beim zweiten Laden nach gezielter Verletzung 67.500/135.000 Lebenspunkte.
- Beim ersten Laden stimmten 2.239 erfasste Einheitendatensätze der Stichprobe und 265 Herdendatensätze mit dem Vergleich für Tick 374 überein. Verglichen wurde das Ende von Tick 373 mit dem nächsten Tick-Eintritt. Bei 410 und 450 keine Unterschiede der verglichenen Sätze. Bei 640 und 644 jeweils eine Abweichung bei Hofnarr 2698, Typ 57. Keine Unterschiede der erfassten Tier- und Herdendaten an diesen Messpunkten. Hauptzufallsindex und -wort stimmten bei beiden Ladevorgängen über 439 bzw. 392 gemeinsame Ticks überein. Der zweite Test verändert ab Tick 766 absichtlich Vorteil und Lord-Lebenspunkte.
- SP-perf-combo-fast, 14/14 Schritte. Separater Lauf bei Tempo 900 mit 0, 1 und 128 ausgewählten Einheiten. Keine fehlerhaften Daten in 43.276 Auswahlkopien. Kompakte Arrays vermieden rund 71,8 MB Nutzdaten je Sekunde, Generation-0-Bereinigungen 51 → 21. Die Option bleibt standardmäßig aus.

## Multiplayer mit Speichern und Laden

MP-adv-rng-host und -client, 44/44 und 26/26 Schritte. Zwei menschliche Spieler und sechs KIs, AcrossTheStream.map, Startseed 1798677692. Beide Archive bestanden die Prüfung und enthielten Tick 392. Nach dem Wechsel übers Menü begann die Aufzeichnung im geladenen Spiel bei Tick 393. Die Zufallstabelle mit 20.000 Werten, Seed, Index 1571 und Wort 31053 entsprachen dem weitergespielten Vergleich.

Host und Client stimmten in 1.340 gemeinsamen Tick-Eintritten vor und 829 nach dem Laden überein. Geprüft wurden Spielmodus, Vorteil, Phase, primärer Zufallsindex und -wert, Lordzustände, Gold, Holz, Stein und Eisen sowie die erfassten Steuerdaten.

| Erster beobachteter Unterschied zwischen geladenem und ununterbrochenem Verlauf | Mit Speed & Input, Lauf 616 | Ohne Speed & Input, Referenz 614 |
|---|---|---|
| Hofnarr 11382, Weglänge | Tick 516, 11 → 9 | Tick 516, 11 → 9 |
| Primärer Zufallsindex und Wert | Tick 820, 3029/8270 → 3028/30324 | Tick 820, 3029/8270 → 3028/30324 |
| Gold von Spieler 4 | Tick 1106, 27.712 → 27.787 | Tick 1106, 27.712 → 27.787 |

In der Referenz begann die geladene Messung bei Tick 397. Der Vergleich nutzt jeweils identische Simulationsticks. Dass die geladenen Rechner miteinander übereinstimmen, schließt einen Unterschied zur ununterbrochenen Partie nicht aus. Insbesondere sollten die Wegdaten der Hofnarren vor Tick 516 separat untersucht werden. Ein ursächlicher Zusammenhang mit dem Goldunterschied ist offen.

## Multiplayer mit Resync nach dem Laden

MP-adv-round-host und -client, 44/44 und 27/27 Schritte. Archive auf beiden PCs bei Tick 388, Fortsetzung ab 389. Der Client änderte bei 424 die Lebenspunkte eines Lords von 150.000 auf 149.999. Bei Reparaturbeginn wurden zusätzliche Werte verfälscht. Bei Tick 608 bestätigten beide Rechner die Reparatur. Host 987 ms, Client 1.029 ms. Zwei von 24 Datensätzen wurden angefordert und 1.371 Byte übertragen.

| Messwert | Manipulierter Client | Nach Reparatur bei Host und Client |
|---|---:|---:|
| Lord 11379 | 149.999 | 150.000 |
| Vorteil | 2 | 5 |
| Primärer Zufallsindex und Wert | 17 / 13357 | 2389 / 8125 |
| Herde 9126, Zähler | 44 | 7 |
| Hirsch 9127, Tempo | 47 | 1 |

In sämtlichen 609 gemeinsamen Folgeticks 609 bis 1217 stimmten die oben genannten laufend erfassten Spielwerte der Rechner überein. Die Tierwerte wurden bei der Reparatur separat geprüft. Der Resync gleicht den Client an den Host an. Er stellt keinen früheren alternativen Partieverlauf wieder her.

## Separater MP-Test für Kamera und Trigger

MP-perf-resync-host und -client, 21/21 und 17/17 Schritte. Vor und nach der Reparatur bei Tick 2016 blieb genau ein produktiver Trigger-Prefix aktiv. Der beschleunigte SP-Pfad blieb im MP inaktiv. Während der Kamerafahrten bei gleicher Tickzahl sank die Zahl der angezeigten Minikartenbilder auf dem Host von 1.422 auf 493 und auf dem Client von 1.268 auf 548. Keine fehlerhaften Daten bei 5.781 Auswahlkopien. Dieser Lauf prüft die Kamera separat vom Save-Test.

## Quellen und Nachweise

Die fünf Aufträge liefen über Tests.ps1 auf Hintergrunddesktops mit gemeinsam abgestimmter Queue und isoliertem SDK. Alle meldeten die Wiederherstellung. 227 Prüfschritte bestanden. Der automatische Teststatus bewertet die vorgesehenen Prüfungen. Die zusätzlichen Zeitreihenvergleiche oben erfassen auch Unterschiede, die keinen Testabbruch auslösen.

| Szenario | Queue | Lauf |
|---|---:|---|
| SP-fauna | 678 | 202a18254cec48d79d9f17c9164e6261 |
| MP-adv-rng-host | 679 | 616 / paired-1786eec97525 |
| MP-adv-round-host | 681 | 617 / paired-d19866ddb47f |
| SP-perf-combo-fast | 683 | 60a3ac7e27ad40d0b9989eca629da639 |
| MP-perf-resync-host | 684 | 618 / paired-b423eaa71163 |

Referenz ohne Speed & Input aus dem Savegame-Projekt, gepaarter Lauf 614 (paired-df3155c50445). Vergleich anhand der TRACE-, FOOL- und RNGCONTROL-Zeilen in den jeweiligen Player-Logs. Die beteiligten Mods waren BugfixesAndQoL 1.0.289, Speed & Input 0.6.0, Pathfinding 0.1.51, Script Extender 2.15.2 und Fixes 1.31.1 mit MakeDesync 0.2.2 als Testwerkzeug. Zustand mit lokalen Änderungen, Git-Basen wie im [vorigen Bericht](SpeedInput-Resync.md).

| Datei | SHA-256 |
|---|---|
| APIShared 0.127.7 mit Tierzuständen | 2D4566D82DB1CBC011B2181EB18E64090998F6BE1074FBDD9AAF98F520FF74F4 |
| Speed & Input | 59328A57DB863CF5CD8B6CFA2336A015C46C08418D3AA0B862A2B95D3FA768D9 |
| BugfixesAndQoL | 059CCD7A0943B468DA401990E7564739D6D22AA75658C5429B9FC753984F3126 |
| Pathfinding | F4EEA13A9E74208EEE3B9AD8516F8E455E016CF535592449D2C0540A4CDA15C9 |

Für eine Wiederholung die AdvProbe-Quellen aus dem Archiv des Savegame-Projekts unter `.work/t/postsave/002/Tiere.zip` verwenden. Tests.ps1 doctor -Json und validate -Suite AdvProbe ausführen. Die Module AdvProbe und PerformanceAcceptance gegen das isolierte SDK bauen. Je Szenario `./Tests.ps1 run -Test <Kennung> -ApiRoot <SDK-BepInEx> -PluginLayout <Layout> -Timeout 1200 -Json`. Die SP-Speichertests liefen bei normalem Tempo. Tempo 900 wurde separat geprüft.
