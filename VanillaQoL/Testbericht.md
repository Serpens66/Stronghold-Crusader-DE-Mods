# Vanilla QoL 0.3.1 – Prüfung des Komplettpakets

21.12.2026, installierte Spielversion und Testumgebung wie im Bericht zu 0.3.0 unten. SHA-256 des neuen ZIP ist `BF0404A28487A8D2ED671E37E8E34882750E2B5F276397F4440ABA315D9ED1CB`. Der Build prüft alle 20 Dateien. Das Paket enthält genau ein Plugin mit NetworkMode 0, ohne Testmod, Script Extender oder APIShared.

## Abnahme 0.3.1

- Der automatische Einzelspielertest durchlief 2.400 Bilder ab Tick 214697. Er prüfte die Daten aller sechs Statistikseiten mit je zwei Spielerzeilen. Die frei zusammengestellte Seite enthielt den tatsächlichen Nahrungswert der ersten Tabellenzeile. Unbekannte und doppelte Spalten wurden abgelehnt. Der Angstwert lag im gültigen Bereich. In der Testmatrix wurden sieben Umweltverluste und drei gegnerische Treffer gezählt, zwanzig Selbsttreffer ausgeschlossen.
- Die KI-Prüfung bestätigte getrennte Profilschlüssel, gültige und ungültige Auswahlbereiche, Entfernung doppelter Lose und das Auslassen eines schon verwendeten Gegners. Das sind Aufrufe der Produktivmethoden im geladenen Spiel. Eine tatsächliche Lobby wurde dabei nicht umkonfiguriert. Die AIV-Vorschau erzeugte 824 Eckpunkte und übersprang eine absichtlich fehlende Datei.
- Die Referenz mit BepInEx und Testmod lud die erzeugte Kopie (SHA-256 `ACEFCC14C43004F121357BCB76557A1505050889D9457F2B0B31968F7FD939A7`) bei Tick 214804 und verarbeitete weitere 2.400 Bilder. Der Wechsel zu einem vollständig loaderfreien Spiel bleibt ein eigener manueller Test.
- Die Prüfung des gepackten Zwischencodes bestätigte die vier Multiplayer-Rücksprünge und die drei zugelassenen Befehle. Darüber hinaus kontrolliert sie die ablehnenden Zweige der beiden Hostprüfungen in LordChoices und der Zuschauerprüfung vor ReadScores. Die KI-Vorauswahl verwendet System.Random im Hostdialog, keine Zufallsquelle der Spielsimulation. Die Statistik greift erst nach der Zuschauerprüfung auf die Spielerwerte zu. Es gibt keine zusätzlichen Befehle für diese Änderungen.
- Die visuelle Prüfung der HP beim Überfahren von Truppensymbolen, die umgekehrte Blätterrichtung über echte Tasteneingabe, das Verhalten mit einer echten zweiten Installation und die Anzeige des Schutts bleiben in der [Testliste](Spieltests.md). Weder Maus noch Tastatur wurden automatisch bedient.

## Messungen 0.3.1

Die Schlacht test_dustyFPS2 mit Volley lief über 800 Spielschritte und 6.585 Bilder. Median 2,5129 ms, P95 4,7562 ms, P99 9,4511 ms, 22 Speicherbereinigungen. Unter 672 Geschossobjekten waren maximal 499 gleichzeitig sichtbar, im Mittel 176,11. Die Spitzen lagen bei 2.440 Nachbildern, 1.309 gültigen Einheitendatensätzen und 308 Balkenkandidaten. Das Mesh erreichte 2.416 Eckpunkte.

Der Anzeigeaufwand einschließlich der übersprungenen Leseversuche betrug 0,2693 ms im Median, P95 0,3845 ms, maximal 0,5469 ms. 80 von 224 Versuchen verwendeten bei besetzter Sperre den bisherigen Darstellungsstand weiter. Die Frist von 250 ms wird beim nächsten Stichprobentermin geprüft. Die Referenzwerte der vorigen Serie unten zeigen ähnliche Mediane, aber kürzere P99-Zeiten. Das ist kein gleichzeitig erhobener Vergleich. Die Ursache der längeren Einzelbilder ist offen.

Der Gerbereitest mit aktivem Spieler beobachtete 77 lokal korrigierte Transparenzwerte bis zum Minimalwert 0. Alle vier abschließenden Spielstarts waren erfolgreich. Testdaten, Befehle und Abgrenzung der Messung stehen unten. Die Detailmessung mit Stoppuhr ist im aktuellen Testmod aktiv.

