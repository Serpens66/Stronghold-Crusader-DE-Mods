# KI-Raid-Tunnelgräber im gemeinsamen Multiplayer-Test

## Paket und Paarlauf

Die kompakten Nachweise der elf historischen Paarläufe stehen im [Archivmanifest](../../.work/a/raid-mp/001/manifest.json).

Die Produktion bleibt auf BugfixesAndQoL 1.0.257, Commit a0b35617d, und APIShared 0.87.4 mit #211, Commit 3d5772acc. Auf beiden Rechnern dieselben Paket-Hashes gemäß candidate.json sowie Script Extender 2.15.2 prüfen. Im Hauptlauf Fixes 1.31.1 mit aktiviertem Pferdekauf laden. Das separate Raid-Layout enthält dieselben Produktionsdateien und den für diesen Test gebauten MultiplayerAcceptance-Beobachter.

Im freigegebenen Testslot den bestehenden Run-Paired.ps1 mit -Manual aufrufen. Beispiel aus dem Workspace-Root. Das zum Paket passende Testlayout vor der Wiederholung erneut bauen:

    $candidate = 'D:/CDesktopLink/Unterlagen/Mods/Stronghold Crusader DE/Meine Mods/.work/a/fix-mp/001'
    $test = (Resolve-Path -LiteralPath 'Testmods/InGameTestFramework').Path
    & "$test/tools/Run-Paired.ps1" -Manual -PluginLayout "$test/obj/RaidEvidenceLayout" -ApiPluginPackage "$candidate/api/BepInEx/plugins/APIShared_Serp" -ApiPatcherPackage "$candidate/api/BepInEx/patchers/APIShared.DependencyBootstrap.dll" -HostScenario "$test/../MultiplayerAcceptance/scenarios/MP-raid-observe-host.json" -ClientScenario "$test/../MultiplayerAcceptance/scenarios/MP-raid-observe-client.json"

Vor dem Öffnen der Lobby auf beiden Rechnern OBSERVE_ARMED abwarten. Zu Beginn OBSERVE_MISSION mit echtem MP und zwei menschlichen Teilnehmern sowie den Aktivierungslog des Hooks recruitment 0x40BF3..0x40C02 sichern. Der Runner vergleicht die passiven Stichproben je Mission und Tick. Der manuelle Lauf behält das Plugin-Layout. Nach der Serie beide Spiele beenden, denselben Runner separat mit -RestoreLayout ausführen und die Rücksicherung prüfen. Für den Standalone-Fall nach Rücksicherung das vorbereitete RaidEvidenceStandalone als PluginLayout wählen und auf beiden Seiten das Fehlen von Fixes im Startlog bestätigen.

## Testwelt vorbereiten

4spielerkarte.map mit Host und Client in einem Team auf festen Plätzen 1 und 2, KI auf Spieler-ID 3 im gegnerischen Team und Platz 4 frei. Zufällige Startplätze, Friedenszeit und Ereignisse abschalten. Vorgebaute KI-Burg und genügend Startgold für mehrere Rekruten wählen. Bei abweichender nativer KI-Spieler-ID beide Observe-Szenarien vor dem Lauf identisch anpassen.

Die beiden geprüften AIVs [RaidTunnelersGuild](Fixtures/RaidTunnelers/RaidTunnelersGuild.aivjson) und [RaidTunnelersNoGuild](Fixtures/RaidTunnelers/RaidTunnelersNoGuild.aivjson) übernehmen DoNothing unverändert bis zum letzten Original-Frame. Je eine weitere Hütte folgt. Die Gildenvariante enthält weiterhin den ursprünglichen arabischen Außenposten (Mapper 179) und die Gilde. Die Ohne-Gilde-Variante verwendet den regulären Söldnerposten (Mapper 86) bei AIV-Offset 5529. AIVParser prüfte beide Dateien ohne Warnungen. Die neuen Postenflächen mit den drei Hofreservierungen wurden bei 0°, 90°, 180° und 270° gegen alle vorherigen Frames und Sperrflächen geprüft.

Im Testslot die zwei vorbereiteten Ordner aus obj/RaidLordBundle/CustomLords unter dem SHCDE-Spielprofil als temporäre CustomLords bereitstellen. Die Ordner- und Dateinamen stimmen je Lord überein. Beide enthalten dieselbe [AIC-Fixture](Fixtures/RaidTunnelers/RaidTunnelers.lordjson). Sie setzt kleine Raid-Gruppen ohne Varianz und die Reihenfolge Tunnelgräber, arabischer Schwertkämpfer. Die Variante mit Gilde heißt im Picker RaidTunnelersGuild, die ohne Gilde RaidTunnelersNoGuild. Ein Umbau im Editor entfällt. Im Spiel vor der Messung prüfen, ob der gewählte Burgplatz die Station und gegebenenfalls die Gilde tatsächlich vorbaut und freie Bauern verfügbar sind. Der Offline-Flächentest prüft den AIV-Plan. Platzierung auf der Karte, natürliche Rekrutierung und Treffer bleiben Spielnachweise.

