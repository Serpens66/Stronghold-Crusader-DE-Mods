# Modbezogene Baseline-Erweiterung – Arbeitsstand

Stand: 13.12.2026. Ziel ist die Erweiterung der Baseline für tatsächlich verwendete oder thematisch passende Funktionen unserer Workspace-Mods. Diese Datei ist eine Arbeitsübersicht, kein Vanilla-Beleg und keine Behauptung vollständiger Mod-Abdeckung. Maßgeblich sind aktuelle Quellen, die verlinkten Audits und deren Grenzen. Native Referenz: [CURRENT.json](CURRENT.json).

Die vorherigen Arbeiten haben konkrete Fortschritte geliefert: Netzwerkpuffer, RLE, Szenarioeditor und Steuerabrechnung wurden mit Binary Ninja geprüft und kuratiert. Die weitere Auswahl folgt ausdrücklich den Mod-Verbrauchern. Die vier ausgewählten neuen Verträge sind inzwischen kuratiert und unabhängig mit kanonischen Bytes abgeglichen; die Übersicht benennt auch bereits abgedeckte oder nur optionale Bereiche. Es werden keine Ingame-Tests, Runtime-Änderungen, neuen Branches oder Veröffentlichungen durchgeführt.

## Ausgewählte Erweiterungen

| Priorität | Bereich / Verbraucher | Konkreter Prüfbedarf | Stand |
|---|---|---|---|
| 1 | RandomEvents: Farm-Schäden und Kornspeicherdiebstahl | Tatsächliche Auswahl, Plot-/Vegetationsänderungen, getrennte Prozentrechnung und Bedeutung von `Applied` | Abgeschlossen im begrenzten Scope: [Farm-/Diebstahlvertrag](sem/FBCB9319/knowledge/FARM_RANDOM_EVENTS.md) |
| 2 | UnitCosts / UnitLimit; angrenzend ExtraFeatures | Europäische Rekrutierung: Kostenzeilen, Pferd-Sentinel, Prüfmodus, Abbuchung und Reservierung | Abgeschlossen im begrenzten Scope: [Kosten-/Pferdevertrag](sem/FBCB9319/knowledge/EU_RECRUITMENT_COSTS.md) |
| 3 | ExtremePowers / CheatMod / Spectator | Mana-Regeneration, Kosten, Höchstwert und widersprüchliche Feldanker | Abgeschlossen im begrenzten Scope: [Mana-Vertrag](sem/FBCB9319/knowledge/EXTREME_POWER_MANA.md), Feldursprünge und Spielerindex geklärt |
| 4 | RandomEvents | Mad-Cow-Ereignis: Einheitenteil und Farmteil | Abgeschlossen im begrenzten Scope: [Kuh-Countdown und Nachzuchtverzögerung](sem/FBCB9319/knowledge/MAD_COW_EVENT.md) |
| 5 | ExtraFeatures / UnitCosts | Reiten/Absitzen: Abgleich der nativen Verträge | Stalllebensdauer im Kosten-/Pferdevertrag geklärt; Erzeugung/HP/Löschen und Auswahllifetime bereits separat abgedeckt. Kein zusätzlicher allgemeiner nativer Audit begründet. |

