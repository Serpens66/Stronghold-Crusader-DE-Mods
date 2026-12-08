# Externe Komponenten: Script Extender und Fixes-Mod

**Lesen, wenn:** ein Fehler im Script Extender oder im externen Fixes-Mod gefunden bzw. umgangen wird oder Fixes-bezogene Präferenzen, Presets, Merge-/Exportlogik oder Belagerungsfunktionen betroffen sind. Gilt zusätzlich zur Root-`AGENTS.md`.

## Umgang mit Fehlern externer Komponenten

- Der Autor von Script Extender und Fixes-Mod akzeptiert keine Änderungen mehr, auch keine Bugfixes. Deshalb **keine Autorenreports** für diese beiden Projekte; stattdessen untersuchen, wie wir den Fehler möglichst risikoarm in eigenen Mods oder APIShared korrigieren.
- Extender-Korrekturen gehören in APIShared: entweder SE-Code zur Laufzeit korrigieren oder korrigierte Kopien der betroffenen Funktionen in APIShared bereitstellen. Den Weg nach konkretem Fehler, Eingriffsrisiko und Kompatibilität wählen.
- Fixes-Mod-Korrekturen gehören vorzugsweise in BugfixesAndQoL. Ist das technisch nicht sinnvoll, vor einer anderen Zuordnung den Nutzer fragen und die Antwort abwarten.
- Die externen Quellbäume bleiben unverändert (Extender-Fork und Fixes-Klon sind Analysequellen). Native Audits, permanente Hooklebensdauer, Kompatibilitätsprüfungen und Rücksprache-Empfehlungen bei APIShared-Breaking-Changes gelten auch für diese Korrekturen.
- Statische Befunde nicht als nachgewiesene gamebreaking Bugs behandeln. Keine zusätzlichen Nachweise oder Testmods für die folgenden Hinweise ohne neuen Auftrag.

## Bewusst akzeptierter Auswahl-Randfall

- **Nutzerentscheidung vom 04.11.2026:** Bereits an `SetSelectedChimps` übergebene Extender-Aufträge können bei einem Karten-/Spielerwechsel innerhalb ihrer drei Eingabephasen weiterlaufen. Das Fenster ist normalerweise sehr kurz (ca. 75 ms im Standardtakt), durch Pause aber verlängerbar. Ein praktischer Fehlerfall wurde nicht im Spiel reproduziert; es gibt keinen öffentlichen sicheren Abbruch. Der Nutzer akzeptiert diese Grenze: keine zusätzlichen Hooks, privaten Resets oder Ersatzaufträge auf Verdacht. Nicht erneut als neuen Befund melden oder ungefragt absichern. Nur bei neuen konkreten Laufzeitbelegen oder einer verfügbaren eindeutig risikoarmen Abbruchmöglichkeit neu bewerten. Eigene Sitzungs-/Spieler-/Identitätsprüfungen beibehalten. Nachweis: `KNIGHT_SELECTION_TRANSFERS.md` im durch [CURRENT.json](../_inspect/CrusaderDE-Native-Baseline/CURRENT.json) bestimmten Semantic-Ordner.

## Fixes-Kompatibilität

- Quelle: kanonischer lokaler Klon `D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\Fremde Mods\shcde-fixes-main` (https://gitlab.com/rawra-stronghold-crusader/shcde-fixes). Nach dem Fixes-Mod zu laden ist eine erlaubte Kompatibilitätslösung.
- Vor Fixes-bezogener Arbeit die aktuelle `knowledge/FIXES_COMPATIBILITY.md` im Semantic-Ordner aus `_inspect/CrusaderDE-Native-Baseline/CURRENT.json` lesen und bei einem Update die betroffenen Hinweise gegen den neuen lokalen Quellcode abgleichen. Die geprüften Versionen stehen bei den einzelnen Korrekturen.
- Bei einem Fixes-Update die [Korrekturen in BugfixesAndQoL](../BugfixesAndQoL/UpdateToNewDLL.md#korrekturen-für-den-externen-fixes-mod) prüfen. Die [Korrektur der Gebäudezugänge](../BugfixesAndQoL/src/FixesCompatibility/FixesBuildingEntranceCorrection.cs) greift, wenn mindestens einer der beiden Hooks `EnableWorkersKeepPCLDependencyOriginFix` und `EnableStuckOxGruntsFix` aktiviert ist. Bei einem Update für beide Hooks prüfen, ob Arbeiterzuweisung, Gebäudeerzeugung, Zugangsprüfung und Ochsen-Erzeugung weiterhin vom impliziten Einheitenkontext abhängen. Vor Änderung der Modul-ID den nativen Vertrag und die Aufrufe im Koop erneut prüfen.
- `CustomMinPopularityRequiredForBadThings` benötigt `CustomBuildAttemptsRequiredForBadThings` (im Fixes-Mod dokumentiert). Eigene Einstellungen setzen bei gewünschter Grenze beide bewusst (Vanilla-Versuchszahl 100). Interne Popularität ist hundertfach skaliert (5000 = 50, 9000 = 90). Fremde Einstellungen nicht stillschweigend vervollständigen oder begrenzen.
- `EnableAIDistancedSiegeTents`: die 5×5-Abstandsprüfung funktioniert, aber die Zielprüfung kehrt bei gültigen Zielen vorzeitig zurück und ungültige scheitern am Ressourcen-Lookup → die Richtungsprüfung ist unerreichbar. Eigene Belagerungslogik darf sie nicht als Schutz voraussetzen. Eine dadurch verursachte Ingenieurblockade ist nicht nachgewiesen.
- Eigene Kaufpräferenzen enthalten vollständige Paare für Wood, Iron und Ale (`BuyWoodAt/BuyWoodAmount` ist im Fixes-Mod dokumentiert). Fremde unvollständige Paare nicht ergänzen; darstellbare Modderwerte nicht durch eigene Plausibilitätsgrenzen ersetzen.
