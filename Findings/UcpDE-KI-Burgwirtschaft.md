# Feuerwehr, KI-Wirtschaft und Gebäudezugänge

[Integrationsübersicht](UcpDE-Integration.md) · [Vergleich K27](CrusaderDE-devCara-Vergleich.md#k27) · [K21](CrusaderDE-devCara-Vergleich.md#k21) · [K22](CrusaderDE-devCara-Vergleich.md#k22)

## Einstellungen und Empfehlung

Alle sieben neuen Optionen in BugfixesAndQoL sind zunächst aus. Der Host gibt sie in der Lobby vor. Für einen ersten Versuch empfehle ich die Türsuche und die Wohnraumreserve. Die engeren Schutzregeln geben ausdrücklich einen Teil des bisherigen Schutzes auf. Das ist besonders beim Notabriss relevant.

| Option | Voraussetzung | Wirkung |
|---|---|---|
| Umwege der Wasserträger begrenzen | Zuteilung zum nächsten Brand aktiv | Maximal 40 zusätzliche Felder zum Ausweichziel. |
| KI-Notabriss nur bei Wehrbauten und Gilden verhindern | Schutz vor Panikabriss aktiv | Nur die native Kategorie 3 bleibt geschützt. |
| KI-Stillstand nur bei Verarbeitern verhindern | Schutz vor Stillstand bei Rohstoffmangel aktiv | Acht verarbeitende Betriebstypen behalten Schutz. |
| Fünf freie KI-Wohnplätze vorhalten | Geplante Hütte und mehr als zwölf Wohnplätze | Bei weniger als fünf freien Plätzen lässt die Wohnraumprüfung den Bau zu. |
| Stattdessen acht freie Bauern anstreben | Wohnraumreserve aktiv | Unter acht wartenden Bauern lässt die Prüfung den Bau auch bei vielen freien Betten zu. |
| Blockierte KI-Eingänge verlegen | Aktive KI, bestehender Eingang | Das Spiel sucht einen Ersatz für einen örtlich blockierten Eingang. |
| Abgeschnittene KI-Lager erhalten | Kornspeicher oder Waffenkammer | Die KI darf das Lager auch ohne Weg behalten. |

Die Einstellungstexte sind auf Deutsch und Englisch ausgearbeitet. Wie bei den bisherigen Entwürfen auf diesem Zweig enthalten die übrigen Sprachdateien vorerst die englischen Texte.

## K27 · Feuerwehr

[Zielsuche](../BugfixesAndQoL/src/Buildings/WaterboyTargetReservationRuntime.cs) und [Reservierungen](../BugfixesAndQoL/src/Buildings/WaterboyReservationLedger.cs)

Die native Suche liefert erreichbare Brände des eigenen Teams in aufsteigender Entfernung. Die bestehende Verteilung berücksichtigt bereits besetzte Brandherde und Gebäudeverbünde. Ein näherer Helfer darf einen noch laufenden Kollegen ablösen. Ein bereits löschender Helfer behält sein Ziel. Ein Wasserwurf löscht den ganzen Verbund. Daher gibt es keinen neuen Zuschlag pro Helfer und keine Doppelbesetzung desselben Brands durch denselben Spieler.

Neu ist der Abbruch bei langen Umwegen. Ausgangspunkt ist das erste für diesen Helfer sichtbare native Ergebnis vor dem Überspringen belegter Brände. Wie Vanilla und die bestehende Reservierung verwenden wir die Summe der Achsabstände. Bei 5 Feldern zum ersten Brand bleibt ein Ausweichziel in 45 Feldern zulässig. Bei 46 Feldern wartet der Helfer. Sobald der erste Brand erlischt, kann der entfernte Brand selbst zum nächsten Ziel werden. Die Grenze ist keine feste Reichweite. Ein lange besetzter Nahbrand kann allerdings die Hilfe für entfernte Ziele verzögern. Die Wiederentzündungsfrist bleibt unverändert.

## K21 · Wirtschaft

**Geldnot.** Der [Notabriss](../BugfixesAndQoL/src/AI/Economy/AIEmergencyDemolitionHook.cs) verwendet weiterhin den Eingang der Abrissroutine. Damit bleiben Notfallstrategie, Meldungen und sonstige Entscheidungen erhalten. Ohne Schutz entscheidet das Spiel. Mit Schutz werden weiterhin alle Notabrisse samt Erstattung unterdrückt. Die neue Einschränkung schützt nur Türme, Haupt- und Innentore, Zugbrücken, beide Gilden und Ölkessel. Der Name „Mauerschutz“ wäre ungenau. [Nativ geprüfte Kategorien](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_EMERGENCY_DEMOLITION.md)

**Wichtig für die Balance.** Ein einziger Aufruf kann sämtliche Gebäude einer freigegebenen Kategorie verkaufen. Deshalb empfehle ich, den umfassenden Schutz zunächst eingeschaltet zu lassen. Die neue Einschränkung ist für Spieler gedacht, die der KI wirtschaftliche Opfer erlauben möchten.

**Rohstoffmangel.** Der [Schlafzustand](../BugfixesAndQoL/src/AI/Economy/AIResourceShortageSleepPolicy.cs) wird nach dem normalen Planer ausgewertet. Die enge Auswahl umfasst Mühlen, Bäckereien, Brauereien, Bogenmacher, Schmiede, Lanzenmacher, Rüstungsschmiede und Gerbereien. Die übrigen 13 bisher geschützten Typen folgen der normalen KI-Entscheidung. Die Einzelpause bleibt unabhängig. Die vorhandene Bedarfsberechnung ignoriert eine tatsächlich schlafende Bäckerei. Der Eingriff löscht lediglich die vom Planer angeforderte Pause und bestellt selbst kein Mehl.

**Wohnraum.** [AiCivicRules](../BugfixesAndQoL/src/AI/Economy/AiCivicRules.cs) verwendet das Ereignis `OnAIQueryBuildHovelEventArgs`. Ein bereits gesetzter Übernahmemarker eines anderen Teilnehmers bleibt unangetastet. Beim ersten Versuch verhinderte der Patchschutz eine Überlagerung des Extender-Hooks an 0x414A0. Die Endfassung setzt dort keinen eigenen Hook. Der Schutz vor Hüttenabriss bleibt unabhängig. Die Option ändert die Freigabe geplanter Hütten, sie erzeugt weder Baupläne noch Rohstoffe. Oberhalb von zwölf Plätzen ersetzt die ausgewählte Schwelle die bisherigen Ablehnungsgründe dieser Wohnraumprüfung, darunter die Beliebtheit. Bei starker Rekrutierung kann die Lagerfeuerregel mehr Hütten zulassen, als die Bevölkerung benötigt.

## K22 · Zugang und Lager

Die [Türsuche](../BugfixesAndQoL/src/AI/Economy/AiCivicRules.cs) verteilt die Gebäudeslots über 256 Kartentakte. Geprüft werden lebende, nicht brennende KI-Gebäude mit gültiger Zugangskachel. Neben Lagern und Werkstätten umfasst die Auswahl Hütten, Brunnen, Wasserbehälter, Mühlen, Gasthäuser, Markt, Heiler und Kirchen. Nur bei einem Hindernis nach der nativen Maske ruft der Mod die Spielprüfung 0xC90E0 auf. Sie entscheidet über einen Ersatz. Keine Einheit wird versetzt. Ein freier Eingang auf einer abgetrennten Insel bleibt ein anderes Problem.

Der [Lagerschutz](../BugfixesAndQoL/src/AI/Economy/AIEconomyProtectionHook.cs) setzt nach dem nativen Suchversuch im Abrissdurchlauf an. Nur für lebende eigene KI-Kornspeicher und Waffenkammern werden die Ergebnisse „kein Eingang“ und „getrennter Weg“ als Erhalt behandelt. Der Schutz funktioniert auch bei sonst unveränderter Vanilla-Zugangsregel. Er schaltet weder Bauplatzprüfungen noch den gesamten Abrissdurchlauf ab. Ein erhaltenes Lager kann weiterhin unbrauchbar sein. Für andere Gebäude gelten die bisherige Torprüfung und die gewählte Schutzstufe.

## Spieltests vom 29.12.2026

[Gemeinsamer Testcode](../Testmods/MultiplayerAcceptance/src/PairedCivicSteps.cs) · [SP](../Testmods/MultiplayerAcceptance/scenarios/SP-civic.json) · [Kontrolle](../Testmods/MultiplayerAcceptance/scenarios/SP-civic-base.json) · [MP-Host](../Testmods/MultiplayerAcceptance/scenarios/MP-civic-host.json) · [MP-Client](../Testmods/MultiplayerAcceptance/scenarios/MP-civic-client.json)

Der Test verwendet eine kontrollierte Spielsituation auf `4spielerkarte.map`. Er setzt Brände, Belegungen, Wohnraum und Hindernisse vorübergehend im Simulationstakt. Er ruft die echten Spielroutinen für Wohnraumentscheidung, Brandziel, Notabriss und Zugangsprüfung gezielt auf. Für die Produktionspause prüft er die produktive Filtermethode an der Spieltabelle und zählt aktive Bäckereien über den KI-Handel. Die Türverlegung läuft im regulären Simulationstakt. Die Fälle messen einzelne Entscheidungen. Sie belegen keine spontan eingetretene Geldnot oder vollständige Lieferkette.

### Kontrollvergleich im Einzelspieler

Mit den neuen Optionen bestand Lauf `25690187b2f549a7a2b459988ed84902` alle 29 Schritte. Die alternative Lagerfeuerregel blieb aus. Der Kontrolllauf `6ab437b1ef2a4455a5d12b675b1a9ecb` bestand mit allen sieben Optionen aus ebenfalls 29/29 Schritte. Die übrigen Einstellungen blieben gleich. Beide Aufbauten lagen für KI 2 bei (482, 363). Die Prüfung begann bei Takt 827 bzw. 826. Gebäude-IDs und Anfangsbestände unterschieden sich, daher zeigt die Tabelle die Änderungen innerhalb jedes Laufs.

| Prüfung | Neue Regeln aktiv | Kontrolllauf |
|---|---|---|
| Geplante Hütte | Bei fünf freien Plätzen abgelehnt, bei vier zugelassen | In beiden Fällen abgelehnt |
| Pausenanforderung | Nur beim Steinbruch erhalten | Bei Bäckerei und Steinbruch gelöscht |
| Aktive Bäckereien vor und nach manueller Pause | 1 → 0 | 1 → 0 |
| Zweiter Wasserträger bei belegtem Nahbrand | Wartete, übernahm den zweiten Nahbrand und danach das Fernziel | Wählte sofort das Fernziel, bei erneuter Abfrage den zweiten Nahbrand und zuletzt wieder das Fernziel |
| Eingang | 135497 → 135496 | 135497 → 135497 |
| Türme und Wasserstellen beim Notabriss | Türme 2 → 2, Wasserstellen 3 → 0 | Türme 1 → 1, Wasserstellen 4 → 4 |
| Waffenkammer ohne Zugang | Blieb aktiv | Zum Abriss markiert |

### Multiplayer

Im privaten Steam-Lauf `paired-665427084305` mit Host und Client bestanden 49/49 Host- und 31/31 Clientschritte. Die sieben Einstellungen wurden auf beiden Seiten geprüft. Aktiv waren alle neuen Optionen außer der alternativen Lagerfeuerregel. Der bestehende pauschale Zugangsschutz war zur Isolation der Lagerregel ausgeschaltet. Auf beiden Rechnern fand der kontrollierte Test bei Takt 835 statt. Alle acht Ereignisse und 40/40 gemeinsame Stichproben von Takt 25 bis 1.000 stimmten überein. Beide Prüfbilder wurden gesichtet. Die ursprünglichen Installationen wurden nach dem Lauf per Hash geprüft.

| Prüfung | Beobachtung auf beiden Rechnern |
|---|---|
| Wohnraum | Bei fünf freien Plätzen abgelehnt, bei vier zugelassen. |
| Produktion | Pausenanforderung der Bäckerei gelöscht, die des Steinbruchs blieb bestehen. Aktive bzw. manuell pausierte Bäckerei ergab 1 bzw. 0 aktive Bäckereien. |
| Brandziele | Helfer 1 wählte Bäckerei 68. Helfer 2 wartete, wählte bei zusätzlichem Nahbrand Gebäude 69 und nach Erlöschen beider Nahbrände das entfernte Gebäude 30. |
| Eingang | Der Zugang der Bäckerei wechselte von Kachel 135497 auf 135496. |
| Notabriss | Ein Turm blieb erhalten. Alle drei Wasserstellen wurden beim Aufruf der ungeschützten Kategorie abgerissen. |
| Lager | Native Prüfung ergab 0 (kein Eingang). Waffenkammer 69 blieb im Abrissdurchlauf aktiv. |

### Zusammenspiel mit der zivilen Reparatur

Der [kombinierte Einzelspielertest](../Testmods/MultiplayerAcceptance/scenarios/SP-civic-camp.json) `6760623e85f044818dcfd8268ef1003e` bestand 32/32 Schritte. Die alternative Lagerfeuerregel ließ bei 20 freien Wohnplätzen eine Hütte mit sieben wartenden Bauern zu und lehnte sie mit acht ab.

Der Test platzierte unter anderem Bäckerei 56 und zwei Wasserträger. Er setzte einen Brand und Schaden, gab keinen Löschbefehl und stellte zu den beiden Reparaturterminen ausreichende Vorräte bereit. Bei Takt 600 blieben 225/300 Trefferpunkte und der aktive Brand erhalten. Bei 828 wurde Wasserträger 39 mit dieser Bäckerei als Ziel beobachtet. Bei 2.686 war das Feuer aus und das Gebäude hatte noch 121 Trefferpunkte. Beim nächsten Termin 3.000 stand dasselbe Gebäude mit 300/300 Trefferpunkten da. Das belegt Zielzuweisung, Brandende und Reparatur. Der Test ordnet den letzten Wasserwurf keinem bestimmten Helfer zu.

### Grenzen und Vorläufe

Die erste Wohnraumimplementierung wurde vom Schutz vor überlappenden Hooks gestoppt. Im nächsten Aufbau akzeptierte Mono die reflektierte Übergabe eines Zeigers nicht. Die Testmethode wird nun über einen typisierten Delegaten ausgeführt. Die anfängliche Annahme eines einzelnen Abrisses wurde durch die native Schleife und die Bestandszählung widerlegt. Ein wartender Kontrolllauf wurde nach Wegfall der temporären Ablage vor Start neu eingereiht. Ein weiterer Start scheiterte vor dem Szenario an einer gesperrten Logdatei. Die MP-Auswertung wurde aus beiden Spielprotokollen wiederholt und ergab dieselben Werte.

Die Tests decken keine Langzeitbalance, keinen erzwungenen Resync und keine komplette Versorgungskette mit Mehllieferung ab. Der gemeinsame MP-Test prüft die Wohnraumvariante und die Waffenkammer. Die alternative Lagerfeuerschwelle und das Zusammenspiel mit [K24](UcpDE-KI-Reparatur.md) wurden im Einzelspieler geprüft. Ein abgetrennter Kornspeicher, eine spätere Zerstörung des Brandziels und eine eigene MP-Reihe zu verbündeten Helfern sind nicht separat belegt.

## Stand und Reproduktion

- Ausgangsstand `300f9023b4f939121c757f21c5e5d726ed97324e`, Implementierung `3d111aead1574a61316f6bbf2aca4d748e94a053`, Tests `919f4dc05efdf0137b07c796129765ad65fb2494`.
- APIShared 0.127.5 aus `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, Script Extender 2.15.2 und Fixes 1.31.1. CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. BugfixesAndQoL.dll SHA-256 `CFA016AF2EA8671FA104FB169D3362FC0102CB3D8261707D69D913790D97522A`. Kein Versionssprung im Entwurfszweig.
- Debug-Build, gemeinsame Quellprüfung, 138 Prüfungen der Wasserträger, 290 Prüfungen der Produktionspause, 3.714 Prüfungen der Mod-Einstellungen und 1.640 native Prüfungen inklusive 569 zum Notabriss und zur Strategie bestanden. Die Tests der Einzelpause benötigen das Modverzeichnis als Arbeitsverzeichnis und die aktuelle RuntimeIO-Quelldatei des SDK.
- Für die Wiederholung im Worktree zuerst `Tests.ps1 doctor -Json` ausführen. In einem separaten Pluginverzeichnis `000shcdese`, `fixes` und `BugfixesAndQoL_Serp` bereitstellen. Nur für `SP-civic-camp` zusätzlich `ExtraFeatures_Serp` aus K24 aufnehmen.
- Für `SP-civic`, `SP-civic-base`, `SP-civic-camp` und `MP-civic-host` jeweils `Tests.ps1 build -Test <Name> -ApiRoot <APIShared/BepInEx>` und anschließend `Tests.ps1 run -Test <Name> -PluginLayout <Verzeichnis> -ApiRoot <APIShared/BepInEx> -Timeout 620 -Json` verwenden. Die Spieltests laufen über die gemeinsame Warteschlange. Beim MP-Test muss der zweite PC bereit sein.
