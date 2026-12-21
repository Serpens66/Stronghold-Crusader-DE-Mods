# Vanilla QoL 0.1.0 – Stand der Testfassung

Der [Plan](../VanillaMultiplayer-Plan.md) ist teilweise umgesetzt. Von den 51 Client-Einträgen von BugfixesAndQoL sind 23 enthalten, 12 teilweise umgesetzt und 15 offen. Ein Eintrag setzt den bewusst ausgeschlossenen Fixes-Mod voraus. Die Zählung folgt den Optionen einschließlich der Einzelwerte für Geschossspuren. Alle 109 Tabellenzeilen des [Inventars](../VanillaMultiplayer-Inventar.md) sind unten einzeln zugeordnet. Überschneidungen zwischen Mods werden nicht addiert.

**Enthalten** bezeichnet vorhandenen Code. **Teilweise** kennzeichnet Unterschiede zum Original. **Offen** bedeutet, dass Umsetzung oder Nachweis fehlt. Daraus folgt keine grundsätzliche technische Unmöglichkeit. **Entfällt** kennzeichnet eine fremde Abhängigkeit oder eine gemeinsame Regel außerhalb des lokalen Umfangs. Der [Testbericht](Testbericht.md) nennt die im Spiel geprüften Fälle.

## Technische Grundlage

Die reguläre Installation des untersuchten Script Extenders trennt die Lobby über den eigenen Mehrspielerpfad. Seine Einstufung lokaler Mods gilt im Extender-Verbund. Ein Vanilla-Mitspieler nutzt diesen Pfad nicht. Das neue Plugin registriert keine Lobbykennung, kein eigenes Datenpaket und keine zusätzliche Speichersektion. Die eigene DLL verwendet BepInEx, HarmonyX, MonoMod, Unity, Noesis, Steamworks und die verwaltete Spielassembly. Gemeinsam genutzter Quellcode für JSON, persönliche Dateien und Logging wird beim Build einkompiliert. Der Betrieb benötigt keine weiteren Mods.

Das Plugin greift über verwaltete Spielmethoden auf Eingabe und Anzeige zu. Der Start in Awake registriert prozessweit gehaltene Hooks. Die Gesten werden erst an die fertigen HUD-Elemente gebunden. Die Anzeige für Zuschauer hängt am laufenden Director, die Beschriftung der Bauvorschau an GameMap. Der Loader prüft die drei Konfliktattribute vor dem Laden. Es gibt keine automatische Deinstallation oder Umschaltung. Der Mod ändert keine Bytes in CrusaderDE.dll.

Das Paket lässt sich mit `build.bat /nopause` unter PowerShell 7 und dem installierten .NET SDK erzeugen. Das Skript benötigt die verwalteten Spieldateien und die Originaldateien von BepInEx 5.4.23.5 im angegebenen Spielordner. Die Prüfsummen in loader.sha256 wurden mit dem offiziellen Windows-x64-Archiv verglichen. Das Archiv selbst hat SHA-256 `82F9878551030F54657792C0740D9D51A09500EEAE1FBA21106B0C441E6732C4`. Die geprüfte Assembly-CSharp.dll hat SHA-256 `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`.

[Offline-Prüfungen](Check.cs) kontrollieren unter anderem die echten Methoden und Feldtypen, ausgewählte Änderungen am Zwischencode, Konfliktattribute, Warengrenzen, Anzeigewerte und Dateipfade. Beim Solo-Laden bleibt die Prüfung auf den Zwischencode beschränkt, da die Desktop-Testlaufzeit eine Unity-Überladung von String.Split nicht bereitstellt. Der separate Lesetest mit lokalen AIV-Dateien erfasste 15 Pläne und ein Medienarchiv. Es gab keinen Spielstart und keinen Netzwerkversuch. Die [Testliste](Spieltests.md) enthält die offenen Praxisschritte.

