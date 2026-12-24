# Vanilla QoL 0.7.0 – Einzelspieler und Leistung

Testfassung für SHCDE V2.8.2, develop bei 34e0c630083fdbeacecd6b0865f5d5e13e8e6a22 mit lokalen Änderungen. SHA-256 des Komplettpakets `16909084CDAE474D7C83767F95B8CD5D93EA1CE84832F4701F2F6B9DB109FB9A`. Gegenprobe mit 0.6.1 aus dem bisherigen Paket `772443B461B37BF235BBBA7B543D0A27E56D773947E69E4AF065AADC087A63E4`. Der Mod läuft ohne installierte APIShared-, Script-Extender- oder Modpack-DLLs.

## Prüfung und Reichweite

- [Codeabgleich](Codeabgleich.md) mit 109 Positionen. Der Build und die Prüfungen im Ordner [VanillaQoLTest](../Testmods/VanillaQoLTest) untersuchten unter anderem 194 Quellprüfsummen, 466 öffentliche Spielmember, 74 UI-Ressourcen, 162 Bilder und Kataloge, 67 Einfügepunkte und die XAML-Ausschnitte bei 1080, 1440 und 2160 Pixeln Höhe. 23 gleichnamige Dateien stimmen nach Normalisierung überein. Für die Adapter gelten die einzeln beschriebenen Unterschiede. Kein Pixelvergleich.
- Testläufe über Run.ps1 auf einem separaten Win32-Desktop mit eigener Spielkopie und BepInEx. Kein Maus- oder Tastaturzugriff. Die Referenz lädt BepInEx mit dem Testmod und ohne VanillaQoL. Der erste Entwicklungslauf zeigte eine zu frühe Noesis-Initialisierung und die fehlende Bibliothek System.Xml.Linq. Der endgültige Build erzeugt die Ansicht beim Einbinden und verarbeitet die Ausschnitte mit System.Xml. CheckSources.ps1 kontrolliert die referenzierten Bibliotheken.
- Mit `-Candidate` wurden Custom-Lord-Suche und Spalten, beide Zufallsfilter, AIC/AIV-Suchen, Dropdown, Vorlagenknopf und Dialog am realen, noch ausgeblendeten Frontend aufgebaut. Das Laden und Speichern der Vorlagen wurde separat mit temporären Daten für eine und acht Burgen einschließlich Überschreibschutz geprüft. Eine vollständige Interaktion in einer geöffneten Online-Lobby, Sprachwechsel, ungewöhnliche Namen und alle Bedienfolgen sind nicht belegt.
- Im Spiel geprüft wurden unter anderem lokale Markierungen und Radarprojektion, sechs Statistikseiten, das Öffnen und Schließen des Bauplanfensters mit Suche und Ziehgriff, die Auswahl eines integrierten Plans mit 515 Kacheln aus 199 Einträgen, Ausfall einer Datei, Pause, Tempo und Autosave. Mit `-Reference -RoundTrip` und `-Candidate -RoundTrip` lief derselbe Spielstand ab Tick 214823 jeweils 2400 Bilder weiter. Auch ein unveränderter Testspielstand wurde mit dem Mod geladen.
- `-Candidate -Battle gerber -Orders` prüft unter anderem die kostenpflichtige Reparatur, die Gegnerdistanz mit synthetischen Testeinträgen unter der Simulationssperre, Flächenbau und Abriss, fünf Kontrollgruppenfälle und den Angriffsmodus. CheckInput.py bestätigte 974 Pfade und ihre Schreibzugriffe anhand der in diesem Prozess erfassten Eingaberoutinen. Bei Warenlieferungen prüft der Test Bestände, die Befehlsreserve und die sichtbare Fußzeile. Die Testdaten müssen über Vanillas UpdateGoods auch das Warensymbol setzen, andernfalls schützt die Layoutprüfung die unvollständige Fußzeile vor Überlagerung. Der Testempfänger war nicht verfügbar. Das Bearbeiten und Zustellen an einen echten Verbündeten bleibt ungeprüft.
- Der Netzwerkcheck untersucht bekannte Schreibzugriffe, Befehlswege und Rollenbedingungen im Paket. Ein Lauf mit einem Vanilla-Gegenüber als Host und Gast, einschließlich Wechsel, Laden und Wiederverbinden, steht aus. Die Tests erlauben keine Garantie gegen Desyncs.

## Große Schlacht

Run.ps1 mit `-Battle dustyFPS2 -Volley`, zusätzlich `-Reference` für die Referenz bzw. `-Candidate` für 0.7.0. Der Aufruf ohne beide Schalter benutzte vor Austausch der ZIP die oben genannte 0.6.1. Fixierter Spielstand, 1280 × 720, Kamera auf 442/386, Zoom 0,5, VSync aus, kein FPS-Limit. Nach 80 Schritten Vorlauf folgen 800 Spielschritte ab Tick 2385060. Die Spitze lag bei 1326 Einheiten und 672 Geschossen. Bildzeiten in ms. GC zählt die beobachteten Sammlungen der Generation 0.

| Lauf | Variante | FPS | Median | P95 | P99 | Maximum | Schritte/s | GC |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| 2eb062 | Referenz | 268,51 | 3,1763 | 6,6209 | 8,2873 | 458,23 | 38,94 | 23 |
| e3913f | 0.6.1 | 305,36 | 2,9629 | 5,2519 | 6,88 | 16,37 | 39,85 | 21 |
| 685825 | Referenz | 293,30 | 2,9008 | 6,2981 | 7,9735 | 399,60 | 39,09 | 24 |
| 5525fc | 0.7.0 | 313,33 | 2,903 | 5,1879 | 6,7356 | 15,99 | 39,84 | 20 |
| 28cfb8 | 0.6.1 | 290,39 | 3,159 | 5,3604 | 7,2583 | 15,46 | 39,84 | 21 |
| cd133e | 0.7.0 | 309,88 | 2,9404 | 5,1977 | 6,974 | 16,49 | 39,86 | 20 |
| 670cd6 | Planner | 261,57 | 3,5393 | 5,7654 | 7,6454 | 16,12 | 39,84 | 19 |
| 95e28f | Planner | 260,95 | 3,5111 | 5,8164 | 7,6283 | 16,94 | 39,87 | 19 |

