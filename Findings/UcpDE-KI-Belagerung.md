# K55 und K52 · Angriff und Turmabwehr im Multiplayer

Am 30.12.2026 bestand `paired-a288ae6d3d07` mit 43 Host- und 27 Clientschritten. Es gab keine Fehler oder ausgelassenen Schritte. Alle 146 Meldungen mit der Kennung `SIEGE55` waren nach Entfernen der Zeitpräfixe auf beiden Rechnern in Inhalt und Reihenfolge identisch. Der Runner hat beide Installationen zurückgesichert und die Prüfsummen bestätigt. Die Start- und Abschlussbilder beider Rechner zeigen den Turmabschnitt vor dem Kauf und mit der späteren Ruine.

## Was die KI entscheidet

[Koordinierte KI-Belagerung](../BugfixesAndQoL/src/AI/Fixes/AiSiegeCoordination.cs) ist eine eigene, standardmäßig ausgeschaltete Host-Einstellung. Im MP müssen die Teilnehmer die Simulation unterstützen. Die [Turmgeräte](../BugfixesAndQoL/src/AI/Fixes/AiTowerEngines.cs) bleiben separat schaltbar.

- **Vorrücken.** Alle 32 Takte pro KI wird die Batterie am ersten einsatzbereiten Gerät ausgerichtet. Maximal 32 Geräte gehen in die Planung ein. Bewegliche Geräte der Bedrängungsrolle 21 erhalten seitlich versetzte Ziele im eigenen Wegnetz. Ab drei einsatzbereiten Geräten kann die Gruppe sofort vorrücken. Kleinere Gruppen erhalten alle 800 Takte eine Gelegenheit. Das ist kein erzwungener Halt für andere Spielbefehle. Trebuchets fahren nicht mit. Die vorhandene Munitionsversorgung bleibt zuständig.
- **Zielwahl.** Bei der automatischen Suche haben große Türme Vorrang vor Toren und kleineren Türmen. Die tatsächlich nutzbare Reichweite begrenzt die Auswahl. Eine feste Bewertung pro Geräte- und Gebäudeidentität verteilt gleichrangige Ziele. Verschwindet eines, bleibt die Rangfolge der anderen erhalten. Bei Bewegung, Neubau oder geänderter Priorität kann sich die Auswahl ändern. Fehlt ein geeignetes Ziel, bleibt das Ergebnis des Spiels erhalten. Explizite Angriffe, Streuung, Schaden, Öl und Schussfolge bleiben unverändert.
- **Schutz.** In den Belagerungsphasen 3 und 4 zieht die KI ihre beiden vorhandenen Reserven heran. Die Einheit an der Gruppenspitze bestimmt Vorder- oder Rückraum. Die KI prüft alle 96 Takte, ob Marschziel und Position noch passen. Sie übernimmt keine Gruppen mit aktivem Folgeauftrag oder Einheitenziel. Solange nur Zelte vorhanden sind, kann das erste eigene Katapult-, Trebuchet- oder Feuerballistenzelt als Bezugspunkt dienen.
- **Zusatzplätze 6 bis 10.** Der Kauf setzt den tatsächlichen Goldpreis voraus, auch bei positivem AIC-Zuschlag. Die ersten fünf regulären Käufe je Typ bleiben beim Spiel. Fehlt Personal, prüft die Erweiterung beim nächsten Durchlauf des Platzes nach maximal 80 Takten zuerst das eigene Dach. Eine vollständige freie Mannschaft erhält den normalen Befehl 16. Bereits anlaufende Besatzungen werden berücksichtigt. Ohne genügend lokale Kräfte bleibt die seltenere reguläre Suche verfügbar. Das Spiel prüft dort den Weg erst nach der Personalauswahl.

## Messungen

Die Testzeit t entspricht ab dem Wirtschaftsaufbau dem Simulationstakt minus 600. Die Einträge bezeichnen Beobachtungen. Die Prüfung der Dachbelegung erfolgt alle zehn Takte.