---

# Vanilla QoL 0.3.0 – Spieltests und Prüfung des Pakets

Stand 21.12.2026. SHCDE V2.8.2, Windows x64, BepInEx 5.4.23.5. Der Arbeitsstand basiert auf develop, HEAD 67e670f66593fd3dfc4f7557eaf05c19e2148ecb. Änderungen sind lokal und uncommittet.

| Datei | SHA-256 |
| --- | --- |
| VanillaQoL.zip | 5CABC2CBB8E2CF9FF2F6036A2249F124F51FD596735055960418F1A419F98856 |
| Assembly-CSharp.dll | BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789 |
| CrusaderDE.dll | FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2 |
| test_dustynoattack2.sav | 0DBCE9B0BDCA8759839592E27CF53B65DD116C014320457F4E68E6E22F88406A |
| test_dustyFPS2.sav | E8F684E2AB0692F6781AB5FD3992E11DFA0A56A8A773D19C73622107283978DB |

## Schlacht mit Fernkämpfern

Der [Testmod](../Testmods/VanillaQoLTest/Probe.cs) läuft nur bei eigenem Startkennzeichen in einem isolierten Spielverzeichnis. Jeder Durchgang verwendet einen neuen Prozess auf einem separaten Win32-Desktop mit denselben Spieldaten. Die Referenz enthält BepInEx und den Messmod. Weder das Modpack noch der Script Extender noch APIShared werden geladen. Die Befehle zur Aufstellung der Testtruppen stehen ausschließlich im Testmod. Er prüft vor der Platzierung den Einzelspielermodus und speichert die Schlacht nicht.

Die gespeicherte Kamera in test_stresstest5 zeigte innerhalb der Messzeit keine sichtbaren Geschosse der erfassten Typen. In test_dustyFPS2 waren es zunächst maximal zwei. Für die Vergleichsmessung fordert der Test deshalb über die Platzierung des Spiels pro Seite 348 Bogenschützen an. Das sind Platzierungsversuche, keine gezählten Einheiten. Die Parteien 1 und 4 stehen sich bei Kartenfeld 442,386 gegenüber. Kamera und Zoom 0,5 bleiben während der Messung fest. Der Test verlangt mindestens 200 gleichzeitig sichtbare Geschosse, durchschnittlich mindestens 50 und mindestens 800 Einträge in der Darstellungsmenge des Spiels in der Spitze. Die Darstellungsmenge kann auch andere Figuren als Kämpfer enthalten.

Bei 1280 × 720, Spieltempo 40, deaktiviertem VSync und ohne Bildratenlimit beginnt die Messung nach 80 Spielschritten bei Tick 2385060. Sie umfasst 800 weitere Schritte. Der Test erfasst die Bildzeiten über Unity unscaledDeltaTime. Je neu beobachtetem Spielzeitwert zählt er Pfeile, Bolzen und Typ 24 anhand der aktiven Sprites und prüft die Sichtbarkeit. Bei übersprungenen Spielzeitwerten fehlen einzelne Stichproben. Angegeben sind Millisekunden pro Bild, kleinere Werte sind besser.

| Lauf | Bilder | Median | P95 | P99 | GC Gen 0 | sichtbare Geschosse Ø / Spitze | Nachbilder Spitze |
|---|---:|---:|---:|---:|---:|---:|---:|
| Referenz A | 6.864 | 2,5437 | 5,5634 | 7,1407 | 23 | 176,91 / 503 | 0 |
| VanillaQoL A | 6.455 | 2,5599 | 4,8644 | 8,8837 | 23 | 175,81 / 499 | 2.440 |
| Ohne Spuren A | 6.492 | 2,5107 | 4,3730 | 14,0018 | 23 | 176,32 / 503 | 0 |
| VanillaQoL B | 6.642 | 2,4920 | 4,7388 | 9,1261 | 22 | 177,20 / 503 | 2.440 |
| Ohne Spuren B | 6.605 | 2,4886 | 4,3674 | 11,6714 | 22 | 176,33 / 503 | 0 |
| Referenz B | 6.954 | 2,4845 | 5,4727 | 6,9561 | 23 | 176,91 / 503 | 0 |

