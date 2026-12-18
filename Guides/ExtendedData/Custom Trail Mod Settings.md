# Mod settings in Maps and Custom Trails / Mod-Einstellungen in Maps und Custom Trails

[English](#english) | [Deutsch](#deutsch)

## English

Open **Mod settings** in the **Trail Maker** with APIShared 0.99.0 or later. Each supported mod has a rule selector above the settings. It applies to all eligible settings, including hidden ones. Use the smaller selector before a title to change a single rule. **Mixed** means the rules differ.

| Rule | When playing |
| --- | --- |
| Fixed | Uses the value that was visible when the author saved. |
| Host | Uses the player's own setting in single player or the host's setting in multiplayer. |
| Default | Uses the mod's default. No entry is written for this setting. |

The selectors leave input values and permissions unchanged. Hover for an explanation and, where available, the default value. Related tables share one selector, including buying and selling prices in ExtraFeatures and both unit cost lists in UnitCosts.

### Save a mission or map

1. Set the rules and values. New missions use your last manual rule choices, initially Fixed. Opening or testing an existing mission loads its own rules without changing your preferences.
2. Keep **Include modsettings** checked when saving. The Map Editor uses your last manual Trail Maker rules. Saving unchecked removes all embedded settings for this file.
3. If a previously saved mod is missing, keep it checked to retain its data or uncheck it to remove it. Cancel to leave the file alone. To remove an installed mod, set the entire mod to Default before saving. Repeat for each affected mission.

### Trail Maker authoring and tests

Personal, bundled, and external normal presets can be loaded into the draft. The common source selector always offers **Mod defaults**, and additionally offers **Trail settings** or **Map settings** when those valid sources exist. This lets an author reload the saved Trail settings or use the selected Map as a template without modifying either source.

APIShared keeps the editable authoring draft while the mission is tested, restarted, opened in the Map Editor, or returned to the Trail Maker. **Include modsettings** beside the Trail Maker Save button controls whether saving writes the draft as a sidecar; it is enabled by default. Disabling it deliberately removes an existing sidecar after the mission is saved. The normal preset Save dialog can create a personal preset from the draft, but can never overwrite a Trail, Map archive, or Coop package. Leaving the authoring context discards the mission draft and restores the previous mission-dependent Host settings; personal edits remain saved. If a draft cannot be loaded or restored safely, APIShared falls back to editable mod defaults rather than retaining a partial preset.

#### Resulting files

The Map Editor Save dialog shows **Include modsettings**. It starts unchecked when the opened Map has no APIShared entry, including a new Map, but can be checked to add settings on this save. It starts checked when the Map already contains the entry. The tooltip points to the rules in the Trail Maker mod settings. Saving with the option checked writes the schema-3 document into the appended Map archive as:

```text
_SE_ModData_ExtendedData-MapModSettings.msgpack
```

Despite its suffix, this entry contains UTF-8 JSON. It is separate from `modmap.json`, whose GUID-based namespaces remain unchanged. Disabling the option deliberately removes only this APIShared entry; other archive and mod data remain untouched. If settings cannot be saved safely, saving is stopped or rolled back and an error is reported.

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

The sidecar binds the selected Custom Lord slots and their AIC/AIV checksums to the mission. It includes the selected `.modlord.json` and Fixes values where available. Keep it beside the matching mission when moving or publishing a Trail. APIShared checks it before launch. A Lord whose package contains additional gameplay files must have the matching Script Extender package installed and registered at startup; missing or different required content blocks the mission. Optional media does not by itself make a package mandatory.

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

If a mod is missing, you may continue after the warning. Its settings are skipped. Required content and multiplayer compatibility checks still apply.

After the mission ends, compatible mods restore the previous mission-dependent Host settings. Personal edits remain saved. Selecting a Custom Trail first shows a read-only preview: mods absent from its sidecar retain their personal values during selection. Starting that mission directly applies its settings as a read-only mission context, with the safe baseline for unmentioned mods and settings.

For a free Singleplayer Skirmish or Multiplayer host lobby, selecting a Map with valid embedded settings initializes an editable Map working copy. A Trail opened through **Customize** initializes the editable Trail working copy instead; its Map settings remain available only as an explicit source in the common selector. Changing the selected Map or leaving the lobby restores the previous mission-dependent Host settings; personal edits remain saved. Launching from the editable copy applies its current values as a read-only mission snapshot.

Only the Multiplayer host can activate or clear Map settings. APIShared authenticates the host packet and binds it to the selected Map name and CRC. Late joiners receive the active state, while malformed data is rejected without partially applying it.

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

Names in `playerSettings` use **Host**. Values in `overrides` use **Fixed**. A property cannot occur in both collections; unlisted properties use **Default**. Names and value types must exactly match the installed compatible mod.

See the [larger mission-settings example](../../ExtendedData/Examples/01.modtrail.json.example).

#### Troubleshooting

- If a mod is absent, confirm that it supports the mission-preset contract and search `BepInEx/LogOutput.log` for `Map/Trail mod settings`.
- If a mod is reported missing, install the plugin whose GUID is named by the mission.
- If a fixed value is wrong, reopen the Map or mission in its editor, select **Fixed**, set the value in the owning mod, and save again.
- When moving files manually, keep `.trail` and `.modtrail.json` base names identical.

### Personal values and mission rules

See [ModSettings Presets: Personal values and mission rules](ModSettings%20Presets.md#personal-values-and-mission-rules).

---

## Deutsch

Öffne mit APIShared ab 0.99.0 im **Trail Maker** die **Modsettings**. Das obere Dropdown eines Mods setzt alle unterstützten Regeln, auch für ausgeblendete Einstellungen. Ändere einzelne Regeln direkt vor dem jeweiligen Titel. **Gemischt** zeigt unterschiedliche Regeln an.

| Regel | Wirkung beim Spielen |
| --- | --- |
| Fixed | Übernimmt den Wert, der beim Speichern eingestellt war. |
| Host | Verwendet im Einzelspieler die eigene Einstellung und im Mehrspieler die des Hosts. |
| Default | Verwendet den Standardwert des Mods. Für diese Einstellung entfällt der Eintrag. |

Die Auswahl lässt Eingabefelder, Werte und Berechtigungen unverändert. Der Tooltip erklärt die Regeln und zeigt nach Möglichkeit den Standardwert. Zusammengehörige Tabellen haben eine gemeinsame Auswahl, auch die Einkaufs- und Verkaufspreise bei ExtraFeatures und die Einheitenkostenlisten bei UnitCosts.

### Mission oder Karte speichern

1. Wähle Regeln und Werte. Neue Missionen verwenden deine zuletzt manuell gewählten Regeln. Anfangs gilt Fixed. Öffnen und Testen einer bestehenden Mission lädt ihre eigenen Regeln und lässt deine persönlichen Vorgaben unverändert.
2. Lass beim Speichern **Modsettings einschließen** angehakt. Der Karteneditor übernimmt die zuletzt manuell gewählten Regeln aus dem Trail Maker. Ohne Haken entfernst du beim Speichern sämtliche Modsettings der Datei.
3. Fehlt ein zuvor gespeicherter Mod, bleibt er mit Haken erhalten. Entferne seinen Haken, um seine Daten zu löschen. Abbrechen lässt die Datei unverändert. Für einen installierten Mod wähle oben Default. Wiederhole das für jede betroffene Mission.

### Trail-Maker-Bearbeitung und Tests

Persönliche, mitgelieferte und externe normale Presets können in den Entwurf geladen werden. Der gemeinsame Quellenwähler bietet immer **Mod-Standards** und bei gültiger Quelle zusätzlich **Trail-Einstellungen** beziehungsweise **Map-Einstellungen**. Damit kann der Autor die gespeicherten Trail-Einstellungen erneut laden oder die ausgewählte Map als Vorlage verwenden, ohne eine der Quelldateien zu verändern.

APIShared behält den bearbeitbaren Entwurf während eines Tests, Neustarts, Wechsels in den Map Editor oder der Rückkehr zum Trail Maker bei. **Modsettings einschließen** neben dem Speichern-Button des Trail Makers legt fest, ob der Entwurf als Sidecar geschrieben wird; die Option ist standardmäßig aktiv. Beim Deaktivieren wird ein vorhandenes Sidecar nach dem Speichern der Mission bewusst entfernt. Über den normalen Preset-Speicherdialog kann aus dem Entwurf ein persönliches Preset entstehen; Trail-, Map- und Koop-Dateien können dort niemals überschrieben werden. Beim Verlassen des Bearbeitungskontexts wird der Missionsentwurf verworfen und die vorherigen missionsabhängigen Hostwerte werden wiederhergestellt; persönliche Änderungen bleiben gespeichert. Kann ein Entwurf nicht sicher geladen oder wiederhergestellt werden, verwendet APIShared bearbeitbare Mod-Standardwerte statt eines unvollständigen Presets.

#### Erzeugte Dateien

Der Speicherdialog des Map Editors zeigt **Modsettings einschließen**. Bei einer neuen Map oder einer Map ohne APIShared-Eintrag ist die Option zunächst nicht angehakt; sie kann für das erstmalige Speichern der Einstellungen aktiviert werden. Enthält die Map den Eintrag bereits, ist sie zunächst angehakt. Der Tooltip verweist auf die Speicherregeln in den Modsettings im Trail Maker. Ist die Option angehakt, wird das Schema-3-Dokument unter folgendem Namen in das angehängte Map-Archiv geschrieben:

```text
_SE_ModData_ExtendedData-MapModSettings.msgpack
```

Trotz der Dateiendung enthält dieser Eintrag UTF-8-JSON. Er ist von `modmap.json` getrennt, deren GUID-basierte Namensräume unverändert bleiben. Beim Deaktivieren wird bewusst nur dieser APIShared-Eintrag entfernt; andere Archiv- und Moddaten bleiben unangetastet. Können die Einstellungen nicht sicher gespeichert werden, wird der Speichervorgang abgebrochen oder zurückgerollt und ein Fehler gemeldet.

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

Das Sidecar bindet die ausgewählten Custom-Lord-Plätze und ihre AIC-/AIV-Prüfsummen an die Mission. Es enthält, soweit vorhanden, die ausgewählten `.modlord.json`- und Fixes-Werte. Beim Verschieben oder Veröffentlichen eines Trails muss es neben der zugehörigen Mission bleiben. APIShared prüft es vor dem Start. Enthält das Lord-Paket zusätzliche Gameplay-Dateien, muss das passende Script-Extender-Paket installiert und beim Spielstart registriert sein; fehlende oder abweichende erforderliche Inhalte blockieren die Mission. Optionale Medien allein machen ein Paket nicht verpflichtend.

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

Fehlt ein Mod, kannst du nach der Warnung ohne seine Einstellungen starten. Erforderliche Inhalte und die Multiplayer-Kompatibilität werden weiterhin geprüft.

Nach Missionsende stellen kompatible Mods die vorherigen missionsabhängigen Hostwerte wieder her; persönliche Änderungen bleiben gespeichert. Die Auswahl eines Custom Trails zeigt zunächst eine schreibgeschützte Vorschau: Mods, die nicht im Sidecar genannt werden, behalten während der Auswahl ihre persönlichen Werte. Beim direkten Start werden die Missionseinstellungen als schreibgeschützter Kontext angewendet; für nicht genannte Mods und Einstellungen gilt die sichere Ausgangslage.

In einem freien Einzelspieler-Scharmützel oder einer Multiplayer-Host-Lobby initialisiert die Auswahl einer Map mit gültigen eingebetteten Einstellungen eine bearbeitbare Map-Arbeitskopie. Ein über **Customize** geöffneter Trail initialisiert stattdessen seine bearbeitbare Trail-Arbeitskopie; die Map-Einstellungen stehen nur als ausdrücklich ladbare Quelle im gemeinsamen Wähler bereit. Die Auswahl einer anderen Map oder das Verlassen der Lobby stellt die vorherigen missionsabhängigen Hostwerte wieder her; persönliche Änderungen bleiben gespeichert. Beim Start aus der bearbeitbaren Kopie werden deren aktuelle Werte als schreibgeschützter Missions-Snapshot angewendet.

Nur der Multiplayer-Host kann Map-Einstellungen aktivieren oder löschen. APIShared authentifiziert das Host-Paket und bindet es an Namen und CRC der ausgewählten Map. Später beitretende Spieler erhalten den aktiven Zustand; fehlerhafte Daten werden ohne teilweise Anwendung abgelehnt.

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

Namen in `playerSettings` verwenden **Host**. Werte in `overrides` verwenden **Fixed**. Eine Eigenschaft darf nicht in beiden Sammlungen vorkommen; nicht aufgeführte Eigenschaften verwenden **Default**. Namen und Werttypen müssen exakt zum installierten kompatiblen Mod passen.

Siehe das [größere Beispiel für Missionseinstellungen](../../ExtendedData/Examples/01.modtrail.json.example).

#### Fehlerbehebung

- Fehlt ein Mod, prüfe dessen Unterstützung des Missions-Preset-Vertrags und suche in `BepInEx/LogOutput.log` nach `Map/Trail mod settings`.
- Wird ein Mod als fehlend gemeldet, installiere das Plugin mit der von der Mission genannten GUID.
- Ist ein fester Wert falsch, öffne die Map oder Mission erneut im Editor, wähle **Fixed**, setze den Wert im zugehörigen Mod und speichere erneut.
- Beim manuellen Verschieben müssen `.trail` und `.modtrail.json` denselben Basisnamen behalten.

### Persönliche Werte und Missionsvorgaben

Siehe [ModSettings Presets: Persönliche Werte und Missionsvorgaben](ModSettings%20Presets.md#persönliche-werte-und-missionsvorgaben).
