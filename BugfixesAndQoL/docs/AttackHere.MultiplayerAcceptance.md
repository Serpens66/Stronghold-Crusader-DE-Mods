# „Hier angreifen“ – Multiplayer-Abnahme

Zwei PCs, 9. Dezember 2026. BugfixesAndQoL 1.0.257 aus a0b35617d8311b82ba48c5069b4895368cb49a7e (DLL-SHA-256 2d87f0f596f464ba059ff08381cf15a529a530f51fa912cdec75386c0594864c), APIShared 0.87.4 aus 3d5772acc2fd0265c0a9c84176dc7f6c103167ac, Script Extender 2.15.2 und Fixes 1.31.1. Aufbau in Tick 240 auf beiden PCs mit Speerträger 1023, Haus 1022 und Mauerkachel 166258. Die Ticks unten bezeichnen die native Befehlsausführung auf beiden PCs.

| Fall | Lauf | Ergebnis |
|---|---|---|
| Mauer | paired-6dcfa91cbcc4 | Angriff Tick 368. Der Client kehrte mit ausgewählter Einheit in den Bewegungsmodus zurück. Teilnachweis vor dem Abbruch des späteren Gebäudeschritts. Mauerschaden wurde nicht erfasst. |
| Gebäude | paired-24125ce9a03e | Angriff Tick 320, Haus 100 → 99. Die Auswahl war direkt nach dem HUD-Klick erhalten. Beim späteren Schadensabgleich in Tick 448 war sie leer. |
| Abbrechen | paired-72c0a17c4374 | Angriff Tick 364. Erneuter Klick auf „Hier angreifen“ beendete die Zielwahl, die Auswahl blieb erhalten. Kein Stop eingereiht, dasselbe Haus nahm weiter Schaden (100 → 99). |
| Stop | paired-f1c35abce625 | Gebäudeauftrag Tick 352, genau ein Stop Tick 368. Zielwahl beendet, Speerträger blieb ausgewählt. Bis Tick 513 auf beiden PCs unverändert 10.000 Lebenspunkte am Speerträger und 100 am Haus, keine Schadensereignisse am Speerträger. |
| Host mit Client-Funktionen aus | paired-0c86243199a1 | Host-Einstellung vor Partiestart bestätigt. Angriff Tick 372, Haus 100 → 92. Host blieb mit Auswahl im Vanilla-Zielmodus. |

Für den erfolgreichen Stop-Lauf protokollierte der Runner keinen Desync. Die Abschlusswiederherstellung bestätigte beide Originallayouts, Einstellungen und 125 Spielstände einschließlich Autosaves. Der Stop-Aufbau entfernt die fünf Schützen, die in früheren Läufen den Speerträger getroffen hatten. Er prüft vor Stop den verbleibenden Fernkampfbestand und fliegende Geschosse.

## Wiederholung

1. UiAcceptance mit dem zur Testinstallation passenden APIShared-SDK bauen. Den Paarlauf mit gesichertem Host- und Client-Layout sowie vollständiger Save-Sicherung nach [Mehrspieler-Automation](../../AutomatisierungTest.md#echter-multiplayer) vorbereiten.
2. Beide PCs benötigen die Karte 4spielerkarte.map (SHA-256 17e118c1e809f599c824bab2eeddccfe08f0574c13e5fd1731ca671809b3e9b3). Auf dem Client vorab den Mod, die lokalen Client-Funktionen und „Angriffsmodus bei ‚Hier angreifen‘ korrigieren“ aktivieren. Der Runner sichert die Host-Einstellungen. Die persönlichen Client-Einstellungen werden nur gelesen.
3. Für unabhängige Läufe mit Testmods/InGameTestFramework/tools/New-AttackHerePairedCases.ps1 und -Cases building,cancel,stop,host-control die Szenariopaare in einem vorhandenen Ausgabeordner erzeugen. Je Paar Run-Paired.ps1 mit -HostScenario, -ClientScenario und dem vorbereiteten Paketlayout aufrufen. Für den Mauer-Teilnachweis die unveränderten MP-attack-here-auto-Szenarien verwenden und ATTACK_HERE_MP_WALL sowie die HUD-Prüfung direkt nach dem Klick auswerten. Ein Fehler im späteren Gebäudeabschnitt ist separat zu protokollieren.
4. ATTACK_HERE_PAIRED_FIXTURE und die ATTACK_HERE_MP-Marker beider Spielprotokolle nach Global-ID, Ziel und Befehlstick vergleichen. Nach der Serie Restore für beide PCs verifizieren.
