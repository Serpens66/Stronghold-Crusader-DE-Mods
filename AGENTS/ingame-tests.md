# Spieltests für neue Chats

Lies auch [AutomatisierungTest.md](../AutomatisierungTest.md), insbesondere die Regeln zu Eingaben, Hintergrunddesktop, Testwelt und Wiederherstellung. Führe die folgenden Befehle im Workspace-Root aus.

## Erster Check im Workspace

Vor einem Spieltest mit dem lokalen SDK zuerst `.\Tests.ps1 doctor -Json` aufrufen. Das prüft den Katalog, die Paketversion, Runtime, Content und Bootstrap sowie den APIShared-Buildnachweis für den aktuellen Arbeitsstand. Die Ausgabe enthält offene Reservierungen. Diese Prüfung startet kein Spiel und bestätigt weder Steam noch Client, Karte oder Modlayout.

Fehlt das lokale Paket, ist es gemischt oder passt der Buildnachweis nicht mehr zu den Quellen, zuerst prüfen, ob APIShared gerade gebaut wird. Andernfalls im Workspace-Root ausführen.

```powershell
.\APIShared\build.bat /workspace /tests:full /nopause /noinstall
.\Tests.ps1 doctor -Json
```

Der Paketbau erzeugt DLLs und Manifest zusammen. Keine einzelnen DLLs in das SDK kopieren oder Prüfsummen von Hand anpassen. Direkte Projekt- und Unit-Test-Builds schreiben separat nach bin. Für die bewusste Auswahl eines anderen vorbereiteten Pakets bei doctor, build und run dasselbe -ApiRoot mit dem externen BepInEx-Ordner verwenden. Bei externen Paketen wird die Integrität der zusammengehörigen Dateien geprüft. Die Übereinstimmung mit den lokalen APIShared-Quellen ist dann kein Prüfziel.

## Finden und vorbereiten

```powershell
.\Tests.ps1 list -Mod Spectator
.\Tests.ps1 show -Test SP-mod-keybind-options -Json
.\Tests.ps1 validate -Suite UiAcceptance
.\Tests.ps1 build -Test SP-mod-keybind-options
.\Tests.ps1 run -Test SP-mod-keybind-options -DryRun
```

Der Katalog liest die lokalen `Testmods/*/suite.json`. IDs gelten workspaceweit ohne Unterscheidung der Großschreibung. `list -Mod` durchsucht Namen, IDs und deklarierte Mods. Suche ergänzend nach Aktionen und Szenariotext, weil alte Dateien Abhängigkeiten teilweise nur im Code nennen. `show` liefert Pfade, erkannte Fixtures und benötigte Module. `validate` prüft alle Einträge und vergleicht Szenarien und direkte C#-Registrierungen mit den Manifesten. Rechner- und Spielvoraussetzungen separat prüfen.

| Art | Zuständigkeit und Einstieg |
|---|---|
| framework | Szenario bei seinem Prüfziel ablegen. Das Framework lädt nur benötigte Module. Bau über Tests.ps1. |
| api | Eigenes BepInEx-Plugin mit öffentlicher APIShared-Automation. Tests.ps1 build erstellt das isolierte Paket unter obj/TestPackage. Danach über die Test-ID starten. |
| tool | Spezialwerkzeug, Probe oder Testdaten. Die im Katalog genannte Vorbereitung gilt. Kein automatischer Spielstart über run. |

Der [Migrationsnachweis](../Shared/Tools/Automation/Migration.psv) ist eine historische Zuordnung. Für neue Fälle genügt das Manifest der eigenen Suite. Allgemeine Bedienung, Tastaturbelegung und Optionen gehören zu UiAcceptance. Die Spectator-Leiste gehört zu SpectatorAcceptance, auch wenn sie über Noesis geprüft wird. Ein Paarlauf gehört zum getesteten Fachgebiet, sofern er keinen allgemeinen Mehrspielervertrag prüft.

## Starten und beobachten

