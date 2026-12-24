# Builds, CRLF, Versionen und Releases

**Lesen, wenn:** ein Mod gebaut, eine Version geändert, Textdateien nach CRLF konvertiert, Hashprüfungen in Treibern geschrieben oder ein Release/Steam-Modpack vorbereitet wird. PowerShell-Aufrufdetails: [shell-windows.md](shell-windows.md). Gilt zusätzlich zur Root-`AGENTS.md`.

Buildbezogene Abläufe und Prüfungslisten in diesen Anweisungen sind Empfehlungen und Standardverhalten, keine unveränderlichen Buildregeln. Der ausdrückliche Nutzerauftrag bestimmt Quellstand, Branch, SDK, Prüfungsumfang, Buildweg und Installation. Auftragsbezogene Einschränkungen nie als allgemeine Verbote übernehmen. Technische Voraussetzungen und gültige Pfade bleiben erforderlich.

## Modpack-Branches

- Im Modpack-Repository ist `main` der releasefertige Stand; aktive und noch nicht releasefertige Arbeit gehört nach `develop`. Der normale Entwicklungs-Workspace bleibt auf `develop`.
- Release-Fixes auf `main` nur gezielt übernehmen und prüfen; danach nach `develop` zurückführen. Fertige Entwicklung regulär nach `main` mergen. Bestehende Release-Tags und veröffentlichte Historie nicht verschieben.
- APIShared bleibt ein unabhängiges Repository mit eigenem Branch-Workflow. Beide Modpack-Branches ignorieren dessen lokalen Checkout und enthalten keinen APIShared-Gitlink. Releases verwenden den festgehaltenen öffentlichen APIShared-`main`-Stand.

## Auswahl der Prüfungen