Beide Referenzläufe zeigten den längsten Frame bei Tick 2385380. Nur einer fiel mit einer Speicherbereinigung zusammen. Bei beiden Modversionen blieb die Spitze unter 17 ms. In dieser Szene gab es gegenüber 0.6.1 keinen wiederholbaren Verlust mit geschlossenem Planer. Die Messreihen reichen für keine allgemeine FPS-Prognose.

Die Zusatzläufe mit `-Candidate -Battle dustyFPS2 -Volley -Planner` hielten die CastlePlanner-Ansicht und die Vorschau „Vanilla Rat 1“ mit 515 Kacheln am Schlachtzentrum offen. Geprüft wurden der Aufbau vor und die Sichtbarkeit nach dem Messintervall. Im Mittel 261,26 gegenüber 311,61 FPS bei geschlossenem Planer, rund 16,2 % weniger. Die kombinierte Zusatzlast betrifft die Darstellung. Die Messung trennt Fenster, Vorschau und Verdeckung nicht. Eine große manuell ausgewählte Truppengruppe, weitere Auflösungen und wechselnde Menüs unter Last sind nicht separat vermessen.

## Frühere Prüfberichte

# Vanilla QoL 0.6.1 – Unabhängige Nachprüfung

Arbeitsstand auf develop bei 07bbcae9b1aefcf0dad4c82705792113e8e8fa20. SHA-256 des ursprünglich getesteten Pakets `0B90A9394432E7BC932BDEDC855CA06023971BFFB47F90A7B961CB1C79C4BFA0`, Mod-DLL `8DF53374AD62AE4DEBC0D30BE230FCF49C1D0EFF773AD40DE2DCC1F4E8DF6829`. Spielversion wie 0.6.0.

Im [aktuellen Komplettpaket](VanillaQoL.zip) wurde anschließend nur die zweisprachige Installationsanleitung ergänzt. SHA-256 des ZIPs 772443B461B37BF235BBBA7B543D0A27E56D773947E69E4AF065AADC087A63E4. Alle 19 übrigen Dateien einschließlich der geprüften Mod-DLL sind laut SHA-256-Vergleich unverändert.

### Einzelspieler und Codeprüfung

`Testmods/VanillaQoLTest/Run.ps1 -Battle gerber -Orders` (e85c74f3). Der Test lief auf einem separaten Desktop und bestand einschließlich kostenpflichtiger Reparaturen, Feindnähe, Bau und Abriss, Zielmodus und fünf Kontrollgruppenfällen.

* Vor der Korrektur (25a1a670, 0.6.0) wechselten native Auswahl und HUD nach der Serienreparatur von 194 auf 159. Im finalen Lauf blieb beides auf 194. Der frühere Lauf scheiterte später an der Prüfung abgerissener Hütten. Der Test unterscheidet jetzt globale Gebäudeidentitäten bei wiederverwendeten Slots und prüft zusätzlich beide geräumten Positionen.
* Im kontrollierten Mauertest gelten 0x300 und 0x400300 als dasselbe Ziel. 0x100 bleibt verschieden. Der Test deckt die Grafikänderung durch gesetzte Kachelwerte ab.
* Der Test für automatische Lieferungen prüft unter der Sperre Absender, Vorrat, Reserve, Pech und Empfängerlimit. Mit 15 freien Auftragsplätzen lehnte die Prüfung ab, mit 16 ließ sie zu. Die Testsonde setzte die Werte zurück, ohne aus der künstlich gefüllten Liste zu senden.
* Build und CheckMultiplayer.ps1 bestanden, einschließlich der Ablehnungspfade und der Wiederherstellung im kompilierten Paket. CheckInput.py bestand 974 Prüfungen der aufgezeichneten x64-Pfade und Schreibzugriffe. Der [native Abgleich](Vanilla-Gleichlauf.md) beschreibt die Grenzen. Kein tatsächlicher Desync beobachtet. Ein gemischter [Host- und Gasttest](Multiplayer-Abgleich.md) bleibt offen.

### Schlacht mit vielen Geschossen

`-Battle dustyFPS2 -Volley` (522ba12f), gleicher Aufbau wie unten für 0.6.0. Über 800 Schritte mit bis zu 1.326 Einheitenobjekten und 672 Geschossobjekten (503 sichtbar) erreichte das Spiel 39,85 Schritte pro Sekunde und 318,98 FPS. Von 6.405 Bildern brauchten 95 % höchstens 4,96 ms und 99 % höchstens 6,65 ms. Maximum 14,02 ms. Das liegt in der Größenordnung der vorigen Messungen. Ein einzelner Lauf ohne gleichzeitigen Massenabriss oder Liefersturm belegt keine allgemeine Leistungsänderung.

---

# Vanilla QoL 0.6.0 – Abnahme im Einzelspieler

Lokaler Arbeitsstand auf develop bei 4be3685853f9ddecaef2e0fb1a377747b98e44fb. SHA-256 des damaligen Komplettpakets `8E21E782CEF458149E37C7900D36CD6C362453DCCBFA2F6939D497ED2C68C699`, der Mod-DLL `FA2752C3EE36E851383F22F1EC094B72524FDA3A97CE3A5900642915B8C8A6EF`. Die geprüften Spieldateien sind gegenüber 0.5.0 unverändert.

### Funktionsprüfung

[Run.ps1](../Testmods/VanillaQoLTest/Run.ps1) mit `-Battle gerber -Orders`, Aufzeichnung QoL5e8646a527be4c2bac18d4d49dc311ae.txt. Separate Spielkopie, eigener Desktop, keine globalen Eingaben. Der Testmod stellt seine Ziele im Speicher der Einzelspielerpartie her. Die zusätzlichen Erzeugungsaufrufe und Testdaten sind nicht im Paket enthalten. Es wurde kein Benutzerspielstand überschrieben.

