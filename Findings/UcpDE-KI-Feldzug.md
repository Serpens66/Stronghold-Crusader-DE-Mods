# K34 und K36 · Vom Sammelplatz durch die Bresche

Die vorhandene Hostoption **Koordinierte KI-Belagerung** in BugfixesAndQoL umfasst die [Feldzugslogik](../BugfixesAndQoL/src/AI/Fixes/AiCampaign.cs) und die [Geschützkoordination](../BugfixesAndQoL/src/AI/Fixes/AiSiegeCoordination.cs). Sie bleibt ab Werk aus. Die Teilnehmer stimmen die Verfügbarkeit mit `ai-siege-coordination-v2` ab. Gemeinsame Eingaben sind Spielzustand, KI-Profil und Simulationstakt. Es gibt keinen zusätzlichen Spielstandblock.

## K34 · Gegnerwahl und Sammelplatz

Das Lordprofil bestimmt die anfängliche Gegnerwahl. Bei erneuter automatischer Auswahl während der Phasen 2 bis 6 darf sich das Raubziel ändern. Für das Heer gilt weiter der lebende feindliche Lord. Nach Niederlage, Wegfall des Lords oder einem Bündniswechsel entfällt die Bindung. Verbündetenaufträge und die letzte Verteidigungsphase sind davon ausgenommen. Ein Rückzug wird nicht in einen neuen Angriff umgewandelt.

Bei der Sammelplatzwahl bewertet die KI die vom Spiel gefundenen Kandidaten vor der endgültigen Auswahl. Sie berücksichtigt lebende Bogenschützen, arabische Bogenschützen und Armbrustschützen des Gegners auf erhöhten Feldern. Maßgeblich sind die im Spiel ermittelte Reichweite plus sechs Felder Abstand mit der Entfernungsnäherung der Geschützkoordination. Unter den freien Kandidaten außerhalb dieser Bereiche gewinnt die beste ursprüngliche Wertung. Bei Gleichstand bleibt die Reihenfolge erhalten. Fehlt eine Alternative, bleibt die Spielentscheidung erhalten. Das gilt auch bei mehr als 128 solchen Schützen oder einer unerwarteten Kandidatenzahl. Dies garantiert weder Deckung auf dem Anmarsch noch einen sicheren Platz für jede einzelne Einheit.

## K36 · Mauersturm und Durchbruch

Alle 256 Takte pro KI kommen die beiden Sturmgruppen, acht Mauergruppen und die Leiterträger in Betracht. Die Prüfung umfasst die ganze Gruppe. Laufende Wege, Kampf, Geleit, Patrouillen oder ungeeignete Mitglieder sperren den Zusatzbefehl. Reserven, Geschütze, Ingenieure und die separat behandelte Schockgruppe bleiben außen vor.

- In den Phasen 5 und 6 prüft jede geeignete Gruppe ihren eigenen Weg zur gegnerischen Bergfriedtür. Bei einem offenen Weg erhält die Nahkampfgruppe den Lord als Ziel. Eine andere Gruppe kann zeitgleich weiter an der Mauer kämpfen.
- Ohne Zugang sucht die KI in der Umgebung nach einer feindlichen Mauer mit begehbarer Nachbarfläche oder nach Gebäuden mit erreichbarem Rand. Die Gewichtung läuft über Gruppe und Spieltakt. Vier Positionen bevorzugen Mauern, zwei Türme oder Tore, zwei sonstige Gebäude. Überwiegt im AIC die Sollstärke der Mauergruppen gegenüber den Sturmtruppen, entfällt eine Gebäudepriorität. Das sind Präferenzen beim erneuten Versuch, keine garantierten Trefferanteile.
- Untätige Leiterträger können eine hohe Mauer neu ansteuern. Die Suche prüft die Bodenseite. Die eigentliche Ausführung übernimmt das Spiel. Es gibt keine zweite Freigabe der Mauerreservierung und keine Änderung am Wegfinder.

Die Kombination verwendet die bestehenden AIC-Werte. Die vollständige UcpDE-Konfiguration mit eigenen Feldern für Provokation, Raubgruppengröße, Furten und frei vorgegebenem `BuildingParts` wird nicht importiert.

## Autonomer Angriff im Multiplayer