### Automatischer Aufbau im Testslot

Der Raid-Paarlauf verwendet den vorhandenen Fernstart-Wächter, den privaten Vanilla-Lobbypfad und die reguläre Noesis-Teamwahl. Der Host wählt die feste Karte, setzt beide Menschen ins selbe Team, setzt die Startplätze, aktiviert die vorgebaute Burg und wartet auf dieselben Weltvoraussetzungen auf beiden PCs. Erst danach sendet der Host einen normalen synchronisierten Holzfällerhütten-Bauauftrag auf eine freie Fläche Richtung KI. Die KI rekrutiert selbst. Der Runner sichert und entfernt nur die Test-Lord-Kopie, die er für diesen Lauf im Hostprofil anlegt. Persönliche Modsettings des Clients bleiben unverändert.

Im exklusiven Slot aus dem Workspace-Root aufrufen. Vor einem echten Lauf im selben Aufruf zusätzlich -DryRun verwenden und die Ausgabe prüfen.

    $candidate = 'D:/CDesktopLink/Unterlagen/Mods/Stronghold Crusader DE/Meine Mods/.work/a/fix-mp/001'
    $test = (Resolve-Path -LiteralPath 'Testmods/InGameTestFramework').Path
    $pair = & "$test/tools/New-RaidPairedScenarios.ps1" -Case Guild
    & "$test/tools/Run-Paired.ps1" -PluginLayout "$test/obj/RaidAutoLayout" -ApiPluginPackage "$candidate/api/BepInEx/plugins/APIShared_Serp" -ApiPatcherPackage "$candidate/api/BepInEx/patchers/APIShared.DependencyBootstrap.dll" -HostScenario $pair.HostScenario -ClientScenario $pair.ClientScenario -RaidLordFixture $pair.RaidLordFixture

Der Generator unterstützt Guild, NoGuild, HostControl, HostDisabled, PeerControl und PeerMissing. NoGuild zusätzlich mit RaidAutoStandalone verwenden. Beide Peers bestätigen zuerst laufende Simulationsticks und tauschen die Bestätigung über den Runner aus. Die normalen Rekrutierungsfälle prüfen dann die Welt, den erwarteten Rekruten und seine Raid-Gruppe. Die kurzen Kontrollfälle prüfen auf beiden PCs ausschließlich die Freigabe. RAID_TARGET identifiziert die gebaute Hütte. Der Bericht muss separat zeigen, dass der konkrete Tunnelgräber das Gebäude tatsächlich mit einem oberirdischen Angriff geschädigt hat. Neustart und Save/Load bleiben bei den vorbereiteten manuellen Beobachterszenarien.

### Manueller Ersatz bei abweichenden Spielvoraussetzungen

Falls der automatische Lobbyaufbau die vorgebaute Burg nicht aktivieren kann, nur diesen Lobbywert im normalen Menü bestätigen. Falls Startgold, Gebäudespawn oder ein geeigneter Bauplatz fehlen, dieselbe feste Team- und Platzwahl mit der passenden Lord-Variante im manuellen Paarlauf beibehalten, den fehlenden Startwert vor der Partie einstellen oder ein erreichbares Gebäude normal bauen. Erst mit bestätigten Gebäuden und Rekrutierung als Abnahme werten.

Der Host baut ein freistehendes, intaktes Wirtschaftsgebäude auf ebenem Gelände zwischen KI und dem angegriffenen Menschen. Die Menschen halten eigene Kampfeinheiten und Feuerquellen fern. Bei mehreren Angreifern den Schaden nur werten, wenn sich der Treffer eindeutig dem Tunnelgräber zuordnen lässt. Vor jedem Messabschnitt im Log AIV-Voraussetzungen prüfen. Positive Gilden- und Stations-IDs stehen für die verwendeten Gebäude, peasants und gold für verfügbare Rekrutierungsressourcen. Falls die KI nicht in den Raid-Pfad gelangt, bleibt der Fall offen und der AIC-/AIV-Aufbau muss korrigiert werden. Die frühere Einzelspieler-Fixture bleibt Referenz für die Reihenfolge und wird hier nicht geladen.

## Fälle

