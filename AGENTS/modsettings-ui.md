# Modsettings, Presets, XAML, Tooltips und Lokalisierung

**Lesen, wenn:** Lobby-Modsettings, Presets, Modsettings-XAML, Tooltips (Modoptionen oder Ingame), Locale-Dateien oder Vanilla-XAML-Patches bearbeitet werden. Für Multiplayer-Sync persönlicher Settings zusätzlich [multiplayer-network.md](multiplayer-network.md). Gilt zusätzlich zur Root-`AGENTS.md`.

## Gemeinsames Presetsystem

- Neue Lobby-Modsettings referenzieren APIShared, leiten von `APIShared.ModSettings.PresetLobbyModSettingsViewModel` ab und registrieren sich über `LobbyModSettingsPresetRegistration.Register(...)`. Kein paralleles Preset-, Rollen-, Persistenz-, Transport- oder Syncsystem. Eigene Mods dürfen `Shared/Runtime/Localization/SerpLocalization.cs` als Quelllink für Texte nutzen; externe Mods brauchen weder Shared-Quelllinks noch ExtendedData.
- Jede gespeicherte Property ausdrücklich klassifizieren: `[SyncHostOnly]` (hostkontrollierte Spielwerte), `[SyncPerPlayer]` (synchronisierte persönliche Werte), `[PresetLocal]` (rein lokal).
- Empfangene Host- oder Trail-Werte gelangen auf Clients nie in die lokale `.msgpack`; die Zusammenführung übernimmt das Presetsystem.
- Sperren nur über die berechneten Bindings: `CanEditHostSettings`, `CanEditClientSettings`, `CanChangePreset`, `CanResetSettings`, `PresetVisibility`, `HostReadOnlyNoticeVisibility`. Commands prüfen dieselben Rechte intern; `[SyncHostOnly]` bleibt die Netzwerk-Sicherheitsgrenze.
- Rollen- und Trail-Zustand sind unabhängig. Ein aktiver Trail sperrt nur, solange der dritte Preseteintrag „Trail“ gewählt ist (außerhalb der Trail-Bearbeitung). Auf Preset 1/2 gelten normale Singleplayer-/Host-/Clientrechte und Änderungen gehen ins lokale Preset; zurück auf „Trail“ stellt den unveränderten Snapshot und die Sperre wieder her.
- `CustomCustomTrail` erfasst in `.modjson` und Mission-Snapshots nur `[SyncHostOnly]`-Properties; fehlende Trail-Properties setzen persönliche Einstellungen nicht zurück. Bei Änderungen am Trail-Zusammenspiel `ExtendedData/src/TrailMissionSettingsCoordinator.cs` mitprüfen.
- Map-/Trail-Erfassung nutzt dieselben Teilnehmer wie APIShareds automatische Savegame-Settings. Mods mit `[ExcludeFromSavegameModSettings]` (z. B. ExtendedData selbst) landen daher weder in Saves noch in Maps/Trails; ihre `[SyncHostOnly]`-Schalter sind faktisch missionsunabhängig, ohne `[MissionIndependent]` (das würde zusätzlich die Speicherung in den persönlichen Speicher verlagern). Missionsinhalte solcher Mods in Saves laufen über eigene ModSaveData-Handler.
- Modsettings werden nur vor/nach einer Partie geändert, nie während einer laufenden (außer auf ausdrückliche Anfrage); das vorhandene Sync-System kann genutzt werden.

## Aufbau und Bedienbarkeit

- Äußerer `ScrollViewer` mit `HorizontalScrollBarVisibility="Auto"` und `VerticalScrollBarVisibility="Auto"`.
- Reihenfolge: „Mod aktivieren“, sichtbar beschriftetes „Preset“, „Zurücksetzen“, Rollenstatus; dann getrennte, visuell unterschiedliche Bereiche „HOST-OPTIONEN“ und „LOKALE CLIENT-OPTIONEN“. Rollenüberschriften in Großbuchstaben, Themenüberschriften normal; deutlich verschiedene Themen bekommen lokalisierte Zwischenüberschriften.
- Reine Client-Mods (z. B. SpawnCastle) legen alles in den Clientbereich.
- Gemischte Mods trennen Host- und Client-Aktivierung technisch: lokaler Schalter (für jeden bedienbar, nur Clientfunktionen) und eigener `[SyncHostOnly]`-Schalter direkt bei „HOST-OPTIONEN“ für Hostfunktionen. Nie einen client-editierbaren Wert als Runtime-Schranke für Hostfunktionen.
- Aktivierungsschalter mit `HostActivationBorder` bzw. `ClientActivationBorder` hervorheben.
- Sliderwerte mit fachlich eindeutiger Einheit (`%`, `x`, Monate, Gruppen, Felder); interne Stärkewerte ohne belastbare Einheit ohne Einheit.
- Vanilla-XAML wenn möglich per Patch statt Komplett-Override ändern (Einzelwurzel-Regel in [script-extender.md](script-extender.md)).

