# K23 und K33 · Wiederaufbau und leere Wachposten

Beide Schalter gehören zu [BugfixesAndQoL](../BugfixesAndQoL/src/Settings/BugfixesAndQoLViewModel.cs). Der Host stellt sie vor dem Spiel ein. Beide sind standardmäßig aus. Die Auswahl der Wachposten ist unabhängig von der Mauerreparatur. Wer nur das bisherige Verhalten möchte, lässt beide Optionen aus.

## K23 · KI-Burg wiederaufbauen

**Wann darf die KI räumen?** [AITowerRuinRepairFix](../BugfixesAndQoL/src/AI/Fixes/AITowerRuinRepairFix.cs) nutzt die zwei bereits installierten Prüfstellen der nativen Bauvorbereitung. UcpDE erweitert die enge Liste der entfernbaren Objekte. Hier entscheidet zusätzlich der konkrete Turmplan. Die Erweiterung greift nur bei einem der fünf Turmtypen. Sie ändert weder Gebäudeart noch Eigentümer im Speicher. Erst das Spiel führt bei einer Freigabe den normalen Abriss aus. Ein geräumter Platz garantiert noch keinen fertigen Turm.

| Hindernis | Entscheidung |
| --- | --- |
| Turmruine | Weiterhin gilt die vorhandene Option für Turmruinen mit passendem Turmtyp, Eigentümer, Kennung und Anker. Keine zusätzliche Freigabe für beliebige Ruinen. |
| Steinablage | Nur eine eigene, vollständig initialisierte Ablage ohne Arbeiter, Einheiten auf der Fläche, Steinvorrat oder Verweis eines Steinbruchs darf weichen. |
| Sammelplatz | Bei Ölkocherei, Ingenieurs- oder Tunnelgräbergilde prüft die KI die vorhandenen Typ- und Abstandsregeln auch für gerade entstehende Hauptgebäude. Ein passendes Hauptgebäude sperrt die Räumung. |
| Hauptgebäude oder fremder Platz dieser Typen | Geschützt, auch im großzügigeren Durchlauf nahe dem Bergfried. Die frühere Konfliktprüfung kann den Platz bereits gesperrt haben. |

Ein wichtiger Sonderfall ist der Steinbruch selbst. Seine Struktur 20 gehört zur normalen engen Abrissliste. Er kann dieselbe Turmfläche schneiden wie seine Ablage. Deshalb schützt die Erweiterung auch das Hauptgebäude. Sonst kann die KI die Ablage durch den Abriss des Steinbruchs indirekt verlieren.

**Wann repariert die KI eine Mauer?** Der Wert 12 in der Spielroutine ist eine Schadensschwelle. Die Höhe wird separat geprüft. [AiCastleLogistics](../BugfixesAndQoL/src/AI/Fixes/AiCastleLogistics.cs) lässt bei einem passenden Mauerauftrag auch 1 bis 11 Schadenspunkte zu, wenn die erhöhte Mauer der KI gehört und mindestens ein Stein vorhanden ist. Intakte Mauern bleiben unberührt. Ab 12 gilt das normale Spielverhalten. Die Option verändert nur die lokale Prüfung im Prozessorregister. Die weiteren Sperren des Spiels, die Gegnerprüfung und die Materialabrechnung laufen weiterhin. Der Mindestvorrat ist eine konservative Reserve, keine zusätzliche Abbuchung.

Technisch läuft der Weg über den AIV-Schritt bei `0x51790`, die Bauvorbereitung bei `0x5CD90` und für Mauern über `0x6CB20` nach `0x77CF0`. Der zusätzliche Hook prüft die Bytes ab `0x77D30` einschließlich des Vergleichs. Der Mehrspielerabgleich verlangt die Bereitschaft von Mauerprüfung und beiden Abrissprüfstellen. Die [native Übersicht](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/vanilla/ai.md) dokumentiert die geprüfte Fassung.

## K33 · Leere KI-Posten wieder besetzen

Zusätzlich muss die [Verteidigerverteilung](UcpDE-KI-Verteidigung-Transport.md) eingeschaltet sein. Das Beispiel mit vier Armbrustschützen zeigt den Unterschied. Bislang brauchte ein Ziel eine bereits eingetroffene Wache. Jetzt kann der erste Wechsel von 4 zu 0 auf 3 zu 1 führen. Die KI rekrutiert dafür niemanden und lässt die anderen drei Soldaten in ihrer Gruppe.

