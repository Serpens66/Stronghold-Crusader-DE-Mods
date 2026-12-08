# Mod settings in Maps and Custom Trails / Mod-Einstellungen in Maps und Custom Trails

[English](#english) | [Deutsch](#deutsch)

## English

`ExtendedData` can store shared gameplay settings in a Map or beside a Trail mission. Compatible installed mods are discovered automatically, so authors normally configure everything in the Map Editor or Trail Maker instead of editing JSON.

This guide is for Map and Trail authors. Mod developers should use [ExtendedData compatibility for mod authors](Mod%20Compatibilty%20ExtendedData.md#english).

### Create a Map or Trail with mod settings

1. Install ExtendedData and the gameplay mods you want to use.
2. Open your Map in the **Map Editor** or your mission in the **Trail Maker**. In ExtendedData's mod settings, open **MOD SETTINGS IN MAPS AND CUSTOM TRAILS** and choose the behavior for each compatible mod.
3. Use **Mod default** for the mod's baseline (will mean **disabled** for new mods, so mods which are not active in your game when creating the trail), **Player/host** to let the player or host use their own value, or **Fixed value** to use the value you set in that mod's settings.
4. Save the Map or mission with **Include modsettings** enabled. For a Trail, leave **Include modsettings** enabled during Workshop upload too.
5. Test the saved Map or Trail. When sharing a Trail folder, keep the files generated beside each mission together. ExtendedData checks Lord requirements before starting a mission.

To export a Coop Trail, select **Coop Trail** in the Trail Maker. It packages up to 40 existing missions; the first two occupied player slots become host and guest. Place an AI in the second occupied slot if needed; the guest replaces it. Everyone playing needs the same Coop package. For normal preset creation, see [Extensible ModSettings Presets](ModSettings%20Presets.md#english).

If a mod does not appear in ExtendedData, check whether it supports these mission settings. If a mission reports a missing mod, install that mod before starting it.

### Add new mods or settings to an existing Trail

Importing an existing Trail keeps its saved rules. Mods installed later and options added in a mod update start without a saved rule. When you launch a saved mission directly, including in solo Coop, **Mod default** for **Enable Mod** means **Off**, even if the mod is on by default in a normal game. Other unlisted options use their mod defaults. For example, Improved Hunters can be checked in the Trail Maker draft and still be off when you play the exported mission.

1. Open the mission in the Trail Maker. In **ExtendedData → MOD SETTINGS IN MAPS AND CUSTOM TRAILS**, find the mod and select **Fixed value** for **Enable Mod** or for the new option you want the mission to set.
2. In the mod's own settings, check **Enable Mod** or set the desired value. Save the mission with **Include modsettings** checked. If the player or host should choose the value, select **Player/host** for that setting to use their normal saved value.
3. Repeat for each mission you want to update, then export the Trail or Coop Trail again and select the new export to play. If you update the Workshop item, leave **Include modsettings** checked during upload as well.

### For advanced users

The sections below explain authoring details, generated files, multiplayer behavior, and optional JSON editing. A “sidecar” is an additional file kept beside its matching mission. You do not need to edit JSON for the normal Map Editor or Trail Maker workflow.

#### Choose the settings to store

1. Install and enable `ExtendedData` and every compatible gameplay mod the Map or Trail should use.
2. Open the Map Editor or Trail Maker and load or create the Map or mission.
3. Open the `ExtendedData` mod settings and expand a compatible mod.
4. Choose one mode for every relevant setting:
   - **Mod default** uses the safe baseline supplied by that mod. For most gameplay mods this disables the mod or feature.
   - **Player/host** uses the normal saved setting of the singleplayer user or multiplayer host. The mission permits the setting but does not prescribe its value.
   - **Fixed value** stores the value currently shown in the owning mod and applies that value during the mission.
5. Configure fixed values in the owning mod's settings panel, then save the Map or Trail mission.

The selector on a mod heading changes all its settings at once. `Mixed` means that the settings use different modes. Large related lists, including Unit Costs and Extra Features market multipliers, are presented as one atomic selection.

Only persistent `[SyncHostOnly]` settings can become Map or Trail rules. Personal, per-player, local, transient and `[MissionIndependent]` Host settings are not stored as mission rules.

#### Trail Maker authoring and tests

The Trail Maker opens an editable temporary **Trail** draft. It can show current values for settings without a saved rule. When a mission has a settings sidecar, unlisted settings use **Mod default** in ExtendedData. For a mission without a sidecar, including a new unsaved mission, the available settings initially use **Fixed value** so the values shown in each mod can be saved. When you launch the exported mission directly, its saved rules and the mission defaults for unlisted settings determine the values used in play.

Personal, bundled, and external normal presets can be loaded into the draft. The common source selector always offers **Mod defaults**, and additionally offers **Trail settings** or **Map settings** when those valid sources exist. This lets an author reload the saved Trail settings or use the selected Map as a template without modifying either source.

ExtendedData keeps the editable authoring draft while the mission is tested, restarted, opened in the Map Editor, or returned to the Trail Maker. **Include modsettings** beside the Trail Maker Save button controls whether saving writes the draft as a sidecar; it is enabled by default. Disabling it deliberately removes an existing sidecar after the mission is saved. The normal preset Save dialog can create a personal preset from the draft, but can never overwrite a Trail, Map archive, or Coop package. Leaving the authoring context discards the mission draft and restores the previous mission-dependent Host settings; personal edits remain saved. If a draft cannot be loaded or restored safely, ExtendedData falls back to editable mod defaults rather than retaining a partial preset.

#### Resulting files

The Map Editor Save dialog shows **Include modsettings**. It starts unchecked when the opened Map has no ExtendedData entry, including a new Map, but can be checked to add settings on this save. It starts checked when the Map already contains the entry. Its tooltip points to Extended Data's **MOD SETTINGS IN MAPS AND CUSTOM TRAILS** section, where the stored Mod default, Player/host, and Fixed value modes are selected. Saving with the option checked writes the schema-3 document into the appended Map archive as:

```text
_SE_ModData_ExtendedData-MapModSettings.msgpack
```

Despite its suffix, this entry contains UTF-8 JSON. It is separate from `modmap.json`, whose GUID-based namespaces remain unchanged. Disabling the option deliberately removes only this ExtendedData entry; other archive and mod data remain untouched. If settings cannot be saved safely, saving is stopped or rolled back and an error is reported.

Saving `Trail_Mission_1.trail` creates the optional sidecar:

```text
Trail_Mission_1.modtrail.json
```

Keep the sidecar beside its matching `.trail` file with the same base name. If no setting departs from `Mod default`, the document contains no active mod entries. A missing sidecar likewise uses every compatible mod's safe baseline.

A portable Coop Trail package uses matching mission base names. The exporter creates the optional settings sidecar when that mission has active mod entries:

```text
CoopMissions/01.coopmission.json
CoopMissions/01.modtrail.json
```

When uploading a normal or Coop Trail, leave **Include modsettings** checked to ship modsettings sidecars. Uncheck it to upload without modsettings sidecars.

Trail export also creates a Lord-requirements sidecar for each exported mission, independently of the modsettings option:

```text
Trail_Mission_1.trail
Trail_Mission_1.lordrequirements.json
CoopMissions/01.coopmission.json
CoopMissions/01.lordrequirements.json
```

The sidecar binds the selected Custom Lord slots and their AIC/AIV checksums to the mission. It includes the selected `.modlord.json` and Fixes values where available. Keep it beside the matching mission when moving or publishing a Trail. ExtendedData checks it before launch. A Lord whose package contains additional gameplay files must have the matching Script Extender package installed and registered at startup; missing or different required content blocks the mission. Optional media does not by itself make a package mandatory.

#### Custom Lord metadata and media

When a selected Custom Lord has a valid `lordmeta.json`, the Lord-requirements sidecar also stores its complete contents, independently of the modsettings and media options. These saved metadata supply localized names, descriptions, titles and message definitions.

In the Trail Maker, **Embed Custom Lord media** controls whether referenced images, audio and videos are embedded when exporting a normal or Coop Trail. It is disabled by default and can be enabled after saving a mission. Export first uses verified media already stored with the mission. It can also use media from a uniquely matching installed Lord whose metadata exactly match the saved metadata. If the media are unavailable, the export still includes the saved metadata. Identical media are shared across missions. Keep the resulting `LordMedia/` folders, their contents and their relative locations together with the missions and `.lordrequirements.json` sidecars when distributing the Trail.

The Workshop upload page reports whether the exported Trail contains Lord metadata and media, metadata only, or no embedded Lord metadata. Media selection happens in the Trail Maker before export; re-export the Trail to change it. **Include modsettings** on the upload page independently controls the modsettings sidecars. Unchecking it still uploads the Lord requirements and any media already embedded in the exported Trail.

Without embedded media, a registered installed Lord package can supply optional media only when its `lordmeta.json` is text-identical to the metadata saved with the Trail. Matching AIC/AIV checksums alone is insufficient. The saved metadata remain authoritative; additional required gameplay packages must still be installed as described above. See [Custom Lord packages with Script Extender](CustomLordExtendedPackages.md#english) for authoring metadata and media references.

#### Trail portability and Coop packages

Import, backup, clearing and export keep this sidecar with its mission. When you open a mission in the Trail Maker, uniquely matching installed Lord configurations and castles replace their saved versions. If the source is missing or ambiguous, the Maker retains the saved selection. Saving records the current selection and reuses compatible saved extras if the original package is unavailable. If saving the mission or its Lord sidecar fails, the previous pair is preserved. When a slot in an older mission has no usable saved requirements, Custom and Coop Trail export can recover them from a unique installed Lord with the exact saved AIC checksum, preserving the selected castles. Otherwise export asks whether to continue with the AI values saved in the Trail. That choice omits unknown extras such as `.modlord.json` data, Fixes preferences and required script packages. Cancel keeps the previous export intact.

The Trail Maker's **Coop Trail** export packages the first 40 existing missions, in order, as up to four Coop Trail pages of ten missions each. Later Trail Maker missions remain normal Custom Trail missions. The first two occupied player slots become host and guest. The host selects an installed package, and every participant needs matching package contents before a replaced mission can start. A package ends at its actual mission count; slots beyond it are unavailable until Vanilla Coop Trails are selected.

Each Coop mission carries an unchanged copy of its Trail and the map extracted from it (`CoopMissions/Assets/01/mission.trail` and `map.map`). The AI players' AIC, castles, castle options and portraits come from that saved Trail, so neither the original map nor the author's Lord files need to be installed to export or play the package. Custom AI data is applied at the Coop start through APIShared. In multiplayer, a Lord changed by **Customize** to several castles needs Bugfixes and QoL's AIV synchronization, because the lobby transmits only the first castle; without it the start is blocked with an explanation.

#### What players need

Players need `ExtendedData`, APIShared satisfying the installed mods' declared minimum versions, and every mod explicitly mentioned by the Map or mission. A missing mentioned mod is reported when the preset is activated. Unmentioned mods and settings use their mod-defined safe baseline instead of arbitrary local gameplay values.

After the mission ends, compatible mods restore the previous mission-dependent Host settings. Personal edits remain saved. Selecting a Custom Trail first shows a read-only preview: mods absent from its sidecar retain their personal values during selection. Starting that mission directly applies its settings as a read-only mission context, with the safe baseline for unmentioned mods and settings.

For a free Singleplayer Skirmish or Multiplayer host lobby, selecting a Map with valid embedded settings initializes an editable Map working copy. A Trail opened through **Customize** initializes the editable Trail working copy instead; its Map settings remain available only as an explicit source in the common selector. Changing the selected Map or leaving the lobby restores the previous mission-dependent Host settings; personal edits remain saved. Launching from the editable copy applies its current values as a read-only mission snapshot.

Only the Multiplayer host can activate or clear Map settings. ExtendedData authenticates the host packet and binds it to the selected Map name and CRC. Late joiners receive the active state, while malformed data is rejected without partially applying it.

#### JSON format

The editors are the authoritative way to create the file. Manual editing is intended for inspection and tooling; invalid documents are rejected as a whole.

Schema 3 uses the owning BepInEx plugin GUID as each key below `mods`:

```json
{
  "schemaVersion": 3,
  "mods": {
    "StartConditions_Serp": {
      "playerSettings": [
        "EnableMod"
      ],
      "overrides": {
        "SetStartGoldHuman": 500
      }
    }
  }
}
```

Names in `playerSettings` use **Player/host**. Values in `overrides` use **Fixed value**. A property cannot occur in both collections; unlisted properties use **Mod default**. Names and value types must exactly match the installed compatible mod.

See the [larger mission-settings example](../../ExtendedData/Examples/01.modtrail.json.example).

#### Troubleshooting

- If a mod is absent, confirm that it supports the mission-preset contract and search `BepInEx/LogOutput.log` for `Map/Trail mod settings`.
- If a mod is reported missing, install the plugin whose GUID is named by the mission.
- If a fixed value is wrong, reopen the Map or mission in its editor, select **Fixed value**, set the value in the owning mod, and save again.
- When moving files manually, keep `.trail` and `.modtrail.json` base names identical.

### Personal values and mission rules

See [ModSettings Presets: Personal values and mission rules](ModSettings%20Presets.md#personal-values-and-mission-rules).

---

## Deutsch

`ExtendedData` kann gemeinsame Gameplay-Einstellungen in einer Map oder neben einer Trail-Mission speichern. Installierte kompatible Mods werden automatisch erkannt, sodass Ersteller normalerweise alles im Map Editor oder Trail Maker konfigurieren und kein JSON von Hand bearbeiten müssen.

Dieser Guide richtet sich an Map- und Trail-Ersteller. Modentwickler verwenden [ExtendedData-Kompatibilität für Modentwickler](Mod%20Compatibilty%20ExtendedData.md#deutsch).

### Map oder Trail mit Mod-Einstellungen erstellen

1. Installiere ExtendedData und die Gameplay-Mods, die du verwenden möchtest.
2. Öffne deine Map im **Map Editor** oder deine Mission im **Trail Maker**. Öffne in den Mod-Einstellungen von ExtendedData **MODSETTINGS IN MAPS UND CUSTOM TRAILS** und wähle das Verhalten für jeden kompatiblen Mod.
3. Verwende **Mod-Standard** für den Ausgangswert des Mods, **Spieler/Host** für den eigenen Wert des Spielers oder Hosts oder **Fester Wert** für den Wert, den du in den Einstellungen des jeweiligen Mods festlegst.
4. Speichere die Map oder Mission mit aktivierter Option **Modsettings einschließen**. Aktiviere beim Workshop-Upload eines Trails **Modsettings aufnehmen**.
5. Teste die gespeicherte Map oder den Trail. Wenn du einen Trail-Ordner weitergibst, behalte die neben den Missionen erzeugten Dateien zusammen. ExtendedData prüft Lord-Anforderungen vor dem Missionsstart.

Für einen Koop-Trail wähle **Koop-Trail** im Trail Maker. Damit werden bis zu 40 vorhandene Missionen verpackt; die ersten beiden belegten Spielerplätze werden Host und Gast. Belege bei Bedarf den zweiten belegten Platz mit einer KI; der Gast ersetzt sie. Alle Mitspieler benötigen dasselbe Koop-Paket. Wie du normale Presets erstellst, steht in [Erweiterbare ModSettings-Presets](ModSettings%20Presets.md#deutsch).

Erscheint ein Mod nicht in ExtendedData, prüfe, ob er diese Missionseinstellungen unterstützt. Meldet eine Mission einen fehlenden Mod, installiere ihn vor dem Start.

### Neue Mods oder Einstellungen zu einem bestehenden Trail hinzufügen

Beim Import bleiben die gespeicherten Missionsvorgaben erhalten. Später installierte Mods und neue Optionen aus Mod-Updates haben zunächst keine gespeicherte Vorgabe. Beim direkten Start einer gespeicherten Mission bedeutet **„Mod-Standard“** für **„Mod aktivieren“** immer **Aus**, auch im Solo-Koop und wenn der Mod im normalen Spiel standardmäßig an ist. Für andere fehlende Optionen gelten die jeweiligen Mod-Standardwerte. So kann bei Improved Hunters im Trailmaker ein Haken gesetzt sein, obwohl der Mod in der exportierten Mission aus ist.

1. Öffne die Mission im Trailmaker. Wähle unter **ExtendedData → MODSETTINGS IN MAPS UND CUSTOM TRAILS** beim gewünschten Mod für **„Mod aktivieren“** oder die neue Option **„Fester Wert“**.
2. Setze in den Einstellungen des Mods den Haken bei **„Mod aktivieren“** oder stelle den gewünschten Wert ein. Speichere die Mission mit **„Modsettings einschließen“**. Soll der Spieler oder Host selbst entscheiden, wähle für die Einstellung **„Spieler/Host“**. Dann gilt sein normaler gespeicherter Wert.
3. Wiederhole das für jede Mission, die du aktualisieren willst. Exportiere den Trail oder Koop-Trail erneut und wähle zum Spielen den neuen Export aus. Lass bei einem Workshop-Update auch beim Hochladen **„Modsettings einschließen“** aktiviert.

### Für Fortgeschrittene

Die folgenden Abschnitte erklären die Bearbeitung im Detail, erzeugte Dateien, das Multiplayer-Verhalten und die optionale JSON-Bearbeitung. Ein „Sidecar“ ist eine zusätzliche Datei, die neben der zugehörigen Mission liegt. Für den normalen Ablauf im Map Editor oder Trail Maker musst du kein JSON bearbeiten.

#### Zu speichernde Einstellungen auswählen

1. Installiere und aktiviere `ExtendedData` sowie alle kompatiblen Gameplay-Mods, die die Map oder der Trail verwenden soll.
2. Öffne den Map Editor oder Trail Maker und lade oder erstelle die Map beziehungsweise Mission.
3. Öffne die Mod-Einstellungen von `ExtendedData` und klappe einen kompatiblen Mod auf.
4. Wähle für jede relevante Einstellung einen Modus:
   - **Mod-Standard** verwendet den sicheren Ausgangswert des jeweiligen Mods. Bei den meisten Gameplay-Mods deaktiviert dies den Mod oder das Feature.
   - **Spieler/Host** verwendet die normale gespeicherte Einstellung des Einzelspielers beziehungsweise Multiplayer-Hosts. Die Mission erlaubt den Wert, schreibt ihn aber nicht vor.
   - **Fester Wert** speichert den aktuell im zugehörigen Mod angezeigten Wert und wendet ihn während der Mission an.
5. Konfiguriere feste Werte in den Einstellungen des jeweiligen Mods und speichere anschließend die Map oder Trail-Mission.

Der Auswahlknopf an einer Mod-Überschrift ändert alle zugehörigen Einstellungen gleichzeitig. `Gemischt` bedeutet, dass verschiedene Modi verwendet werden. Große zusammengehörige Listen, darunter Unit Costs und die Markt-Multiplikatoren von Extra Features, erscheinen als eine gemeinsame Auswahl.

Nur dauerhafte `[SyncHostOnly]`-Einstellungen können zu Map- oder Trail-Regeln werden. Persönliche, spielerspezifische, lokale und vorübergehende Einstellungen sowie mit `[MissionIndependent]` markierte Hostwerte werden nicht als Missionsvorgaben gespeichert.

#### Trail-Maker-Bearbeitung und Tests

Der Trailmaker öffnet einen vorübergehenden, bearbeitbaren **Trail**-Entwurf. Er kann für Einstellungen ohne gespeicherte Vorgabe die aktuellen Werte anzeigen. Hat die Mission eine Begleitdatei mit Modsettings, zeigt ExtendedData für die darin fehlenden Einstellungen **„Mod-Standard“** an. Bei einer Mission ohne Begleitdatei, auch bei einer neuen ungespeicherten Mission, stehen die verfügbaren Einstellungen zunächst auf **„Fester Wert“**. So lassen sich die in den Mods angezeigten Werte speichern. Beim direkten Start der exportierten Mission gelten die gespeicherten Vorgaben und für fehlende Einstellungen die Missionsstandards.

Persönliche, mitgelieferte und externe normale Presets können in den Entwurf geladen werden. Der gemeinsame Quellenwähler bietet immer **Mod-Standards** und bei gültiger Quelle zusätzlich **Trail-Einstellungen** beziehungsweise **Map-Einstellungen**. Damit kann der Autor die gespeicherten Trail-Einstellungen erneut laden oder die ausgewählte Map als Vorlage verwenden, ohne eine der Quelldateien zu verändern.

ExtendedData behält den bearbeitbaren Entwurf während eines Tests, Neustarts, Wechsels in den Map Editor oder der Rückkehr zum Trail Maker bei. **Modsettings einschließen** neben dem Speichern-Button des Trail Makers legt fest, ob der Entwurf als Sidecar geschrieben wird; die Option ist standardmäßig aktiv. Beim Deaktivieren wird ein vorhandenes Sidecar nach dem Speichern der Mission bewusst entfernt. Über den normalen Preset-Speicherdialog kann aus dem Entwurf ein persönliches Preset entstehen; Trail-, Map- und Koop-Dateien können dort niemals überschrieben werden. Beim Verlassen des Bearbeitungskontexts wird der Missionsentwurf verworfen und die vorherigen missionsabhängigen Hostwerte werden wiederhergestellt; persönliche Änderungen bleiben gespeichert. Kann ein Entwurf nicht sicher geladen oder wiederhergestellt werden, verwendet ExtendedData bearbeitbare Mod-Standardwerte statt eines unvollständigen Presets.

#### Erzeugte Dateien

Der Speicherdialog des Map Editors zeigt **Modsettings einschließen**. Bei einer neuen Map oder einer Map ohne ExtendedData-Eintrag ist die Option zunächst nicht angehakt; sie kann für das erstmalige Speichern der Einstellungen aktiviert werden. Enthält die Map den Eintrag bereits, ist sie zunächst angehakt. Der Tooltip verweist auf den Abschnitt **MODSETTINGS IN MAPS UND CUSTOM TRAILS** in Extended Data, in dem die Modi Mod-Standard, Spieler/Host und Fester Wert gewählt werden. Ist die Option angehakt, wird das Schema-3-Dokument unter folgendem Namen in das angehängte Map-Archiv geschrieben:

```text
_SE_ModData_ExtendedData-MapModSettings.msgpack
```

Trotz der Dateiendung enthält dieser Eintrag UTF-8-JSON. Er ist von `modmap.json` getrennt, deren GUID-basierte Namensräume unverändert bleiben. Beim Deaktivieren wird bewusst nur dieser ExtendedData-Eintrag entfernt; andere Archiv- und Moddaten bleiben unangetastet. Können die Einstellungen nicht sicher gespeichert werden, wird der Speichervorgang abgebrochen oder zurückgerollt und ein Fehler gemeldet.

Beim Speichern von `Trail_Mission_1.trail` entsteht das optionale Sidecar:

```text
Trail_Mission_1.modtrail.json
```

Das Sidecar muss neben der zugehörigen `.trail`-Datei liegen und denselben Basisnamen verwenden. Weicht keine Einstellung von `Mod-Standard` ab, enthält das Dokument keine aktiven Mod-Einträge. Ein fehlendes Sidecar verwendet ebenfalls die sichere Ausgangslage jedes kompatiblen Mods.

Ein portables Koop-Trail-Paket verwendet übereinstimmende Missions-Basisnamen. Der Exporter erzeugt das optionale Settings-Sidecar, wenn die Mission aktive Mod-Einträge hat:

```text
CoopMissions/01.coopmission.json
CoopMissions/01.modtrail.json
```

Lasse beim Workshop-Upload eines normalen oder Koop-Trails **Modsettings aufnehmen** angehakt, um vorhandene Modsettings-Sidecars mitzuliefern. Entferne den Haken, um ohne Modsettings-Sidecars hochzuladen.

Der Trail-Export erstellt außerdem für jede exportierte Mission ein Sidecar mit Lord-Anforderungen, unabhängig von der Modsettings-Option:

```text
Trail_Mission_1.trail
Trail_Mission_1.lordrequirements.json
CoopMissions/01.coopmission.json
CoopMissions/01.lordrequirements.json
```

Das Sidecar bindet die ausgewählten Custom-Lord-Plätze und ihre AIC-/AIV-Prüfsummen an die Mission. Es enthält, soweit vorhanden, die ausgewählten `.modlord.json`- und Fixes-Werte. Beim Verschieben oder Veröffentlichen eines Trails muss es neben der zugehörigen Mission bleiben. ExtendedData prüft es vor dem Start. Enthält das Lord-Paket zusätzliche Gameplay-Dateien, muss das passende Script-Extender-Paket installiert und beim Spielstart registriert sein; fehlende oder abweichende erforderliche Inhalte blockieren die Mission. Optionale Medien allein machen ein Paket nicht verpflichtend.

#### Custom-Lord-Metadaten und Medien

Besitzt ein ausgewählter Custom Lord eine gültige `lordmeta.json`, speichert das Lord-Anforderungs-Sidecar außerdem deren vollständigen Inhalt, unabhängig von den Modsettings- und Medienoptionen. Diese gespeicherten Metadaten liefern lokalisierte Namen, Beschreibungen, Titel und Nachrichtendefinitionen.

Im Trail Maker steuert **Medien der Custom Lords einbetten**, ob referenzierte Bilder, Audio und Videos beim Export eines normalen oder Koop-Trails eingebettet werden. Die Option ist standardmäßig deaktiviert und lässt sich nach dem Speichern der Mission einschalten. Der Export verwendet zuerst überprüfte Medien, die bereits zur Mission gespeichert sind. Er kann auch Medien von einem eindeutig zuordenbaren installierten Lord verwenden, wenn dessen Metadaten exakt mit den gespeicherten Metadaten übereinstimmen. Sind die Medien nicht verfügbar, enthält der Export weiterhin die gespeicherten Metadaten. Gleiche Medien werden von mehreren Missionen gemeinsam genutzt. Gib die erzeugten `LordMedia/`-Ordner samt Inhalt und unveränderten relativen Speicherorten zusammen mit den Missionen und `.lordrequirements.json`-Sidecars weiter.

Die Workshop-Upload-Seite zeigt an, ob der exportierte Trail Lord-Metadaten und Medien, nur Metadaten oder keine eingebetteten Lord-Metadaten enthält. Die Medienauswahl erfolgt im Trail Maker vor dem Export; exportiere den Trail erneut, um sie zu ändern. **Modsettings aufnehmen** auf der Upload-Seite steuert unabhängig davon die Modsettings-Sidecars. Auch ohne diesen Haken werden die Lord-Anforderungen und bereits im exportierten Trail eingebettete Medien hochgeladen.

Ohne eingebettete Medien kann ein registriertes installiertes Lord-Paket optionale Medien nur liefern, wenn seine `lordmeta.json` mit den im Trail gespeicherten Metadaten textidentisch ist. Übereinstimmende AIC-/AIV-Prüfsummen allein reichen nicht. Die gespeicherten Metadaten bleiben maßgeblich; zusätzlich erforderliche Gameplay-Pakete müssen weiterhin wie oben beschrieben installiert sein. Das Anlegen von Metadaten und Medienreferenzen erklärt [Custom-Lord-Pakete mit Script Extender](CustomLordExtendedPackages.md#deutsch).

#### Trail-Portabilität und Koop-Pakete

Import, Sicherung, Leeren und Export halten die Begleitdatei bei ihrer Mission. Beim Öffnen im Trail Maker ersetzen eindeutig zuordenbare installierte Lord-Konfigurationen und Burgen ihre gespeicherten Versionen. Fehlt eine Quelle oder ist sie mehrdeutig, bleibt die gespeicherte Auswahl erhalten. Der Maker speichert die aktuelle Auswahl und verwendet passende gespeicherte Zusatzdaten, falls das ursprüngliche Paket fehlt. Schlägt das Speichern der Mission oder ihrer Lord-Begleitdatei fehl, bleibt das vorherige Dateipaar erhalten. Fehlen bei einem Platz einer älteren Mission verwendbare gespeicherte Anforderungen, kann der Export für Custom und Koop Trails sie von einem eindeutig zuordenbaren installierten Lord mit exakt der gespeicherten AIC-Prüfsumme wiederherstellen. Die ausgewählten Burgen bleiben dabei erhalten. Andernfalls fragt der Export, ob er mit den im Trail gespeicherten KI-Daten fortfahren soll. Diese Wahl lässt unbekannte Zusatzdaten wie `.modlord.json`-Daten, Fixes-Einstellungen und erforderliche Skriptpakete weg. Beim Abbrechen bleibt der bisherige Export erhalten.

Der Export **Koop-Trail** im Trail Maker verpackt die ersten 40 vorhandenen Missionen in ihrer Reihenfolge als bis zu vier Koop-Trail-Seiten mit jeweils zehn Missionen. Spätere Trail-Maker-Missionen bleiben normale Custom-Trail-Missionen. Die ersten beiden belegten Spielerplätze werden Host und Gast. Der Host wählt ein installiertes Paket aus; alle Teilnehmer benötigen übereinstimmende Paketinhalte, bevor eine ersetzte Mission starten kann. Das Paket endet mit seiner tatsächlichen Missionsanzahl; spätere Plätze sind nicht verfügbar, bis wieder Vanilla-Koop-Trails ausgewählt werden.

Jede Koop-Mission enthält eine unveränderte Kopie ihres Trails und die daraus extrahierte Karte (`CoopMissions/Assets/01/mission.trail` und `map.map`). AIC, Burgen, Burgoptionen und Porträts der KI-Spieler stammen aus diesem gespeicherten Trail; weder die Originalkarte noch die Lord-Dateien des Autors müssen zum Exportieren oder Spielen installiert sein. Eigene KI-Daten werden beim Koop-Start über APIShared angewendet. Im Mehrspieler benötigt ein per **Anpassen** auf mehrere Burgen geänderter Lord die AIV-Synchronisierung von Bugfixes and QoL, weil die Lobby nur die erste Burg überträgt; ohne sie wird der Start mit einer Erklärung blockiert.

#### Voraussetzungen für Spieler

Spieler benötigen `ExtendedData`, APIShared mit den von den installierten Mods deklarierten Mindestversionen und jeden von der Map oder Mission ausdrücklich genannten Mod. Ein fehlender genannter Mod wird bei der Aktivierung des Presets gemeldet. Nicht genannte Mods und Einstellungen verwenden ihre moddefinierte sichere Ausgangslage statt beliebiger lokaler Gameplay-Werte.

Nach Missionsende stellen kompatible Mods die vorherigen missionsabhängigen Hostwerte wieder her; persönliche Änderungen bleiben gespeichert. Die Auswahl eines Custom Trails zeigt zunächst eine schreibgeschützte Vorschau: Mods, die nicht im Sidecar genannt werden, behalten während der Auswahl ihre persönlichen Werte. Beim direkten Start werden die Missionseinstellungen als schreibgeschützter Kontext angewendet; für nicht genannte Mods und Einstellungen gilt die sichere Ausgangslage.

In einem freien Einzelspieler-Scharmützel oder einer Multiplayer-Host-Lobby initialisiert die Auswahl einer Map mit gültigen eingebetteten Einstellungen eine bearbeitbare Map-Arbeitskopie. Ein über **Customize** geöffneter Trail initialisiert stattdessen seine bearbeitbare Trail-Arbeitskopie; die Map-Einstellungen stehen nur als ausdrücklich ladbare Quelle im gemeinsamen Wähler bereit. Die Auswahl einer anderen Map oder das Verlassen der Lobby stellt die vorherigen missionsabhängigen Hostwerte wieder her; persönliche Änderungen bleiben gespeichert. Beim Start aus der bearbeitbaren Kopie werden deren aktuelle Werte als schreibgeschützter Missions-Snapshot angewendet.

Nur der Multiplayer-Host kann Map-Einstellungen aktivieren oder löschen. ExtendedData authentifiziert das Host-Paket und bindet es an Namen und CRC der ausgewählten Map. Später beitretende Spieler erhalten den aktiven Zustand; fehlerhafte Daten werden ohne teilweise Anwendung abgelehnt.

#### JSON-Format

Die Editoren sind der maßgebliche Weg zum Erstellen der Datei. Manuelle Bearbeitung ist für Kontrolle und Werkzeuge gedacht; ungültige Dokumente werden vollständig abgelehnt.

Schema 3 verwendet die BepInEx-Plugin-GUID des jeweiligen Mods als Schlüssel unter `mods`:

```json
{
  "schemaVersion": 3,
  "mods": {
    "StartConditions_Serp": {
      "playerSettings": [
        "EnableMod"
      ],
      "overrides": {
        "SetStartGoldHuman": 500
      }
    }
  }
}
```

Namen in `playerSettings` verwenden **Spieler/Host**. Werte in `overrides` verwenden **Fester Wert**. Eine Eigenschaft darf nicht in beiden Sammlungen vorkommen; nicht aufgeführte Eigenschaften verwenden **Mod-Standard**. Namen und Werttypen müssen exakt zum installierten kompatiblen Mod passen.

Siehe das [größere Beispiel für Missionseinstellungen](../../ExtendedData/Examples/01.modtrail.json.example).

#### Fehlerbehebung

- Fehlt ein Mod, prüfe dessen Unterstützung des Missions-Preset-Vertrags und suche in `BepInEx/LogOutput.log` nach `Map/Trail mod settings`.
- Wird ein Mod als fehlend gemeldet, installiere das Plugin mit der von der Mission genannten GUID.
- Ist ein fester Wert falsch, öffne die Map oder Mission erneut im Editor, wähle **Fester Wert**, setze den Wert im zugehörigen Mod und speichere erneut.
- Beim manuellen Verschieben müssen `.trail` und `.modtrail.json` denselben Basisnamen behalten.

### Persönliche Werte und Missionsvorgaben

Siehe [ModSettings Presets: Persönliche Werte und Missionsvorgaben](ModSettings%20Presets.md#persönliche-werte-und-missionsvorgaben).