| Fall | Manuelle Aktion | Nachweis auf Host und Client |
| --- | --- | --- |
| Gilde und Fixes | Neue Partie mit Gilden-AIV und Host-Schalter an. KI regulär rekrutieren und dasselbe erreichbare Ziel angreifen lassen. | Neuer Tunnelgräber mit derselben Einheiten-Global-ID auf beiden Peers. Seine Gruppen-ID und Gruppen-Global-ID stimmen mit Raid-Speicherplatz 184 überein. Derselbe Gebäudetreffer mit sinkenden HP und sichtbarer oberirdischer Attacke. Kein beobachteter Tunneleingang. |
| Ohne Gilde und mit Fixes | Neue Partie mit der AIV ohne Gilde, unveränderter AIC und Host-Schalter an. Der reguläre Söldnerposten muss aktiv sein. | guild=0 und mercenaryPost enthält auf beiden Peers dieselbe gültige lokale Gebäude-ID und Global-ID vor der Rekrutierung. Ein frischer arabischer Schwertkämpfer erscheint als Raid-Rekrut auf beiden Seiten. Kein neuer Tunnelgräber. |
| Ohne Gilde und ohne Fixes | Den vorigen Lauf mit dem Standalone-Layout wiederholen. | Dieselbe Fortsetzung unter identischer AIC, mit dem dritten APIShared-Hook auf beiden PCs und komplett ohne geladenes Fixes. |
| Host-Freigabe aus | Neue Partie mit der Gilden-AIV und ausgeschaltetem Host-Schalter. Separate Raid-Zielkorrektur für den An/Aus-Vergleich deaktivieren. | Ein tatsächlich rekrutierter Tunnelgräber erhält auf keinem der beiden Peers die zusätzliche Raid-Zuordnung. Bleibt die Rekrutierung aus, bleibt der Fall offen. |
| MP-Neustart | Nach bestätigtem Treffer die Partie regulär neu starten. Anschließend die KI regulär rekrutieren lassen. | Eine neue OBSERVE_MISSION und ein frischer Tunnelgräber in der Raid-Gruppe. Global-IDs innerhalb derselben Mission zwischen Peers vergleichen, da neu gestartete Partien IDs wiederverwenden können. |
| MP-Save/Load | Mit mindestens einem lebenden Tunnelgräber in einer bestätigten Raid-Gruppe speichern. Zuerst Host, dann Client aus der Partie gehen lassen. Wieder laden und bis zur nächsten regulären Rekrutierung spielen. | Vor dem Speichern und nach dem Laden dieselben Einheiten-/Gruppen-Global-IDs und derselbe Raid-Speicherplatz auf beiden PCs. Danach ein weiterer frischer Rekrut. Falls die Prüfung einen zweiten Listeneintrag ausschließen soll, den Gruppenbestand zusätzlich im Gruppeninspektor prüfen. Der Beobachter liest die kanonische Gruppe der Einheit. |
| Einseitig fehlender Beitrag | PeerControl und danach PeerMissing ausführen. Beide nutzen dieselbe Gilden-Variante. Siehe öffentlicher Testpfad unten. | Erst werten, wenn das Unterdrücken auf genau einem Peer nachgewiesen ist, die Partie startet und ein tatsächlich rekrutierter Tunnelgräber auf beiden Seiten ohne zusätzliche Raid-Zuordnung bleibt. Dieser Beobachter unterdrückt keine Freigabe. |

OBSERVE protokolliert Unit-Global-ID, Gruppen-ID und Gruppen-Global-ID, Einheitenrolle, Raid-Speicherplatz, Position und AI-State. outpost enthält den nativen Rekrutierer-Link. raidOutpostBuilding enthält die IDs lebender arabischer Außenposten, raidMercenaryPost die IDs lebender regulärer Söldnerposten. target enthält bei aufgelöster Gebäudekachel die Gebäude-Global-ID, HP und den Eigentümer. Fehlt der Kontextwert oder ist die Trefferquelle in der Stichprobe zweideutig, beim Angriff zusätzlich Ziel und Treffer im Spielbild dokumentieren. Stichproben erfassen ausschließlich lebende Einheiten und bei der Beobachtung vorhandene Tunneleingänge. Für den Negativnachweis beim Angriff das Spielbild über die gesamte beobachtete Angriffsphase heranziehen.

### Fehlenden Beitrag öffentlich nachstellen

Ein Testmod mit identischem Paket auf beiden PCs kann den vorhandenen öffentlichen Aufruf AiRaidAdmission.TryRegister verwenden. Vor einer neuen Lobby den Host-Schalter EnableAiRaidTunnelers ausschalten. So steuert allein der Testmod die zusätzliche Freigabe. Auf beiden PCs dieselbe Regel unter der eigenen Testmod-GUID auf dem Unity-Thread registrieren. Die reine Aktivierungsfunktion liest nur ein prozesslokales, vor Lobbybeginn aus dem Host-/Client-Szenario gesetztes Flag. Host wahr, Client falsch. Beide Peers protokollieren Registrierung und Flag, ohne persönliche Einstellungen zu verändern oder den BugfixesAndQoL-Beitrag abzumelden. APIShared meldet auf beiden Peers denselben optionalen Schlüssel. Die asymmetrische Bereitschaft muss die Partie starten lassen und die gemeinsame Raid-Zuweisung ausgeschaltet lassen. Als Kontrolle denselben Aufbau mit wahr auf beiden Peers verwenden. Der Beobachter wertet in beiden Fällen erst nach tatsächlich nachgewiesener KI-Rekrutierung. Raid.Contribution implementiert diesen Ablauf im Testmod. RAID_CONTRIBUTION protokolliert die lokale Eingabe. In PeerControl liefern beide true. In PeerMissing bleibt nur der Host auf true. Die beiden Läufe werden getrennt gestartet.

