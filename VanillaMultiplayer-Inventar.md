# Bestandsaufnahme für den eigenständigen Vanilla-Mod

Dieser Katalog beschreibt die Quelllage und den Prüfbedarf. Er ist keine Freigabe für Multiplayer. Bezug sind die Arbeitsstände von [SerpsMods](./BugfixesAndQoL/) bei `4053a2a6741aee16ddf2b4d04f9593e62c3c2d0d` und [APIShared](./APIShared/) bei `51e7d7e143a15e05d0380bb9c8aefcf7ca5e796d` einschließlich vorgefundener lokaler Änderungen. Für ExtendedData zählt der aktuelle APIShared-Stand. Installationskopien werden nicht doppelt gezählt.

**L** bezeichnet eine voraussichtlich lokale Funktion. **B** verlangt den Nachweis, dass reguläre Vanilla-Befehle genügen. **P** kennzeichnet noch ungeklärte Auswirkungen. **T** bedeutet, dass nur ein Teil oder ein bestimmter Spielmodus infrage kommt. **X** bezeichnet eine Funktion, deren bisheriger Zweck ohne die andere Mod oder ohne gemeinsame Simulation entfällt. Alle Einstufungen sind vorläufig. Der Standardwert beschreibt das Original.

## BugfixesAndQoL

