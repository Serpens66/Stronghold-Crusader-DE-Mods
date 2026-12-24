# ImprovedHunters und feindliche Tore

Einzelspieler am 09.12.2026 mit Pathfinding `9ef9760c7` (beide nativen Suchbibliotheken), APIShared `09da7cdf9` und ImprovedHunters 1.2.8 (DLL-Git-Blob `c641925eb0bf1ad0f6f8c2d946a766987f486585`). SHA-256 der Spiel-DLL `fbcb93195fc7efca9bdac5204852efdd76f9818f59a6711750d77c9cef2831e2`. Der Produktionscode blieb unverändert.

## Torsperre AN

`SP-hunters-enemy-gate`, lokaler Lauf `003`, Beobachter `de70a987d`. Alle 109 Schritte bestanden (Logzeile 4088).

| Aufbau | Beobachtete Jagdwege für lebende Beute und Kadaver | Tatsächliche Bewegung | Logzeilen |
| --- | --- | --- | --- |
| Feindliches Tor als einziger Zugang | In je 300 Ticks kein Jagdauftrag und kein veröffentlichter Jagdweg (`attempts=0 paths=0`) | Kein Durchgang in den Beobachtungsfenstern | 2804, 3056 |
| Feindliches Tor mit freiem Umweg | Je ein veröffentlichter Jagdweg, `gatePaths=0` | Kadaverfall erreichte den Innenbereich | 3308, 3560 |
| Eigenes Tor | Je ein veröffentlichter Jagdweg durchs Tor, `gatePaths=1` | Kadaverfall durchquerte das eigene Tor und erreichte den Innenbereich | 3812, 4064 |

## Vergleich AN und AUS mit lebender Beute

`SP-hunters-enemy-gate-aligned`, lokaler Lauf `006`, Beobachter `3496d2394`. Dasselbe feindliche Tor mit offener Mittelachse (Slot 23, Besitzer 2, `(307,422)–(307,428)`, 34 Wandkacheln). In beiden Missionen war Pathfinding Core aktiv. Der erste native Jagdauftrag begann auf `(307,402)` und hatte das Ziel `(307,431)`, beide in Wegregion 1 (Logzeilen 2808, 3081).

| Beobachtung | AN | AUS |
| --- | --- | --- |
| Wirksame Einstellung laut APIShared | `true` (Z. 2762) | `false` (Z. 3037) |
| Erste veröffentlichte Route | 33 Kacheln, `gatePaths=0` (Z. 2811) | 33 Kacheln, `gatePaths=0` (Z. 3084) |
| Position auf der Gegenseite | `(302,429)`, 17:51:00.678 (Z. 2821) | `(302,429)`, 17:51:39.621 (Z. 3094) |
| Tatsächlicher Torübertritt | `crossedGate=False` (Z. 2822) | Kein Eintritt und Austritt erfasst (Z. 3098–3102, 3120) |
| Fleischaufnahme | Fall endete auf der Gegenseite | Jäger 1, 17:52:05.633 (Z. 3107) |

Bei AUS lief der Jäger auch auf dem Rückweg am Tor vorbei. Die Durchtrittskontrolle erreichte ihr 90-Sekunden-Limit. Insgesamt bestanden 49 Schritte, einer schlug fehl (Z. 3143). Der Grund für die Routenwahl bei gleicher Wegregion bleibt offen. Ein Durchtritt bei AUS wurde für lebende Beute nicht beobachtet. Ein Kadaver wurde bei AUS in diesem Vergleich nicht geprüft.

Vanilla kann beim Regionenaufbau ein unerobertes feindliches Tor temporär trennen und die regionsübergreifende Suche auch bei offenem Tor ablehnen. Der Umweg hielt Start und Ziel im selben Gebiet. Der native Befund steht in `ENEMY_GATE_VANILLA_EVIDENCE.md` der Baseline `FBCB9319` (`0xE49D0`, `0xE2610`, `0xE2F60`).

## Offline-Kandidat aus `test_gates_around.sav`