| t | Beobachtung auf beiden Rechnern |
|---|---|
| 600 bis 800 | Nur Zusatzplätze freigegeben, Gold wiederholt auf null gesetzt, AIC-Zuschlag 200. Kein Gerät vor der Finanzierung. |
| 810 bis 1260 | Nach Freigabe aller Plätze und 50.000 Gold zunächst zwei, dann zehn Mangonellen und zehn Ballisten auf zwanzig verschiedenen Dächern. Bei 1260 war noch kein Gerät bemannt. |
| 1400 | Alle zwanzig Geräte gleichzeitig mit jeweils zwei Ingenieuren besetzt. Die Erstbesetzung wurde über reguläre Befehle im Test ausgelöst. |
| 1650 bis 1800 | Der Test ließ die Besatzung absteigen, prüfte die beiden leeren Sitze und entfernte einen bisherigen Ingenieur. Von vier bereitgestellten freien Ingenieuren besetzten 289 und 290 das unveränderte Gerät 117 mit globaler Kennung 1293. Beide erreichten Zustand 5 auf Dach 118. 291 und 292 blieben frei. Der Test erteilte keinen Ersatzbefehl. |
| 1916 bis 2400 | Erstmals Speerkämpfer vor und Bogenschützen hinter dem ersten Katapult. Bei 2400 lagen beide Gruppen in Angriffsrichtung jeweils fünf Kacheln vom Geschütz entfernt. Auch bei 2800 betrugen die Abstände +5 und −5. |
| 2400 bis 2458 | Der Test zerstörte das gewählte Ziel 106 durch kontrollierten Schaden. Dasselbe Katapult 205 wählte nach 58 Takten den intakten Turm 104. |
| 3000 | 19 bemannte Geräte auf den verbleibenden Dächern. Drei Katapulte, zehn Mangonellen und neun Ballisten wurden als Geschossquellen identifiziert. Die Zielkoordinaten der Katapultgeschosse lagen auf fünf verschiedenen großen Türmen. Das ist keine Zählung bestätigter Treffer. |

## Aussagegrenzen und Vorversuche

Die beiden KIs kämpfen in einer vorbereiteten Partie. Der Test setzt Gebäude, Truppen, Geld, Munition, Angriffsgegner und Belagerungsphase. Die Anfangsbesatzungen erhalten nach zwölf Takten reguläre Befehle. Die KI steuert das Vorrücken, die Deckung, den Beschuss, den Zielwechsel und die Ersatzbesetzung. Eine komplette autonome Angriffsvorbereitung, der Aufstieg vom Boden auf ein abgetrenntes Dach, Nachrekrutierung ohne freie Ingenieure, ausschließlicher Zeltschutz, andere Gerätearten, Save/Load, Resync und Langzeitstabilität sind damit nicht belegt.

- Zwei Starts scheiterten vor der Simulation am Kartenstart des Clients. Die Lobby wartet vor dem Start zusätzlich 3,5 Sekunden. Die Ursache ist ungeklärt.
- `paired-409458b13517` erreichte zwanzig Geräte ohne Besatzung. Sofortige Befehle beim Erzeugen der Einheiten und Personal am Boden waren kein verlässlicher Aufbau für getrennte Dächer.
- `paired-240601aa2e7f` zeigte, dass direktes Töten eines montierten Ingenieurs im Test den Besatzungszähler nicht zuverlässig freigibt. Die neue Probe nutzt Absteigen und überprüft die Lücke. Sie behebt keine verwaisten Sitzverweise bei einem beliebigen Tod.
- `paired-1cf68bb565ca` blieb trotz freier Kräfte ohne Ersatz. Nach der lokalen Auswahl bestand `paired-a9da84fc766f` mit 129 identischen Meldungen. Im erweiterten Versuch `paired-8a389b978b8a` klappte der Zielwechsel, beide Wachen blieben aber hinter dem Gerät. Der Abschlusslauf prüfte die korrigierten Marschaufträge und setzte die Testphase vor dem Mod-Takt.

## Autonome Vorbereitung und Ingenieurnachschub