## Modsettings-Suche

- Die globale Suche nutzt ausschließlich ausdrücklich registrierte Quellen aus `APIShared.ModSettings.ModSettingsSearchCatalog` (`APIShared/src/ModSettings/UI/ModSettingsSearchCatalog.cs`). `LobbyModSettingsPresetRegistration.Register(...)` meldet die XAML-Quelle und lokale Treffer-Navigation unserer Preset-Seiten automatisch an. Der Katalog liest lokalisierte Titel, Tooltips und Abschnitte aus XAML und öffentlichen Binding-Properties; DataTemplate-Items sind Momentaufnahmen. Für andere ViewModels die Quelle ausdrücklich registrieren; bei geänderten Texten/Items erneut registrieren. Kein mod-eigenes Suchregister, kein paralleles Index-System, keine Shared-Kopie und keine native Baumsuche im globalen Suchlauf.
- Beim Öffnen des Hubs nie zur Vorab-Realisierung `SelectedTab` umschalten und keine nicht angehängten Noesis-Views messen/arrangieren (kann den nativen Noesis-Zustand reentrant beschädigen).
- Struktur für eindeutige Titel: CheckBoxen/Buttons tragen den Titel im `Content`; Slider, TextBoxen, ComboBoxen stehen mit ihrem Titel in derselben Grid-Zeile oder einem klar zugeordneten Container; zusammengehörige Eingaben teilen denselben Tooltip.
- Nur bei verbleibender Mehrdeutigkeit `shared:ModSettingsSearch.Key` (modintern stabil, eindeutig) und `shared:ModSettingsSearch.Title` (lokalisiert) setzen; der 60000-ms-Tooltip bleibt die durchsuchbare Beschreibung. Mods ohne registrierten Katalog erscheinen weder in globalen Treffern noch in deren Modfilter; ihre normalen Tabs bleiben verfügbar. Ein leerer oder fehlerhafter Katalog löst niemals einen Noesis-Ersatzpfad aus.
- Suchoberfläche selbst mit `shared:ModSettingsSearch.Exclude="True"` ausschließen.
- Direkt bedienbare Treffer verwenden ein neues Control mit sicherer Kopie des Original-Noesis-Bindings und gleichem DataContext (Setter, Commands, Persistenz, MP-Sync bleiben bei der Mod) und übernehmen die effektive Bearbeitbarkeit. Nie über `PropertyInfo.SetValue(...)` oder ein paralleles System ändern; nicht sicher klonbare Bindings bleiben Navigationstreffer.
- Treffer bleiben auf die Breite der SerpsModsHost-Modsettings begrenzt (kein horizontaler Ergebnis-Scroll); im Treffer nur Modname, lokalisierter Titel und möglichst originalgetreuer Editor, Beschreibung nur als umbrechender 60000-ms-Hover-Tooltip.
- Bei Änderungen an der Modsettings-Suche prüft der XAML-Audit, dass die betroffenen Preset-Projekte die Suche über APIShared erhalten und jedes interaktive Setting automatisch eindeutig zuordenbar ist oder explizite Suchmetadaten hat; keine pauschalen oder sachfremden Sammelmarkierungen.

## Tooltips in Modoptionen

- Jedes interaktive Element (Button, CheckBox, ComboBox, Slider, TextBox, editierbare Tabellenzelle) hat einen passenden, nichtleeren Tooltip mit exakt `ToolTipService.ShowDuration="60000"`.
- Das vorhandene Modsettings-Template verwenden. APIShared `SharedToolTipSizing.Enabled` ausdrücklich am Popup aktivieren. Das Template bindet Schriftgröße, Maximalbreite, Rahmenstärke und Innenabstände und enthält einen `TextBlock` mit `TextWrapping="Wrap"`. Keine festen Zeilenumbrüche in Locale-Texten.

## Ingame-Hovertexte und eigene Popup-Tooltips