Der vorhandene #211-Nachweis ohne Gilde und mit Fixes belegt die kontrollierte Fortsetzung auf dem finalen Hook-Code. Die vor dem Standalone-Nachtest vom 10. Dezember durchgeführten MP-Save/Load-Läufe stammen vom Zwei-Hook-Build.

## Multiplayer-Belege vom 9. Dezember 2026

Der Kandidat war BugfixesAndQoL 1.0.257 a0b35617d und APIShared 0.87.4 3d5772acc mit #211. Host und LENOVO_SERP verwendeten für diese Läufe Fixes 1.31.1 und Script Extender 2.15.2. Die Laufordner liegen unter .work/a/paired in diesem Testworktree. Jeder beanspruchte MP-Beleg zeigte zwei menschliche Spielteilnehmer.

| Lauf | Beobachtung |
| --- | --- |
| 001 Guild | Beide PCs starteten die Partie. Die erste Testfassung wartete fälschlich auf einen von null verschiedenen Ressourcen-Link zur Söldnerstation und kam nicht bis zum Zielbau. |
| 002 Guild | Die aktive AIC enthielt auf beiden PCs die Reihenfolge 5,75. Die Gilde und die physische Söldnerstation waren vorhanden. Der reguläre Bauauftrag erzeugte die Zielhütte mit Global-ID 1037. Auf beiden PCs erschienen Tunnelgräber 1036 und 1091 in Gruppe 4489/1165 erstmals bei Tick 4900 beziehungsweise 4950 im Modus Harassment, beide mit der nativen Harassment-Einheitenrolle 2. Der Lauf protokollierte die Belegung von Raid-Speicherplatz 184 nicht. Ein Gebäudetreffer durch einen Raid-Tunnelgräber blieb aus. |
| 003 PeerControl | Beide Testbeiträge waren wahr. Beide PCs meldeten RAID_ADMISSION available=True reason=None. Beide Szenarien bestanden. |
| 004 PeerMissing | Der Host-Beitrag war wahr und der Client-Beitrag falsch, bei identischen Paketen. Die Partie startete. Beide PCs meldeten RAID_ADMISSION available=False reason=UnsupportedRoleType. Beide Szenarien bestanden. |
| 005 NoGuild | Der normale Host-Schalter war an, ohne Testbeitrag. Host und Client meldeten nach dem Missionsstart RAID_ADMISSION available=True reason=None. Die KI hatte keine Gilde und die physische Station ID 31. Der vom nativen Rekrutierer benötigte Link blieb bei der Prüfung null. In vier weiteren Minuten erschien auf keinem Peer ein arabischer Schwertkämpfer in einer Raid-Rolle. Der Lauf bestätigt die Freigabe. Für die Ausweichrekrutierung fehlte der registrierte Stations-Link. |
| 006 Guild, Beobachter 1cab65b87 | Host meldete Aufnahmefreigabe. Der Client brach den bestätigten Kartenstart mit MAP_RECORD_LOAD_BLOCKED nach 30 Sekunden ab. Es gab keine gemeinsame laufende Simulation. Auf dem Host endete die Weltprüfung ohne Bauauftrag. Der Client wurde nach dem belegten Stillstand über den Wächter beendet. |
| 007 Guild, Beobachter 1cab65b87, Szenarien d6ca2a3e1 | Echter Multiplayer mit zwei Menschen. Beide Peers bestätigten laufende Simulation, Aufnahmefreigabe und Gilde 32. Die KI rekrutierte Tunnelgräber 1036 ab Tick 4900 und 1047 ab Tick 4950. Beide Peers sahen dieselbe lebende Gruppe 4489/1130 in Speicherplatz 184. Die regulär gebaute Host-Zielhütte 1051 stand auf (292,384). Die Tunnelgräber erreichten die Hütte im beobachteten Fenster nicht und blieben nahe der KI-Burg im Bewegungszustand 105. Bis zum letzten Host-Tick 8050 und Client-Tick 8250 zeigten die Einheiten weder einen Gebäudekontext noch Angriffszustand 107. Beide Runner-Szenarien bestanden die Rekrutierungsprüfung. Gebäudeschaden bleibt offen. |

PeerControl und PeerMissing messen den gemeinsam wirksamen Zustand über IAiMilitaryCapability.GetOptions. HostControl ist der kurze entsprechende Lauf mit der Gilden-AIV und normalem Host-Schalter. Die Peer-Kontrollen enden nach einem kurzen Stichprobenfenster. Sie weisen keinen natürlichen Rekruten oder Treffer nach. Für den nächsten Gildenlauf auf beiden Peers die Aufnahmefreigabe, die Einheiten-Global-ID und das Paar aus Gruppen-ID und Gruppen-Global-ID in Speicherplatz 184 erfassen. Den Gebäudetreffer anhand des nativen Angriffszustands 107, der Ziel-Global-ID und des zugehörigen HP-Verlusts durch den Tunnelgräber belegen.

