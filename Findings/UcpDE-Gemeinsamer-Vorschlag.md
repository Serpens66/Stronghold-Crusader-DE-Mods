# UcpDE und SerpsMods gemeinsam weiterentwickeln

Hallo xCara,

ich würde gern mit dem **KI-Einkauf** anfangen. Dafür gibt es jetzt eine spielbare Variante D. Sie berechnet beim Kauf neu, wie viel eine Werkstatt noch braucht. Am interessantesten finde ich die Frage, ob das bei knappen Ressourcen tatsächlich mehr Betriebe am Laufen hält. Für Raubzüge und Belagerungstürme gibt es ebenfalls konkrete Entwürfe. Du kannst jedes Thema für sich beurteilen.

**Stand vom 31.12.2026** · Experimenteller Zweig `ucpde_public`. Die Tests prüfen die Entwürfe in SerpsMods. Den gleichzeitigen Betrieb mit den entsprechenden UcpDE-Eingriffen haben wir nicht nachgewiesen. Bitte die beiden Kaufeingriffe für einen Vergleich getrennt aktivieren. Sie schreiben teilweise an denselben Stellen im Spiel.

## 1. KI-Einkauf und Verkauf · K15 und K16

**Was zusammenkommt.** UcpDE leitet aus der Zahl der Betriebe ab, wann die KI nachkaufen sollte. SerpsMods berücksichtigt bei offenen Aufträgen, was inzwischen geliefert wurde. Variante D verbindet beides. Die Kaufentscheidung fällt erst, wenn die normale Kaufschleife eine freie Gelegenheit hat. Ein eigener Werkstattwunsch bleibt danach nicht gespeichert.

**Beispiel mit zehn aktiven Bäckereien ohne Mühle.** Unter fünf Mehl will die KI auf acht auffüllen. Bei drei Mehl wären das fünf Stück. Liefert ein Verbündeter vorher zwei, kauft sie nichts mehr. Eine niedrigere Verkaufsgrenze reduziert das Ziel. Bei `sell_all` löst die Werkstatt keinen eigenen Kauf aus. Aufträge anderer Herkunft bleiben geschützt, auch wenn sie dieselbe Menge verlangen.

**Was wir wissen.** Im Funktionstest begrenzte ein Verkaufslimit von eins den Kauf auf ein Mehl. Nach einer Lieferung blieb der nächste Kauf aus. Ein fremder Auftrag blieb erhalten. Im separaten Mehrspielertest zur Baustoffreserve hielt die KI 35 Steine zurück und verbaute sie nach dem Laden im Turm. Die Wirtschaftlichkeit von D über ganze Partien ist offen. Ein dauerhaft blockierter Auftrag kann andere Käufe verzögern.

**Mein Vorschlag für den ersten gemeinsamen Versuch.** D unter denselben Bedingungen wie die bisherigen Varianten testen. Gleicher Lord, gleicher Burgplan, gleiche Startbedingungen, jeweils ohne Mühle und mit später hinzukommender Mühle. Neben Mehlkäufen und Brot würde ich den Leerlauf der Bäcker, Wiederverkäufe, Wartezeiten anderer Käufe und die Kosten des Mühlenneubaus vergleichen. Die längerfristige Messreihe steht noch aus.

Würdest du die Neuberechnung direkt vor dem Kauf ausprobieren? Wann sollte ein anderer offener Auftrag Vorrang verlieren?

[Kaufentscheidung](../BugfixesAndQoL/src/AI/Market/WorkshopTrade.cs) · [Mengenregel](../BugfixesAndQoL/src/AI/Market/WorkshopTradePolicy.cs) · [Verkaufsreserven](../BugfixesAndQoL/src/AI/Market/SaleReserves.cs) · [Kauftest](../Testmods/AIMarketAcceptance/src/WorkshopTrade.cs) · [Reserve und Wiederaufbau](UcpDE-KI-Handel-Turmgeraete.md)

## 2. Raubziele · K35

UcpDE gibt dem Lord Vorlieben für Gebäudetypen. SerpsMods prüft, ob der Nahkampftrupp überhaupt einen brauchbaren Angriffspunkt erreicht. Der Entwurf lässt zunächst das Spiel wählen. Scheitert der Auftrag nachweislich, sucht eine einzige Stelle Ersatz und berücksichtigt dabei den Fokus des Lords. Das vermeidet mehrere Korrekturen am selben Auftrag. Der Host kann die Vorgabe vor der Partie aus dem Lordprofil übernehmen.

Im Multiplayer traf ein selbstständig gestarteter Raubzug den Apfelhof. In der Gegenprobe war das erste Ziel absichtlich unerreichbar. Die KI wechselte selbstständig zum offenen Hof und griff ihn an. Alle 372 gemeinsamen Stichproben dieses zweiten Laufs stimmten überein.

Soll das Profil bereits die erste Zielwahl steuern oder erst dann eingreifen, wenn der ursprüngliche Auftrag scheitert?

