# VanillaQoL – Abgleich mit dem Entwicklungsstand

**Arbeitsstand, keine Freigabe.** Ausgangspunkt ist develop bei 73fe83ecb6f9a32c3df8f2761e9996db28aa3dbe einschließlich der lokalen Quellen. Die Tabelle bezieht sich auf den Kandidaten aus [build.ps1](build.ps1) mit `-Candidate`. Das bisherige [Funktionsverzeichnis](Funktionsstand.md) beschreibt die Vorgängerversion. Die Reihenfolge und die Referenzlinks bleiben zum Vergleich erhalten.

## Auswertung

„Vorhanden“ beschreibt einen Implementierungsweg. „Teilweise“ weist auf einen eingeschränkten Umfang oder einen noch ausstehenden Vergleich hin. „Offen“ bezeichnet fehlenden Nachweis oder fehlende Umsetzung. „Entfällt“ entspricht dem bisherigen Ausschluss. Eine Zeile mit Quelle ist kein Nachweis vollständiger Gleichheit. Reine Zuschauer-, Trail-, Workshop- und Editorfunktionen sind nur zur Bestandskontrolle aufgeführt. Die Spalte für VanillaQoL nennt Einstiegspunkte. Weitere Originalquellen stehen in [VanillaQoL.csproj](VanillaQoL.csproj).

## Prüfung vor einem Spielstart

1. Im Workspace `& ./VanillaQoL/build.ps1 -Candidate` in einem eigenen PowerShell-Prozess aufrufen. [Check.cs](Check.cs) prüft unter anderem die extrahierten Teilbäume bei 1080, 1440 und 2160 Pixeln Höhe, die Kartenreihenfolge und die gemeinsame Vorlagendatei mit temporären Daten. Die Standalone-Anpassungen betreffen unter anderem Assemblyverweise und dynamische Tooltipgrößen.
2. Aus dem Workspace [CheckMultiplayer.ps1](../Testmods/VanillaQoLTest/CheckMultiplayer.ps1) mit `-Package ./VanillaQoL/obj/VanillaQoL.candidate.zip` aufrufen. Der Test untersucht ausgewählte IL-Pfade, Rollen, Sperren, Rücksprünge und Aufrufstellen. Native Referenzen stehen in [NativeAudit.md](NativeAudit.md) und [Vanilla-Gleichlauf.md](Vanilla-Gleichlauf.md). Der Test beweist keinen Gleichlauf beliebiger Spielsituationen.
3. [CheckUi.ps1](../Testmods/VanillaQoLTest/CheckUi.ps1), [CheckAnchors.ps1](../Testmods/VanillaQoLTest/CheckAnchors.ps1) und [CheckSources.ps1](../Testmods/VanillaQoLTest/CheckSources.ps1) aus demselben Verzeichnis starten. Sie vergleichen Ressourcen, ausgewählte Bindungen, Einfügepunkte im extrahierten Vanilla-XAML, die Paket-DLL, Symbole, Quelldateien und öffentliche Spielmember. Fehlende Eigenschaften werden mit einem absichtlich falschen Namen gegengeprüft.
4. Vor Freigabe noch alle aktiven Adapter mit identischen Eingabefolgen gegen die Originale prüfen. Besonders relevant sind die Auflösung von Ressourcen im jeweiligen Noesis-Kontext, Namen und Ereignisse nach einem Fensterwechsel, Reihenfolge mehrerer Patches, Fokus, Scrollen und Hotkeys. Ein gleicher XML-Teilbaum allein belegt diese Eigenschaften nicht.
5. Erst danach isoliert im Einzelspieler mit dem geprüften Paket testen. Lobby und Partie mehrfach wechseln, Vorlagen speichern und laden, lange Namen, Auflösungen und Skalierung, Filter, Abbruch, Feindnähe, Preise, Empfängerwechsel und Save-Wechsel prüfen. Für dustyFPS2 die gleiche Kamera und Geschwindigkeit über 800 Schritte mit Vanilla und 0.6.1 vergleichen. Bildzeiten, Spitzen und Wiederholungen getrennt ausweisen. Echte gemischte Mehrspielertests verbleiben beim Nutzer.

## Funktionsverzeichnis