## Anzeige und Ton

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [Auflösung bei Start und Menüwechsel erhalten](../BugfixesAndQoL/src/CameraDisplay/DisplayResolutionPersistenceHook.cs "PreserveDisplayResolution") | Enthalten | DisplayResolutionPersistenceHook schützt die gewählte Auflösung. |
| [Startschutz für HUD und Minikarte](../BugfixesAndQoL/src/CameraDisplay/StartupUiReadinessGuardHook.cs "EnableStartupUiReadinessGuard") | Enthalten | StartupUiReadinessGuardHook prüft die HUD-Referenzen vor dem ersten Update. |
| [Nervöse Sprachnachrichten eigener Lords](../BugfixesAndQoL/src/Notifications/CustomLordNervousSpeechFix.cs "EnableCustomLordNervousSpeechFix") | Enthalten | CustomLordNervousSpeechFix korrigiert zwei Sprachdateipfade. |
| [Fehlende Schuttseite an Grabenkante](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableRuinTerrainSideFix") | Offen | Die Auswahl der seitlichen Schuttgrafik an Gräben ist noch nicht geprüft. |
| [Höhe der Zielmarke am Torhaus](../BugfixesAndQoL/src/GateRouting/GatehouseTargetMarkerHeightHook.cs "EnableGatehouseTargetMarkerHeightFix") | Offen | Die Höhenberechnung benötigt den Torhaus- und Zielkontext. Die bisherige Implementierung liest ihn aus der nativen Spielwelt. |
| [Seitenzahl im Truppenpanel](../BugfixesAndQoL/src/Hud/TroopPanelPageCountFix.cs "EnableTroopPanelPageCountFix") | Enthalten | TroopPanelPageCountFix berechnet die Seiten neu und korrigiert die Grenzen bei 17 und 25 Typen. |
| [Vanilla-Optimierungen](../BugfixesAndQoL/src/VanillaPerformance/VanillaPerformanceFeature.cs "EnableVanillaPerformanceOptimizations") | Teilweise | RadarRebindOptimization vermeidet erneute Bindung desselben Bildes. Die Thread-, Verdienst-, Erfolgs- und Gruppierungsoptimierungen fehlen. |
| [Sprite-Atlanten zusammenführen](../BugfixesAndQoL/src/VanillaPerformance/VanillaPerformanceFeature.cs "SpriteSheetMergeModeIndex") | Offen | Der Vergleich von D3D11-Texturformaten, Speicherbudget und Bildergebnis fehlt. |
| [KI- und Ereignismeldungen per Rechtsklick beenden](../BugfixesAndQoL/src/Notifications/NotificationSkipFeature.cs "EnableCompleteNotificationSkipOnClick") | Teilweise | RadarTools beendet ein zugeordnetes Video mit laufender Sprache. Reine Textmeldungen und die interne Wartezeit bleiben. |
| [Lebenspunkte ausgewählter Truppen](../BugfixesAndQoL/src/Hud/SelectedUnitHealthFeature.cs "ShowSelectedUnitHealth") | Offen | Die Auswahl liefert IDs und Typen, aber keine verifizierten aktuellen und maximalen Trefferpunkte pro ausgewählter Einheit. |
| [Geschossspuren zeichnen](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "EnableProjectileTrails") | Teilweise | Trails zeichnet Linien für Pfeile, Bolzen und den zusätzlichen Geschosstyp 24 aus der lokalen Darstellung. Keine Kopien der Geschosssprites. |
| [Länge der Geschossspuren](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "ProjectileTrailLength") | Enthalten | TrailLength von 0 bis 10, Vorgabe 5 sichtbare Aktualisierungen. |
| [Höchstzahl der Geschossspuren](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "ProjectileTrailMaximum") | Enthalten | TrailMaximum von 0 bis 60000, Vorgabe 10000 Segmente. |
| [Fremde markierte Truppen im HUD](../BugfixesAndQoL/src/Hud/ForeignTroopHudRuntime.cs "ShowForeignTroopHud") | Offen | Besitzer, Sichtbarkeit und gültige Fremdauswahl sind für den zusätzlichen HUD-Block noch nicht geprüft. |
| [Lebensbalken beschädigter Einheiten und Gebäude](../BugfixesAndQoL/src/Hud/DamagedHealthBarsRuntime.cs "EnableDamagedHealthBars") | Offen | Es fehlt die Aufbereitung der Lebenspunkte für unselektierte Einheiten und Gebäude. Alt+H ist unbelegt. |
| [Countdowns](../BugfixesAndQoL/src/Hud/TimerCountdownFeature.cs "ShowCountdownTimers") | Enthalten | LocalControls und Presentation ergänzen das Zeitfeld, das Ziel und das Briefing. |
| [Teamzeichen auf beiden Statistikseiten](../BugfixesAndQoL/src/Hud/StatisticsTeamBadges.cs "StatisticsTeamBadgeMode") | Enthalten | Statistics bindet Spielsymbole anhand der sortierten Zeilen auf beiden Seiten ein. Die alternative Symbolgrafik fehlt. |
| [Letztes Videobild während Sprache halten](../BugfixesAndQoL/src/Notifications/NotificationLastFrameFeature.cs "EnableNotificationLastFrame") | Teilweise | HoldVideoFrame hält das Videoelement sichtbar. Ob der Decoder das letzte Bild hält, ist ungetestet. |
| [Lautstärke arabischer Schwertkämpfer im Leerlauf](../BugfixesAndQoL/src/Buildings/ArabianIdleSoundRuntime.cs "ArabianIdleSoundVolumePercent") | Offen | Effekt 180 allein erlaubt keine zuverlässige Abgrenzung des Leerlaufs. Die globale Lautstärke bleibt unverändert. |

## Eingabe und Weltkarte

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [Minikarte beim Ziehen dem Cursor folgen lassen](../BugfixesAndQoL/src/CameraDisplay/MinimapInputFeature.cs "EnableMinimapCursorFollowFix") | Enthalten | MinimapInputFeature verfolgt den Mauszeiger während der Geste. |
| [„Hier angreifen“ aktivieren und abbrechen](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableAttackHereModeFix") | Offen | Der verwaltete Angriffsbefehl wird auch für Tunnel und Öl verwendet. Ein sicherer Abbruchpfad je Modus fehlt. |
| [Entlassene Einheiten aus Kontrollgruppen entfernen](../BugfixesAndQoL/src/LordAndControlGroups/ControlGroupDisbandCleanupRuntime.cs "EnableDisbandedUnitControlGroupCleanup") | Offen | Die Gruppenzuordnung nach einer Entlassung ist in der verwalteten Auswahl nicht vollständig enthalten. |
| [Abrisscursor bei Gegnernähe](../BugfixesAndQoL/src/Buildings/EnemyProximityBulldozeCursorHook.cs "EnableEnemyProximityBulldozeCursorFix") | Offen | Eine verifizierte Anzeige der nativen Ablehnungsgründe vor dem Klick fehlt. |
| [Verbündete automatisch beliefern](../BugfixesAndQoL/src/AutoSend/AutoSendRuntime.cs "EnableAutoSend") | Teilweise | Deliveries sendet bestätigte periodische Festmengen per Ally_SendGoods. Reserve und Intervall sind lokal. Keine Empfängergrenzen, Chatnachrichten oder Regelspeicherung. |
| [Bauvorschau und Bodenanforderungen](../BugfixesAndQoL/src/BuildPreview/BuildPreviewRuntime.cs "EnableImprovedBuildPreview") | Offen | Baugrund, Rohstoffvorkommen und Ausnahmen je Gebäudetyp sind noch nicht abgeglichen. |
| [Pech- und Grabenlinien](../BugfixesAndQoL/src/PitchMoatLines/PlacementRuntime.cs "EnablePitchMoatLines") | Offen | Die Folge einzelner Vanilla-Befehle für Pech und Graben ist für Kosten, Abbruch und Wiederholungen ungeprüft. |
| [Flächenabriss](../BugfixesAndQoL/src/AreaDemolition/AreaDemolitionFeature.cs "EnableAreaDemolition") | Offen | Der Vanilla-Einzelabriss ist vorhanden. Es fehlen Prüfung der elf Filter, eindeutige Ziele und Behandlung überlappender Abrisse. |
| [Flächenbau](../BugfixesAndQoL/src/AreaConstruction/AreaConstructionFeature.cs "EnableAreaConstruction") | Offen | Einzelschritte, Materialverbrauch und die Sonderbehandlung des Steinbruchs sind ungeprüft. |
| [Mittelklick auf Truppensymbol](../BugfixesAndQoL/src/Hud/TroopHudMiddleClickCameraFeature.cs "EnableTroopHudMiddleClickCameraJump") | Teilweise | Presentation springt zum ersten passenden ausgewählten Sprite im lokalen Bestand. Außerhalb dieses Bestands erfolgt kein Sprung. |
| [Minikarte während Platzierung](../BugfixesAndQoL/src/CameraDisplay/MinimapInputFeature.cs "AllowMinimapWhilePlacingBuilding") | Enthalten | MinimapInputFeature lässt die Kartenbewegung beim Platzieren zu. |
| [Kartenmarkierungen](../BugfixesAndQoL/src/MapPings/PingRuntime.cs "EnableMapPings") | Teilweise | Mittelklick setzt einen lokalen Ring in der Minikarte. Keine Weltmarkierung und keine Übertragung an Mitspieler. |
| [Abbruch der Platzierung ohne Marschbefehl](../BugfixesAndQoL/src/Buildings/PlacementCancelMoveSuppressionFeature.cs "PreventMoveOrderOnPlacementCancel") | Enthalten | PlacementCancelMoveSuppressionFeature fängt den Abbruch im EditorDirector ab. |
| [Kamera mit Strg oder Alt bewegen](../BugfixesAndQoL/src/CameraDisplay/CameraMovementModifierHook.cs "AllowCameraMovementWithModifiers") | Enthalten | CameraMovementModifierHook behandelt beide Kameraachsen. |
| [Auflösungsabhängiger Zoom](../BugfixesAndQoL/src/CameraDisplay/ResolutionAwareZoomHook.cs "EnableResolutionAwareExtendedZoom") | Enthalten | ResolutionAwareZoomHook skaliert den Zoom nach Auflösung. |

## Menü, Lobby und Dateien

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [Dreifaches Gold eigener Trails vermeiden](../BugfixesAndQoL/src/Lobby/CustomTrailExtremeGoldFixHook.cs "EnableCustomTrailExtremeGoldFix") | Enthalten | CustomTrailExtremeGoldFixHook normalisiert die betroffene Trail-Eigenschaft beim Lesen und Speichern. |
| [Fixes-Nachrichtensperre lokal halten](../BugfixesAndQoL/src/BugfixesAndQoLPlugin.cs "KeepFixesSuppressMessagesLocal") | Entfällt | Das fremde Setting existiert ohne Fixes nicht. Die separate lokale Ausgabeoption bleibt offen. |
| [Laden, Speichern und Editor-Dialoge](../BugfixesAndQoL/src/Lobby/TrailDeletionViewModel.cs "ShowLoadSaveDialogControls") | Teilweise | VanillaMapEditorHook und TrailDeletionViewModel ergänzen Originalkarten, Schutz, fehlende Einträge, Tooltip, F6 und bestätigtes Löschen. Keine zusätzlichen XAML-Schaltflächen. |
| [Multiplayer-Spielstand alleine laden](../BugfixesAndQoL/src/Lobby/LobbySaveLoadingFeature.cs "EnableSoloMultiplayerSaveLoading") | Enthalten | LobbySaveLoadingFeature ergänzt den Solo-Hostfall. Keine Änderung der Spielerzuordnung. |
| [Ladeknopf im Gefecht sichtbar halten](../BugfixesAndQoL/src/Lobby/LobbySaveLoadingFeature.cs "FixSkirmishLoadButtonVisibility") | Enthalten | Der Ladeknopf wird nach der Einrichtung des Gefechts wieder eingeblendet. |
| [Kompakter Lobbychat](../BugfixesAndQoL/src/Lobby/CompactLobbyChatFeature.cs "EnableCompactLobbyChat") | Enthalten | CompactLobbyChatFeature formatiert den Vanilla-Chat nach dem Neuaufbau. |
| [Lokales automatisches Speichern](../BugfixesAndQoL/src/Lobby/LocalAutosaveRuntime.cs "EnableLocalAutosave") | Teilweise | Autosave arbeitet im Einzelspieler mit Intervall, Pausenprüfung und validierter temporärer Datei. Konfiguration vor dem Start, keine Menüsteuerung. |
| [Gelb in der Lobby kontrastreicher anzeigen](../BugfixesAndQoL/src/Lobby/LobbyYellowContrastFeature.cs "ImproveYellowLobbyContrast") | Enthalten | LobbyYellowContrastFeature verändert lokale Farben und Schilde. |
| [Kein Startgold in der Vorschau](../BugfixesAndQoL/src/Lobby/BriefingNoStartingGoldFixRegistration.cs "EnableBriefingNoStartingGoldFix") | Enthalten | Presentation verwendet die Startoptionen des Spiels und korrigiert die Goldanzeige nur für Menschen. |
| [Steam-Einladung im Spiel bestätigen](../BugfixesAndQoL/src/Multiplayer/SteamLobbyInvitePrompt.cs "EnableIngameSteamInvitePrompt") | Enthalten | SteamLobbyInvitePrompt prüft die Einladung und verwaltet eine eigene lokale Sperrliste. |
| [Lord-Auswahl nach Workshop-Upload behalten](../BugfixesAndQoL/src/Lobby/WorkshopUploadLordSelectionFix.cs "EnableWorkshopUploadLordSelectionFix") | Enthalten | WorkshopUploadLordSelectionFix erhält die Auswahl bei zwei Aktualisierungswegen. |
| [Lord-, AIV-, AIC- und Kartenlisten](../BugfixesAndQoL/src/Lobby/AiCastleSettingsListEnhancementHook.cs "EnableLordAndMapListEnhancements") | Teilweise | Kartenherkunft, klassische Kartengrößen, Kartenauswahl und Warnung für lange Namen. Keine Aliasdateien oder erweiterten Lord-, AIV- und AIC-Listen. |
| [Spielstand ohne ursprüngliche Karte retten](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableMissingMapSaveRecovery") | Offen | Die Dateizuordnung und das sichere Wiederherstellen bei fehlender Ursprungskarte sind ungeprüft. |

## Handel

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [Markttaste zum Hauptmenü des Marktes](../BugfixesAndQoL/src/Market/MarketKeyMainTradeMenuHook.cs "EnableMarketKeyMainMenuFix") | Enthalten | LocalControls führt aus den Unterseiten zum Markt zurück. |
| [Automatischer Verkauf bei Bestand über null](../BugfixesAndQoL/src/Market/AutoTradeSellZeroHook.cs "EnableAutoTradeSellZeroFix") | Enthalten | AutoTradeSellZeroHook verwendet den vorhandenen Autotrade_SetSell-Befehl. Keine Wiederholung nach der Übergabe. |
| [Strg und Shift bei Warenlieferungen](../BugfixesAndQoL/src/Market/AllyGoodsAmountModifierHook.cs "EnableAllyGoodsAmountModifiers") | Teilweise | LocalControls passt die angezeigte Gesamtmenge an. Die Beschriftung der einzelnen Schaltflächen bleibt unverändert. |
| [HD-Marktansicht](../BugfixesAndQoL/src/Market/HdMarketViewHook.cs "HdMarketView") | Teilweise | Market verwendet die HD-Reihenfolge bei Pfeilen und Warenwechsel. Die Anordnung der Kategorien bleibt unverändert. |

## Weitere Optionen aus BugfixesAndQoL

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [Shift-Reparatur](../BugfixesAndQoL/src/Buildings/ShiftRepairAllBuildingsHook.cs#L126) | Offen | RepairBuilding existiert, aber der vollständige Bestand eigener lebender, beschädigter und reparierbarer Gebäude ist noch nicht verifiziert. |
| [Strg-Einzelhandel](../BugfixesAndQoL/src/Market/CtrlMarketTradeHook.cs) | Offen | Die besondere Einzelmenge setzt im bisherigen Mod eine andere Marktvalidierung voraus. |
| [Einzelgebäude pausieren](../BugfixesAndQoL/src/Buildings/SingleBuildingPauseHook.cs) | Offen | Für ein einzelnes Gebäude fehlt die bestätigte Vanilla-Alternative zum eigenen Pausenbefehl. |
| [Minikartenfrequenz](../BugfixesAndQoL/src/VanillaPerformance/MinimapRefreshThrottle.cs) | Enthalten | RadarTools begrenzt Aktualisierungen bei unveränderter Ansicht auf 100 ms. Keine gemessene Leistungsaussage. |
| [Standardnachbilder ersetzen](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs) | Entfällt | Das Abschalten der Standardnachbilder ist im bisherigen Mod abgestimmt. Zusätzliche lokale Spuren bleiben separat. |
| [Lord im Truppen-HUD](../BugfixesAndQoL/src/LordAndControlGroups/LordUnitControlsFeature.cs) | Offen | Die ursprüngliche Typauswahl überspringt den Lord. Seine Einbindung ohne zusätzliche Befehle ist offen. |
| [Gerberanimation und Bergfriedflagge](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs) | Offen | Die Gerberanimation ist ungeprüft. Eine Änderung der synchronisierten Flaggendrehung entfällt. |
| [KI-Auswahl merken](../BugfixesAndQoL/src/Lobby/SkirmishAiSelectionMemoryHook.cs) | Offen | Die Übernahme gültiger KI-Pakete und persönlicher Presets nach dem Lobbywechsel fehlt. |
| [KI-Auswahl und Zufallsgegner](../BugfixesAndQoL/src/Lobby/) | Offen | Lokale Auswahlhilfen und Quellenfilter fehlen. Kein Eingriff in fremde Lobbyplätze. |
| [Shift-Tempo, Pause und Tempoobergrenze](../BugfixesAndQoL/src/Multiplayer/MultiplayerGameSpeedRuntime.cs) | Teilweise | LocalControls nutzt 5er- und 25er-Schritte im Einzelspieler. Pause und Multiplayer-Tempo bleiben beim Spiel. |
| [Lokale Gefechtsoptionen, Trail-Anpassung und Editorregionen](../BugfixesAndQoL/src/Lobby/) | Teilweise | Kartenwahl und Trail-Gold sind enthalten. Regionenauswahl und weitere Startoptionen fehlen. |
| [Statistik, Verbindungsabbruch und Wiederherstellung](../BugfixesAndQoL/src/Multiplayer/) | Teilweise | Teamzeichen und Zuschauerstatistik sind vorhanden. Keine gesonderte Sicherung beim Verbindungsabbruch und kein gemeinsames Wiederherstellungsverfahren. |
| [Workshop-Dateien](../BugfixesAndQoL/src/Lobby/WorkshopUploadLordSelectionFix.cs) | Teilweise | Auswahlkorrektur und Aktualisierung vorhandener Abonnements. Kein zusätzlicher Upload. |

## CastlePlanner

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| Clientfunktionen und Bauplan im HUD | Teilweise | Blueprint zeigt einen lokalen Plan mit Anker in der Bildschirmmitte. Keine automatische Positionierung am echten Bergfried und keine HUD-Taste. |
| Befestigungen, Gebäude, defensive Bodenobjekte, Angstfaktor | Teilweise | Vier farbige Gruppen im Kachelraster. Sonderformen, Gebäudesymbole und tatsächliche Spieltiefe sind nicht vollständig nachgebildet. |
| AIV-Auswahl und Tastenkürzel | Teilweise | Lokale AIV-Dateien aus CustomLords per Alt+B und Alt+N. Kein Katalog der eingebauten KI-Dateien. |
| Symbolgröße und Deckkraft | Enthalten | Scale und Opacity regeln die Markierungen. |
| Platzprüfung in der Lobby | Offen | Für die Lobby fehlen Geländeabgleich und Überlappungsprüfung. |
| KI-Bauplan für Zuschauer | Offen | Die tatsächlich aktive KI-Datei ist nicht zuverlässig ermittelt. Ein manuell ausgewählter Plan ist keine KI-Vorhersage. |
| Burg erzeugen und freie Ausrichtung der Startvorschau | Entfällt | Das Erzeugen einer Burg verändert die Startwelt. Alt+R dreht ausschließlich die lokale Vorschau. |

## Spectator

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| Clientfunktionen und Perspektivwechsel | Offen | Die Übersicht ist auf Zuschauer beschränkt. Ein Wechsel der Sicht und zugehöriger Berichte ist nicht implementiert. |
| Statistik während der Partie | Teilweise | ObserverPanel liest Spielstatistik und Rangpunkte für echte Zuschauer. |
| Lordübersicht per Krone, Ausgeschiedene einblenden | Teilweise | Alt+L zeigt gültige Teilnehmer einschließlich ausgeschiedener Spieler, sofern sie im Statistikdatensatz verbleiben. Keine Kronentaste. |
| Übersicht bei verborgenem HUD, Datum bei verborgenem HUD | Teilweise | Verdecktes HUD und Datumsposition per Konfiguration. Kein Verschieben per Maus. |
| Sortierspalte und absteigende Sortierung | Enthalten | Sortierspalte und Richtung per Konfiguration. Standard ist die aufsteigende Spielernummer. |
| [Kennzahlen](../Spectator/src/LordOverview/OverviewState.cs#L36) | Teilweise | Rangpunkte, verdientes Gold, Rekrutierungen und Tötungen. Keine aktuellen Gold-, Armee- oder Beliebtheitswerte. |
| Darstellung, Lord- und Werteraster | Teilweise | Eine Liste, keine Karten- oder Rasteransichten. |
| Testwerkzeuge, Einzelspieler-Testmodus, Spielersteuerung | Entfällt | Keine Teststeuerung in einer Spielerinstallation. |
| [Klassische schwebende Leiste](../Spectator/src/ToolbarThemePreference.cs) | Offen | Eine frei andockbare Leiste fehlt. |
| Ausgeschiedene zu Zuschauern machen | Entfällt | Eine Rollenänderung braucht die gemeinsame Spiellogik. |

## Pathfinding und ExtraFeatures

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [Pathfinding-Client und Gruppenabfrage](../Pathfinding/src/UnitCommands/Movement/UnitCommandPathRuntime.RegionEligibility.cs#L287) | Offen | Kein eigener Wegplaner. Ein gleichwertiger Vanilla-Aufrufer der Gruppenoptimierung wurde nicht nachgewiesen. |
| [Zielmarkierungen, Linien und Aufstellung](../Pathfinding/README.md#commands) | Offen | Die Daten zur Darstellung zuverlässiger Ziel- und Aufstellungslinien sind nicht erschlossen. |
| [Aufstellungsvorgaben](../Pathfinding/src/Formations/Feature/FormationFeature.cs#L31) | Offen | Eine gleichwertige Ausführung der Formationen mit Vanilla-Befehlen ist offen. |
| Shift-Ziele, Stop und Cursor | Offen | Separate Zielreihenfolge und Stoppverhalten fehlen. Die erweiterte Warteschlange setzt gemeinsame Modlogik voraus. |
| Wege, Leitern, Tore, Gräben, Feuer, Seuche und Bewegung | Entfällt | Veränderte Routen und Bewegung greifen in die Simulation ein. |
| [Reparaturhammer und Ressourcen](../ExtraFeatures/src/BuildingRepairHudRuntime.cs) | Offen | Die Vorschau von Reparaturkosten für weitere Ziele benötigt verifizierte Gebäudeinformationen. |
| [Tore, Auf- und Absitzen, Wirtschaft und Einheiten](../ExtraFeatures/README.md) | Entfällt | Diese Bedienfelder setzen zusätzliche Spielmechaniken voraus. |

## Weitere Komponenten

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [APIShared](../APIShared/docs/SCRIPT_EXTENDER_FIXES.md#popularity-display) – Maske am Lagerfeuer, automatisch | Enthalten | Presentation ordnet die Maskenbilder dem angezeigten Wert mit den Grenzen 40 und 60 zu. |
| [APIShared](../APIShared/docs/NATIVE_COMPATIBILITY.md) – Kapazitätsschutz der Regionssuche, an | Offen | Eine rein lokale Kapazitätskorrektur ohne andere Wegentscheidung ist nicht belegt. |
| [ExtendedData in APIShared](../APIShared/src/Trails/LordUpload/CustomLordUploadWorkflow.cs) – Lord-Dateien vor Upload prüfen | Offen | Lokale AIV-Dateien werden für die Vorschau eingelesen. Vor dem Workshop-Upload gibt es keine Lord-Prüfung. |
| [RandomEvents](../RandomEvents/src/RandomEventsSettingsViewModel.cs) | Entfällt | Ereignisse aus RandomEvents fehlen in Vanilla. |
| [StartConditions](../StartConditions/src/StartConditionsBriefingGoldRegistration.cs) | Entfällt | Nur die Vorschau ohne Startgold ist relevant, siehe Briefing. |
| [BuildingCosts](../BuildingCosts/), [UnitCosts](./UnitCosts/) | Entfällt | Die Kostenmodifikation ist nicht aktiv. |
| [BuildingLimit](../BuildingLimit/), [UnitLimit](./UnitLimit/src/UnitLimitRuntime.Tooltips.cs) | Entfällt | Keine geänderten Gebäudelimits. |
| [ImprovedHunters](../ImprovedHunters/) | Entfällt | Keine geänderte Gerbereiproduktion. |
| [ExtremePowers](../ExtremePowers/), [CheatMod](./CheatMod/) | Entfällt | Zusätzliche Fähigkeiten erfordern dieselben Spielregeln bei allen Teilnehmern. |
| [SerpsModsHost](../SerpsModsHost/src/SerpsModsHostPlugin.cs), [SerpPresets](./SerpPresets/) | Entfällt | Keine Modpack-Verwaltung. |
| [Shared](../Shared/), [AIVPlacement](./AIVPlacement/), [SerpsMods](./SerpsMods/), [APISharedWorkshop](./APISharedWorkshop/) | Entfällt | Hilfsfunktionen sind beim jeweiligen Verbraucher erfasst. |
| [Helpers](../Helpers/) und [Testmods](./Testmods/) | Entfällt | Keine eigenen Spielerfunktionen. |

## Script Extender

| Funktion | Stand | Umsetzung oder offene Frage |
|---|---|---|
| [Stronghold-4-Werbung überspringen](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/FrontendMenus_ILHooks.cs) | Enthalten | Plugin unterdrückt die Werbung beim Öffnen des Hauptmenüs. |
| [Geschwindigkeitsbereich und Schrittweite](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/Director_FrameRateControlILHooks.cs) | Teilweise | Tempotasten 5 bis 1500 nur lokal. Der Optionsregler bleibt unverändert. Beim MP-Start werden Sonderwerte zurückgesetzt. |
| [Chat außerhalb des Multiplayers](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/KeyManager_Update_ILHooks.cs) | Offen | Ein lokales Chatfenster außerhalb des Mehrspielers fehlt. |
| [Truppenaktionen im Editor](../shcde-script-extender/src/SHCDESE.BepInEx/Detours/BulkMapEditorDetours.cs#L103) | Offen | Kompatibilität der Editor-Truppenaktionen mit dem Vanilla-Kartenformat ist ungeprüft. |
| [Größenprüfung für Kartendateien](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/MapFileManager_MapFileSizeILHooks.cs) | Entfällt | Vanilla-Größenlimits bleiben erhalten. Eine einseitig akzeptierte größere Datei wäre beim Mitspieler nicht automatisch ladbar. |
| [Aktualisierung abonnierter Workshop-Inhalte](../shcde-script-extender/src/SHCDESE.BepInEx/API/Components/Workshop/WorkshopUpdateManager.cs#L30) | Enthalten | Presentation fordert veraltete Steam-Abonnements beim ersten Hauptmenü an und überspringt laufende Downloads. |
| KI-Nachrichten unterdrücken | Teilweise | SuppressMessages filtert Lord-Sprache und erkannte Lord-Videos im Spiel. Texte und Warteschlange bleiben erhalten. |
| Skripte und erweiterte Lords, Modarchive, eigene Medien, Logo, Modmenü und Mod-Netzwerk | Entfällt | Keine Skripte oder eigenen Netzwerk- und Archivformate. |
| Diagnose, Exporte, Mehrfachinstanzen, Steam-Initialisierung und Plugin-Verwaltung | Entfällt | Kein alternativer Launcher oder Plugin-Manager. |

## Fixes

Die arabische Balliste erhält den korrigierten grafischen Bezugspunkt in GameMap. Die optionale Unterdrückung von KI-Medien betrifft Sprache und erkannte Lord-Videos. Die bisherige Korrektur von Tempo und Haltung bei geänderter Gruppenauswahl ist nicht als rein lokal belegt. Automatisches Vorratslager, Bergfrieddrehung, KI-, Bau- und Wegregeln verändern die gemeinsame Startwelt oder Simulation und sind ausgeschlossen.

## Grenzen der Befehle

Die automatische Lieferung verwendet die lokale Warenauswahl, eine explizite Rückfrage und die normale Aktion Ally_SendGoods. Sie übergibt höchstens einen Auftrag je beobachtetem Spielzeitwert. Eine abgelehnte Übergabe entfernt die Regel. Der automatische Verkauf bei Bestand über null verwendet Autotrade_SetSell. Nach der Übergabe gibt es keinen erneuten Aufruf im Fehlerpfad. Ein lokaler Rückgabewert beweist weder Abzug noch Ankunft auf beiden PCs. Insbesondere Pausen, Warenknappheit, mehrere Aufträge, Bündniswechsel und erneutes Laden sind praktisch zu prüfen.

Für Flächenbau, Abriss, Linien und Reparaturen fehlt der vollständige Abgleich der nativen Ziel- und Kostenprüfung. Es wurden weder eigene Befehlsformate noch ungesicherte Speicherzugriffe als Ersatz eingeführt. Die erweiterte Auswahl fremder Truppen, Trefferpunkte und die Differenzierung des arabischen Schwertgeräuschs bleiben offene Portierungen.