Am 10.12.2026 wurde der unveränderte Save mit SHA-256 `e0cc715b25ca66aedd129a372678c884616660a4e95a3bfa2edbb4b9344aff62` rein lesend ausgewertet. Das offene Tor 149 von Spieler 6 liegt auf der Achse `(206,364)–(212,364)`. Ein ebener, unbelegter 3×3-Bauplatz für Spieler 1 beginnt bei `(183,390)` (Land, Höhe 80, Wegregion 1). Im Save hat Spieler 1 123 Holz, 24 freie Bauern und Kornspeicher 212. Der native Grundpreis des Jägerstands beträgt 5 Holz. Die nähere freie Fläche bei `(203,365)` hat eine gegnerische Einheit in rund 6 Kacheln Abstand. Am weiter entfernten Platz beträgt der kleinste Abstand zu den geprüften lebenden Einheiten von Spieler 6 rund 30 Kacheln.

Die freie Beutekachel `(218,364)` östlich des Tors liegt ebenfalls auf Land in Wegregion 1. Auf den Richtungsmasken aus Section `3030` sind es von der freien Kachel `(184,389)` nördlich des Bauplatzes 37 Schritte bis zur Beute. Werden rein rechnerisch nur die beiden Toranschlüsse aus der Kopie des Graphen ausgeblendet, sind es 86 Schritte. Das belegt einen kurzen Weg über die Torachse im gespeicherten Zustand. Die Auswertung verwendete Sections `3003`, `3004`, `3005`, `3012`, `3015`, `3021`, `3026`, `3030`, `4013` und `2022`.

Die 3×3-Prüfung deckt Gelände und Belegung ab. Die endgültige Zulassung durch die reguläre Bauprüfung (`0x77E60`), der Austritt des regulär zugewiesenen Jägers und der Torzustand beim ersten Jagdauftrag bleiben offen. Regulärer Bau (`0x6D580`) markiert die Topologie zur Aktualisierung. Die gespeicherten Wegregionen garantieren daher keine unveränderte Wegregion nach dem Bau. Das Tor kann im laufenden Spiel automatisch schließen. Der Save bleibt als Eingang erhalten. Für einen belastbaren AN/AUS-Vergleich wurde daraus noch keine ausführbare Fixture erstellt.

### AUS-Spielversuch vom 10.12.2026

Lauf `008`, Szenario `SP-hunters-enemy-gate-save`, Originalsave und Basispaket per SHA-256 geprüft. Das Laden und die Kontrolle der ausgeschalteten Torsperre bestanden. Um 13:20:15 wurde der bezahlte Jägerstand `349/2416956` bei `(183,390)` erstellt (Logzeilen 2752–2758). Der Stand erhielt nacheinander mehrere Arbeiter-IDs. Kein Arbeiter erfüllte vor dem Abbruch die Prüfbedingungen für einen lebenden, diesem Stand zugewiesenen Jäger in ruhender Ausgangslage (2759–2781).

Um 13:21:38 meldete das Spiel, dass die Ratte (Spieler 3) Serpens (Spieler 1) getötet hatte (2779–2780). Die native Niederlage markiert die Gebäude des ausgeschiedenen Spielers zur Entfernung (`0xCD190 → 0xC3F10 → 0xC4290`, Baseline `FBCB9319`, `PLAYER_DEFEAT.md`). Rund vier Sekunden nach der Meldung war der Jägerstand verschwunden. Die Fixture brach bei der Rekrutierung ab (2782–2784, 23 Schritte bestanden, 1 fehlgeschlagen, 1 übersprungen). Die Prüfung erreichte weder das Einsetzen der Beute noch die Auswertung einer Jagdroute. AUS bleibt für den Torübertritt offen. Die Anlage qualifizierte sich nicht für einen AN- oder Kadaververgleich.

Der unveränderte Save enthält Serpens' lebenden Lord `65/2413753` bei `(471,558)` mit 150.000 HP und ohne Niederlagenstatus (Sections `2022/3015`). Der Todesfall trat erst während des Laufs ein. Die wechselnden Arbeiter-IDs belegen Zuweisungen und Freigaben. Über Tod, Weg oder Zustandswechsel der einzelnen Arbeiter geben die Logzeilen keine Auskunft.

Friedenszeit ist für diesen Originalsave kein qualifizierter Schutz. `Lobby.PeaceTime` setzt den Wert beim Start einer neuen Partie. Das Laden stellt den gespeicherten Timer wieder her, und nachträglich erzwungene Friedenszeit würde native Angriffs- und KI-Entscheidungen ändern. `HumanUnitInvulnerability` 0.1.2 könnte den Lord gegen die abgedeckten Schadenspfade schützen. Sie schützt jedoch alle menschlichen Soldaten und Lords, lässt Jäger, Bauern und Gebäude regulär verwundbar und nimmt explizite `KillUnit`-Aufrufe vom Schutz aus. Weder der genaue Schadenspfad des Lordtods noch ein Betrieb mit Schutz ausschließlich für Lord `65/2413753` ist für dieses Paket belegt. Ein neuer geschützter Vergleich wurde daher nicht vorbereitet.