| Prüffall | Beobachtung |
|---|---|
| „Hier angreifen“ | Zweimal den echten GameAction-Befehl ausgeführt. Beide Modusfelder wechselten von 1 auf 5 und zurück auf 1. Cursor und Ressource wurden zurückgesetzt. Die beiden Folgepfade für Mauer und Gebäude wurden anhand des geladenen Codes geprüft, nicht durch einen vollständigen Angriff per Maus. |
| Kontrollgruppen | Native HUD-Routine mit vorbereitetem Gruppeneintrag und fünf Zustandskombinationen. Aktiver Eintrag und unvollständiger Übergang blieben erhalten. Vollständiger Übergang, Entlassung und abweichende globale ID wurden verworfen. Der Test stellt die Zustände unter der Engine-Sperre her und restauriert sie. Keine manuelle Durchspielung jeder Entlassungsart. |
| Lager | Der vollständige Verbund aus vier Teilen bei (661,450) ergab genau einen Auftrag. Keine aktive Teilkennung blieb zurück. Holz fiel von 46 auf 0. Ein gesonderter Versuch mit nur einem erfassten Teil lieferte null Ziele. |
| Befestigungen | Eigener Turm bei (672,469) entfernt. Die Prüfung wartet auf den Übergang von Zustand 1 nach 2. Tor und Zugbrücke als kontrollierte Datensätze im Spiel geprüft. Vollständiger Verbund akzeptiert, fehlende oder fremde Brücke abgewiesen. Kein End-to-End-Abriss eines von Spielern errichteten Tors mit zwei Brücken. |
| Mauern, Pech, Gräben | In der Partie mit nativen Spielroutinen auf freien Kacheln angelegt. Über die normalen Mod-Eingabepfade ausgewählt und abgerissen. Auf (673,458), (673,462) und (673,466) war das jeweilige Flag danach gelöscht. Treppe als Testdatensatz geprüft. |
| Dekoration | Eigene isolierte Dekoration bei (660,448) entfernt. Bei einem weiteren Dekorationsmarker neben dem Ziel brach die Vorprüfung für Geländezieltypen ab. Fremdbesitz, Belegung und die lokale Vormerkung wurden gesondert geprüft. |
| Bisherige Funktionen | Menü mit elf Kategorien, Schaltflächen, HP-Karten, Markt, Lieferfenster, Bau und Abriss von zwei Häusern, Garten, Galgen, Zwinger und Fallgrube bestanden. Reparatur mit simulierter Feindnähe und Mindestabbuchung geprüft. Von 99 auf 100 HP kostete ein Holz. Rastervorschau mit 64 Bauplätzen im Mittel 0,03378 ms ohne Zeichnen. |

Zwei frühe Tests verwechselten Slotbelegung und Objektidentität. Im Kontrolllauf QoLf64671f1603d4b9ebe424f4745fa9790 wechselte der Turm von ID 7335477 zu einem anderen Gebäudetyp mit ID 7335532. Der frühere Lagerplatz wurde mit der ID 7335684 neu vergeben. Die Endprüfung vergleicht die globale ID und sucht beim Lager zusätzlich nach Resten des Verbunds. Die erste Pechprüfung war zu eng. Der endgültige Code berücksichtigt den frisch angelegten und den ruhenden Zustand.

### Spielstand und weitere Funktionen

Die Läufe `-Mute` (6baa7530), `-Reference -RoundTrip` (ce121eb4) und `-RoundTrip` (585831f8) bestanden jeweils mit 2.400 Bildern. Der Test speicherte mit 0.6.0 und lud dieselbe Datei getrennt ohne und mit VanillaQoL. Es gab keinen Zwischenspeichervorgang in der Referenz. SHA-256 der temporären Datei `9905C891541C8EDBDDFF245D10ABDBE11D805B77ACBCD2EBD890F0C532DF4394`. Unter anderem Radar, Chatfokus, KI-Profile, fehlende Karte, sechs Statistikseiten, Baupläne, Pause und Speichern geprüft. Beim Laden mit Mod waren keine alten Aufträge oder Lieferungen aktiv.

### Gleichlauf

[Abgleich des Codes](Vanilla-Gleichlauf.md), [Prüfung der gepackten DLL](../Testmods/VanillaQoLTest/CheckMultiplayer.ps1) und [Dekodierung der vier aufgezeichneten Fragmente](../Testmods/VanillaQoLTest/CheckInput.py) mit 974 Fällen bestanden. Die Quellprüfung für permanente Eingriffe erlaubt den Stand von LocalInputSites.cs nur unter seinem geprüften SHA-256. Die Hashprüfung am Spiel, Live-Bytevergleiche und die Prüfungen im separaten Testmod ergänzen einander. Im untersuchten Pfad kein neuer Desync-Auslöser gefunden. Ein Zweirechnertest mit [Host- und Gastwechsel](Multiplayer-Abgleich.md) bleibt offen.

### Große Schlacht

`-Battle dustyFPS2 -Volley`, Referenz zusätzlich mit `-Reference`. Je 800 Simulationsschritte ab 2385060 bei 1280 × 720, Zoom 0,5 und Tempo 40. Dieselbe Testsonde mit BepInEx in allen Läufen. Maximal 1.326 Einheitenobjekte, 672 Geschossobjekte und 503 sichtbare Geschosse. Mit Mod bis zu 2.440 Nachbildsegmente. Bildzeiten in Millisekunden. Die Messung betrifft den laufenden Kampf, nicht gleichzeitiges Ziehen eines großen Abrissrechtecks.

| Lauf | FPS | P95 | P99 | Maximum | Bilder über 33 ms |
|---|---:|---:|---:|---:|---:|
| 0.5.0 · 4092f309 | 301,70 | 5,338 | 7,212 | 16,01 | 0 |
| Referenz · ab975137 | 282,54 | 6,476 | 7,998 | 419,54 | 1 |
| 0.6.0 · 2a399ac2 | 318,91 | 5,063 | 6,650 | 14,85 | 0 |
| Referenz · 8af450c3 | 281,63 | 6,318 | 7,893 | 400,86 | 1 |
| 0.6.0 · 84b09c16 | 346,96 | 4,732 | 6,259 | 16,59 | 0 |