Der zusätzliche Paarlauf `paired-c7cf1a019e0b` vom 30.12.2026 bestand auf beiden PCs mit 49 Host- und 30 Clientschritten, ohne ausgelassene Schritte. Die 41 Meldungen mit der Kennung `AUTOSIEGE` stimmten ohne Zeitpräfix in Inhalt und Reihenfolge überein. Der Runner bestätigte die vollständige Rücksicherung auf beiden Rechnern. Die vier kontrollierten Bilder zeigen die Turmseite vor und nach dem Treppenbau. Der Host-Ausschnitt schneidet das Dach ab. Für die Besatzung zählen deshalb die im Spiel gemessenen Kennungen und Zustände.

### K55 · Vom leeren Angriffskontingent zum ersten Schuss

Saladin spielte gegen den KI-Lord DoNothing und zwei Menschen. Der Test stellte Startgold und ein auf Belagerung ausgerichtetes AIC ein. Es bevorzugt den reichsten Gegner, verlangt 14 Kämpfer und sieht sechs Ingenieure und drei Katapulte vor. Der Test erzeugte keine Angriffseinheiten, stellte keine Angriffsgebäude auf und schrieb weder Gegner noch Sammelpunkt, Gruppenziele oder Belagerungsphase vor. Der Angreifer baute auf den regulären Startbedingungen der Karte auf. Alle Zeiten in diesem Abschnitt sind direkte Simulationstakte.

| Takt | Beobachtung |
|---|---|
| 100 | Phase 0, kein Angriffsziel, keine Belagerungstruppen. Gilde und Söldnerposten vorhanden. |
| 5000–6000 | Die KI rekrutierte für die Belagerung. Bei 6000 zählten 17 Einheiten zu den Belagerungsrollen, darunter drei Ingenieure. Die übrigen 14 erreichten die Angriffsschwelle. |
| 6010 | Phase 2, KI-Spieler 3 als Ziel und Kachel 157605 als Sammelplatz. |
| 11810 | Phase 3 und Katapultzelt 1782 auf (395,357). |
| 13010–13210 | Übergang über Phase 4 in Phase 6. |
| 13240 | Katapult 213 mit globaler Kennung 1830 und Besatzung 199 und 189. |
| 13338 | Geschoss dieses Katapults mit Ziel (418,276). |

Das belegt die autonome Angriffsvorbereitung bis zum Schuss im angepassten Profil. Der Test trifft keine Aussage über die Häufigkeit mit Saladins unverändertem Profil, das Erreichen der geplanten Höchstzahl oder die Trefferwirkung. Der vorherige Lauf `paired-805546138e5a` erreichte mit früherem Treppenbau zwei bemannte Katapulte und den ersten beobachteten Schuss bei 13506.

### K52 · Isoliertes Dach und wiederhergestellter Zugang

Die Verteidigungsseite erhielt einen großen Turm, Gilde, Markt und einen Ballistenplatz an sechster Position. Der Test erzeugte keine Ingenieure und erteilte keine Besetzungsbefehle. Er stellte bei 7600 durch ein Mauerstück und eine Treppe den Zugang her. **Die KI baute die Treppe nicht selbst.**

- Bei 1220 stand Balliste 111 mit globaler Kennung 1302 unbesetzt auf Turm 138. Die Ingenieure 13/1186 und 3/1124 erschienen bei 3350 und 3410 am Boden. Das Dach lag in einer anderen Wegkomponente.
- Bei 6400 meldete die KI zwei verfügbare Ingenieure. Im regulären Prüfzeitfenster sank der Zähler bei 6410 auf null und stieg bei 6420 wieder auf zwei. Ohne Aufgang blieb das Gerät bis 7600 leer. Die kurzfristige Änderung des Zählers allein belegt keine Ankunft.
- Nach dem Treppenbau fiel der Zähler bei 9610 wieder auf null. Bei 10000 waren zwei Ingenieure unterwegs. Bei 10150 meldete dieselbe Balliste beide Sitze mit denselben globalen Personenkennungen wie vor dem Treppenbau. Beide Ingenieure befanden sich noch in Zustand 109 mit Bedienflag 0.
- Ab 10180 hatten beide Zustand 5 und Bedienflag 1. Die Folgeprüfung alle zehn Takte bestätigte beide Personen bis 10300. Der Test prüft deshalb zusätzlich zum Gerätezähler die lebenden Bediener, ihre Identität und ihre Zugehörigkeit. Der Vorversuch `paired-1836f761e61d` hatte die Prüfung bereits bei der ersten Sitzmeldung abgebrochen.