Ein externes Plugin-Verzeichnis mit `000shcdese` und allen für den Fall benötigten Produktionsmods vorbereiten. Keine Verknüpfungen, alten Testpakete oder eigene Framework-Kopie hineinlegen. Die passende Karte, Spielstände, Startplätze, Lords und Einstellungen vorab prüfen. Standard für Testbuild und Lauf ist APIShared/BepInEx. Beim Bearbeiten eines Produktionsmods dessen Arbeitsstand separat mit demselben SDK und ohne Installation bauen. Tests.ps1 build kompiliert nur die Testprojekte. Bei den Workspace-Buildtreibern mit Branch-Auswahl wählt /workspace /apishared:dev /nopause /noinstall den lokalen Arbeitsstand und das lokale SDK. Vor dem Kopieren den tatsächlichen Ausgabeordner des Mods prüfen.

Für einen ersten UI-Test reichen der Script Extender und das automatisch ergänzte Framework mit APIShared. Bei einem Modtest zusätzlich die frisch gebauten Produktionspakete und Abhängigkeiten jeweils als eigene Unterordner in $layout kopieren. Ein Beispiel für Spectator steht als Kommentar im Ablauf. Die erzeugte Kopie bis zum Abschluss der Serie unverändert behalten und danach gemäß den Regeln für .work bereinigen.

```powershell
. ./Shared/Tools/Paths/WorkPaths.ps1
$layout = New-ShortWorkDirectory -Root $PWD -Kind t -Name sdkcheck
$game = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition'
Copy-Item -Recurse -LiteralPath (Join-Path $game 'BepInEx/plugins/000shcdese') -Destination $layout
# Für SP-11-tooltip-sizing zusätzlich das geprüfte Modpaket und den Save test_dustynoattack.sav bereitstellen.
# Copy-Item -Recurse -LiteralPath .\Spectator\BepInEx\plugins\Spectator_Serp -Destination $layout
.\Tests.ps1 build -Test SP-mod-keybind-options
.\Tests.ps1 run -Test SP-mod-keybind-options -PluginLayout $layout -DryRun
.\Tests.ps1 run -Test SP-mod-keybind-options -PluginLayout $layout
```

Bei einem wartenden Auftrag die zurückgegebene ID in $id übernehmen. Nur bei gewünschtem Abbruch cancel aufrufen.

```powershell
.\Tests.ps1 status -Json
.\Tests.ps1 wait -Job $id -Seconds 30
.\Tests.ps1 status -Job $id
# .\Tests.ps1 cancel -Job $id
```

Eine Serie mit `-Test 'ID1,ID2'` oder `-Suite Name -Role sp` bzw. `-Role host` hat ein gemeinsames Layout und eine Reservierung. Nur zusammenpassende Fixtures kombinieren. Entwürfe, deren Abhängigkeiten und manuelle Fälle sind von automatischen Suite-Läufen ausgenommen. Ein Fehler stoppt die Serie. Das Ergebnis des Einzeltests steht in runner.log und im jeweiligen Laufordner unter dem ausgegebenen evidence-Pfad. Prüfe für Framework-Fälle die passende ACCEPT-SUMMARY, für API-Fälle das Ergebnis der Run-ID und immer die Rücksicherung.

- Bei freier Installation läuft der Auftrag direkt. Bei `waiting` die ID speichern und als auftraggebender Chat wiederholt wait aufrufen. Ein Aufruf wartet bis zu 90 Sekunden auf die Zuteilung und führt danach den ganzen Auftrag aus. Nach 120 Sekunden ohne Erneuerung verfällt der Warteplatz. Statusabfragen verlängern ihn nicht.
- Nur bewusst unabhängige Aufträge mit `-Detached` einreichen. Ein eigener Prozess übernimmt das Warten und Ausführen. Ergebnis über status abrufen.
- cancel entfernt wartende Aufträge sofort. Bei einer laufenden Serie stoppt es vor dem nächsten Spielstart. Die laufende Rücksicherung immer abwarten.
- Bei `recovery` keine neue Installation starten. Laufprotokoll, Prozesszustand und SerpAutomationRollback bzw. SerpSeriesRollback prüfen. Bei MP auch den Client und die Sitzungsdateien kontrollieren. Originaldateien anhand der Sicherungen wiederherstellen und mit Inventar und Hashes vergleichen. Sicherungen niemals zur Entsperrung löschen. Nach belegter Wiederherstellung im evidence-Ordner eine JSON-Datei mit job, verified (Liste der geprüften Ressourcen aus status) und evidence (konkreter Prüfnachweis) schreiben. `Tests.ps1 recover -Job $id -Proof $datei` kontrolliert Mutex, lokales Spiel und offene Sicherungen. Die Bestätigung ersetzt keinen Hashvergleich. Der abgebrochene Test bleibt fehlgeschlagen.