Die Reihenfolge ist eine datierte Priorisierung, kein allgemeines Verbot anderer sinnvoller Aufgaben. Neue Erkenntnisse können die Auswahl ändern. Laufzeit-, Alias- und Bedeutungsgrenzen eines Audits werden nicht durch dessen Registrierung als erledigt erklärt. Der Mount-/Dismount-Quellenvergleich fand keine zusätzliche unkuratierte native Kernabhängigkeit; etwaige Pending-/Rollback-/Save-Fragen betreffen das Modprotokoll und wurden nicht als neuer nativer Audit ausgegeben. Genaue Stallproduktionssekunden/HUD-Refresh-Kadenz bleiben optionale Detailfragen bei konkretem Bedarf. Der AIV-Verteidigermasken-/Positionsvertrag ist bereits in AI_MILITARY_ADMISSION beschrieben; eine fehlende einzelne Instruktionsadresse beweist keine neue fachliche Lücke.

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
| [RandomEvents](../../RandomEvents/src/NativeVanillaEventDispatcher.cs) | Native Farm-, Tier- und Diebstahlereignisse | [Farm-/Diebstahlvertrag](sem/FBCB9319/knowledge/FARM_RANDOM_EVENTS.md) ergänzt; [Mad Cow](sem/FBCB9319/knowledge/MAD_COW_EVENT.md) ergänzt |
| [ExtremePowers](../../ExtremePowers/UpdateToNewDLL.md) | Mana, Kosten, Regeneration, Kräfte, erzeugte Truppen | [Extreme-Truppen](sem/FBCB9319/knowledge/EXTREME_TROOPS.md); [Mana-Vertrag](sem/FBCB9319/knowledge/EXTREME_POWER_MANA.md) ergänzt |
| [CheatMod](../../CheatMod/README.md) | Wiederauffüllen von Mana und Ressourcen | [Mana-Vertrag](sem/FBCB9319/knowledge/EXTREME_POWER_MANA.md) ergänzt; direkter Refill von Regeneration getrennt |
| [ExtraFeatures](../../ExtraFeatures/README.md) | Produktion, Popularität, Gold, Gebäude, Reiten und KI | [Wirtschaft](sem/FBCB9319/knowledge/vanilla/economy.md), [KI](sem/FBCB9319/knowledge/vanilla/ai.md), [Steuern](sem/FBCB9319/knowledge/TAX_DONATION_SETTLEMENT.md); [Stalllebensdauer](sem/FBCB9319/knowledge/EU_RECRUITMENT_COSTS.md), [Ersatz/Lifecycle](sem/FBCB9319/knowledge/EXTRAFEATURES_SESSION_CALLBACKS.md) und [Auswahl](sem/FBCB9319/knowledge/KNIGHT_SELECTION_TRANSFERS.md) decken aktuellen Mount-Verbraucher ab |
| [ImprovedHunters](../../ImprovedHunters/UpdateToNewDLL.md) | Beute, Reservierung, Tierverhalten, Verarbeitung | [Hunter-Verträge](sem/FBCB9319/knowledge/HUNTER_PREY_RULES.md), [Arbeiterketten](sem/FBCB9319/knowledge/TRAPPED_UNIT_RESCUE_AUDIT.md); keine neue primäre Lücke ausgewählt |
| [BugfixesAndQoL](../../BugfixesAndQoL/README.md) | Viele Vanilla-Korrekturen, insbesondere KI/AIV | [KI-Zulassung](sem/FBCB9319/knowledge/AI_MILITARY_ADMISSION.md), [AIV](sem/FBCB9319/knowledge/AIV_BUILD_RANGE.md); Verteidigerfilter bereits beschrieben; [Patrouillen-Verbraucherhinweis](sem/FBCB9319/knowledge/mods/ai.md) auf aktuellen Produktionsstand berichtigt |
| [CastlePlanner](../../CastlePlanner/UpdateToNewDLL.md) | AIV-Import, Projektion, Fit, Bau und Keep-Richtung | [AIV-Baubereich](sem/FBCB9319/knowledge/AIV_BUILD_RANGE.md), [Keep-Richtung](sem/FBCB9319/knowledge/KEEP_DIRECTION.md); Verteidigerfilter bereits in KI-Zulassung beschrieben |
| [Spectator](../../Spectator/UpdateToNewDLL.md) | Spielersicht, Befehle, Ressourcen, Kräfte und Berichte | [Steuerung](sem/FBCB9319/knowledge/PLAYER_CONTROL_CONTEXT.md), [Testwerkzeuge](sem/FBCB9319/knowledge/SPECTATOR_TEST_TOOLS.md), [Berichte](sem/FBCB9319/knowledge/SPECTATOR_REPORTS.md); [Mana-Vertrag](sem/FBCB9319/knowledge/EXTREME_POWER_MANA.md) ergänzt temporäre Testwerkzeug-Balance |
| [ExtendedData](../../ExtendedData/README.md) | AIC/AIV, Karten/Trails, Save-Archive und Mod-Daten | [Session](sem/FBCB9319/knowledge/vanilla/session.md); überwiegend vorhandene Lade-/Archivverträge und verwaltete Paketlogik |
| [APIShared](../../APIShared/UpdateToNewDLL.md) | Gemeinsame Grenzen, Hooks, Ressourcen, Bewegung, Konstruktion | [Mod-Themenindex](sem/FBCB9319/knowledge/mods/INDEX.md); neue Erkenntnisse bei den tatsächlichen Verbrauchern zuordnen |
| [Pathfinding](../../Pathfinding/UpdateToNewDLL.md) | Routen, Portale, Gruppen, Leitern, Assassinen und Gefahren | [Pathing](sem/FBCB9319/knowledge/vanilla/pathing.md); parallele aktive Arbeiten erhalten, nicht doppelt bearbeiten |
| [SerpPresets](../../SerpPresets/info.json) | Modsettings-Presets | Kein eigenständiger nativer Spielvertrag identifiziert |
| [SerpsModsHost](../../SerpsModsHost/src/SerpsModsHostPlugin.cs) / [SerpsMods](../../SerpsMods/apishared-workshop.json) | Bootstrap und Modpack-/Workshop-Metadaten | Kein eigenständiger CrusaderDE-Gameplayvertrag identifiziert |