[Host](../Testmods/MultiplayerAcceptance/scenarios/MP-campaign-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-campaign-client.json) spielen auf `4spielerkarte.map` mit Startplätzen 0, 2, 1, 3. [Prüfablauf](../Testmods/MultiplayerAcceptance/src/PairedCampaign.cs) mit dem lokalen Lord DoNothing als Verteidiger und Saladin als Angreifer. Der Test gibt Gold, eine geschlossene Mauer und ein angepasstes KI-Profil vor. Dazu gehören die Auswahl des reichsten Gegners, Auslöseschwelle 20, 65 Prozent Sammelquote und sechs Warteintervalle beim Beschuss. Leitern, Tunnel und Assassinen sind für den Nachweis der Bresche ausgeschlossen. Der Test gibt weder Angreifer noch Befehle, Ziel, Sammelplatz oder Phasen vor. Er entfernt kein Mauerfeld.

| Takt | Lauf `paired-40d4ea23fabc` |
| --- | --- |
| 600 | 96 Mauerfelder um (406,283), kein Weg zwischen den Bergfriedtüren. |
| 6406 | 23 Einheiten in den Angriffsrollen, darunter fünf Sturmeinheiten. Sammelplatz (395,391), Gegner 3. |
| 12606 / 13806 | Vorrücken und Beschussphase. |
| 13924 | Katapult 1825 feuert. |
| 15206 | Mauersturm bei vollständig geschlossenem Ring. |
| 16888 | Mauerfeld 87615 fällt. |
| 17006 | 95 Mauerfelder, Weg offen, Lordangriff. |
| 18262 / 18294 | Der zuvor außerhalb erfasste arabische Schwertkämpfer 1554 steht erst auf der Lücke (399,295), danach innerhalb bei (399,294). |
| 18308 | Ein zweiter Schwertkämpfer (1515) erreicht die Lücke. |

Host 49/49, Client 30/30 Schritte. Alle 22 CAMPAIGN-Meldungen stimmten ohne Zeitpräfix überein. Beide Bildpaare zeigen erst die geschlossene Mauer und dann die Bresche. Die Beobachtung belegt den Ablauf mit eingeschalteter Option. Sie ordnet den Mauerverlust keinem einzelnen Geschoss zu und misst keinen Vorteil gegenüber einer ausgeschalteten Option.

## Kontrollierte Gegenprobe

[Host](../Testmods/MultiplayerAcceptance/scenarios/MP-campcheck-host.json), [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-campcheck-client.json) und [Prüflogik](../Testmods/MultiplayerAcceptance/src/PairedCampaignControl.cs). Im Lauf `paired-3bf8f784569f` stand ein Armbrustschütze auf einem vorgeschobenen Turm bei (379,402). Der bisherige Sammelplatz war rund 19 Felder entfernt. Der neue bei (435,373) lag rund 63 Felder entfernt. Die Prüfung verlangt einen Abstand außerhalb der Waffenreichweite von 54 Feldern und mehr als 60 Felder Luftlinie. Die beiden Läufe unterscheiden sich in der Testwelt. Eine Aussage über die Zahl vermiedener Treffer lässt sich daraus nicht ableiten.

Nach dem Sammeln fordert das Testprofil die Wahl eines menschlichen Gegners. Bei Takt 7206 steht Spieler 2 im Raubziel, das Heer bleibt bei Spieler 3. Anschließend stellt der Test gezielt die Sturmphase her und weist zwei neue untätige Schwertkämpfer getrennten Mauergruppen zu. Bei 7521 meldet das Spiel zwischen den Prüfungen vor und nach dem Modaufruf zwei erfolgreiche Gruppenaufträge.

| Gruppe | Ausgangslage | Angenommener Auftrag |
| --- | --- | --- |
| 5 | (402,305), außerhalb | Mauerfeld 87610 angreifen |
| 6 | (402,292), innerhalb | Lord 23 angreifen |

Beide wechseln aus Zustand 1 ohne Weg nach 101 mit aktivem Weg. Host 49/49, Client 30/30 Schritte und 15 identische CAMPAIGN-Meldungen. Die Bilder zeigen den geschlossenen Ring. Für die Aufträge zählen die bestätigten Ereignisse des Script Extenders.

**Zwei Vorläufe** · `paired-512675cc3c24` wertete den zusätzlichen Abstand als Quadrat und verwarf die diagonale Entfernung (56,29). `paired-b08e677a57ff` erwartete beim Mauerangriff im letzten Einheitenbefehl den Wert 23. Das Feld blieb trotz Marschbeginn null. Die Endfassung prüft daher den erfolgreichen Gruppenbefehl mit Empfänger und Ziel. Alle vier Läufe verwendeten dieselbe Mod-DLL. Die Queue bestätigte jeweils die Rücksicherung auf beiden Rechnern.

## Reproduktion und Grenzen