Damit funktioniert der Nachschub vom Boden nach Wiederherstellung des Zugangs. Ein dauerhaft abgetrenntes Dach bleibt ohne örtliche Besatzung unversorgt. Die nächste reguläre Prüfgelegenheit kann nach dem Treppenbau mehrere tausend Takte entfernt liegen.

[Host](../Testmods/MultiplayerAcceptance/scenarios/MP-siege-auto-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-siege-auto-client.json) verwenden die Karte und Startplätze des ersten Tests mit Saladin als zweitem KI-Lord. [Testcode](../Testmods/MultiplayerAcceptance/src/PairedAutonomousSiege.cs) in `9d9f1ee65519449bbdc69ada525b557f7c6c450c`. Zur Wiederholung in den folgenden Befehlen die Test-ID durch `MP-siege-auto-host` ersetzen. Mod und SDK blieben unverändert. Die öffentliche Auflösung aller 181 Spielreferenzen und die Suite-Validierung bestanden.

## Fehlende Turmtreppen

Die Option **KI-Burg wiederaufbauen** umfasst auf `ucpde_public` auch den [Zugang zu Turmposten](../BugfixesAndQoL/src/AI/Fixes/AiTowerAccess.cs). Entscheidend ist der Weg von der Tür des Bergfrieds zum geplanten Posten. Gibt es einen begehbaren Umweg über eine Mauer oder einen anderen Turm, genügt dieser. Eine Sturmleiter zählt nicht. Es geht um die Funktion des Zugangs. Die KI muss den ursprünglichen Verlauf der Treppe nicht kennen.

- Alle 16 Simulationstakte ist ein Spieler an der Reihe. Pro KI prüft der Mod damit alle 128 Takte höchstens ein Dach. Mehrere Einträge auf demselben Turm zählen einmal. Die Auswahl wechselt anhand des Simulationstakts und der aktuellen Postenliste.
- Berücksichtigt werden die von der Verteidigerverteilung unterstützten Truppenposten sowie Ballisten und Mangonellen auf lebenden eigenen Türmen. Ohne gültige Wegdaten, im letzten Verteidigungsstadium oder bei weniger als vier Stein wartet die KI.
- Die KI sucht an den vier Seiten einen geraden Zugang auf ebenem, freiem Boden im Weggebiet des Bergfrieds. Ein eigenes hohes Mauerstück hat Vorrang, danach entscheidet die Nähe zum Bergfried. Die KI baut bei Bedarf zuerst ein Mauerstück und beauftragt dann den regulären Treppenbau. Die Platzierungsprüfung und Abrechnung bleiben beim Spiel. Die Reparatur versetzt keine Einheiten und erteilt keine Besetzungsbefehle.
- Ein verbauter Innenhof, ein Graben oder fehlender Platz können den Wiederaufbau verhindern. Die KI räumt keine Hindernisse für die Treppe und plant keine verwinkelten Verbindungen. Bei fehlenden Einzelstufen kann ein anderer freier Zugang entstehen. Türme ohne geplante Posten lösen keine Suche aus.

### Multiplayer-Prüfung

[Host](../Testmods/MultiplayerAcceptance/scenarios/MP-stairs-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-stairs-client.json) verwenden die Startwelt von `MP-siege-auto`. Der bisherige Vergleichsfall schaltet nun `AiRebuild` aus, damit der Test den Zeitpunkt des Zugangs weiterhin selbst bestimmen kann. Für den neuen Lauf in den Befehlen unten `MP-stairs-host` einsetzen.