- Eigene Popup-Tooltips verwenden das vorhandene Modsettings-Template und dessen APIShared-Skalierung. Für von APIShared gerenderte Menüs den jeweiligen Renderer nutzen. Für im Mod erzeugte Text-Popups steht `Shared/Adapters/APIShared/MenuToolTip.cs` zur Verfügung. Dauer 60000 ms.
- Der Vanilla-Popupstil aus `TOOLTIPS.xaml` (Löwen) ist für Mod-Tooltips verboten. Ein bloßes `ToolTip="..."`, `.ToolTip = ...` oder `ToolTipService.SetToolTip(...)` genügt nur, wenn unser Stil im tatsächlichen Ressourcen-/Templatekontext nachweislich gilt; sonst ausdrücklich zuweisen.
- Bewusste Vanilla-Erweiterungen nutzen die bestehende Vanilla-Hovertextstelle ohne zusätzliches Popup: HUD-Aktionsbuttons (Formation inkl. Überlaufpfeil), Rekrutierungsvarianten-Pfeile, Einheitentooltips, Gebäude-/Einheiten-Kosten und -Limits. Diese nicht auf unseren Stil umstellen.
- Bei unklarer Zuordnung einer weiteren Oberfläche vorher den Nutzer fragen. Bestehende korrekte Tooltips und unveränderte Vanilla-Oberflächen erhalten.
- Absichern mit `Shared/Tools/Validation/Test-IngameTooltips.ps1` und Verhaltenstests (Hover, Ausblendung, Fremd-HUD, HUD-Neuerstellung). Darstellung nicht aus einem bestandenen Build ableiten.

## Lokalisierung

- Neue Locale-Keys immer in allen Sprachen ergänzen; ohne bekannte Übersetzung den englischen Text verwenden.

## Pflichttests vor dem Build

- Es gilt die allgemeine [Auswahl nach Relevanz](build-release.md#auswahl-der-prüfungen).
- `_inspect/HostClientPresetTests` ist nur bei Änderungen an Presets, Settings-Persistenz, Rollenrechten, Settings-Synchronisierung oder deren Integration verpflichtend; bei modbezogenen Änderungen die einschlägigen Fälle prüfen, bei Änderungen am gemeinsamen System auch die dadurch betroffenen Verbraucher. Aufruf wie in `_inspect/HostClientPresetTests/README.md` (MSBuild/EXE; `dotnet run` ist für das .NET-Framework-Projekt ungeeignet).
- XAML-, Tooltip- und Locale-Prüfungen unabhängig davon anhand der betroffenen Oberfläche auswählen (einschließlich Locale-Key-Parität und CRLF der geänderten Dateien). Reine XAML-, Tooltip- oder Locale-Änderungen ohne Auswirkungen auf das Presetsystem erfordern keine Preset-Tests.
- Wenn die Preset-Tests erforderlich sind oder ausdrücklich angefordert wurden, deren Test-EXE immer mit erhöhten Rechten bzw. außerhalb der Sandbox ausführen: Sie prüft Persistenz mit atomarem `File.Replace`; in einer Sandbox kann das erste Anlegen der `.msgpack` gelingen, das Ersetzen aber mit `UnauthorizedAccessException` scheitern, was (wegen unterdrückter Logausgabe) nur als verlorener Presetwert erscheint. Ein Persistenz-/Restart-Fehler aus einem sandboxierten Lauf ist keine Produktregression; zuerst dieselbe EXE unverändert erhöht wiederholen, erst bei erneutem Fehlschlag fachlich untersuchen.

## Einstellungen für Varianten

- Bei Einstellungen für einen konkreten Typ die aktuelle Instanz über `APIShared.VariantIdentity` prüfen. Nur bestätigte Originale ändern. Allgemeine Kategorien und notwendige Basisfixes schließen Varianten ein.
- Varianten bei Kosten und Limits mit eigenem `VariantOrder.Key` führen. Ohne Einstellung gelten keine Zusatzkosten und kein Limit. Fehlende Mods beim Bearbeiten eines Presets nicht aus dessen gespeicherten Variantenzeilen entfernen.
- Die Variante vor der ersten Kaufprüfung und bei der synchronisierten Ausführung angeben. Lokale UI-Auswahl im Mehrspieler nie als Simulationsentscheidung verwenden. Siehe [APIShared-Vertrag](../APIShared/docs/UNIT_IDENTITIES.md#variant-orders-and-type-specific-settings).