Der Runner meldete die geprüfte Rücksicherung von Einstellungen, Plugin- und Patcher-Layout und den Spielständen. Der anschließende Host-Check bestätigte, dass kein Spielprozess und kein Rollback-Verzeichnis mehr vorhanden waren. Alle 109 Save-Dateien einschließlich `Autosave - Singleplayer.sav` stimmten im unabhängigen SHA-256-Abgleich mit `008/saves-before.json` überein.

Das Originalprotokoll liegt im Jagdtor-Archiv unter `008/` und das Ergebnis im lokalen Laufordner. SHA-256 des `SP-hunters-enemy-gate-save_LogOutput.log`: `c7c07db1fb2e1464585bbe06a1d3c8de04d7f3282b46d8a9ad9cdf7a2f7a75e4`. SHA-256 von `result.json`: `a2acac903bf03f6d311274da53680dbc38e9fe5e8ad1a3ab055bf99e60e654de`.

### Geschützter AUS-Spielversuch vom 10.12.2026

Lauf `010` mit unverändertem `test_gates_around.sav` und dem Schutzpaket aus `1efde474b`. Das Paket startete im Einzelzielmodus ohne geschützte Einheit (Logzeile 1640) und prüfte seine Hooks für die geladene Sitzung 1 (2772). Der Originalsave wurde erfolgreich geladen und AUS in der Sitzung bestätigt. Der Test brach unmittelbar vor dem Anfordern des Lordschutzes und vor dem Bau ab (2790–2793, 23 Schritte bestanden, 1 fehlgeschlagen, 1 übersprungen). Es gab keine Rekrutierung, keine Jagdroute und keinen Torübertritt.

Der Abbruchtext meldete ein fehlendes Schutzpaket. Im selben Lauf hatte `ModSettingsDefaults` den verwalteten Plugin-Verweis bereits per `ReferenceEquals` erfolgreich erkannt (2547). Die Fixture verwendete anschließend `plugin.Instance != null`. Dabei behandelt Unity die beim Startup-Cleanup zerstörte Plugin-Komponente als null, obwohl der verwaltete Verweis für den Aufruf der statischen Schutz-API verfügbar ist. Die Testquelle verwendet jetzt `ReferenceEquals`, wie beim vorhandenen Testzugriff auf Plugins nach dem Cleanup. Der Nachlauf unten bestätigte die Aktivierung im Spiel.

Der Hintergrundrunner stellte Layout, Einstellungen und Spielstände wieder her. Ein unabhängiger Nachcheck bestätigte die SHA-256-Werte aller 109 Spielstände samt Autosave, keinen laufenden Spielprozess und kein Rollback-Verzeichnis. Das Originalprotokoll liegt im Jagdtor-Archiv unter `010/` und das Ergebnis im lokalen Laufordner. SHA-256 von `SP-hunters-enemy-gate-save-lord_LogOutput.log`: `5ae14f343c18835a3642487d2fc71febdb6cdacb86019c58f7ae74288092c55b`. SHA-256 von `result.json`: `76d19895ff0286009a61b8d1a3b93ec186cb69e4af78753066aa8b150a695ed3`.

### Nachlauf mit korrigiertem Plugin-Zugriff

Lauf `012` am 10.12.2026. Originalsave und Schutzpaket wurden wieder per SHA-256 bestätigt. Der korrigierte Test aktivierte den Einzelzielschutz um 13:46:24 für Lord `65/2413753`, Sitzung 1, mit 150.000 HP (Logzeilen 1640, 2772, 2791). Der bezahlte Bau des Jägerstands `349/2416956` bei `(183,390)` gelang (2792). Die Prüfungen für Lord, Stand und offenes feindliches Tor blieben während der Wartezeit gültig. Bei Tick 13.627 stand die Hütte weiter (2831), deutlich nach dem Abbruch von Lauf `008` kurz nach Tick 6.427.