### Anzeige und Ton

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [Auflösung bei Start und Menüwechsel erhalten](../BugfixesAndQoL/src/CameraDisplay/DisplayResolutionPersistenceHook.cs "PreserveDisplayResolution") | [DisplayResolutionPersistenceHook](src/DisplayResolutionPersistenceHook.cs) | Vorhanden | DisplayResolutionPersistenceHook schützt die gewählte Auflösung. |
| [Startschutz für HUD und Minikarte](../BugfixesAndQoL/src/CameraDisplay/StartupUiReadinessGuardHook.cs "EnableStartupUiReadinessGuard") | [StartupUiReadinessGuardHook](src/StartupUiReadinessGuardHook.cs) | Vorhanden | StartupUiReadinessGuardHook prüft die HUD-Referenzen vor dem ersten Update. |
| [Nervöse Sprachnachrichten eigener Lords](../BugfixesAndQoL/src/Notifications/CustomLordNervousSpeechFix.cs "EnableCustomLordNervousSpeechFix") | [CustomLordNervousSpeechFix](src/CustomLordNervousSpeechFix.cs) | Vorhanden | CustomLordNervousSpeechFix korrigiert zwei Sprachdateipfade. |
| [Fehlende Schuttseite an Grabenkante](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableRuinTerrainSideFix") | [MapGraphics](src/MapGraphics.cs) | Vorhanden | MapGraphics ergänzt die gewöhnliche Seite 9/1 bei passender Ruinengrafik, fehlender Seite und drei bestätigten Höhenwerten. Sichttest am Graben ausstehend. |
| [Höhe der Zielmarke am Torhaus](../BugfixesAndQoL/src/GateRouting/GatehouseTargetMarkerHeightHook.cs "EnableGatehouseTargetMarkerHeightFix") | [WorldView](src/WorldView.cs) | Vorhanden | WorldView korrigiert die Klickanimation und das dauerhafte Ziel an den beiden steinernen Torhaustypen. Erhöhte Dächer und flache Darstellung bleiben unverändert. |
| [Seitenzahl im Truppenpanel](../BugfixesAndQoL/src/Hud/TroopPanelPageCountFix.cs "EnableTroopPanelPageCountFix") | [TroopPanelPageCountFix](src/TroopPanelPageCountFix.cs) | Vorhanden | TroopPanelPageCountFix berechnet die Seiten neu und korrigiert die Grenzen bei 17 und 25 Typen. |
| [Vanilla-Optimierungen](../BugfixesAndQoL/src/VanillaPerformance/VanillaPerformanceFeature.cs "EnableVanillaPerformanceOptimizations") | [RadarRebindOptimization](src/RadarRebindOptimization.cs), [AlliesPip](src/AlliesPip.cs) | Teilweise | RadarRebindOptimization vermeidet erneute Bindung desselben Bildes. Bei belegter Spielsperre behält die Leuchte für Verbündetenanfragen ihren Wert und holt die fällige Rangabfrage beim nächsten freien HUD-Aufruf nach. Andere Rangabfragen, Erfolgswerte, Simulationsthread und Gruppierung bleiben unverändert. |
| [Sprite-Atlanten zusammenführen](../BugfixesAndQoL/src/VanillaPerformance/VanillaPerformanceFeature.cs "SpriteSheetMergeModeIndex") | – | Offen | Der Vergleich von D3D11-Texturformaten, Speicherbudget und Bildergebnis fehlt. |
| [KI- und Ereignismeldungen per Rechtsklick beenden](../BugfixesAndQoL/src/Notifications/NotificationSkipFeature.cs "EnableCompleteNotificationSkipOnClick") | [RadarTools](src/RadarTools.cs) | Teilweise | RadarTools beendet ein zugeordnetes Video mit laufender Sprache. Reine Textmeldungen und die interne Wartezeit bleiben. |
| [Lebenspunkte ausgewählter Truppen](../BugfixesAndQoL/src/Hud/SelectedUnitHealthFeature.cs "ShowSelectedUnitHealth") | [TroopCards](src/TroopCards.cs), [TroopBindings](src/TroopBindings.cs) | Teilweise | Originale acht HUD-Plätze und Gesundheitsmodell. Zuordnung zum sichtbaren Typ und Seitenwechsel separat prüfen. |
| [Geschossspuren zeichnen](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "EnableProjectileTrails") | [Trails](src/Trails.cs) | Vorhanden | Der Mod zeichnet Nachbilder aus der Geometrie, Textur und Position der tatsächlich sichtbaren Geschosse der Typen 1, 7 und 24. Ein dynamisches Mesh bündelt sie nach Textur. |
| [Länge der Geschossspuren](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "ProjectileTrailLength") | [Trails](src/Trails.cs) | Vorhanden | TrailLength von 0 bis 10, Vorgabe 5 sichtbare Aktualisierungen. |
| [Höchstzahl der Geschossspuren](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "ProjectileTrailMaximum") | [Trails](src/Trails.cs) | Vorhanden | TrailMaximum von 0 bis 60000, Vorgabe 10000 Segmente. |
| [Fremde markierte Truppen im HUD](../BugfixesAndQoL/src/Hud/ForeignTroopHudRuntime.cs "ShowForeignTroopHud") | [TroopCards](src/TroopCards.cs) | Teilweise | Originales ForeignTroopHudView mit Porträts, Spielerfarben und Gruppierung. Lokale Ermittlung über sichtbare Sprites. |
| [Lebensbalken beschädigter Einheiten und Gebäude](../BugfixesAndQoL/src/Hud/DamagedHealthBarsRuntime.cs "EnableDamagedHealthBars") | [HealthDisplay](src/HealthDisplay.cs) | Teilweise | HealthShortcut ist konfigurierbar, None deaktiviert es. Alt+H schaltet standardmäßig die Balken um. Einheiten alle 120 ms, Gebäude alle 600 ms. Auch für fremde gewöhnliche Produktionsgebäude, Wohnhäuser, Tore und Türme im Bild. Ausgenommen sind unter anderem versteckte Fallen. |
| [Countdowns](../BugfixesAndQoL/src/Hud/TimerCountdownFeature.cs "ShowCountdownTimers") | [LocalControls](src/LocalControls.cs), [Presentation](src/Presentation.cs) | Vorhanden | LocalControls und Presentation ergänzen das Zeitfeld, das Ziel und das Briefing. |
| [Teamzeichen auf beiden Statistikseiten](../BugfixesAndQoL/src/Hud/StatisticsTeamBadges.cs "StatisticsTeamBadgeMode") | [Statistics](src/Statistics.cs) | Teilweise | Statistics bindet Spielsymbole anhand der sortierten Zeilen auf beiden Seiten ein. Die alternative Symbolgrafik fehlt. |
| [Letztes Videobild während Sprache halten](../BugfixesAndQoL/src/Notifications/NotificationLastFrameFeature.cs "EnableNotificationLastFrame") | [LocalControls](src/LocalControls.cs) | Teilweise | HoldVideoFrame hält das Videoelement sichtbar. Ob der Decoder das letzte Bild hält, ist ungetestet. |
| [Lautstärke arabischer Schwertkämpfer im Leerlauf](../BugfixesAndQoL/src/Buildings/ArabianIdleSoundRuntime.cs "ArabianIdleSoundVolumePercent") | – | Offen | Effekt 180 allein erlaubt keine zuverlässige Abgrenzung des Leerlaufs. Die globale Lautstärke bleibt unverändert. |

### Eingabe und Weltkarte

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [Minikarte beim Ziehen dem Cursor folgen lassen](../BugfixesAndQoL/src/CameraDisplay/MinimapInputFeature.cs "EnableMinimapCursorFollowFix") | [MinimapInputFeature](src/MinimapInputFeature.cs) | Vorhanden | MinimapInputFeature verfolgt den Mauszeiger während der Geste. |
| [„Hier angreifen“ aktivieren und abbrechen](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableAttackHereModeFix") | [LocalInputSites](src/LocalInputSites.cs) | Vorhanden | Zweiter Klick beendet den normalen Zielmodus. Auch nach Übergabe eines erzwungenen Mauer- oder Gebäudeangriffs endet der Modus. Stopp, Öl und Tunnel behalten ihr Verhalten. |
| [Entlassene Einheiten aus Kontrollgruppen entfernen](../BugfixesAndQoL/src/LordAndControlGroups/ControlGroupDisbandCleanupRuntime.cs "EnableDisbandedUnitControlGroupCleanup") | [LocalInputSites](src/LocalInputSites.cs), [ControlGroupOverlay](src/ControlGroupOverlay.cs), [ControlGroupNumbers](src/ControlGroupNumbers.cs) | Vorhanden | Zusätzlich Gruppenleiste mit Pin und Nummern aus der lokalen Anzeige. Nummern lesen die Gruppenzuordnung. |
| [Abrisscursor bei Gegnernähe](../BugfixesAndQoL/src/Buildings/EnemyProximityBulldozeCursorHook.cs "EnableEnemyProximityBulldozeCursorFix") | [BuildingOrders](src/BuildingOrders.cs) | Teilweise | Der normale Löschcursor zeigt die Sperre anhand der Gegnerliste und des Gebäudeursprungs. Nur im normalen Abrissmodus, keine vollständige Prüfung aller Abrissgründe. |
| [Verbündete automatisch beliefern](../BugfixesAndQoL/src/AutoSend/AutoSendRuntime.cs "EnableAutoSend") | [DeliveryMenu](src/DeliveryMenu.cs), [Deliveries](src/Deliveries.cs), [AllyServices](src/AllyServices.cs) | Teilweise | Originale AutoSend-Ansicht und Mengenplanung. Versand per Ally_SendGoods. Kein synchronisierter Chat oder geteilter Empfängerbestand. Vorlagensteuerung über Modifikatortasten bleibt abweichend. |
| [Bauvorschau und Bodenanforderungen](../BugfixesAndQoL/src/BuildPreview/BuildPreviewRuntime.cs "EnableImprovedBuildPreview") | [GroundTooltip](src/GroundTooltip.cs), [MapGraphics](src/MapGraphics.cs) | Teilweise | Bodenhinweise, Warnpalette im temporären Bildpuffer und Vorschau. Die Bedingungen bilden keine vollständige native Bauprüfung ab. |
| [Pech- und Grabenlinien](../BugfixesAndQoL/src/PitchMoatLines/PlacementRuntime.cs "EnablePitchMoatLines") | – | Offen | Die Folge einzelner Vanilla-Befehle für Pech und Graben ist für Kosten, Abbruch und Wiederholungen ungeprüft. |
| [Flächenabriss](../BugfixesAndQoL/src/AreaDemolition/AreaDemolitionFeature.cs "EnableAreaDemolition") | [AreaOrders](src/AreaOrders.cs), [DemolitionMenu](src/DemolitionMenu.cs), [DemolitionPreview](src/DemolitionPreview.cs) | Teilweise | DemolitionView mit elf Filtern, Shift-Typwahl und pixelgenauer Ziehgeste. Auswahl über projizierte Geometrie und bestätigte Vorschau. Zielgrenzen siehe [Gleichlauf](Vanilla-Gleichlauf.md). |
| [Flächenbau](../BugfixesAndQoL/src/AreaConstruction/AreaConstructionFeature.cs "EnableAreaConstruction") | [AreaOrders](src/AreaOrders.cs), [BuildSprites](src/BuildSprites.cs) | Teilweise | GhostView und Originalraster für unterstützte Werkzeuge. Kein Mehrfachsteinbruch, keine vollständige Prüfung aller Gelände- und Straßenvarianten. |
| [Mittelklick auf Truppensymbol](../BugfixesAndQoL/src/Hud/TroopHudMiddleClickCameraFeature.cs "EnableTroopHudMiddleClickCameraJump") | [Presentation](src/Presentation.cs) | Vorhanden | Der erste passende Sprite hat Vorrang. Für eigene ausgewählte Truppen außerhalb des Bildes nutzt die Kamera die verifizierte Kachel. |
| [Minikarte während Platzierung](../BugfixesAndQoL/src/CameraDisplay/MinimapInputFeature.cs "AllowMinimapWhilePlacingBuilding") | [MinimapInputFeature](src/MinimapInputFeature.cs) | Vorhanden | MinimapInputFeature lässt die Kartenbewegung beim Platzieren zu. |
| [Kartenmarkierungen](../BugfixesAndQoL/src/MapPings/PingRuntime.cs "EnableMapPings") | [RadarTools](src/RadarTools.cs) | Teilweise | Mittelklick und Alt+P verbinden die lokale Welt- und Minikartenmarkierung über die Projektion des angezeigten Bildpuffers. Bei fehlender Projektion bleibt die Ausgangsansicht. Ohne Netzwerkversand. |
| [Abbruch der Platzierung ohne Marschbefehl](../BugfixesAndQoL/src/Buildings/PlacementCancelMoveSuppressionFeature.cs "PreventMoveOrderOnPlacementCancel") | [PlacementCancelMoveSuppressionFeature](src/PlacementCancelMoveSuppressionFeature.cs) | Vorhanden | PlacementCancelMoveSuppressionFeature fängt den Abbruch im EditorDirector ab. |
| [Kamera mit Strg oder Alt bewegen](../BugfixesAndQoL/src/CameraDisplay/CameraMovementModifierHook.cs "AllowCameraMovementWithModifiers") | [CameraMovementModifierHook](src/CameraMovementModifierHook.cs) | Vorhanden | CameraMovementModifierHook behandelt beide Kameraachsen. |
| [Auflösungsabhängiger Zoom](../BugfixesAndQoL/src/CameraDisplay/ResolutionAwareZoomHook.cs "EnableResolutionAwareExtendedZoom") | [ResolutionAwareZoomHook](src/ResolutionAwareZoomHook.cs) | Vorhanden | ResolutionAwareZoomHook skaliert den Zoom nach Auflösung. |

### Menü, Lobby und Dateien

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [Dreifaches Gold eigener Trails vermeiden](../BugfixesAndQoL/src/Lobby/CustomTrailExtremeGoldFixHook.cs "EnableCustomTrailExtremeGoldFix") | [CustomTrailExtremeGoldFixHook](src/CustomTrailExtremeGoldFixHook.cs) | Vorhanden | CustomTrailExtremeGoldFixHook normalisiert die betroffene Trail-Eigenschaft beim Lesen und Speichern. |
| [Fixes-Nachrichtensperre lokal halten](../BugfixesAndQoL/src/BugfixesAndQoLPlugin.cs "KeepFixesSuppressMessagesLocal") | – | Entfällt | Das fremde Setting existiert ohne Fixes nicht. Die lokale Ausgabeoption heißt SuppressMessages. |
| [Laden, Speichern und Editor-Dialoge](../BugfixesAndQoL/src/Lobby/TrailDeletionViewModel.cs "ShowLoadSaveDialogControls") | [SavegameFix](src/SavegameFix.cs) | Teilweise | Originalkarten, Schutz, fehlende Einträge, Tooltip, F6 und bestätigtes Löschen. Wo das Spiel kein eigenes Kontextmenü anbietet, öffnet ein Rechtsklick die Aktionen für die Auswahl. Zusätzliche Leiste für Multiplayer-Spielstände bei passendem Listencontainer. |
| [Multiplayer-Spielstand alleine laden](../BugfixesAndQoL/src/Lobby/LobbySaveLoadingFeature.cs "EnableSoloMultiplayerSaveLoading") | [LobbySaveLoadingFeature](src/LobbySaveLoadingFeature.cs) | Vorhanden | LobbySaveLoadingFeature ergänzt den Solo-Hostfall. Keine Änderung der Spielerzuordnung. |
| [Ladeknopf im Gefecht sichtbar halten](../BugfixesAndQoL/src/Lobby/LobbySaveLoadingFeature.cs "FixSkirmishLoadButtonVisibility") | [LobbySaveLoadingFeature](src/LobbySaveLoadingFeature.cs) | Vorhanden | Der Ladeknopf wird nach der Einrichtung des Gefechts wieder eingeblendet. |
| [Kompakter Lobbychat](../BugfixesAndQoL/src/Lobby/CompactLobbyChatFeature.cs "EnableCompactLobbyChat") | [CompactLobbyChatFeature](src/CompactLobbyChatFeature.cs) | Vorhanden | CompactLobbyChatFeature formatiert den Vanilla-Chat nach dem Neuaufbau. |
| [Lokales automatisches Speichern](../BugfixesAndQoL/src/Lobby/LocalAutosaveRuntime.cs "EnableLocalAutosave") | [Autosave](src/Autosave.cs) | Teilweise | Autosave arbeitet im Einzelspieler mit Intervall, Pausenprüfung und validierter temporärer Datei. Konfiguration vor dem Start, keine Menüsteuerung. |
| [Gelb in der Lobby kontrastreicher anzeigen](../BugfixesAndQoL/src/Lobby/LobbyYellowContrastFeature.cs "ImproveYellowLobbyContrast") | [LobbyYellowContrastFeature](src/LobbyYellowContrastFeature.cs) | Vorhanden | LobbyYellowContrastFeature verändert lokale Farben und Schilde. |
| [Kein Startgold in der Vorschau](../BugfixesAndQoL/src/Lobby/BriefingNoStartingGoldFixRegistration.cs "EnableBriefingNoStartingGoldFix") | [Presentation](src/Presentation.cs) | Vorhanden | Presentation verwendet die Startoptionen des Spiels und korrigiert die Goldanzeige nur für Menschen. |
| [Steam-Einladung im Spiel bestätigen](../BugfixesAndQoL/src/Multiplayer/SteamLobbyInvitePrompt.cs "EnableIngameSteamInvitePrompt") | [SteamLobbyInvitePrompt](src/SteamLobbyInvitePrompt.cs) | Vorhanden | SteamLobbyInvitePrompt prüft die Einladung und verwaltet eine eigene lokale Sperrliste. |
| [Lord-Auswahl nach Workshop-Upload behalten](../BugfixesAndQoL/src/Lobby/WorkshopUploadLordSelectionFix.cs "EnableWorkshopUploadLordSelectionFix") | [WorkshopUploadLordSelectionFix](src/WorkshopUploadLordSelectionFix.cs) | Vorhanden | WorkshopUploadLordSelectionFix erhält die Auswahl bei zwei Aktualisierungswegen. |
| [Lord-, AIV-, AIC- und Kartenlisten](../BugfixesAndQoL/src/Lobby/AiCastleSettingsListEnhancementHook.cs "EnableLordAndMapListEnhancements") | [MapOriginSortHook](src/MapOriginSortHook.cs), [LordLists](src/LordLists.cs), [LordProfiles](src/LordProfiles.cs), [CustomLordListEnhancementHook](src/CustomLordListEnhancementHook.cs) | Teilweise | Originaler Typkopf der Karte, Lordlisten, Suchfelder und AIC/AIV-Vorlagendialog. Der Host verwendet die gemeinsame AivAicPresets.json. Größere Vorlagen lassen sich nur unter neuem Namen verkürzt speichern. |
| [Spielstand ohne ursprüngliche Karte retten](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableMissingMapSaveRecovery") | [SavegameMissingMapFeature](src/SavegameMissingMapFeature.cs) | Vorhanden | Die Skirmish-Neustartdaten behalten bei fehlender Karte die Dateiidentität. Der Neustart bleibt gesperrt. Die Wiederherstellung wird bei aktiver Mehrspielerpartie nicht begonnen. |

### Handel

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [Markttaste zum Hauptmenü des Marktes](../BugfixesAndQoL/src/Market/MarketKeyMainTradeMenuHook.cs "EnableMarketKeyMainMenuFix") | [LocalControls](src/LocalControls.cs) | Vorhanden | LocalControls führt aus den Unterseiten zum Markt zurück. |
| [Automatischer Verkauf bei Bestand über null](../BugfixesAndQoL/src/Market/AutoTradeSellZeroHook.cs "EnableAutoTradeSellZeroFix") | [AutoTradeSellZeroHook](src/AutoTradeSellZeroHook.cs) | Vorhanden | AutoTradeSellZeroHook verwendet den vorhandenen Autotrade_SetSell-Befehl. Keine Wiederholung nach der Übergabe. |
| [Strg und Shift bei Warenlieferungen](../BugfixesAndQoL/src/Market/AllyGoodsAmountModifierHook.cs "EnableAllyGoodsAmountModifiers") | [LocalHud](src/LocalHud.cs) | Vorhanden | Mengenberechnung und alle fünf Beschriftungen berücksichtigen Shift und Strg. |
| [HD-Marktansicht](../BugfixesAndQoL/src/Market/HdMarketViewHook.cs "HdMarketView") | [Market](src/Market.cs) | Teilweise | HD-Warenreihenfolge und Bildwechsel über die vorhandenen Bedienelemente. Zusätzliche Direktwahltasten entfernt. |

### Weitere Optionen aus BugfixesAndQoL

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [Shift-Reparatur](../BugfixesAndQoL/src/Buildings/ShiftRepairAllBuildingsHook.cs#L126) | [BuildingOrders](src/BuildingOrders.cs) | Teilweise | Shift und Hammer reichen bis zu 64 reguläre Aufträge ein. Das angeklickte Gebäude hat Vorrang. Nur reine Holz- und Steinkosten. Die Prüfung von Gegnernähe, Identität, Schaden und Preis erfolgt pro Auftrag erneut. Keine automatische Wiederholung gesperrter Ziele. |
| [Strg-Einzelhandel](../BugfixesAndQoL/src/Market/CtrlMarketTradeHook.cs) | – | Entfällt | 0xCE5E0 und 0xCE630 bestimmen Verkaufslose aus dem Bestand. 0xD5A00 kauft 5 oder 25 Einheiten. Keine abweichende Abrechnung. |
| [Einzelgebäude pausieren](../BugfixesAndQoL/src/Buildings/SingleBuildingPauseHook.cs) | – | Entfällt | 0xD5980 und 0xC7E90 steuern den ganzen Typ je Spieler. 0xC7D50 gleicht Gebäude periodisch daran an. |
| [Minikartenfrequenz](../BugfixesAndQoL/src/VanillaPerformance/MinimapRefreshThrottle.cs) | [RadarTools](src/RadarTools.cs) | Vorhanden | RadarTools begrenzt Aktualisierungen bei unveränderter Ansicht auf 100 ms. Keine gemessene Leistungsaussage. |
| [Standardnachbilder ersetzen](../BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs) | – | Entfällt | Das Abschalten der Standardnachbilder ist im bisherigen Mod abgestimmt. Zusätzliche lokale Spuren bleiben separat. |
| [Lord im Truppen-HUD](../BugfixesAndQoL/src/LordAndControlGroups/LordUnitControlsFeature.cs) | [TroopCards](src/TroopCards.cs) | Teilweise | Fremde Lords im Originalpanel. Eigene Lord-Sonderkarte und Typauswahl sind nicht vollständig übernommen. |
| [Gerberanimation und Bergfriedflagge](../BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs) | [MapGraphics](src/MapGraphics.cs) | Teilweise | MapGraphics passt die Transparenz im Gerberei-Bildpaket nach Spielzeit an. Neue Frames hängen von der Vanilla-Ausgabe ab. Bergfriedflagge bleibt unverändert. |
| [KI-Auswahl merken](../BugfixesAndQoL/src/Lobby/SkirmishAiSelectionMemoryHook.cs) | [LordChoices](src/LordChoices.cs), [LordProfiles](src/LordProfiles.cs) | Teilweise | Host-Vorgaben für Burg, KI-Konfiguration und Drehung werden in LordChoices.json nach Lord und Spielmodus gespeichert. Wiederherstellung nur mit verfügbaren Dateien, bis acht Burgen im Einzelspieler und eine im Multiplayer. LordProfile trennt benannte Sätze dieser Vorgaben. Kein Auswahlmenü während des Spiels. |
| [KI-Auswahl und Zufallsgegner](../BugfixesAndQoL/src/Lobby/) | [LordChoices](src/LordChoices.cs), [CustomLordListEnhancementHook](src/CustomLordListEnhancementHook.cs) | Teilweise | Einzelne Standardgegner und Zufall aus sichtbaren eigenen Lords. Die beiden erweiterten Zufallsfilter für die Lobby fehlen. Vor einer Sammelauswahl sind Hostrolle, DLC und gültige Slots je Schritt zu prüfen. |
| [Shift-Tempo, Pause und Tempoobergrenze](../BugfixesAndQoL/src/Multiplayer/MultiplayerGameSpeedRuntime.cs) | [LocalControls](src/LocalControls.cs) | Teilweise | LocalControls nutzt 5er- und 25er-Schritte im Einzelspieler. Pause und Multiplayer-Tempo bleiben beim Spiel. |
| [Lokale Gefechtsoptionen, Trail-Anpassung und Editorregionen](../BugfixesAndQoL/src/Lobby/) | [LobbyMapSelectionMemory](src/LobbyMapSelectionMemory.cs) | Teilweise | Kartenwahl und Trail-Gold sind enthalten. Regionenauswahl und weitere Startoptionen fehlen. |
| [Statistik, Verbindungsabbruch und Wiederherstellung](../BugfixesAndQoL/src/Multiplayer/) | [Statistics](src/Statistics.cs) | Teilweise | Teamzeichen und Zuschauerstatistik sind vorhanden. Keine gesonderte Sicherung beim Verbindungsabbruch und kein gemeinsames Wiederherstellungsverfahren. |
| [Workshop-Dateien](../BugfixesAndQoL/src/Lobby/WorkshopUploadLordSelectionFix.cs) | [WorkshopUploadLordSelectionFix](src/WorkshopUploadLordSelectionFix.cs), [Presentation](src/Presentation.cs) | Teilweise | Auswahlkorrektur und Aktualisierung vorhandener Abonnements. Kein zusätzlicher Upload. |

### CastlePlanner

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| Clientfunktionen und Bauplan im HUD | [BlueprintMenu](src/BlueprintMenu.cs), [Blueprint](src/Blueprint.cs) | Teilweise | Originales XAML, HudViewModel und Seitenknopf am Zielbereich. Eigener Bergfried als Anker in Spielerpartien. Alt+M verschiebt die Ansicht. |
| Befestigungen, Gebäude, defensive Bodenobjekte, Angstfaktor | [Blueprint](src/Blueprint.cs), [PlannerTerrain](src/PlannerTerrain.cs) | Teilweise | Originale vier Filter, Layout, Bildbibliothek und Renderer. Eigene Adapter für Terrain und Katalog. Keine Burg entsteht durch die Vorschau. |
| AIV-Auswahl und Tastenkürzel | [Blueprint](src/Blueprint.cs), [PlannerBindings](src/PlannerBindings.cs) | Teilweise | Suche und Auswahl für lokale und eingebaute Burgen. Alt+B, Alt+N, Alt+Shift+N und Alt+R. Katalogbezeichnungen und Tastaturabläufe noch abzugleichen. |
| Symbolgröße und Deckkraft | [BlueprintMenu](src/BlueprintMenu.cs), [PlannerBindings](src/PlannerBindings.cs) | Teilweise | Originale Schieberegler und lokaler Konfigurationsadapter für Größe und Deckkraft. |
| Platzprüfung in der Lobby | – | Offen | Für die Lobby fehlen Geländeabgleich und Überlappungsprüfung. |
| KI-Bauplan für Zuschauer | – | Offen | Die tatsächlich aktive KI-Datei ist nicht zuverlässig ermittelt. Ein manuell ausgewählter Plan ist keine KI-Vorhersage. |
| Burg erzeugen und freie Ausrichtung der Startvorschau | – | Entfällt | Das Erzeugen einer Burg verändert die Startwelt. Alt+R dreht ausschließlich die lokale Vorschau. |

### Spectator

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| Clientfunktionen und Perspektivwechsel | [ObserverPanel](src/ObserverPanel.cs) | Offen | Die Übersicht ist auf Zuschauer beschränkt. Ein Wechsel der Sicht und zugehöriger Berichte ist nicht implementiert. |
| Statistik während der Partie | [ObserverPanel](src/ObserverPanel.cs) | Teilweise | ObserverPanel liest Spielstatistik und Rangpunkte für echte Zuschauer. |
| Lordübersicht per Krone, Ausgeschiedene einblenden | [ObserverPanel](src/ObserverPanel.cs) | Vorhanden | Kronentaste und Alt+L öffnen die Übersicht. Alt+J schaltet ausgeschiedene Lords um, soweit die Spielstatistik sie noch enthält. |
| Übersicht bei verborgenem HUD, Datum bei verborgenem HUD | [ObserverPanel](src/ObserverPanel.cs) | Teilweise | Verdecktes HUD und Datumsposition per Konfiguration. Kein Verschieben per Maus. |
| Sortierspalte und absteigende Sortierung | [ObserverPanel](src/ObserverPanel.cs) | Vorhanden | Sortierspalte und Richtung per Konfiguration. Standard ist die aufsteigende Spielernummer. |
| [Kennzahlen](../Spectator/src/LordOverview/OverviewState.cs#L36) | [ObserverPanel](src/ObserverPanel.cs) | Vorhanden | 21 Kennzahlen inklusive Angstfaktor. Die sechste Seite hat vier frei belegbare Spalten. Verluste enthalten die Umweltzeile. |
| Darstellung, Lord- und Werteraster | [ObserverPanel](src/ObserverPanel.cs) | Teilweise | Sechs Tabellen mit sortierbaren Spielerzeilen und wählbarer Richtung beim Blättern. Keine Kartenansicht. |
| Testwerkzeuge, Einzelspieler-Testmodus, Spielersteuerung | – | Entfällt | Keine Teststeuerung in einer Spielerinstallation. |
| [Klassische schwebende Leiste](../Spectator/src/ToolbarThemePreference.cs) | – | Offen | Eine frei andockbare Leiste fehlt. |
| Ausgeschiedene zu Zuschauern machen | – | Entfällt | Eine Rollenänderung braucht die gemeinsame Spiellogik. |

### Pathfinding und ExtraFeatures

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [Pathfinding-Client und Gruppenabfrage](../Pathfinding/src/UnitCommands/Movement/UnitCommandPathRuntime.RegionEligibility.cs#L287) | – | Offen | Kein eigener Wegplaner. Ein gleichwertiger Vanilla-Aufrufer der Gruppenoptimierung wurde nicht nachgewiesen. |
| [Zielmarkierungen, Linien und Aufstellung](../Pathfinding/README.md#commands) | – | Offen | Die Daten zur Darstellung zuverlässiger Ziel- und Aufstellungslinien sind nicht erschlossen. |
| [Aufstellungsvorgaben](../Pathfinding/src/Formations/Feature/FormationFeature.cs#L31) | – | Offen | Eine gleichwertige Ausführung der Formationen mit Vanilla-Befehlen ist offen. |
| Shift-Ziele, Stop und Cursor | – | Offen | Separate Zielreihenfolge und Stoppverhalten fehlen. Die erweiterte Warteschlange setzt gemeinsame Modlogik voraus. |
| Wege, Leitern, Tore, Gräben, Feuer, Seuche und Bewegung | – | Entfällt | Veränderte Routen und Bewegung greifen in die Simulation ein. |
| [Reparaturhammer und Ressourcen](../ExtraFeatures/src/BuildingRepairHudRuntime.cs) | [BuildingOrders](src/BuildingOrders.cs) | Teilweise | Normale beschädigbare Gebäude aus der Positivliste mit Holz- oder Steinpreis. Keine kostenlose Reparatur oder Unterschlagung von Gold, Eisen und Pech. Der native Hammer für Tore und Türme bleibt erhalten. |
| [Tore, Auf- und Absitzen, Wirtschaft und Einheiten](../ExtraFeatures/README.md) | – | Entfällt | Diese Bedienfelder setzen zusätzliche Spielmechaniken voraus. |

### Weitere Komponenten

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [APIShared](../APIShared/docs/SCRIPT_EXTENDER_FIXES.md#popularity-display) – Maske am Lagerfeuer, automatisch | [Presentation](src/Presentation.cs) | Vorhanden | Presentation ordnet die Maskenbilder dem angezeigten Wert mit den Grenzen 40 und 60 zu. |
| [APIShared](../APIShared/docs/NATIVE_COMPATIBILITY.md) – Kapazitätsschutz der Regionssuche, an | – | Offen | Eine rein lokale Kapazitätskorrektur ohne andere Wegentscheidung ist nicht belegt. |
| [ExtendedData in APIShared](../APIShared/src/Trails/LordUpload/CustomLordUploadWorkflow.cs) – Lord-Dateien vor Upload prüfen | – | Offen | Lokale AIV-Dateien werden für die Vorschau eingelesen. Vor dem Workshop-Upload gibt es keine Lord-Prüfung. |
| [RandomEvents](../RandomEvents/src/RandomEventsSettingsViewModel.cs) | – | Entfällt | Ereignisse aus RandomEvents fehlen in Vanilla. |
| [StartConditions](../StartConditions/src/StartConditionsBriefingGoldRegistration.cs) | – | Entfällt | Nur die Vorschau ohne Startgold ist relevant, siehe Briefing. |
| [BuildingCosts](../BuildingCosts/), [UnitCosts](../UnitCosts/) | – | Entfällt | Die Kostenmodifikation ist nicht aktiv. |
| [BuildingLimit](../BuildingLimit/), [UnitLimit](../UnitLimit/src/UnitLimitRuntime.Tooltips.cs) | – | Entfällt | Keine geänderten Gebäudelimits. |
| [ImprovedHunters](../ImprovedHunters/) | – | Entfällt | Keine geänderte Gerbereiproduktion. |
| [ExtremePowers](../ExtremePowers/), [CheatMod](../CheatMod/) | – | Entfällt | Zusätzliche Fähigkeiten erfordern dieselben Spielregeln bei allen Teilnehmern. |
| [SerpsModsHost](../SerpsModsHost/src/SerpsModsHostPlugin.cs), [SerpPresets](../SerpPresets/) | – | Entfällt | Keine Modpack-Verwaltung. |
| [Shared](../Shared/), [AIVPlacement](../AIVPlacement/), [SerpsMods](../SerpsMods/), [APISharedWorkshop](../APISharedWorkshop/) | – | Entfällt | Hilfsfunktionen sind beim jeweiligen Verbraucher erfasst. |
| [Helpers](../Helpers/) und [Testmods](../Testmods/) | – | Entfällt | Keine eigenen Spielerfunktionen. |

### Script Extender

| Modpack oder Referenz | VanillaQoL | Stand | Umfang und Grenzen |
|---|---|---|---|
| [Stronghold-4-Werbung überspringen](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/FrontendMenus_ILHooks.cs) | [Plugin](src/Plugin.cs) | Vorhanden | Plugin unterdrückt die Werbung beim Öffnen des Hauptmenüs. |
| [Geschwindigkeitsbereich und Schrittweite](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/Director_FrameRateControlILHooks.cs) | [LocalControls](src/LocalControls.cs) | Teilweise | Tempotasten 5 bis 1500 nur lokal. Der Optionsregler bleibt unverändert. Beim MP-Start werden Sonderwerte zurückgesetzt. |
| [Chat außerhalb des Multiplayers](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/KeyManager_Update_ILHooks.cs) | [LocalHud](src/LocalHud.cs) | Vorhanden | Alt+T öffnet eine lokale Texteingabe während einer Einzelspielerpartie. Die Ausgabe verwendet die Chatzeilen des Spiels, ohne eine Nachricht zu versenden. |
| [Truppenaktionen im Editor](../shcde-script-extender/src/SHCDESE.BepInEx/Detours/BulkMapEditorDetours.cs#L103) | – | Offen | Kompatibilität der Editor-Truppenaktionen mit dem Vanilla-Kartenformat ist ungeprüft. |
| [Größenprüfung für Kartendateien](../shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/MapFileManager_MapFileSizeILHooks.cs) | – | Entfällt | Vanilla-Größenlimits bleiben erhalten. Eine einseitig akzeptierte größere Datei wäre beim Mitspieler nicht automatisch ladbar. |
| [Aktualisierung abonnierter Workshop-Inhalte](../shcde-script-extender/src/SHCDESE.BepInEx/API/Components/Workshop/WorkshopUpdateManager.cs#L30) | [Presentation](src/Presentation.cs) | Vorhanden | Presentation fordert veraltete Steam-Abonnements beim ersten Hauptmenü an und überspringt laufende Downloads. |
| KI-Nachrichten unterdrücken | [RadarTools](src/RadarTools.cs) | Teilweise | SuppressMessages filtert Lord-Sprache und erkannte Lord-Videos im Spiel. Texte und Warteschlange bleiben erhalten. |
| Skripte und erweiterte Lords, Modarchive, eigene Medien, Logo, Modmenü und Mod-Netzwerk | – | Entfällt | Keine Skripte oder eigenen Netzwerk- und Archivformate. |
| Diagnose, Exporte, Mehrfachinstanzen, Steam-Initialisierung und Plugin-Verwaltung | – | Entfällt | Kein alternativer Launcher oder Plugin-Manager. |

## Nachweis des Arbeitsstands

Kandidat mit SHA256 `70049BAE8CCB4F948A03A5472C069B5B0E15D5A7B1007CFBE3868D7D2F5F6A52`. Paketprüfung, Ressourcenvergleich und Quellprüfung bestanden. Erfasst wurden 162 Bilder und Katalogdateien, 70 eingebettete Ressourcen, 46 Einfügepunkte, 425 öffentliche Spielmember und 187 Quellprüfsummen einschließlich generierter Quellen. Die zehn Burgen der Testvorlage blieben bei Anwendung der Limits 1 und 8 unverändert, auch bei bestätigtem Überschreibversuch. Bei fehlender erster Burg rückten die nächsten verfügbaren Einträge auf. Bei einer fehlenden KI-Datei eines Custom Lords wurde die erste Paketkonfiguration gewählt. Ohne verfügbare Paketkonfiguration blieb die ursprüngliche Auswahl erhalten. Die Tests verwerfen außerdem ungültige Dateien und veraltete Bestätigungen.

Die vollständige Verhaltensprüfung in Schritt 4 steht aus. Dieser Kandidat wurde weder im Spiel noch im Benchmark geprüft. Der freigegebene ZIP-Pfad und die Spielinstallationen wurden nicht ersetzt.