Grundlage sind die [vier Client-Kategorien](./BugfixesAndQoL/src/Settings/ModSettingsPresentation.Topics.cs#L158), die [Standardwerte](./BugfixesAndQoL/src/Settings/BugfixesAndQoLViewModel.cs#L2049), [AutoSend](./BugfixesAndQoL/src/Settings/BugfixesAndQoLViewModel.AutoSend.cs) und die [Spielerbeschreibung](./BugfixesAndQoL/README.md). Die 51 Einträge enthalten auch numerische Werte. Die verlinkten Namen führen jeweils zu einem Einstieg in die heutige Umsetzung. Abhängigkeiten von APIShared, dem Extender und dem bisherigen Einstellungsmodell müssen in allen Gruppen entfallen.

### Anzeige und Ton

| Funktion und Quelle | Standard | Art | Abhängigkeit oder Prüffall |
|---|---|---|---|
| [Auflösung bei Start und Menüwechsel erhalten](./BugfixesAndQoL/src/CameraDisplay/DisplayResolutionPersistenceHook.cs "PreserveDisplayResolution") | An | L | Anzeige und Vollbildwechsel |
| [Startschutz für HUD und Minikarte](./BugfixesAndQoL/src/CameraDisplay/StartupUiReadinessGuardHook.cs "EnableStartupUiReadinessGuard") | An | L | Initialisierung vor erster Aktualisierung kontrollieren |
| [Nervöse Sprachnachrichten eigener Lords](./BugfixesAndQoL/src/Notifications/CustomLordNervousSpeechFix.cs "EnableCustomLordNervousSpeechFix") | An | L | Vorhandene Sprachdateien zuordnen |
| [Fehlende Schuttseite an Grabenkante](./BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableRuinTerrainSideFix") | An | P | Nur Zeichnung, kein Terrainwechsel |
| [Höhe der Zielmarke am Torhaus](./BugfixesAndQoL/src/GateRouting/GatehouseTargetMarkerHeightHook.cs "EnableGatehouseTargetMarkerHeightFix") | An | L | Ziel auf mehreren Höhen prüfen |
| [Seitenzahl im Truppenpanel](./BugfixesAndQoL/src/Hud/TroopPanelPageCountFix.cs "EnableTroopPanelPageCountFix") | An | L | Grenzfälle bei vollen Seiten |
| [Vanilla-Optimierungen](./BugfixesAndQoL/src/VanillaPerformance/VanillaPerformanceFeature.cs "EnableVanillaPerformanceOptimizations") | An | P | Radarbindung, Präsentationsbrücke, Rangdaten, Erfolge und Gruppenabfrage getrennt prüfen |
| [Sprite-Atlanten zusammenführen](./BugfixesAndQoL/src/VanillaPerformance/VanillaPerformanceFeature.cs "SpriteSheetMergeModeIndex") | Automatisch | P | Grafikspeicher und Darstellung bei Kartenwechsel prüfen |
| [KI- und Ereignismeldungen per Rechtsklick beenden](./BugfixesAndQoL/src/Notifications/NotificationSkipFeature.cs "EnableCompleteNotificationSkipOnClick") | An | L | Ton, Text und nächste Meldung |
| [Lebenspunkte ausgewählter Truppen](./BugfixesAndQoL/src/Hud/SelectedUnitHealthFeature.cs "ShowSelectedUnitHealth") | An | L | Aktuell und maximal summieren, Identitäten prüfen |
| [Geschossspuren zeichnen](./BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "EnableProjectileTrails") | An | L | Darstellung von den Standardnachbildern trennen |
| [Länge der Geschossspuren](./BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "ProjectileTrailLength") | 5 | L | Persönlicher Wert |
| [Höchstzahl der Geschossspuren](./BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs "ProjectileTrailMaximum") | 10.000 | L | Persönlicher Wert |
| [Fremde markierte Truppen im HUD](./BugfixesAndQoL/src/Hud/ForeignTroopHudRuntime.cs "ShowForeignTroopHud") | An | L | Anzahl und Farbe nur bei zulässiger Auswahl |
| [Lebensbalken beschädigter Einheiten und Gebäude](./BugfixesAndQoL/src/Hud/DamagedHealthBarsRuntime.cs "EnableDamagedHealthBars") | An | L | Sichtbarkeit, Hotkey und Moduserkennung |
| [Countdowns](./BugfixesAndQoL/src/Hud/TimerCountdownFeature.cs "ShowCountdownTimers") | An | L | Ziele, Niederlage, Sieg und Vanilla-Friedenszeit |
| [Teamzeichen auf beiden Statistikseiten](./BugfixesAndQoL/src/Hud/StatisticsTeamBadges.cs "StatisticsTeamBadgeMode") | Vanilla-Symbole | L | Schild und Team aus Vanilla-Daten |
| [Letztes Videobild während Sprache halten](./BugfixesAndQoL/src/Notifications/NotificationLastFrameFeature.cs "EnableNotificationLastFrame") | Aus | L | Optionale Anzeige, Rechtsklick bleibt wirksam |
| [Lautstärke arabischer Schwertkämpfer im Leerlauf](./BugfixesAndQoL/src/Buildings/ArabianIdleSoundRuntime.cs "ArabianIdleSoundVolumePercent") | 25 % | L | Nur betroffene Klänge |

### Bedienung

| Funktion und Quelle | Standard | Art | Abhängigkeit oder Prüffall |
|---|---|---|---|
| [Minikarte beim Ziehen dem Cursor folgen lassen](./BugfixesAndQoL/src/CameraDisplay/MinimapInputFeature.cs "EnableMinimapCursorFollowFix") | An | L | Koordinaten und Zoom |
| [„Hier angreifen“ aktivieren und abbrechen](./BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableAttackHereModeFix") | An | P | Cursor und Eingabemodus vom Angriffsbefehl trennen |
| [Entlassene Einheiten aus Kontrollgruppen entfernen](./BugfixesAndQoL/src/LordAndControlGroups/ControlGroupDisbandCleanupRuntime.cs "EnableDisbandedUnitControlGroupCleanup") | An | P | Nur lokale Auswahl bereinigen, wiederverwendete IDs prüfen |
| [Abrisscursor bei Gegnernähe](./BugfixesAndQoL/src/Buildings/EnemyProximityBulldozeCursorHook.cs "EnableEnemyProximityBulldozeCursorFix") | An | L | Vanilla-Ablehnung anzeigen |
| [Verbündete automatisch beliefern](./BugfixesAndQoL/src/AutoSend/AutoSendRuntime.cs "EnableAutoSend") | An | B | Regeln, Reserven, Grenzen, Pause und Intervall lokal, Empfängerbestand nur soweit verfügbar |
| [Bauvorschau und Bodenanforderungen](./BugfixesAndQoL/src/BuildPreview/BuildPreviewRuntime.cs "EnableImprovedBuildPreview") | An | P | Anzeigen ohne Veränderung der Bauprüfung |
| [Pech- und Grabenlinien](./BugfixesAndQoL/src/PitchMoatLines/PlacementRuntime.cs "EnablePitchMoatLines") | An | B | Strg-Ziehen, Vorschau, Abbruch, bis 64 Felder, jedes Feld separat prüfen |
| [Flächenabriss](./BugfixesAndQoL/src/AreaDemolition/AreaDemolitionFeature.cs "EnableAreaDemolition") | An | B | Auswahl, Vorschau, Shift und Filter erhalten, Abriss pro zulässigem Ziel prüfen |
| [Flächenbau](./BugfixesAndQoL/src/AreaConstruction/AreaConstructionFeature.cs "EnableAreaConstruction") | An | B | Gebäude, Steinbrüche, Belagerungsgeräte und Tunnel getrennt prüfen |
| [Mittelklick auf Truppensymbol](./BugfixesAndQoL/src/Hud/TroopHudMiddleClickCameraFeature.cs "EnableTroopHudMiddleClickCameraJump") | An | L | Kamera auf lebendes ausgewähltes Mitglied |
| [Minikarte während Platzierung](./BugfixesAndQoL/src/CameraDisplay/MinimapInputFeature.cs "AllowMinimapWhilePlacingBuilding") | An | L | Kamerafahrt ohne Platzierungsauftrag |
| [Kartenmarkierungen](./BugfixesAndQoL/src/MapPings/PingRuntime.cs "EnableMapPings") | An | T | Eigene Markierung möglich, Vanilla kann das Mod-Ping nicht anzeigen |
| [Abbruch der Platzierung ohne Marschbefehl](./BugfixesAndQoL/src/Buildings/PlacementCancelMoveSuppressionFeature.cs "PreventMoveOrderOnPlacementCancel") | An | L | Nur unbeabsichtigte Eingabe unterdrücken |
| [Kamera mit Strg oder Alt bewegen](./BugfixesAndQoL/src/CameraDisplay/CameraMovementModifierHook.cs "AllowCameraMovementWithModifiers") | An | L | Tastatur und Bildschirmrand |
| [Auflösungsabhängiger Zoom](./BugfixesAndQoL/src/CameraDisplay/ResolutionAwareZoomHook.cs "EnableResolutionAwareExtendedZoom") | An | L | Zusätzliche Nahstufen und Vanilla-Zwischenschritte |

### Menüs und Dateien

| Funktion und Quelle | Standard | Art | Abhängigkeit oder Prüffall |
|---|---|---|---|
| [Dreifaches Gold eigener Trails vermeiden](./BugfixesAndQoL/src/Lobby/CustomTrailExtremeGoldFixHook.cs "EnableCustomTrailExtremeGoldFix") | An | P | Betrifft Trail-Dateien und Startwerte, nur im lokalen Trail-Kontext untersuchen |
| [Fixes-Nachrichtensperre lokal halten](./BugfixesAndQoL/src/BugfixesAndQoLPlugin.cs "KeepFixesSuppressMessagesLocal") | An | X | Ohne Fixes fehlt das fremde Setting, Tonoption separat erfasst |
| [Laden, Speichern und Editor-Dialoge](./BugfixesAndQoL/src/Lobby/TrailDeletionViewModel.cs "ShowLoadSaveDialogControls") | An | L | Dateioperationen und Unterfunktionen siehe unten |
| [Multiplayer-Spielstand alleine laden](./BugfixesAndQoL/src/Lobby/LobbySaveLoadingFeature.cs "EnableSoloMultiplayerSaveLoading") | An | P | Eigenständiger Solopfad, ursprünglichen Spielstand erhalten |
| [Ladeknopf im Gefecht sichtbar halten](./BugfixesAndQoL/src/Lobby/LobbySaveLoadingFeature.cs "FixSkirmishLoadButtonVisibility") | An | L | Menüwechsel und erneutes Öffnen |
| [Kompakter Lobbychat](./BugfixesAndQoL/src/Lobby/CompactLobbyChatFeature.cs "EnableCompactLobbyChat") | An | L | Darstellung und Scrollen |
| [Lokales automatisches Speichern](./BugfixesAndQoL/src/Lobby/LocalAutosaveRuntime.cs "EnableLocalAutosave") | An | T | Lokale Partien, Intervall 0–1440 Minuten, Pause beachten, MP unverändert |
| [Gelb in der Lobby kontrastreicher anzeigen](./BugfixesAndQoL/src/Lobby/LobbyYellowContrastFeature.cs "ImproveYellowLobbyContrast") | An | L | Nur lokale Farben |
| [Kein Startgold in der Vorschau](./BugfixesAndQoL/src/Lobby/BriefingNoStartingGoldFixRegistration.cs "EnableBriefingNoStartingGoldFix") | An | L | Menschen mit 0 anzeigen, KI unverändert |
| [Steam-Einladung im Spiel bestätigen](./BugfixesAndQoL/src/Multiplayer/SteamLobbyInvitePrompt.cs "EnableIngameSteamInvitePrompt") | An | L | Freunde, Lobbyprüfung, Ja/Nein und persönliche Sperrliste |
| [Lord-Auswahl nach Workshop-Upload behalten](./BugfixesAndQoL/src/Lobby/WorkshopUploadLordSelectionFix.cs "EnableWorkshopUploadLordSelectionFix") | An | L | Auswahl nach erfolgreichem Upload erhalten |
| [Lord-, AIV-, AIC- und Kartenlisten](./BugfixesAndQoL/src/Lobby/AiCastleSettingsListEnhancementHook.cs "EnableLordAndMapListEnhancements") | An | L | Suche, Sortierung, Spalten, Porträts und gemerkte Auswahl |
| [Spielstand ohne ursprüngliche Karte retten](./BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs "EnableMissingMapSaveRecovery") | An | P | Fehlende Karte oder Trail, Dateibindung, erneutes Speichern und Neustart prüfen |

### Markt

| Funktion und Quelle | Standard | Art | Abhängigkeit oder Prüffall |
|---|---|---|---|
| [Markttaste zum Hauptmenü des Marktes](./BugfixesAndQoL/src/Market/MarketKeyMainTradeMenuHook.cs "EnableMarketKeyMainMenuFix") | An | L | Aus Warenansicht zurückkehren |
| [Automatischer Verkauf bei Bestand über null](./BugfixesAndQoL/src/Market/AutoTradeSellZeroHook.cs "EnableAutoTradeSellZeroFix") | An | B | Regler 0 nutzt bereits Autotrade_SetSell, Verhalten beider Rechner prüfen |
| [Strg und Shift bei Warenlieferungen](./BugfixesAndQoL/src/Market/AllyGoodsAmountModifierHook.cs "EnableAllyGoodsAmountModifiers") | An | B | Menge durch fünf oder mal fünf, Ally_SendGoods bereits vorhanden, keine Wiederholung |
| [HD-Marktansicht](./BugfixesAndQoL/src/Market/HdMarketViewHook.cs "HdMarketView") | An | L | Warenanordnung und reguläre Klicks |

### Unterfunktionen und separat gespeicherte Werte

- [Gesundheitsbalken und Markt](./BugfixesAndQoL/src/Settings/BugfixesAndQoLViewModel.cs) verwenden Alt+H und die HD-Reihenfolge. Belegung löschen und Reihenfolge zurücksetzen müssen ohne Modsettings-Menü möglich sein. Der bisherige Sammelschalter für Clientfunktionen ist an.
- [Abrissauswahl](./BugfixesAndQoL/src/AreaDemolition/DemolitionSettings.cs) hat ein aktives Rechteck und elf [Filter](./BugfixesAndQoL/src/AreaDemolition/Model.cs). Nur Gebäude sind an. Befestigungen, positive und negative Angstobjekte, Hundezwinger, Fallgruben, Pech, ausgehobene Gräben, Dekorationen, Vorratslager und Mauern sind aus. Rechtsklick und Shift sind eigene Bedienwege.
- [Lade- und Kartendialoge](./BugfixesAndQoL/src/Lobby/VanillaMapEditorHook.cs) enthalten Kartennamen, Spielerzahl, Sortierung, fehlende Einträge, Schutz von Originalkarten sowie Löschen lokaler Karten und Spielstände. Originalkarten im Editor anzeigen ist an. [Lokale Trails löschen](./BugfixesAndQoL/src/Lobby/TrailDeletionViewModel.cs) gehört zum selben Schalter. Dateifunktionen separat mit Kopien prüfen.
- [Kartenlisten](./BugfixesAndQoL/src/Lobby/MapOriginSortHook.cs) schließen Herkunftssortierung, klassische HD-Kartengrößen und gemerkte Auswahl ein. [Lange Dateinamen](./BugfixesAndQoL/src/Lobby/LongMapFileNames.cs) werden automatisch geprüft. Warnung lokal möglich, Kurzname erst nach Prüfung von Kartenübertragung, Laden und Dateizuordnung.
- Die [Einladungssperrliste](./BugfixesAndQoL/src/Multiplayer/SteamLobbyInvitePrompt.cs) muss lokal löschbar bleiben. [Autosave](./BugfixesAndQoL/src/Lobby/LocalAutosaveInputPolicy.cs) hat ein aktives Bedienelement, 0 Minuten bedeutet aus. Die aktuelle Eingabe erlaubt bis 1440 Minuten, anders als die ältere Aufzählung in der README.
- [AutoSend](./BugfixesAndQoL/src/AutoSend/AutoSendRuntime.cs) ist als Funktion an. Erst eingerichtete Regeln lösen Lieferungen aus. Der bisherige Bereich beträgt 1–300 Spielsekunden, Standard 30, automatische Chatmeldungen aus. Die jetzige gemeinsame Regelausführung und Speicherung dürfen keine Voraussetzung für Vanilla-Spielstände werden.
- Die [Linien](./BugfixesAndQoL/src/PitchMoatLines/PitchLineNetwork.cs), der [Abriss](./BugfixesAndQoL/src/AreaDemolition/DemolitionNetwork.cs), der [Steinbruch-Sonderfall](./BugfixesAndQoL/src/AreaConstruction/QuarryNetwork.cs) und die [Pings](./BugfixesAndQoL/src/MapPings/PingNetwork.cs) haben eigene Protokolle. Die lokale Vorschau ist jeweils getrennt zu bewerten. Der Steinbruchbefund gilt nicht automatisch für jeden Gebäudetyp.

### Kandidaten aus Hostoptionen und automatischen Korrekturen

Die [Hostliste](./BugfixesAndQoL/src/Settings/ModSettingsPresentation.Topics.cs#L213) umfasst auch lokale Teilfunktionen. Der ursprüngliche Schalter gilt jeweils für die Gesamtfunktion.

| Funktion | Standard | Art | Grenze |
|---|---|---|---|
| [Shift-Reparatur](./BugfixesAndQoL/src/Buildings/ShiftRepairAllBuildingsHook.cs#L126) | An | B | Bereits einzelne RepairBuilding-Aufträge. Kosten, Auswahl und zulässige Ziele prüfen. |
| [Strg-Einzelhandel](./BugfixesAndQoL/src/Market/CtrlMarketTradeHook.cs) | An | P | Exakt eine Ware nur bei regulär unterstützter Menge. |
| [Einzelgebäude pausieren](./BugfixesAndQoL/src/Buildings/SingleBuildingPauseHook.cs) | An | P | Eigener gemeinsamer Befehl. Einzelziel muss in Vanilla ausdrückbar sein. |
| [Minikartenfrequenz](./BugfixesAndQoL/src/VanillaPerformance/MinimapRefreshThrottle.cs) | An | P | Bis 100 ms Verzögerung, Kamera- und Größenänderungen gesondert prüfen. |
| [Standardnachbilder ersetzen](./BugfixesAndQoL/src/ProjectileTrails/ProjectileTrailRuntime.cs) | An | P | Bisher mit Gegenstelle abgestimmt. Separate Spuren allein ändern diese Logik nicht. |
| [Lord im Truppen-HUD](./BugfixesAndQoL/src/LordAndControlGroups/LordUnitControlsFeature.cs) | An | T | Anzeige und Auswahl prüfen. Keine neuen Entlassungs-, Aufgabe- oder Respawnregeln. |
| [Gerberanimation und Bergfriedflagge](./BugfixesAndQoL/src/Core/Bootstrap/BugfixesAndQoLRuntime.cs) | An | P | Animation und Drehung nur als Grafik prüfen. Flagge bislang mit Simulationsabgleich. |
| [KI-Auswahl merken](./BugfixesAndQoL/src/Lobby/SkirmishAiSelectionMemoryHook.cs) | An | T | AIV, AIC, Drehung und persönliche Presets im Rahmen vorhandener Vanilla-Auswahl. |
| [KI-Auswahl und Zufallsgegner](./BugfixesAndQoL/src/Lobby/) | An | T | Ungültige Auswahl anzeigen, Listen und lokale Auswahlhilfen prüfen. Keine erweiterten AIV-Listen, fremden Lobbyplätze oder zusätzlichen Koop-Lords erzwingen. |
| [Shift-Tempo, Pause und Tempoobergrenze](./BugfixesAndQoL/src/Multiplayer/MultiplayerGameSpeedRuntime.cs) | Shift an | T | Lokale Eingabeschritte bei erlaubter Steuerung prüfen. Kein eigener MP-Tempodienst. |
| [Lokale Gefechtsoptionen, Trail-Anpassung und Editorregionen](./BugfixesAndQoL/src/Lobby/) | An | T | Nur lokale Menü-, Vorschau- und Editoranteile prüfen. Startregeln und missionsgebundene Moddaten trennen. |
| [Statistik, Verbindungsabbruch und Wiederherstellung](./BugfixesAndQoL/src/Multiplayer/) | An | T | Anzeige und lokale Sicherungsmöglichkeit prüfen. Aufgabe, Hostwechsel, Resync-Kick, Rückkehr und gemeinsames Nachladen setzen heute koordinierte Abläufe voraus. |
| [Workshop-Dateien](./BugfixesAndQoL/src/Lobby/WorkshopUploadLordSelectionFix.cs) | Mit Mod | P | Auswahlkorrektur von zusätzlichem Upload fremder JSON-Dateien trennen. Kein stilles Veröffentlichen von Zusatzdateien. |

KI-Entscheidungen, Neuplatzierung, Gebäuderegeln, Besatzung, Einheitenschäden, Seuche, Gelände, Friedensregeln, Ressourcen, Produktionszeiten und echte Spielweltkorrekturen der übrigen Hostoptionen sind keine lokalen Fixes. Dazu gehören auch belegte Mauern abreißen, Steinlager versetzen und die Rettung eingeschlossener Einheiten. Eine optisch ähnliche Vorschau rechtfertigt keine geänderte Simulation.

## Weitere Mods

### CastlePlanner

Die [zehn persönlichen Einträge](./CastlePlanner/src/CastlePlannerSettingsViewModel.cs#L1021) und die [Spielerfunktionen](./CastlePlanner/README.md) unterscheiden Plan und tatsächliche Platzierung.

| Funktion | Standard | Art | Grenze |
|---|---|---|---|
| Clientfunktionen und Bauplan im HUD | Beide an | L | AIV-Katalog, HUD-Taste und Position lokal, kein Bauauftrag. |
| Befestigungen, Gebäude, defensive Bodenobjekte, Angstfaktor | Alle vier an | L | Vier getrennte Zeichenebenen ohne simulierte Objekte. |
| AIV-Auswahl und Tastenkürzel | Erster Eintrag oder leer, keine Taste | L | Lokale Dateien und Auswahl. |
| Symbolgröße und Deckkraft | 1 und 0,3 | L | Darstellung bei verschiedenen Zoomstufen prüfen. |
| Platzprüfung in der Lobby | Host an | T | Drehungen, Überlappungen, erhöhte Gräben und Zugbrücken. Unbekannte Daten kennzeichnen, kein korrigierter Snake2-Plan vorausgesetzt. |
| KI-Bauplan für Zuschauer | Kontextabhängig | T | Nur bei vorhandenen Daten und zulässiger Zuschaueransicht. Die endgültige AIV-Datei ist nicht immer bekannt. |
| Burg erzeugen und freie Ausrichtung der Startvorschau | Spawn aus | X | Gemeinsamer Spielstart. [Drehung](./CastlePlanner/src/BlueprintHudViewModel.cs#L137) nicht pauschal als unabhängige Bauplanfunktion zählen. |

### Spectator

Die [persönlichen Optionen](./Spectator/src/SpectatorViewModel.cs) und die [Übersicht](./Spectator/src/SpectatorViewModel.Overview.cs) enthalten zusammen 16 Einträge. Die [Sichtrechte](./Spectator/src/LordOverview/OverviewData.cs#L135) sind Teil der Funktion. Eine fehlende Hostfreigabe erteilt keine zusätzlichen Rechte.

| Funktion | Standard | Art | Grenze |
|---|---|---|---|
| Clientfunktionen und Perspektivwechsel | Beide an | T | Porträts, Berichte und Verbündetenansicht nur für tatsächlich berechtigte Zuschauer. |
| Statistik während der Partie | An | T | Nur die für die jeweilige Rolle zulässigen Daten. |
| Lordübersicht per Krone, Ausgeschiedene einblenden | Beide an | T | Bestehende Rolle erhalten. Gegnerdetails ohne Freigabe auslassen. |
| Übersicht bei verborgenem HUD, Datum bei verborgenem HUD | Beide aus | L | Datum verschiebbar, [Position](./Spectator/src/SpectatorRuntime.HiddenDate.cs) anfangs 1,1. |
| Sortierspalte und absteigende Sortierung | Spieler, aus | L | Aufsteigend starten. |
| [Kennzahlen](./Spectator/src/LordOverview/OverviewState.cs#L36) | Größter Lord, Gold, Armee, Tötungen, Beliebtheit | T | Nur verfügbare und erlaubte Werte. |
| Darstellung, Lord- und Werteraster | Liste, 2 und 3 Spalten | L | Weitere Ansichten sind geteilte Liste und Karten. |
| Testwerkzeuge, Einzelspieler-Testmodus, Spielersteuerung | Alle aus | X | Keine MP-Testeingriffe. Steuerung im aktuellen Quellcode ausdrücklich deaktiviert. |
| [Klassische schwebende Leiste](./Spectator/src/ToolbarThemePreference.cs) | Aus | T | Verschieben und Andocken nur bei vorhandener Oberfläche. |
| Ausgeschiedene zu Zuschauern machen | Host an | X | Verändert die Rolle. Keine zusätzliche Spielerberechtigung durch einen lokalen Mod. |

### Pathfinding und ExtraFeatures

| Funktion | Standard | Art | Grenze |
|---|---|---|---|
| [Pathfinding-Client und Gruppenabfrage](./Pathfinding/src/UnitCommands/Movement/UnitCommandPathRuntime.RegionEligibility.cs#L287) | Beide an | P | Gruppenmitgliedschaft in einem Durchgang. Zuerst klären, ob der optimierte Aufrufer ohne Mod-Wegeplanung existiert. Identische Ergebnisse belegen. |
| [Zielmarkierungen, Linien und Aufstellung](./Pathfinding/README.md#commands) | Host an | T | Anzeige nur für bekannte Vanilla-Ziele. Keine falsche Zusage einer bestimmten Aufstellung. |
| [Aufstellungsvorgaben](./Pathfinding/src/Formations/Feature/FormationFeature.cs#L31) | Vanilla, Dichte 2, Fernplatzierung und Rollenmarker aus | T | Seitenverhältnis merken an, Block, Linie, Spalte und Keil anfangs automatisch. Auswahl wird heute mit Modbefehlen gesendet. |
| Shift-Ziele, Stop und Cursor | Host an | T | Nur darstellbare Originalaufträge. Die 128er-Warteschlange und eigene Gruppenbefehle setzen Modlogik voraus. |
| Wege, Leitern, Tore, Gräben, Feuer, Seuche und Bewegung | Unterschiedlich | X | Veränderte Routen und Ausführung wären gemeinsame Spielregeln. |
| [Reparaturhammer und Ressourcen](./ExtraFeatures/src/BuildingRepairHudRuntime.cs) | Host an | T | Anzeigen und reguläre Reparaturen prüfen, keine zusätzlichen reparierbaren Gebäudetypen. |
| [Tore, Auf- und Absitzen, Wirtschaft und Einheiten](./ExtraFeatures/README.md) | Unterschiedlich | X | Schaltflächen setzen die jeweilige geänderte Mechanik voraus. |

### Automatische Korrekturen und andere Quellen

| Quelle | Funktion | Art und Grenze |
|---|---|---|
| [APIShared](./APIShared/docs/SCRIPT_EXTENDER_FIXES.md#popularity-display) | Maske am Lagerfeuer, automatisch | L. Farbe passend zur angezeigten Beliebtheit, rot unter 40, neutral bis 59, grün ab 60. Der separate Bericht mit Extender-Modifikatoren entfällt. |
| [APIShared](./APIShared/docs/NATIVE_COMPATIBILITY.md) | Kapazitätsschutz der Regionssuche, an | P. Startoption allein belegt keine identischen Wegentscheidungen. Weitere Extender-Reparaturen nur mit ihrem jeweiligen Auslöser relevant. |
| [ExtendedData in APIShared](./APIShared/src/Trails/LordUpload/CustomLordUploadWorkflow.cs) | Lord-Dateien vor Upload prüfen | T. Fehlende oder fehlerhafte Lord- und AIV-Dateien lokal prüfbar. Erweiterte Karten-, Trail- und Workshop-Pakete erfordern eigene Daten. |
| [RandomEvents](./RandomEvents/src/RandomEventsSettingsViewModel.cs) | Ereignismeldungen im Chat, an | X. Meldungen beziehen sich auf die eigenen Mod-Ereignisse. |
| [StartConditions](./StartConditions/src/StartConditionsBriefingGoldRegistration.cs) | Vorschau für angepasstes Startgold | X. Der Vanilla-Anteil steht bereits bei der Briefing-Korrektur. |
| [BuildingCosts](./BuildingCosts/), [UnitCosts](./UnitCosts/) | Zusätzliche Kostenzeilen, Rekrutierungsstatus | X. Nur bei angepassten Kosten eigenständig nötig. |
| [BuildingLimit](./BuildingLimit/), [UnitLimit](./UnitLimit/src/UnitLimitRuntime.Tooltips.cs) | Limitmeldungen und Tooltips | X. Gebunden an modifizierte Grenzen. |
| [ImprovedHunters](./ImprovedHunters/) | Gerbereiregler | X. Regelt modifizierte Produktion. |
| [ExtremePowers](./ExtremePowers/), [CheatMod](./CheatMod/) | Status der Protokolle und zusätzliche Kräfte | X. Setzen gemeinsame Einstellungen und Spielregeln voraus. |
| [SerpsModsHost](./SerpsModsHost/src/SerpsModsHostPlugin.cs), [SerpPresets](./SerpPresets/) | Paketprüfung, Chatwarnung, Suche, Presets und Reset | X. Keine Anwendung ohne das Paket und dessen Einstellungsmenü. |
| [Shared](./Shared/), [AIVPlacement](./AIVPlacement/), [SerpsMods](./SerpsMods/), [APISharedWorkshop](./APISharedWorkshop/) | Quellhilfen, Platzierungsbibliothek und Workshop-Inhalte | Beim jeweiligen Verbraucher erfasst. |
| [Helpers](./Helpers/) und [Testmods](./Testmods/) | ActiveAIVDetector, HunterQueryTargetDiagnostic, VanillaAICExporter, Parser, Tests und weitere Werkzeuge | Keine zusätzlichen regulären Spielerfunktionen im Modpack. |

### Externer Fixes-Mod

Der lokale Klon von Fixes 1.31.1 bei `407d53f2d07a6930b980f606c96409f14c9a514c` dient als Verhaltensreferenz. Alle geeigneten lokalen Verbesserungen beider Fremdkomponenten werden eigenständig umgesetzt.

- **L**. Die Korrektur der arabischen Ballistengrafik ist standardmäßig aktiv (`ManagedDetours/GameMapManagedDetours.cs`). Sie betrifft den grafischen Bezugspunkt.
- **P**. KI-Nachrichten unterdrücken ist standardmäßig aus (`UI/LobbySettingsViewModel.cs`, SuppressMessages). Die Wirkung hängt heute am [KI-Meldungspfad des Extenders](./shcde-script-extender/src/SHCDESE.BepInEx/Detours/BulkAIDetours.cs#L227). Nur die Ausgabe unterdrücken, die KI muss unverändert weiterlaufen.
- **P**. Tempo bei Auswahl und Haltung beim Entfernen von Einheitentypen sind standardmäßig korrigiert. Diese Eingriffe betreffen Bewegung oder Gruppenzuordnung. Kein Nachweis reiner Anzeige.
- **X**. Automatisches Vorratslager und Bergfrieddrehung sind pro Spieler einstellbar, ändern aber die Startwelt. Gleiches gilt für die übrigen KI-, Bau- und Wegregeln.

### Script Extender

Stand 2.15.2, `3c1455ecbdc97dabe75bfc05e1d0ddbe1bfa07ff`. Grundlage sind die [Standardwerte](./shcde-script-extender/src/SHCDESE.BepInEx/Bootstrap/PluginOptions.cs#L196) und die [Registrierung der Funktionen](./shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/ILHooksManager.cs). Der Extender wird weder geladen noch mitgeliefert.

| Funktion | Originalstandard | Art und Prüfbedarf |
|---|---|---|
| [Stronghold-4-Werbung überspringen](./shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/FrontendMenus_ILHooks.cs) | An | L. Hauptmenü und weitere Dialoge müssen erreichbar bleiben. |
| [Geschwindigkeitsbereich und Schrittweite](./shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/Director_FrameRateControlILHooks.cs) | 5 bis 1500, Schritt 5 | T. Werte beschreiben den Extender. Lokale Tempowahl mit Shift-Bedienung zusammen prüfen. Beim Wechsel in Multiplayer gelten die unveränderten Vanilla-Regeln. |
| [Chat außerhalb des Multiplayers](./shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/KeyManager_Update_ILHooks.cs) | Aus | T. Lokale Eingabe und Anzeige ohne Modbefehle oder Gegenstelle prüfen. |
| [Truppenaktionen im Editor](./shcde-script-extender/src/SHCDESE.BepInEx/Detours/BulkMapEditorDetours.cs#L103) | Aus | P. Nur im Editor, Karten danach in Vanilla öffnen und prüfen. |
| [Größenprüfung für Kartendateien](./shcde-script-extender/src/SHCDESE.BepInEx/ManagedHooks/ILHooks/MapFileManager_MapFileSizeILHooks.cs) | Automatisch | P. Die erweiterte Dateierkennung belegt keine Lade- oder Übertragungsfähigkeit der Gegenseite. Nur Vanilla-kompatible Dateien unterstützen. |
| [Aktualisierung abonnierter Workshop-Inhalte](./shcde-script-extender/src/SHCDESE.BepInEx/API/Components/Workshop/WorkshopUpdateManager.cs#L30) | An | P. Der Extender fordert für veraltete Abonnements Downloads an. Nutzen gegenüber dem vorhandenen Steam-Ablauf, laufende Downloads und stabile Inhalte während einer Partie prüfen. |
| KI-Nachrichten unterdrücken | Aus | P. Ein gemeinsamer Kandidat mit Fixes, oben erfasst. |
| Skripte und erweiterte Lords, Modarchive, eigene Medien, Logo, Modmenü und Mod-Netzwerk | Unterschiedlich | X. An Extender-Inhalte oder dessen Betrieb gebunden. Keine Lobbytrennung übernehmen. |
| Diagnose, Exporte, Mehrfachinstanzen, Steam-Initialisierung und Plugin-Verwaltung | Unterschiedlich | Keine eigenständigen Verbesserungen der Vanilla-Spielbedienung. Kein zusätzlicher Launcher vorgesehen. |

## Prüfnachweis je Funktion

Bei der Entwicklung für jede Zeile festhalten, welche Teile übernommen, umgebaut oder mit welchem konkreten Grund verworfen wurden. Bei Eingabehilfen Auftrag, Kosten, Ablehnung, Abbruch, Pause und erneutes Laden mit der normalen Bedienung vergleichen. Bei Anzeigehilfen Sichtrechte und unveränderte Spielzustände prüfen. Bei nativen Abhängigkeiten steht die vollständige Prüfung des betroffenen Vanilla-Pfads vor der technischen Festlegung. Diese Bestandsaufnahme basiert auf Quelltext und Dokumentation, ohne native Freigabe oder Spieltest.