Am 30.12.2026 mit isoliertem Paket aus Script Extender, Fixes und BugfixesAndQoL sowie dem getrennten SDK über die gemeinsame Queue. Für die Gegenprobe die Test-ID durch `MP-campcheck-host` ersetzen.

```powershell
./Tests.ps1 doctor -ApiRoot $sdk -Json
./Tests.ps1 build -Test MP-campaign-host -ApiRoot $sdk
./Tests.ps1 run -Test MP-campaign-host -PluginLayout $layout -ApiRoot $sdk -Timeout 620 -Json
```

- Mod `dc53c02858820ae5022717f5b68d243b65dfa34c`, BugfixesAndQoL.dll SHA-256 `0E93125E15CFF410E5E10CA691ADB2B76D0D04C138C07BC504C76B8AB3904150`.
- Tests `06d5adc3272d747f22c248413ca7f529afab3079`. Der autonome Lauf erfolgte vor Ergänzung des separaten Kontrollmodus.
- APIShared 0.127.5, SDK `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, DLL SHA-256 `D27B1EE2B4D71C1BF9CE8F1D9C833553AE159824D8BB4D0B948AA0A23B5A9D8C`.
- CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
- 4.877 DLL-Prüfungen, Quellgrenzen, Host-/Client-Vorgaben, öffentliche Referenzen und Suite-Validierung bestanden.

## Nachtests mit Pathfinding am 30.12.2026

Beide Tests verwenden die oben genannten Mod- und SDK-Stände. Für die Wiederholung im isolierten Layout zusätzlich Pathfinding_Serp 0.1.50 und MakeDesync_Serp bereitstellen. Die Befehle oben mit `MP-campsave-host` bzw. `MP-campladder-host` und `-Timeout 1050` ausführen. Die Szenarien prüfen die aktiven Einstellungen auf beiden Rechnern, darunter den Pathfinding-Kern und die verbesserten manuellen Befehle.

- Testcode `0387bb4ee9e436bc14dca97d4b97ba435653f026`.
- Pathfinding.dll SHA-256 `6CA7792A62AA33BF823CC407DBF1EABAA642CAF128F4FCFC7EBEC117E66D9874` aus dem Hauptarbeitsstand bei `ba28bc14a513bef7e1d6b6f9920218780a23296c`. Der Prüfwert identifiziert das tatsächlich verwendete Paket.
- MakeDesync.dll SHA-256 `1CA7797AF00219F3D3E7F11F1D4AB9465CBCF16A8A330F48905F8398C5CE2FF8`.

### Speichern, neu laden und synchronisieren

Im ersten Lauf `paired-ef7c0a34ddd3` gingen nur drei Sturmeinheiten in den Angriff. Nach Laden und Resync fiel ein Mauerstück, aber bis zum Rückzug war kein Durchgang eines Schwertkämpfers nachweisbar. Die 26 Beobachtungen stimmten überein. Für die Wiederholung setzt das Testprofil die Angriffsschwelle auf 32, begrenzt Nebenrollen und verlangt beim Sammeln mindestens zehn Sturmeinheiten. Die KI rekrutiert und befehligt die Angreifer selbst.

| Tick | Beobachtung in `paired-78ba8a8cbc95` |
|---|---|
| 6806 | Saladin sammelt 30 Sturmeinheiten gegen Spieler 3. Der Ring aus 96 Mauerfeldern ist geschlossen. |
| 6921 | Nach Verlassen und erneutem Laden im MP stimmen Versuch 2, Sammelreferenz 153659, Ziel, Phase 2 und Mauerzustand. |
| 7012 | Der Client bestätigt nach absichtlicher Abweichung die Wiederherstellung der Lord-Lebenspunkte auf 150000 durch den Vanilla-Resync. |
| 13326 bis 16526 | Dieselbe Belagerung durchläuft die Phasen 3, 4 und 5. |
| 20466 bis 20702 | Katapultgeschoss beobachtet, Bresche bei Feld 87615 in Tick 20686. Der zuvor außen erfasste arabische Schwertkämpfer 1548 steht in der Öffnung. |
| 20926 bis 21162 | Phase 6 mit offenem Weg. Einheit 1548 steht ab der Beobachtung bei Tick 21142 innen auf (399,294). Abschluss 20 Ticks später. |

Host 65/65 und Client 43/43 Schritte bestanden. Alle 24 Feldzugsmeldungen waren in Reihenfolge und Inhalt identisch. Der Resync prüft die Fortsetzung nach einer Abweichung der Lebenspunkte. Er belegt keine Reparatur beliebiger beschädigter KI-Daten.

### Unterbrochener Leiterauftrag und Tod des Ziellords

Der Test wartet die autonome Sammlung ab, erzeugt einen Leiterträger und einen Streitkolbenkämpfer und stoppt den ersten Anmarsch des Trägers. Er setzt für die Gegenprobe einmal die Sturmphase und löst später den Tod des Lords von Spieler 3 aus. Den zweiten Leiterbefehl und die Wahl des nächsten Gegners überlässt er dem Spiel mit K34/K36.

| Tick | Beobachtung in `paired-4ca5f2fae471` |
|---|---|
| 6919 bis 7009 | Träger 228 mit globaler ID 1574 läuft an, wird gestoppt und ist in Gruppe 6 untätig. Beim K36-Durchlauf nimmt das Spiel genau einen erneuten Leiterauftrag für Feld 87610 an. |
| 7108 bis 7408 | Dieselbe Leiter steht mit Fuß 88211 und Ausstieg 87618 auf der angeforderten Mauerseite. Beide Endpunkte bleiben 300 Ticks stabil. |
| 7110 | Für Streitkolbenkämpfer 1575 bestätigt `LadderGeometry.TryGetLeg` den gerichteten Übergang von Komponente 1 nach 2 mit diesen Endpunkten. |
| 7408 bis 8006 | Der bisher lebende Ziellord stirbt in Phase 5. Während des Rückzugs erscheint der lebende feindliche Spieler 2 als neues Ziel. |
| 11606 | Nach 3600 Ticks ohne weiteren Zielwechsel beginnt Phase 2 mit gültiger Sammelreferenz gegen Spieler 2. |

Host 58/58 und Client 36/36 Schritte bestanden, 29 identische Feldzugsmeldungen. Die Bilder beider Rechner wurden geprüft. Die gemeinsame Queue bestätigte nach den Läufen die Rücksicherung auf beiden PCs.

**Grenze der Wegprüfung.** Die allgemeine Komponentenabfrage meldete bei Tick 7110 sowohl mit als auch ohne Leiterfreigabe keine Verbindung. Die direkte Prüfung bestätigt Geometrie und Berechtigung. Dieser erste Test gab dem Kämpfer keinen Marschbefehl. Der folgende Nachtest vom 31.12. belegt den Aufstieg. Die Kombination mit aktivem Pathfinding ist für die beiden geprüften Abläufe belegt.

### Änderungen nach den Vorläufen

- `paired-a4ffd5988985` verlangte den exakten Zielpunkt des Befehls. Die Folgeversuche zeigten die versetzte Platzierung entlang der Mauer. Der Test prüft Besitzer, Seite, Komponenten und stabile Endpunkte.
- `paired-1c75dd3db66e` beobachtete den Wechsel zu Spieler 2, obwohl das Ergebnisfeld von Spieler 3 auf `None` blieb. Die Prüfung verfolgt nun die ursprüngliche Lordidentität, das lebende neue Ziel und die nächste Sammlung.
- `paired-96e3a01df0b5` erreichte beim früheren Sammeln die Leerlaufbedingung nicht. Der Test plant die Unterbrechung mit Abstand zum Sammelupdate und prüft Gruppe, Identität, Zustand und Wegstatus vor dem erneuten Befehl.
- `paired-62fef06f9f28` scheiterte an der allgemeinen Verbindungsprüfung. Die ergänzende Abfrage über `GroundPortals` aus einem früheren Versuch erfasst nur zusätzliche Übergänge. Der abschließende Test prüft die konkrete Leiter und protokolliert die allgemeine Abfrage separat.

Die Änderungen betreffen die Tests. Die Läufe belegen keinen Fehler in der Zielbindung oder beim erneuten Leiterauftrag, der eine Änderung am Spielmod rechtfertigt. Weitere Lordprofile und Langzeittests bleiben offen.

## Tatsächlicher Leiteraufstieg im Multiplayer am 31.12.2026

**Ergebnis.** Ein Streitkolbenkämpfer von Saladin erreichte in beiden Versionen die Mauerkrone über die nach dem K36-Befehl erneut angelegte Leiter. Pro Lauf stimmten alle 38 Feldzugsmeldungen zwischen Host und Client überein. Jeweils 60/60 Host- und 38/38 Client-Schritte bestanden. Die Bilder beider Rechner zeigen den Kämpfer auf der Mauer. Die gemeinsame Queue bestätigte jeweils die Rücksicherung auf beiden PCs.

| Pathfinding | Lauf | Globale ID des Kämpfers | Kletterbeginn | Ankunft |
|---|---|---:|---:|---:|
| 0.1.50 | `paired-0b54676639d0` | 1551 | 7167 | 7647 |
| 0.1.51 | `paired-85a506554105` | 1554 | 7167 | 7647 |

Der [erweiterte Leitertest](../Testmods/MultiplayerAcceptance/src/PairedCampaignLadder.cs) wartet auf den erneuten Leiterauftrag (Tick 6497) und die feste Leiter (6596). Bei geschlossenem Mauerring gibt der Test der Gruppe des Kämpfers in Tick 6696 einmalig einen synchronen Marschbefehl zur tatsächlichen Ausstiegskachel 87618. Die Simulation übernimmt Anmarsch und Aufstieg. Geprüft werden die Identität beider Einheiten, der Fuß 88211, der Kletterzustand 0x68 mit Verbindungsklasse LadderClimb und die Ankunft außerhalb des Kletterzustands auf der richtigen Kachel und Mauerkomponente. Erst danach löst der Test den Tod des Lords aus. In beiden Läufen sammelt Saladin ab Tick 11006 gegen Spieler 2.

**Warum die allgemeine Wegabfrage hier nicht genügt.** Auch beim Marschbefehl liefert `ArePathComponentsConnected` mit `IncludeAll` noch false. Die gerichtete Einzelprüfung mit `TryGetLeg` ist positiv. Beim Einstieg ist die native Verbindungs-ID null. Das passt zur eigenen Leiterverwaltung von Pathfinding in `UnitCommands/Ladders/SlotlessLadderRuntime.cs`, die kletternde Einheiten mit dieser ID verarbeitet. Eine Ablehnung allein anhand der Komponentenabfrage würde hier einen funktionierenden Marsch verhindern. Es war keine Änderung an K36 oder Pathfinding nötig.

**Umfang.** Der Test weist die Ausführung eines vorgegebenen Marschbefehls nach. Die eigenständige Entscheidung für die Leiter und mehrere gleichzeitige Aufstiege prüft der folgende Gruppenversuch.

**Wiederholung.** Teststand `4d701f8e7f2de1a3a2e4a04cf5ae03b2eb922f62`, oben beschriebene Befehle mit `MP-campladder-host`, Timeout 1050, gleiches SDK und BugfixesAndQoL. Jeweils isoliertes Layout mit Script Extender, Fixes, BugfixesAndQoL und einem Pathfinding-Paket, ohne MakeDesync. Für 0.1.50 gilt der oben dokumentierte Prüfwert. Für 0.1.51 aus `1e1ee87ac7a4dcb5cdf7dcc1e17fe00951660f5a` hat Pathfinding.dll SHA-256 `F4EEA13A9E74208EEE3B9AD8516F8E455E016CF535592449D2C0540A4CDA15C9`.

## K36 · Autonomer Leiteraufstieg einer Sturmgruppe am 31.12.2026

**Ergebnis.** Auf Host und Client stiegen vier Streitkolbenkämpfer gleichzeitig über dieselbe Leiter. Das [Testszenario](../Testmods/MultiplayerAcceptance/src/PairedCampaignSwarm.cs) gab im abschließenden Lauf weder dem Leiterträger noch den Kämpfern einen Bewegungs-, Angriffs- oder Leiterbefehl. Es erzeugte die Einheiten, wies sie ihren KI-Rollen zu und setzte nach selbstständiger Sammlung einmal die Sturmphase. Der Test belegt die Entscheidung und Ausführung in dieser Situation. Er untersucht weder die selbstständige Rekrutierung dieser Gruppe noch den weiteren Kampf nach dem Aufstieg.

### Befund und Korrektur

Im bisherigen Stand griff die untätige Gruppe neben einer stehenden Leiter die Mauer an. Ohne Innentreppe (paired-159887591ed6) wäre der Aufstieg in einer Sackgasse geendet. Auch mit Innentreppe (paired-1d97c676d6ef) war kein Kletterzustand zu sehen, obwohl Mauerkrone und Burgeingang zur selben Wegkomponente gehörten. Später erreichten Kämpfer das Innere. Die Innenposition allein wäre also als Beleg für den Leiteraufstieg ungeeignet.

[TryStormLadder](../BugfixesAndQoL/src/AI/Fixes/AiCampaign.cs) prüft in den Phasen 5 und 6 nur vollständig untätige Gruppen der Rollen SiegeStorm1 und SiegeStorm2. Ein offener Bodenweg zum Lord behält Vorrang. Andernfalls sucht K36 bei den eigenen Leiterträgern die nächste installierte Leiter innerhalb von 40 Entfernungseinheiten des Anführers. Die Krone muss dem aktuellen Gegner gehören und einen Anschluss zum Burgeingang haben. Jedes Mitglied muss auf der Bodenseite stehen und die Leiter in Aufstiegsrichtung benutzen dürfen. Erst dann erhält die Gruppe den Marschbefehl zur tatsächlichen Ausstiegskachel. Andernfalls bleibt die bisherige Zielwahl erhalten. Die Prüfung verwendet den vorhandenen KI-Takt und benötigt keine neue Netzwerkaktion.

### Multiplayer-Nachweis

Im ersten erfolgreichen Versuch paired-fb4c37493c35 nach unterbrochenem Leiterauftrag kletterten alle vier Kämpfer gleichzeitig. Die 48 Meldungen stimmten überein. Für die strengere Wiederholung entfiel auch der anfängliche Testbefehl an den Leiterträger.

| Tick | Abschlusslauf paired-3d9f4fb77dad |
|---|---|
| 7009 / 7145 | K36 schickt den untätigen Träger los. Die Leiter steht zwischen Feld 88211 und 87618. |
| 7224 / 7264 | Außenkomponente 1, Krone und Burgeingang 2. Die vier lebenden Kämpfer bilden die untätige zweite Sturmgruppe. |
| 7376 / 7382 / 7383 / 7388 | Die Einheiten 1591, 1594, 1592 und 1593 beginnen am selben Fuß zu klettern. |
| 7388 bis einschließlich 7855 | Alle vier gleichzeitig im Kletterzustand, 468 gemeinsame Ticks. |
| 7856 / 7862 / 7863 / 7868 | Alle vier erreichen in derselben Reihenfolge die Mauerkrone. Jeder Aufstieg dauert 480 Ticks. |
| 8048 | Alle vier leben weiterhin. Die Bilder beider PCs zeigen die Gruppe auf der Mauer. |

Beide erfolgreichen Läufe bestanden je 60/60 Host- und 38/38 Client-Schritte. Im Abschlusslauf waren alle 50 Feldzugsmeldungen deckungsgleich. Die gemeinsame Queue bestätigte jeweils die Rücksicherung. Zwei frühe Versuche scheiterten an einer besetzten Rolle bzw. der Prüfung im Erzeugungstick. Der Test reserviert deshalb über das KI-Profil den zweiten Platz und wartet 40 Ticks vor der Zuweisung.

### Wiederholung

- Obige Befehle mit MP-campswarm-host, Timeout 1050, derselben Spielversion, APIShared 0.127.5 und Pathfinding 0.1.51 wie im Einzelversuch. [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-campswarm-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-campswarm-client.json) starten eine neue Partie.
- Mod und abschließender Test 92cf481d413964f1bc58dd316fe0973ef38daea2. BugfixesAndQoL.dll SHA-256 46A281F3EF4F2B5A13B01203EF1826E1F59876F70976AED9A9F1EEE9F8401D27. Die Entwurfsversion bleibt bei 1.0.279. Der Prüfwert unterscheidet sie vom Vorlauf.
- Suite validiert, Quellgrenzen und 4.886 Prüfungen an der gebauten Mod-DLL bestanden. Keine Änderung an Pathfinding oder APIShared. Die folgenden Nachtests erweitern diesen Versuch um Mischgruppen und Leiterverlust.

## K36 · Mischgruppen, konkurrierende Leitern und Leiterverlust am 31.12.2026

**Ergebnis.** Die KI nutzte beide benachbarten Leitern parallel. Als eine Leiter ausfiel, konnten die Kämpfer auf der anderen weiterklettern. Mit einem nicht kletterfähigen Gruppenmitglied wählte die KI den gemeinsamen Mauerangriff. Für diese Fälle war keine Änderung an K36, Pathfinding oder APIShared erforderlich.

| Multiplayer-Szenario | Beobachtung auf beiden Rechnern | Identische Feldzugsmeldungen |
|---|---|---:|
| [MP-campduo-host](../Testmods/MultiplayerAcceptance/scenarios/MP-campduo-host.json) · `paired-9fd725052c46` | Zwei Streitkolbenkämpfer stiegen von 88210 nach 87617, zwei Speerträger von 88211 nach 87618. Alle vier kletterten von Tick 7414 bis einschließlich 7827 gleichzeitig. Bei Tick 7894 waren alle oben. | 58 |
| [MP-camploss-host](../Testmods/MultiplayerAcceptance/scenarios/MP-camploss-host.json) · `paired-1d57a81f1732` | Bei Tick 7494 entfernte der Test Träger 1576. Die Streitkolbenkämpfer 1588 und 1590 stürzten bei 7495 ab und waren bei 7751 tot. Die Speerträger 1589 und 1591 erreichten bei 7861 und 7894 den anderen Ausstieg und lebten bei 8074 weiterhin. | 53 |
| [MP-campheavy-host](../Testmods/MultiplayerAcceptance/scenarios/MP-campheavy-host.json) · `paired-e175c57f380e` | Zwei Streitkolbenkämpfer und ein Speerträger durften die Leiter benutzen, der Schwertkämpfer nicht. Bis Tick 7636 kletterte niemand. Alle vier waren unmittelbar vor der Mauer im Angriffszustand 107. | 30 |

Je Lauf bestanden 60/60 Schritte auf dem Host und 38/38 auf dem Client. Die Bilder beider PCs wurden geprüft. Die gemeinsame Tests.ps1-Queue bestätigte nach den Läufen die Rücksicherung auf beiden PCs.

### Aussagekraft und Grenzen

- Der [Test](../Testmods/MultiplayerAcceptance/src/PairedCampaignSwarm.cs) prüft den tatsächlichen Einstieg und Ausstieg nach globaler Einheitenkennung. Die beobachtete Aufteilung 2 zu 2 belegt die gleichzeitige Nutzung. Sie ist keine allgemeine Verteilungsregel nach Einheitentyp.
- Wie im vorherigen Test sind Einheiten, Rollen, Sturmphase, Mauerring und Innentreppe vorgegeben. K36 und die laufende Simulation bestimmen Leiterplatzierung und Sturmauftrag. In den drei Abschlussläufen war kein Stopp eines Sammelmarschs erforderlich.
- Beim Verlusttest traf der Eingriff eine bereits belegte Leiter. Der Sturz passt zum nativen Verhalten in `PORTAL_TABLE.md`, Abschnitt „Climb presentation and fall state by unit type“. Die andere Hälfte derselben Gruppe beendete ihren begonnenen Aufstieg. Die beiden folgenden Nachtests prüfen zusätzlich die Warteschlange und eine neue Gruppe.
- Vorläufe mit einer einzigen erwarteten Einstiegskachel scheiterten an der legitimen Aufteilung. Weitere Vorläufe trafen einen Rückruf zum Sammelplatz. Die neuen Szenarien beginnen deshalb nach der frühen Sammelphase, prüfen untätige Träger und verfolgen beide Leitern getrennt.

### Wiederholung

Testcommit `42025f6b71154dec4dc2d3174f6fdcf609df66e3`. Die oben angegebenen Befehle mit der jeweiligen Host-ID und `-Timeout 1050` verwenden. Das isolierte Layout entspricht dem vorherigen Gruppenversuch mit BugfixesAndQoL aus `92cf481d413964f1bc58dd316fe0973ef38daea2`, Pathfinding 0.1.51 aus `1e1ee87ac7a4dcb5cdf7dcc1e17fe00951660f5a` und APIShared 0.127.5 aus `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`. Die oben dokumentierten DLL-Prüfwerte stimmen überein. Suite-Validierung und Build der Testmodule bestanden.

## K36 · Umleitung und Folgewelle nach Leiterverlust am 31.12.2026

**Ergebnis.** Beide MP-Szenarien bestanden mit unverändertem K36 und Pathfinding. Die KI gibt den Sturmauftrag. Pathfinding verwaltet die Plätze und plant den Weg betroffener Wartender neu. Der [Testbeobachter](../Testmods/MultiplayerAcceptance/src/PairedCampaignRelay.cs) liest diese Zuordnung und verfolgt die Einheiten bis auf die Mauer. Er sendet keinen Ersatzmarschbefehl.

### Wartende Kämpfer

[MP-campqueue-host](../Testmods/MultiplayerAcceptance/scenarios/MP-campqueue-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-campqueue-client.json), Lauf `paired-582a22aefd2a`, 40 identische Feldzugsmeldungen.

| Tick | Beobachtung auf beiden Rechnern |
|---|---|
| 7520 | Gruppe 7 mit 108 Streitkolbenkämpfern steht vor dem geschlossenen Ring. Zwei Leitern verbinden Außenbereich und Mauerkrone. |
| 7521 | 100 Plätze belegt, vier Wartende pro Leiter. Vor dem ersten Aufstieg entfernt der Test den Träger mit globaler ID 1578. Die vier Betroffenen haben die IDs 1700, 1702, 1704 und 1706. |
| 7539 | Alle vier warten nun an Leiter 1577. Die gemessenen 18 Ticks sind die Zeit bis zur neuen Zuordnung, keine garantierte Frist bis zum Klettern. |
| 8576 / 8588 | Drei der vier steigen am Fuß 88211 ein, der vierte zwölf Ticks später. |
| 9056 / 9068 | Alle vier erreichen die Krone 87618. Abschluss bei 9108. |

Der Endnachweis gilt für die vier zuvor wartenden Kämpfer der ausgefallenen Leiter. Über die Ankunft aller 108 Soldaten trifft dieser Test keine Aussage. Die Diagnose unterscheidet einen Wartelisteneintrag ohne Reservierung und ohne laufenden Aufstieg von einem reservierten Anmarsch. In Pathfinding 0.1.51 bearbeitet `SlotlessLadderWaiting.cs` ungültige Reservierungen und Wartende mit einem gemeinsamen Budget von bis zu 16 Neuplanungen je Bearbeitungstick. Bei voller Ersatzleiter ist eine erneute Wartephase zulässig.

### Folgewelle

[MP-campwave-host](../Testmods/MultiplayerAcceptance/scenarios/MP-campwave-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-campwave-client.json), Lauf `paired-9695e86fbcbb`, 67 identische Feldzugsmeldungen.

1. Bei Tick 7494 entfernt der Test während des Aufstiegs Träger 1570. Zwei Kämpfer stürzen ab. Beide Speerträger erreichen die andere Mauerkrone bis Tick 7894.
2. Nach Abschluss dieser ersten Welle stellt das Szenario vier neue Streitkolbenkämpfer (1632 bis 1635) bereit. Es prüft die Identität des bisherigen Testverbands vor der Freigabe des Rollenplatzes und weist bei Tick 8288 Gruppe 8 mit globaler ID 1639 der Rolle SiegeStorm2 zu.
3. Bei Tick 8289 haben alle vier eine Route zu Träger 1569. Die Einstiege erfolgen zwischen 8400 und 8412 am Fuß 88211, die Ausstiege zwischen 8880 und 8892 auf Feld 87618. Abschluss bei 8932.

Die KI wählte die verbleibende Leiter für eine neue Gruppe im laufenden Angriff. Die automatische Rekrutierung und das Auslösen eines späteren eigenständigen Feldzugs waren keine Prüfziele.

### Wiederholung und Fehlerdiagnose

- Teststand `d97721bbecfc5e1c465d43daba83d4a7698b38f6`. Die Befehle oben mit dem jeweiligen Host-Test und Timeout 1050 verwenden. Modstand `92cf481d413964f1bc58dd316fe0973ef38daea2`, Pathfinding 0.1.51 aus `1e1ee87ac7a4dcb5cdf7dcc1e17fe00951660f5a`, gleiche Mod- und Spiel-DLLs wie im vorigen Gruppenversuch.
- Für beide Abschlussläufe wurde ein eigenes, mit doctor validiertes Paket von APIShared 0.127.7 verwendet. Der SDK-Worktree stand beim Kopieren auf `2d96433290f70dd73cd8ec53b0f9f53750dc19a8` mit lokalen Änderungen. Maßgeblich sind die SHA-256-Werte der geladenen Paketdateien.
  - APIShared.dll `34C615464B9FD9BC817D061CCDAA509D7B5F88AB7C5D83B3E09104855A7C4B03`
  - APIShared.Content.dll `84A27EF6A46B3E894A0278CCA03416F87B88A1F1FE2BF967C05342788E48068C`
  - APIShared.DependencyBootstrap.dll `8418E23C095B475B258EF2408023C98860C26824042A557979FB2A095BEC0BE1`
- Im Vorlauf `paired-099a8d42e3fb` war eine Einheit bei Tick 8032 bereits aktiv. Das neue Zeitfenster hält den beobachteten KI-Aktualisierungstakt aus den 40 Ticks zwischen Erzeugung und Zuweisung heraus. Die Leerlaufprüfung bleibt bestehen. Ein weiterer Auftrag scheiterte vor dem Start mit `Changed inputs while queued`, als sich das fremde SDK änderte. Siehe [Praxishinweise](../Testmods/MultiplayerAcceptance/K36-Spieltests.md).
- Beide Abschlussläufe bestanden je 60/60 Host- und 38/38 Client-Schritte. Die Bilder beider PCs wurden geprüft, die Installationen automatisch zurückgesichert und verifiziert. Testbuild, Suite-Validierung und Git-Diff-Prüfung bestanden.