Alle sechs Läufe erreichten 1.326 Einträge im Darstellungsbestand und 672 Geschossobjekte. Bis zu 503 Geschosse waren gleichzeitig sichtbar. In beiden Durchgängen mit Spuren lag der Median weniger als ein Prozent über der jeweiligen Referenz. P95 war kürzer, P99 dagegen um 1,74 bzw. 2,17 ms länger. Auch die Anzahl verarbeiteter Bilder fiel in beiden Durchgängen mit Mod geringer aus. Die Messung belegt somit keinen durchgehend gleich schnellen Ablauf. Ohne Spuren stieg P99 weiter an. Daraus lässt sich keine eindeutige Ursache ableiten.

Die Beobachtung in der Schlacht erreichte 1.309 gültige Einheiten und 308 Kandidaten für zusätzliche Balken. Das gemeinsame Mesh enthielt bis zu 2.416 Eckpunkte, also 302 Balken nach Sichtprüfung durch den Renderer. Der Spielstand ist im Zuschauermodus. Das Abfragen eigener beschädigter Gebäude ist deshalb in dieser Messung nicht enthalten.

Serie B misst im Testmod zusätzlich die Zeit von HealthDisplay.Sample bis zum Ende von Rebuild mit einer Stoppuhr. Mit Spuren ergaben 161 Messungen Median 0,3264 ms, P95 0,4523 ms, Maximum 0,9037 ms. Ohne Spuren ergaben 162 Messungen 0,3132 / 0,3991 / 0,6113 ms. Dies misst die Aufbereitung etwa alle 120 ms ohne GPU-Zeit. Die Referenz B lief zeitweise parallel zum Build des nächsten Testmods. Serie A ist der Vergleich ohne diese zusätzliche Instrumentierung.

## Abdeckung

Der automatische Test prüft die Daten und die tatsächlich erzeugten UI-Objekte über Spielmethoden ohne globale Maus- oder Tastatureingaben. Eine visuelle Abnahme, das Senden echter Spielbefehle in einer gemischten Lobby und die Bedienung sämtlicher Menüs sind damit nicht abgedeckt.

- Der Build und die Prüfung der Quellgrenzen liefen durch. Die Offlineprüfungen des Builds waren erfolgreich. Die ZIP-Datei enthält 20 Dateien, genau ein Plugin und keinen Testcode.
- Der Lauf mit test_dustynoattack2 prüfte 35 unter der Hauptkennung gepatchte Methoden, vier Schildregionen, den aktiven Markt, die fünf Betragsbeschriftungen, Radar-Wiederverwendung, Ballisten-Versatz, Pause und Tempoänderungen bis zum Testwert 95. Die Anzahl der Hooks umfasst keine anderen Besitzerkennungen.
- Die Weltmarkierung für die Kachel in der Bildmitte lag bei ungefähr 638 × 358 Pixeln. Das lokale Eingabefeld erhielt den Tastaturfokus und gab ihn wieder ab. Der Test sendete keine Nachricht. Die fünf Statistikseiten lieferten je zwei Zeilen. Die AIV-Vorschau erzeugte 824 Eckpunkte.
- Die KI-Prüfung verwendete einen eigenen Eintrag im Arbeitsspeicher. Sie bestätigte die Wiederherstellung der Drehung und bei einer fehlenden Burgdatei die Beibehaltung der bisherigen Auswahl. Speichern über die echte Lobby und die Übernahme bei anderen Teilnehmern bleiben offen.
- Ein Test mit künstlichen Neustartmetadaten und fehlendem Kartennamen im Kartenkatalog bestätigte die bytegleiche erneute Kodierung und die leere ladbare Kartenreferenz. Es wurde keine echte Karte gelöscht. Ein tatsächlich verlorenes Workshop-Szenario ist damit noch nicht abgenommen.
- Der Test schrieb einen separaten Spielstand über die Autosave-Dateiroutine und den Schreiber des Spiels. Die Referenz lud ihn bei Tick 214789 und lief nach der Aufwärmphase 2.400 Bilder weiter. Der Test ruft den Schreiber direkt auf. Timer, Kamerapositionsspeicherung und ein vollständig loaderfreier Wechsel sind separat zu prüfen.
- Zwei Vorversuche scheiterten an Testannahmen. Der Zuschauer-Spielstand enthält KI-Parteien statt eines aktiven menschlichen Spielers. Zudem muss die Markierung nach dem Layout und in Bildschirmkoordinaten gemessen werden. Diese Fälle sind im Prüflauf korrigiert.

## Zusätzliche Prüfungen