Beide Referenzläufe zeigten die lange Pause in Director bei Schritt 2385380. Mit 0.6.0 erreichte das Spiel 39,79 bzw. 39,81 Schritte pro Sekunde. Der größte Abstand zwischen Bildern betrug 16,59 ms. Es gab keinen vergleichbaren Ausreißer. Die Stichprobe zeigt keinen Einbruch gegenüber dem einzelnen Kontrolllauf von 0.5.0. Aus der Streuung lässt sich kein belastbarer allgemeiner FPS-Gewinn ableiten.

### Reproduktion

```powershell
& ./VanillaQoL/build.bat /nopause
& ./Testmods/VanillaQoLTest/CheckMultiplayer.ps1
dotnet build Testmods/VanillaQoLTest
& ./Testmods/VanillaQoLTest/Run.ps1 -Battle gerber -Orders
$log = Get-ChildItem Testmods/VanillaQoLTest/bin/QoL*.txt | Sort-Object LastWriteTime -Descending | Select-Object -First 1
& 'D:/CDesktopLink/Portable/Python/WinPy64/python/python.exe' Testmods/VanillaQoLTest/CheckInput.py $log.FullName
& ./Testmods/VanillaQoLTest/Run.ps1 -Battle dustyFPS2 -Volley
& ./Testmods/VanillaQoLTest/Run.ps1 -Battle dustyFPS2 -Volley -Reference
```

---

# Vanilla QoL 0.5.0 – Einzelspiel und gemischter Multiplayer