`Testmods` liefern spezialisierte Nachweise und Verbraucher, sind aber keine zusätzlichen Vanilla-Spielsysteme. Fremde Komponenten und historische Quellen bleiben getrennt. Für jede tatsächliche Erweiterung werden Hash, konkrete Instruktionen, Quellenverbraucher, Vertrauensstufe und offene Fragen dokumentiert; anschließend Themen-/Scope-Zuordnung und Knowledge-Lint prüfen.

## Pathfinding-Erweiterung, 13.12.2026

Zusätzlich kuratiert: [Besitzerbit-Raster und Feuerzähler](sem/FBCB9319/knowledge/PATH_OWNER_GRID.md) sowie [Rückkanten-Nachbearbeitung](sem/FBCB9319/knowledge/DIRECTION_FINALIZATION.md). Die Prüfung folgt den Verbrauchern in Pathfinding und BugfixesAndQoL: Platzierung, direkte Wegsuche, Cache-Invalidierung und lesende Proben. Zwei neue Audits, 21 vollständige kanonische Funktionsspannen und ergänzende Binary-Ninja-Belege; keine Modänderung oder Spielausführung. Die konkreten Zeit-/Aliasgrenzen stehen in den Audits. Der historische einzelne ungemeldete Bytewechsel ist weiterhin nicht kausal zugeordnet.

## Weitere Pathfinding-Verträge, 13.12.2026

