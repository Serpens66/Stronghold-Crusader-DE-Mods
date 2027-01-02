# Ingame-Tests per Code automatisieren

## Maus und Tastatur bei Tests

Der Nutzer arbeitet häufig während der Tests am PC weiter. Deshalb nach Möglichkeit direkt im Spiel automatisieren, etwa über APIShared oder Noesis, ohne den Windows-Mauszeiger zu bewegen oder Tastendrücke an Windows zu senden.

Für Start, Eingaben und Beobachtung ohne Hervorholen des Spiels gelten zusätzlich die [Hintergrundtest-Regeln](AGENTS/shell-windows.md#spieltests-im-hintergrund-ohne-störung-des-nutzers). Dort stehen der lokal geprüfte Win32-Desktop-Startweg und seine Grenzen; ein versteckter Steam-Start allein genügt nicht.

Die Hintergrundrunner schalten vor dem Spielstart das Kartenrand-Scrollen ab. So kann die Kamera im Hintergrund nicht durch eine am Fensterrand gelesene Mausposition aus der Testszene wandern. Nach Ende des Spielprozesses stellen die Runner die ursprüngliche `settings.cfg` bytegenau wieder her, auch wenn der Lauf fehlschlägt. Bei Paartests gilt das für den im Hintergrund gestarteten Host.

- Globale Maus- oder Tastatureingaben erst nach vorheriger Nachfrage und ausdrücklicher Freigabe auslösen. Das gilt auch, wenn ein Skript oder ein Automationswerkzeug die Eingaben für den Agenten ausführt. Ein Testauftrag allein ist keine Freigabe.
- Ist die Übernahme nötig, vor Testbeginn fragen, wann der Nutzer die Kontrolle kurz abgeben kann und ob die Freigabe für den gesamten konkreten Testauftrag gelten soll oder ob vor jeder einzelnen Übernahme erneut gefragt werden soll.
- Erst zum vereinbarten Zeitpunkt und im freigegebenen Umfang übernehmen. Bei Einzelfreigabe vor jeder Übernahme auf ein ausdrückliches Ja warten. Sobald die Eingaben erledigt sind oder der Nutzer die Kontrolle zurückverlangt, die Steuerung beenden. Ohne Freigabe nur Schritte ohne globale Eingaben ausführen.

## Karten und Trails vor einem Spieltest prüfen

Nach einem vollständigen lokalen APIShared-Build prüft [Test-Integration.ps1](Shared.Tests/TrailSettings/Test-Integration.ps1) ohne Spielstart Karten, Trails, Einstellungen, Koop, Lord-Daten, Workshop-Vorbereitung und die XAML-Zuordnungen des Modpacks. Den Spielordner über `-GameDir` oder `SHCDE_GAME_DIR` angeben. Im APIShared-Repository liegen die eigenständigen Tests unter `tests/Trails/Test-Integration.ps1` und die Beispiele unter `examples/Trails`. Das frühere eigenständige ExtendedData-Plugin darf beim Spieltest nicht geladen sein.

### Speicherregeln im Spiel prüfen

Ab APIShared 0.100.0 prüft `SP-map99-keep` den unveränderten Archiveintrag mit Wert 37. `SP-map99-replace` übernimmt 23 anstelle von 37 und prüft beim erneuten Speichern derselben Sitzung, dass die Karte bei 23 bleibt. `SP-rules` kontrolliert gesperrte Tabellen und die Wiederherstellung des Autorenwerts. `SP-trail99-player` und `SP-trail99-standard` starten die Mission im Trail Maker und prüfen den Wert nach der Rückkehr. Beim Standard-Test setzt der Autor das gesperrte Feld zusätzlich auf persönliche Einstellungen zurück. Der angezeigte Standardwert 1 muss erhalten bleiben, obwohl der persönliche Wert 11 beträgt. Nach dem Test muss der Wechsel auf Autor wieder 37 anzeigen. Für diese drei Trail-Tests eine Kopie ohne künstlich fehlende Mods verwenden.

Die Szenarien unter `Testmods/<Fachsuite>/scenarios` benötigen beschreibbare Testkopien. Die Namen `UiMap99*.map` müssen vor dem Einrichten frei sein. Für den Test mit fehlenden Mods enthält `UiMap99Seed.map` unter `mods` die zusätzlichen Einträge `UiMissingA_Serp` (Override `Count=73`, Host-Einstellung `Level`) und `UiMissingB_Serp` (Override `Active=true`). Der feste Wert für `ImprovedHunters_Serp.ChickenMeat` ist 37. Für die Trail-Szenarien die zwei fehlenden Einträge in der kopierten `.modtrail.json` ergänzen und `SHCDE_TRAIL_ACCEPTANCE_FIXTURE` auf die zugehörige `Trail_Mission_1.trail` setzen.

- `SP-map99-keep` vor `-remove` und `-play-kept` ausführen. `-cancel` prüft den Abbruch. `-new` und `-off` erzeugen die Karten für `-play-fixed` und `-play-plain`. `-play-warn` lädt die Ausgangskarte.
- `SP-trail99-help` zeigt beide Tooltips und behält die Einträge. `-remove` entfernt einen Eintrag, `-cancel` prüft die Originalbytes der Kopie. `-play` startet eine reimportierte Mission.
- Die Screenshots der Dialoge auf Lesbarkeit prüfen. Ein gesetztes Sichtbarkeitsflag allein reicht bei überlagerten Fenstern nicht aus. Nach dem Test nur die selbst angelegten Kopien entfernen.

## Neue modbezogene Spieltests

Beginne mit dem [Leitfaden für Spieltests](AGENTS/ingame-tests.md). Suche über
Tests.ps1 nach Prüfziel und Fachsuite. Ergänze passende Szenarien lokal bei
ihrem Fachbereich. Eine eigene Plugin-Laufzeit ist nur bei besonderen
Startbedingungen nötig. Verwende dann die öffentliche APIShared-Test-API.
Testcode bleibt außerhalb der Hauptmods. Interne Zustände bei Bedarf per
Reflection lesen. Für gemeinsame Installationen die Warteschlange benutzen.

Nur wenn ein Test nachweislich nicht außerhalb des Mods möglich ist, darf er
temporär als `*.DevDiag.cs` im Mod liegen, eingebunden nur über
`build.bat /devdiag`. Ihn samt Einstiegspunkt im selben Auftrag wieder entfernen.

Bevor du für eine Frage eigenes Logging oder eigene Zustandsausgaben schreibst,
prüfe, ob [Live-Zustand ohne Spezialcode abfragen](#live-zustand-ohne-spezialcode-abfragen)
reicht. Der Reader `GameMemReader` liest Einheiten, Gebäude, Spieler, Kacheln
und beliebige Extender-Structs aus dem laufenden Spiel.

- Der Reader braucht keinen installierten Mod und kann neben jedem laufenden
  Test mitlesen, auch neben einem Lauf von `Invoke-InGameTest.ps1`.
- `Testmods\GameStateProbe` muss zusätzlich installiert sein. Er liefert
  tickgenaue Werte und den Zustand von C#-Objekten, auch aus anderen Mods.
  Ein Weg, ihn über `Invoke-InGameTest.ps1` mitzuinstallieren, wurde noch nicht
  erprobt.

Eigene Prüfschritte im Testmod bleiben nötig, wenn der Test PASS oder FAIL
selbst entscheiden oder Spielzustand verändern muss.

Der Einstiegspunkt liest die Anforderung aus
`BepInEx/config/SerpAutomation/<ModGuid>.run` (Lauf-GUID im N-Format und
Szenarioname, je eine Zeile). Er löscht sie nur, wenn der Szenarioname ihm
gehört; fremde Anforderungen lässt er unangetastet. Auf dem validierten
Unity-Thread nach der APIShared-Initialisierung startet er den Lauf. Ohne
Anforderung bleibt der Modstart regulär. Bei einem Testmod ist `<ModGuid>` die
GUID des Testmods; die getesteten Mods müssen im passenden Stand installiert
sein, für genaue Kombinationen über `-PluginLayout`.

```csharp
using System;
using APIShared;
using APIShared.Automation;

var api = ApiShared.ForMod(PluginGuid);
api.Automation.Start(runId, new[] {
    new AutomationStep("save", TimeSpan.FromSeconds(120), run => run.LoadSave("fixture.sav")),
    new AutomationStep("mod-check", TimeSpan.FromSeconds(20), CheckMod, missionBound: true)
}, log, quitWhenDone: true);

// CheckMod ist der Iterator des getesteten Mods. Dort zuerst
// run.WaitForPlayState(run.CurrentMission) abwarten und danach die Wirkung prüfen.
```

Für ein lokales Gefecht `StartSkirmish` verwenden und das Briefing separat
per `ClickNoesis` schließen, wenn der Klick mitgeprüft werden soll. Einheiten
und Mauern über die vorhandenen Extender-Aufrufe in `InSimulation` erzeugen.
`TrySpawnBuilding` liefert die bestätigte Spiel-ID und Global-ID eines einzelnen
Gebäudes. Die Spritevariante muss zum gewählten Mapper passen. Kachelkoordinaten
mit dem Extender-Aufruf `IsTileInsideMapBounds` prüfen, weil die spielbare
Karte als Raute in einem größeren Raster liegt.

Das [Laufwerkzeug](Shared/Tools/Automation/Invoke-InGameTest.ps1) erhält
`-GameDir`, `-ModGuid`, `-ModPackage`, `-Scenario` und `-OutputDirectory`.
Für einen vorbereiteten APIShared-Teststand zusätzlich `-ApiPluginPackage`
und `-ApiPatcherPackage` gemeinsam übergeben. Das Werkzeug sichert die
Laufprotokolle und stellt die ersetzten Dateien und gesicherten Einstellungen
wieder her. Bei einem Testmod `-ModGuid` und `-ModPackage` des Testmods übergeben.
Wurde ausnahmsweise ein `*.DevDiag.cs` im Hauptmod genutzt, ihn nach Abschluss
samt Einstiegspunkt entfernen und den normalen Mod-Build prüfen. Für Abnahmen mit genau vorgegebenen Modkombinationen nimmt `-PluginLayout`
einen externen Plugin-Ordner mit Script Extender und den Begleitmods entgegen.
Der Runner sichert und ersetzt die einzelnen Plugin-Pakete. Nach dem Lauf
prüft er das gesamte Plugin-Inventar gegen den ursprünglichen Stand. `-ModPackage` und das APIShared-Paar werden
darüber bereitgestellt. Ein optionaler `-SaveFixture` wird vor dem Start als
`BepInEx/SerpAutomationRollback/fixture.sav` kopiert. Tests dürfen unter den
normalen Spielständen ausschließlich `SerpAcceptance-<RunId in N-Format>.sav`
schreiben. Der Runner prüft die ursprünglichen Saves per Dateihash, archiviert
den Test-Save und entfernt diese eine Datei. Bei unerwarteten Änderungen bleiben
Saves und die Wiederherstellungskopie zur Prüfung erhalten.

Die folgenden Abschnitte beschreiben vorhandene spezialisierte Testmods und ihre
bisherigen Nachweise.

Stand: 20.10.2026. Untersucht wurden die installierten Spielassemblies, der lokale Script Extender sowie die Arbeitsquellen von BugfixesAndQoL und CastlePlanner.

## Testwelt festlegen statt Zufall wegerklären

Verbindlich für jeden Spieltest. Alles, was das geprüfte Ergebnis beeinflussen kann, legt das Szenario selbst fest und
prüft es vor dem ersten Prüfschritt. Nichts davon wird aus dem Zufall der Partie oder aus der aktuellen Installation
des Nutzers übernommen:

- **Karte und Lage:** Karte, Teams und Startpositionen (`Lobby.StartPositions` nach `Lobby.AddAI`), sobald Abstände,
  Erreichbarkeit, Gelände oder Nachbarburgen eine Rolle spielen. Die Plätze loggen (`LOBBY_KEEP`).
- **Spieleinstellungen:** Friedenszeit, Geschwindigkeit, Startbedingungen (Ressourcen, fertige KI-Burg) und
  RandomEvents ausdrücklich setzen.
- **Modsettings:** zuerst `ModSettingsDefaults`, danach nur die für den Test nötigen Abweichungen per
  `SetModSetting`. Andere Mods mit Einfluss auf die Testwelt (etwa Burg-Spawn, Ereignisse) ausdrücklich abschalten.
- **KI:** konkreten Lord sowie AIV und AIC festlegen, wenn KI-Verhalten, KI-Burg, KI-Gebäude oder KI-Einheiten den
  Test berühren.
- **Testobjekte:** Positionen von einem festen Bezug aus wählen (Burgtür, selbst gesetztes Gebäude) und jede
  Vorbedingung vor dem Schritt prüfen: freier Bauplatz, Kosten, Erreichbarkeit über dieselbe Pfadkomponente,
  passende Einheiten. Reicht ein fester Platz nicht, sucht der Helfer einen geeigneten Platz und loggt ihn.

Scheitert ein Lauf, weil eine dieser Bedingungen zufällig anders war, ist das ein Fehler des Tests und kein
„flackernder“ Lauf. Zuerst den Testaufbau so ändern, dass die Bedingung festgelegt oder vor dem Schritt geprüft wird,
dann neu laufen lassen. Wiederholen bis zum Erfolg ist kein Nachweis und keine Erklärung. Ausnahme: Ein Test, der
gerade verschiedene Lagen abdecken soll, variiert sie ausdrücklich und loggt sie.

Bei regulären Bauaufträgen die gesamte native Parzelle vorab prüfen. Klickkachel und Gebäudeanker getrennt
protokollieren und das lebende Gebäude am Anker mit Gebäude-ID und globaler ID bestätigen.
[Apfelhof als geprüftes Beispiel](_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/FARM_BUILD_PREVIEW.md#apple-farm-click-and-building-anchor)

Bei natürlicher KI-Rekrutierung den nativen Rekrutierer-Link auflösen und prüfen, ob er auf ein lebendes Gebäude
des betreffenden KI-Spielers zeigt. Ein gleich aussehender Posten oder ein Eintrag im Burgplan reicht dafür nicht.
[Vertrag für den Söldnerposten](_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/OUTPOSTS.md#regular-mercenary-post-and-arabian-recruitment)

### Tordurchgang bei Jagdtests

Die Startkachel beim ersten Jagdauftrag und die Identität der Beute festhalten. Einen Tordurchgang über Eintritt von der Startseite und Austritt auf der Gegenseite belegen. Eine Position hinter dem Tor und Fleischaufnahme können auch durch einen Umweg zustande kommen. Im Vergleich vom 9. Dezember 2026 nahm der Jäger bei ausgeschalteter Torsperre einen solchen Umweg. Bei aktiver Sperre blieben unerreichbare lebende Beute und Kadaver in den Prüfungen je 300 Ticks lang ohne Jagdauftrag.

### Zugbrückenquerung bei regulärer Friedenszeit

Für eine Wegprobe nach Toreroberung zuerst die aktive reguläre Friedenszeit und die native Eroberung prüfen. Falls der Speerträger während der Wegprobe geschützt werden muss, `Entwürfe/HumanUnitInvulnerability` erst nach der Eroberung gezielt für seine Einheiten-ID und Global-ID aktivieren. Für beide Richtungen Deckkontakt mit derselben Brücke und tatsächliche Ankunft derselben Einheit erfassen. Nach dem Unity-Startup-Cleanup kann der Unity-Nullvergleich den verwalteten Plugin-Verweis als leer behandeln. Für den geprüften Aufruf von `BeginActorProtection` auf den langlebigen verwalteten Zustand `ReferenceEquals(instance, null)` verwenden und die wirksame Sitzung und Einheitenidentität kontrollieren.

Einzelspielerlauf 035 vom 9. Dezember 2026 auf `3-No Rush` (`4spielerkarte.map`), 60 Minuten Frieden, Run-ID `3d8509552fd2494c8a8e6f3b34abf741`: Eroberung bei Tick 229, Deckkontakte bei Tick 300 und 352, Ankunft bei `(378,285)` und `(407,280)` in Tick 336 und 700. Der Nachweis gilt für die geschützte Wegprobe in diesem Gefecht. [Wiederherstellungsnachweis](.work/a/drawbridge-peace-host/004/restore.json)

### Passiver Testgegner DoNothing

In Gefechten mit einem KI-Gegner **DoNothing** wählen, wenn das Szenario kein KI-Verhalten prüft. Der Lord ist auf minimale Aktivität ausgelegt und hat keine AIC-Starttruppen. Seine einzige Burgvorlage enthält neben dem Keep fünf zusätzliche Vorratslager, einen Kornspeicher und eine Hütte. Das Spiel erzeugt das erste Vorratslager beim Start am Keep.

Die beiden [Dateien für DoNothing](Testmods/CustomLords/DoNothing/) gehören in `CustomLords\DoNothing` im lokalen SHCDE-Spielprofil unter `%USERPROFILE%\AppData\LocalLow\Firefly Studios\Stronghold Crusader Definitive Edition`. In MultiplayerAcceptance den Schritt `Lobby.AddCustomAi` mit `"args": ["DoNothing"]` verwenden. Wenn der Test auf den Bauplan angewiesen ist, AIC, AIV und einen freien, ebenen Startplatz festlegen. Die Lager nach der Anlaufphase prüfen, da jede Erweiterung an ein bereits aktives Lager anschließen muss. Für einen Start mit vorgebauter Burg wurde der Aufbau mit dem Lager-Startfix von BugfixesAndQoL geprüft. Falls der Gebäudebestand Teil des Tests ist, den automatischen Hüttenbau von Improved Hunters vor der Partie abschalten.

## Bestätigte Fehlerquellen in Spieltests

Hier stehen Testfehler, deren Ursache im Spiel belegt ist. Vor der Suche im Mod prüfen, ob einer davon zutrifft. Neue
Einträge erst nach Beleg ergänzen: Erkennungsmerkmal, Ursache, Abhilfe, Stand des Fixes.

- **Künstliche Auswahl lässt Vanillas Auswahlrechteck offen (30.12.2026).** `GamePlayerManagerAPI.SetSelectedChimps`
  gibt Drücken, Ziehen und Loslassen nur an die Engine. Trifft das Drücken eine Einheit, meldet Vanilla
  `completeSelectionBox`, und `GameData` öffnet das Rechteck (`MainControls.CurrentAction` 8, `TroopSelector.selection_on`).
  Nur Unitys Maus-Loslassen schließt es, und das kommt im Test nie.
  - Merkmal: Die Auswahl enthält zuerst nur eine Einheit (`PATHFINDING_REGRESSION_SELECTION_RETRY`), danach bleibt der
    Truppenzeiger über jedem Ziel bei `(107, 0)`, und Befehle oder Formationen werden nicht bestätigt. Der Fehler tritt nur in
    manchen Läufen auf und bleibt dann für alle folgenden Schritte.
  - Abhilfe: nach der Auswahl `CurrentAction == 8` prüfen und das Rechteck mit `TroopSelector.instance.endSelection()` und
    `CurrentAction = 0` beenden, solange keine Taste gedrückt ist (`CloseSyntheticBox` in PathfindingAcceptance).
  - Beleg: mit den Mods von develop und mit denen von `wip/act-as-owner` aufgetreten, also kein Fehler von Pathfinding. Mit dem
    Fix entstand das Rechteck in zwei Läufen noch fünfmal, wurde geschlossen, und beide Läufe bestanden.
- **Einheit in der Bildschirmecke gilt als Einheit unter dem Zeiger (30.12.2026).** Auf dem versteckten Desktop steht Unitys Maus bei
  `(0, 0)`, also unten links. Läuft dort eine Einheit vorbei, meldet Vanilla sie als Einheit unter dem Zeiger, obwohl der
  Test seinen Zeiger auf eine andere Kachel gesetzt hat.
  - Merkmal: Ein Schritt mit künstlichem Kachelzeiger scheitert mit „the native cursor did not reach …“, und
    `GetHoveredUnitId()` nennt eine Einheit weit weg vom Ziel.
  - Abhilfe: Bei einem Kachelzeiger ohne Zieleinheit eine leere Einheitenliste übergeben (`UnderCursorForPass` in
    `InputSteps.cs`). Eigene Zeigerhilfen brauchen dasselbe.
- **Truppenpanel zeigt alte Zahlen (30.12.2026).** Vanilla füllt die Zähler des Truppenpanels nur, solange Truppen
  ausgewählt sind. Nach dem Abwählen oder Auflösen stehen noch die Werte der letzten Auswahl darin. Vor einer
  Prüfung eine Einheit auswählen und die Auswahl abwarten; sonst besteht oder scheitert der Schritt an alten Werten.
- **Ein bestandener Vergleichslauf entlastet keinen Stand.** Bei der Formationssuche bestand develop zunächst achtmal, unser
  Stand siebenmal von acht. Das sah nach einem Fehler in unserem Stand aus und war keiner: Eine kurze Wiederholung derselben
  Geste (`SP-pathfinding-formation-repeat`) zeigte ihn auch mit develop. Bei seltenen Fehlern den betroffenen Schritt oft
  wiederholen und im Fehlerfall den Zustand protokollieren, statt lange Gesamtläufe zu zählen.

Stand der Fixes: Die ersten drei sind seit dem 30.12.2026 in develop behoben. Schlägt ein Szenario mit künstlicher Auswahl
dort weiterhin fehl, ist das ein neuer Befund. Ältere Testmodule müssen dafür neu gebaut werden.

Ungeklärt ist ein einzelner Fehlschlag von `m2-o1-once-moat-mixed` in `SP-pathfinding-queue-formation` (30.12.2026, kein
Patrouillenschritt). Er trat seither nicht wieder auf und ist keinem der Punkte oben zugeordnet.

## Was bereits möglich ist

| Aufgabe | Aufrufweg | Nachweis / Grenze |
| --- | --- | --- |
| Einzelspieler-Save laden | Vorhandener Testmod `AutoLoadSave`, konfigurierbar über `SavePath` | Am 19.10.2026 mit `test_dustynoattack.sav` im Spiel erfolgreich geprüft, einschließlich erstem Simulationstick. |
| Spielpause im Einzelspieler setzen/lösen | `EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, state, state)` | Öffentliche Spielmethode; Vanilla-Pausetaste und BugfixesAndQoL verwenden diesen Weg. |
| Multiplayer pausieren/entpausieren | Bestehende Paketwege in `MultiplayerGameSpeedRuntime` | Implementierung vorhanden, aber die Request-Methoden sind privat; ein unabhängiger Testmod braucht noch einen expliziten Zugriff über eine kleine öffentliche Brücke. |
| Spielzustand im laufenden Spiel abfragen (Einheiten, Gebäude, Spieler, Kacheln, C#-Objekte) | `Shared\Tools\GameMemReader`; tickgenau und für C#-Objekte zusammen mit `Testmods\GameStateProbe` | Am 14.11.2026 im Spiel geprüft. Siehe [Live-Zustand ohne Spezialcode abfragen](#live-zustand-ohne-spezialcode-abfragen). Rein lesend; nur `quit` verändert etwas. |
| Kamera hinein-/herauszoomen | `PerfectPixelWithZoom.instance.adjustZoom(...)` | Öffentliche Spielmethode; positive Schritte zoomen hinein, negative heraus. |
| Kameraskalierung unmittelbar setzen | `PerfectPixelWithZoom.instance.SetZoomImmediate(scale)` | Öffentlich, aber mit Grenzen und internem Zoomzustand zu beachten; siehe unten. |
| Geskriptete Ereignisse im Messlauf (DEVDIAG-PerfProbe) | `Automation.Actions`, Einträge durch `\|` getrennt, Sekunden nach Beginn der Laufphase: `20:Attack:6:2:force` (KI 6 greift Spieler 2 an, über `0xD7580`), `15:IgnitePitch` (alle ruhenden Pechgräben zünden), `10:Spawn:3:600:CHIMP_TYPE_SPEARMAN` (600 Einheiten eines `eChimps`-Typs an der Keep-Tür von Spieler 3) | `Testmods/PerfProbe/src/PerfProbeAutomationActions.DevDiag.cs`; Angriff und Zündung am 29.10.2026 im Stress-Save geprüft, `Spawn` neu und noch ungeprüft. Ergebnisse stehen als `AUTOMATION action ...` im Log. |

Für diese Aktionen ist keine Mausautomation erforderlich. Dieses Dokument fügt keine neue Runtime-Funktion hinzu. Insbesondere bleibt AutoLoadSave beim einmaligen Laden des konfigurierten Saves.

### Karten im Hintergrundeditor erzeugen und wiederladen

Die [Testserie `SP-worker-production-editor`](Testmods/EconomyAcceptance/scenarios/SP-worker-production-editor.json)
erzeugt mit `Editor.Start` eine Karte ohne globale Eingaben. Der
[Speicher- und Ladepfad](Testmods/EconomyAcceptance/src/WorkerProductionSteps.cs)
wartet auf `Director.SafeToSave()`, speichert unter einem neuen `.map`-Namen
per `EngineInterface.SaveSaveGame` im Kartenmodus und lädt die Datei aus
dem Hauptmenü erneut in die Editor-Szene. Beim Öffnen einer vorhandenen
Karte zuerst den editierbaren Header prüfen, dessen Missionstext übernehmen,
die Editor-Szene initialisieren und dann `loadMapIntoEditor` aufrufen.
Anschließend auf eine neue Editor-Missionssitzung warten. Der archivierte
Lauf `api0793-164152-editor` belegte Speichern und Wiederladen mit
`PRODUCTION_SAVED` und `PRODUCTION_RESTORED`.

Der [Crenel-Editorlauf](Testmods/CrenelSiegeAcceptance/TESTING.md) zeigt
zusätzlich das Laden einer bestehenden, hashgeprüften Vorlage und das
Setzen von Mauern über Editor-Mapper. Für neue Kartengeometrie nach dem
Wiederladen die tatsächlich veränderten Kacheln und die relevante
Spielmechanik prüfen. Der [MapParser](Helpers/MapParser/README.md) kann die
gespeicherten Kacheln offline gegenlesen. Laufzeit-Wegregionen und
Wegkanten werden nach dem Kartenstart geprüft.

## Live-Zustand ohne Spezialcode abfragen

Für Diagnose und Spieltests muss Zustand nicht mehr per eigenem Logging ausgegeben werden. Befehle, Messwerte und Grenzen: [RUNTIME_STATE_ACCESS.md](_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/RUNTIME_STATE_ACCESS.md).

- `Shared\Tools\GameMemReader` (bauen mit `dotnet build -c Release`) liest den laufenden Prozess rein lesend, ohne installierten Mod: `status`, `units`, `unit <id>`, `buildings`, `players`, `grid`, `struct`, `raw`. Darf auch während fremder Spieltests laufen. Aggregatzähler sind von außen mitten im Tick nicht konsistent.
- `Testmods\GameStateProbe` (nur Entwicklung, nie in Releases) beantwortet auf `127.0.0.1:47811` tick-konsistente Speicherabfragen und Reflection-Abfragen auf verwalteten Zustand. Client: `GameMemReader eval "Typ::Member.GetX()"`, `--source probe --context tick`, `--samples n --every k`. Mit `probe '{"cmd":"quit"}'` endet das Spiel regulär. Installation und Plugin-Wechsel nur in einem mit anderen Chats abgestimmten Zeitfenster; danach das Plugin-Inventar wiederherstellen.

## Voraussetzungen und Ausführungskontext

- Die folgenden Beispiele gehören **in den Spielprozess**, etwa in einen BepInEx-Testmod, nicht direkt in ein externes PowerShell-Skript.
- Missionsstart/-ende über `APIShared.IMissionLifecycleCapability` beobachten. `OnStart` bestätigt die vollständige verwaltete Initialisierung; zusätzlich auf `GameData.Instance.lastGameState`, erforderliche Kamera-/HUD-Objekte und für Simulationstests auf tatsächlichen Simulationsfortschritt warten. Ein Replay einer bereits laufenden Sitzung ist kein neuer Teststart.
- Native Extender-APIs erst nach deren erfolgreicher Initialisierung verwenden. Keine Singletons während `Awake` ungeschützt auslesen; `MainViewModel.viewModelLoaded` zuerst prüfen.
- Kamera, Unity und Noesis nur auf dem Unity-Main-Thread bedienen. Aus einem Simulationstick nur Ergebnisse/Zustandswechsel vormerken und Main-Thread-Arbeit über den geprüften Dispatcher oder einen statischen Render-Callback ausführen.
- Für Abläufe, die auch während einer Pause weiterlaufen müssen, einen statischen `Application.onBeforeRender`-Callback verwenden, auf einmal pro `Time.frameCount` begrenzt. Der Callback darf Arbeit nur für die aktuelle, freigegebene Mission ausführen.
- Früh erzeugte Plugin-Unity-Komponenten werden beim SHCDE-Startup-Cleanup zerstört. Daher keinen Ablauf auf Plugin-`Update`, `LateUpdate` oder einer dort gestarteten Coroutine aufbauen. Statische Zustände und langlebige Publisher verwenden; keine prozessweiten Subscriptions im Startup-`OnDestroy` entfernen.

## Einzelspieler: Spielpause setzen und lösen

Gemeint ist die Spielpause der normalen Pausetaste, nicht das Anhalten eines einzelnen Gebäudes:

```csharp
EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 1, 1); // Pause
EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 0, 0); // Weiter
```

Der erste Parameter ist der Spielbefehl; die beiden folgenden Integer entsprechen dem Vanilla-Aufruf. Nativ verwendet dieser Befehl den zweiten Integer nach dem Befehl als expliziten Zustand. Der optionale vierte Parameter bleibt 0. Der Rückgabewert von `GameAction` ist hier **keine Erfolgsbestätigung**: der native Pausenzweig gibt auch bei erfolgreicher Ausführung 0 zurück.

Den Zustand nach dem Aufruf über `SHCDESE.API.GamePlayerManagerAPI.Instance.IsLocalPaused()` prüfen. `GameData.Instance.lastGameState.game_paused` ist die über die Renderausgabe veröffentlichte Momentaufnahme und kann hinter dem direkten Zustand zurückliegen. Danach in einem begrenzten Beobachtungszeitraum prüfen, dass die relevanten Simulationscallbacks bei Pause ausbleiben und nach Entpause wieder eintreffen.

### Zwei verschiedene Arten von Pause

`Director.instance.SetPausedState(true/false)` und `Director.instance.Paused` steuern eine **andere, verwaltete Pause**, unter anderem für Menüs. Vanilla verweigert `SetPausedState(true)` im Multiplayer. Ein `false` für diesen Director-Zustand löst nicht automatisch die native Spielpause.

Für reproduzierbare Tests deshalb die native Spielpause über `Game_Paused` setzen. Den Director-Zustand zusätzlich protokollieren. Ein geöffnetes Menü oder Briefing kann den Test unabhängig von der nativen Pause beeinflussen; diese Zustände vor dem Test regulär verlassen, statt sie ungeprüft zu überschreiben. Keine `Time.timeScale = 0`-Ersatzpause verwenden: Sie bildet die native Pausensemantik nicht ab und würde Unity-basierte Abläufe beeinflussen.

CastlePlanner kann Entpausieren während einer aktiven Burgvorschau über `GameActionEvents.Pre` absichtlich ablehnen. Deshalb den öffentlichen Wrapper verwenden und den resultierenden Zustand prüfen. Weder den nativen P/Invoke direkt aufrufen noch das Pausefeld beschreiben, um solche Entscheidungen zu umgehen.

## Multiplayer: vorhandenen BugfixesAndQoL-Pfad verwenden

Die relevante Implementierung steht in [MultiplayerGameSpeedRuntime.cs](BugfixesAndQoL/src/MultiplayerGameSpeedRuntime.cs), insbesondere `QueueMultiplayerPausePress`, `TryQueueChange`, `TryBroadcastDirectUnpause`, `ProcessPacket` und `ApplyPauseState`.

Der Ablauf ist bewusst asymmetrisch:

1. **Pausieren:** Request mit `PauseAction`, `TargetSpeed = 0`, `PauseState = 1` über den synchronisierten Chore-Transport senden. Erst der gemeinsame Receiver setzt auf den Peers die native Pause; nicht bereits beim Senden lokal pausieren.
2. **Entpausieren:** denselben expliziten Zielzustand mit `PauseState = 0` als direktes Paket außerhalb der Simulations-Chore-Queue senden. Eine pausierte Simulation kann keinen wartenden Chore zum eigenen Aufwecken ausführen.
3. Direkte Empfangspakete werden auf den Unity-Main-Thread weitergereicht, gegen das aktuelle menschliche Spielerroster und den erwarteten Transport validiert und dann angewendet. Weil `SendPacketToAll` den Sender ausschließt, wendet der Sender den validierten Entpause-Request auch lokal an.

Die Berechtigung hängt an `EnableMod`, `EnableMultiplayerGameSpeedChanges` (`Disabled`, `OnlyHost`, `Everyone`), der aktuellen Host-/Rosterautorität und einer laufenden Multiplayer-Sitzung. Die vorhandene Behandlung eines Hostwechsels erhalten. Ein Testcontroller sollte für den normalen MP-Test auf dem autorisierten Host anfragen und auf jedem Teilnehmer den tatsächlich erreichten Zustand bestätigen lassen.

**Noch keine öffentliche Automations-API:** `TryQueueChange`, `TryBroadcastDirectUnpause` und die Runtime selbst sind nicht von einem fremden Testmod direkt aufrufbar. Die zweckmäßige nächste Erweiterung wäre eine kleine öffentliche Request-Brücke in BugfixesAndQoL, die die bestehende Runtime verwendet und dieselben Gates beibehält. Keine konkurrierende Paketregistrierung oder neue Pauseimplementierung im Testmod anlegen.

Innerhalb der bestehenden Runtime müsste diese Brücke sinngemäß nur folgende vorhandenen Aufrufe verbinden; dies ist ein **Ergänzungsvorschlag, keine bereits verfügbare Methode**:

```csharp
// Vorschlag innerhalb von MultiplayerGameSpeedRuntime:
internal bool RequestPauseForAutomation(bool pause)
{
    if (!CanRequestMultiplayerChange()) return false;
    return pause
        ? TryQueueChange(MultiplayerGameSpeedPolicy.PauseAction,
            0, "automation", pauseState: 1)
        : TryBroadcastDirectUnpause("automation");
}
```

Auch eine erfolgreiche Rückgabe dieses Requests bedeutet zunächst nur Anfrage/Versand, nicht bestätigte Ausführung auf allen Peers. Jeder Teilnehmer muss mit Sitzungskennung sein tatsächliches Ergebnis melden. Ein solo gestartetes MP-Spiel ist kein Nachweis für Host-/Client-Synchronisation.

## Kamera: hinein- und herauszoomen

```csharp
var cameraZoom = PerfectPixelWithZoom.instance;
float step = ConfigSettings.Settings_ExtraZoom ? 0.5f : 1f;
cameraZoom.adjustZoom(+step, loop: false); // hinein
// Erst nach Abschluss dieses Schritts einen weiteren Schritt auslösen:
cameraZoom.adjustZoom(-step, loop: false); // heraus
```

Das Beispiel zeigt zwei getrennte Aktionen; nicht beide unmittelbar hintereinander als sichtbaren Testschritt ausführen. `loop: false` verhindert ein Umspringen vom letzten zum ersten Zoomwert.

`adjustZoom` ist der geeignete Weg, wenn der Test das Verhalten eines normalen Zoomschritts prüfen soll. Es aktualisiert die interne Zoomposition und startet die Vanilla-Interpolation. Auf einem späteren Render-Frame `!cameraZoom.midZoom` abwarten und dann `cameraZoom.getZoom()` bzw. `currentZoomScale` lesen. Zusätzlich einen Timeout mit einer monotonen Uhr setzen; nicht nur eine feste Wartezeit von beispielsweise 200 ms annehmen. `getTargetZoom()` liefert während einer Interpolation `Min(aktueller Wert, Zielwert)` und eignet sich deshalb nicht allgemein als endgültiger Sollwert.

**Zoomen während der Spielpause:** Der direkte Aufruf von `adjustZoom` enthält keine Pause-Sperre; die Interpolation läuft in `PerfectPixelWithZoom.Update` über Unity-Zeit. Die Sperren der Tastatur-/Mausrad-Eingabe sitzen davor in `KeyManager` bzw. `CameraControls2D`. Ein Testmod kann daher direkt zoomen, obwohl die native Simulation pausiert ist, solange Unity weiter rendert. Für einen Test der Eingabesperren muss hingegen der Eingabepfad selbst untersucht werden; ein direkter Aufruf überspringt diese Sperren bewusst.

### Absolute Skalierung und reproduzierbare Bilder

```csharp
// Nur ohne laufende Zoominterpolation und nach Kamera-Initialisierung:
PerfectPixelWithZoom.instance.SetZoomImmediate(2f);
float actualScale = PerfectPixelWithZoom.instance.getZoom();
```

Dabei gelten folgende geprüfte Grenzen:

- Vanilla begrenzt den direkt angeforderten Wert zunächst auf 0,5 bis 4 und begrenzt zusätzlich das Herauszoomen anhand von Kartengröße, Auflösung und sichtbarer UI.
- `SetZoomImmediate` aktualisiert weder die interne Schrittposition `zoomPos` noch beendet es eine bereits laufende Interpolation. Ein alter Übergang kann den gesetzten Wert im nächsten `Update` wieder überschreiben; der nächste `adjustZoom`-Schritt kann von einer anderen Schrittposition ausgehen. Für Schrittfolgen daher `adjustZoom` verwenden. `ResetZoom()` setzt die Schrittposition zurück, sollte aber ebenfalls erst ohne laufende Interpolation erfolgen.
- BugfixesAndQoL hängt sich in die bestehenden öffentlichen Methoden ein. Bei aktivem `EnableClientFeatures` und `EnableResolutionAwareExtendedZoom` werden Skalierungen mit `max(1, Screen.height / 1080)` normalisiert und zusätzliche Zoomschritte freigegeben. Deshalb immer den **angewendeten** Wert lesen; ein Request von `2f` muss mit aktivem Mod nicht als `2f` zurückkommen.
- Direkte Änderungen an `Camera.orthographicSize` oder privaten Zoomfeldern würden den normalen Skalierungs-/Grenzpfad umgehen und können vom nächsten Update überschrieben werden. Für diese Tests sind sie nicht erforderlich.
- Zoom ist lokale Darstellung, auch im Multiplayer. Er muss nicht als Gameplay-Chore an andere Teilnehmer gesendet werden. Für vergleichbare Screenshots Auflösung, Kartengröße, UI-Sichtbarkeit, Kameraposition/-rotation und Zoom-Einstellungen je Teilnehmer festhalten.
- Im Tutorial löst `adjustZoom` zusätzlich einen Vanilla-`TutorialAction`-Aufruf aus. Ein allgemeiner Screenshot-Test sollte daher einen normalen Testspielstand verwenden, statt unbemerkt Tutorialfortschritt auszulösen.

### Kamera positionieren und Screenshots aufnehmen

Erkenntnisse aus dem Szenario `crenel-look` (Testmod `CrenelatedWallAcceptance`, am 25.11.2026 nach der Übernahme des Zinnen-Features in BugfixesAndQoL entfernt; Läufe vom 25.11.2026, Hash FBCB9319, Hintergrunddesktop 1280×720):

- **Startkamera abwarten:** Nach Partie- und Editorstart gleitet die Kamera noch einige Sekunden (zur Burg bzw. Startposition). Wer in dieser Zeit `setCameraPos`/`setNewPosition` aufruft oder `GameMap.ScreenCentreTileX/Y` liest, bekommt eine Position, die kurz darauf nicht mehr gilt. Vor jeder Kamera- oder Bildmittenabhängigkeit warten, bis `CameraControls2D.instance.getCameraXPos()/getCameraYPos()` über mehrere 500-ms-Proben unverändert sind. Feste Wartezeiten nicht annehmen.
- **Koordinaten:** Spiel, native Engine und Script Extender verwenden dieselbe Achsreihenfolge. `GameMapTile.gameMapX/Y` und damit `ScreenCentreTileX/Y` sind globale 800er-Koordinaten wie die Extender-Kacheln; es gibt keinen x/y-Tausch (Codeprüfung `GameMap.setGameCoordMapping`, Editor-`PlaceMapperItem`). Die Extender-Doku zu `SetScreenCenterToTilePosition` nennt sie „local“, gemeint sind ebenfalls die globalen Werte.
- **Kamera auf eine Kachel:** `GamePlayerManagerAPI.SetScreenCenterToTilePosition` rechnet wie Vanillas `GameData.SetCameraFromGameState` (Kachel → Tilemap → Spriteposition + Geländehöhe → `setCameraPos`). Erst nach ruhender Startkamera verwenden. `setNewPosition` wirkt im nächsten `CameraControls2D.Update` ohne Grenzprüfung; `setCameraPos` begrenzt bei gesperrter Karte (`isMapLocked`) auf die Kartengrenzen. Die Kartensperre nicht für Screenshots aufheben: Das ergab ein schwarzes Bild außerhalb der Karte.
- **Einfacher und robuster:** Testaufbauten für Bilder dort bauen, wo die ruhende Kamera hinschaut (freie Fläche nahe `ScreenCentreTileX/Y`), statt die Kamera zu bewegen. Liegt die nächste freie Fläche zu weit weg, ist sie nicht im Bild; den Suchabstand begrenzen oder danach die Kamera auf die Mitte des Aufbaus setzen.
- **Karteneditor bevorzugen:** Für reine Anschauungsbilder im Editor bauen (`LoadEditor`, Mauern per `UiWall`/Mapper-Geste). Dort gibt es keine Gebiets-, Burg- oder Steingrenzen; im Gefecht scheiterten Bauten außerhalb des eigenen Gebiets.
- **Zoom und Aufnahme:** `SetZoomImmediate(0,25f)` lieferte 0,5 (untere Grenze bei dieser Auflösung). Für eine Übersicht 0,5 verwenden und den gewünschten Ausschnitt danach zuschneiden und vergrößern. `ScreenCapture.CaptureScreenshot(pfad)` schreibt asynchron am Frame-Ende; vor der Existenzprüfung etwa 1,5 s warten. Nach Kamera- oder Zoomwechsel einige Simulationsticks und rund 1 s Renderzeit abwarten.
- **Kartendrehung:** `GameMap.instance.RotateMapRight()`/`RotateMapLeft()` dreht um die Kartenmitte, nicht um die Bildmitte. Ein Aufbau neben der Bildmitte liegt danach außerhalb des Bildes; für Aufnahmen je Rotation die Kamera danach neu ausrichten (Szenario `crenel-look-x`, 25.11.2026).
- **Zinnen im Editor bauen:** Eine neue Zinne braucht einen bereits gebauten Achsnachbarn (Mauer oder Zinne); ein Zug über mehrere freistehende Kacheln wird ab der zweiten Kachel rot, und ein senkrechter Zinnenzug baute nichts. Formen deshalb Kachel für Kachel vom getragenen Ende aus bauen; Formen ohne Achsnachbarn (Mitte eines X) über eine Hilfsmauer, die danach abgerissen wird. Direkt neben gerade getöteten feindlichen Einheiten zeigt Vanilla den Bau rot; nach etwa 600 Ticks ist er wieder möglich.
- `Camera.main.WorldToScreenPoint` spiegelte die Kartenkamera nicht wider und eignet sich nicht zur Prüfung, ob ein Objekt im Bild liegt. Nicht sichtbare Einheiten (z. B. Marker) werden nicht gezeichnet und taugen ebenfalls nicht als Positionsmarker.

## Kleine Helfer für einen Einzelspieler-Testmod

Diese Klasse illustriert direkt nutzbare öffentliche Aufrufe; sie registriert keine Callbacks und startet von sich aus keinen Test. Der Aufrufer gewährleistet die oben beschriebene Missions- und Extender-Bereitschaft und ruft sie auf dem Unity-Main-Thread auf.

```csharp
using CrusaderDE;
using SHCDESE.API;

internal static class AutomationActions
{
    private static bool Ready()
    {
        if (!MainViewModel.viewModelLoaded || Director.instance == null ||
            !Director.instance.SimRunning) return false;
        return GameData.Instance.lastGameState != null &&
            !MainViewModel.Instance.Show_HUD_Briefing;
    }

    public static bool TrySetSinglePlayerPause(bool paused)
    {
        if (!Ready() || Director.instance.MultiplayerGame ||
            Director.instance.Paused) return false;
        var players = GamePlayerManagerAPI.Instance;
        if (players.IsLocalPaused() != paused)
        {
            int state = paused ? 1 : 0;
            EngineInterface.GameAction(
                Enums.GameActionCommand.Game_Paused, state, state);
        }
        return players.IsLocalPaused() == paused;
    }

    public static bool TryRequestZoomStep(bool zoomIn)
    {
        if (!Ready()) return false;
        var zoom = PerfectPixelWithZoom.instance;
        if (zoom == null || CameraControls2D.instance == null || zoom.midZoom)
            return false;
        float step = ConfigSettings.Settings_ExtraZoom ? 0.5f : 1f;
        zoom.adjustZoom(zoomIn ? step : -step, loop: false);
        return true; // Request erfolgt; Abschluss/Zoomgrenze später prüfen.
    }
}
```

Der Pausehelfer verweigert vorsichtshalber jeden `Director.MultiplayerGame`-Kontext, einschließlich etwaiger lokaler MP-Varianten. Er ist keine Abkürzung für die Multiplayer-Brücke. Beim Zoom bedeutet eine erfolgreiche Anfrage nicht zwingend eine Wertänderung: eine erreichte Zoomgrenze ist ein reguläres Ergebnis.

## Ablauf für künftige automatisierte Tests

### Hängendes Stronghold beenden

Hängt Stronghold, den eindeutig identifizierten Spielprozess auf dem betroffenen Rechner beenden. Wenn beide Instanzen hängen, beide stoppen.

- **Host.** PID, vollständigen Pfad der installierten `Stronghold Crusader Definitive Edition.exe` und Prozessstartzeit prüfen. Den bestätigten Prozess bei Bedarf zwangsweise beenden. Bei einem ausdrücklichen Stoppauftrag gilt das auch für eine manuell oder über Steam gestartete Instanz. Automatische Testbereinigung beschränkt sich auf die dem Lauf zugeordneten Prozesse.
- **Client.** Für einen zugeordneten Testprozess den laufgebundenen Stopp des Client-Wächters verwenden. Bei erfolglosem Stopp oder nach einem Wächterneustart die Belegung durch andere Chats ausschließen und anschließend ohne weitere Rückfrage `Request-ClientGameStop -ClientRoot <Client-Spielfreigabe> -Label <Anfrage-ID> -AnyInstance` verwenden. Der Wächter kann die bestätigte Spielinstanz zwangsweise beenden. Einzelheiten stehen unter [Client-Wächter im Mehrspieler](#echter-multiplayer).
- **Rückgabe.** Prozessende und freies Spiel-Log prüfen. Auf dem Client zusätzlich einen bestätigten Stoppstatus des Wächters abwarten. Bei fortbestehender Sperre die Sicherungen und das Rollback-Journal erhalten und die Wiederherstellung erst nach bestätigtem Spielende fortsetzen.

- **Autosaves.** Automatische Spielstände müssen nach einem automatisierten Ingame-Test nicht wiederhergestellt werden.
- **Spieleinstellungen wiederherstellen.** Vor jedem automatisierten Ingame-Testlauf die Originalwerte aller Spieleinstellungen sichern, die der Lauf ändern kann. Dazu gehören etwa die Auflösung, der Anzeigemodus (Fenster oder Vollbild) und die Einstellungen zum Scrollen der Karte, etwa das Scrollen am Bildschirmrand.
  Nach dem Lauf die geänderten Einstellungen auf ihre vorherigen Werte zurücksetzen und die Wiederherstellung prüfen. Das gilt auch bei Abbruch, Timeout oder Absturz und bei Mehrspieler-Tests auf jedem betroffenen Rechner. Vor dem Zurückschreiben gespeicherter Einstellungen das Ende der Testinstanz abwarten, damit sie die wiederhergestellten Werte nicht überschreibt.
- Ingame-Tests nach Möglichkeit mit Spielgeschwindigkeit `250` ausführen, um die Laufzeit zu verkürzen. Erfordert der Test eine bestimmte Geschwindigkeit, diese verwenden.
- Mehrere Testfälle im selben Spielprozess ausführen, wenn sich für jeden Fall ein verlässlicher Ausgangszustand herstellen lässt. So sind weniger Spielneustarts nötig.
- Zustand während oder nach einem Lauf mit `GameMemReader` prüfen, statt dafür Logging nachzurüsten und das Spiel neu zu starten. Siehe [Live-Zustand ohne Spezialcode abfragen](#live-zustand-ohne-spezialcode-abfragen).

1. Spiel über Steam starten; `-skipvid` bzw. die bereits gesetzte Spieleinstellung `SkipIntro:True` überspringt das Intro. AutoLoadSave lädt den in `BepInEx/config/AutoLoadSave_Serp.cfg` angegebenen Spielstand einmal pro Prozess.
2. Der separate Testcontroller wartet auf die passende APIShared-Sitzung, ihre vollständige Initialisierung und mindestens einen relevanten Simulationstick. Eine eindeutige Lauf- und Sitzungskennung verwenden.
3. Auf dem Main-Thread native Pause anfordern und bestätigen. Noch ausstehende Simulation/Renderausgabe berücksichtigen; die Pause nicht als rückwirkende, atomare Momentaufnahme behandeln.
4. Bei Pause einen Zoomschritt anfordern, auf späteren Render-Frames den Abschluss beobachten und Kamera-/UI-Zustand erfassen. Dadurch sind wiederholbare Vergleichsbilder möglich, ohne die Welt während der Aufnahme weiterlaufen zu lassen.
5. Nach einer über `Stopwatch` gemessenen Pause entpausieren und den erneuten Simulationsfortschritt bestätigen. Das Entpausieren **nicht in einem späteren `OnTick` einplanen**: dieser Event läuft bei Spielpause gerade nicht.
6. Bei Missionsende die ausstehende Arbeit anhand der Sitzungskennung ungültig machen. Ein alter Timer darf keine neue Partie entpausieren oder deren Kamera verändern. Mehrere Requests als explizite Zustände statt Toggles behandeln.
7. PASS/FAIL einschließlich angefordertem und tatsächlichem Pause-/Zoomzustand, Tickbeobachtung, Timeout und Fehlermeldungen protokollieren. Kein Frame- oder Tickzähler des Hosts allein ist ein Beweis für unveränderte bzw. wieder laufende native Simulation.

Für schrittgenaues Simulieren einer festen Anzahl nativer Ticks wäre ein zusätzlicher Audit des Tick-Endes und des sicheren Pausenzeitpunkts erforderlich. Ein Pre-Tick-Event mit anschließendem Main-Thread-Request garantiert keine exakt tickgenaue Stoppstelle.

## Praxiserkenntnisse aus dem automatisierten Messlauf (PerfFixTest)

Stand: 20.10.2026, rund 40 vollständige Läufe mit `test_dustyFPS2.sav`. Referenzimplementierung damals im inzwischen stillgelegten PerfFixTest (Commit `a7978899f`). Seit 23.10.2026 liegt sie in PerfProbe: [PerfProbeAutomation.DevDiag.cs](Testmods/PerfProbe/src/PerfProbeAutomation.DevDiag.cs) und [Run-Automation.ps1](Testmods/PerfProbe/tools/Run-Automation.ps1).

### Im Spiel bestätigt

- **Laden ohne AutoLoadSave:** im Hauptmenü warten auf:
  - Extender bereit;
  - `MainViewModel.viewModelLoaded`;
  - `FatControler.currentScene == FrontEnd`;
  - `Show_Frontend_MainMenu` und kein Intro;
  - `HUDmain`/`HUDIngameMenu`, `Director.instance` und `EditorDirector.instance` vorhanden.

  Danach wie die Vanilla-Ladebestätigung:
  - Header über `MapFileManager.Instance.GetFileInfoFromFileName(path, path, 0, true)` prüfen;
  - `Platform_Multiplayer.Instance.gameMembers = null`;
  - `InitNewScene(MainGame)`, `Director.SetPausedState(false)`, `EditorDirector.stopGameSim()`, `loadSaveGame(...)`, `InitObjectiveGoodsPanelDelayed()`.

  Funktionierte in allen Läufen.
- **Missionsbereitschaft:** `Director.SimRunning`, `GameData.Instance.lastGameState`, `HUDmain`, kein Briefing, Kamera und Zoom vorhanden, dazu mindestens 80 beobachtete Ticks über `GameTimeManagerAPI.OnTick`. Der Tick-Callback läuft auf dem Sim-Thread und zählt nur (`Interlocked`).
- **Zoom:** `adjustZoom(-step, loop: false)`; vor jedem weiteren Schritt `!midZoom` abwarten. Die Zoomgrenze ist erreicht, wenn zwei abgeschlossene Schritte den Wert nicht mehr ändern. Bei 1080p und dieser Karte endet das nach 6 Schritten bei Zoom 0.25.
- **Pause:** Der Weg über `GameAction(Game_Paused, s, s)` mit Prüfung über `IsLocalPaused()` funktioniert zuverlässig. Nach dem Entpausieren treffen die ersten 5 Ticks nach ~0,1 s ein. In der Pause rendert Unity weiter, und `Application.onBeforeRender` läuft weiter. Eingriffe in die Darstellung (Renderer umschalten, Sprites tauschen) lassen sich dort fensterweise messen, weil die Simulation nichts zurücksetzt.
- **Ohne APIShared:** Für Leistungsmessungen ist eine Missionserkennung aus Spielzuständen und beobachteten Ticks ausreichend. Das hält die gemessene Installation minimal (Extender + Testmods). Das ist eine bewusste Ausnahme für Messmods, keine allgemeine Lifecycle-Regel.

### Gebäude und Partie für Spieltests vorbereiten

Stand 06.11.2026, DLL `FBCB9319…`, im Spiel geprüft mit `Testmods/UiAcceptance`.

- **Gebäude korrekt erzeugen:** `GameBuildingManagerAPI.CreatePrefab(player, x, y, mapper, BuildingScales.GetScale(mapper), 0x0F, true, bypass)`. Der sechste Wert (`a7`) ist die Grafikvariante: `0x0F` wählt wie Vanillas AIV-Bauweg die automatischen Sprites, `0` dagegen kamerabezogene Sprites und ergibt zerrissene Gebäudegrafiken. Für Hütte und Kornspeicher im Spiel bestätigt. Das ist nicht auf jeden Mapper übertragbar: Bei manchen Typen bedeutet der Wert Richtung oder Stil; die geprüfte Liste steht in `CastlePlanner/src/SupplementalPrefabVisualPolicy.cs`. In Framework-Tests `WorldActions.AutomaticSpriteVariation` verwenden. `Tests.ps1 validate` lehnt andere feste Werte in Testmods ab, wenn kein Kommentar `// variation: …` den Grund nennt.
- **Bild ansehen:** Baut ein Test neue Gebäude oder Einheiten auf, mindestens einmal je beteiligtem PC einen Screenshot (`GameSteps.CaptureScreenshot`) ansehen. Protokolldaten zeigen falsche Grafiken nicht.
- **Rückgabewert ist kein Erfolg:** `CreatePrefab` kann auch bei abgelehntem Bauplatz einen Wert ungleich 0 liefern, etwa auf dem Startlager. Das Gebäude deshalb danach in der Gebäudeliste suchen und sonst den nächsten Platz versuchen. Ein Gebäude erscheint dort sofort. Die Startposition wechselt zwischen den Läufen, feste Abstände zum Lord treffen also manchmal belegte Felder.
- **Niederlage verhindern:** Auf hoher Spielgeschwindigkeit kann die KI den Lord schon nach wenigen Minuten töten. Danach steht das Spiel auf dem Defeat-Bildschirm, kein Schritt läuft mehr, und erst die Hängererkennung beendet den Prozess. Tests ohne Soldaten laufen deshalb mit Friedenszeit: Schritt `Lobby.PeaceTime` (Knopf `Setup`, Regler, `ApplySettings`) und danach `Hunt.ExpectPeace` als Nachweis. Friedenszeit bleibt aus, wenn Soldaten angreifen sollen. Im KI-Skirmish blendet Vanilla den Regler aus (`Show_MPPeacetime` false), und `ApplySettings` schreibt dann 0: dort `MPsetupData.peacetime` direkt vor dem Start setzen (Harmony-Prefix auf `FRONT_Multiplayer`) und den nativen Friedensstatus danach prüfen (Stand 24.11.2026).
- **Testpaket vorbereitet?** Über `.\Tests.ps1 build -Test <ID>` die benötigten Module bauen. Der Runner stellt das Paket pro Lauf zusammen.

### Tiere und Lager in Spieltests

Stand 06.11.2026, DLL `FBCB9319…`.

- **Ruhige Testwelt:** Szenarien mit Tieren oder Wirtschaft laufen mit Friedenszeit und ohne den RandomEvents-Mod (`EnableMod = false` auf `Settings` seines Plugins, Code unten). Sonst stören Wölfe, Brände, Seuchen oder Angriffe den Aufbau und machen Mengen und Ablauf unbrauchbar. Ohne Laufskript mit Rücksicherung bleibt der Schalter nach einem abgebrochenen Lauf aus und muss wieder eingeschaltet werden.
- **Kühe nur mit Rinderfarm:** Eine einzeln erzeugte Kuh löscht sich im ersten Update, weil sie zu einer Farm gehören muss. Im Test deshalb `MAPPER_CATTLEFARM` bauen. Auf Wüstenstarts braucht die Farm dafür den Bypass von `CreatePrefab`.
- **Echte Maus im Testlauf:** `NoesisView` schickt den echten Mauszeiger an die Oberfläche, sobald er sich bewegt. Wer während eines Laufs die Maus bewegt, zieht einen gerade gehaltenen Slider-Griff zum Zeiger; solche Schritte scheitern dann scheinbar zufällig. Schritte mit Ziehen oder Halten setzen deshalb `NGview.EnableMouse = false` und danach wieder `true`.
- **Tempo beim Messen:** Bei Geschwindigkeit 120 fragt ein Testschritt so selten ab, dass ein Jäger dazwischen einen ganzen Weg erledigt. Mengen, die während eines Wegs gelesen werden, deshalb bei normalem Tempo messen.
- **Fleischmengen messen:** Die Bevölkerung isst Fleisch aus dem Kornspeicher, das Lager allein beweist also keine Menge. Vorher Vanillas Schalter nutzen: `GameAction(SetFoodEaten, in_structure, 2)`. Der Zähler `0x87EEF64` hilft nicht, er zählt alle Lebensmittel einschließlich Käse.
- **Mauern im Test:** `CreateWall` baut nur auf zugelassenem Boden und nur solange Stein da ist; bei Mangel bricht die Linie ohne Fehler ab, und vier Ringe verbrauchen den Startvorrat. Vorher `SetLowWallCostMultiplier(0)` und `SetHighWallCostMultiplier(0)` setzen (`Hunt.Supply`). Ob eine Mauer steht, zeigt das Verbindungsraster (`GetPathComponentGrid`): Mauerkacheln wechseln dort die Komponente. Ein enger Ring ist nur mit einem Gebäude wieder zu öffnen, denn Mauern lassen sich per API nicht abreißen; eine Hütte am Rand (`MAPPER_HOVEL`) belegt ab ihrer Ankerkachel drei Felder, ein Turm lässt dagegen seine Eingangskachel offen.
- **Tiere als Testobjekte:** Einzelne Rehe gehorchen `MoveToTile` kaum und verschwanden in einem Lauf wenige Sekunden nach einem Versetzen. Hühner sterben, sobald der Vorrat über dem Sollwert der Kornkammer liegt, und bei einem Sollwert darüber bevorzugt der Jäger die nähere Kornkammer-Henne, sie taugen also nur für den einfachen Fall. Tierkadaver vergehen binnen Sekunden; wer Zeit braucht, setzt `+0x2C4` selbst auf 0.
- **Einheiten-IDs:** Das Zielfeld des Jägers behält die letzte ID, die inzwischen einer neuen Einheit gehören kann. Immer auch die Global-ID vergleichen.
- **Startpositionen:** Skirmish-Lords starten zufällig, und nicht von jeder Stelle ist dieselbe Richtung erreichbar. Testobjekte über die Komponente des Lords wählen, sonst scheitert derselbe Test nur bei manchen Starts.
- **Einstellungen:** Ein Testlauf ändert die persönlichen Einstellungen nicht dauerhaft, wenn das Laufskript sie vorher sichert und danach byteweise zurückschreibt (siehe „Laufskript“). Rücksetzschritte in einem Szenario sind dann wirkungslos, und ein Wert, den ein Szenario nicht setzt, kommt aus den persönlichen Einstellungen des Nutzers: Ein Szenario muss also jede Einstellung setzen, von der es abhängt. Beispiel: Ein dort stehender Fleischwert 37 machte einen Test mit Default-Erwartung unbrauchbar, und ein alter gespeicherter Wert `false` für eine erneut eingeführte Einstellung überschrieb deren neuen Standard. Eine Einstellung, deren Standard sich ändern soll und die schon gespeichert sein kann, braucht deshalb einen neuen Namen.
- **Offen:** In zwei Läufen kam `Tanner.Open` direkt nach `Skirmish → Spielstand laden` nicht durch (Klick nicht gelesen), wenn zuvor `Pause off` und `Speed` liefen. Auch mit `WaitTicks` als erstem Schritt trat es am 06.11.2026 einmal auf. Die Ursache ist nicht geklärt; `Tanner.Open` klickt deshalb bis zu viermal.

### Spiel beenden und Logs sichern

- `Application.Quit()` direkt nach dem Ergebnis verliert die letzten Sekunden in `LogOutput.log`. BepInEx 5.4.23 schreibt das Disk-Log zeitgesteuert. Lösung: `DiskLogListener.LogWriter.Flush()` über `BepInEx.Logging.Logger.Listeners` aufrufen und ~2 s warten, dann beenden.
- Bei `AppendLog=false` überschreibt jeder Start `LogOutput.log`. `Player.log` wird zu `Player-prev.log` verschoben. Beide müssen nach jedem Lauf gesichert werden, bevor das Spiel erneut startet.
- Bei aneinandergehängten BepInEx-Protokollen Freigaben nur anhand des aktuellen Laufabschnitts auswerten. Vor dem Start den Dateistand erfassen und neue Zeilen begrenzt einlesen. Rotation und Lauf-ID prüfen. Der Engage-Save-Lauf `paired-f7bef628002d` (10.12.2026) speicherte auf beiden Peers, erreichte wegen eines Speicherfehlers beim Lesen der vollständigen Protokolle von über 1 GB aber den Ladeprüfpunkt nicht.

- **Spielstände für Folgeläufe:** Wenn ein späterer Test denselben Spielstand benötigt, den verifizierten Testsave mit Lauf-ID und SHA-256 direkt nach der Erzeugung außerhalb des Test-Worktrees in der Arbeitsablage des Themas sichern. Der neue Starter prüft diesen Archivpfad und den Hash vor der Rechnerfreigabe. Ein kompakter Ergebnisbericht genügt für abgeschlossene Tests. Er kann die Save-Datei eines noch offenen Nachlaufs nicht ersetzen.

### Spiel erneut starten

- Steam verweigert einen neuen Start, solange die vorige Instanz noch beendet wird; der Start geht dann ohne Fehlermeldung verloren. Vor dem nächsten Start deshalb warten, bis der Spielprozess **und** `UnityCrashHandler64` beendet sind, danach ~10 s Pause. Erscheint der Prozess nicht innerhalb von ~45 s, den Steam-Start einmal wiederholen.
- Start über `steam://rungameid/3024040`.
- **Startargumente** (z. B. `-force-d3d12`):
  - Ein Direktstart der exe wird über Steam neu gestartet, und dabei gehen die Argumente verloren.
  - Eine vorübergehende `steam_appid.txt` mit `3024040` im Spielordner ermöglicht den Direktstart. Die Datei danach wieder entfernen.
- **`boot.config`** (z. B. Graphics Jobs): vor dem Start ändern, die Originalbytes sichern und nach dem Lauf byte-genau wiederherstellen; Hash prüfen. `boot.config` wird nur beim Engine-Start gelesen.
- Ein Start mit `-force-d3d12` hat die gespeicherte Auflösung auf die native Monitorauflösung (3840×2160) umgestellt (PlayerPrefs `Screenmanager Resolution …`). Die Auflösung deshalb pro Lauf mitloggen (`Screen.width/height`) und Läufe nur bei gleicher Auflösung vergleichen.
- Neue Config-Schlüssel eines neu gebauten Testmods existieren erst nach dessen erstem Start. Ein Lauf-Skript muss fehlende bekannte Schlüssel samt Abschnitt anhängen können, statt abzubrechen.

### Messen und vergleichen

- Frame-Statistik selbst erfassen (Intervalle in `onBeforeRender`, Mittel/p50/p95/p99/Max). Die ersten ~2 s nach jedem Phasen- oder Umschaltwechsel verwerfen.
- **Streuung zwischen Läufen ist groß:** Identische Läufe lagen bei 133–173 FPS, weil Fremdlast auf dem PC (Browser, weitere Programme) mitwirkt. Belastbar sind:
  - Vergleiche **im selben Lauf**: Fenster in der Pause mit Kontrollfenstern am Anfang und Ende, Rückschalten genau der geänderten Objekte;
  - oder mehrere **abwechselnde** Läufe je Variante (A, B, A, B).
- **Pixelvergleiche:**
  - Nur zwischen Screenshots desselben Laufs sinnvoll; getrennte Läufe pausieren bei leicht verschiedenen Ticks.
  - Auch ohne Eingriff ändert sich die Uhr oben rechts (~450–700 Pixel), deshalb Kontrolllauf bzw. Kontrollfenster.
  - `ScreenCapture.CaptureScreenshot` schreibt asynchron; die Datei erst nach dem Spielende auswerten.
- **Grafik-API:** Unter D3D12 fehlt die Noesis-Oberfläche, und Vulkan ist nicht im Build. Automatisierte Tests mit Bildvergleich daher unter D3D11 durchführen.

## Einen eigenen Spieltest ohne vorhandene Testmods aufbauen

Stand 06.11.2026, DLL `FBCB9319…`. Alle Bausteine stammen aus einem im Spiel laufenden Testmod (rund 20 Szenarien mit Lobby, Karte, Einheiten und Oberfläche). Sie sind hier vollständig genug, um ihn neu zu schreiben. Die Spiel-APIs können sich ändern; Sichtbarkeit neuer Member gegen die echte `Assembly-CSharp.dll` prüfen. Schrittnamen wie `Lobby.PeaceTime` oder `Hunt.ExpectPeace` in anderen Abschnitten dieses Dokuments sind Handler solcher Testmods; was sie tun, steht hier.

### Aufbau

Vier Teile, jeder klein:

1. **Laufskript außerhalb des Spiels:** schreibt, welches Szenario laufen soll, startet das Spiel über Steam, wartet auf das Ende, sichert Logs und stellt Einstellungen wieder her.
2. **Testmod im Spiel (BepInEx-Plugin):** läuft nur, wenn in seiner Config `Enabled=true` steht, und setzt das sofort zurück, damit ein normaler Spielstart und ein Absturz keinen zweiten Lauf auslösen.
3. **Runner im Testmod:** arbeitet Schritte ab, einer nach dem anderen, einmal pro gerendertem Frame, auch in der Pause.
4. **Szenario als JSON:** Liste von Schritten, damit ein neuer Testfall keinen Neubau braucht.

Projektverweise (net481, `LangVersion latest`, `AllowUnsafeBlocks`, alle `Private=false`): `BepInEx`, `0Harmony`, `SHCDESE`, `RedBird.Core`, `System.Memory` (für `Span` aus dem Extender-Ordner), `UnityEngine`, `UnityEngine.CoreModule`, `UnityEngine.ScreenCaptureModule`, `Assembly-CSharp` (die echte, nicht die publicized), `Noesis.NoesisGUI`, `com.rlabrecque.steamworks.net`, bei Bedarf `APIShared`.

### Runner

Ein Schritt ist ein `IEnumerable<Wait>`. Das hält lange Abläufe lesbar, ohne Coroutinen an Unity-Komponenten zu hängen, die der Startup-Cleanup zerstört.

```csharp
internal abstract class Wait { }
internal sealed class NextFrame : Wait { internal static readonly NextFrame Instance = new NextFrame(); }
internal sealed class Delay : Wait { internal readonly double Ms; internal Delay(double ms) { Ms = ms; } }
internal sealed class Until : Wait {
    internal readonly Func<bool> Condition; internal readonly string What;
    internal Until(string what, Func<bool> condition) { What = what; Condition = condition; }
}

// Einmal pro Frame aus einem statischen Render-Callback; guard begrenzt Schritte ohne Wartezeit.
internal static void Tick()
{
    if (scenario == null || lastFrame == Time.frameCount) return;
    lastFrame = Time.frameCount;
    try {
        for (int guard = 0; guard < 8; guard++) {
            if (finished || current == null && !BeginNext()) return;
            if (waiting != null && !Satisfied()) return;
            waiting = null;
            if (!current.MoveNext()) { CompleteStep(null); continue; }
            waiting = current.Current; waitClock = Stopwatch.StartNew();
            if (waiting is NextFrame) return;
        }
    }
    catch (Exception e) { CompleteStep(e is StepFailure ? e.Message : e.ToString()); }
}
```

`Satisfied()` wirft bei überschrittenem `step.TimeoutMs` (auf den ganzen Schritt gerechnet) einen Fehlschlag mit dem `What` des wartenden `Until`. Das spart viel Suche.

Antrieb: mit APIShared `ApiShared.ForMod(guid).Ui.TryRegisterBeforeRender("driver", Runner.Tick, out var frame, out string reason, 1000)` und danach `frame.SetContinuous(true)`, ohne APIShared ein statischer `Application.onBeforeRender`-Callback.

Szenario:

```json
{ "enabled": true, "series": "SP-beispiel", "role": "sp", "quitWhenDone": true,
  "steps": [ { "id": "menu", "do": "WaitMainMenu", "timeoutMs": 60000, "stopOnFail": true, "allowErrors": true },
             { "id": "x", "do": "Wait", "args": ["4000"], "timeoutMs": 15000,
               "expect": [ { "marker": "regex", "min": 1, "max": 1 } ] } ] }
```

Bewährt haben sich:

- **Ergebniszeilen:** jede mit Zeitstempel und eindeutig suchbar: `ACCEPT run=<label> step=<id> PASS|FAIL <was> ms=<dauer> :: <grund>`, am Ende `step=SUMMARY … passed= failed= skipped=`.
- **Log mitlesen:** Ein eigener `ILogListener` (`BepInEx.Logging.Logger.Listeners.Add`) hält alle Logereignisse im Speicher. So prüft ein Schritt Marker anderer Mods, ohne die Datei zu lesen. Die Datei bis zum Start einmal einlesen, weil früher geladene Mods schon geschrieben haben. Eigene `STEP`- und `ACCEPT`-Zeilen ausnehmen, sonst treffen sie die eigenen Suchmuster.
- **Fremde Fehler sind ein Fehlschlag:** Jeder Schritt schlägt fehl, wenn seit seinem Beginn eine fremde Quelle auf Error oder Fatal geloggt hat. Nur der erste Schritt und begründete Fälle setzen `allowErrors`. Getrennt danach `MOD_FAILURE` im Log suchen: Ein Hook, der an einer schon belegten Stelle scheitert (`Only N bytes could be decoded`), schaltet eine fremde Funktion stumm ab, während alles andere weiterläuft. Genau das ist hier einmal passiert, und die Spielschritte bestanden trotzdem.
- **Beenden:** nach der Zusammenfassung 2 s warten, `DiskLogListener.LogWriter.Flush()`, dann `Application.Quit()`.
- **Sichtbarkeit:** Zeiger (`GameUnit*`) sind in Iteratoren nicht erlaubt. Alles, was Einheiten anfasst, in eine gewöhnliche Hilfsmethode legen und aus dem Iterator unter der Sperre aufrufen.

### Zugriff auf die Simulation

Der Runner läuft auf dem Unity-Thread, die Simulation auf ihrem eigenen. Jeder Lese- und Schreibzugriff auf Einheiten und Gebäude läuft unter derselben Sperre wie die Simulation:

```csharp
FieldInfo f = typeof(EngineInterface).GetField("threadLock", BindingFlags.NonPublic | BindingFlags.Static);
object engine = f.GetValue(null);
lock (engine) { /* lesen und schreiben, kurz halten */ }
```

Tickzähler: `GameTimeManagerAPI.Instance.OnTick += tick => Interlocked.Increment(ref Ticks);`, und der Runner liest ihn mit `Volatile.Read`.

```csharp
int local = PlayerPerspectiveAPI.GetControlledPlayerId();
SimpleNativeArray<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitArray();
GameUnit* unit = units.GetValuePointer(index);        // Einheiten-ID = index + 1
int id = (int)(unit - units._array) + 1;
bool used = unit->r_AliveState == AliveState.IsAlive; // auch Kadaver; lebend zusätzlich r_CurrentHealth > 0
int hunterState = unit->r_AIState;                    // dasselbe Feld wie +0x2BC
long newId = GameUnitManagerAPI.Instance.CreateUnitLocal(owner, controller, x, y, height, eChimps.CHIMP_TYPE_DEER);
GamePlayerManagerAPI.Instance.GetLordUnitId(local);   // Start für alle Ortsangaben
```

Ein Mod-Objekt, das nicht öffentlich ist, per Reflection über einen Pfad wie `Namespace.Typ::statischesFeld.weiteres.Feld` auflösen. Damit lesen und setzen Schritte Einstellungen und auch interne Listen anderer Mods, ohne dass die Mods ein Testinterface brauchen.

### Partie vorbereiten

Alles über Vanillas eigene Befehle:

```csharp
// Hauptmenü bereit (nach dem Startup-Cleanup)
bool MenuReady() {
    if (!MainViewModel.viewModelLoaded || FatControler.currentScene != Enums.SceneIDS.FrontEnd) return false;
    var v = MainViewModel.Instance;
    return v.Show_Frontend_MainMenu && !v.Show_IntroSequence && v.HUDmain != null && v.HUDIngameMenu != null
        && Director.instance != null && EditorDirector.instance != null;
}

// Skirmish öffnen
MainViewModel.Instance.ButtonMainMenuFunction("Custom");
FRONT_Multiplayer lobby = MainViewModel.Instance.FRONTMultiplayer;
bool ready = lobby != null && lobby.currentLobby != null && lobby.panelActive
    && MainViewModel.Instance.Show_MPGameCreation && FRONT_Multiplayer.skirmishGame;

// Karte wählen: Zeile der privaten Liste `RefFileLists` (Noesis.ListView) per Dateiname suchen
list.SelectedItem = row; // row ist FileRow, Vergleich über Path.GetFileName(row.fileHeader.filePath)
// Danach das private Feld `selectedMPHeader` prüfen: Hat Vanilla sie angenommen?

lobby.SkirmishAIAddClick("1");     // KI zufügen, je Aufruf 250 ms warten
lobby.ButtonClicked("Setup");      // Friedenszeit: Panel öffnen, 250 ms warten
FRONT_Multiplayer_Setup.Instance.RefMP_Settings_Peacetime_Slider.Value = 60;
lobby.ButtonClicked("ApplySettings");
lobby.ButtonClicked("Play");       // danach auf den Missionsstart warten

// Briefing wegklicken, sobald es erscheint
MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
// Eine neue Partie kann pausiert beginnen
EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 0, 0);
Director.instance.SetEngineFrameRate(40);   // Spielgeschwindigkeit; 40 ist normal

// Nachweis, dass Friedenszeit läuft
APIShared.Simulation.PeaceTimeState.TryGetActive(out bool active);

// Zurück ins Menü
view.HUDIngameMenu.restartSkirmishMapInfo = null;   // sonst öffnet Vanilla die Lobby erneut
view.HUDmain.InGameOptions(null, null);             // je 300 ms warten
view.ButtonIngameMenuCommand.Execute("6");
view.ButtonConfirmationCommand.Execute("1");
```

**Friedenszeit im Gefecht (22.11.2026, DLL `FBCB9319…`):** Vanilla setzt bei jeder Kartenwahl `Show_MPPeacetime = !skirmishGame` (`FRONT_Multiplayer`). In einem lokalen Gefecht mit minimalem Plugin-Layout (Script Extender, Fixes, APIShared) bietet die Lobby deshalb keine Friedenszeit an, und `StartSkirmish(..., peaceTimeMinutes)` bricht mit „Peace time is not offered“ ab. Kurze Tests laufen dann ohne Friedenszeit.

**Mauern und Zinnen im Test:** Eine Zinne (Mapper 26) braucht eine angrenzende Mauer- oder Zinnenkachel (0x5C580); auf freiem Feld baut `CreateWall` nichts. Ohne Stein baut es auch bei Kostenfaktor 0 nichts. Auf `4spielerkarte.map` startet der Spieler ohne Stein; `TryAddGood` in kleinen Portionen (25) füllt das vorhandene Lager, 300 auf einmal schlug fehl. Beispiel: [CrenelatedWallAcceptance](Testmods/CrenelatedWallAcceptance/src/Fixture.cs).

**Editor ohne Gegner (22.11.2026, DLL `FBCB9319…`):** Gebäude, Mauern und Zinnen setzt der Editor erst im Burgmodus (`MainViewModel.Instance.MEMode = 1`). Ein Mauerzug wie mit der Maus: `EngineInterface.StartMapperItem(mapper)`, danach `PlaceMapperItem(mapper, x, y, 0, player, !IsMapEditorMode, true, state)` mit Zustand 0 und 1 an der Startkachel, 2 je Kachel und 3 beim Loslassen, alles unter `EngineInterface.threadLock`. Für Werkzeuge, die den Cursor auswerten (Bulldozer `MainControls.CurrentAction = 6`), stattdessen die Kartenmaus emulieren: Harmony-Postfix auf `MainControls.getMouseMapTilePosition` (Render-Kachel über `GameMap.getMapTile`) und auf `EditorDirector.getMouseStateForEngine` (Zustände 1, 2, 3; dabei `overNoesisUI` auf false). Slots wechselt `EditorDirector.SetEditorPlayerID`; neben Mauern eines anderen Slots baut Vanilla nicht. Einheiten mit `CreateUnitLocal` plus `GameTribeManagerAPI.Create`/`AssignUnit` gehorchen im Editor Befehlen wie `AttackWall`. Pausieren über `AutomationRun.SetPause` lehnt der Editor ab; dort nur `WaitForTicks`. Beispiel: [Fixture.Editor.cs](Testmods/CrenelatedWallAcceptance/src/Fixture.Editor.cs).

Missionsbeginn zuverlässig: `APIShared.IMissionLifecycleCapability` (Beobachter registrieren, `notification.IsReplay` überspringen, Sitzungs-ID merken) und `FatControler.currentScene != FrontEnd`. Spielstand laden: siehe „Laden ohne AutoLoadSave“ oben; das klappt beliebig oft in einem Prozess. Der Pfad kommt aus `ConfigSettings.GetSavesPath()`.

Mod-Einstellungen nur im Menü setzen. Fremde Mods: `BepInEx.Bootstrap.Chainloader.PluginInfos[guid].Instance`, dessen Einstellungsobjekt und Eigenschaften per Reflection. Der Wert danach zurücklesen, denn ein Setter kann ablehnen.

### Oberfläche bedienen

Die folgenden Klicks gehen direkt an Noesis und bewegen den Windows-Mauszeiger nicht. Das Spiel kann sich trotzdem in den Vordergrund drängen. Sind globale Eingaben nötig, gilt die [Freigaberegel für Maus und Tastatur](#maus-und-tastatur-bei-tests):

```csharp
NoesisView view = FatControler.instance.NGview;
var element = GameXAMLManagerAPI.Instance.FindGlobalElement("ButtonBuildHunter") as Noesis.Button; // x:Name aus dem XAML
Noesis.Point c = element.PointToScreen(new Noesis.Point((float)element.ActualWidth / 2, (float)element.ActualHeight / 2));
view.MouseMove((int)c.X, (int)c.Y);
view.MouseButtonDown((int)c.X, (int)c.Y, Noesis.MouseButton.Left);
view.MouseButtonUp((int)c.X, (int)c.Y, Noesis.MouseButton.Left);
```

- **Bedingungen zuerst prüfen:** `element.IsVisible` und `IsEnabled` sind selbst Prüfgegenstand. Ein gesperrter Knopf lässt sich so ohne Klick nachweisen.
- **Bauleisten:** Eine Bauleiste öffnet `MainViewModel.Instance.HUDmain.SetupNewBuildScreen(id)`, danach 300 ms warten. Erst dann gibt es ihre Knöpfe.
- **Regler und Griffe:** `VisualTreeHelper` bis zum `Thumb` durchlaufen. Ein Griff bewegt sich erst, nachdem der Frame nach einem Mausereignis ihn neu angeordnet hat, und sein nächster Schritt wird von dort gemessen. Zwischen den Ereignissen deshalb 60 ms **und** drei gerenderte Frames warten, nicht nur Zeit. Das echte Mausziehen hat sich so von bloßem Wertsetzen unterschieden: Erst damit fielen Fehler wie zurückspringende Griffe auf.
- **Klick auf eine Kartenkachel:** Es gibt keine Maus auf der Karte, also per Harmony-Postfix auf `EditorDirector.preDLLCallActions` die Kachel (`ref int mouseOverX, ref int mouseOverY`) und auf `EditorDirector.getMouseStateForEngine` den Knopfzustand vorgeben: 1 für gedrückt, dann 3 für losgelassen, dann 0. Auf jeden Zustandswechsel warten, denn die Simulation liest nur einmal pro Durchlauf. So lässt sich ein Gebäude wie von Hand setzen, ein Beweis, dass der Knopf wirklich funktioniert.
- **Befehle statt Klicks:** Wo der Klick nicht Prüfgegenstand ist, gehen die öffentlichen `ICommand`-Eigenschaften von `MainViewModel` (`.Execute(parameter)`) schneller und robuster. Sie laufen über denselben Weg wie ein XAML-Knopf.
- **Screenshot:** `ScreenCapture.CaptureScreenshot(pfad)` und 500 ms warten. Mindestens einen je sichtbarem Zustand ablegen und mit dem Bildbetrachter wirklich ansehen; ein grüner Schritt beweist kein richtiges Aussehen.

### Testwelt zuverlässig bauen

Die meiste Arbeit steckte nicht in den Prüfungen, sondern darin, die Testwelt verlässlich zu machen:

- **Kein fester Ort:** Der Start wechselt. Jede Position relativ zum Lord oder zum eigenen Gebäude berechnen und vor dem Setzen prüfen, ob die Kachel dieselbe Komponente hat wie die Burg: `GamePathingManagerAPI.Instance.GetPathComponentGrid()[GameTileManagerAPI.Instance.GetTileId(x, y)]`. Sonst scheitert ein Test nur bei einem von vier Starts und sieht nach einem Modfehler aus.
- **Bauplätze:** Der Boden lehnt viele Stellen ab, besonders auf Wüstenkarten. Den Radius um den Zielpunkt schrittweise ausweiten und nach jedem `CreatePrefab` die Gebäudeliste prüfen. Der letzte Parameter `bypassGroundRules = true` setzt Gebäude auch auf eigentlich verbotenen Boden, etwa als Sichtblocker an genau einer Stelle. Für Mauern gibt es das nicht.
- **Mauerring als Sperre:** Vier `CreateWall`-Linien um einen Punkt. Danach prüfen, dass die Mauerkacheln die Komponente verlassen haben und die Innenkachel nicht mehr die des Jägers ist (kleine Flächen haben Komponente 0, auch das zählt). Weil der Boden oder Tiere auf einer Kachel einzelne Stücke ablehnen, werden mehrere Stellen versucht. Wichtig ist auch die Reihenfolge: erst den Ring schließen, dann die Einheit hineinsetzen.
- **Ring wieder öffnen:** Mauern lassen sich per API nicht abreißen. Lücke von drei Kacheln lassen, `MAPPER_HOVEL` so setzen, dass seine Ankerkachel am Lückenrand liegt, später `GameBuildingManagerAPI.Instance.DeleteBuildingSafe(id)`, die ID kommt aus `GetTileBuildingId`. Eine `CreateWall`-Linie quer über ein Gebäude hat im Test keine einzige weitere Kachel gebaut; die Linie deshalb nur bis zum Gebäude ziehen.
- **Tierherden:** `r_TribeId` einer Karten-Herde ist ihre Herde, der Datensatz liegt bei `0x7CC6720 + herde * 0x688`, Führer `+0x5A`, Flucht `+0x5F4`. Ein per `CreateUnitLocal` gesetztes Reh hat keine Herde und bleibt stehen, was als Testobjekt praktisch ist. Herden ziehen in Schüben: 800 ms ohne Bewegung des Führers abwarten, bevor etwas in ihrer Nähe gebaut wird. Bei hoher Geschwindigkeit verlassen sie einen Sektor in Sekundenbruchteilen.
- **Kadaver:** `KillUnit(id)` erzeugt einen echten Kadaver, im ersten Frame steht `r_AliveState` noch auf `NeedsInit`. Nach wenigen Sekunden ist er weg und die ID kann einer neuen Einheit gehören.
- **Reservierung `+0x448`** ist ein Countdown, kein Besitzer. Wer einen fremden Anspruch nachstellen will, muss ihn in jedem Frame erneuern; einmal gesetzt läuft er nach Sekunden aus und das Ergebnis täuscht.
- **Echte Pfeile:** `GameProjectileManagerAPI.CreateProjectile` mit `ArcherArrow` lieferte in zwei Versuchen 0 und erzeugte nichts (auch mit Koordinaten mal 8). Ein echter Pfeil lässt sich aber im Flug verändern: im Projektil-Array über `r_SourceUnitId` finden und `r_TargetUnidId` ändern. Fremdtreffer, also Tiere, die der Pfeil nicht anvisiert hat, kamen auf gestapelten Rehen in 150 s nicht von selbst vor.
- **Versetzen:** `SetCurrentLocalTilePosition` wirkt sofort, das versetzte Reh verschwand aber zweimal wenige Sekunden später. Für Schritte danach nicht darauf verlassen. Warum, ist nicht geklärt.
- **Kostenlose Mauern:** `SetLowWallCostMultiplier(0f)` und `SetHighWallCostMultiplier(0f)`. `TryAddGood` meldet ohne Lagerplatz `false`, das Lager lässt sich so nicht zuverlässig füllen.
- **Viele Testobjekte für Kostenmessungen:** Einheiten im Kreis um die Hütte setzen und Bauern (`CHIMP_TYPE_PEASANT`) dazu, sonst bleiben weitere Hütten unbesetzt.
- **Kartengröße:** `GameTileManagerAPI.Instance.GetCurrentMapSize()` im Spiel lesen. Die Dateigröße sagt wenig: `testanimals.map`, die zweitgrößte Datei im Kartenordner, ist nur eine 200er Karte. `4spielerkarte.map` und `2 Penninsula.map` haben Größe 400, `Another Close Call.map` 160. Für 800×800 einen entsprechenden Spielstand laden, hier `test_stresstest5.sav`.

### Damit ein Test wirklich etwas beweist

Mehrere Tests waren zuerst grün, ohne etwas zu prüfen:

- **Negative Tests brauchen einen Nachweis des Auslösers:** „Die Herde flieht nicht“ besagt nichts, wenn nichts sie hätte erschrecken können. Der Test zählt deshalb nur die Zeit, in der Vanillas eigener Sektorzähler (`0x3395E10 + sektor * 0xA0 + 0x48`) gesetzt ist, und das nur im richtigen Sektor. Ein Abschalten-Test mit deaktivierter Tierart bewies ebenfalls nichts: Dort galt die Tierart gar nicht als Ziel, und er bestand aus dem falschen Grund.
- **Aufbau selbst prüfen:** Ein Sichtblocker, der nie gebaut wurde (`placed=False`), ließ den Test bestehen. Jede Vorbedingung ist eine eigene Prüfung: Steht die Mauer, ist der Ring zu, ist das Gebäude an der richtigen Stelle.
- **Wiederverwendete IDs:** Felder wie das Ziel eines Jägers bleiben nach dessen Tod stehen, und die ID gehört bald einer neuen Einheit. Immer auch die Global-ID vergleichen.
- **Zeitfenster erzwingen statt hoffen:** Ein Fehler, der nur in einem Fenster von unter einer Sekunde auftritt, bleibt in normalen Läufen unsichtbar. Hier holten zwei Jäger denselben Kadaver, wenn einer von ihnen genau während des Ausblendens suchte; der vorhandene Zwei-Jäger-Test bestand trotzdem immer. Der Test setzt deshalb im Moment der Ankunft des ersten Jägers (Zustand 2) die untätigen Jäger 120 Frames lang auf Zustand 0. So trat der Fehler im ersten Lauf auf. Zuerst gegen den unkorrigierten Stand laufen lassen: Nur ein Test, der dort fehlschlägt, belegt die Korrektur.
- **Gegner gehört zur Testwelt:** Ein Gefecht ohne KI-Gegner endet sofort mit dem Siegbildschirm, und die Simulation steht. Das Skript merkt das nicht, es läuft bis zum Zeitlimit. Immer `Lobby.AddAI` und eine lange Friedenszeit setzen.
- **Unerwartete Messwerte erklären, nicht wegfiltern:** Herden auf `testanimals.map` wuchsen im ersten Lauf kaum, obwohl der Code ein neues Tier alle 457 Ticks vorgibt. Ursache war eine Dauerflucht in 97 % aller Stichproben. Weicht eine Messung von der Rechnung ab, die Ursache mit einem Vergleichslauf suchen, statt die Erwartung anzupassen.
- **Fehlende Vorbereitung sieht aus wie ein Fehler im Code:** Ein Flucht-Szenario scheiterte bei jedem Start, weil ihm `Hunt.Supply` fehlte: ohne Stein keine Mauer, ohne Mauer kein geschlossener Ring. Das Log zeigte es (`walls=0/16`), man muss es nur lesen. Wiederholungen helfen dann nicht. Laufen zwei fast gleiche Szenarien verschieden, zuerst die Szenarien vergleichen.
- **Testaufbau kann das Ergebnis verfälschen:** Der Mauerring schnitt eine Herde in einer eigenen Wegfläche ab (`home=42`). Der Soldat daneben konnte sie nicht erreichen, und die Herde blieb zu Recht ruhig. Bei Tests zur Erreichbarkeit beide Seiten über `GetPathComponentGrid` vergleichen und mitloggen.
- **Schnell testen:** Immer hohe Geschwindigkeit (`Speed` 250 bis 300) und mehrere Partien in einem Spielstart: `QuitToMenu`, Einstellungen setzen, nächstes Gefecht. Die Schritt-IDs bekommen je Partie ein Präfix. `SP-hunters-final-1` prüft so neun Szenarien in zehn Minuten. Am meisten kostet der Spielstart selbst. Einstellungen, die in der vorigen Partie gesetzt wurden, bleiben stehen, also vor jeder Partie alle betroffenen zurücksetzen.
- **Zuerst die Vorrichtung, dann das Tier:** Einen Mauerring um eine Sektorecke zu schließen, während die Herde dort wandert, gelang nur zufällig. Zuverlässig ist die umgekehrte Reihenfolge: Ring auf leerem Land nahe der eigenen Burg bauen (`Hunt.WalledUnitThenHerd`), dann die Herde daneben setzen. An vielen Stellen nimmt der Boden keine Mauer an, darum eine Liste von Plätzen durchgehen.
- **Zusammenlegen kann Fehler vortäuschen:** `Hunt.ExpectSeparateTargets` scheiterte nur in einer langen Serie und bestand einzeln. Einen Fehlschlag aus einer zusammengelegten Serie vor der Fehlersuche einzeln wiederholen.
- **Tierkarte:** `testanimals.map` (200er Karte) hat 242 Reh- und Ziegenherden, Hasen, Kamele und Raubtiere. Andere Karten wie `4spielerkarte.map` haben keine Rehe und Ziegen, `2 Penninsula.map` nur Kamele. Geeignet als Belastungsprobe; für einzelne Herden vorher Raubtiere und Hasen entfernen.
- **Zeigerzugriffe in Testschritten:** C# verbietet `unsafe` in Iteratoren und ihren Lambdas (`CS8652`). Zeigerarbeit gehört in eine eigene Methode, der Schritt selbst wartet nur.
- **Eigenen Testmod trotz fremder Baustelle bauen:** `build.bat` des Testmods prüft den ganzen Workspace. Arbeitet ein anderer Chat gerade an `APIShared`, scheitert das an fremden Dateien. Dann Testmod direkt mit MSBuild bauen und `verify.ps1` plus Kopie selbst ausführen, die fremde Datei aber nicht anfassen.
- **Mengen vorhersagen:** `>= 37` wird auch nach mehreren Abschüssen wahr. Besser den genauen Wert aus Basiswert und Bonus erwarten (hier 6 mal 1,5 = 9), sonst fällt ein stiller Fehler nicht auf.
- **Einen Lauf nicht überinterpretieren:** Reihenfolge, Start und Zufall wechseln. Stellen, die einmal fehlschlagen, zwei- bis dreimal laufen lassen und bei jedem Fehlschlag die Ursache belegen, bevor Mod oder Test geändert wird. Hier waren fast alle Fehlschläge Testfehler, aber erst das Log eines jeden Falls zeigte, welcher echte Fehler (der belegte Hook, der unterwegs verschwindende Kadaver) dazwischen lag.
- **Szenario-IDs:** Die Schritt-`id` muss im Szenario eindeutig sein, sonst startet der Lauf gar nicht (`step=INIT FAIL`).
- **Fehlersuche im Test:** Beim Warten alle paar Sekunden den Zustand ins Log schreiben (Einheit, Zustand, Ziel, relevante Felder). Nach einem Timeout ist das fast immer der schnellste Weg zur Ursache; einen zusätzlichen Lauf spart es meist auch.
- **Wartende Einheit ist nicht frei:** Ein Jäger mit Fleisch in der Hütte sucht kein neues Ziel. Bei großen Mengen braucht er viele Wege, bis er wieder jagt, deshalb vor dem nächsten Fall auf Leerlauf warten (Tragmenge 0 und Zustand 0, 6 oder 7), statt eine feste Zeit zu warten.
- **Startpositionen und KI-Burgen gehören zur Testwelt:** Im Gefecht wechseln die Startpositionen von Partie zu Partie, und KI-Lords bringen je nach Lobby-Einstellung eine fertige Burg mit Mauern und Toren mit. Was von der Lage abhängt, tritt dann nur in manchen Läufen auf. Beispiel (08.11.2026): Ein Test-Reh auf `399,275` war für den Jäger nur unsichtbar, wenn die eigene Burg bei `403,278` stand; in anderen Partien stand dort keine Burg, und der Test bestand. Ebenso kann Beute innerhalb einer KI-Burg nur durch ein feindliches Tor erreichbar und damit für den Jäger unerreichbar sein. Startpositionen und KI-Lords (Lord, Burgplan, Start mit fertiger Burg) deshalb festlegen (siehe [Testwelt festlegen statt Zufall wegerklären](#testwelt-festlegen-statt-zufall-wegerklären)) und im Log festhalten.
- **Vergleiche nur unter gleichen Bedingungen:** Bei A/B-Läufen, Vorher-/Nachher-Vergleichen und Messreihen müssen Startpositionen und KI-Burgen in allen Läufen identisch sein. Sonst ist der Unterschied nicht dem Code zuzuschreiben. `Lobby.StartPositions <Platz Mensch> <Platz KI 1> …` setzt nach `Lobby.AddAI` die Startplätze fest und loggt alle Plätze (`LOBBY_KEEP`). Testgebäude (`Hunt.PlaceHut`) richten sich nach der Burgtür, nicht nach dem herumlaufenden Lord; Vorrichtungen relativ zur Burg (`Hunt.PreyBehindKeep`) oder auf exakten Kacheln (`Hunt.PreyAt`) setzen. Ob zwei Läufe dieselbe Lage hatten, an den geloggten Positionen prüfen (Burg, Hütte, Beute); Läufe mit abweichender Lage nicht miteinander vergleichen. Ob ein KI-Lord seinen Burgplan zufällig wählt, ist noch ungeprüft; bis dahin die KI-Burg im Log festhalten.
- **Tordurchgang bei Jagdtests** – Die Startkachel des ersten Jagdauftrags prüfen. Im Vergleich vom 09.12.2026 lief der Jäger nach dem Einsetzen der Beute zunächst seinen Leerlaufweg weiter. Für den Nachweis eines Durchgangs den Eintritt von der Startseite und den Austritt auf der Gegenseite bei gleicher Zielidentität beobachten. Wegveröffentlichung, Position auf der Gegenseite und Fleischaufnahme allein können auch durch einen Umweg zustande kommen. [Spielnachweis für AN und AUS](Testmods/InGameTestFramework/HunterGateAcceptance.md)
- **Bei jeder Spielgeschwindigkeit:** Der Mod rechnet in Map-Ticks und muss bei jeder Geschwindigkeit gleich funktionieren. Tests warten deshalb auf Spielzustände (`Hunt.WaitHuntersFree`, Beute entfernt), nicht auf feste Echtzeit. Schlägt ein Test nur bei hoher Geschwindigkeit fehl, zuerst nach einer Echtzeit-Abhängigkeit im Test suchen und sie durch eine Zustandsprüfung ersetzen.
- **Vorrichtungen erreichbar setzen:** `Hunt.Prey` verschiebt ein Test-Tier auf die nächste begehbare Kachel der Wegfläche des Jägers und loggt das (`HUNT_PREY_MOVED`); sonst ignoriert der Jäger es zu Recht. Ring-Tiere bleiben absichtlich im Ring.
- **Persönliche Einstellungen festsetzen:** Der Runner startet mit den persönlichen Modsettings des Nutzers (z. B. Startherden immer an). Szenarien setzen deshalb alle Einstellungen, die das Ergebnis beeinflussen, selbst.

### Laufskript

PowerShell, außerhalb des Spiels. Ablauf:

1. Abbrechen, wenn das Spiel läuft, und warten, bis `UnityCrashHandler64` fort ist; danach 10 s (siehe „Spiel erneut starten“).
2. Szenario nach `BepInEx/config/<Testmod>/` kopieren und in der Plugin-Config `[Run]` setzen: `Enabled = true`, `Scenario = <datei>`, `RunLabel = <label>`.
3. **Sichern:** `settings.cfg` des Spiels und alle Dateien unter `Dokumente\SHCDE\APIShared` byteweise in den Speicher lesen.
4. `BepInEx\LogOutput.log` löschen und mit `steam://rungameid/3024040` starten; nach 45 s ohne Prozess einmal wiederholen.
5. Warten, bis der Prozess weg ist. Wächter: Gesamtzeit und Stillstand (Logdatei seit `StallSeconds` nicht mehr gewachsen, 180 s haben gereicht). Bei beidem den Prozess beenden und das im Ergebnis ausweisen.
6. Im `finally` die gesicherten Dateien zurückschreiben, neu entstandene löschen, und danach byteweise vergleichen und das Ergebnis ausgeben.
7. `LogOutput.log`, `Player.log` und Screenshots in ein eigenes Ausgabeverzeichnis kopieren, Dateinamen mit Label.
8. Ergebnis: `ACCEPT run=`-Zeilen und `MOD_FAILURE` aus dem gesicherten Log.
9. Fehlschlag sichtbar machen: Als bestanden gilt nur genau eine Zeile `step=SUMMARY PASS … failed=0 skipped=0` dieses Laufs, kein Stillstand und bestätigt zurückgeschriebene Einstellungen; sonst wirft das Skript. Ein beendeter Prozess beweist nichts, er endet auch nach einem Absturz beim Start. Eine Schleife über mehrere Szenarien fängt das ab, sonst bricht die Serie beim ersten Fehlschlag ab.

Für Serien eine Schleife um das Skript, und bei einem Abbruch im Vorbereitungsschritt, der nur vom zufälligen Start abhängt (etwa „kein Platz“), automatisch neu starten. Ein Start braucht rund eine Minute, ein ganzer Lauf ein bis fünf Minuten.

### Koop-Trails und Speicherregeln auf zwei Rechnern

Für den Test mit `MP-coop-extendeddata-host.json` und `MP-coop-extendeddata-client.json` auf beiden Rechnern dasselbe unveränderte Paket „APIShared ExtendedData Portabilitaetstest“ installieren. Der Host prüft den Paketfingerabdruck und beide Seiten prüfen die tatsächlich gestartete Karte. Der Test wechselt unmittelbar nach dem Beitritt in die Anpassung. Der Host setzt die Spielgeschwindigkeitsgrenze vor dem Beitritt auf 100, prüft den Autorenwert 90 und ändert ihn in der Lobby auf 120. Beide Seiten müssen nach mindestens 180 Ticks den Wert 120 sehen.

`Mp.Ready` allein bestätigt noch keine Übernahme des Missionspakets. Vor `Lobby.Play` prüft `Coop.WaitPackageReady` die Rückmeldungen beider menschlicher Teilnehmer für die aktuelle Mission. Beim absichtlichen Zurückhalten einer Rückmeldung im Repeat-Szenario darf diese Prüfung den Test nicht vorzeitig anhalten. Beide Seiten prüfen zusätzlich, dass Steam bis zur laufenden Mission keine Sendung wegen seines Sendelimits verworfen hat. Treten beim Öffnen der Anpassung `k_EResultLimitExceeded` und `coop-customize/send` auf, die Anzahl der `SETTINGS_CONTEXT`-Wechsel pro Mod und identischer Mission prüfen. Ein erneuter Aufruf für dieselbe schreibgeschützte Auswahl darf keine vollständige Wiederherstellung und erneute Übertragung auslösen.

Für einen zusätzlichen Test aller drei Regeln eine eigene Paketkopie mit neuer ID und neuem Fingerabdruck verwenden. In Mission 1 bei Improved Hunters `ChickenMeat` unter `playerSettings` eintragen, `GoatMeat` aus beiden Listen weglassen und `RabbitMeat` unter `overrides` auf 37 setzen. Im Host-Szenario die persönlichen Werte vor dem Beitritt auf 23, 24 und 25 setzen. Die Lobby auf dem Host und die gestartete Mission auf beiden PCs müssen 23, 6 und 37 melden. Originalpakete unverändert lassen.

### Echter Multiplayer

Zwei Rechner mit gleichem Mod-Stand. Beitritt, Kartenstart und zwei erzwungene Einheiten-Resyncs wurden mit zwei Steam-Konten bestätigt. Für die Proben zum Graben, zur Gebäudepause und zum Neustart gelten eigene Erfolgskriterien.

```csharp
MainViewModel.Instance.FrontEndMenu.ButtonClicked("Multiplayer");   // 1500 ms warten
lobby.ButtonClicked("Host");                                        // 800 ms warten
lobby.ButtonClicked("DoHost");
// Lobby-ID: lobby.currentLobby.id.m_SteamID; dem Client z. B. als Datei auf seiner Freigabe geben
Platform_Multiplayer.Instance.SetInviteLobbyID(id);                 // Client
Platform_Multiplayer.Instance.ResumeInvite();
```

**Client-Spiel aus der Ferne starten.** Der Nutzer startet vor anstehenden Paartests auf dem Client `<Spielordner>\_Automation\Start-ClientStartWatcher.bat` und schließt das Fenster danach. `Install-ClientStartWatcher` kopiert die Dateien. Nach einem Update muss der laufende Wächter einmal neu gestartet werden. Der Host wartet auf einen frischen Steam-Status `Stopped` in `watcher.steam-state`, bevor `Request-ClientGameStart` eine Lauf-ID mit Ablaufzeit in `start.request` schreibt. Der Wächter prüft den Steam-Status für App `3024040` und den Spielprozess unmittelbar vor dem Aufruf von `steam://rungameid/3024040`. `STARTED` in `start.result` bestätigt die Übergabe an Steam. Der Runner prüft danach den tatsächlichen Spielstart. Ein veralteter `watcher.alive`-Zeitstempel gilt als „Wächter läuft nicht“. `Run-PairedResync.ps1` nutzt dieselbe Startanforderung an der Stelle `PRIVATE_LOBBY_READY`. Bei fehlendem Wächter ist ein manueller Start möglich. Bei ungeklärtem Steam-Status bricht der Lauf ab.

**Client-Spiel aus der Ferne stoppen.** Der Paarlauf versucht zuerst, den seiner Lauf-ID zugeordneten Prozess zu beenden. Der vom Nutzer freigegebene erweiterte Stopp mit `Request-ClientGameStop -AnyInstance` prüft den Pfad der installierten Spiel-EXE unabhängig vom Startweg. Wenn das Spiel-Log gesperrt bleibt oder Steam noch „Running“ meldet, ermittelt der Wächter zusätzlich die Benutzer der Spiel-EXE und des Logs mit Windows Restart Manager. Für deren Beendigung müssen EXE-Pfad und Prozessstartzeit am selben geöffneten Prozesshandle übereinstimmen. `ALREADY-EXITED`, `CLOSED` und `TERMINATED` setzen ein freigegebenes Spiel-Log und Steams Zustand `Stopped` voraus. Bei fehlender Bestätigung stehen Steam- und Log-Zustand in der Rückmeldung. Eine vorübergehend gesperrte Anforderung bleibt zur erneuten Lektüre liegen. Zwischen unmittelbar aufeinanderfolgenden Paarläufen kann das Spiel-Log bereits frei sein, während der Client-Wächter noch `Running` meldet (beobachtet nach Lauf 197). Vor dem nächsten Layoutwechsel auf das bestätigte Stoppergebnis und einen frischen Steam-Status `Stopped` warten.

**Client-Spiel nach Testfehler beenden.** Der Host sendet die Lauf-ID per `_Automation\stop.request` und liest das Ergebnis aus `stop.result`. `Request-ClientGameStop -ClientRoot <Client-Spielfreigabe> -Label <Lauf-ID>` steht nach dem Dot-Sourcing von `InGameTest.ClientStart.ps1` auch separat zur Verfügung. Der Wächter ordnet nach dem Steam-Aufruf den neuen Spielprozess anhand von Installationspfad und Startzeit zu. Er fordert zunächst das Schließen des Fensters an und beendet den zugeordneten Prozess nötigenfalls zwangsweise. Nach einem Wächterneustart ist die Zuordnung verloren. Bei unbestätigtem Spielende verschieben die Runner die Wiederherstellung auf dem Client.

**Intro und Workshop-Meldungen.** Der Host-Paarlauf startet mit `-skipvid`. Auf `LENOVO_SERP` ist `SkipIntro:True` in der Spieleinstellung `settings.cfg` gesetzt. Beim Testen eines festen Layouts liest der Script Extender für jeden abonnierten Workshop-Archivnamen die Version aus `_SE/<Archivname>.json`. Am 06.12.2026 wurden auf `LENOVO_SERP` die Marker für APIShared (0.84.0), Fixes (1.31.1) und SerpsMods (1.0.42) an die im Clientlog ausgewiesenen Workshop-Versionen angeglichen. Die Marker steuern den Updatevergleich. Installierte Testpakete verwaltet weiterhin der Paarlauf. Wenn ein Workshop-Update später eine neue Meldung auslöst, den Archivnamen und die gemeldete Version erneut abgleichen.

**Client-Spiel ausdrücklich beenden.** `Request-ClientGameStop -ClientRoot <Client-Spielfreigabe> -Label <Anfrage-ID> -AnyInstance` schreibt einen separaten Auftrag in `_Automation\close.request` und liest `close.result`. Die Anfrage-ID ordnet nur die Antwort zu. Der Wächter prüft den vollständigen Pfad der laufenden EXE gegen seine Spielinstallation und schließt alle bestätigten Treffer, auch bei manuellem Start, Steam-Neustart oder nach einem Wächterneustart. Bei Bedarf beendet er den Prozess zwangsweise. Schreibrechte für die Wächterfreigabe gehören ausschließlich zu autorisierten Bedienern. Der automatisierte Paarlauf nutzt diesen Stopp nach einem unbestätigten laufgebundenen Stopp nur mit exklusiver eigener Client-Reservierung. Beim manuellen Aufräumen immer zuerst prüfen, dass kein anderer Chat den Client verwendet. Die Freigabe gilt dauerhaft für das Client-Spiel.

**Generischer Paarlauf `Testmods/InGameTestFramework/tools/Run-Paired.ps1`**: `-HostScenario`, `-ClientScenario`, `-PluginLayout` (Ordner mit genau den Plugin-Paketen für **beide** PCs, inklusive `000shcdese` und `InGameTestFramework_Serp`; nicht enthaltene Mods wie `fixes` oder `RandomEvents_Serp` werden vorübergehend herausgenommen), `-ApiPluginPackage`, `-ApiPatcherPackage`, optional `-DryRun` (prüft alles und zeigt den Tauschplan, ändert nichts). Der Fernstart-Wächter ist Pflicht. Der Runner sichert und prüft Plugin-, Patcher- und Save-Inventare beider PCs, schreibt die Join-Datei bei jeder neuen Lobby-ID neu, leitet optionale `relay`-Checkpoints aus dem Szenario weiter und verlangt je Seite genau eine `SUMMARY PASS … failed=0 skipped=0`, keine unerwartete `MOD_FAILURE` und keine Desync-Zeile. Tests dürfen in `Saves` nur `SerpAcceptance-<Lauf-ID>.msv` anlegen; der Runner archiviert und löscht sie auf beiden Seiten. Das Hashen der Client-Plugins über die Freigabe kostet je Durchgang etwa eine Minute.

Neue Schritte für Paarläufe: `Lobby.GameSpeed <10..80>` (Startgeschwindigkeit; der Vanilla-Lobbyregler endet bei 80), `Mp.SetSpeed <n>` (Host, im Spiel über BugfixesAndQoLs synchronisierten Zeit-Chore; in echtem MP begrenzt durch die Host-Einstellung `MultiplayerGameSpeedMaximum`, höchstens 200, darüber hinaus durch `MaxGameSpeed` des Script Extenders) und `Mp.ExpectSpeed <n>` (jeder Peer), `Lobby.AddCustomAi <Lordname>`, `Mp.SaveConfirmed` / `Mp.AwaitSaveFile` (wartet auf die tatsächliche `.msv`), `Mp.Follow lobby|mission fresh` (ignoriert die Lobby der vorigen Mission), `ExpectPlugin <guid> absent|present|<Mindestversion>`, `WaitSince`, `Observe <Tickabstand>` (passiver Beobachter, ändert nichts, läuft bis zum Spielende über alle Missionen; loggt `OBSERVE … label=…` mit peerunabhängigem Inhalt nach `label=`, damit Host und Client je Tick verglichen werden können, und einmal je Mission `OBSERVE_MISSION`). Szenarien für manuelle Paartests: `scenarios/manual-observe-{host,client}.json`. Den Gebäudezähler pro Spieler (`0x64CCBB4`) berechnet das Spiel jeden Tick aus den vorhandenen Gebäuden neu; ein Schreibzugriff darauf eignet sich nicht als Testvorbereitung, die Grenze `quota − count ≥ 2` braucht echte Gebäude (24.11.2026 gemessen). APIShared loggt `SAVE_SETTINGS_CONFIRMED` nur mit `[Diagnostics] Enabled=true` in `BepInEx\config\APIShared_Serp.cfg` (das Debug-Level allein reicht nicht); Szenarien werten deshalb den erfolgreichen Ladeschritt und das Fehlen der Fehlermarker aus. Fernverwaltung von Aufgaben (RPC) ist auf dem Client gesperrt (Stand 24.11.2026); der Weg über die Freigabe braucht keine Firewalländerung.

Steam gibt private Lobbys über den Freundesstatus nicht preis, daher der Weg über die Datei. Beide Rechner treffen sich ohne eigenes Netzwerk über den Tickzähler seit Missionsbeginn, der ist auf allen Peers gleich. Ob es echter Multiplayer ist, im Modus der Mission prüfen: `realMultiplayer=True` und mindestens zwei `realNetworkGameMembers`. Ein Client muss mitspielen; ein solo gestartetes MP-Spiel beweist keine Synchronisation.

Im Drawbridge-Paarlauf 187 schrieb BepInEx mit dem anderen Pathfinding-Paket
den Versionskopf von `Pathfinding_Serp.cfg` auf beiden Rechnern neu.
Der Paar-Runner stellte Layout und APIShared-Einstellungen wieder her.
Die Datei aus `BepInEx/config` musste zusätzlich aus der verifizierten
Kopie zurückkopiert werden. Bei einem Paketwechsel gehören deshalb auch
die betroffenen BepInEx-Konfigurationsdateien in die Hashprüfung der
Rückgabe.

#### Bestehenden Koop-Trail-Spielstand auf zwei PCs laden

1. Die zusammengehörenden Host- und Client-Kopien unter demselben Dateinamen in den jeweiligen `Saves`-Ordnern bereitstellen. Jede Kopie gegen ihren eigenen erwarteten Hash prüfen. Die beiden Dateien können verschiedene Hashes haben und trotzdem denselben Multiplayer-Spielstand bilden.
2. Der Host öffnet mit `Mp.Host coop-trail` den Menüpfad `Coops` → `Coop` und veröffentlicht die ID der privaten Lobby. Der Client tritt mit `Mp.Join` über die Join-Datei bei. Erst nach dem Beitritt verwendet der Host **Laden** aus der Koop-Trail-Ansicht. Beim Laden aus der Einladungsansicht vor dem Beitritt kann Vanilla den Einzelspieler-Ladepfad wählen.
3. Beide Seiten melden sich mit `Mp.Ready` bereit. Der Host wartet mit `Mp.Ready after-peers` auf die Bereitmeldung des Clients. Die erste Meldung kann während des Abgleichs der Produktionsregeln oder des Koop-Pakets blockiert werden. Der Schritt wiederholt den Klick und verlangt den tatsächlichen Ready-Zustand. `allowErrors: true` für diesen Schritt lässt die vorübergehende Blockademeldung zu.
4. Der Host verwendet z. B. `Mp.LoadSave 6.0 saved-settings`. Der Schritt öffnet das Koop-Ladefenster und wählt den Namen aus der von Vanilla geprüften Dateiliste. `SavedOnly` erzwingt die gespeicherten Modsettings und sperrt den Umschalter. Bei `Selectable` wählt der Schritt die gespeicherten Einstellungen über den Umschalter. Der Client wartet mit `Mp.Follow mission` auf den Start. Auf beiden Seiten den geladenen Koop-Trail, genau zwei echte Netzwerkspieler und denselben gespeicherten Starttick bestätigen.

Am 8. Dezember 2026 mit `6.0.msv` und den gespeicherten Einstellungen auf Host und `LENOVO_SERP` bestätigt. Der Host meldete `MP_LOAD fileName=6.0 settings=saved requester=true choice=SavedOnly`. Beide Seiten meldeten Starttick `212864`. [Host-Log](.work/a/wall-repro/002/host/LogOutput.log) · [Client-Log](.work/a/wall-repro/002/client/LogOutput.log)

#### Geladenen Koop-Trail regulär bis zum Hauptmenü verlassen

Bei positivem `coopTrailId` führt „Partie verlassen“ nach dem Szenenwechsel über `FrontendMenus.ButtonClicked("Coop")` in eine neue Koop-Lobby. Der sichtbare Lobby-Zurück-Button sendet `MultiplayerMenuCommand` mit `Back`. Die Bestätigung schließt die Lobby und öffnet die Koop-Auswahl (`Coops`). Dort führt `CoopMenu_BackButton` über `Skirmish` zur Gefechtsauswahl. Deren Zurück-Button sendet `BackMain`.

Für die Automation die sichtbare Multiplayer-Ansicht anhand von `Show_MultiplayerSetup`, der aktiven `Show_CoopTrail*`-Ansicht und Noesis-Sichtbarkeit prüfen. Den Bestätigungsdialog und danach `Show_Frontend_Coop`, `Show_Frontend_Skirmish` und das Hauptmenü getrennt beobachten. `panelActive` und `Show_MPGameCreation` können den zuvor aktiven Lobbyzustand weiter anzeigen, obwohl der Setup-Bereich ausgeblendet ist. Vor und nach jedem Schritt Lobby-ID und sichtbare Ansicht erfassen. Der Nachweis einer geschlossenen Lobby umfasst den Wechsel der Lobby-ID auf 0.

Am 9. Dezember 2026 in Lauf `paired-dcc68f8067cf` auf beiden Rechnern mit Extender, APIShared 0.84.1 und dem Testhelfer `ba91fd78f` bestätigt. Die früheren Läufe 160 und 177 protokollierten nur die alten Flags und die wiederholten Befehle. Ihr jeweiliger sichtbarer Zustand bleibt offen. Lauf `paired-378c50b793e9` bestätigte den Rückweg am 10. Dezember 2026 auch im vollständigen eigenen Hotfix-Layout 1.0.43 mit APIShared 0.84.1 und ohne externes Fixes. Ein reiner Vanilla-Kontrolllauf steht aus. [Hotfix-Nachlauf](.work/a/paired/192/result.json) ·  [Testergebnis](.work/a/paired/182/result.json)

#### Erkenntnisse aus dem kombinierten Lauf vom 23. November 2026

- Trenne Voraussetzungen der Partie von Voraussetzungen einzelner Prüffälle. Einheiten-Resync und ESC-Neustart brauchen keine bestimmte Burgposition, keinen Graben und keinen teilbelieferten Kaufauftrag. Ein Fehler bei der Vorbereitung einer Probe soll nur davon abhängige Schritte blockieren. Fehlt ein erwarteter Zustand, bleibt diese Probe offen.
- Prüfe den normalen Spielablauf zuerst mit möglichst wenigen Schritten. Für einmalige Abnahmen sind zwei menschliche Teilnehmer mit einer kurzen manuellen Prüfliste oft schneller als ein eigens gebauter Lobby- und Weltaufbau. Vor einem weiteren Lauf mit zwei Rechnern zuerst den konkret gescheiterten Teilschritt prüfen.
- Verwende in der Lobby Spieler-IDs aus der tatsächlichen Mitgliedszuordnung, falls ein Prüffall eine feste Startposition braucht. Radarposition, Kartenmarker, Koordinate des fertigen Gebäudes und Positionsfeld der Spielerressourcen können sich unterscheiden. Auf The Jordan Valley hatte der Host im Lauf `paired-0a4fed731e28` das Burggebäude korrekt bei `(532,418)` und ein Ressourcenfeld bei `(531,421)`. Die KI-Burg stand bei `(377,280)` neben dem Marker `(376,279)`. Die Prüfung auf exakte Gleichheit mit dem Marker brach die Partie fälschlich ab.
- Ermittle die für einen Geländetest nötige Fläche auf der geladenen Karte. Prüfe Geländeart, Fläche und Belegung, teile die ausgewählten Koordinaten mit dem Client und platziere Testobjekte über die synchronisierten Spielbefehle. Prüfe die tatsächlich entstandenen Objekte. Die vom Host angelegte Grabenfläche hat keinen Bezug zur KI-Burg.
- Für einen KI-Verhaltenstest die konkrete AIV- und AIC-Datei festlegen. Prüfe im Spiel die übertragene Variante für den tatsächlichen KI-Spielerslot und vergleiche sie auf Host und Client. Für den Teilauftrag reicht weder ein passender Lordname noch ein Kaufauftrag über fünf Waffen. Der Resync muss den verlangten Zwischenstand mit Teilgutschrift tatsächlich treffen.
- Behandle Lobby-Einstellungen und Bereitmeldung als eigene Schritte. Der Host wurde zu früh vom Abgleich der Produktionsregeln blockiert. Der anschließende Lauf konnte starten, als der Host erst nach der Bereitmeldung des Clients selbst bereit meldete. Sichere beim Abbruch beide Logs und stelle die temporäre Startkonfiguration nach dem Prozessende zurück.

#### Multiplayer-Abnahme vom 06.–07. Dezember 2026

Auf dem Windows-Host und auf `LENOVO_SERP` bestanden **19 von 19 durchführbaren Prüfpunkten**. Die Abschlussläufe verwendeten APIShared 0.87.1, BugfixesAndQoL 1.0.255, Fixes 1.31.1 und zuletzt UiAcceptance 0.1.46.

- **Koop-Start und Paketabgleich.** Vanilla-Koop-Trails und in APIShared integrierte Koop-Pakete übernahmen die Hostwerte. Bei fehlender Bestätigung blieben Starts aus, gültige Wiederholungen und die automatische Folgemission starteten je einmal. Abweichende Paketregistrierungen blockierten den Start, unterschiedliche private Voreinstellungen bei identischen Mods waren zulässig. [Koop-Start](.work/a/paired/084/result.json) · [Paketabweichung](.work/a/paired/018/result.json) · [Private Voreinstellungen](.work/a/paired/041/result.json)
- **Laden und KI-Ställe.** Gespeicherte Einstellungen und beide Kompatibilitätsberichte lagen beim Laden vor. Neuversuche nach Abbruch funktionierten auch bei verspäteter Abbruchmeldung. Der Host bestimmte die Stallregel, einschließlich verweigerter Freigabe. Sofortbau, Wiederaufbau nach dem Laden und Direktneustart ergaben auf beiden PCs denselben Zustand. [Laden](.work/a/paired/028/result.json) · [Neuversuch](.work/a/paired/081/result.json) · [Wiederaufbau](.work/a/paired/089/result.json) · [Hostwert](.work/a/paired/102/result.json) · [Direktneustart](.work/a/paired/058/result.json)
- **Spielaktionen.** Pingmarker, Radarwellen, Horn und Stummschaltung funktionierten beidseitig. Belagerungsmunition, Gebäudepause, AutoSend, Flächenbau und -abriss, Grabenlinie, Torhaus-Automatik, Assassinen-Klettern, Burgvorschau und Aufgeben wurden im Spiel bestätigt. [Ping](.work/a/paired/109/result.json) · [Spielaktionen und Laufnummern](#spielaktionen-der-multiplayer-abnahme)
- **Einheitenrettung und Resync.** Stehende und bewegte Soldaten sowie bemannte Geschütze, zivile Entfernung und Grabenbefreiung bestanden. Reguläres Laden und echter Resync erhielten offene Aufträge. Ein leeres Hostarchiv verwarf alte Client-Belege. Boden- und Reiterkorrektur wurden unabhängig freigegeben. Der ursprüngliche Fixes-Belegungsfehler war bei ausgeschalteter BQoL-Rettung reproduzierbar. [Rettungsabnahme](BugfixesAndQoL/docs/TrappedUnitRescue.Acceptance.md#windows-mehrspielerabnahme-vom-07-dezember-2026)
- **KI-Belagerungszelte.** Bei ausgeschaltetem Host-Schalter akzeptierten beide PCs den vorgeschobenen Kandidaten `(466,386)`. Mit aktiver Richtungskorrektur wiesen beide denselben Kandidaten ab und bestätigten Bau und Besatzung des Ausweichzelts bei `(477,373)`. Bei einseitig fehlender Bereitschaft griff die ursprüngliche Standortwahl. Alle 31 Zeltmesspunkte des Abschlusslaufs stimmten überein. [Gegenproben](.work/a/paired/119/result.json) · [Standortvergleich](.work/a/paired/121/result.json)

Der ursprüngliche Koop-Absturz unter Linux/Proton und seine Crash-Diagnose bleiben ungeprüft. Für eigene Tests steht kein Linux-/Proton-Client zur Verfügung. Die Windows-Läufe bestimmen die Ursache des ursprünglichen Absturzes nicht. [Crash-Diagnostics-Installation](Testmods/CrashDiagnostics/Installation.txt)

Beide Spiele wurden beendet. Einstellungen, Spielstände, Plugins und Patchers wurden auf beiden PCs wiederhergestellt und geprüft. Die ausführliche ehemalige Checkliste ist im Git-Stand `60c653fe8` erhalten. [Rücksicherung](.work/a/paired/121/final-restoration.txt)

##### Spielaktionen der Multiplayer-Abnahme

Belagerungsmunition [049](.work/a/paired/049/Player.log), Gebäudepause und Torhaus-Automatik [052](.work/a/paired/052/result.json), AutoSend [041](.work/a/paired/041/result.json), Flächenabriss und Grabenlinie [040](.work/a/paired/040/result.json), Steinbruch-Flächenbau [047](.work/a/paired/047/result.json), Assassinen-Klettern [071](.work/a/paired/071/result.json), Burgvorschau [077](.work/a/paired/077/result.json) und Aufgeben [031](.work/a/paired/031/result.json).

### Native Stellen vor dem Einbau prüfen

Vor einem Hook die Bytes lesen, nicht nur Dekompilat. Python ohne Zusatzaufwand (`capstone`, `pefile`):

```python
import pefile, capstone
pe = pefile.PE(dll, fast_load=True); data = pe.get_memory_mapped_image()
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
for i in md.disasm(data[a:b], a): print(f"{i.address:06X}: {i.mnemonic} {i.op_str}")
# Sprungziele in die Hook-Spanne suchen:
for i in md.disasm(data[start:end], start):
    if i.mnemonic.startswith("j"):
        try: t = int(i.op_str, 16)
        except ValueError: continue
        if s < t < e: print(hex(i.address), "->", hex(t))
```

- **Überlappung:** Prüfen, welche anderen Hooks (auch die eigenen) in der Nähe sitzen. Ein Hook verdrängt mindestens 14 Bytes und auf ganze Befehle gerundet; ein Hook am Anfang einer Sequenz kann also die Stelle dahinter schon mit belegen. Das Laden kann in Reihenfolge A, B funktionieren und B stumm fehlschlagen lassen.
- **Stubs einzeln ausführen:** Ohne das Spiel, im Testprogramm: die echten Bytes der Stelle in ausführbaren Speicher (`VirtualAlloc`, `PAGE_EXECUTE_READWRITE`) kopieren, den Stub darüber erzeugen, mit gewählten Registern aufrufen und das Ergebnis über eine kleine Rücksprung-Sequenz sichtbar machen. Jeder Zweig bekommt eine Prüfung. Das findet Registerfehler in Sekunden, die im Spiel als seltener Absturz enden würden.

## Prüfstand und Quellen

- Am 20.10.2026 wurden die öffentlichen Signaturen gegen die echte installierte `Assembly-CSharp.dll` geprüft. Die Helferklasse oben wurde unverändert aus diesem Dokument extrahiert und erfolgreich gegen echte Spiel-/Extender-Referenzen kompiliert; Nachweis unter `.work/t/automation/001`. Das ersetzt keinen Ingame-Test. Zusätzlich wurden der installierte Enumwert `Game_Paused = 1048` und der tatsächliche IL-Lesepfad von `IsLocalPaused()` geprüft.
- Laden, Zoom und Einzelspieler-Pause sind am 20.10.2026 in den automatisierten PerfFixTest-Läufen im Spiel ausgeführt und bestätigt (siehe Praxiserkenntnisse). Die Multiplayer-Brücke ist weiterhin nur statisch geprüft. Der AutoLoadSave-Lauf vom 19.10.2026 ist davon getrennte Evidenz: [Ladelog](.work/a/autoload/002/game-smoke.log).
- Momentaufnahme der Installation bei dieser Prüfung: Unter `BepInEx/plugins` wurden `000shcdese`, `PerfFixTest_Serp` und `PerfProbe_Serp` gefunden, aber keine dort installierten AutoLoadSave-, APIShared- oder BugfixesAndQoL-Assemblies. Vor einem späteren integrierten Test die tatsächlich installierten Abhängigkeiten erneut prüfen; für diese Dokumentation wurde nichts neu installiert.
- Native SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`; Managed SHA-256: `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`. Beide stimmen am Prüftag mit dem aktuellen Baseline-Manifest überein.
- Ladecode: [AutoLoadSavePlugin.cs](Testmods/AutoLoadSave/src/AutoLoadSavePlugin.cs). Multiplayer: [Runtime](BugfixesAndQoL/src/MultiplayerGameSpeedRuntime.cs), [Transportregeln](BugfixesAndQoL/src/MultiplayerGameSpeedPolicy.cs), [Berechtigungen](BugfixesAndQoL/src/MultiplayerTimeControlPermission.cs), [Rosterprüfung](BugfixesAndQoL/src/MultiplayerTimeControlRosterPolicy.cs).
- Zoom-Modifikation: [ResolutionAwareZoomHook.cs](BugfixesAndQoL/src/ResolutionAwareZoomHook.cs), [Zoomregeln](BugfixesAndQoL/src/ResolutionAwareZoomPolicy.cs). Entpause-Veto: `CastlePlanner/src/FreeCastlePreviewRuntime.cs`, `BeforeGameAction`.
- Vanilla-Nachweise liegen im über [CURRENT.json](_inspect/CrusaderDE-Native-Baseline/CURRENT.json) bestimmten Baseline-Datensatz: `KeyManager`, `Director`, `EngineInterface`, `PerfectPixelWithZoom`, `CameraControls2D` und der native Pause-/Simulationspfad. Alle RVAs dienen hier nur dem Nachweis; Automationscode soll die öffentlichen Wrapper benutzen.
