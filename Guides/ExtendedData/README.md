# APIShared guides / APIShared-Anleitungen

[English](#english) | [Deutsch](#deutsch)

## English

From APIShared 0.99.0, remove the standalone ExtendedData plugin and keep the original map and mission files. The folder name is retained for existing guide links.

This directory collects user and developer documentation for `APIShared` and its file conventions. Ordinary presets use the public `APIShared.ModSettings` API; APIShared supplies optional Map, Trail and Lord workflows. Start with the guide for your task; the advanced sections are intended for mod authors.

### Contents

- [Extensible ModSettings presets](ModSettings%20Presets.md#english) — For target-mod and preset authors using APIShared to add, export, copy, and distribute normal loose JSON presets without a separate plugin.
- [Mod settings in Maps and Custom Trails](Custom%20Trail%20Mod%20Settings.md#english) — For Map and Trail authors who want to configure compatible gameplay mods and distribute those settings with normal or Coop Trails.
- [APIShared compatibility for mod authors](Mod%20Compatibilty%20ExtendedData.md#english) — For mod developers whose lobby settings should participate in APIShared mission presets without referencing `ExtendedData.dll`.
- [Custom Lord packages with Script Extender](CustomLordExtendedPackages.md#english) — For Custom Lord authors who want to add Script Extender metadata, localized descriptions, media, Lua, or supported Workshop content.
- [Mod-specific data for Custom Lord AICs](ModLordData.md#english) — For Lord and mod authors adding or reading a mod’s extra AI data in `name.modlord.json` files.
- [Mod-specific data for maps](ModMapData.md#english) — For map and mod authors embedding static GUID-namespaced data as `modmap.json`.

---

## Deutsch

Entferne ab APIShared 0.99.0 das eigenständige ExtendedData-Plugin. Behalte deine Karten und Missionsdateien. Der bisherige Ordnername bleibt für vorhandene Links erhalten.

Dieses Verzeichnis enthält Benutzer- und Entwicklerdokumentation für `APIShared` und seine Dateikonventionen. Normale Presets verwenden die öffentliche API `APIShared.ModSettings`; APIShared ergänzt optionale Map-, Trail- und Lord-Abläufe. Beginne mit der Anleitung für deine Aufgabe; die Abschnitte für Fortgeschrittene richten sich an Modentwickler.

### Inhalt

- [Erweiterbare ModSettings-Presets](ModSettings%20Presets.md#deutsch) — Für Ziel-Mod- und Preset-Autoren, die mit APIShared normale lose JSON-Presets ohne ein zusätzliches Plugin hinzufügen, exportieren, kopieren und verteilen möchten.
- [Mod-Einstellungen in Maps und Custom Trails](Custom%20Trail%20Mod%20Settings.md#deutsch) — Für Map- und Trail-Ersteller, die kompatible Gameplay-Mods konfigurieren und diese Einstellungen mit normalen oder Koop-Trails verteilen möchten.
- [APIShared-Kompatibilität für Modentwickler](Mod%20Compatibilty%20ExtendedData.md#deutsch) — Für Modentwickler, deren Lobby-Einstellungen ohne Referenz auf `ExtendedData.dll` an APIShared-Missions-Presets teilnehmen sollen.
- [Custom-Lord-Pakete mit Script Extender](CustomLordExtendedPackages.md#deutsch) — Für Custom-Lord-Ersteller, die Script-Extender-Metadaten, lokalisierte Beschreibungen, Medien, Lua oder unterstützte Workshop-Inhalte ergänzen möchten.
- [Mod-spezifische Daten für Custom-Lord-AICs](ModLordData.md#deutsch) — Für Lord- und Modentwickler, die zusätzliche KI-Daten eines Mods in `name.modlord.json`-Dateien ergänzen oder lesen.
- [Mod-spezifische Daten für Maps](ModMapData.md#deutsch) — Für Map- und Modentwickler, die statische GUID-getrennte Daten als `modmap.json` einbetten.