Nach 180 Sekunden war noch kein regulär zugewiesener lebender Jäger in ruhender Ausgangslage bestätigt (2832–2834, 23 bestanden, 1 fehlgeschlagen, 1 übersprungen). Die Arbeiter-ID wechselte mehrfach. Von Tick 10.027 bis zum letzten Abtastpunkt war sie durchgehend 0 (2822–2831). Der Lauf erfasste weder die Ursache der Freigaben noch den Zustand einzelner Arbeiter. Die Beute wurde nicht eingesetzt. Gleiche Wegregion für den tatsächlichen Jagdstart, Jagdroute und Torübertritt bleiben offen. Es gab keinen weiteren Lauf.

Der Runner prüfte die Rücksicherung von Layout, Einstellungen und Spielständen. Der unabhängige Nachcheck bestätigte 109 Save-Hashes einschließlich `Autosave - Singleplayer.sav`, keinen laufenden Spielprozess und kein Rollback-Verzeichnis. Das Originalprotokoll liegt im Jagdtor-Archiv unter `012/` und das Ergebnis im lokalen Laufordner. SHA-256 von `SP-hunters-enemy-gate-save-lord_LogOutput.log`: `fe6fdb7267480734371658dffcf91978beb06c580c622870d078a414077c78d3`. SHA-256 von `result.json`: `fbebbf21569ce53fd23260f011b73d1dc7cec42388ddcee531c6f9734a84fcd1`.

## Originalbelege und Host-Rückgabe

Die unveränderten Spielprotokolle und Testpakete liegen im lokalen [Jagdtor-Archiv](../../.work/a/hunter-gate/Jagdtor-Originalbelege.zip), sortiert nach Laufnummer und mit `SHA256.json` für alle Einträge. Die Zeilenangaben oben beziehen sich auf die Originalprotokolle im ZIP. Kompakte Lauf- und Rücksicherungsnachweise liegen direkt unter `.work/a/hunter-gate/` in den jeweiligen Laufordnern.

| Datei | SHA-256 |
| --- | --- |
| `003/SP-hunters-enemy-gate_LogOutput.log` | `86addc8a428ebca1e7a39c841d33704caa37ee04ace687708f41dacc105f9046` |
| `006/SP-hunters-enemy-gate-aligned_LogOutput.log` | `0234e22b9835adf7b61ddd29dbc4ebdb20da400d7941dfdab828b9fb906e7743` |
| `006/result.json` | `d5670e4a089410ab1421af396723db13e123413509ea05b5f552e28568accddd` |

`006/result.json` meldet `Restored=true`, `GameClosed=true` und `SavesVerified=true`. Der Runner prüfte die ursprünglichen Dateien und 109 wiederhergestellte Spielstände einschließlich `Autosave - Singleplayer.sav`. Der anschließende Host-Check fand keinen Spielprozess und kein Rollback-Verzeichnis. Die Serie lief ohne Client-Zugriff und ohne globale Eingaben.

## Geschützte Rekrutierung und bestätigte Ankunft

Lauf 014 verfolgte sieben regulär zugewiesene Arbeiter bis zur Umwandlung in Jäger. Alle sieben erhielten einen Weg und starben vor der Ankunft. Die Arbeiterzuweisung wurde erst nach dem Tod gelöscht. Eine eingetragene Arbeiter-ID allein belegt daher weder die Umwandlung noch die Ankunft.

Lauf 016 lud denselben unveränderten Save und schützte den Lord sowie den tatsächlich zugewiesenen Jäger mit getrennten Freigaben. Der regulär rekrutierte Jäger `565/2415183` erreichte den Arbeitszugang `(184,393)` lebend mit 5.000 HP. Die Freigabe endet bei Ankunft, Verlust der Zuordnung oder Missionsende. Der Jäger war während der anschließenden Jagdprobe wieder verwundbar. Damit ist die Rekrutierung mit geschützter Anreise belegt.

Beim Einsetzen der Beute war das feindliche Tor 149 offen und beide Kacheln lagen in Wegregion 1. Kurz danach war die Jägeridentität nicht mehr bestätigt. Der letzte Abbruch protokollierte keine Todesursache. Für die gesetzte Beute wurden weder eine Jagdroute noch ein Tordurchtritt beobachtet. Änderungen am Überleben können die KI in diesem Save mittelbar beeinflussen.

Der Host wurde mit 109 identischen Save-Hashes einschließlich Autosave zurückgegeben. [Rekrutierungsdiagnose](../../.work/a/hunter-gate/014/Rekrutierungsbefund.md) · [Lauf 016](../../.work/a/hunter-gate/016/Jagd-AUS-Befund.md) · [Rückgabe](../../.work/a/hunter-gate/016/host-return-verification.json)