Für den Lauf ohne Gilde vor dem nächsten natürlichen Raid-Rekrutierungstakt den lebenden, KI-eigenen Söldnerposten mit Gebäude-ID und Global-ID sowie den nativen Rekrutierer-Link erfassen. Die Gebäude-ID muss mit dem Link übereinstimmen. Bei Link 0 die Errichtung und den ersten aktiven Gebäudetick beobachten, um die fehlende Registrierung einzugrenzen. Ein Trupp aus der eigenen Produktion des AIV-Postens zählt hier nicht als regulärer AIC-Raid-Rekrut. Ein geeigneter Spielstand hat die AIC-Reihenfolge 5,75, keine Gilde, freie Bauern und genügend Gold. Er dient der Diagnose des Rekrutierungspfads. Der abschließende Abnahmelauf startet eine neue Partie.

In Lauf 007 stimmten alle 322 gemeinsamen Simulationsstichproben überein. Ab dem ersten Rekruten lagen pro Peer 127 beziehungsweise 135 Raid-Stichproben vor. Darin war kein Tunneleingang zu sehen. Für die Spielerwirkung braucht der nächste Gildenversuch eine Testwelt, in der eine reguläre Nahkampf-Raidgruppe dasselbe nahe, erreichbare Ziel tatsächlich angreift. Erst mit dieser Kontrolle lässt sich ein Ziel- oder Wegeproblem vom Verhalten der Tunnelgräber trennen. Die unveränderte Zielhütte aus 002 und 007 liefert diesen Kontrollnachweis nicht.

Der Fall ohne Gilde wurde in diesem Testfenster nicht neu gestartet. Der vorhandene Beobachter nimmt während einer aktiven Mission alle 25 Ticks Stichproben. Das garantiert keine Beobachtung der Errichtung aus der vorgebauten AIV und des ersten aktiven Gebäudeticks.

Lauf 007 hat die ID paired-54fb68916cc1. SHA-256 der archivierten Runner-Logs:

- host.log: 4B1709D8E5F93953E3C325E477B1F78FC7FAC1F7307F414EF7018AA4BCE08E41
- client.log: 285662F76270DADC025B4BC4CEE7840AB5FA1577EACFECF972D08B4BFDC3DEC4

Nach beiden Läufen waren die Spiele beendet. Der SHA-256-Abgleich in raid-final-restore.json bestätigte je Peer 1275 Plugins, 15 Patcher und sämtliche ursprünglichen Saves. Host 109 Saves einschließlich zwei Autosaves. Client 16 Saves einschließlich eines Autosaves. Beide Rollback-Verzeichnisse waren entfernt und die persönlichen Client-Einstellungen hatten den unveränderten Dateihash.

## Offline-Vorbereitung der offenen Raid-Fälle

### Nahes Ziel mit Gilde

Der frühere Einzelspieler-Save test_Raid_Retarget_Delay.sav belegt eine brauchbare Zielart. Im Lauf Log_197 traf Spieler 2 die Apfelfarm 204/19080 am Gebäudefußpunkt (449,510). Die native Suche meldete bei Tick 1387 einen brauchbaren Nahkampf-Angriffspunkt. Der erste Schaden folgte bei Tick 1623. Der Angreifer war Raid-Gruppe 0 und die separate Raid-Zielkorrektur war beteiligt. Die frühere Kornkammer hatte trotz Zielauswahl keinen brauchbaren Angriffspunkt. Beleg in der Native-Baseline RAID_RETARGET.md unter den Laufzeitbeobachtungen.

Die Apfelfarm lässt sich als Zielart mit dem regulären Bauauftrag MAPPER_APPLEFARM auf 4spielerkarte.map nachbilden. Die SP-Koordinaten und die Wegfindung sind an den früheren Spielstand gebunden. Die dokumentierten Burgplätze 1 und 2 der MP-Karte bei (283,403) und (403,282) sind ein näherer Ausgangsaufbau als die bisherige Host-Hütte bei (292,384) gegenüber den ab (536,407) beobachteten Rekruten. Die bekannte Gilden-AIV muss auf dem neuen KI-Platz zuerst vollständig stehen. Der Host baut eine freistehende Apfelfarm auf einem ebenen, offenen Bauplatz in Richtung KI. Ein freier Bauplatz allein bestätigt weder den gewählten Gegner noch einen brauchbaren Angriffsweg.

