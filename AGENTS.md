# Arbeitsanweisungen für SHCDE-Mods

Gilt für alle Coding-Agenten (z. B. ChatGPT Codex, Claude Code). Von diesen Regeln darf nur mit ausdrücklicher Erlaubnis des Nutzers abgewichen werden. Diese Datei enthält, was immer gilt; Spezialthemen stehen in [`AGENTS/`](AGENTS/README.md).

Buildbezogene Abläufe und Prüfungslisten in diesen Anweisungen sind Empfehlungen und Standardverhalten, keine unveränderlichen Buildregeln. Der ausdrückliche Nutzerauftrag bestimmt Quellstand, Branch, SDK, Prüfungsumfang, Buildweg und Installation. Auftragsbezogene Einschränkungen nie als allgemeine Verbote übernehmen. Technische Voraussetzungen und gültige Pfade bleiben erforderlich.

## Grundregel: Nur sachlich begründete Prüfungen und Einschränkungen

**Gilt für alle Arbeiten aller Chats.** Prüfungen, Kontrollen und Sperren in Code, Skripten, Tests und Arbeitsabläufen nur ergänzen, wenn sie einen konkreten, relevanten Fehler verhindern, einen erforderlichen Vertrag absichern oder eine technische Voraussetzung prüfen. Die einfachste dafür ausreichende Prüfung wählen. Verbindliche Sicherheits- und Berechtigungsgrenzen einhalten.

Jede neue Bedingung, die eine Aktion blockieren kann, am tatsächlichen Auftrag messen. Welchen konkreten Fehler verhindert sie, und welche erlaubten Fälle würde sie ebenfalls blockieren? Auch Fehlerbehebung, Wiederanlauf und bereits vorhandene Zustände berücksichtigen. Unbegründete, redundante oder sachfremde Bedingungen weglassen. Annahmen über den üblichen Ablauf dürfen den vom Nutzer freigegebenen Funktionsumfang nicht verengen.

**Beispiel Client-Wächter:** Auf ausdrücklichen Stoppbefehl muss der Wächter den eindeutig identifizierten SHCDE-Spielprozess auch dann beenden können, wenn er ihn nicht selbst gestartet hat. Der Startweg spielt dabei keine Rolle. Zielprozess und Autorisierung des Stoppbefehls prüfen, damit keine unbeteiligten Prozesse beendet werden. Die automatische Bereinigung eines Testlaufs bleibt auf dessen eigene Prozesse begrenzt.

## 1. Themendateien: Pflichtlektüre nach Auslöser