Grundlage ist develop bei 4be3685853f9ddecaef2e0fb1a377747b98e44fb mit dem lokalen Arbeitsstand. SHA-256 des Komplettpakets `EE6498BB65ABD2FAD7DFA0F2A1ECC05DF6AAFC69AC7FEB4D125D4AA224C6F87D`, der Mod-DLL `0E59990499FCB28553B881D1F0E5C12FB078DE6771926DA76BE3BC8AC2B2D253`. Assembly-CSharp.dll `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`, CrusaderDE.dll `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.

Die Spielstarts liefen über [Run.ps1](../Testmods/VanillaQoLTest/Run.ps1) in separaten Spielkopien auf einem isolierten Desktop ohne globale Eingaben. Die Referenz enthält BepInEx und die Testsonde, aber kein VanillaQoL. Ein unveränderter zweiter PC war nicht beteiligt. Die [Abnahme für Host und Gast](Multiplayer-Abgleich.md) steht aus.

## Ergebnis nach Phase

| Phase | Ergebnis und Grenze |
|---|---|
| 1 · Reparatur | Bestanden für zwei beschädigte Gebäude. In der isolierten Gerber-Partie einen synthetischen Eintrag in der Gegnerliste unter der Spielsperre angelegt und vor Freigabe zurückgesetzt. Abstand R−1 blockierte, R und R+1 nicht. Das zuerst angeklickte Haus blieb bei 50/100. Nur die andere Reparatur verbrauchte fünf Holz (69 → 64). Ein neuer Auftrag verbrauchte drei Holz (64 → 61). 99 → 100 HP kostete ein Holz. Kein Auftrag bei vollen HP. Kein Test mit echtem heranlaufendem Feind, Verbündetem oder allen Materialkombinationen. |
| 2 · Bauen und Abriss | Zwei Wohnhäuser gebaut und entfernt. Bezahlte sechs Holz je Haus, Rückgabe drei je Haus. Test der Bodenwerte für sieben Werkzeuge und Kartenrand. 64 Plätze im großen Rechteck, im Mittel 0,029 ms je reiner Neuberechnung nach Aufwärmen über fünf Durchläufe, ohne Zeichnen. Eine frühere Messung mit wiederholter Methodensuche war ungeeignet. Filtermenü über Noesis geprüft, Starttyp und leerer Start geprüft. Garten, Galgen, Zwinger und Fallgrube jeweils gebaut und durch den regulären Abriss entfernt. Holz beim Zwinger 54 → 44 → 49, bei der Grube 49 → 43 → 46. Gruben besitzen 0/0 HP. Der erweiterte Test prüft die ursprüngliche globale ID, weil Slots wiederverwendet werden. Keine vollständige Prüfung aller Untertypen, Rotationen, Gesten und Rückzahlungen. |
| 3 · Gruppen und Angriff | Nach [Abgleich der Befehlswege](NativeAudit.md) ausgeschlossen. Keine Änderungen an Entlassung, Zielmodus oder Stopp. |
| 4 · Truppen und Markt | Test mit mehr als 70 künstlich zusammengestellten Gruppen im echten HUD, Seitenwechsel und Rücksprung nach Verkleinern. Krone und Porträt geprüft. 20 Markttasten und Beschriftungen, erste Ware einschließlich Preisformel und Auswahl geprüft. Kein vollständiger Kauf- und Verkaufsdurchlauf. Die Konfigurationswerte None und F8 wurden beim Neustart korrekt eingelesen, ohne Tastatureingaben. |
| 5 · Baupläne | Lokaler Plan mit 902 und eingebaute Ratte 1 mit 2.100 Mesh-Eckpunkten. 199 Katalogeinträge in dieser Installation. Fehlende Datei übersprungen. Symbole sind vereinfacht. Keine geometrische Abnahme aller Burgformen. |
| 6 · Lieferungen, Lobby, Dateien | Mit simulierter Empfängerauswahl im HUD Vorlage ohne automatische Aktivierung, Pause, Fortsetzen und Entfernen geprüft. Keine diplomatischen Änderungen oder echte Sendung. Profilzuordnung, Rotation, fehlende Dateien und fehlende Kartenreferenz im Test geprüft. Die neuen Lobby- und Dateileisten, echte Host-/Gast-Interaktion und weitere Auflösungen und Sprachen sind nicht visuell abgenommen. |
| 7 · Paket | Prüfungen für Shared-Grenzen, Build, Metadaten, Montage des ZIP und [IL-Prüfung](../Testmods/VanillaQoLTest/CheckMultiplayer.ps1) bestanden. 16 Loader-Dateien sowie DLL, Anleitung, Lizenz und info.json. Die Testsonde ist nicht enthalten. Die Prüfung kontrolliert die Ablehnungszweige der Gegnerprüfung vor Reparatur und Abriss sowie die erlaubten Übertragungswege. Sie beweist keinen Gleichlauf. |

Für die Auftragsprüfung `-Battle gerber -Orders` mit [Orders.cs](../Testmods/VanillaQoLTest/Orders.cs) verwenden. Der Test wartet auf die HUD-Aktualisierung und den Bauabschluss. Bei der Bergfriedprüfung nimmt die Sonde die Lesesperre vor der Stichprobe, damit eine belegte Sperre nicht als fehlender Bergfried gezählt wird. Der Mod selbst behält die nicht blockierende Vorschau.

## Schlacht mit Geschossen

`-Battle dustyFPS2 -Volley`, jeweils 800 Schritte ab 2385060, 1280 × 720, Zoom 0,5 und Tempo 40. 1.326 Einheitenobjekte, 672 Geschossobjekte, bis zu 503 sichtbare Geschosse, mit Mod bis zu 2.440 Nachbildsegmente. P95 und P99 beziehen sich auf Bildintervalle in ms. Die Tabelle enthält alle Hauptläufe chronologisch. Die letzten sechs Läufe wechseln direkt zwischen den Versionen.

| Fassung | FPS | Schritte/s | P95 | P99 | Max. ms | Über 33 ms |
|---|---:|---:|---:|---:|---:|---:|
| 0.4.2 | 306,43 | 39,87 | 5,306 | 7,326 | 26,01 | 0 |
| Referenz | 299,69 | 39,11 | 6,077 | 7,539 | 391,90 | 1 |
| 0.4.2 | 318,52 | 39,83 | 4,970 | 6,704 | 14,93 | 0 |
| Referenz | 297,90 | 39,11 | 6,151 | 7,856 | 396,29 | 1 |
| 0.4.2 | 309,74 | 39,79 | 5,125 | 6,716 | 15,51 | 0 |
| Referenz | 298,88 | 39,12 | 6,047 | 7,667 | 407,06 | 1 |
| 0.5.0 | 292,94 | 39,80 | 5,525 | 7,308 | 14,85 | 0 |
| 0.5.0 | 282,29 | 39,82 | 5,889 | 8,826 | 17,15 | 0 |
| 0.5.0 | 310,24 | 39,86 | 5,247 | 7,148 | 16,71 | 0 |
| 0.4.2 neu gebaut | 333,29 | 39,86 | 4,885 | 6,612 | 13,94 | 0 |
| 0.5.0 | 293,25 | 39,80 | 5,299 | 7,109 | 15,46 | 0 |
| 0.4.2 neu gebaut | 345,71 | 39,82 | 4,744 | 6,284 | 14,11 | 0 |
| 0.5.0 | 334,73 | 39,83 | 4,828 | 6,672 | 14,79 | 0 |
| 0.4.2 neu gebaut | 310,77 | 39,83 | 5,243 | 7,200 | 17,27 | 0 |
| 0.5.0 | 342,12 | 39,79 | 4,797 | 6,500 | 19,05 | 0 |

Die Referenz stockte in allen drei Läufen bei 2385380. Mit 0.5.0 überschritt kein Bild 19,05 ms. Die sechs Läufe je Modversion ergeben 314,65 gegenüber 301,75 FPS im Median (−4,1 %) und 6,710 gegenüber 7,128 ms beim Median der P99-Werte. Beim engeren Vergleich in abwechselnder Reihenfolge sind es 333,29 gegenüber 334,73 FPS und 6,612 gegenüber 6,672 ms. In den drei Paaren schwankt die FPS-Differenz von −12 % bis +10 %. Daraus lässt sich weder ein stabiler Leistungsverlust noch vollständige Leistungsgleichheit ableiten. Die Schlacht misst den laufenden HUD-Betrieb, keine geöffneten Kataloge.

Das Ausgangspaket 0.4.2 hat die unten dokumentierte Prüfsumme AB66C3… . Für das Wechselverfahren wurde 0.4.2 separat aus dem oben genannten Commit mit den fünf verlinkten Shared-Quelldateien und build.bat /nopause gebaut. ZIP-SHA-256 `9E1DE53D9F7738159430B9AD028186BA76DC58D1009D237DBE5ECE3746DE09DD`. Die Sonde erhielt abwechselnd dieses Paket und 0.5.0.

## Wechsel des Spielstands

Bestanden mit `-Mute`, dann `-Reference -RoundTrip`, dann `-RoundTrip`. Derselbe lokal erzeugte Spielstand wurde zunächst ohne VanillaQoL und danach mit VanillaQoL geladen. Beim letzten Start waren keine Aufträge und Regeln aktiv. Die lokale Konfiguration für das Tastenkürzel wechselte zwischen None und F8. Dies ist ein Ladetest, kein Nachweis für eine über zwei Rechner fortgesetzte Partie.

---

# Vanilla QoL 0.4.2 – Einzelner HUD-Ruckler bei Spielschritt 2385380

21.12.2026 auf develop, Grundlage 4da71b3941ffc785955b71f53180596285785e23 plus lokale Änderungen. SHA-256 des mit BepInEx 5.4.23.5 gepackten ZIP `AB66C389154163251AD2057DE995E6486FA9146B6FBB2A483179E1C1A3418D0D`. Die normalen Spieldateien blieben unverändert.

## Ursache

Die Spur aus [VanillaOptimization, V5](../VanillaOptimization.md) trifft für diese Schlacht zu. Der Renderer wartet in FatControler.NoesisGUIUpdateChecksInGame → HUD_AlliesPanel.ShowAlliesPip → EngineInterface.GetMeritData auf die Sperre des Simulationsthreads. Beim Test mit 0.4.1 und bei der Referenz endete die jeweils längste Rangabfrage nur 0,008 ms nach dem längsten Aufruf von EngineInterface.run. Beide Spitzen traten beim selben Spielschritt auf. Der langsamste der je 62 SetAchData-Aufrufe benötigte höchstens 0,012 ms. Daher wurde nur der periodische Verbündetenhinweis geändert.

Der [geprüfte Datenfluss](UpdateToNewDLL.md) unterscheidet den Lesezugriff von Befehlen. Es gibt keinen globalen Rangdaten-Cache. Der letzte Hinweis bleibt bei belegter Sperre sichtbar oder ausgeblendet. Die abgelaufene Aktualisierungsfrist bleibt fällig. Die erste freie Abfrage verwendet das Original einschließlich dessen Ein-Sekunden-Frist. Die Verzögerung unter dauernder Konkurrenz hat keine feste Obergrenze. Öffnen des Panels, Lieferungen, Rangliste und Speicherpfad sind unverändert.

## Vergleich im Spiel

`Testmods/VanillaQoLTest/Run.ps1 -Battle dustyFPS2 -Volley -TraceDirector`, bei der Referenz zusätzlich `-Reference`. Wie unten 800 Spielschritte, separater Desktop, 1280 × 720, Zoom 0,5, Geschwindigkeit 40. Pro Lauf 1.326 Einheitenobjekte, 672 Geschossobjekte und bis zu 503 sichtbare Geschosse. Beide Modversionen erreichten 2.440 Nachbilder. Alle Zeitangaben in der Tabelle sind Maxima in ms. Die Werte einzelner Spalten können aus verschiedenen Bildern stammen.

| Paket | Simulation run | Rangabfrage | Hinweis | HUD insgesamt | Bildintervall |
|---|---:|---:|---:|---:|---:|
| BepInEx und Sonde | 493,52 | 387,444 | 387,448 | 387,51 | 390,61 |
| 0.4.1 | 476,99 | 373,818 | 373,822 | 373,88 | 376,70 |
| 0.4.2 A | 516,24 | 0,008 | 0,065 | 2,90 | 14,69 |
| 0.4.2 B | 492,54 | 0,011 | 0,032 | 2,81 | 15,18 |

In allen vier Messfenstern erfolgten 20 Rangabfragen. Nach dem Messfenster von B hielt ein eigener Testthread den echten Monitor. Das geschlossene Panel gab für beide erzwungenen Hinweiszustände jeweils den bisherigen Wert zurück. Es erfolgte kein Rangzugriff und die Frist blieb fällig. Nach Freigabe wurde genau einmal gelesen, ein sofortiger zweiter Aufruf hielt die Frist ein und der Monitor war anschließend frei.

Zwei Kontrollläufe ohne `-TraceDirector` mit dem fertigen Paket ergaben 326,51 und 340,68 FPS, 6,999 und 6,567 ms P99 sowie maximal 16,76 und 15,15 ms. In beiden Läufen gab es kein Bildintervall über 33,33 ms. Geometrie- und Lastprüfungen bestanden. Absolute FPS verschiedener Messserien sind nur eingeschränkt vergleichbar.

Der gemessene lange Simulationsaufruf blieb erhalten. Die Sonde bestimmt dessen Gesamtdauer, nicht die genaue native Ursache. Die [frühere Untersuchung zu KI-Gruppenbewegungen](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/SIM_TICK_SPIKE_PATHING.md) ist kein Einzelnachweis für diesen Spielschritt. Während eines solchen Aufrufs kann weiterhin ein neuer Spielzustand fehlen. Andere synchrone Zugriffe können weiterhin warten.

Build, Paket- und statische Multiplayer-Prüfung bestanden. Keine echte Netzwerkpartie und keine Prüfung einer realen Verbündetenanfrage zwischen zwei Spielern. Der zusätzliche Test mit beiden Hinweiswerten prüft den Sperrpfad im Einzelspieler.

---

# Vanilla QoL 0.4.1 – Performance in der großen Bogenschützenschlacht

21.12.2026 auf develop, Grundlage 4da71b3941ffc785955b71f53180596285785e23 mit lokalen Änderungen. Komplettpaket mit BepInEx 5.4.23.5, SHA-256 `128E560A5ED671702389DD3C3173CEA463BCDEA7207DB20C7C50A78896FC3378`. Build mit `VanillaQoL/build.bat /nopause`, Paketprüfung und statische Prüfung mit `Testmods/VanillaQoLTest/CheckMultiplayer.ps1`. Keine Änderung an der regulären Spielinstallation. Getestet wurde im Einzelspieler auf einem isolierten Win32-Desktop.

## Korrektur der früheren Messung

Die frühere Differenz von 4–7 % bei der Bildanzahl eignet sich nicht als Schätzung für den Verlust durch den Mod. Der Test hat während des Messfensters nur beim Mod wiederholt Typen und Felder über Harmony AccessTools gesucht. Bei den Gesundheitsbalken geschah das alle 20 dargestellten Spielschritte. War kein Spurnetz vorhanden, kam wiederholt eine Suche nach diesem Netz hinzu. Die Sonde löst die statischen Felder jetzt vorab auf. Der Geschosszähler läuft weiterhin auch in der Referenz.

## Reproduktion

`dotnet build Testmods/VanillaQoLTest`, dann `Testmods/VanillaQoLTest/Run.ps1 -Battle dustyFPS2 -Volley`. Die Referenz mit `-Reference` enthält BepInEx und die Messsonde. Für `-Baseline040` das unten über SHA-256 identifizierte alte Paket als `Testmods/VanillaQoLTest/bin/previous040.zip` bereitstellen. `-UncachedProbe` aktiviert die frühere Abfragemethode. Die Zusatzdiagnose `-TraceDirector` getrennt ausführen. Die Messsonde gehört ausschließlich ins Testspiel.

Je Lauf 800 Spielschritte ab 2385060, 1280 × 720, Zoom 0,5, Geschwindigkeit 40, keine Bildbegrenzung. Kamera 442/386, Parteien 1 und 4. Gemessen wurden Zeitabstände zwischen Aufrufen von Application.onBeforeRender mit Stopwatch. FPS sind die Anzahl vollständiger Intervalle geteilt durch ihre Dauer in Sekunden. Das P99 bezeichnet die Grenze zu den langsamsten 1 % dieser Intervalle. Die alten PASS-Zeilen verwenden weiterhin Unity-Zeiten. Das sind keine Messungen der Bildausgabe am Monitor oder isolierte GPU-Zeiten.

## Messreihe

Reihenfolge vorwärts und rückwärts. Die Spalten für Spuren und HP summieren die Zeit im entsprechenden Code über die ganze Schlacht. Die zusätzliche Netzprüfung erfolgte nach dem Messfenster.

| Paket | FPS | P99 ms | Maximum ms | Spuren ms | HP ms | Abfragen ms | Bilder über 16,67 ms |
|---|---:|---:|---:|---:|---:|---:|---:|
| 0.4.1 | 360,07 | 6,121 | 372,37 | 178,52 | 57,15 | 33,57 | 1 |
| 0.4.0 | 347,19 | 6,429 | 364,91 | 229,29 | 60,67 | 33,39 | 1 |
| Referenz | 353,36 | 6,862 | 375,38 | – | – | 52,48 | 1 |
| Referenz | 346,42 | 7,088 | 267,25 | – | – | 51,42 | 1 |
| 0.4.0 | 372,1 | 5,952 | 358,76 | 221,83 | 54,51 | 31,86 | 2 |
| 0.4.1 | 371,83 | 5,999 | 362,65 | 186,99 | 54,43 | 37,51 | 1 |

Mit der alten Abfrage im sonst gleichen 0.4.0-Test entstanden 42 Intervalle über 33,33 ms, 346,56 FPS und 7,424 ms P99. Die Abfragen belegten 1.504,38 ms, davon 1.480,02 ms im langsamsten Prozent. In einem weiteren Versuch waren es 1.591 ms. Nach der Umstellung entfielen in beiden 0.4.0-Läufen insgesamt jeweils unter 34 ms auf die Abfragen und nur 0,18–0,20 ms im langsamsten Prozent. Über 33,33 ms blieb in allen sechs Vergleichsläufen genau ein Intervall. Der Test selbst erklärt somit die wiederkehrenden großen Spitzen. Welchen Anteil er an der damaligen FPS-Differenz hatte, lässt sich wegen der Streuung nicht exakt abziehen.

Alle Läufe erreichten 1.326 Einheitenobjekte, 672 Geschossobjekte und bis zu 503 gleichzeitig sichtbare Geschosse. Mit Mod wurden maximal 2.440 Nachbilder gemessen. Am Ende ergaben sich jeweils 217 Segmente, 835 Eckpunkte, 1.203 Indizes und 1.376 Eckpunkte für Balken. Die Sonde prüfte UV- und Farbanzahl, Transparenzbereich, gültige Indizes und das Dreiecksmuster der Balken. Das ist keine Prüfung auf pixelgleiche Bilder.

## Wirkung und Grenzen

- Die Geschossspuren speichern transformierte Eckpunkte und UVs für die verbleibende Lebenszeit. Abgelaufene Bereiche werden gesammelt entfernt. Das funktioniert auch bei unterschiedlich großen Sprites. Das Ausblenden, die Reihenfolge, die Höchstzahl und die Aktualisierung bleiben erhalten. Die Zeit dafür sank im Mittel von 225,56 auf 182,76 ms, also um 19 %. Rund 43 ms entsprechen 0,21 % der Laufzeit. Das ist keine Prognose des FPS-Zuwachses.
- Die Gesundheitsbalken verwenden ihre Dreiecksindizes wieder. Für Abfrage und Aufbau zusammen wurden im Mittel 57,59 ms in der alten und 55,79 ms in der neuen Version gemessen. Der Unterschied ist klein gegenüber der Streuung.
- Die eigentliche Kartenverarbeitung einschließlich der darin aufgerufenen Methoden kostete mit 0.4.1 rund 1.020–1.040 ms gegenüber 855–871 ms in der Referenz. Die Vorbereitung der Grafikdaten im Mod selbst brauchte unter 2 ms. Der zusätzliche Aufwand innerhalb der Kartenverarbeitung lässt sich damit keinem einzelnen Eingriff sicher zuweisen.
- Die Spielgeschwindigkeit lag bei 39,11–39,19 Schritten pro Sekunde. Die Mittelwerte von 349,89 FPS in der Referenz, 359,65 FPS mit 0.4.0 und 365,95 FPS mit 0.4.1 belegen bei zwei Durchläufen je Variante keinen allgemeinen Geschwindigkeitsvorteil. Die früheren 4–7 % Verlust ließen sich unter diesen Bedingungen nicht reproduzieren. Weitere Auflösungen und echter Multiplayer bleiben offen.

## Einzelner großer Ausreißer

Der langsamste Frame trat in allen sechs Läufen bei Spielschritt 2385380 auf, genau 400 Schritte nach dem Laden. Dabei wurde weder die Karte über processTestMap aktualisiert noch die Spur gezeichnet. Der Speicherbereinigungszähler änderte sich in keinem dieser sechs Intervalle. Die größten Intervalle lagen zwischen 267 und 375 ms.

Zwei zusätzliche Läufe mit `-TraceDirector` grenzten ihn auf `FatControler.NoesisGUIUpdateChecksInGame` ein. Ohne Mod entfielen 353,66 von 356,44 ms darauf, mit 0.4.1 waren es 358,99 von 361,68 ms. Der Director kann die Oberfläche nach 100 ms ohne neuen Kartenpuffer aktualisieren. Die genaue Ursache innerhalb dieses Aufrufs, etwa eine Wartezeit, ist offen. Der Ausreißer ist auch ohne VanillaQoL vorhanden. Die Mod überspringt keine HUD-Aktualisierung.

Das frühere ZIP bleibt als SHA-gebundene lokale Testeingabe für diesen Vergleich in `Testmods/VanillaQoLTest/bin/previous040.zip`. Ausgeliefert wird ausschließlich das neue Komplettpaket. Die Messungen in den folgenden älteren Berichten stammen aus der damaligen Testmethodik.

---

# Vanilla QoL 0.4.0 – Prüfung des Komplettpakets

21.12.2026 auf develop, Grundlage 4da71b3941ffc785955b71f53180596285785e23 mit den lokalen Änderungen. SHA-256 des ZIP ist `2C94280F4ADD16DF5AFC4571F7BED8F376E2F1195E83664EB9078E4B88C09477`. BepInEx 5.4.23.5 und VanillaQoL sind enthalten. Keine Installation im normalen Spielordner. Die Tests liefen auf einem separaten Win32-Desktop ohne globale Maus- oder Tastatureingaben.

## Einzelspieler

- `Testmods/VanillaQoLTest/Run.ps1 -Battle gerber -Orders` lädt die geprüfte Spielstandkopie. Der separate Testmod setzt im Arbeitsspeicher zwei eigene Gebäude auf halbe HP. Die Farm und das Wohnhaus wurden auf je 100/100 repariert. Von 69 Holz blieben 61. Die ursprünglichen HUD-Kosten des Wohnhauses meldeten 0. Die Anzeige des Mods errechnete 50/100 HP. Beim Gebäudewechsel war der Hammer in einem früheren Lauf verborgen geblieben. Die Anzeige prüft die Auswahl jetzt nach dem Panelaufbau und bei der regelmäßigen HUD-Aktualisierung. Zwei vollständige Durchläufe bestätigten das Ergebnis. Der echte ButtonRepairCommand reparierte ein Wohnhaus von 99 auf 100 HP, der Bestand sank von 55 auf 54 Holz. Der erneute Serienaufruf auf das gesunde Haus erzeugte keinen Auftrag. Nullkosten und Kombinationen mit Gold, Eisen oder Pech wurden über den Preisfilter abgewiesen.
- Nach regulärer Mausvorschau ermittelte das Spiel die Größe 4 für Wohnhäuser. Der erste Test ohne Vorschau hatte die Größe 0 und brach ab. Mit dem korrigierten Test entstanden zwei Häuser bei 667/456 und 671/456. Bestand 61 → 49 Holz. Der Flächenabriss entfernte beide und brachte 6 Holz zurück. Der Steinbruch war von der Mehrfachauswahl ausgeschlossen. Die Bau- und Abrissprüfung ruft die Gestenlogik direkt auf. Eine physische Ziehgeste oder ein Bildvergleich ist damit nicht abgedeckt.
- Die geladenen Felddaten ergaben für Weizen 81 Bewuchs und 58 Grün, für Apfel 100 und 73. Auf derselben Fläche gab es keine geeigneten Stein-, Eisen- oder Pechfelder. Die Prüfung am Kartenrand lehnte die unvollständige Fläche ab. Kein Gegner am Abrissort. Der positive Gegnerfall bleibt manuell.
- Ein neu gesetzter Markt zeigte 20 Direktwahltasten. Die erste Taste öffnete Fleisch in Untermenü 57. Zwei Testgruppen mit Lord und zwei Speerträgern erzeugten Symbole im laufenden HUD. Gruppenbildung und Anzeige wurden mit eingespeisten Daten geprüft.
- Der Standardlauf prüfte 2400 Bilder, Radarprojektion und Rückrechnung, Chatfokus, KI-Profile, Statistikseiten, Bauplan, Pause und Speichern. Die Referenz mit Loader und Testmod lud die Kopie ohne VanillaQoL ab Tick 214791 und lief weitere 2400 Bilder. SHA-256 der temporären Kopie war `DFD7C15632AB82518016AE6476B67FE66C91B6E9E2352505AA7C6D8032BE8435`.

## Leistung

`Run.ps1 -Battle dustyFPS2 -Volley`, jeweils 800 Spielschritte ab 2385060, 1280 × 720, Zoom 0,5, Geschwindigkeit 40. Die Messung verwendet Time.unscaledDeltaTime. Die Spielzeit, die Anzahl verarbeiteter Bilder und die hohen Perzentile können unabhängig voneinander schwanken. Die Referenz enthält BepInEx und die Messsonde.

| Variante | Bilder | Median ms | P95 ms | P99 ms | Speicherbereinigungen |
| --- | ---: | ---: | ---: | ---: | ---: |
| -Reference | 7422 | 2,399 | 5,218 | 6,501 | 23 |
| -Reference, Wiederholung | 7484 | 2,347 | 5,317 | 6,263 | 23 |
| 0.4.0 Standard | 6926 | 2,418 | 4,497 | 8,931 | 22 |
| 0.4.0 Standard, Wiederholung | 7132 | 2,365 | 4,309 | 6,915 | 22 |
| 0.4.0 -NoTrails | 7202 | 2,346 | 3,992 | 8,289 | 23 |

Die Läufe erreichten 1326 Einheitenobjekte, 672 Geschossobjekte und bis zu 503 gleichzeitig sichtbare Geschosse. Standard erreichte 2440 Nachbilder und bis zu 309 Balkenkandidaten. Im ersten Standardlauf auf dem finalen Stand beanspruchte die Aktualisierung der Gesundheitsanzeige im Median 0,354 ms und maximal 0,688 ms. Bei 79 von 216 Aufrufen blieb das vorherige Mesh erhalten. Bei gleicher Zahl von Spielschritten entstanden in den Standardläufen rund 4 bis 7 % weniger Bilder als in den Referenzläufen. P99 war höher, auch bei deaktivierten Zusatzspuren. Daraus lässt sich keine einzelne Ursache ableiten. Bildzeitspitzen und abweichende Last bei anderen Auflösungen bleiben möglich.

## Multiplayer

Die statische Prüfung des Pakets kontrolliert die erlaubten direkten Engine-Aufrufe, vier Rücksprünge im Multiplayer, Host- und Zuschauerbedingungen sowie Schreibzugriffe. Serien verwenden die normalen Vanilla-Befehle. Vor der Übergabe prüft der Mod Spieler und lokale Warteschlange sowie bei bestehenden Gebäuden die Identität erneut. Keine zusätzlichen Paketformate. Das beweist weder ausreichende Warteschlangenreserven auf dem anderen PC noch Desync-Freiheit. Der [gemischte Multiplayer-Test](Spieltests.md) bleibt beim Nutzer.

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