Der [Test](../Testmods/MultiplayerAcceptance/src/PairedAutonomousSiege.cs) baut den Ausgangszugang bei Takt 500, prüft die Verbindung und entfernt bei 950 die fünf unbesetzten Treppenfelder über den Script Extender. Das Mauerstück bleibt stehen. Der geplante Ballistenplatz kommt bei 1200 hinzu. Bis Takt 7600 entzieht der Test der KI Stein. Danach liefert er ausschließlich Stein. Der Abriss ist kontrolliert, kein zufälliger Treffer eines Katapults.

**Ergebnis am 30.12.2026** · `paired-9f5ed8f8e7b6` bestand auf dem Host mit 49 und auf Client mit 30 Schritten. Die 37 AUTOSIEGE-Meldungen waren ohne Zeitpräfix identisch. Beide Installationen wurden nach dem Lauf zurückgesichert und verifiziert.

| Takt | Beobachtung auf beiden Rechnern |
| --- | --- |
| 1220 | Balliste 111/1303 auf Turm 138 bei (386, 258) unbesetzt. |
| 3350 und 3410 | Ingenieure mit globalen Kennungen 1150 und 1124 am Boden erfasst. |
| 6400 | Zwei verfügbar, kein Stein, keine Treppe, kein Weg zum Dach, keine Besatzung. |
| 7600 bis 7700 | Nachschub auf 125 Stein. Bei 7700 weiterhin abgetrennt. |
| 7720 | Erste Beobachtung aller fünf Stufen. Vorrat 123 Stein. |
| 8100 | Weg vom Bergfried zum Dach bestätigt. Die erste Stufe liegt wieder direkt am erhaltenen Mauerstück. |
| 10150 | Beide Ingenieure der ursprünglichen Balliste zugeteilt. Noch keine aktive Bedienung. |
| 10180 bis 10300 | Beide bedienen die Balliste durchgehend in den Stichproben alle zehn Takte. |
| 10620 | Weiterhin genau fünf Treppenfelder im Prüffeld und ein begehbarer Weg. |

Auf beiden Bildpaaren ist erst das Mauerstück allein und anschließend eine Treppe zu sehen. Der Host zeigt nur einen Teil des Turms. Für die Bedienung zählen die Einheitenkennungen und die Zustände im Spiel. Der Test belegt den Wiederaufbau mit vorhandenem Mauerstück an einem großen Turm. Die Variante mit neuem Mauerstück, andere Turmtypen und dicht bebaute Burgen sind hier nicht separat im Multiplayer geprüft. Der Lauf endete vor dem ersten Angriffsschuss.

Der Vorlauf `paired-5d3b0f205cf8` endete vor dem Abriss, weil der Script Extender den Einstieg der Abrissfunktion bereits belegt. Der Test nutzt seitdem dessen öffentlichen Abrissaufruf. Auch dieser Vorlauf wurde vollständig zurückgesichert.

Stand `11e058e0e6386f2a834e99c438ef8abf59a6327d`, BugfixesAndQoL.dll SHA-256 `F4BC5E1FA6AF4171B23264A56F330EA0C03AF2C4B22748A7D70E05DC6C0D8B84`. SDK und Spiel-DLL wie unten. 4.886 DLL-Prüfungen, Host-/Client-Vorgaben, Quellgrenzen, Referenzprüfung und Suite-Validierung bestanden.

### Treppenneubau ohne Maueranschluss

Am 30.12.2026 hat die KI im Multiplayer an **allen fünf Turmtypen** nach vollständigem Verlust von Mauerstück und Treppe den Weg vom Bergfried zum Dach wiederhergestellt. Auf dem sechsten, rundum verbauten Platz blieb der Bau erwartungsgemäß aus. Die Mod-DLL war gegenüber dem vorherigen Test unverändert.

Der [Testaufbau](../Testmods/MultiplayerAcceptance/src/PairedStairMatrix.cs) setzt sechs Türme auf ebenen, getrennten Flächen im selben Weggebiet. Bei Takt 500 baut der Test jeweils einen Zugang. Bei 950 prüft er den Weg, ein Mauerstück und fünf Stufen pro Turm und reißt den gesamten Zugang über den Script Extender ab. Bei 1300 stellt er Stein bereit, baut zehn Wohnhäuser und prüft an jedem Standort, dass kein Weg, kein Mauerstück und keine Stufe übrig ist. Danach erhält die KI sechs geplante Armbrustschützenposten. Alle weiteren Baumaßnahmen überlässt der Test der KI.