Vor einem erneuten Tunnelgräberlauf braucht genau dieser Kartenaufbau eine Positivkontrolle. Beide Menschen bleiben im selben Team, die KI startet gegenüber. Eine natürlich rekrutierte gewöhnliche Nahkampfgruppe soll dieselbe Farm am selben Bauplatz mit ihrer regulären KI angreifen. Ihr tatsächlicher Raid-Speicherplatz wird protokolliert. Für den Tunnelgräber ist Slot 184 verbindlich. Die separate Raid-Zielkorrektur bleibt für beide Läufe aus. Auf beiden Peers Zielbesitzer, Gebäude-ID und Global-ID, Gruppe und Schaden am selben Simulationstick festhalten. MeleeAttackPointEvents kann bei Bedarf den echten Gebäudebefehl und das Ergebnis der Annäherungssuche belegen. AttackPoint allein genügt als Trefferbeleg nicht. Dann mit denselben Plätzen, Bauplatz und Einstellungen zur Tunneler-AIC wechseln und Angriffszustand 107 und tatsächlichen HP-Verlust erfassen. Ein vermeintlich gleichwertiges Ziel aus den vorhandenen Daten allein ist noch kein ausführbarer Trefferfall.

### Rekrutierer-Link ohne Gilde

Script Extender 2.15.2 meldet über BuildingR3EventHooks.OnBuildingSpawn in der Post-Phase den Rückgabewert des nativen Gebäudeerzeugers 0xB47E0. Die vorgebaute AIV erzeugt den Gebäudedatensatz zunächst als NeedsInit. Der spätere Gebäude-Dispatcher 0xC60F0 setzt den aktiven Zustand getrennt davon. Im Kandidaten ist kein öffentliches Gebäudeereignis für diesen Übergang vorhanden. APIShareds SimulationTickEvents beginnt erst in einer vollständig gestarteten Mission. Eine häufigere Stichprobe über diesen Pfad kann den ersten aktiven Gebäudetick während des Kartenstarts verfehlen. Deshalb reicht der vorhandene öffentliche Beobachtungspfad für den gewünschten Nachweis noch nicht aus.

Für die natürliche Ausweichrekrutierung ist ein neuer Lauf mit AIC-Reihenfolge 5,75, ohne Gilde und mit einem KI-eigenen lebenden arabischen Söldnerposten nötig, dessen lokale Gebäude-ID bereits mit r_ArabMercPostId übereinstimmt. Die KI braucht freie Bauern, ausreichend Gold und muss unmittelbar vor dem nächsten natürlichen Harassment-Rekrutierungstakt stehen. Für eine Diagnose kann ein externer Spielstand genau in diesem Zustand dienen. Auf beiden Peers die Global-ID des Postens, den natürlichen Rekrutierungsschritt und den neuen arabischen Schwertkämpfer in einem Raid-Slot erfassen. Der kontrollierte SP-Nachweis für #211 hatte den Link für den nativen Aufruf gesetzt. Für diese Prüfung muss die Testwelt ihn selbst erzeugen.

### Vorbereiteter Farm-Paarlauf

FarmControl verwendet Friedrichs archivierte Vanilla-AIC und frederick1.aivjson. Das Profil führt Ritter als einzige Raid-Infanterie. Die AIV enthält Stall, Steinkaserne, Waffenkammern und Schmieden. Der Generator stellt diese beiden vorhandenen Dateien als lokalen Testlord RaidFarmControl bereit. Der Runner prüft beide SHA-256-Werte. Der Kontrolllauf verwendet die Raid-Zulassung für Tunnelgräber und die separate Raid-Zielkorrektur ausgeschaltet. GuildFarm verwendet danach die bestehende Gilden-Fixture mit eingeschalteter Tunnelgräber-Zulassung. Beide Läufe setzen dieselbe Karte, Teams und Startplätze. Der KI-Lord und seine Burg unterscheiden sich im Kontrolllauf, damit die Ritter über ihre gewöhnliche Rekrutierung kommen.

Die korrigierte native Klickkachel ist (390,367). Auf 4spielerkarte.map mit SHA-256 17E118C1E809F599C824BAB2EEDDCCFE08F0574C13E5FD1731CA671809B3E9B3 liegen dort alle 100 Kacheln der zentrierten Farmparzelle (385,362) bis (394,371) auf freiem, ebenem Oasengras. Vanilla zentriert die 10×10-Parzelle in 0x90CD0. Der 3×3-Gebäudekern beginnt am Parzellenanker (385,362). Der Beobachter prüft dort die Gebäude-ID und ihre gespeicherten Ankerkoordinaten. Beide Aufrufe verwenden dieselbe Klickkachel. Die Paare nacheinander mit dem Paketaufruf oben an Run-Paired.ps1 übergeben.

    $control = & "$test/tools/New-RaidPairedScenarios.ps1" -Case FarmControl -FarmX 390 -FarmY 367
    # Den Kontrolllauf mit $control starten und auf den bestandenen Runner-Bericht warten.
    $guild = & "$test/tools/New-RaidPairedScenarios.ps1" -Case GuildFarm -FarmX 390 -FarmY 367 -ControlEvidence $controlRunDirectory

