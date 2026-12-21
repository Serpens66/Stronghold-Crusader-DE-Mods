# Vanilla QoL 0.1.0 – Einzelspieler und Multiplayer-Prüfung

Getestet am 20.12.2026 unter Windows x64 mit SHCDE V2.8.2 und BepInEx 5.4.23.5. Grundlage war der lokale Arbeitsstand auf develop, HEAD 4053a2a6741aee16ddf2b4d04f9593e62c3c2d0d. Der neue Mod und die Tests sind uncommittet. Maßgeblich ist das getestete Paket.

| Datei | SHA-256 |
| --- | --- |
| VanillaQoL.zip | 7D2A2A90631B1B3369852DA93549D10A7D734EE231638D02BD5BDFE5F4056D2E |
| Assembly-CSharp.dll | BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789 |
| CrusaderDE.dll | FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2 |
| test_dustynoattack2.sav | 0DBCE9B0BDCA8759839592E27CF53B65DD116C014320457F4E68E6E22F88406A |

## Ausgeführte Spieltests

Der [Testmod](../Testmods/VanillaQoLTest/Probe.cs) lief auf einem eigenen Win32-Desktop mit eigener Spiel-EXE, verknüpften Spieldaten und dem entpackten Paket. Die Referenz enthielt denselben Loader und die Messkomponente, aber keine VanillaQoL-DLL. Es gab keine globalen Eingaben. Das installierte Modpack war nicht beteiligt. Die Prüfsummen der Einstellungen und des Ausgangsspielstands waren nach den Tests unverändert.

- Im ersten Durchlauf fehlte die XAML-Ressource für die goldenen Wappen. Der Test erkannte den Fehler im BepInEx-Log trotz laufender Simulation. Nach Einbettung des Bilds prüfte der Test alle vier Bildquellen und Ausschnitte im Hauptmenü. Die tatsächliche Darstellung im Mehrspielerfenster bleibt visuell zu prüfen.
- Der Test erkannte 30 per Harmony unter der Hauptkennung gepatchte Methoden im Mod-Lauf und null in der Referenz. Weitere Hook-Besitzer werden dabei nicht gezählt. Marktinitialisierung, Radar-Wiederverwendung, Ballisten-Versatz, Pause und Fortsetzen, Tempo 40 → 45 → 40 und 90 → 95 waren erfolgreich. Der separate Lauf mit SuppressMessages prüfte den Sprachfilter für KI und Truppen. Keine akustische Abnahme.
- Laden des vorhandenen Spielstands, Fortschritt ab Tick 214617, Speichern über die Autosave-Dateiroutine und den Spielschreiber in einem isolierten Verzeichnis, anschließend erneutes Laden ohne VanillaQoL ab Tick 215466 und weitere 2.400 Bilder erfolgreich. Der Test ruft den Schreiber direkt auf. Nicht geprüft sind Timer, gespeicherte Kameraposition, Austausch mit einem vollständig loaderfreien PC und Multiplayer-Spielstände.
- Die abgeschlossenen Läufe mit dem finalen Paket bestanden die Logprüfung. 54 Offlineprüfungen erfolgreich, 15 lokale AIV-Dateien eingelesen. Der Build prüft zusätzlich Plugin-Abhängigkeiten und das Loader-Manifest.

## Bildzeiten

1280 × 720, identischer Spielstand und Kamera aus dem Save, Tempo 40, 80 Ticks Aufwärmzeit, VSync aus, kein FPS-Limit während der Messung. Unity unscaledDeltaTime in Millisekunden. Kleinere Werte sind besser.

| Variante | Bilder | Median | 95. Perzentil | 99. Perzentil | GC Gen 0 | Simulationsschritte |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Referenz | 24.000 | 0,7297 | 1,4757 | 2,7414 | 25 | 806 |
| VanillaQoL | 24.000 | 0,7345 | 1,1142 | 1,8877 | 22 | 762 |

Der Median unterscheidet sich um 0,0048 ms. Bei fester Bildzahl liefen die Messungen unterschiedlich lange. Die Schrittzahlen messen daher keine Abweichung zwischen zwei synchronen Simulationen. Ein Laufpaar in ruhiger Szene erlaubt keine Aussage über große Belagerungen, viele gleichzeitig sichtbare Geschosse, andere Auflösungen oder Netzwerklast.

## Prüfung auf Desync-Risiken

Die [separate Prüfung](../Testmods/VanillaQoLTest/CheckMultiplayer.ps1) liest die DLL aus dem ZIP und gleicht die drei direkten GameAction-Aufrufe mit dem Enum des installierten Spiels ab. Sie kontrolliert vier Rücksprünge bei aktivem Multiplayer, direkte Feldschreibzugriffe auf die Spielassembly, native Importe und ausgewählte Netzwerkaufrufe. Alle Prüfungen bestanden.

- Die Radaraktion bewegt die Kamera. Automatischer Verkauf und Lieferungen verwenden Autotrade_SetSell und Ally_SendGoods. Die Lieferung verwendet dieselbe Argumentreihenfolge wie HUD_AlliesPanel.ButtonClicked. Die Regel läuft lokal und reicht bei Fälligkeit höchstens einen Auftrag je beobachtetem Spielzeitwert ein. Der Effekt auf Warenbestände muss auf beiden PCs übereinstimmen.
- Die Geschwindigkeitsänderung lässt im Multiplayer den Spielhandler übernehmen. Nur eine vom Mod gesetzte Sondergeschwindigkeit darf vor dem Eintritt zurückgesetzt werden. Autosave verlässt die Aktualisierung im Multiplayer. Die direkten Spiel-Feldänderungen betreffen Radarkoordinaten, die Dateikopfgröße klassischer Karten und die Extreme-Markierung eigener Trail-Neustarts. Letztere sind im Wechsel zwischen Spielmodi gezielt zu prüfen.
- Im geprüften Code fand sich kein eigener Netzwerkkanal oder direkter Schreibzugriff auf die laufende Weltsimulation. Die Prüfung deckt indirekte Folgewirkungen von Spielmethoden, Reflexion und Laufzeitpatches nur begrenzt ab. Sie beweist weder kompatible Lobbys noch Desync-Freiheit. Besonders wichtig sind längere Partien mit automatischen Lieferungen, Wechsel der Bündnisse, Markt, Laden und Rollenwechsel gemäß [Testliste](Spieltests.md).

## Wiederholen

In PowerShell 7 ab dem Workspace mit gestartetem Steam und geschlossenem Spiel ausführen. Jeden Run-Aufruf in einem frischen Prozess starten. Die Testkomponente gehört nicht ins Auslieferungsarchiv.

```powershell
dotnet build Testmods/VanillaQoLTest
pwsh -File Testmods/VanillaQoLTest/CheckMultiplayer.ps1
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Reference -Long
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Long
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Reference -RoundTrip
pwsh -File Testmods/VanillaQoLTest/Run.ps1 -Mute
```

Der [Funktionsstand](Funktionsstand.md) erfasst weitere offene und teilweise umgesetzte Funktionen. Die hier aufgeführten Tests decken nicht jede Bedienhandlung und jeden Spielmodus ab.
