# KI-Raid-Tunnelgräber im gemeinsamen Multiplayer-Test

## Paket und Paarlauf

Die Produktion bleibt auf BugfixesAndQoL 1.0.257, Commit a0b35617d, und APIShared 0.87.4 mit #211, Commit 3d5772acc. Auf beiden Rechnern dieselben Paket-Hashes gemäß candidate.json sowie Script Extender 2.15.2 prüfen. Im Hauptlauf Fixes 1.31.1 mit aktiviertem Pferdekauf laden. Das separate Raid-Layout enthält dieselben Produktionsdateien und den für diesen Test gebauten UiAcceptance-Beobachter.

Im freigegebenen Testslot den bestehenden Run-Paired.ps1 mit -Manual aufrufen. Beispiel mit den bereits vorbereiteten lokalen Verzeichnissen:

    $candidate = 'D:/CDesktopLink/Unterlagen/Mods/Stronghold Crusader DE/Meine Mods/.work/a/fix-mp/001'
    $test = 'C:/Users/Serpens66/.codex/worktrees/raid-mp-evidence/Mods/Testmods/UiAcceptance'
    & "$test/tools/Run-Paired.ps1" -Manual -PluginLayout "$test/obj/RaidEvidenceLayout" -ApiPluginPackage "$candidate/api/BepInEx/plugins/APIShared_Serp" -ApiPatcherPackage "$candidate/api/BepInEx/patchers/APIShared.DependencyBootstrap.dll" -HostScenario "$test/scenarios/MP-raid-observe-host.json" -ClientScenario "$test/scenarios/MP-raid-observe-client.json"

Vor dem Öffnen der Lobby auf beiden Rechnern OBSERVE_ARMED abwarten. Zu Beginn OBSERVE_MISSION mit echtem MP und zwei menschlichen Teilnehmern sowie den Aktivierungslog des Hooks recruitment 0x40BF3..0x40C02 sichern. Der Runner vergleicht die passiven Stichproben je Mission und Tick. Der manuelle Lauf behält das Plugin-Layout. Nach der Serie beide Spiele beenden, denselben Runner separat mit -RestoreLayout ausführen und die Rücksicherung prüfen. Für den Standalone-Fall nach Rücksicherung das vorbereitete RaidEvidenceStandalone als PluginLayout wählen und auf beiden Seiten das Fehlen von Fixes im Startlog bestätigen.

## Testwelt vorbereiten

4spielerkarte.map mit Host und Client in einem Team auf festen Plätzen 1 und 2, KI auf Spieler-ID 3 im gegnerischen Team und Platz 4 frei. Zufällige Startplätze, Friedenszeit und Ereignisse abschalten. Vorgebaute KI-Burg und genügend Startgold für mehrere Rekruten wählen. Bei abweichender nativer KI-Spieler-ID beide Observe-Szenarien vor dem Lauf identisch anpassen.

Die AIC-Fixture Fixtures/RaidTunnelers/RaidTunnelers.lordjson ist für den Editor vorbereitet. Ihre Typen 5 und 75 sind CHIMP_TYPE_TUNNELER und CHIMP_TYPE_ARAB_SWORDSMAN im DLL-Stand des Kandidaten. Sie setzt kleine Raid-Gruppen ohne Varianz und die Reihenfolge Tunnelgräber, arabischer Schwertkämpfer. Für beide Varianten im offiziellen Editor denselben Basisplan DoNothing.aivjson verwenden. Nahe der Burg je eine arabische Söldnerstation und genug Bevölkerungskapazität einplanen. Den Plan duplizieren und nur einer Kopie eine Tunnelgräbergilde hinzufügen. Die fertigen Pläne dem Testlord zuordnen und auf beiden PCs dieselben Dateien bereitstellen. Die AIC-Fixture und die AIV-Ergänzungen sind im Spiel noch zu qualifizieren.

Der Host baut ein freistehendes, intaktes Wirtschaftsgebäude auf ebenem Gelände zwischen KI und dem angegriffenen Menschen. Die Menschen halten eigene Kampfeinheiten und Feuerquellen fern. Bei mehreren Angreifern den Schaden nur werten, wenn sich der Treffer eindeutig dem Tunnelgräber zuordnen lässt. Vor jedem Messabschnitt im Log AIV-Voraussetzungen prüfen. Positive Gilden- und Stations-IDs stehen für die verwendeten Gebäude, peasants und gold für verfügbare Rekrutierungsressourcen. Falls die KI nicht in den Raid-Pfad gelangt, bleibt der Fall offen und der AIC-/AIV-Aufbau muss korrigiert werden. Die frühere Einzelspieler-Fixture bleibt Referenz für die Reihenfolge und wird hier nicht geladen.