## Ergänzen oder verwerfen

Behalte reproduzierbare Regressionen, wiederkehrende Abnahmen und wertvolle Grenzfälle dauerhaft. Einmalige Beobachtungen, Varianten ohne zusätzliche Aussage und Diagnosecode nach Auswertung entfernen. Abhängigkeiten in Entwürfen, dynamische Generatoren und manuelle Abläufe vor dem Löschen prüfen. Ein fehlender Texttreffer allein belegt keine Stilllegung.

**Vorlage für JSON und temporären Versuch.** Für einen einmaligen Versuch ein neues Verzeichnis erzeugen und nur über -Extra einbinden. Für einen dauerhaften Fall den Testeintrag in die passende Suite übernehmen.

```powershell
. ./Shared/Tools/Paths/WorkPaths.ps1
$dir = New-ShortWorkDirectory -Root $PWD -Kind t -Name menucheck
[void][IO.Directory]::CreateDirectory((Join-Path $dir 'scenarios'))
[IO.File]::WriteAllText((Join-Path $dir 'suite.json'), '{"suite":"MenuCheck","kind":"framework","actions":[],"tests":[{"id":"SP-menu-check","role":"sp"}]}')
[IO.File]::WriteAllText((Join-Path $dir 'scenarios/SP-menu-check.json'), '{"enabled":true,"series":"SP-menu-check","role":"sp","quitWhenDone":true,"steps":[{"id":"menu","do":"WaitMainMenu","timeoutMs":180000,"stopOnFail":true}]}')
.\Tests.ps1 validate -Extra $dir -Suite MenuCheck
.\Tests.ps1 run -Extra $dir -Test SP-menu-check -DryRun
```

**Fachmodul.** Erst nach vorhandenen Aktionen suchen. Bei neuer Fachlogik die lokale csproj wie [UiAcceptance](../Testmods/UiAcceptance/UiAcceptance.csproj) einrichten. AssemblyName und Ordner entsprechen dem Suitenamen. Abhängige Module in modules und als Projektverweise angeben. Den Aktionsnamen lokal unter actions und im Modul registrieren. Die Aktion muss eine überprüfbare Bedingung enthalten.

```csharp
namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            Runner.Register("Example.Assert", ExampleChecks.Assert);
        }
    }
}
```

Der Handler erhält Step und liefert IEnumerable<Wait>. Für fachliche Fehler Runner.Require verwenden. Nur nachweislich fachübergreifende technische Aktionen in die Basis übernehmen.

**Eigenständiger C#-Test.** Bei eigenem Startvertrag [AutoTradeTest](../Testmods/AutoTradeTest/src/Plugin.cs) als Vorlage für Awake, Prüfung der eigenen Anforderungsdatei, WhenReady, erneute Prüfung der Run-ID und Automation.Start verwenden. Nur den Lebenszyklus übernehmen. Das fachliche Szenario und seine Voraussetzungen selbst definieren. Beispielmanifest für einen eigenen Plugin-Ordner ExampleTest mit der Anforderung check folgt hier.

```json
{"suite":"ExampleTest","kind":"api","guid":"ExampleTest_Serp","tests":[{"id":"ExampleTest.check","scenario":"check","role":"sp"}]}
```

Die [Offline-Tests](../Shared/Tools/Automation/test_ingame_system.py) und Test-InGameTestTransaction.ps1 prüfen Katalog, Queue und Dateitransaktionen ohne Spielstart. Spielunabhängige Unit-Tests behalten ihre eigenen Runner.
