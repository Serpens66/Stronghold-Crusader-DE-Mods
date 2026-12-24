# APIShared compatibility for mod authors / APIShared-Kompatibilität für Modentwickler

[English](#english) | [Deutsch](#deutsch)

## English

If you create Maps or Trails, you do not need to follow this guide. Install APIShared and compatible gameplay mods, then use [Mod settings in Maps and Custom Trails](Custom%20Trail%20Mod%20Settings.md#english) to choose their settings in the game.

This guide is for developers of gameplay mods. It explains how to make a mod's host settings available to Map and Trail creators. For ordinary shareable presets, see [Extensible ModSettings Presets](ModSettings%20Presets.md#english).

### For advanced users: mod integration

APIShared can store a compatible mod's persistent host settings in Maps, Custom Trails, and Coop Trail packages. Target mods depend only on APIShared; they must not reference `ExtendedData.dll` or vendor Shared source files.

#### Requirements

Install the complete current APIShared package. Do not include APIShared DLLs in your own mod package; the [compiled third-party example](https://github.com/SHCDE-APIShared/APIShared/blob/main/examples/ThirdPartyMod/ExamplePlugin.cs) declares its dependencies in the plugin and in [info.json](https://github.com/SHCDE-APIShared/APIShared/blob/main/examples/ThirdPartyMod/info.json).

1. Add a hard BepInEx dependency on `APIShared_Serp` using the minimum version required by your APIs. When copying the complete linked example, use its declared minimum dependencies.
2. Reference the installed `APIShared.dll` with `Private=false`. Declare the same minimum APIShared version in `info.json` under `Dependencies`; see [dependency metadata](https://github.com/SHCDE-APIShared/APIShared/blob/main/docs/DEPENDENCIES.md).
3. Derive the registered lobby-settings ViewModel from `APIShared.ModSettings.PresetLobbyModSettingsViewModel`.
4. Every persistent setter calls `CanMutateSetting()` before changing state and `OnPropertyChanged()` afterwards.
5. Register exactly one lobby-settings ViewModel for the plugin GUID through `LobbyModSettingsPresetRegistration.Register`.
6. Expose at least one mission-dependent public readable/writable `[SyncHostOnly]` property without `[DoNotPersist]`. Classify personal properties as `[SyncPerPlayer]` or `[PresetLocal]`. Settings values must be serializable by the shared settings system.

APIShared checks that the disabled mission snapshot contains a deserializable value for every eligible property. If `EnableMod` is among those properties, it must be Boolean; APIShared sets it to `false` in that snapshot. Deriving from `PresetLobbyModSettingsViewModel` supplies the typed endpoint and snapshot implementation. APIShared uses APIShared's participant diagnostics for its compatible-mod list.

Use APIShared 0.100.0 or later for Trail Maker integration. Register on the Unity thread and retain the settings model for the lifetime of the game.

```xml
<PropertyGroup Condition="'$(ApiSharedDir)' == ''">
  <ApiSharedDir>$(GameDir)\BepInEx\plugins\APIShared_Serp</ApiSharedDir>
</PropertyGroup>
<ItemGroup>
  <Reference Include="APIShared">
    <HintPath>$(ApiSharedDir)\APIShared.dll</HintPath>
    <Private>false</Private>
  </Reference>
</ItemGroup>
```

Create the ViewModel once and keep it in a static field. Register it once on the Unity thread, as shown in the complete plugin example. This is the registration call, not a complete plugin class:

```csharp
LobbyModSettingsPresetRegistration.Register(
    this, Logger, Info.Metadata.Name, Settings,
    "ScriptExtenderUI/ExampleSettings.xaml");
```

Declare the APIShared dependency in both the plugin and `info.json`. The `Settings` instance can use this minimal ViewModel shape:

```csharp
using SHCDESE.API.Components.Network;
using APIShared.ModSettings;

public sealed class ExampleSettings : PresetLobbyModSettingsViewModel
{
    private bool enableMod = true;
    private int strength = 100;

    [SyncHostOnly]
    public bool EnableMod
    {
        get => enableMod;
        set
        {
            if (!CanMutateSetting() || enableMod == value) return;
            enableMod = value;
            OnPropertyChanged(nameof(EnableMod));
        }
    }

    [SyncHostOnly]
    public int Strength
    {
        get => strength;
        set
        {
            if (!CanMutateSetting() || strength == value) return;
            strength = value;
            OnPropertyChanged(nameof(Strength));
        }
    }
}
```

Use the public settings namespace in the settings XAML:

```xml
xmlns:shared="clr-namespace:APIShared.ModSettings;assembly=APIShared"
```

The minimal preset row binds `System_PresetLoadText`, `System_OpenPresetLoadCommand`, `System_PresetSaveText`, and `System_OpenPresetSaveCommand`. Use the complete [public XAML example](https://github.com/SHCDE-APIShared/APIShared/blob/main/examples/ThirdPartyMod/Override/ScriptExtenderUI/APISharedExample.xaml) for the Load/Save panels and settings-source controls. The short row alone does not provide the dialogs. APIShared offers **Mod defaults** and adds Trail and Map sources when available.

#### APIShared contract

`PresetLobbyModSettingsViewModel` implements the public typed `IModSettingsPresetEndpoint` and its working-copy extension `IModSettingsWorkingCopyEndpoint`. APIShared accepts this typed contract. Mods deriving from the public base class need no additional implementation.

APIShared owns participant diagnostics, schema-3 documents/codecs, snapshot preparation, author-rule evaluation and temporary mission-settings application/cleanup. APIShared supplies the selected content, source documents, authoring UI and mission lifecycle decisions. Runtime consumers using the document types also reference `APIShared.Content.dll` with `Private=false`; the central APIShared package supplies that assembly. See [mission settings integration](https://github.com/SHCDE-APIShared/APIShared/blob/main/docs/MOD_SETTINGS.md#mission-settings-preparation) for the public preparation and session contracts.

Only mission-dependent public readable/writable `[SyncHostOnly]` properties without `[DoNotPersist]` enter Map/Trail documents. `[MissionIndependent]` Host settings remain personal to the host and are omitted. `[SyncPerPlayer]`, `[PresetLocal]`, `[PersistLocal]`, and transient values remain player-owned. A Boolean host property named `EnableMod` is set to `false` in the safe disabled mission snapshot.

Map and Trail settings remain in schema-3 documents, including optional settings sidecars in Coop packages. Selecting a Custom Trail first opens a read-only preview; mods absent from its sidecar retain their normal values during selection. Starting it directly applies the Trail rules in a read-only mission context, including the safe baseline for unmentioned mods and settings. Customize and Trail Maker use an editable temporary working copy; normal presets and available **Mod defaults**, **Trail settings**, and **Map settings** sources can be loaded without changing source files, and only previous mission-dependent Host settings are restored on exit. Personal edits remain saved. A Trail initially uses only its Trail document even when its Map also contains settings.

A savegame-only exclusion (`[ExcludeFromSavegameModSettings]`) does not exclude a mod from Map/Trail authoring. APIShared queries the `MissionAuthoring` participant diagnostics and separately applies its own opt-out below.

#### Explicit opt-out

To hide a registered plugin from APIShared, declare this exact public constant on its BepInEx plugin class:

```csharp
public const bool ExtendedDataModSettingsOptOut = true;
```

#### Trail Maker selectors

Add a collapsed ComboBox before each supported title with the attached property shared:TrailRule.Key="YourGuid|Property". Use YourGuid|* for the entire mod and a comma-separated property list for a table. Mark each associated input container with `shared:TrailRule.Input="YourGuid|Property"`. Use a separate Grid around controls that already bind IsEnabled or Opacity. Leave selectors outside these containers. Supply a styled ToolTip and exclude only the selector from search. See [APIShared](https://github.com/SHCDE-APIShared/APIShared/blob/main/docs/MOD_SETTINGS.md#trail-maker-rules).

#### Verification

- Open the mod's panel in the Trail Maker and check the selectors. If rejected, the log entry beginning `Map/Trail mod settings [` names the mod and gives the incompatibility reason.
- **Default**, **Host/Player**, and **Author** behave as documented.
- Personal/local/transient properties never enter Map/Trail JSON.
- Map and Trail activation does not replace normal preset storage.
- Host authority and client read-only behavior work in multiplayer.
- The consumer project compiles using APIShared only.

Search `BepInEx/LogOutput.log` for `Map/Trail mod settings` when compatibility is rejected.

---

## Deutsch

Wenn du Maps oder Trails erstellst, musst du diesen Guide nicht durcharbeiten. Installiere APIShared und kompatible Gameplay-Mods und wähle ihre Einstellungen im Spiel wie in [Mod-Einstellungen in Maps und Custom Trails](Custom%20Trail%20Mod%20Settings.md#deutsch) beschrieben.

Dieser Guide richtet sich an Entwickler von Gameplay-Mods. Er erklärt, wie Host-Einstellungen eines Mods für Map- und Trail-Ersteller verfügbar werden. Für normale teilbare Presets siehe [Erweiterbare ModSettings-Presets](ModSettings%20Presets.md#deutsch).

### Für Fortgeschrittene: Mod-Integration

APIShared kann die persistenten Host-Einstellungen eines kompatiblen Mods in Maps, Custom Trails und Koop-Trail-Paketen speichern. Ziel-Mods hängen nur von APIShared ab; sie dürfen weder `ExtendedData.dll` referenzieren noch Shared-Quelldateien einbinden.

#### Voraussetzungen

Installiere das vollständige aktuelle APIShared-Paket. Liefere keine APIShared-DLLs in deinem eigenen Mod-Paket mit; das [kompilierte Fremdmod-Beispiel](https://github.com/SHCDE-APIShared/APIShared/blob/main/examples/ThirdPartyMod/ExamplePlugin.cs) deklariert seine Abhängigkeiten im Plugin und in der [info.json](https://github.com/SHCDE-APIShared/APIShared/blob/main/examples/ThirdPartyMod/info.json).

1. Füge eine harte BepInEx-Abhängigkeit auf `APIShared_Serp` mit der für deine APIs nötigen Mindestversion hinzu. Beim Übernehmen des vollständigen verlinkten Beispiels dessen Mindestabhängigkeiten verwenden.
2. Referenziere die installierte `APIShared.dll` mit `Private=false`. Deklariere dieselbe APIShared-Mindestversion in `info.json` unter `Dependencies`; siehe [Abhängigkeitsmetadaten](https://github.com/SHCDE-APIShared/APIShared/blob/main/docs/DEPENDENCIES.md).
3. Leite das registrierte Lobby-Settings-ViewModel von `APIShared.ModSettings.PresetLobbyModSettingsViewModel` ab.
4. Jeder persistente Setter ruft vor der Änderung `CanMutateSetting()` und danach `OnPropertyChanged()` auf.
5. Registriere über `LobbyModSettingsPresetRegistration.Register` genau ein Lobby-Settings-ViewModel für die Plugin-GUID.
6. Stelle mindestens eine missionsabhängige öffentliche les- und schreibbare `[SyncHostOnly]`-Property ohne `[DoNotPersist]` bereit. Kennzeichne persönliche Properties mit `[SyncPerPlayer]` oder `[PresetLocal]`. Die Werte müssen durch das gemeinsame Einstellungssystem serialisierbar sein.

APIShared prüft, ob der deaktivierte Missionssnapshot für jede geeignete Property einen deserialisierbaren Wert enthält. Falls `EnableMod` zu diesen Properties gehört, muss die Property boolesch sein; APIShared setzt sie in diesem Snapshot auf `false`. Die Ableitung von `PresetLobbyModSettingsViewModel` stellt den typisierten Endpunkt und die Snapshot-Implementierung bereit. APIShared verwendet die Teilnehmerdiagnose für seine Liste kompatibler Mods.

Shared-Quelllinks, Compile-Symbole und eine APIShared-Referenz sind nicht erforderlich. Verwurzle das Settings-Modell und Runtime-Callbacks statisch oder über einen langlebigen Publisher; SHCDE zerstört Startup-Plugin-Komponenten. Registriere auf dem Unity-Thread und verwende logische Aktivierung statt Lifecycle-Teardown. Das Projektbeispiel im englischen Abschnitt gilt unverändert. Lege das ViewModel einmalig in einem statischen Feld an und registriere es einmal auf dem Unity-Thread, wie im vollständigen Plugin-Beispiel gezeigt. Der englische C#-Ausschnitt zeigt den Registrierungsaufruf und die minimale ViewModel-Form; er ist keine vollständige Plugin-Klasse.

Im XAML muss der gemeinsame Namespace auf APIShared zeigen:

```xml
xmlns:shared="clr-namespace:APIShared.ModSettings;assembly=APIShared"
```

Die minimale Preset-Zeile bindet `System_PresetLoadText`, `System_OpenPresetLoadCommand`, `System_PresetSaveText` und `System_OpenPresetSaveCommand`. Die vollständigen Laden-/Speichern-Panels und den Quellenwähler findest du im [öffentlichen XAML-Beispiel](https://github.com/SHCDE-APIShared/APIShared/blob/main/examples/ThirdPartyMod/Override/ScriptExtenderUI/APISharedExample.xaml). Die kurze Buttonzeile allein stellt noch keine Dialoge bereit. APIShared bietet **Mod-Standards** und die jeweils verfügbaren Trail- und Map-Quellen an.

#### APIShared-Vertrag

`PresetLobbyModSettingsViewModel` implementiert die öffentliche typisierte Schnittstelle `IModSettingsPresetEndpoint` sowie deren Arbeitskopie-Erweiterung `IModSettingsWorkingCopyEndpoint`. APIShared akzeptiert diesen typisierten Vertrag. Von der öffentlichen Basisklasse abgeleitete Mods benötigen keine zusätzliche Implementierung.

APIShared besitzt Teilnehmerdiagnose, Schema-3-Dokumente und -Codecs, Snapshot-Vorbereitung, Autorenregelauswertung sowie Anwendung und Bereinigung temporärer Missionseinstellungen. APIShared liefert die ausgewählten Inhalte, Quelldokumente, Autorenoberfläche und Entscheidungen zum Missionslifecycle. Runtime-Verbraucher, die die Dokumenttypen nutzen, referenzieren zusätzlich `APIShared.Content.dll` mit `Private=false`; diese Assembly wird vom zentralen APIShared-Paket bereitgestellt. Die [Missionssettings-Integration](https://github.com/SHCDE-APIShared/APIShared/blob/main/docs/MOD_SETTINGS.md#mission-settings-preparation) beschreibt die öffentlichen Vorbereitungs- und Sitzungsverträge.

Nur missionsabhängige öffentliche les- und schreibbare `[SyncHostOnly]`-Properties ohne `[DoNotPersist]` gelangen in Map-/Trail-Dokumente. Mit `[MissionIndependent]` markierte Hostwerte bleiben persönlich beim Host und werden ausgelassen. `[SyncPerPlayer]`, `[PresetLocal]`, `[PersistLocal]` und transiente Werte bleiben im Besitz des Spielers. Eine boolesche Host-Property namens `EnableMod` wird im sicheren deaktivierten Missionssnapshot auf `false` gesetzt.

Map- und Trail-Einstellungen bleiben in Schema-3-Dokumenten gespeichert, einschließlich optionaler Settings-Sidecars in Koop-Paketen. Die Auswahl eines Custom Trails öffnet zunächst eine schreibgeschützte Vorschau; Mods ohne Eintrag in dessen Sidecar behalten während der Auswahl ihre normalen Werte. Beim direkten Start gelten die Trail-Regeln in einem schreibgeschützten Missionskontext, einschließlich der sicheren Ausgangslage für nicht genannte Mods und Einstellungen. Customize und Trail Maker verwenden eine bearbeitbare temporäre Arbeitskopie; normale Presets sowie verfügbare Quellen **Mod-Standards**, **Trail-Einstellungen** und **Map-Einstellungen** können geladen werden, ohne ihre Quelldateien zu verändern. Beim Verlassen werden nur die vorherigen missionsabhängigen Hostwerte wiederhergestellt; persönliche Änderungen bleiben gespeichert. Ein Trail verwendet anfangs ausschließlich sein Trail-Dokument, auch wenn seine Map ebenfalls Einstellungen enthält.

Ein Ausschluss nur für Spielstände (`[ExcludeFromSavegameModSettings]`) schließt einen Mod nicht von der Map-/Trail-Bearbeitung aus. APIShared verwendet die Teilnehmerdiagnose für `MissionAuthoring` und berücksichtigt zusätzlich das folgende eigene Opt-out.

#### Explizites Opt-out

Um ein registriertes Plugin in APIShared auszublenden, deklariere diese exakte öffentliche Konstante in seiner BepInEx-Plugin-Klasse:

```csharp
public const bool ExtendedDataModSettingsOptOut = true;
```

#### Trail-Maker-Auswahl

Setze vor den Titel eine eingeklappte ComboBox mit shared:TrailRule.Key="DeineGuid|Eigenschaft". Für den gesamten Mod gilt DeineGuid|*. Für Tabellen trennst du die Namen mit Kommas. Markiere den Eingabebereich mit `shared:TrailRule.Input="DeineGuid|Eigenschaft"`. Wenn IsEnabled oder Opacity schon gebunden sind, setze ein Grid um das Eingabefeld. Die Auswahl bleibt außerhalb und erhält einen Tooltip. Schließe nur die Auswahl von der Suche aus. Siehe [APIShared](https://github.com/SHCDE-APIShared/APIShared/blob/main/docs/MOD_SETTINGS.md#trail-maker-rules).

#### Prüfung

- Prüfe die Dropdowns im Trail Maker auf der Modseite. Bei einer Ablehnung nennt der mit `Map/Trail mod settings [` beginnende Logeintrag den Mod und den Grund.
- **Standard**, **Host/Spieler** und **Autor** funktionieren wie dokumentiert.
- Persönliche, lokale und transiente Properties gelangen nie in Map-/Trail-JSON.
- Die Aktivierung einer Map oder eines Trails ersetzt nicht den normalen Presetspeicher.
- Hostautorität und Client-Schreibschutz funktionieren im Multiplayer.
- Das Consumer-Projekt kompiliert ausschließlich gegen APIShared.

Suche bei einer Ablehnung in `BepInEx/LogOutput.log` nach `Map/Trail mod settings`.