Allgemeine Richtlinie: [Auswahl der Prüfungen](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/reviews-und-pruefungen.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich.

SHCDE: `Test-SharedBoundaries.ps1` mit `-ModDirectory <Modpfad>` begrenzen. Eine unveränderte APIShared-Referenz oder gemeinsame Installation allein begründet keinen Gesamttest. Die konkreten Auslöser der Modsettings-/UI-, Runtime- und Release-Themendateien bleiben maßgeblich.

## Belastbare Tests und Zustandsnachweise

Allgemeine Richtlinie: [Tests und Zustandsnachweise](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/reviews-und-pruefungen.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich. SHCDE-SDK-, Spiel- und Compilerreferenzen richten sich nach dem gewählten Buildstand. Für reine Diagnosebereinigung vorhandene relevante Tests nutzen und überflüssige Testaufrufe mit entfernen.

## Build-Ablauf

- Wird APIShared installiert oder aktualisiert, müssen dessen Dateien unter `BepInEx/plugins` und `BepInEx/patchers` gemeinsam aus demselben gewählten Build beziehungsweise Paket aktualisiert werden; siehe [APIShared nutzen](apishared.md#apishared-nutzen).
- Nach dem Erstellen oder Ändern eines Mods empfohlen: zunächst die nach der [Prüfauswahl](#auswahl-der-prüfungen) relevanten Prüfungen und Codekontrollen abschließen (z. B. modbezogene Shared-Boundary- und Abhängigkeitsprüfungen, mod-eigene `verify.ps1`, bei betroffenen Modsettings-/UI-Funktionen die einschlägigen Tests aus [modsettings-ui.md](modsettings-ui.md)), damit unnötige Rebuilds entfallen; der Nutzer kann einen anderen Prüfungsumfang wählen.
- Danach einmal die passende `build.bat` direkt mit erhöhten Rechten (bzw. außerhalb der Sandbox) und `/nopause` gemäß der Nutzerwahl ausführen. Standardmäßig übernimmt `build.bat` Build und Installation; andere ausdrücklich gewünschte Buildwege sind zulässig. Nach Codeänderungen ist ein erneuter Lauf erlaubt.

## Buildstand und SDK: Nutzerwahl vor Standard

- Ausdrückliche Nutzerwünsche bestimmen Quellstand (auch uncommittierter Arbeitsstand), Branch und SDK. Es gibt keine allgemeine Pflicht, vor einem Build zu committen, eine bestimmte Branch zu wählen oder ausschließlich deren letzten Commit zu bauen.
- Die vorhandenen Branchmenüs, Commit-Worktrees und zugehörigen SDK-Auswahlen in `build.bat` sind Standardabläufe für Aufrufe ohne abweichenden Nutzerauftrag. Sie sind keine Einschränkung ausdrücklich gewünschter Arbeitsstand- oder SDK-Builds. Fehlt dafür ein expliziter Treiberweg, ihn gezielt ergänzen; keine interne Release-Pinningvariable als versteckte Umgehung verwenden.
- Ohne abweichenden Auftrag bleiben vorhandene Release-Pins, Installationsvarianten und Bereinigungsgrenzen der Treiber erhalten. Ein gewählter Buildstand autorisiert weder Commits noch Branchwechsel, Stash, Reset oder eine Veröffentlichung.
- Unverändert verlangte SDKs und installierte Abhängigkeiten vor/nach dem Build prüfen und weder neu bauen noch ersetzen. Prüfungen sind der empfohlene Standard; technische Installationsfehler sind vom gewählten Quellstand unabhängig.

## CRLF

Allgemeine Richtlinie: [Pfade und Textdateien](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/dateien-und-arbeitsstaende.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich. und [sichere Windows-Textbearbeitung](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Programmhinweise/powershell-cmd.md>) beachten. In diesem Workspace verwenden betroffene Windows-Textdateien CRLF, außer ein konkreter Linux-/Formatvertrag verlangt LF. Vor relevanten Builds gezielt prüfen.

## Entwicklungsdiagnose (DEVDIAG)

- Zweck: Entwicklungsdiagnosen bleiben im Quellbaum und sind ausschließlich im eigenen Diagnose-Build enthalten; normale Builds einschließlich `main` schließen ihre Arbeit beim Kompilieren aus. Messpunkte über `Shared.DevDiag` (`Shared/Runtime/Diagnostics/DevDiag.cs`); größere Implementierungen in `*.DevDiag.cs` oder vollständig mit `#if SERP_DEVDIAG` abgrenzen, einschließlich Vorbereitungen, Feldern, Subscriptions und Diagnosekonfiguration. Laufzeitschalter ersetzen die Buildgrenze nicht. Dauerhafte Supportdiagnosen, Fehlerwarnungen und öffentliche APIShared-Beobachter sind davon getrennt und bleiben nach ihrem Vertrag verfügbar.
- Alle `DevDiag`-Methoden sind `[Conditional("SERP_DEVDIAG")]`: ohne Symbol entfernt der Compiler Aufruf und Argumentauswertung; Call-Sites brauchen kein `#if`. Größere Diagnoseblöcke liegen in `src/**/*.DevDiag.cs` und werden nur mit Symbol kompiliert; funktionale Klassen binden sie über `partial void Diag…(…)`-Deklarationen an, deren Implementierung im `*.DevDiag.cs`-Teil liegt (ohne ihn entfernt der Compiler Aufrufe samt Argumenten). Nach dem Löschen der `*.DevDiag.cs`-Dateien auch die dann wirkungslosen `Diag…`-Deklarationen und -Aufrufe entfernen; die Inventur listet sie. Projekte mit Messpunkten verlinken `Shared/Runtime/Diagnostics/DevDiag.cs` ausdrücklich im csproj (wie `DebugLogHelper.cs`), damit auch csproj-lesende Quellprüfungen ihn sehen.
- Aktivierung nur ausdrücklich per `build.bat /devdiag` (setzt `SHCDE_DEVDIAG=1` nur für diesen Build; eine geerbte Variable wird verworfen). Für `main` verboten. Ausgabe: gedrosselte `DEVDIAG perf:`-Zeilen mit ms-Zeitstempel, nach `DevDiag.Attach(log)`.
- Sperren prüfen das erzeugte Artefakt: Eine DEVDIAG-Assembly trägt `AssemblyMetadata("SerpDevDiagnostics","true")` und `Shared.DevDiagRuntime`; `Release-Mod.ps1` und `Create-SteamModPack.ps1` brechen dann ab (`Assert-NoDevDiagnosticAssemblies`). Diagnosequellen sind auf allen Branches zulässig und blockieren einen normalen `main`-Build nicht. Inventur: `Shared/Tools/Validation/Test-DevDiagnostics.ps1 -ModDirectory <Mod>`; sie ist keine Entfernungsliste. `Test-DevDiagnosticsGate.ps1` prüft normale und Diagnose-Fixtures einschließlich Argumentauswertung, Partial-Aufrufen und der Binärsperre.
- Wiederverwendbare Diagnosequellen (Messpunkte) dürfen nach einer Untersuchung erhalten bleiben; ihre Entfernung ist keine Releasevoraussetzung. Ingame-Testszenarien gehören nicht dazu: sie liegen in eigenen Testmods unter `Testmods/`, und ein ausnahmsweise im Hauptmod angelegtes Szenario wird im selben Auftrag entfernt ([AutomatisierungTest.md](../AutomatisierungTest.md#neue-modbezogene-spieltests)). Veraltete Diagnose bei Bedarf gezielt bereinigen. DEVDIAG-Artefakte nie als normalen Build oder Release weitergeben.

## Hashprüfungen in Treibern

- Kritische Datei-/Paket-Hashprüfungen in Build-/Release-Treibern nutzen die vorhandenen gemeinsamen .NET-SHA-256-Helfer statt `Get-FileHash` (Verfügbarkeit/Modulauflösung nicht vorausgesetzt). Streams und Hashobjekte zuverlässig freigeben; bei Fehlern abbrechen, nie überspringen oder schwächer vergleichen.

## Temporäre Ausgaben und lokale Releasearchive

- Compilerverzeichnisse (`bin`, `obj`) und simulierte Testdaten sind erneut erzeugbar. Tests räumen eigene Fixtures bei Erfolg und Fehler auf; nach abgeschlossenen Untersuchungen kompakte Ergebnisse und notwendige Fehlerbelege statt vollständiger Compiler- oder Fixturebäume behalten. Nicht zuordenbare Quellen und echte Spielcaptures vorher prüfen und erhalten.
- Publisher-Aufrufe besitzen eigene temporäre Paketkopien. Nach Prozessende diese Kopien entfernen; Workshop-IDs, Versions-/Fingerprint-Zustand, Wiederanlaufmetadaten und kompakte Aufruf-/Changelog-Nachweise erhalten. Aktuelle eingefrorene Publisherdateien nicht verändern und aktive Aufrufe anderer Prozesse nicht bereinigen.
- Keine zusätzlichen lokalen Releasearchive auf Vorrat behalten. Nach erfolgreicher Vorbereitung können unreferenzierte Versionspakete, Download-/Entpackcaches und Staging-Daten entfernt werden. Aktuelle Uploadpakete, Publisher und alle tatsächlich von deren Vorbereitung benötigten Dateien bleiben erhalten. Historische Versionen bei Bedarf von GitHub beziehen oder aus dem passenden Quellstand neu erzeugen; ein Neubuild garantiert keine byteidentischen historischen Binärdateien.
- Installierte Analysewerkzeuge und Unity-Rücksetzdateien von heruntergeladenen Installern und Entpackresten unterscheiden. Aktuelle, manifestierte Analyseindizes und benötigtes Wissen erhalten; nicht mehr verwendete, erneut erzeugbare Indizes und abgeschlossene Checkpoints können nach Prüfung der Referenzen entfallen. Historische Metadaten und getrackte Quellen dabei nicht umschreiben.

## Lokale Mod-Buildcheckpoints

- Release-, Kompatibilitäts- und Hostbuilds mit explizitem `/noinstall` können vollständig erfolgreiche Builds samt Prüfungen über `Shared/Tools/BuildCache/ModBuildCheckpoint.ps1` wiederverwenden. Installierende Aufrufe führen ihre Buildaktion immer aus, weil vorhandene Paketdateien keine erfolgreiche Installation belegen. Dies überspringt keine aktuellen Git-, Abhängigkeits-, Versions-, Paket-, DEVDIAG- oder Veröffentlichungssperren. Teilweise bestandene Prüfungen eines fehlgeschlagenen Builds werden nicht als Erfolg gespeichert.
- Ein Treffer verlangt denselben vollständigen Commit, Quell-/Paketpfad, Argumente, geerbte Umgebung sowie unveränderte relevante Quellen, Tests, Quelllinks, Werkzeuge, SDK-, Spiel-/Native- und Compilerreferenzen. Die ausgewählte Native-Baseline bindet aktuelle Metadaten, Ressourcen und den manifestierten Datenbankdigest samt Dateistatus ein; keine erneute pauschale Gigabyte-Datenbankkopie oder -Hashprüfung.
- Zusätzlich muss der ursprüngliche Paketdateisatz vollständig vorhanden sein und alle SHA-256-Werte müssen stimmen. Fehlende oder veränderte Ausgaben erfordern einen echten Build; der Checkpoint stellt keine Binärdateien wieder her. Ursprünglicher Buildcommit und Buildzeit bleiben bei Wiederverwendung erhalten und werden in der Release-Provenance gekennzeichnet.
- Unter `.release-output/checkpoints/mod-builds` des koordinierenden Workspaces liegen höchstens 32 Erfolgsnachweise mit jeweils maximal 1 MiB, keine Binär-, Quell- oder Paketkopien. Jeder echte Neuversuch entfernt den bisherigen Nachweis vor Ausführung, auch wenn sein Fingerprint nicht mehr berechenbar ist. Unsichere Cachepfade werden nicht verwendet. Gezielt prüfen: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File Shared/Tools/BuildCache/Test-ModBuildCheckpoint.ps1`.

## Versionen

Allgemeine Richtlinie: [Versionen und Prüfwerte](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/dateien-und-arbeitsstaende.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich. SHCDE: Mod-/Assemblyversion, Plugin-Konstanten, `info.json`, Manifeste und Build-/Releasekonfiguration gemeinsam aktualisieren und konsistent prüfen. Generierte/installierte Ausgaben ersetzen keine Quelländerungen.

## Steam-Modpack „Serps Mods“

- Einen Release tatsächlich durchführen: Ablauf und bekannte Stolpersteine in [steam-release.md](steam-release.md).
- `CreateSteamModPack.bat` ist der kanonische Einstieg. Mit Ziel „APIShared“ oder „Beide“ legt er ein fehlendes APIShared-Release nach Bestätigung aus dem gepinnten öffentlichen `main` an; andere Branches werden nie veröffentlicht. Nach einem PR-Merge auf GitHub spult die Vorbereitung den sauberen lokalen Release-Branch per Fast-Forward nach. `main` wird bei Bedarf in einem kleinen temporären Git-Worktree unter `.work/b/modpack-main` gebaut, damit der Workspace auf `develop` bleibt. Pakete, Publisher und Herkunftsnachweise liegen zentral unter `.release-output`; nach dem Einfrieren und Prüfen der Vorbereitung werden temporäre Quellen freigegeben. `UploadWorkshop.bat` im Hauptordner verwendet die zentrale Vorbereitung ohne vollständige Quellcheckouts. Ein neuer kompatibler Mod wird ausschließlich über die Liste `Mods` in `Shared/Tools/Steam/WorkshopConfiguration.ps1` aufgenommen.
- Host-GUID `SerpsMods_Serp`, veröffentlichte Child-GUIDs und alle ausgelieferten relativen Pfade sind unveränderlich: nicht umbenennen, wiederverwenden oder stillschweigend entfernen.
- Einmal ausgelieferte Pfade bleiben in jedem späteren Paket typgültig vorhanden: entfernte DLLs als gültige minimale No-op-Assembly mit gleichem Dateinamen und gleicher Plugin-GUID; JSON/XAML/strukturierte Dateien als formatspezifisch gültige neutrale Tombstones (keine leeren oder ungültigen Dateien).
- Stillgelegte Mods bleiben in `serps-modpack.json` mit `State: Retired` und erwarteten Tombstone-Hashes. Echte Pfadentfernung erst nach erfolgreichem Update-/Löschtest des verwendeten Extenders.
- Staging- und Ausgabeordner werden je Build frisch erstellt; die Bereinigung betrifft nur verifizierte Pfade unter `.release-output\SerpsMods` bzw. den exakten Workspace-Ausgabeordner `Serps Mods`.
- Child-Mods haben die Soft-Abhängigkeit `SerpsMods_Serp` und einen tatsächlich wirksamen Aktivierungsschalter; der Packager täuscht keine fehlende Runtime-Deaktivierung vor.
- Vor Einzel- und Packreleases ZIP-/Map-Hash, Provenance, GUID, Version, kompilierte Soft-Abhängigkeit und extrahierten Inhalt prüfen; ein Teilfehler ist kein erfolgreicher Packbuild.
- Host-eigene Fehler mit ms-Zeitstempel und Fehlerkennung ins BepInEx-Log; Error-/Fatal-Meldungen enthaltener Mods zusätzlich in der begrenzten Host-Diagnoseansicht, ohne sie rekursiv erneut zu loggen.
- Rückwärtskompatibilität modinterner Implementierungen ist nur für bereits als „SerpsMods“ auf Steam veröffentlichten Code nötig (APIShared: siehe [apishared.md](apishared.md)).

## Short development paths

Normale Entwicklungsbuilds (`/source:working`, auch `/workspace`, oder der automatische
Standard bei `/nopause`) nutzen den vorhandenen Arbeitsstand direkt. Keine vollständige
Quellkopie und keine Laufzeitanpassung von Quelltexten oder Buildtreibern. SDK-Auswahl,
Installation und Diagnose werden ausdrücklich als Parameter bzw. Prozessumgebung übergeben.
`/noinstall` bleibt unabhängig von der Quellauswahl; nicht mit `/branch` kombinieren.
Aufrufe ohne Argumente behalten das Branchmenü.

Pro Mod und notwendiger Konfiguration bleibt ein aktueller Ausgabestand. Ein erfolgreicher
Build entfernt überholte Paketdateien und ersetzt den bisherigen Stand; vorübergehendes
Staging ist zulässig, dauerhafte Buildbackups nicht. Fehlerhafte Builds sind kein gültiger
Erfolgsnachweis. Kompakte aktuelle Buildmetadaten reichen; kein wachsendes Binärarchiv.

Andere Branches verwenden bei Bedarf `.work/b/<branch>/<nummer>` mit nur den benötigten
Quellen und Abhängigkeiten. Vollständige Commits stehen in Metadaten, nicht im Ordnernamen.
Große `_inspect`-Daten werden nicht mitkopiert. Native Audits verwenden CURRENT.json und
sein Datenbankmanifest über SHCDE_NATIVE_BASELINE_ROOT; die Dataset-Identität bleibt geprüft.
Fehlende Datenbanken nur mit dem dokumentierten RestoreDatabase-Befehl wiederherstellen.

Isolierte Buildquellen und Test-Fixtures nach Abschluss auch im Fehlerfall aufräumen.
Aktive Nutzer, echte Entwicklungsänderungen und nicht integrierte Commits schützen;
einzelne einmalige Dateien gegebenenfalls mit überprüfbarem Wiederherstellungsnachweis
sichern, statt eine vollständige Arbeitskopie zu behalten. `/keepsource` verlangt einen
konkreten Bedarf und anschließende Bereinigung im selben Auftrag. Historische Altbestände
einzeln prüfen, nicht nach Alter oder Ordnername pauschal löschen. Bereits vorhandene
historische Nachweise bleiben unverändert; überholte Schutzvermerke aktuell berichtigen.

APIShared-SDKs je benötigtem Branch auf einen wiederverwendbaren Stand unter
`.work/c/apishared-<branch>` begrenzen. Wiederverwendung verlangt weiterhin die passende
vollständige Buildprüfung samt Quellen, Werkzeugen und Referenzen. Verbraucher desselben
Caches serialisieren. Registrierte Caches ausschließlich über Git entfernen; der nächste
Build erzeugt sie bei Bedarf neu. `/apishared:package` mit SHCDE_API_SHARED_DIR nutzt ein
geprüftes vorhandenes Paket ohne Neubuild. Standalone-APIShared-Arbeitsstandbuilds nutzen
den eigenen Checkout direkt; sein unabhängiger Branch-Workflow bleibt erhalten.

`/syncpackage` bleibt für Arbeitsstandbuilds zulässig: bei direkter Ausgabe ist keine
Quellkopie zurückzuspiegeln. Für `/branch` bleibt die Option unzulässig.

Tests und Analysen verwenden `.work/t` bzw. `.work/a` ausschließlich für notwendige
vorübergehende Eingaben. Nach Auswertung große erneut erzeugbare Rohdaten entfernen;
kompakte Resultate und notwendige Fehlerbelege erhalten. Eigene Testverzeichnisse auch
bei Fehlern mit dem sicheren Aufräumhelfer freigeben; Reparse Points nie verfolgen,
registrierte Git-Worktrees über Git entfernen. Ingame-Akzeptanznachweise und eigenständige
Entwicklungsquellen sind keine wegwerfbaren Fixtures.