1. Die Reihenfolge belegter AIV-Positionen bestimmt die Rollen. Lücken im Positionsfeld zählen nicht mit. Reservierte Rollen, letzte Verteidigungsphase und ungültige Wege bleiben ausgeschlossen.
2. Eine gültige eigene Gruppe ohne Mitglieder darf wiederverwendet werden. Sind Gruppen-ID und globale Kennung beide null, wird erst bei einem konkreten Wechsel eine Gruppe angelegt. Für eigene wiederaufgebaute Turmdächer gilt eine [enge Ausnahme](#dachtest) bei einem nachweislich abgelaufenen Verweis. Andere widersprüchliche Kennungen bleiben unangetastet.
3. Der Zielpunkt muss frei sein und zur selben Wegkomponente gehören. Zulässig sind begehbare Flächen, eigene erhöhte Mauerplätze und eigene intakte Turmdächer. Eine Ruine ist kein Ersatzdach. Gleiche Wegkomponenten garantieren keine Ankunft bei nachträglicher Blockade.
4. Eine freie Wache am Geberposten wechselt die Gruppe und erhält einen persönlichen Marschbefehl. Die übrigen Mitglieder behalten ihre Aufträge. Pro Prüfung wechselt höchstens eine Einheit. Bei abgewiesener Zuweisung versucht die KI, die ursprüngliche Zuordnung wiederherzustellen. Nur eine von ihr neu angelegte, noch leere Gruppe mit derselben Kennung darf sie wieder freigeben.

## Prüfaufbau

[Einzelspieler](../Testmods/MultiplayerAcceptance/scenarios/SP-rebuild.json) und [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-rebuild-host.json) mit [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-rebuild-client.json) verwenden `4spielerkarte.map`. Das [Testszenario](../Testmods/MultiplayerAcceptance/src/PairedRebuildSteps.cs) erzeugt eine geprüfte ebene Fläche, Steinbruch, Ablage und Armbrustschützen. Es ruft für K23 die nativen Prüf- und Bauwege gezielt auf. Für K33 legt es zwei Positionen mit einer Lücke dazwischen fest. Den Gruppenwechsel und Marsch übernimmt die normale Simulation.

Das Szenario misst weder die Häufigkeit autonomer Bauentscheidungen noch den Materialverbrauch während einer langen Belagerung. Die früheren Belagerungsläufe mit Turmverlust prüften bereits besetzte Gruppen. Sie sind kein Nachweis für eine neue unbesetzte Gruppe.

## Ergebnisse vom 29.12.2026

| Prüfung | Einzelspieler | Multiplayer auf Host und Client |
| --- | --- | --- |
| Testschritte | 20/20 | 31/31 und 22/22 |
| Mauer | Schaden 1 → 0 | Schaden 1 → 0 |
| Gegenproben | Intakt, fremder Auftrag und fehlender Stein gesperrt | Alle drei gesperrt |
| Steinbruch | 60 mit Ablage 62 blieb erhalten | 68 mit Ablage 72 blieb erhalten |
| Separate Ablage | 63 nur leer und ohne Verknüpfung geräumt | 71 nur leer und ohne Verknüpfung geräumt |
| Neuer Wachposten | Einheit 75, Wechsel bei Tick 738, Ankunft bei 1.084 | Einheit 73, Wechsel bei Tick 740, Ankunft bei 1.086 |
| Besetzung direkt nach dem Wechsel | 3 und 1 | 3 und 1 |

Das Ankunftskriterium war höchstens ein Feld Abweichung je Achse. Beide Läufe erreichten Kachel 140714 neben Ziel 140715 nach 346 Ticks. Im MP stimmten die 11 fachlichen Meldungen einschließlich der neuen Gruppenkennung 1176 und alle 50 gemeinsamen Simulationsstichproben bis Tick 1.250 überein. Die acht zusätzlichen Client-Stichproben bis Tick 1.450 hatten kein Host-Gegenstück. Die Bilder beider Rechner wurden geprüft. Die Automation bestätigte die Rücksicherung auf beiden PCs.

**Entwicklung der Testfälle.** Im ersten Versuch traf die Turmfläche auch den Steinbruch. Die endgültige Prüfung deckt diesen Fall und zusätzlich eine räumlich getrennte, zeitweise verknüpfte Ablage ab. Eine im selben Tick erzeugte Testablage wurde noch nicht freigegeben. Die abschließende Prüfung erzeugt sie bei Tick 610 und prüft ihren Zustand bei 680. Im ersten Wachversuch fehlte die neue Gruppe. Für den reproduzierbaren Aufbau entstehen die Wachen 20 Ticks vor der Zuweisung. Die tatsächlichen Positionen, Gegnerabstände und Gruppen werden aufgezeichnet. Die Kampfprüfung im Mod blieb dabei unverändert.

**Reichweite.** Getestet wurde ein vollständig leerer Bodenposten ohne Gruppeneintrag. Der [spätere Belagerungstest](#dachtest) prüft den Weg vom Turmverlust bis zum wiederbesetzten Dach. Eine noch gültige leere Gruppe wurde nicht separat getestet. Die Sammelplätze der drei Produktionsgebäude, Holz- und Zinnenmauern und das Zusammenspiel mit den optionalen Eingriffen von ExtraFeatures wurden in diesen beiden Läufen nicht separat durchgespielt. Langzeittests bleiben verschoben.

### Reproduktion und Stand

- Laufzeitcode `dadbf202ab57a687a8d39d47706ec310d2f9a7c0`, Tests `00098ea192a43fa271033c05ec1f9ab8fb0ca729`. SHA-256 der getesteten BugfixesAndQoL.dll `E339B3F65B12982413EA08C83121E9AEFB1BBD129844CAB87FD370347B5C555B`.
- Spiel-DLL `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Vollständig geprüftes isoliertes APIShared-Paket zu `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, APIShared.dll `D27B1EE2B4D71C1BF9CE8F1D9C833553AE159824D8BB4D0B948AA0A23B5A9D8C`. Die lokale Buildmetadatei listet zusätzlich die abweichende SDK-Datei des Hauptworkspace über die Verzeichnisverknüpfung. Für die Wiederholung das tatsächlich ausgewählte isolierte SDK verwenden.
- Im Worktree mit demselben SDK über `Tests.ps1 doctor -ApiRoot <SDK-BepInEx> -Json` prüfen. `Tests.ps1 build -Test SP-rebuild -ApiRoot <SDK-BepInEx>` erstellt die Testmodule. Als Pluginlayout Script Extender, Fixes und das gebaute BugfixesAndQoL-Paket bereitstellen. Nacheinander `Tests.ps1 run -Test SP-rebuild -PluginLayout <Layout> -ApiRoot <SDK-BepInEx> -Timeout 620 -Json` und denselben Befehl für `MP-rebuild-host` über die gemeinsame Warteschlange ausführen. Bis zur Rücksicherung warten.
- Belege für SP `43bffd745a754f72bd6d66442de743de` und MP `paired-2663fb4ae629`. Für den Vergleich die Meldungen `REBUILD_` und die gemeinsamen `OBSERVE`-Ticks in den beiden Player-Logkopien verwenden.
- 3.805 Einstellungsprüfungen, Host-/Client-Presetprüfungen, auf den Mod begrenzte Quellprüfungen sowie die Suite-Validierung bestanden. Der isolierte Vergleich der nativen Wissensbasis meldete vor und nach der Ergänzung dieselben 15 Fehler, darunter fehlende Zuordnungen und ein in der Prüfauswahl nicht enthaltenes Datenbankziel.

<a id="dachtest"></a>

## K33 · Multiplayer-Belagerung mit leerem Ersatzdach am 29.12.2026

**Ergebnis.** Auf beiden Rechnern wechselte derselbe bereits vor dem Angriff vorhandene Armbrustschütze vom Nachbarturm auf das wiederaufgebaute Dach. Er stand dort 120 aufeinanderfolgende Ticks. Auf dem Nachbarturm blieben zwei Gruppenmitglieder. Der Test erteilte den Verteidigern nach der Einrichtung keine Befehle und wies ihnen keine Gruppen mehr zu.

| Tick | Beobachtung auf Host und Client |
| ---: | --- |
| 1.520 | 32 Ritter erhielten den Angriffsbefehl auf Turm 66/1102 mit 1.200 Lebenspunkten und zwei Wachen. Drei weitere Wachen standen auf Turm 67/1103. |
| 1.634 | Erster gemessener Schaden, 1.194 Lebenspunkte. |
| 2.620 | Der Turm war zerstört. Der Test befahl den Rückzug der Ritter und wiederholte ihn für verbliebene Angreifer einzeln. |
| 3.900 | Der Test baute Turm 88/1416 auf der freien ursprünglichen Fläche bei 464,381. Die ursprüngliche AIV-Position blieb eingetragen. |
| 3.950 | Neue Gebäudeidentität bestätigt, Zielkachel 147522 frei. |
| 4.100 | Vor K33 standen drei ursprüngliche Wachen auf dem Nachbarturm. Beide Dächer gehörten zur Wegkomponente 22. Der gespeicherte Gruppenverweis 4/1118 zeigte auf einen freien Platz. Nach K33 gehörte Wache 41/1109 zur neuen Gruppe 4/1422. |
| 4.187 | Die Wache erreichte exakt Kachel 147522 auf dem Ersatzdach. |
| 4.306 | Aufenthaltsprüfung bestanden, Besetzung 2 und 1. |

**Was der Test steuert.** Der [Aufbau](../Testmods/MultiplayerAcceptance/src/PairedRoofSteps.cs) setzt zwei direkt benachbarte Türme, Startgruppen, Angreifer, Rückzug und Wiederaufbau. Der [Belagerungsablauf](../Testmods/MultiplayerAcceptance/src/PairedCastleSteps.cs) verwendet einen normalen Angriffsbefehl. Das Spiel berechnet Schaden und Turmverlust. Der Test schreibt keine Lebenspunkte und setzt keine Ersatzwache ein. Die Bauentscheidung der KI mit eigenem Material prüft der [anschließende autonome Test](#autoturm). Die Beobachter lesen vor und nach dem regulären K33-Aufruf die Gruppen- und Einheitenkennungen. Die Screenshots beider Rechner wurden angesehen. Auf dem Host ist das Dach teilweise abgeschnitten, maßgeblich sind Gebäude-, Höhen-, Gruppen- und Positionsdaten.

### Zwei Vorläufe und die Korrektur

- Im ersten Lauf `paired-060816dc60c6` brach der Client nach dem Turmverlust wegen eines versehentlich übernommenen Schritts für einen separaten Resync-Test ab. Dieser Schritt entfällt hier. Der Host fand bei 20 Prüfungen noch die alte, nicht mehr auflösbare Rollenbelegung. Der Lauf ist kein erfolgreicher MP-Nachweis.
- In `paired-4b841465c2e1` bestätigten beide Rechner die veraltete Referenz. Zeitweise belegte eine andere lebende Gruppe 4/1667 denselben Index, später war er wieder frei. Die Wachen blieben trotz angenommener Rückzugsorder der Ritter im Kampf. Es fand kein Wechsel statt. Die 354 gemeinsamen Stichproben stimmten überein. Für den Abschlusslauf wurde deshalb ein erreichbarer, mindestens 100 Felder entfernter Rückzugsort verlangt und der Rückzug über Einzelbefehle an die ursprünglichen Angreifer abgesichert. Die Kampfprüfung blieb unverändert.
- Die frühere Verteilung übersprang jeden nicht auflösbaren Eintrag mit gespeicherter ID. Jetzt prüft sie bei aktiver Erweiterung am eigenen freien Turmdach, ob der betreffende Gruppenplatz leer oder bereits mit einer anderen globalen Kennung belegt ist. Vor der Neuanlage wird das erneut geprüft. Beim Eintragen muss die gespeicherte Kombination noch unverändert sein. Eine inzwischen dort lebende andere Gruppe wird weder übernommen noch gelöscht. Unvollständige Verweise, eine laufende Initialisierung und falsche Eigentümer bei identischer Kennung bleiben gesperrt. Die MP-Kennung der Verteidigerverteilung wurde auf `ai-post-balance-v4` angehoben.

### Nachweis und Wiederholung

- Abschlusslauf `paired-2aed2f6342c5`, [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-castle-roof-host.json) 35/35 und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-castle-roof-client.json) 26/26 bestanden. 179 gemeinsame OBSERVE-Stichproben bis Tick 4.475 und 21 ausgewählte Ereignisse stimmten überein. Sechs spätere Client-Stichproben bis Tick 4.625 hatten kein Host-Gegenstück. Die Queue bestätigte die Rücksicherung auf beiden PCs.
- Spiel-DLL wie oben. APIShared aus dem Hauptworkspace mit Full-Beleg zu `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, DLL-SHA-256 `EA7EC1F13BC8CDBD37BF32F8148A033F6EF4F75961617D13FC2640FEB3FAD53A`. Laufzeitcode `dffbe55ef6d991c02ae0b7a8e7731d2f0e4f3f2d`, BugfixesAndQoL.dll `6B6D102BB90B31B72111882DB80DBB6DF7FE63A6479CF29703990DF617ED4D68`, Tests `41842e76fb7c134a42bf06dfc0e6c2375354dfbc`.
- Wie oben mit dem geprüften SDK und dem Layout aus Script Extender, Fixes und BugfixesAndQoL über die gemeinsame Queue starten. Für Build und Lauf jeweils `MP-castle-roof-host` auswählen. Die Szenarien aktivieren und prüfen beide Verteidigungsoptionen. Der Client benötigt keine künstliche Desynchronisation. Für den Vergleich die Player-Logkopien nach `ROOF_`, `CASTLE_BUILD`, `CASTLE_ATTACK`, `CASTLE_HIT`, `CASTLE_WITHDRAW`, `CASTLE_LOSS` und den gemeinsamen `OBSERVE`-Ticks filtern.

<a id="autoturm"></a>

## K23 und K33 · Autonomer Wiederaufbau im Multiplayer am 29.12.2026

**Ergebnis.** Die KI baute den zerstörten Turm auf beiden Rechnern selbstständig am ursprünglichen Standort wieder auf. Sie bezahlte 15 Steine und besetzte das Dach anschließend mit einer Wache vom Nachbarturm. Im Abschlusslauf gab der Test der KI keinerlei Material. Eine Änderung am Spielmod war für diesen Fall nicht nötig.

### Ablauf ohne Materialzugabe

| Simulationstick | Auf beiden Rechnern beobachtet |
| ---: | --- |
| 300 | Die Spielroutine hatte die beiden Türme aus den AIV-Schritten 9 und 10 bei (418,265) und (418,270) vorgebaut. Der erste gemessene Steinvorrat betrug 0. |
| 1.520 | 32 Ritter erhielten den Angriffsbefehl auf den besetzten Turm 30/1010 mit 1.200 Lebenspunkten. |
| 1.622 | Erster Schaden, 1.194 Lebenspunkte. |
| 2.606 | Turmverlust und Rückzugsbefehl. Die ursprüngliche Position blieb im Burgplan. |
| 12.000 | 179 reguläre Aufrufe des betreffenden Bauschritts nach dem Verlust. Der Platz war noch leer, der AIV-Status weiterhin Built mit Wartewert 10. |
| 12.506 | Ersatzbau bestätigt. Der 190. beobachtete Aufruf von Schritt 9 hatte Erfolg. Der Steinvorrat fiel während des Aufrufs von 150 auf 135. Das Spiel vergab erneut Gebäudenummer 30, jetzt mit globaler Kennung 1297. |
| 12.740 | Alle drei Wachen standen zunächst auf dem Nachbarturm. Die KI ersetzte den veralteten Gruppenverweis 4/1074 durch 4/1307 und schickte Armbrustschütze 32/1066 los. |
| 12.826 bis 12.945 | Die Wache blieb ab ihrer Ankunft 120 aufeinanderfolgende Ticks auf dem neuen Dach. Am Ende stand sie exakt auf Kachel 71844. Besetzung der beiden Gruppen 2 und 1. |

**Warum die Wartezeit wichtig ist.** Zwischen Verlust und Ersatz lagen in beiden Läufen 9.900 Simulationsticks. Die [native Prüfung](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/vanilla/ai.md) kennt eine spielerbezogene Schwelle und einen separaten Wartewert je Bauschritt. Im Abschlusslauf sank der Wert erst beim 180. Aufruf auf 9, beim 189. auf 0 und stand nach dem Neubau wieder auf 10. Die Zahl der Aufrufe zählt auch frühe Rückgaben. Sie belegt keine 189 fehlgeschlagenen Platzierungen. Die gemessene Dauer gilt für diese Testwelt und ist keine feste Frist für andere Lords.

### Abgrenzung und Belege

Der [Test](../Testmods/MultiplayerAcceptance/src/PairedAutoTowerSteps.cs) ergänzt in der privaten Lobby eine Kopie des lokalen DoNothing-Plans um zwei benachbarte Türme. Die Originaldateien bleiben unverändert. Der Test legt Startgruppen und Wachpositionen fest, lässt die Ritter angreifen und befiehlt ihnen nach der Zerstörung den Rückzug. Die KI entscheidet danach über den Ersatzbau und den Wachwechsel. Der Beobachter von APIShared prüft den normalen, nicht erzwungenen Aufruf mit FreeOrForced=0 und RestrictedMode=0, die erfolgreiche Rückgabe, den Materialabzug, Eigentümer, Gebäudetyp, Standort und neue globale Kennung. Kein direkter Gebäudebau, kein Zurücksetzen des AIV-Schritts und kein Versetzen einer Ersatzwache durch den Test.

| Lauf | Host / Client | Gemeinsame Stichproben | Steinvorrat beim Bau |
| --- | --- | --- | --- |
| Vorlauf mit 40 zusätzlichen Steinen bei Tick 300, `paired-674fa7abb8b0` | 39/39 und 28/28 | 521/521 bis Tick 13.025 | 190 → 175 |
| Abschlusslauf ohne Materialzugabe, `paired-ddc0ecaf5b0a` | 40/40 und 29/29 | 523/523 bis Tick 13.075 | 150 → 135 |

In beiden Läufen stimmten außerdem je 81 Ereignisse aus den Player-Logkopien überein. Verglichen wurden AUTO ohne die reine Host-Lobbymeldung, ROOF sowie CASTLE_BUILD, ATTACK, HIT, WITHDRAW und LOSS. Elf bzw. sechs spätere Client-Stichproben hatten kein Host-Gegenstück. Die Bilder beider Rechner wurden angesehen. Wegen des angeschnittenen Dachs auf dem Host sind die Gebäude- und Einheitenkennungen sowie die Positionsdaten für den Nachweis entscheidend. Beide Rücksicherungen wurden verifiziert.

Die [anschließenden K16-/K52-Tests](UcpDE-KI-Handel-Turmgeraete.md) ergänzen Materialmangel, verbleibende Ruinen, Speichern und Laden, erneuten Verlust sowie Beschuss.

Der Bauplatz war vor dem erfolgreichen Bau frei. Der Lauf isoliert daher weder die Räumung einer stehen gebliebenen Ruine noch den Anteil von K23 gegenüber Vanilla. Auch das Beschaffen von Stein bei dauerhafter Knappheit oder Bauen unter fortgesetztem Beschuss war nicht Gegenstand dieses Tests.

### Wiederholung

1. Teststand `1a075ae17e57155d1f9850d12a6dfd4a7280f3eb`, Laufzeit-DLL und Spiel wie beim Dachtest. Isoliertes APIShared mit Full-Beleg zu `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, DLL-SHA-256 `D27B1EE2B4D71C1BF9CE8F1D9C833553AE159824D8BB4D0B948AA0A23B5A9D8C`.
2. Wie oben über Tests.ps1 mit `MP-auto-tower-host` bauen und starten. [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-auto-tower-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-auto-tower-client.json) verwenden 4spielerkarte.map mit festen Positionen und regulären hohen Startressourcen. Der Host prüft die beiden DoNothing-Quelldateien vor dem Einrichten. AIV-Prüfsumme `F784D0318A76F4CC`, Rohpositionen 6661 und 6161.
3. In beiden Logkopien AUTO_BUILT und ROOF_DONE gemeinsam auswerten. Der Abschlusslauf verlangt einen fallenden Steinvorrat während des Bauaufrufs. Die ursprüngliche und die neue globale Gebäudekennung müssen verschieden sein, auch wenn die Gebäudenummer identisch ist.