[Zielentscheidung](../BugfixesAndQoL/src/AI/Raid/AiRaidRetargetFixRuntime.cs) · [Profilimport](../BugfixesAndQoL/src/AI/Raid/RaidFocusImport.cs) · [Beide Spieltests](UcpDE-KI-Taktik.md#raid-mp)

## 3. Belagerungstürme · K51

UcpDE sucht alternative Plätze und lässt Soldaten dem Turm folgen. Pathfinding kennt die benötigte Standfläche und den Übergang auf die Mauer. Der Entwurf prüft die tatsächlich angeforderte Seite für Anfahrt und diagonales Andocken nach denselben Regeln. Eine wartende eigene Kolonne allein sperrt den Platz nicht. Geleit und zeitliche Sperren bleiben getrennte Aufgaben.

Die KI dockte selbstständig am diagonalen Mauerring an. Turmverlust, wartende Kolonne, Laden während des Übergangs und der Übergang im Multiplayer wurden separat geprüft. Ein passender Übergang garantiert noch keinen freien Weg bis zum Lord.

Wäre ein gemeinsamer Prüfer für Standplatz und Übergang eine gute Schnittstelle, während UcpDE über Geleit und erneute Anfahrt entscheidet?

[Platzprüfung](../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeDockPolicy.cs) · [KI-Planung](../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeTowerAiTargets.cs) · [Tests und Grenzen](UcpDE-KI-Taktik.md#k51)

## Weitere spielbare Entwürfe

| Thema | Kombination und bisheriger Spieltest | Frage für die gemeinsame Auswahl |
|---|---|---|
| Wirtschaft, Zugänge und Feuerwehr · K21, K22, K27 | Feinere Regeln für Notabriss und Umwege ergänzen den bestehenden Gebäudeschutz und die Reservierung von Brandzielen. Eine Bäckerei fand im MP einen neuen Zugang. [Regeln](../BugfixesAndQoL/src/AI/Economy/AiCivicRules.cs) · [Nachweise](UcpDE-KI-Burgwirtschaft.md) | Welche Schutzregeln sollten für alle Lords gelten? |
| Zivile Reparatur · K24 | Die KI bewertet Schäden und bezahlt höchstens eine Reparatur je Spielminute aus eigenen Vorräten. Materialmangel und Laden wurden separat geprüft. [Code](../ExtraFeatures/src/AiCivilRepair.cs) · [Tests](UcpDE-KI-Reparatur.md) | Soll bei knappen Vorräten ein Produktionsgebäude Vorrang haben? |
| Ochsenjoche · K26 | Der Bedarf richtet sich nach dem Transportweg. Im kontrollierten Versuch kamen auf langen Wegen 96 statt 84 Steine in 12.000 Ticks an. [Code](../BugfixesAndQoL/src/AI/Fixes/AiCastleLogistics.cs) · [Vergleich](UcpDE-KI-Verteidigung-Transport.md) | Wie viel Arbeitskraft darf zusätzlicher Transport binden? |
| Wiederaufbau und Verteidiger · K23, K33, K52 | Bauplan, freie Wachposten und tatsächlicher Zugang werden zusammen geprüft. Die KI ersetzte einen zerstörten Turm aus eigenen Vorräten und besetzte ihn neu. Fehlende Treppen wurden auch ohne Maueranschluss getestet. [Zugang](../BugfixesAndQoL/src/AI/Fixes/AiTowerAccess.cs) · [Wiederaufbau](UcpDE-KI-Wiederaufbau.md#autoturm) · [Treppen](UcpDE-KI-Belagerung.md) | Wie viele Wachen darf ein Nachbarturm abgeben? |
| Ingenieure und Belagerungsgeräte · K52–K55 | Platzsuche und Nachschub berücksichtigen bestehende Reservierungen. Im Test kostete eine nötige Ausbildung 30 Gold, die erneute Prüfung nichts. [Zelte](../BugfixesAndQoL/src/SiegeCrew/AiTents.cs) · [Personal](UcpDE-KI-Belagerungsaufbau.md) · [Beschuss](UcpDE-KI-Belagerung.md) | Wer verwaltet freie Ingenieure, wenn Angriff und Verteidigung gleichzeitig Ersatz brauchen? |
| Feldzug und Mauersturm · K34, K36 | Zielbindung und Sammelplatzwahl ergänzen den Wegfinder. Ein Angriff gelang nach Laden und Resync bis durch die Bresche. Nach Leiterverlust erreichten vier Wartende und in einem weiteren Lauf eine neue Gruppe die übrige Leiter. [Code](../BugfixesAndQoL/src/AI/Fixes/AiCampaign.cs) · [Feldzug und Tests](UcpDE-KI-Feldzug.md) | Wann soll die KI auf eine Leiter warten und wann die Mauer aufbrechen? |

## Was die Tests aussagen

Die Mehrspielertests liefen auf zwei Rechnern. Für gezielte Gegenproben stellen die Szenarien unter anderem eine geschlossene Burg, eine bestimmte Sturmgruppe oder den Verlust einer Leiter her. Die Berichte trennen diese Vorgaben von den Entscheidungen der KI. Übereinstimmende Beobachtungen zeigen, dass die geprüften Abläufe auf beiden Rechnern gleich verliefen. Für Aussagen über Balance, andere Lordprofile und längere Partien brauchen wir weitere Messungen.

[Übersicht aller Entwürfe](UcpDE-Integration.md) · [Ausführlicher Projektvergleich](CrusaderDE-devCara-Vergleich.md) · [Leitertests reproduzieren](../Testmods/MultiplayerAcceptance/K36-Spieltests.md)

## Wie wir zusammenarbeiten könnten

Für den Anfang würde mir deine Einschätzung zu **Variante D und einem gemeinsamen Messaufbau** reichen. Wenn das für uns beide funktioniert, könnten wir als Nächstes eine kleine gemeinsame Schnittstelle für die Zielprüfung entwerfen.

Einzelne Verbesserungen auszutauschen wäre der einfachste Einstieg. Eine gemeinsame Bibliothek könnte später die Entscheidung an einer Stelle bündeln, während beide Mods ihre eigenen Einstellungen behalten. Ein eigenständiges KI-Projekt wäre ebenfalls eine Option, falls wir die Funktionen dauerhaft gemeinsam betreuen möchten. Vor einer Codeübernahme sollten wir für jeden Teil Lizenz, Zuständigkeit für den Eingriff ins Spiel und gegebenenfalls das Spielstandformat klären.

Viele Grüße

Serp
