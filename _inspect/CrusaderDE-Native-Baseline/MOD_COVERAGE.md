# Modbezogene Baseline-Erweiterung – Arbeitsstand

Stand: 13.12.2026. Ziel ist die Erweiterung der Baseline für tatsächlich verwendete oder thematisch passende Funktionen unserer Workspace-Mods. Diese Datei ist eine Arbeitsübersicht, kein Vanilla-Beleg und keine Behauptung vollständiger Mod-Abdeckung. Maßgeblich sind aktuelle Quellen, die verlinkten Audits und deren Grenzen. Native Referenz: [CURRENT.json](CURRENT.json).

Die vorherigen Arbeiten haben konkrete Fortschritte geliefert: Netzwerkpuffer, RLE, Szenarioeditor und Steuerabrechnung wurden mit Binary Ninja geprüft und kuratiert. Die weitere Auswahl folgt jetzt ausdrücklich den Mod-Verbrauchern. Es werden keine Ingame-Tests, Runtime-Änderungen, neuen Branches oder Veröffentlichungen durchgeführt.

## Offene Arbeitsfolge

| Priorität | Bereich / Verbraucher | Konkreter Prüfbedarf | Stand |
|---|---|---|---|
| 1 | RandomEvents: Farm-Schäden und Kornspeicherdiebstahl | Tatsächliche Auswahl, Plot-/Vegetationsänderungen, getrennte Prozentrechnung und Bedeutung von `Applied` | Abgeschlossen im begrenzten Scope: [Farm-/Diebstahlvertrag](sem/FBCB9319/knowledge/FARM_RANDOM_EVENTS.md) |
| 2 | UnitCosts / UnitLimit; angrenzend ExtraFeatures | Europäische Rekrutierung: Kostenzeilen, Pferd-Sentinel, Prüfmodus, Abbuchung und Reservierung | Abgeschlossen im begrenzten Scope: [Kosten-/Pferdevertrag](sem/FBCB9319/knowledge/EU_RECRUITMENT_COSTS.md) |
| 3 | ExtremePowers / CheatMod / Spectator | Mana-Regeneration, Kosten, Höchstwert und widersprüchliche Feldanker | Primären Audit der Feld-/Managerzuordnung ergänzen; vorhandene Truppenquoten nicht erneut analysieren |
| 4 | RandomEvents | Mad-Cow-Ereignis: Einheitenteil und Farmteil | Nach den Farm-Ereignissen prüfen; bisher überwiegend sekundäre Notizen |
| 5 | ExtraFeatures / UnitCosts | Reiten/Absitzen: Freigabe und Wiederbelegung der Stallplätze | Produktion, Verbrauch und Laden im [Kosten-/Pferdevertrag](sem/FBCB9319/knowledge/EU_RECRUITMENT_COSTS.md) geklärt; vollständiges Mount-/Dismountmodell weiterhin außerhalb dessen Scope |

Die Reihenfolge ist eine datierte Priorisierung, kein allgemeines Verbot anderer sinnvoller Aufgaben. Neue Erkenntnisse können die Auswahl ändern. Laufzeit-, Alias- und Bedeutungsgrenzen eines Audits werden nicht durch dessen Registrierung als erledigt erklärt. Der AIV-Verteidigermasken-/Positionsvertrag ist bereits in AI_MILITARY_ADMISSION beschrieben; eine fehlende einzelne Instruktionsadresse beweist keine neue fachliche Lücke.

## Verbraucher und vorhandener Einstieg

Pfade in der ersten Spalte führen zu aktuellen Mod-Quellen oder Beschreibungen. Vorhandene Audits sind Ausgangspunkte; ihr Vorhandensein beweist keine vollständige Abdeckung aller heutigen Features.

