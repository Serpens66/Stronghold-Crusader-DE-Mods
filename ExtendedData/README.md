# APIShared 0.100.0 · Maps, Trails and Custom Lords

[English](#english) | [Deutsch](#deutsch)

## English

APIShared now includes the former ExtendedData features. Remove the standalone ExtendedData plugin when upgrading. Keep your user data, Maps, Trails and their companion files.

### Custom Trails and Coop Trails

Trail authors can store host-managed settings of compatible mods per mission. APIShared also supports portable Coop Trail packages containing their missions and required maps, Lords, and AIV files.

Active map, Trail and savegame mod settings are kept when restarting a mission, including the Trail author's fixed rules. Packaged Coop missions use their saved AI behaviour and castles even without BugfixesAndQoL; conflicting AI selections or missing synchronization are explained before the mission starts.

Coop packages leave the autosave interval and starting game speed to the lobby. Existing packages may contain these values, but the lobby ignores them and keeps its settings when you switch missions. Online, the host chooses both options. In solo Coop, BugfixesAndQoL uses the lobby interval to write a local autosave.

With BugfixesAndQoL installed, Trail Maker hides both options. Saving or exporting a Trail removes the author's choices from the resulting files.

A custom Coop Trail ends after its last included mission. Later mission slots are unavailable while that package is selected; select Vanilla Coop Trails to play the original missions again.

Saving or exporting a Custom or Coop Trail again preserves its required Lord content and companion files. If extra Lord data cannot be verified, you can confirm an export using only the saved AI behaviour, castles and portrait; unverified extras such as Fixes preferences and required scripts are then omitted.

The complete `lordmeta.json` of each Lord is always saved. The default-off Trail Maker option **Embed Custom Lord media** also stores their images, audio and videos in the Trail, so players do not need a matching installed Lord package; identical media is stored once per Trail.

Missing or conflicting mission files are reported with details in `BepInEx/LogOutput.log`. All players should use the same current version of APIShared for new Coop packages.

With BugfixesAndQoL installed and **Extended map, save and trail dialogs** enabled, the Import Trail dialog can delete local Coop Trail packages after confirmation. Subscribed Workshop Trails remain protected; deletion creates no backup.

- [Mod settings in Maps and Custom Trails](../Guides/ExtendedData/Custom%20Trail%20Mod%20Settings.md#english)
- [APIShared compatibility for mod authors](../Guides/ExtendedData/Mod%20Compatibilty%20ExtendedData.md#english)

### Custom Lords

APIShared supports Script Extender content in Custom Lord packages. Mods can also read additional static data for one AIC from GUID-separated namespaces in a matching `name.modlord.json` file.

Selected Lords bring their associated Fixes preferences into the match, including inherited preferences. Conflicting requirements are reported before starting, and changing the selection restores the previous preferences.

- [Custom Lord packages with Script Extender](../Guides/ExtendedData/CustomLordExtendedPackages.md#english)
- [Mod-specific data for Custom Lord AICs](../Guides/ExtendedData/ModLordData.md#english)

When you load a Coop Trail save containing Custom Lord names and portraits, APIShared restores them and keeps them when you save again. All players should use matching versions of APIShared 0.99.0 or later.

### Map data

Map authors can add a `modmap.json` file to the appended archive of a Script Extender map. Each mod reads only its own GUID namespace. The base map remains usable without APIShared. Mods can read supplemental namespaces through APIShared alone.

- [Mod-specific data for maps](../Guides/ExtendedData/ModMapData.md#english)

The complete index is available under [APIShared guides](../Guides/ExtendedData/README.md#english).

### Mod settings in saved games

The Load Game dialog offers **Use current mod settings**. Your choice is remembered.

Where permitted, current settings can also be used if the saved mod settings cannot be read.

Without a usable checkbox, automatic loads use current supported settings. Existing mission restrictions and fixed Trail creator rules remain in force. Forced states for old or restricted saves do not overwrite your remembered choice. Personal settings remain your own; APIShared's own options are excluded from these gameplay-setting snapshots.

### Choosing rules in the Trail Maker

Open each mod’s settings in the Trail Maker. Choose **Author**, **Host/Player** or **Default** per mod, row or table. A missing mod triggers a warning before play. When saving, keep its settings checked to preserve them or uncheck it to remove them from this mission or map.

The shared **Reset ALL modsettings to:** dropdown also offers **Personal Settings**. Inside an editable Map or Trail working copy, this restores your own stored settings without leaving the mission context.

### Compatibility

Install Script Extender and the complete APIShared 0.99.0 package, including its Content assembly.

All multiplayer participants need matching modpack and APIShared versions. Map and Trail settings apply only to supported gameplay options; personal interface preferences remain your own.

---

## Deutsch

APIShared enthält jetzt die bisherigen ExtendedData-Funktionen. Entferne beim Umstieg das eigenständige ExtendedData-Plugin. Behalte deine Benutzerdaten, Maps, Trails und deren Begleitdateien.

### Custom Trails und Koop-Trails

Trail-Ersteller können hostverwaltete Einstellungen kompatibler Mods pro Mission speichern. APIShared unterstützt außerdem portable Koop-Trail-Pakete mit ihren Missionen und den benötigten Maps, Lords und AIV-Dateien.

Beim Neustart einer Mission bleiben die aktiven Mod-Einstellungen aus Karte, Trail oder Spielstand sowie feste Vorgaben des Trail-Erstellers erhalten. Koop-Pakete verwenden ihr gespeichertes KI-Verhalten und ihre Burgen auch ohne BugfixesAndQoL; widersprüchliche KI-Auswahlen oder fehlende Synchronisierung werden vor dem Start erklärt.

Bei Koop-Paketen bestimmt die Lobby das Autosave-Intervall und das Spieltempo beim Start. Die Lobby ignoriert entsprechende Vorgaben in älteren Paketen und behält ihre Einstellungen beim Missionswechsel. Online wählt der Host beide Werte. Im Solo-Koop nutzt BugfixesAndQoL das Intervall aus der Lobby für den lokalen Autosave.

Mit installiertem BugfixesAndQoL blendet der Trail Maker beide Optionen aus. Beim Speichern und Exportieren übernimmt APIShared die Vorgaben des Autors für diese beiden Optionen nicht in die erzeugten Dateien.

Ein benutzerdefinierter Koop-Trail endet nach seiner letzten enthaltenen Mission. Spätere Missionsplätze sind nicht verfügbar, solange dieses Paket ausgewählt ist. Wähle wieder die Vanilla-Koop-Trails, um die ursprünglichen Missionen zu spielen.

Beim erneuten Speichern oder Exportieren eines Custom- oder Koop-Trails bleiben benötigte Lord-Inhalte und Begleitdateien erhalten. Lassen sich Lord-Zusatzdaten nicht prüfen, kannst du einen Export nur mit gespeichertem KI-Verhalten, Burgen und Porträt bestätigen; ungeprüfte Extras wie Fixes-Präferenzen und benötigte Skripte fehlen dann.

Die vollständige `lordmeta.json` jedes Lords wird immer gespeichert. Die standardmäßig deaktivierte Trail-Maker-Option **Medien der Custom Lords einbetten** speichert zusätzlich Bilder, Audio und Videos im Trail, sodass Mitspieler kein passendes installiertes Lord-Paket brauchen; gleiche Medien werden pro Trail nur einmal gespeichert.

Fehlende oder widersprüchliche Missionsdateien werden mit Details in `BepInEx/LogOutput.log` gemeldet. Alle Spieler sollten für neue Koop-Pakete dieselbe aktuelle Version von APIShared verwenden.

Mit installiertem BugfixesAndQoL und aktivierter Option **Erweiterte Karten-, Spielstand- und Trail-Dialoge** lassen sich lokale Koop-Trail-Pakete nach Bestätigung im Trail-Importdialog löschen. Abonnierte Workshop-Trails bleiben geschützt; beim Löschen wird kein Backup erstellt.

- [Mod-Einstellungen in Maps und Custom Trails](../Guides/ExtendedData/Custom%20Trail%20Mod%20Settings.md#deutsch)
- [APIShared-Kompatibilität für Modentwickler](../Guides/ExtendedData/Mod%20Compatibilty%20ExtendedData.md#deutsch)

### Custom Lords

APIShared unterstützt Script-Extender-Inhalte in Custom-Lord-Paketen. Mods können außerdem zusätzliche statische Daten für eine einzelne AIC aus GUID-getrennten Bereichen einer passenden `name.modlord.json` lesen.

Ausgewählte Lords bringen ihre zugehörigen Fixes-Präferenzen mit in die Partie, einschließlich geerbter Einstellungen. Widersprüchliche Vorgaben werden vor dem Start gemeldet; ein Wechsel der Auswahl stellt die vorherigen Präferenzen wieder her.

- [Custom-Lord-Pakete mit Script Extender](../Guides/ExtendedData/CustomLordExtendedPackages.md#deutsch)
- [Mod-spezifische Daten für Custom-Lord-AICs](../Guides/ExtendedData/ModLordData.md#deutsch)

Wenn ihr einen Koop-Trail-Spielstand mit Namen und Porträts eigener Lords ladet, stellt APIShared diese wieder her und behält sie beim erneuten Speichern bei. Alle Spieler sollten dieselbe APIShared-Version ab 0.99.0 verwenden.

### Map-Daten

Map-Ersteller können eine `modmap.json` in das angehängte Archiv einer Script-Extender-Map aufnehmen. Jeder Mod liest ausschließlich seinen eigenen GUID-Bereich. Die zugrunde liegende Map bleibt ohne APIShared verwendbar. Mods können zusätzliche Namensraumdaten auch über APIShared allein lesen.

- [Mod-spezifische Daten für Maps](../Guides/ExtendedData/ModMapData.md#deutsch)

Das vollständige Inhaltsverzeichnis befindet sich unter [APIShared Guides](../Guides/ExtendedData/README.md#deutsch).

### Mod-Einstellungen in Spielständen

Im Ladedialog merkt sich **Aktuelle Modsettings verwenden** deine Auswahl.

Soweit erlaubt, lassen sich aktuelle Einstellungen auch verwenden, wenn die gespeicherten Mod-Einstellungen nicht lesbar sind.

Fehlt eine nutzbare Checkbox, werden beim automatischen Laden die aktuellen unterstützten Einstellungen verwendet. Bestehende Missionssperren und feste Trail-Autorenregeln bleiben erhalten. Erzwungene Zustände bei alten oder gesperrten Spielständen überschreiben deine gemerkte Auswahl nicht. Persönliche Einstellungen bleiben deine eigenen; die internen APIShared-Optionen sind von diesen Spielsettings-Snapshots ausgenommen.

### Regeln im Trail Maker wählen

Öffne im Trail Maker die Einstellungen des jeweiligen Mods. Wähle **Autor**, **Host/Spieler** oder **Standard** pro Mod, Zeile oder Tabelle. Fehlt ein Mod, kannst du nach einer Warnung trotzdem spielen. Beim Speichern bleiben seine Daten mit Haken erhalten. Ohne Haken entfernst du sie aus dieser Mission oder Karte.

Die gemeinsame Auswahl **ALLE Modsettings zurücksetzen auf:** bietet auch **Persönliche Einstellungen**. In einer bearbeitbaren Karten- oder Trail-Arbeitskopie stellt sie deine eigenen gespeicherten Einstellungen wieder her, ohne den Missionskontext zu verlassen.

### Kompatibilität

Installiere den Script Extender und das vollständige Paket von APIShared ab 0.99.0 einschließlich der Content-DLL.

Alle Mitspieler brauchen dieselben Modpack- und APIShared-Versionen. Karten- und Trail-Einstellungen betreffen nur unterstützte Spieloptionen; persönliche Oberflächen-Einstellungen bleiben deine eigenen.