OnBuildingTileTakeDamage liefert die angreifende Spieler-ID. Die Testschritte vergleichen die Gebäude-HP vor und nach der nativen Schadensfunktion. Sie akzeptieren nur eine gleichzeitig zum selben Gebäude ausgerichtete Gruppe des erwarteten Typs in einem lebenden Raid-Slot. Mehrdeutige Einheiten- oder Gruppenkontexte bleiben offen. Für Tunnelgräber wird zusätzlich der native Angriffszustand 107 verlangt. Der Runner vergleicht auf beiden Peers Tick, Zielkachel, Gebäude- und Gruppenidentität, Speicherplatz und HP-Verlust. GuildFarm lässt sich für den gewählten Bauplatz erst mit einem bestandenen FarmControl-Lauf und demselben Schadensnachweis auf beiden Seiten erzeugen.

### Korrektur des Söldnerpostens aus Archiv-Saves

Die Auswertung von 247 lesbaren archivierten Speicherständen verglich je KI-Spieler den Link bei Offset 0x24C in Sektion 2022 mit demselben Eintrag in Sektion 4013. Alle 172 Treffer auf lebende, dem jeweiligen KI-Spieler gehörende Posten waren Typ 8 (STRUCT_BARRACKS_WOOD). Der AIV-Katalog nennt den zugehörigen Mapper 86 „Mercenary Post“. Die Vanilla-Erzeugung 0xB47E0 schickt Typ 8 über Registrierungskategorie 11 an 0xD0630. Die Kategorie schreibt bei erfolgreicher Platzierung genau den Link, den 0x40740 für den arabischen Schwertkämpfer liest. Der arabische Außenposten Typ 107 aus Lauf 005 erzeugt diesen Link beim Bau nicht.

In huntertest.sav ist Spieler 2 ohne Gilde im Harassment-Modus mit Posten 22/7331400, 39 bereiten Bauern und 2495 Gold. In test_stresstest4.sav erfüllt Spieler 2 dieselben sichtbaren Voraussetzungen mit Posten 367/1372576, 12 Bauern und 685757 Gold. Diese gespeicherten Zustände belegen die native Verknüpfung. Der erste Save führt die Vanilla-Ratte, deren archivierte AIC mit 24,24,22 raidet. Im zweiten Save liefert der extrahierte Saladin-Stresstest-Lord die Raid-Liste 74,0. Die zwei passenden Köpfe des Koop-Archivs blieben bezüglich der AIC offen, da der Extraktor ihr Restart-Format 102 nicht liest. Für den eigentlichen Ausweichnachweis ist daher die neue NoGuild-Fixture mit AIC 5,75 vorgesehen.

Der korrigierte automatisierte NoGuild-Fall stellt den geprüften Mapper 86 bereit und wartet auf eine lebende Gebäude-ID und Global-ID am tatsächlich verknüpften Posten. Im neuen Spiel müssen beide Peers vor der Rekrutierung guild=0, denselben mercenaryPost und die unveränderte Raid-Liste 5,75 melden. Danach muss die KI einen arabischen Schwertkämpfer natürlich in einen Raid-Slot rekrutieren. Bei fehlendem Link endet schon die Weltprüfung. Der Aufbau aus Lauf 005 reicht dafür nicht.

## Nachtest in der gesicherten Paarserie

Die Läufe 008 bis 011 fanden am 09.12.2026 statt. Die Kennungen stammen aus den jeweiligen Laufmetadaten.

| Lauf | Beobachtung |
| --- | --- |
| 008 FarmControl, (386,363), `paired-ca18e8480168` | Beide Peers bestätigten Simulation und Friedrichs Raid-Liste 28,0. Der Host-Bauauftrag erzeugte keinen als lebend bestätigten Apfelhof. Der Host-Bestand blieb vor und nach dem Auftrag bis zum Abbruch bei neun Gebäuden. Die zentrierte 10×10-Parzelle hat bei (384,358) und (385,358) unpassierbare Hangkacheln auf Höhe 130. Sie hat 96 Oasengraskacheln. Die vorherige Offline-Prüfung verwendete den falschen Parzellenursprung. Bei der anschließenden Prüfung des Testcodes fiel die Gebäudeabfrage am Klickpunkt auf. Der Test erwartet jetzt den echten Gebäudeanker. |
| 009 NoGuild, mit Fixes, `paired-785160afc01f` | Beide Peers sahen guild=0, den nativ verknüpften Söldnerposten 31/1011 und die Raid-Liste 5,75. Ab Tick 4900 protokollierten beide den natürlich rekrutierten arabischen Schwertkämpfer 1037 in Gruppe 4497/1110 auf Raid-Slot 184. Kein beobachteter Tunnelgräber. Alle 321 gemeinsamen Simulationsstichproben stimmten überein. Beide Runner-Szenarien bestanden. |
| 010 FarmControl, (390,367), `paired-a2d563fa09b4` | Die regulär gebaute Farm 89/1128 stand am Anker (385,362). Auf beiden Peers traf Friedrichs Rittergruppe 4329/1432 in Slot 180 bei Tick 9192. Die Farm fiel von 100 auf 30 HP. Alle 373 gemeinsamen Simulationsstichproben stimmten überein. |
| 011 GuildFarm, (390,367), mit Fixes, `paired-57e4787c9cf5` | Beide Peers sahen ab Tick 4900 den natürlich rekrutierten Tunnelgräber 1036 in Gruppe 4489/1141 in Slot 184. Ziel war Farm 54/1051 am selben Bauplatz. Bei Tick 5975 war der Tunnelgräber im Angriffszustand 107 mit Ziel-Global-ID 1051. Beide Peers meldeten bei Tick 5996 denselben Treffer von 100 auf 80 HP. In den Stichproben erschien kein Tunneleingang. Alle 245 gemeinsamen Simulationsstichproben stimmten überein. |

