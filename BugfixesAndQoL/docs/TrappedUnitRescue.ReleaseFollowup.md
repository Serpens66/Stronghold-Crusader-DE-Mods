# Gezielter Releaseabschluss der Einheitenrettung

Stand: 09.12.2026. Offline-Vorbereitung auf Modpack-Commit `a0b35617d` und APIShared-Commit `09da7cdf99dca76b9ab3e7f1eae42436f05f939d`. Kein Spielstart, keine Installation, keine Laufzeitänderung und keine neue Spielabnahme durch diese Vorbereitung.

## Bereits übernommene Abnahme

Die [Rettungsabnahme](TrappedUnitRescue.Acceptance.md#windows-mehrspielerabnahme-vom-07-dezember-2026) bleibt maßgeblich. Soldaten, bemannte Geschütze, zivile Entfernung, Grabenflucht, offene Aufträge nach Laden und echter Resync einschließlich Ankunftsschutz und leerem Hostarchiv werden nicht erneut als offene Gesamtmatrix geführt.

Einige Belege stammen aus erfolgreichen Teilprüfungen später abgebrochener Serien. Nicht deren gesamte `result.json` als PASS ausgeben: Geschützprüfung `observe-siege` in Lauf108 ist auf beiden Seiten PASS; Lauf110 bestätigt offene Aufträge und Grabenflucht nach echtem Resync, scheitert später an anderen Schritten. Der separate Lauf116 besteht vollständig und bestätigt Ankunftsschutz und leeres Archiv. Die datierten Originalprotokolle bleiben unverändert.

## Verbliebene Reiterprüfung

Nach der MP-Abnahme ergänzte Commit `2ed7e11ce` die Bindung an `EnableFixesModCorrections` und für lokale Sitzungen an die ursprüngliche Fixes-Option. Die Bodenrettung bleibt vom separaten Korrekturschalter unabhängig.

Vorhandener Ausgangspunkt sind `MP-mounted-keep-readiness-host.json` und `MP-mounted-keep-readiness-client.json` unter `Testmods/MultiplayerAcceptance/scenarios/`. Deren Lauf109 ist bestanden. Diese Szenarien entziehen bewusst jeweils eine Bereitschaftsmeldung. Sie ersetzen deshalb keinen AN/AUS-Test des neuen Schalters.

Für das nächste zugeteilte Testfenster nur folgende Ergänzung vorbereiten:

| Fall | Einstellungen vor neuer Partie | Erwartung |
|---|---|---|
| Reiter AN | BQoL-Hauptschalter, Rettung, Fixes-Korrekturen und Fixes-Reiteroption AN | Korrigierter veröffentlichter Versetzungszweig aktiv; ursprünglicher Ritter gelangt vom Keepdach zum tatsächlich gedrehten Lagerfeuerausgang. |
| Korrekturen AUS | Nur `EnableFixesModCorrections` AUS | Reiterkorrektur inaktiv; Bodenrettung bleibt aktiv. Bei der geprüften kaputten Fixes-Familie bleibt der Ritter auf dem Dach. |
| Wieder AN | Alle vier Optionen AN, erneut neue Partie im selben Prozess | Reiterkorrektur wieder aktiv; kein übernommener AUS-Zustand der vorherigen Mission. |
| Ursprüngliche Option AUS | Fixes-Reiteroption vor eigenem Prozessstart AUS; übrige Optionen AN | Kein eigener Reitereingriff und kein Verfügbarkeitsfehler wegen der absichtlich deaktivierten Originalfunktion. |

Die ersten drei Fälle prüfen beide MP-Peers mit unverändertem privatem Clientprofil und der wirksamen Hostregel. Den lokalen zusätzlichen Originaloptions-Guard im letzten Fall im Einzelspieler prüfen. Einstellungen nicht während einer Mission wechseln; die ursprüngliche Fixes-Option wird bereits beim Installieren ihrer Hooks ausgewertet.

### Ausführbare Einstellungsfälle im isolierten Arbeitsstand

Die Testlücke für den BQoL-Korrekturschalter ist im isolierten Branch `codex/mounted-options` geschlossen, ohne Produktionscode oder den Hauptarbeitsbaum zu ändern. Ausführbare Szenarien: `Testmods/UiAcceptance/scenarios/MP-mounted-keep-settings-host.json` und `MP-mounted-keep-settings-client.json`. Sie führen47Host- und37Clientschritte aus, mit drei frischen Partien AN/AUS/wiederAN. Beide ursprünglichen Bereitschaftsbeiträge bleiben unverändert aktiv; die effektive Hostoption und die beim Missionsstart übernommenen Werte werden getrennt geprüft. Der bestehende native Dach-/Dispatchtest prüft die tatsächliche Wirkung. Im AUS-Fall bestätigt ein zusätzlicher echter Mauerfall die weiter aktive Bodenrettung. Vor jeder neuen Partie muss die veröffentlichte Reiter-Aktivierungszelle deaktiviert sein.

Die vorherigen drei Bereitschaftsphasen und ihre Szenarien bleiben erhalten. Es gibt keine zusätzliche öffentliche API und keine Änderung an Registrierung, Produktionshook oder SDK. Die Testdatei `MountedKeepSettingSteps.cs` enthält ausschließlich lesende Prüfungen. Die beiden bestehenden Dachtestdateien erkennen zusätzlich die drei Einstellungsphasen; diese kleinen Änderungen sind bei der späteren Integration mit parallel bearbeiteten Testmodquellen abzugleichen.

Offline bestanden: Release-Kompilierung,359direkte Spielmember gegen die echte Assembly öffentlich auflösbar, keine fremde JSON-Abhängigkeit, kein Plugin-Update-/Teardownpfad, registrierte Szenarioaktionen, eindeutige Schritte und vollständige gegenseitige Relay-Zuordnung. Unabhängiger Review ohne bestätigten Befund. Das ist noch kein durchgeführter Spieltest.

Der vorbereitete aktuelle Kandidat liegt unter `.work/a/mounted-options/001/.local/mounted-package/`, einschließlich DLL, PDB, Manifest, `info.json` und beiden Szenarien. DLL-SHA-256: `8acebd3c39157cba443c20b72ed4ed0f056176c243b227389d026c1e9970f783`. Die alte getrackte Test-DLL im isolierten Checkout wurde nicht durch einen Binärcommit ersetzt; für den Lauf ausdrücklich den vorbereiteten Kandidaten verwenden.

Nach zugeteiltem Testfenster den kanonischen Hauptarbeitsbaum-Runner `Testmods/InGameTestFramework/tools/Run-Paired.ps1` mit absoluten `-HostScenario`-/`-ClientScenario`-Pfaden zu diesen Szenarien starten. Im gewählten `-PluginLayout` den vorbereiteten Kandidaten als Paket `InGameTestFramework_Serp` einsetzen; das vollständige qualifizierte APIShared-Paket separat über die vorhandenen Runnerparameter wählen. Das Layout benötigt Fixes1.31.1 mit bereits beim Prozessstart aktiver Reiteroption sowie die unveränderten Cyclades-/DoNothing-Dateien aus der bisherigen Bereitschaftsabnahme. Die Szenarien prüfen diese Voraussetzungen. Der vorbereitete Lauf ändert keine private Clientdatei und endet nach der Host-zuerst-Verlassen-Sequenz.

Der getrennte lokale Fall mit bereits beim Prozessstart ausgeschalteter Original-Fixes-Option ist durch dieses Szenariopaar nicht abgedeckt. Er bleibt die separat benannte Guard-Prüfung; daraus folgt keine Wiederholung der bestehenden Rettungs-/Resyncmatrix.

### Ausgangslücke vor der isolierten Ergänzung

Die bestehende `MountedKeepTrial` koppelt die erwartete Dachwirkung an die künstlich entzogene Bereitschaft. `RequireMountedFixes()` verlangt außerdem ausdrücklich eine aktive Originaloption. Ein JSON mit einem ausgeschalteten Korrekturschalter würde daher eine falsche Erwartung verwenden; ein Original-AUS-Fall würde schon am Testaufbau scheitern.

Die oben beschriebene isolierte Ergänzung verwendet nun getrennte Erwartungen für ausgehandelte Fähigkeit und tatsächliche Aktivierung. `VerifyMountedKeepDispatch(bool)` kann bei installierter Originalfunktion weiterverwendet werden. Für Original-AUS sind die deaktivierte BQoL-Anforderung, fehlender eigener Eingriff und ausbleibende Unavailable-Meldung zu prüfen, ohne die Existenz eines Fixes-Reiterhooks zu fordern. Registrierung und gemeinsame UiAcceptance-Quellen vorerst nicht ändern, solange deren Architektur parallel bearbeitet wird. Keine neue öffentliche APIShared-API nötig.

Die vorhandene Geometrieprüfung liest die aktuelle Lagerfeuerrotation; keine anfängliche CastlePlanner-Rotation annehmen. Bei AN und AUS Global-ID, Gesundheit, Stamm, Quell-/Zielbelegung und tatsächlichen ausgewählten Zweig protokollieren. Kein Schreibzugriff auf Produktions-Privatfelder zum Herstellen der Aktivierung. Die breite Typen-/Keep-/Rotationsmatrix bleibt durch die ursprüngliche Abnahme abgedeckt.

## Gebäudezugänge: vorhandene Nachweise übernehmen

Die frühere Beobachtung eines uncommittierten Gebäudezugangsfixes ist überholt. Die Implementierung ist in `aa58e970f` integriert. Der gezielte Koop-Nachweis liegt in `.work/a/fixes-entrance/001/`: `trial.json`, `koop-test.log`, `compare-216650.json`, `compare-224000.json`, `restoration.json`. Lauf `.work/a/wall-repro/013/result.json` meldet auf Host und Client PASS und keinen Resync. Der Rohbericht hält die damals noch ausstehende Rücksicherung fest; die spätere separate `restoration.json` bestätigt Paket, Einstellungen, Saves und entfernte Automation auf beiden Seiten.

Im gemeinsamen beobachteten Bereich bis Tick224034 stimmen vier Farm-,22 Arbeiter- und155 Ochsenereignisse überein, ohne einseitige Ereignisse. Die ausgewerteten Mitschnitte melden einen unvollständigen letzten Header; sie sind damit ein Nachweis dieses gemeinsamen vollständigen Präfixes, keine Behauptung vollständig geschlossener Capturedateien.

Die Implementierung bindet an mindestens eine aktive Fixes-Option `EnableWorkersKeepPCLDependencyOriginFix` oder `EnableStuckOxGruntsFix` und die gemeinsame Hostregel `EnableFixesModCorrections`. Diese bestehende Abnahme nicht allein wegen ihrer inzwischen erfolgten Einbindung wiederholen. Falls die Architekturarbeit die Eintrittsschnittstelle oder ihre Aktivierung verändert, gezielt den betroffenen Aufruf und Schalter nachprüfen; unveränderte Rettungs-/Resyncfälle bleiben übernommen. Native Auditdetails stehen im bestehenden Abschnitt zu Gebäudezugängen in `../UpdateToNewDLL.md` und der Baseline `FIXES_COMPATIBILITY.md`.

## Artefakte für das spätere Testfenster

Momentaufnahme der vorhandenen lokalen Ausgaben; keine Behauptung, dass dies bereits das endgültige Releasepaket oder der historische Testsatz ist. Bei Quelländerungen regulär neu bauen und dann die tatsächlich eingesetzten Artefakte erfassen. APIShared und seine gemeinsam bearbeiteten Quellen wurden hier weder gebaut noch verändert.

| Artefakt | SHA-256 |
|---|---|
| Aktuelle BQoL-DLL, `BugfixesAndQoL/BepInEx/plugins/BugfixesAndQoL_Serp/BugfixesAndQoL.dll` | `fb310d0646eade56aa7ff06ed80e393eb7c5f00088bd263bf1982e8497407dac` |
| UiAcceptance-DLL, `Testmods/InGameTestFramework/BepInEx/plugins/InGameTestFramework_Serp/InGameTestFramework.dll` | `970133336b6bbbd35b1477f618b47bd57428d17bcf26aa7aeccfb29df9200527` |
| Historische Gebäudezugangs-DLL, `.work/a/fixes-entrance/001/package/BugfixesAndQoL.dll` | `bd5ffa33d9c404a4ee6647eff5481b6e2f3717e2c7a5a8a01b6fed074705e747` |

Der aktuelle BQoL-Quellstand verlangt APIShared mindestens0.87.4. Für das zugeteilte Testfenster das vollständige zusammengehörige SDK-Paket wählen; keine einzelne Laufzeit-DLL aus einem anderen Build ergänzen. Das vorhandene aktuelle UiAcceptance-Artefakt enthält noch keinen gesonderten neuen Einstellungsfall. Vorhandene Dateien, Testlayouts und Nutzerinstallation wurden nicht umgeschaltet.

## Zugewiesenes Testfenster am 09.12.2026: vor Ausführung blockiert

Der Koordinator teilte nach bestätigtem Architektur-Restore ein exklusives Zwei-PC-Fenster zu. Vorbereitend wurden frischer Client-Wächter, Steamzustand `Stopped`, kein lokaler Spielprozess, keine offenen Layout-Rollbacks sowie unveränderte BQoL-/SDK-Hashes geprüft. Die Saveinventur ergab109Hostdateien mit etwa418MiB und16Clientdateien mit etwa60MiB; eine echte Sicherung vor Spielstart war vorgesehen.

Die automatische Berechtigungsprüfung lehnte den vollständigen Aufruf vor dessen Ausführung ab. Auch nach Lesen der späteren direkten Nutzerfreigabe zur Koordination akzeptierte sie diese nicht als ausdrückliche Aufhebung der früheren Einschränkung auf SP und Offline-MP. Es wurde kein Test gestartet, kein Controller angelegt und keine Save-/Plugin-Sicherung oder Installation vorgenommen. Dies ist kein Client-Infrastrukturfehler und kein fehlgeschlagener Rettungstest.

Das Fenster ist zurückgegeben. Für die spätere Durchführung ist eine direkte Nutzerfreigabe des konkreten Live-Paarlaufs mit temporärem Paketwechsel und Save-/Autosave-Sicherung erforderlich, anschließend eine neue Slotzuteilung. Die vorbereiteten Szenarien und Artefakte bleiben erhalten. Keine Umgehung durch einen anderen Runner oder indirekten Start.

## Erfolgreiche Reiter-AN/AUS/AN-Abnahme vom 09.12.2026

Nach direkter Nutzerfreigabe und erneuter Zustimmung des Koordinators bestand `paired-e23ecc6ed8a2`: Host47/47, Client37/37,0Fehler/Skips. Die unveränderten vorbereiteten Szenarien und Artefakte liefen in drei frischen MP-Partien mit wirksamer Hostoption AN/AUS/wiederAN. Beide Bereitschaftsbeiträge blieben aktiv. Tatsächlicher Versetzungszweig, Dach-/Campbelegung und ursprüngliche Identität/HP/Stamm wurden auf beiden Seiten geprüft; die Bodenrettung funktionierte auch bei ausgeschaltetem Korrekturschalter. Private Clientprofile blieben erhalten. [Paarergebnis](../../.work/a/paired/179/result.json) und [kompakte Abnahme](../../.work/a/mounted-window/001/acceptance.md).

Die vollständige Gebäudezugangsklasse ist im aktuellen BQoL-Artefakt gegenüber dem historischen Koop-Kandidaten definitions- und IL-gleich (10Methoden/1121Zeilen). Der vorhandene Zugangsnachweis wird deshalb übernommen. Alle109Host- und16Client-Saves einschließlich Autosaves wurden vorab real kopiert und nach dem Lauf vollständig bytegleich bestätigt. Plugins/Patcher und Einstellungen sind auf beiden PCs verifiziert wiederhergestellt, beide Spiele beendet und beide Rollbacks entfernt. Das Testfenster ist zurückgegeben. [Abschlusszustand](../../.work/a/mounted-window/001/controller-result.json).

Die gezielte Nachprüfung des BQoL-Korrekturschalters ist damit abgeschlossen. Der optional genannte zusätzliche Kaltstart mit Original-Fixes-Reiteroption AUS wurde nicht ausgeführt; keine persönlichen Client-Einstellungen wurden dafür verändert. Kein Produktionscode geändert, kein Release und kein Merge nach main.