| Verbraucher | Relevante Bereiche | Vorhandener Einstieg / verbleibender Bedarf |
|---|---|---|
| [BuildingCosts](../../BuildingCosts/README.md) | Bauressourcen, Mensch/KI, Turmmaschinen | [Kostentabellen](sem/FBCB9319/knowledge/CONSTRUCTION_COST_TABLES.md); kein zusätzlicher primärer Audit ausgewählt |
| [UnitCosts](../../UnitCosts/README.md) | Gold, Waffen, zusätzliche Kosten, Pferde | [Rekrutierungsidentität](sem/FBCB9319/knowledge/RECRUIT_TRANSFORMATION.md); [Kosten-/Pferdevertrag](sem/FBCB9319/knowledge/EU_RECRUITMENT_COSTS.md) ergänzt |
| [UnitLimit](../../UnitLimit/README.md) | Rekrutierungsanfragen, ausstehende Mengen, erfolgreiche Transition | [Kosten-/Pferdevertrag](sem/FBCB9319/knowledge/EU_RECRUITMENT_COSTS.md) ergänzt Batch-Abbruch und Ressourcenreihenfolge |
| [BuildingLimit](../../BuildingLimit/README.md) | Gebäudecache, vier Stockpile-Records, Turmmaschinen | Kostentabellen und Konstruktion vorhanden; Maschinenzählung bei weiterem Bedarf gezielt verfolgen |
| [StartConditions](../../StartConditions/README.md) | Startwaren, Gold, wartende Waren, Anfangsarmeen | [Gold](sem/FBCB9319/knowledge/PERIODIC_GOLD.md), [Starttruppen/Friedenszeit](sem/FBCB9319/knowledge/VANILLA_PEACE_TIME.md), [Laden/Platzierung](sem/FBCB9319/knowledge/UNIT_LOAD_PLACEMENT_CONTRACTS.md); konkrete Startkonfiguration als späterer Kandidat |
| [AIVPlacement](../../AIVPlacement/README.md) | Offline-Fit, Reihenfolge, Rotation und Teilplatzierung | [AIV-Baubereich](sem/FBCB9319/knowledge/AIV_BUILD_RANGE.md), [AIV-Auswahl](sem/FBCB9319/knowledge/AIV_LOBBY_SELECTION.md); ungelöste Modellfälle einzeln verfolgen |
| [RandomEvents](../../RandomEvents/src/NativeVanillaEventDispatcher.cs) | Native Farm-, Tier- und Diebstahlereignisse | [Farm-/Diebstahlvertrag](sem/FBCB9319/knowledge/FARM_RANDOM_EVENTS.md) ergänzt; Mad Cow bleibt Kandidat |
| [ExtremePowers](../../ExtremePowers/UpdateToNewDLL.md) | Mana, Kosten, Regeneration, Kräfte, erzeugte Truppen | [Extreme-Truppen](sem/FBCB9319/knowledge/EXTREME_TROOPS.md); Mana-Anker noch primär abgleichen |
| [CheatMod](../../CheatMod/README.md) | Wiederauffüllen von Mana und Ressourcen | Mana-Vertrag gemeinsam mit ExtremePowers bearbeiten |
| [ExtraFeatures](../../ExtraFeatures/README.md) | Produktion, Popularität, Gold, Gebäude, Reiten und KI | [Wirtschaft](sem/FBCB9319/knowledge/vanilla/economy.md), [KI](sem/FBCB9319/knowledge/vanilla/ai.md), [Steuern](sem/FBCB9319/knowledge/TAX_DONATION_SETTLEMENT.md); Stallfreigabe als gezielter Kandidat |
| [ImprovedHunters](../../ImprovedHunters/UpdateToNewDLL.md) | Beute, Reservierung, Tierverhalten, Verarbeitung | [Hunter-Verträge](sem/FBCB9319/knowledge/HUNTER_PREY_RULES.md), [Arbeiterketten](sem/FBCB9319/knowledge/TRAPPED_UNIT_RESCUE_AUDIT.md); keine neue primäre Lücke ausgewählt |
| [BugfixesAndQoL](../../BugfixesAndQoL/README.md) | Viele Vanilla-Korrekturen, insbesondere KI/AIV | [KI-Zulassung](sem/FBCB9319/knowledge/AI_MILITARY_ADMISSION.md), [AIV](sem/FBCB9319/knowledge/AIV_BUILD_RANGE.md); Verteidigerfilter bereits beschrieben; [Patrouillen-Verbraucherhinweis](sem/FBCB9319/knowledge/mods/ai.md) auf aktuellen Produktionsstand berichtigt |
| [CastlePlanner](../../CastlePlanner/UpdateToNewDLL.md) | AIV-Import, Projektion, Fit, Bau und Keep-Richtung | [AIV-Baubereich](sem/FBCB9319/knowledge/AIV_BUILD_RANGE.md), [Keep-Richtung](sem/FBCB9319/knowledge/KEEP_DIRECTION.md); Verteidigerfilter bereits in KI-Zulassung beschrieben |
| [Spectator](../../Spectator/UpdateToNewDLL.md) | Spielersicht, Befehle, Ressourcen, Kräfte und Berichte | [Steuerung](sem/FBCB9319/knowledge/PLAYER_CONTROL_CONTEXT.md), [Testwerkzeuge](sem/FBCB9319/knowledge/SPECTATOR_TEST_TOOLS.md), [Berichte](sem/FBCB9319/knowledge/SPECTATOR_REPORTS.md); Mana-Abgleich mitnutzen |
| [ExtendedData](../../ExtendedData/README.md) | AIC/AIV, Karten/Trails, Save-Archive und Mod-Daten | [Session](sem/FBCB9319/knowledge/vanilla/session.md); überwiegend vorhandene Lade-/Archivverträge und verwaltete Paketlogik |
| [APIShared](../../APIShared/UpdateToNewDLL.md) | Gemeinsame Grenzen, Hooks, Ressourcen, Bewegung, Konstruktion | [Mod-Themenindex](sem/FBCB9319/knowledge/mods/INDEX.md); neue Erkenntnisse bei den tatsächlichen Verbrauchern zuordnen |
| [Pathfinding](../../Pathfinding/UpdateToNewDLL.md) | Routen, Portale, Gruppen, Leitern, Assassinen und Gefahren | [Pathing](sem/FBCB9319/knowledge/vanilla/pathing.md); parallele aktive Arbeiten erhalten, nicht doppelt bearbeiten |
| [SerpPresets](../../SerpPresets/info.json) | Modsettings-Presets | Kein eigenständiger nativer Spielvertrag identifiziert |
| [SerpsModsHost](../../SerpsModsHost/src/SerpsModsHostPlugin.cs) / [SerpsMods](../../SerpsMods/apishared-workshop.json) | Bootstrap und Modpack-/Workshop-Metadaten | Kein eigenständiger CrusaderDE-Gameplayvertrag identifiziert |

`Testmods` liefern spezialisierte Nachweise und Verbraucher, sind aber keine zusätzlichen Vanilla-Spielsysteme. Fremde Komponenten und historische Quellen bleiben getrennt. Für jede tatsächliche Erweiterung werden Hash, konkrete Instruktionen, Quellenverbraucher, Vertrauensstufe und offene Fragen dokumentiert; anschließend Themen-/Scope-Zuordnung und Knowledge-Lint prüfen.