- Das Spiel las zwei Bergfriede bei (393,489) und (401,300). Der Test prüfte im geladenen Spiel die Randbilder 82, 89, 90, 105 der Torhausregel sowie den Ausschluss erhöhter Flächen. Ungültige Empfänger und zu hohe Liefermengen wurden in der Grenzprüfung verworfen. Es wurden keine Waren versandt.
- Die Prüfung des Referenzwechsels verwendete die separat erzeugte Datei mit SHA-256 AE8CC5A944EA9A95FA0A8DA6B9AB14CD7A2592A4899D9912DD9940BB1F120AFA. Das Referenzspiel enthielt BepInEx und den Testmod.
- Der Gerberei-Spielstand test_gerber.sav (SHA-256 0F55BF859669E6D535C4B79726341131D479418AD45FE9BA0B519BBA46E93EA0) lief mit aktivem Spieler 1 ab Tick 2552. Der Test beobachtete 77 geänderte Transparenzwerte bis zum Rohwert 0. Die 160 Messungen der Anzeige einschließlich Gebäudesuche ergaben maximal 0,0652 ms bei bis zu 41 Einheiten. Eine große Spielerburg wurde dabei nicht gemessen.
- Im Spielstand test_gates_vanilla.sav (SHA-256 09AE0EA16B2BAEBB29F601A03D057DB4F8C804BFE3BEB10836A5CA14D5C35173) ließ die erste einmalige Stichprobe wegen einer belegten Sperre keine Prüfung zu. Die korrigierte Testversion wartet bis zu 40 Ticks auf eine prüfbare Stelle. Der Test bildete 300 Kandidatenpositionen und beendete die Suche beim ersten passenden Tor. Dort rief der Test die produktive Korrektur mit beiden Bildfamilien auf. Die Höhe wechselte von −6 auf 14, im alternativen Pixie-Modus blieb sie bei −6. Das ist keine simulierte Mausbedienung.
- Für den Schutt an Grabenkanten und die Bedienung durch einen aktiven menschlichen Spieler fehlt die visuelle Abnahme. Die [Testliste](Spieltests.md) enthält die konkreten Schritte.

## Multiplayer

Die [Prüfung der gepackten DLL](../Testmods/VanillaQoLTest/CheckMultiplayer.ps1) kontrolliert vier Multiplayer-Rücksprünge in Autosave und Spieltempo, native Importe, Marshal-Schreiboperationen, direkte Schreibzugriffe auf Felder der Spielassembly und ausgewählte Netzwerkaufrufe. Die drei direkten GameAction-Aufrufe verwenden RadarClicked, Autotrade_SetSell und Ally_SendGoods. Die Argumentreihenfolge der Lieferung entspricht dem Bestätigen im Dialog des Spiels. Die Regeln gelten nur in der aktuellen Sitzung und dürfen maximal einen Auftrag je neu beobachtetem Zeitpunkt einreichen.

Die KI-Vorlieben verwenden getrennte Schlüssel je Modus. Bei einer neuen KI im regulären Hostdialog werden die lokalen Dateien des Spiels aufgelöst. Die Wiederherstellung setzt die Burg- und KI-Auswahl vor einer Aktualisierung über die vorhandene Methode UpdateHostInfo. Es gibt keine zusätzlichen Pakettypen. Dies ändert die Lobbyauswahl, die alle Teilnehmer vor dem Start gleich übernehmen müssen. Für die Wiederherstellung einer fehlenden Karte dient ein separater Dateikopf ausschließlich der Kodierung von Neustartdaten.

Die statische Prüfung kann indirekte Änderungen durch Methodenaufrufe, zur Laufzeit geänderten Zwischencode oder Reflexion nicht ausschließen. Sie ist kein Beweis für identische Simulationszustände. Beim [echten Test mit beiden Hostrollen](Spieltests.md) sind KI-Pakete, Warenübergaben, Markt, Rollenwechsel und Laden die wichtigsten offenen Fälle.

## Wiederholen

Ab dem Workspace mit gestartetem Steam, geschlossenem Spiel und den oben genannten Spielständen. Der letzte Standardlauf erzeugt die Eingabe für den anschließenden Wechseltest.

```powershell
dotnet build Testmods/VanillaQoLTest
pwsh -File Testmods/VanillaQoLTest/CheckMultiplayer.ps1
pwsh -File Testmods/VanillaQoLTest/Run.ps1
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Reference -RoundTrip
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Battle dustyFPS2 -Volley -Reference
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Battle dustyFPS2 -Volley
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Battle dustyFPS2 -Volley -NoTrails
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Battle gerber
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Battle gates_vanilla
```

Der [Funktionsstand](Funktionsstand.md) unterscheidet enthaltene, teilweise umgesetzte, offene und ausgeschlossene Einträge.