Die drei bestandenen Läufe hatten jeweils zwei menschliche Peers. Sie verwendeten die gleiche gesicherte Paketserie. Für 010 und 011 aktualisierte der Runner nur den Testbeobachter. Die separate Raid-Zielkorrektur war ausgeschaltet. Die Laufdaten und vollständigen Berichte liegen unter .work/a/paired in diesem Testworktree. SHA-256 der Ergebnisdateien

| Lauf | SHA-256 von result.json |
| --- | --- |
| 009 | ADCF583BA6F4C57DF1202D089250DB8B80F389ADA41DDDE28D6A7697F7B6137B |
| 010 | 9B5B330C51B28580031553287A2D976B41DEFC520A2BBD56393A378E994A2EA4 |
| 011 | CB5C62339AE209FB44E6A7683D3E86BDB992283BC74DFC158DDCEFA7C0C6DD6A |

Nach Lauf 011 schloss der Runner die gemeinsame Layout-Session. Die unabhängige SHA-256-Prüfung in .work/a/paired/011/raid-series-restore-proof.json bestätigte die Originale auf beiden Rechnern. Sie umfasst je 1275 Plugin-Dateien und 15 Patcher, die Configs und Profileinstellungen sowie 109 Host- und 16 Client-Saves einschließlich aller drei Autosaves. Beide Prozesse waren beendet und die Rollback-Verzeichnisse entfernt.

## Standalone-Nachtest vom 10. Dezember 2026

BugfixesAndQoL 1.0.258, APIShared 0.87.4 (`00870398`) und Script Extender 2.15.2.
Beide Peers bestätigten bei beiden Läufen das Fehlen des externen Fixes.

| Lauf | Status und Beobachtung auf beiden PCs |
| --- | --- |
| [197](../../.work/a/paired/197/result.json) (`paired-76c6b879e307`) | **Ausweichrekrutierung bestanden.** Ohne Gilde verknüpfte die KI den Söldnerposten 31/1011. Bei Tick 4900 trat der natürlich rekrutierte arabische Schwertkämpfer 1037 in Gruppe 4497/1113 auf Raid-Slot 184 ein. Alle 319 gemeinsamen Simulationsstichproben stimmten überein. Darin erschien kein Tunnelgräber. |
| [198](../../.work/a/paired/198/result.json) (`paired-e18a762d1860`) | **Save/Load bestanden.** Beide Peers luden bei Tick 5064. Die Tunnelgräber 1036 und 1047 standen vor dem Speichern bei Tick 5050 und nach dem Laden bei Tick 5075 in derselben Gruppe 4489/1135 auf Raid-Slot 184. Alle 338 gemeinsamen Simulationsstichproben stimmten überein. |

Ein zusätzlicher natürlicher Raid-Rekrut nach dem Laden bleibt offen. Im Nachlauf wurde die KI im Modus Siege beobachtet. Der Save/Load-Nachweis gilt für den in Lauf 198 neu erzeugten Spielstand.

| Datei | SHA-256 |
| --- | --- |
| `197/result.json` | `047A4B0C5F607BC66763C1627C76B31042EADEFC80336A1B7A3AD08AF12C1872` |
| `198/result.json` | `C661CCCB179555D4C1025645524B3B96D38DB43531A74583434F28205C537324` |
| Abschließende Rücksicherung | `126C9498F5F8FC8672203C0942FBAC93E13BD9A89DE5244DAF9F55269C03CD37` |

Nach beiden Läufen wurden die ursprünglichen Einstellungen, BepInEx-Konfigurationen, Plugins und Patcher sowie 109 Host- und 16 Client-Spielstände einschließlich aller drei Autosaves per Hash bestätigt. Beide Spielprozesse waren beendet und die Rollback-Sitzungen geschlossen. [Erste Rücksicherung](../../.work/a/raid-followup-live/002/restore-proof.json) · [Abschließende Rücksicherung](../../.work/a/raid-followup-live/003/restore-proof.json) · [Beobachtungen und Hashliste](../../.work/a/raid-followup-live/003/ABNAHME.md)
