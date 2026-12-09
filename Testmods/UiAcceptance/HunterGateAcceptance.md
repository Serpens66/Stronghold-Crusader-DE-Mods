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

## Originalbelege und Host-Rückgabe

Die Originale liegen im Hauptworkspace unter `.work/a/hunter-gate/`. Die Zeilenangaben oben beziehen sich auf die jeweiligen unveränderten Logs.

| Datei | SHA-256 |
| --- | --- |
| `003/SP-hunters-enemy-gate_LogOutput.log` | `86addc8a428ebca1e7a39c841d33704caa37ee04ace687708f41dacc105f9046` |
| `006/SP-hunters-enemy-gate-aligned_LogOutput.log` | `0234e22b9835adf7b61ddd29dbc4ebdb20da400d7941dfdab828b9fb906e7743` |
| `006/result.json` | `d5670e4a089410ab1421af396723db13e123413509ea05b5f552e28568accddd` |

`006/result.json` meldet `Restored=true`, `GameClosed=true` und `SavesVerified=true`. Der Runner prüfte die ursprünglichen Dateien und 109 wiederhergestellte Spielstände einschließlich `Autosave - Singleplayer.sav`. Der anschließende Host-Check fand keinen Spielprozess und kein Rollback-Verzeichnis. Die Serie lief ohne Client-Zugriff und ohne globale Eingaben.