Ergänzt: [Angriffslisten und Grenzen](sem/FBCB9319/knowledge/APPROACH_LIST_BOUNDS.md), [Angriffsfortsetzung und Gruppenfelder](sem/FBCB9319/knowledge/ATTACK_ORDER_CONTINUATIONS.md) sowie [Suchmodus-Prioritäten](sem/FBCB9319/knowledge/GROUND_ROUTE_BUILDERS.md#route-mode-priority-reconciled-2026-12-13-vanilla-facts). Die alten offenen Aussagen sind in der aktuellen Pathing-Zusammenfassung eingegrenzt beziehungsweise aufgelöst. Die Listenanalyse trennt bestätigte bedingte Speicherzugriffe von nicht nachgewiesenen normalen 500er-Spielzuständen. Ausschließlich statisch mit Binary Ninja und unabhängigem Byte-Abgleich; keine Modänderung oder Spieltests.

## Weitere Portal- und Auftragsverträge, 13.12.2026

Neu kuratiert: [Gebäude-/Portalidentität beim Abriss](sem/FBCB9319/knowledge/PORTAL_BUILDING_LIFETIME.md), [Portaltypen 5/7 und Wiederherstellung](sem/FBCB9319/knowledge/PORTAL_LEGACY_TYPES.md), [Bau-Chore-/Refresh-Reihenfolge](sem/FBCB9319/knowledge/PORTAL_PHASE_ORDER.md) und [autonome Angriffsaufträge](sem/FBCB9319/knowledge/AUTONOMOUS_ATTACK_ORDERS.md). Die Texte trennen terminales Löschen von Markierung, einfache Rückverweise von Identitätsbelegen und normale Queue-Ausführung von Sofortübertragung. Command 33 ist nicht pauschal KI-exklusiv. Nur Baseline/Evidenz ergänzt; keine Modänderungen oder Spieltests.

## Zielaufnahme, Befehlsformat und KI-Zuordnung, 13.12.2026

Ergänzt: [Fernkampf-Zielaufnahme](sem/FBCB9319/knowledge/RANGED_TARGET_ACQUISITION.md), [Spieler-Auftragsübertragung](sem/FBCB9319/knowledge/PLAYER_ATTACK_COMMAND_TRANSPORT.md) und [KI-Rally-Stackzuordnung](sem/FBCB9319/knowledge/SIM_TICK_SPIKE_PATHING.md#ai-rally-stack-fragments-and-order-cardinality-2026-12-13-vanilla-facts). Der positive Status der Zielaufnahme ist kein Einheitenzielnachweis; bekannte Producer-Domänen sind keine Empfangs-Whitelist. Die Rally-Zuordnung erklärt den nativen Pfad und dessen begrenzte Gruppenaufrufe, nicht die tatsächliche historische Mitglieder-/Suchzahl oder eine bewiesene periodische Lagursache. Ausschließlich Baseline/Evidenz; keine Modänderungen oder Spieltests.

## 2026-12-13: systematische Pathfinding-Restfragen

Die [ausführliche Arbeitsliste](PATHFINDING_WORKLIST.md) führt16 begrenzte Fragen, Status, Abschlusskriterien und verbleibende historische Erkenntnisgrenzen. Neue Vanilla-Belege: [Suchzustand-Lebensdauer](sem/FBCB9319/knowledge/PATH_SEARCH_STATE_LIFETIME.md), [verschachtelte Angriffssuche](sem/FBCB9319/knowledge/APPROACH_NESTED_SEARCH.md), [Auftragsüberlappung](sem/FBCB9319/knowledge/BUILDING_ATTACK_ORDER_OVERLAP.md) und [Zielcache/Seedtransport](sem/FBCB9319/knowledge/TARGET_CACHE_LIFECYCLE.md). Nur statische Analyse; keine neuen Modänderungen, Builds oder Spieltests dieses Auftrags.

Der statische Durchgang der 16 Punkte ist abgeschlossen; Status und Erkenntnisgrenzen stehen im Arbeitsindex. Weitere Belege: [verzögerte Gruppenidentität](sem/FBCB9319/knowledge/TRIBE_ORDER_IDENTITY.md), [Cursor-Radien/Fallback](sem/FBCB9319/knowledge/BUILDING_CURSOR_RADII_FALLBACK.md) und die [native Mauer-Kontaktgeometrie](sem/FBCB9319/knowledge/APPROACH_NESTED_SEARCH.md#p02-follow-up-constructor-admissible-low-stair-contact-geometry-2026-12-13). Historische Ursachen und tatsächliche UI-/Spielauswirkungen werden dadurch nicht rückwirkend bewiesen.

## Follow-up: offline recovery and future runtime coverage

The [deferred test list](PATHFINDING_INGAME_TESTS.md) records17 concrete remaining runtime/acceptance questions and the offline work to perform first. Existing archived logs and historical Git observers were re-evaluated; P13/P15 remain historically unresolved where the needed first-event trace is missing, while P16 now has event-specific retained-log cost attribution. All work in this follow-up remains offline/static; no game, test runner or new mod code was started.

Portal follow-up now also compares the older DE image and an existing HD annotated program, and decodes848 unique local portal tables with no active5/7 records in that set. Unknown historical semantic names remain explicit. Temporary program/project exports are removed; the retained extractor, parser, hash inventory and independent review make the offline work reproducible. Later gameplay questions remain in the17-entry test list; no test was started.