| Turmtyp | Position | Freie Seiten | Erster bestätigter Weg ab Takt |
| --- | --- | ---: | ---: |
| TOWER1 (3 × 3) | 392, 262 | 4 | 1600 |
| TOWER2 (4 × 4) | 428, 274 | 4 | 1800 |
| TOWER3 (5 × 5) | 388, 298 | 4 | 1900 |
| TOWER4 (6 × 6) | 412, 302 | 1 | 2000 |
| TOWER5 (6 × 6) | 368, 266 | 1 | 1400 |
| TOWER4 (Kontrolle) | 380, 322 | 0 | Kein Bau bis 3900 |

Die Messungen erfolgten von Takt 1400 bis 3900 alle 100 Takte. Nach der ersten Bestätigung blieb der Weg bei jeder Messung mit genau einem Mauerstück und fünf Stufen erhalten. Alle 160 Wohnhausfelder behielten ihre Gebäude-ID. Die zwölf Screenshots zeigen die sechs Standorte auf beiden Rechnern. Beim TOWER2 verdeckt der Turm einen Teil der Treppe. Für den Nachweis zählen die Felder und die Wegabfrage ohne Sturmleitern. Der Versuch prüft die örtliche Bebauung und den Zugang. Einen tatsächlichen Truppenmarsch belegt der vorherige Ingenieurtest für TOWER4.

**Reproduktion** · In den Befehlen unten `MP-stairgrid-host` verwenden. [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-stairgrid-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-stairgrid-client.json) im Testcommit `fec786d9e13bc020e09147317b1c958400dbe212`. SDK und Spiel-DLL wie unten, Mod-DLL wie im vorherigen Treppentest. Suite-Validierung und Prüfung der 181 Spielreferenzen bestanden. Lauf `paired-1500badb7a87` bestand mit 57 Host- und 38 Client-Schritten ohne Auslassungen. Alle 25 STAIRMATRIX-Meldungen waren ohne Zeitpräfix identisch. Die gemeinsame Queue bestätigte die Rücksicherung auf beiden Rechnern.

## Reproduktion

[Host](../Testmods/MultiplayerAcceptance/scenarios/MP-siege55-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-siege55-client.json) verwenden `4spielerkarte.map`, Startplätze 0, 2, 1, 3, den lokalen Lord DoNothing und den eingebauten Lord 1. [Prüflogik](../Testmods/MultiplayerAcceptance/src/PairedSiegeSteps.cs). Über die gemeinsame Queue mit isoliertem Layout aus Script Extender, Fixes und BugfixesAndQoL ausführen.

```powershell
./Tests.ps1 doctor -ApiRoot $sdk -Json
./Tests.ps1 build -Test MP-siege55-host -ApiRoot $sdk
./Tests.ps1 run -Test MP-siege55-host -PluginLayout $layout -ApiRoot $sdk -Timeout 620 -Json
```

- Mod `694728846f0775989da9b8c196acaf402b3e5c65`, Test `6df4609136dbd76f59d349dbf7e3add9cb583205`.
- BugfixesAndQoL.dll SHA-256 `C9C659E6D4A1371C38EED2C9C6C780270EC9D378C2E1C184C46F8848454B1D40`.
- APIShared 0.127.5, SDK-Stand `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, DLL SHA-256 `D27B1EE2B4D71C1BF9CE8F1D9C833553AE159824D8BB4D0B948AA0A23B5A9D8C`.
- CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
- 4.886 Prüfungen der gebauten Mod-DLL einschließlich der Verteilung bei Zielverlust, Host-/Client-Vorgaben, Quellgrenzen, öffentliche Spielreferenzen und Suite-Validierung bestanden. Der Abgleich der nativen Dokumentation meldete vor und nach dem Eintrag dieselben 15 älteren Fehler.