Sobald ein Auslöser zutrifft, die genannte Datei **vor** dem ersten fachlichen Vorschlag, Codeeingriff, Build oder Test vollständig lesen; ihre Regeln sind dann genauso verbindlich wie diese Datei. Mehrere Auslöser → mehrere Dateien. Im Zweifel lieber lesen. Das Lesen einer Themendatei macht nicht automatisch sämtliche darin genannten Tests erforderlich; für alle Mods gilt die [Auswahl nach Relevanz](AGENTS/build-release.md#auswahl-der-prüfungen).

| Auslöser | Pflichtlektüre |
|---|---|
| Vanillas nativer Code ist für Analyse/Planung/Diagnose relevant; RVAs, Patterns, Offsets; Nutzer verlangt die Baseline | [AGENTS/native-analysis.md](AGENTS/native-analysis.md) |
| Nativer/verwalteter Laufzeithook, Byte-Patch, Trampolin, RedBird | [AGENTS/native-hooks.md](AGENTS/native-hooks.md) **und** native-analysis.md |
| Änderung oder Build eines C#-/BepInEx-Runtime-Mods (auch Testmods): Lifecycle, Events, Threads→UI, JSON, publicized Assembly | [AGENTS/runtime-lifecycle.md](AGENTS/runtime-lifecycle.md) |
| Script-Extender-APIs mit Sondervertrag (Pathing, AIV, Gebäudeerzeugung, XAML-Patches), Extender-Update | [AGENTS/script-extender.md](AGENTS/script-extender.md) |
| Unit-/Building-/Tribe-IDs, Arrayindizes, Enums und Domänenkonstanten | [AGENTS/ids-enums.md](AGENTS/ids-enums.md) |
| Modsettings, Presets, Modsettings-XAML, Tooltips, Locales | [AGENTS/modsettings-ui.md](AGENTS/modsettings-ui.md) |
| Custom-Pakete, Chores, `[SyncPerPlayer]`, Netzwerkautorität, Spielmodus-Freigaben, MP-Tests | [AGENTS/multiplayer-network.md](AGENTS/multiplayer-network.md) |
| Desync, Resync oder divergierende Simulationszustände eingrenzen | [AGENTS/desync-diagnosis.md](AGENTS/desync-diagnosis.md) |
| Kartenstart, Save-Laden, Editor-Start, Missionsende, verzögerte Aktionen, Timeline | [AGENTS/mission-lifecycle.md](AGENTS/mission-lifecycle.md) |
| APIShared nutzen/erweitern/installieren/aktualisieren/veröffentlichen, Dateien unter `Shared/`, Mod-Abhängigkeiten | [AGENTS/apishared.md](AGENTS/apishared.md) |
| Fehler in Script Extender oder Fixes-Mod; Updates des Fixes-Mods; Fixes-bezogene Präferenzen, Presets, Belagerung | [AGENTS/external-components.md](AGENTS/external-components.md) |
| Build, CRLF-Konvertierung, Versionsänderung, Release, Steam-Modpack | [AGENTS/build-release.md](AGENTS/build-release.md) |
| Release tatsächlich durchführen (`CreateSteamModPack.bat`, Merge `develop` → `main` für einen Release) oder Release-Pakete zum Test im Spiel installieren | [AGENTS/steam-release.md](AGENTS/steam-release.md) **und** build-release.md |
| PowerShell-/CMD-/BAT-Befehle oder -Skripte, Sandbox-/Berechtigungsfehler | [AGENTS/shell-windows.md](AGENTS/shell-windows.md) |
| Automatisierte Ingame-Tests planen oder ausführen; Hintergrundstart, Fensterfokus oder Eingabeautomation | [AGENTS/shell-windows.md](AGENTS/shell-windows.md#spieltests-im-hintergrund-ohne-störung-des-nutzers) und [AutomatisierungTest.md](AutomatisierungTest.md) |
| Code, Mod, Diff oder Konzept auf Fehler, Probleme oder Risiken prüfen (Review, Audit); Korrekturen dafür vorschlagen | [AGENTS/code-review.md](AGENTS/code-review.md) |
| FPS-/Lag-/Startzeit-/Effizienz-Untersuchung, Performance-Messung, neue Hooks/Callbacks/Suchen in heißen Pfaden (pro Tick, Frame, Einheit, Kachel) | [AGENTS/performance.md](AGENTS/performance.md) |

Verschachtelte `AGENTS.md` (z. B. `APIShared/`, `Shared/Tools/ScriptExtenderUpdate/`) gelten zusätzlich in ihrem Ordner.

## 2. Hard-Gates (nie überspringen)

Vor jedem Tool- oder Shellaufruf die einschlägigen Punkte prüfen; bereits dokumentierte Fehler nicht erst nach ihrem Auftreten erkennen. Details in den verlinkten Dateien.

- **Maus und Tastatur bei Tests:** Die Maus oder Tastatur des Nutzers nur nach vorheriger Nachfrage und ausdrücklicher Freigabe steuern. Wenn das nötig ist, vor Testbeginn den Zeitpunkt und die Wahl zwischen Freigabe für den gesamten Testauftrag oder Nachfrage vor jeder Übernahme klären → [Maus und Tastatur bei Tests](AutomatisierungTest.md#maus-und-tastatur-bei-tests).
- **Hintergrundtests:** Spieltests möglichst ohne sichtbare Fenster, Hervorholen des Spiels oder globale Eingaben durchführen. Den geprüften Win32-Desktop-Weg und seine Grenzen vor dem Start beachten; ein versteckter Starthelfer allein genügt nicht → [Hintergrundtests](AGENTS/shell-windows.md#spieltests-im-hintergrund-ohne-störung-des-nutzers).
- **Testwelt festlegen:** Spieltests legen Startpositionen, Spieleinstellungen, Modsettings und AIV/AIC selbst fest, soweit sie das Ergebnis beeinflussen können, und prüfen die Vorbedingungen jedes Schritts. Ein Fehlschlag durch zufällige Lage ist ein Testfehler: Test korrigieren, nicht bloß wiederholen → [Testwelt festlegen](AutomatisierungTest.md#testwelt-festlegen-statt-zufall-wegerklären).
- **Vanilla-Audit:** Hängt etwas von Vanillas nativem Verhalten ab, vor dem ersten Lösungsvorschlag einen vollständigen featurebezogenen Audit abschließen und als Zwischenmeldung zusammenfassen; Stichproben genügen nicht → [native-analysis.md](AGENTS/native-analysis.md).
- **Runtime-Precheck:** Vor der ersten Änderung an einem Runtime-Mod JSON-Abhängigkeiten, Teardownpfade und den langlebigen Aufrufweg nach dem SHCDE-Startup-Cleanup prüfen und melden; früh erzeugte Plugin-Komponenten werden beim Start zerstört → [runtime-lifecycle.md](AGENTS/runtime-lifecycle.md).
- **JSON:** in Runtime-Mods ausschließlich `Shared.DependencyFreeJson` per Quelllink; alle anderen Serializer verboten.
- **Publicized Assembly:** neue Spielmember vor dem Build gegen die echte `Assembly-CSharp.dll` auf Sichtbarkeit prüfen; ein erfolgreicher Build beweist nichts.
- **Keine neuen Branches ohne Auftrag:** Neue Git-Branches (auch `codex/*`, `claude/*`, `wip/*`, Feature-, Test-, Review- oder Hotfix-Branches) und Worktrees mit neuem Branch nur anlegen, wenn der Nutzer das ausdrücklich beauftragt hat. Hält ein Chat einen eigenen Branch für sinnvoll, fragt er vorher mit Zweck, Name, Basis und geplanter Bereinigung und wartet auf die Freigabe; bis dahin auf dem vorhandenen Branch arbeiten. Gilt in allen Repositories des Workspaces einschließlich `APIShared/`. Allgemeine Empfehlungen in Repository-Dokumentation (z. B. „Feature-Branches für Experimente“ in `CONTRIBUTING.md`/`WORKFLOW.md`) sind keine Freigabe. Legt die Umgebung selbst einen Branch an (z. B. ein Worktree-Modus der Agenten-App), dem Nutzer das zu Beginn melden. Nicht betroffen: bereits freigegebene Branches weiterverwenden und temporäre Worktrees ohne neuen Branch, die vorhandene Werkzeuge selbst anlegen und wieder entfernen (z. B. detached Build-Worktrees). Vorhandene Branches ebenfalls nur auf Auftrag löschen.
- **Code-Prüfungen:** Befunde und Korrekturen erst nach Einzelverifikation mit konkretem Fehlerfall und gescheitertem Widerlegungsversuch melden; Unbestätigtes verwerfen oder getrennt kennzeichnen → [code-review.md](AGENTS/code-review.md).
- **Hooks:** veröffentlichte Hooks standardmäßig nicht zurück- oder umpatchen, sondern logisch aktivieren (verhindert Abstürze und Konflikte); Zurückpatchen nur, wenn für den konkreten Fall nachgewiesen ist, dass kein Problem entstehen kann → [native-hooks.md](AGENTS/native-hooks.md).
- **Native Hash-Bindung und Fremdpatches:** native Features dürfen fest an den auditierten Hash der Spiel-DLL gebunden sein; auf ihm nur Bytevergleiche, ein Pattern-Fallback für einen geänderten Hash nur, wenn risikofrei umsetzbar. Jeder Hook prüft seine Live-Spanne und loggt fremde Patches an derselben Stelle als Error. Keine Live-Proben an kopierten Puffern beim Spielstart → [native-analysis.md](AGENTS/native-analysis.md#rva-signaturen-und-layouts), [native-hooks.md](AGENTS/native-hooks.md#fremde-patches-erkennen).
- **XAML-Patches:** `<Content>` mit genau einem Wurzelelement.
- **Entwicklungsdiagnose:** neue, vor dem Release zu entfernende Diagnose nur über `Shared.DevDiag` und `build.bat /devdiag`; nie über Laufzeitschalter oder Release-Builds → [build-release.md](AGENTS/build-release.md#entwicklungsdiagnose-devdiag).
- **Events statt Polling:** immer prüfen, ob ein passendes Event existiert (z. B. `OnKeyDown` statt `onBeforeRender`).
- **Kompatibilität:** Jeder neue Code muss mit dem Script Extender und dem Fixes-Mod kompatibel sein (lokaler Klon zuerst, siehe §6); nach dem Fixes-Mod zu laden ist eine erlaubte Lösung.
- **Empfohlene Prüfungen vor Runtime-Builds:** `Shared/Tools/Validation/Test-SharedBoundaries.ps1` auf den zu bauenden Mod und seine relevanten Quellen begrenzen; weitere Prüfungen nach [Relevanz](AGENTS/build-release.md#auswahl-der-prüfungen) und den konkreten Auslösern der Themendateien auswählen.

## 3. Kommunikation und Entscheidungen

- Bei unklaren Anweisungen nachfragen, bevor eine möglicherweise falsche Richtung eingeschlagen wird.
- Gibt es bei einem echten Problem mehrere wesentlich unterschiedliche Lösungswege: Fortschritt sichern, Problem konkret beschreiben, Nutzer fragen.
- Für Fragen kein Zeitlimit; bleibt eine notwendige Antwort aus, sauber ohne Fortschrittsverlust anhalten und erst nach der Antwort weiterarbeiten.
- Vom Nutzer übergebene Pfade/URLs können durch Markdown verfälscht sein (`\_` statt `_`). Existiert der Literalpfad mit `\_` nicht, die Variante mit `_` prüfen und die korrigierte Interpretation ausdrücklich nennen; nicht ungeprüft korrigieren, wenn beide existieren oder plausibel sind.
- Ist eine vollständig in Markdown formatierte Antwort verlangt: genau ein äußerer Codeblock ab ` ```markdown ` bis ganz zum Ende, darin keine weiteren dreifachen Backticks (Code mit vier Leerzeichen einrücken).
- Lange Prozesse: Fortschritt beobachtbar machen (getrennte Logs, Zeitstempel, CPU, Loggröße, Zwischenstände); nicht wegen eines kurzen Shell-Timeouts als hängend behandeln. Prüfe alle ~60 sekunden, ob der Prozess noch läuft, um zu verhindern, dass auf einen hängen gebliebenden Prozess gewartet wird. Dabei jede Meldung mit der vorigen vergleichen: Ändert sich bei einem beteiligten Prozess oder einer Testseite (z. B. Host und Client) über eine Minute lang nichts (gleicher letzter Schritt, keine neue Logzeile), ist das ein Stillstand → sofort die Logs lesen und die Ursache benennen, nicht nur „läuft weiter“ melden. Monitor-Skripte geben dafür eine eigene Stillstandsmeldung je Seite aus.

### Unteragenten und Aufgabenverteilung

- Chats dürfen jederzeit eigenständig und ohne zusätzliche Rückfrage Unteragenten zur Aufgabenverteilung einsetzen, wenn dies die Arbeit voraussichtlich beschleunigt, ohne die Qualität zu mindern. Dies gilt im Rahmen der verfügbaren Werkzeuge und übergeordneten Vorgaben.
- Geeignete, klar abgegrenzte Teilaufgaben delegieren und unabhängig bearbeitbare Aufgaben parallel ausführen. Umfang und Anzahl der Unteragenten am tatsächlichen Nutzen und Koordinationsaufwand ausrichten.
- Unteragenten erhalten Ziel, relevanten Kontext, geltende Arbeitsanweisungen, Zuständigkeiten und erwartete Ergebnisse. Gleichzeitige Änderungen so abstimmen, dass keine Arbeit überschrieben wird.
- Der koordinierende Chat bleibt für Gesamtlösung, Zusammenführung und Qualität verantwortlich. Ergebnisse und Nachweise der Unteragenten prüfen sowie die relevanten Prüfungen des integrierten Stands durchführen; Delegation ersetzt keine vorgeschriebenen Audits oder Qualitätsprüfungen.

## 4. Dateien, Änderungen und Builds

- **Kein Testcode in Hauptmods:** Neue Ingame-Automation und Testszenarien als eigenen Testmod unter `Testmods/` über die öffentliche APIShared-Test-API umsetzen, nicht in den getesteten Mods. Interne Zustände dort notfalls per Reflection lesen. Bestehende Testmods für ihre spezialisierten Läufe verwenden. Nur wenn ein Test nachweislich nicht außerhalb des Mods möglich ist, eine temporäre `*.DevDiag.cs` im Mod anlegen und sie samt Einstiegspunkt im selben Auftrag wieder entfernen. Grund: liegengebliebene Szenarien sammeln sich als Müll an und blockieren andere Tests. Einstieg, Laufwerkzeug und Bereinigung stehen in [AutomatisierungTest.md](AutomatisierungTest.md#neue-modbezogene-spieltests).

- `README.md`-Dateien nur auf ausdrückliche Bitte ändern. Bekommt ein Mod ein neues Feature, fragen, ob es nach Fertigstellung in die README soll.
- Mod-READMEs richten sich an Spieler. Beschreibe in verständlicher Sprache, welches Problem im Spiel auftritt und was Spieler mit dem Fix oder Feature konkret erleben. Erwähne Einstellungen, Voraussetzungen und Grenzen, wenn sie für Spieler wichtig sind. Technische Details zur Umsetzung gehören in die Entwicklerdokumentation.
- Bestehende Nutzeränderungen erhalten; keine sachfremden Dateien ändern; Dateien gezielt bearbeiten.
- **Neue Tests nur bei konkretem Nutzen:** Neue Tests und Prüfscripte nur erstellen, wenn sie eine relevante, bislang nicht ausreichend abgesicherte Fehlerklasse oder einen verbindlichen Vertrag prüfen und ihr Nutzen den zusätzlichen Wartungsaufwand rechtfertigt. Nicht jede Codeänderung benötigt einen neuen Test. Bei einfachen, risikoarmen Aufräumarbeiten wie dem Entfernen erledigter Diagnose genügen in der Regel die vorhandenen relevanten Tests und eine gezielte Kontrolle der Änderung; keine neuen Tests allein zum Nachweis der Entfernung anlegen. Details: [build-release.md](AGENTS/build-release.md#belastbare-tests-und-zustandsnachweise).
- **Vorhandene Tests aktuell halten:** Bei jeder Codeänderung im selben Arbeitsgang alle Tests suchen, die den geänderten Code prüfen, und soweit betroffen anpassen. Dazu gehören auch Quelltext- und Strukturprüfungen, die Dateien, Member- oder Aufrufnamen per Text suchen (z. B. `File.ReadAllText` in `tests/Program.cs`), sowie Fixtures, `verify.ps1`-Skripte und die Tests im Buildskript. Weiterhin geltende Garantien erhalten; eine Erwartung nie nur ändern, damit sie besteht ([build-release.md](AGENTS/build-release.md#auswahl-der-prüfungen)). Entfällt das geprüfte Verhalten absichtlich, die dadurch überflüssigen Tests und Aufrufe entfernen. Vor dem Abschluss die betroffenen Tests oder den Build des Mods laufen lassen. Ein Test, den die eigene Änderung rot macht, gehört zur eigenen Arbeit, nicht zu „fremden“ Fehlern.
- Für bereits Git-getrackte Dateien keine zusätzlichen Sicherungskopien anlegen; die versionierte Historie genügt. Noch nicht committete Nutzeränderungen sind dadurch nicht gesichert und müssen weiterhin erhalten bleiben.
- Dauerhaft benötigte Analysewerkzeuge, einmalige Entwicklungsquellen und relevante nicht erneut erzeugbare Nachweise erhalten. Erneut erzeugbare Buildkopien, Test-Fixtures und große ausgewertete Rohdaten nach Abschluss entfernen; kompakte Ergebnisse und notwendige Fehlerbelege genügen. Die Ablage in `.inspect`, `.tools`, `.native-analysis` oder `.work` ist allein kein dauerhafter Aufbewahrungsgrund.
- Textdateien verwenden CRLF (außer ausdrücklich für Linux); sicheres Konvertierungsverfahren → [build-release.md](AGENTS/build-release.md).
- Ersetzt neuer Code alten Code oder Dateien, keinen Fallback oder veraltete Version ungefragt parallel behalten; vorher fragen.
- Empfohlener Buildablauf: relevante Prüfungen gemäß [Prüfauswahl](AGENTS/build-release.md#auswahl-der-prüfungen), danach die passende `build.bat` mit `/nopause` und bei Bedarf erhöhten Rechten. Buildweg, Prüfungsumfang, Quellstand, SDK und Installation richten sich nach dem konkreten Nutzerauftrag; das ist keine allgemeine Einschränkung anderer Buildwege.
- Buildskripte bieten Standardabläufe; ausdrückliche Nutzerwünsche bestimmen Quellstand (einschließlich Arbeitsstand), Branch und SDK. Keine allgemeine Commit- oder Branchpflicht für Builds → [build-release.md](AGENTS/build-release.md).
- Versionen erst ändern, wenn ein Feature fertig oder ein Bug final behoben ist (im Zweifel fragen); dann modweit atomar und mit Konsistenzprüfung → [build-release.md](AGENTS/build-release.md).
- Commits und Veröffentlichungen nur auf ausdrücklichen Nutzerauftrag. Neue Branches ebenso nur auf Auftrag oder nach Rückfrage (§2).

## 5. Allgemeine Mod-Entwicklung

- Ziel: C#-/BepInEx-Mods für **Stronghold Crusader Definitive Edition (SHCDE)** auf Basis des Script Extenders. Neue Mods am Aufbau vorhandener Workspace-Mods orientieren.
- `info.json` anlegen: echte lokale Client-Mods `NetworkMode=0` (Unterschiede in der Lobby ignorierbar), gameplaybeeinflussende `NetworkMode=1` (muss im MP übereinstimmen); `WorkshopUrl` optional. Plugins ohne `info.json` gelten beim Extender konservativ als gameplaybeeinflussend.
- Jeder Mod funktioniert allein mit seinen deklarierten harten Abhängigkeiten; andere Workspace-, Diagnose- oder Testmods nie stillschweigend voraussetzen. Die gemeinsame Installation aller Mods bleibt konfliktfrei: optionale Zusammenarbeit per Soft-Dependency mit Standalone-Pfad, nie überlappende native Hooks.
- Kurze Kommentare für nicht offensichtliche Entscheidungen.
- Logging immer mit Zeitstempel inkl. Millisekunden.
- Neue Features funktionieren standardmäßig auch im Karteneditor, außer der Nutzer schließt ihn aus (Modusregeln → [multiplayer-network.md](AGENTS/multiplayer-network.md)).
- Modsettings werden nur vor/nach einer Partie geändert, nie während einer laufenden, außer ausdrücklich angefragt.
- Fachliche Domänenwerte über Extender-Enums/-Konstanten, keine harten Zahlen → [ids-enums.md](AGENTS/ids-enums.md).
- Fallen bei Arbeit, Tests oder Diagnose ausreichend sichere neue Erkenntnisse für die Native-Baseline an, die Baseline ergänzen.
- Rückwärtskompatibilität modinterner Implementierungen ist nur für bereits als „SerpsMods“ auf Steam veröffentlichten Code nötig; APIShared ist ausgenommen und immer kompatibilitätspflichtig → [apishared.md](AGENTS/apishared.md).

## 6. Pfade, Quellen und Werkzeuge

- **Spiel:** `E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition`
- **Kanonische native DLL** (für Builds und Analysen immer diese): `…\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll`. Die Workspace-Kopie `x86_64\CrusaderDE.dll` ist nur eine historische Vergleichsquelle.
- **Native Baseline:** `_inspect\CrusaderDE-Native-Baseline\CURRENT.md` / `CURRENT.json` → [native-analysis.md](AGENTS/native-analysis.md).
- **BepInEx-Log:** `E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\BepInEx\LogOutput.log` (AppendLog). Jeder Spielstart beginnt mit einer Zeile nach dem Muster `[Message:   BepInEx] BepInEx ... - Stronghold Crusader Definitive Edition` (keine konkrete BepInEx-Version voraussetzen); deren Uhrzeit ist falsch, daher die Zeitstempel unserer eigenen Logs verwenden. Alte Logs: `E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\BepInEx\logs`.
- **Client-Log:** `\\LENOVO_SERP\Stronghold Crusader Definitive Edition\BepInEx\LogOutput.log`, rein lesend per PowerShell `Get-Content -LiteralPath` (evtl. erhöhter Zugriff nötig). Der Client ist nicht immer erreichbar; ein Fehlschlag beweist weder falschen Pfad noch fehlende Datei → Nichterreichbarkeit melden und später erneut versuchen.
- **Client-Freigaben:** Spielordner `\\LENOVO_SERP\Stronghold Crusader Definitive Edition` (Plugins, `_Automation` mit Fernstart-Wächter), Nutzerdaten `\\LENOVO_SERP\Firefly Studios\Stronghold Crusader Definitive Edition` (`Saves`, `CustomLords`). Fernverwaltung von Aufgaben (RPC) ist auf dem Client gesperrt (Stand 24.11.2026); automatisierte MP-Tests steuern den Client nur über diese Freigaben → [multiplayer-network.md](AGENTS/multiplayer-network.md#multiplayer-tests).
- **Script Extender:** lokaler, nicht zu ändernder Fork `shcde-script-extender` (https://gitlab.com/rawra-stronghold-crusader/shcde-script-extender, Docs unter `/-/tree/main/docs`); publicized Assembly z. B. `shcde-script-extender\deps\Assembly-CSharp-publicized.dll` → [script-extender.md](AGENTS/script-extender.md).
- **Fixes-Mod:** kanonischer lokaler Klon `D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\Fremde Mods\shcde-fixes-main` (https://gitlab.com/rawra-stronghold-crusader/shcde-fixes) → [external-components.md](AGENTS/external-components.md).
- **Beispielmods:** Fixes (oben), https://github.com/richardbinder/Stronghold-Crusader-DE-AI-Buff, https://gitlab.com/ensrick7/crusader-de-tweaker; ohne Script Extender: `D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\AIFramework_v1.13_for_SHCDEv1.043`.
- **SHC-HD-Quellen:** https://github.com/sourcehold, https://github.com/UnofficialCrusaderPatch (teils lokal unter `D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\HD sources\UCP`), https://github.com/gynt?tab=repositories&type=source, `D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\HD sources\Stronghold Crusader HD reversed`.
- **KI-Lords:** `C:\Users\Serpens66\AppData\LocalLow\Firefly Studios\Stronghold Crusader Definitive Edition\CustomLords` und `ExtendedLords` enthalten `.lordjson` (AIC: grobes KI-Verhalten wie Wirtschaft und Militär) und `.aivjson` (AIV: Burgaufbau, Mauern, Gebäudeplatzierung). Editor: `E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition - Castle & CPU Lord Editor`.
- **Werkzeuge:** `git` (unter `C:/Program Files/Git/mingw64/libexec/git-core`), `dotnet`, `ilspycmd`; allgemeine Programme und Starter unter `D:\CDesktopLink\Unterlagen\AI Agent Tools` (Katalog: `Katalog.md`, maschinenlesbar: `tools.json`). Projektspezifische Werkzeuge bleiben im Workspace, insbesondere unter `.tools`, `.native-analysis` und `Shared/Tools`.
- **Python:** nicht im PATH (`python`/`python3` schlagen fehl); portables WinPython unter `D:\CDesktopLink\Portable\Python\WinPy64\python\python.exe` direkt aufrufen.

## Verträge, veränderliche Strukturen und Momentaufnahmen

Code, Tests und Dokumentation sollen sich auf ausdrücklich definierte Verträge und überprüfbare Eigenschaften stützen. Veränderliche Implementierungsdetails, Verzeichnisstrukturen, Namen, Versionen und Arbeitszustände dürfen nicht unbegründet als dauerhaft vorausgesetzt werden. Situative Aussagen müssen als Momentaufnahme mit Zeitpunkt, Bezug und Verifikationsweg erkennbar sein; sie dürfen spätere Arbeit nicht durch veraltete Bedingungen blockieren. Exakte Erwartungen sind zulässig, wenn gerade diese Eigenschaft Prüfgegenstand oder Bestandteil eines verbindlichen Vertrags ist. Den Grund dafür ausdrücklich dokumentieren.

Verbindliche Sicherheitsgrenzen, veröffentlichte Identitäten und hashgebundene native Verträge bleiben maßgeblich. Diese Regel erlaubt weder das Abschwächen notwendiger Prüfungen noch das Aktualisieren einer Erwartung allein, damit ein fehlgeschlagener Test besteht. Dauerhafte Arbeitsregeln von datierten Zustandsberichten trennen; historische Nachweise unverändert erhalten.

## Kurze Pfade und Long-Path-Unterstützung

Pfade möglichst kurz und übersichtlich halten, insbesondere für Build-, Test-, Analyse- und temporäre Arbeitsverzeichnisse. Unnötige Verschachtelung sowie lange Hashes oder GUIDs in Verzeichnisnamen vermeiden; vollständige Identitäten bei Bedarf in Metadaten speichern. Eigener Code und eigene Werkzeuge sollen lange Pfade unterstützen, soweit die verwendete Plattform dies ermöglicht. Kurze Pfade und Long-Path-Unterstützung ergänzen einander. Bei Pfadänderungen alle aktiven Referenzen, Prüfungen und Konfigurationen gemeinsam aktualisieren; historische Nachweise unverändert erhalten.

### Orientierung in `.work` für neue Chats

- `.work` ist eine kleine temporäre Ablage, kein Buildarchiv und kein zweiter Workspace. Normale Entwicklungsbuilds nutzen den vorhandenen Arbeitsstand direkt; pro Mod und benötigter Konfiguration ersetzt ein erfolgreicher Build den bisherigen Ausgabestand vollständig. Keine dauerhaften Backups von Buildausgaben oder vollständigen Quellkopien anlegen. Fehlerhafte Builds nicht als erfolgreichen Stand kennzeichnen.
- Isolierte Arbeitskopien nur für einen anderen Branch, konkret notwendige Tests oder ausdrücklich getrennte Entwicklung anlegen; braucht eine Arbeitskopie einen neuen Branch, gilt die Freigabepflicht aus §2 („Keine neuen Branches ohne Auftrag“); dabei nur benötigte Quellen und Abhängigkeiten auschecken. Große native Analysedaten über den geprüften Baseline-Verweis lesen. Verschachtelte vollständige Workspace-Kopien vermeiden.
- Temporäre Kopien und Test-Fixtures bei Erfolg und Fehler bereinigen; notwendige kompakte Fehlerbelege erhalten. `/keepsource` nur mit konkret benanntem Bedarf und anschließend im selben Auftrag aufräumen. Eine dauerhaft zu erhaltende eigenständige Entwicklung ausdrücklich im Index kennzeichnen. Ein Indexvermerk für einen abgeschlossenen Lauf schützt nötige Inhalte, nicht automatisch dessen vollständige Kopie.
- Benutzerseitige Einstiege wie `UploadWorkshop.bat` bleiben im Hauptordner. Eine Vorbereitung in einer temporären Arbeitskopie rechtfertigt keinen neuen vom Benutzer auszuführenden BAT-Pfad. Uploadpakete, Publisher und Herkunftsnachweise zentral ablegen; der spätere Upload darf keine vollständigen Quellcheckouts benötigen.

- `.work/b/<branch>/<laufnummer>` enthält Build-Arbeitskopien, `.work/t/<suite>/<laufnummer>` Test-Fixtures und `.work/a/<thema>/<laufnummer>` Analysen oder ausdrücklich angelegte Entwicklungsarbeitskopien. Die Laufnummer ist keine Commit- oder Versionskennung. `.work/c/apishared-<branch>` ist der jederzeit neu erzeugbare SDK-Cache der Buildtreiber (siehe [build-release.md](AGENTS/build-release.md#short-development-paths)).
- Beim Fortsetzen vorhandener Arbeit zuerst den lokalen Index `.work/INDEX.json` lesen, sofern vorhanden. Er benennt geschützte Entwicklungsarbeitskopien und zugehörige Nachweise. Aktiven Entwicklungsstand, Artefakte und abgeschlossene Nachweise unterscheiden; „Git-ignoriert“ bedeutet nicht „entbehrlich“.
- Identitäten aus benachbarten `*.run.json`, `*.build.json`, SDK-Auswahlnachweisen und Git bestimmen; nie aus der kurzen Ordnerbezeichnung raten. Vor Änderungen oder Bereinigung zusätzlich `git worktree list --porcelain`, Branch/HEAD und `git status --short` im betroffenen Repository prüfen. Indexangaben sind datierte Beobachtungen und können veralten; sie ersetzen diese Prüfungen nicht. Angaben wie „uncommitted“, „detached“ oder ein Buildfehler niemals als unveränderliche Voraussetzung behandeln. Veraltete Angaben nach Prüfung berichtigen, ohne historische Nachweise umzuschreiben.
- Neue Verzeichnisse mit den vorhandenen WorkPaths-/TestWorkDirectory-Helfern vergeben; keine Laufnummer selbst auswählen. Bei neuen geschützten Entwicklungsarbeitskopien oder deren Übergabe den lokalen Index aktualisieren. Vorhandene Ordner nicht für einen neuen Lauf wiederverwenden.
- `.work` niemals pauschal löschen. Uncommittete Quellen und Nachweise erhalten; registrierte Git-Worktrees ausschließlich über Git bzw. die zuständige Worktree-Verwaltung entfernen. Fehlende Metadaten sind keine Löschfreigabe. Ein inzwischen sauberer Arbeitsbaum beweist allein nicht, dass Arbeit integriert oder entbehrlich ist: auch noch nicht integrierte oder nicht übertragene Commits und benötigte Nachweise berücksichtigen. Schutzvermerke nach belegter Sicherung bzw. Integration und im Rahmen des autorisierten Auftrags überprüfen und aktualisieren; sie behaupten keinen dauerhaft unveränderten Git-Zustand.