## Fälle

| Fall | Manuelle Aktion | Nachweis auf Host und Client |
| --- | --- | --- |
| Gilde und Fixes | Neue Partie mit Gilden-AIV und Host-Schalter an. KI regulär rekrutieren und dasselbe erreichbare Ziel angreifen lassen. | Neuer Tunnelgräber mit gleichem Global-ID-Paar aus Einheit und Raid-Gruppe, Rolle 184. Derselbe Gebäudetreffer mit sinkenden HP und sichtbarer oberirdischer Attacke. Kein beobachteter Tunneleingang. |
| Ohne Gilde und mit Fixes | Neue Partie mit der AIV ohne Gilde, unveränderter AIC und Host-Schalter an. Die arabische Söldnerstation bleibt verfügbar. | guild=0 und outpost ungleich 0 vor der Rekrutierung. Ein frischer arabischer Schwertkämpfer erscheint als Raid-Rekrut auf beiden Seiten. Kein neuer Tunnelgräber. |
| Ohne Gilde und ohne Fixes | Den vorigen Lauf mit dem Standalone-Layout wiederholen. | Dieselbe Fortsetzung unter identischer AIC, mit dem dritten APIShared-Hook auf beiden PCs und komplett ohne geladenes Fixes. |
| Host-Freigabe aus | Neue Partie mit der Gilden-AIV und ausgeschaltetem Host-Schalter. Separate Raid-Zielkorrektur für den An/Aus-Vergleich deaktivieren. | Ein tatsächlich rekrutierter Tunnelgräber erhält auf keinem der beiden Peers die zusätzliche Raid-Zuordnung. Bleibt die Rekrutierung aus, bleibt der Fall offen. |
| MP-Neustart | Nach bestätigtem Treffer die Partie regulär neu starten. Anschließend die KI regulär rekrutieren lassen. | Eine neue OBSERVE_MISSION und ein frischer Tunnelgräber in der Raid-Gruppe. Global-IDs innerhalb derselben Mission zwischen Peers vergleichen, da neu gestartete Partien IDs wiederverwenden können. |
| MP-Save/Load | Mit mindestens einem lebenden Tunnelgräber in einer bestätigten Raid-Gruppe speichern. Zuerst Host, dann Client aus der Partie gehen lassen. Wieder laden und bis zur nächsten regulären Rekrutierung spielen. | Vor dem Speichern und nach dem Laden dieselben Einheiten-/Gruppen-Global-IDs und Rolle auf beiden PCs. Danach ein weiterer frischer Rekrut. Falls die Prüfung einen zweiten Listeneintrag ausschließen soll, den Gruppenbestand zusätzlich im Gruppeninspektor prüfen. Der Beobachter liest die kanonische Gruppe der Einheit. |
| Einseitig fehlender Beitrag | Separate Testinstrumentierung nötig, die bei identischen Pluginpaketen gezielt nur auf einem Peer den lokalen Beitrag zur Raid-Freigabe unterdrückt. | Erst werten, wenn das Unterdrücken auf genau einem Peer nachgewiesen ist, die Partie startet und ein tatsächlich rekrutierter Tunnelgräber auf beiden Seiten ohne zusätzliche Raid-Zuordnung bleibt. Dieser Beobachter unterdrückt keine Freigabe. |

OBSERVE protokolliert Unit-Global-ID, Gruppen-ID und Gruppen-Global-ID, Rolle, Position und AI-State. target enthält bei aufgelöster Gebäudekachel die Gebäude-Global-ID, HP und den Eigentümer. Fehlt der Kontextwert oder ist die Trefferquelle in der Stichprobe zweideutig, beim Angriff zusätzlich Ziel und Treffer im Spielbild dokumentieren. Stichproben erfassen ausschließlich lebende Einheiten und bei der Beobachtung vorhandene Tunneleingänge. Für den Negativnachweis beim Angriff das Spielbild über die gesamte beobachtete Angriffsphase heranziehen.

Der vorhandene #211-Nachweis ohne Gilde und mit Fixes belegt die kontrollierte Fortsetzung auf dem finalen Hook-Code. Die bisherigen MP-Save-Loads stammen vom Zwei-Hook-Build. Diese Ergebnisse bei der Auswertung separat aufführen.
