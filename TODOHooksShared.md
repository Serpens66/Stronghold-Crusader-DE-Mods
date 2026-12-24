# Gemeinsame Function Detours für bestehende SHCDE-Mods

Dieser Plan beschreibt spätere Änderungen an produktiven Mods. Die Umsetzung in APIShared 0.102.0 und der separate Testmod liefern die Grundlage. Keine der unten genannten produktiven Umstellungen ist damit bereits erledigt. Ein Häkchen erst nach dokumentierter Abnahme setzen.

## Ziel und Grenzen

Mehrere unabhängig kompilierte Mods dürfen eine geprüfte Funktion parallel verwenden. Ein Eigentümer installiert den physischen Einstieg. Jede Mod behält ihre eigene Aktivierungslogik, Fehlerbehandlung und Verantwortung für ihre Auswirkungen. Jede Mod muss allein mit ihren deklarierten Abhängigkeiten funktionieren.

- [API-Vertrag und Signaturen](APIShared/docs/NATIVE_SITES.md#shared-function-entries)
- [Beispiel A](APIShared/examples/SharedDetours/ModA.cs) und [Beispiel B](APIShared/examples/SharedDetours/ModB.cs)
- [Verhaltenstests](APIShared/tests/APISharedTests/SharedDetourTests.cs) und [Spieltest](Testmods/SharedDetourAcceptance/Run.ps1)
- [Native Arbeitsgrundlage](AGENTS/native-analysis.md), [Hookregeln](AGENTS/native-hooks.md), [Lebensdauer](AGENTS/runtime-lifecycle.md), [APIShared-Verträge](AGENTS/apishared.md), [Multiplayer](AGENTS/multiplayer-network.md) und [Tests](AutomatisierungTest.md)

Die folgenden RVAs dienen der Orientierung für CrusaderDE.dll mit SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Vor jeder Migration aktuelle kanonische Spiel-DLL, [Baseline](_inspect/CrusaderDE-Native-Baseline/CURRENT.md), Modquellen, Script Extender und Fixes neu abgleichen. Eine Übereinstimmung der C#-Delegaten ist keine Freigabe für die native Funktion.

## Etappe 0 – Voraussetzungen je Kandidat

1. [ ] Bisheriges Verhalten vor der Änderung festhalten. Jeweils deaktiviert, aktiviert, ungültige Daten und fehlende optionale Abhängigkeit prüfen. Die beobachtbaren Ergebnisse einschließlich Nebenwirkungen, Aufrufzahl und Fehlerpfad definieren.
2. [ ] Vorhandene APIShared-Fachdienste und Extender-Ereignisse zuerst prüfen. Ausschließlich freie Funktionseinstiege einplanen. Keine zweite Registrierung an einem reservierten Einstieg, keine Umdeutung eines Callsite- oder Kontext-Hooks.
3. [ ] Native Prüfung für den konkreten Fall abschließen. Exakte Typbreiten, Vorzeichen, Stackparameter, Rückgaberegister, Aufrufer, Sprungziele, verdrängte vollständige Instruktionen, Fortsetzung, Lebensdauer der Manager und Nebeneffekte belegen. Bisherige Validierungen von Aufrufern, Datenlayouts und benachbarten Instruktionen übernehmen. Ein vom Verbraucher berechneter aktueller Hash beweist keine Prüfung dieser Spielversion.
4. [ ] Festlegen, ob fremde Pre-Änderungen, Veto, spätere Ergebnisänderungen oder Rekursion die Funktion semantisch verändern können. Bei exklusiven Originalaufrufen oder temporär inkonsistenten Daten zurückstellen. Auch andere Mods mit reinen Lese- und Aufrufpfaden berücksichtigen.
5. [ ] Nur in der tatsächlich migrierten Mod die Mindestversion in BepInDependency und info.json gemeinsam auf mindestens 0.102.0 setzen. Vor Verteilung Verfügbarkeit der benötigten APIShared-Version prüfen. Bestehende höhere Anforderungen beibehalten. Andere Mods unverändert lassen.
6. [ ] Beim synchronen LibraryLoaded nach APIShared mit echter GUID, stabiler Gruppen-ID und je Mod eindeutigen Registrierungs-IDs anmelden. Pro unabhängig abschaltbarem Feature eine Gruppe. Unabhängige Ausfallgrenzen erhalten. Erst nach vollständiger Validierung registrieren. Die Gruppe startet aktiv. Bis zur fachlichen Freigabe den bestehenden inaktiven Callback-Pfad erhalten.
7. [ ] Bisherigen physischen Hook für diesen Einstieg im selben Änderungsschritt entfernen. Keine private Ersatzinstallation nach Ablehnung. Bei Ablehnung Ursache, betroffene Funktion und tatsächlichen Funktionsverlust melden. Wenn die Mod ohne den Filter falsche Effekte auslösen würde, das betroffene Feature deaktivieren. Veröffentlichte Hooks nie zur Laufzeit entfernen oder umpatchen.
8. [ ] Bei alten Pattern-Fallbacks für andere DLL-Versionen vorab klären, wie die nachgewiesene Versionsabdeckung erhalten bleibt. Je unterstützter DLL einen geprüften Vertrag liefern. Bei einer offenen Lücke die produktive Migration verschieben.

## Etappe 1 – RandomEvents als Pilot

Alle drei Filter sind lokale Präsentation. Keine Veränderung der synchronisierten Ereignisauswahl oder Zufallsfolge. Der bestehende Umfang der Unterdrückung für nicht betroffene Spieler bleibt maßgeblich.

| Reihenfolge | Bestehender Weg | Vertrag und Umsetzung | Abnahme |
| --- | --- | --- | --- |
| 1a | [FilterSoundEffect](RandomEvents/src/NativeVanillaEventDispatcher.cs#L503), [Soundauflösung](RandomEvents/src/RandomEventSoundNativeLayout.cs), 0x2940 | `void(IntPtr,int)`. In Pre bei aktivem Unterdrückungsbereich den bisherigen Zähler pflegen und Skip aufrufen. Sonst unverändert weiterleiten. | Für den Empfänger genau ein Ton, für andere kein Ton. Normale Sounds, insbesondere [Platzierungsfeedback](BugfixesAndQoL/src/AreaConstruction/NativePlacementFeedback.cs), unbeeinträchtigt. |
| 1b | [FilterActionPoint](RandomEvents/src/NativeWildlifeEventDispatcher.cs#L498), 0xF4D40 | `void(IntPtr,int,int)`. Dieselbe Bereichsprüfung auf den Minimap-Punkt anwenden. Alle direkten Aufrufe von actionPointHandler mitprüfen. | Je Tierereignis richtige Position, richtige Empfänger und genau eine Markierung. Keine doppelten Zähler. |
| 1c | [FilterPresentation](RandomEvents/src/NativeVanillaEventDispatcher.cs#L485), 0x1031B0 | `void(IntPtr,int,int,IntPtr,IntPtr)`. Die zwei Medienzeiger bleiben unverändert. Direkte QueuePresentation-Aufrufe müssen die Filterung genau einmal durchlaufen. | Video, Audio und Nachricht erhalten. Unterdrückte Ereignisse hinterlassen weder Hinweis noch Ton. Speicherlebensdauer der Medien bleibt erhalten. |

- [ ] Je Filter prüfen, ob der direkte Aufrufer bisher die private Filtermethode oder den nativen Einstieg verwendet. Einen Aufruf über den alten Original-Trampolinpfad nicht blind durch einen erneuten Einstieg ersetzen.
- [ ] Ausfall eines Filters getrennt erzwingen. Bisherige Verfügbarkeitsmeldungen und Abhängigkeiten der Ereignistypen vergleichen.
- [ ] Mit zweiter unabhängig kompilierter Mod in beiden Ladereihenfolgen prüfen. Über GetDiagnostics eine installierte Stelle pro Ziel und bei zwei aktiven GUIDs genau einen gemeinsam verwendeten Einstieg je Ziel nachweisen.
- [ ] Einzelspieler und zwei Computer mit wechselndem lokalem Empfänger prüfen. Erst nach erfolgreicher Abnahme weitere Mods migrieren.

## Etappe 2 – Begrenzte KI-Eingriffe in BugfixesAndQoL

| Kandidat | Signatur | Beizubehaltendes Verhalten |
| --- | --- | --- |
| [KI-Wohnhausabriss](BugfixesAndQoL/src/AI/Economy/AIEconomyProtectionHook.cs#L412), 0x3B1D0 | `int(IntPtr,int)` | Nur bei aktivem Schutz und KI-Spieler SkipWithResult(0). Weder Abriss noch Erstattung. Menschen und deaktivierter Schutz unverändert. Auf spätere Überschreibung des Ergebnisses prüfen. |
| [Notabriss](BugfixesAndQoL/src/AI/Economy/AIEmergencyDemolitionDispatch.cs#L23), 0x2D810 | `void(IntPtr,int,int,byte)` | Bestehende Entscheidung und Fehlerbehandlung übernehmen. Nur Abriss samt Erstattung unterdrücken. Kategorie und Byte-Flag auch an den Grenzen unverändert weiterreichen. |
| [Ressourcenmangel](BugfixesAndQoL/src/AI/Economy/AIEconomyProtectionHook.cs#L334), 0x2AA20 | `void(IntPtr,int)` | Ausschließlich nach OriginalCompleted korrigieren. Mangelzähler, Einkaufsentscheidungen und Wiederanlauf erhalten. Den separaten Kontext-Hook für Einzelgebäudepausen nicht mitmigrieren. |
| [Distanz zum Bergfried](BugfixesAndQoL/src/AI/Fixes/AIKeepRangeRuntime.cs#L84) | `long(IntPtr,int,uint,uint,int)` | KI-Bypass mit SkipWithWideResult(0), sonst Original. Beide Koordinaten über Arguments als unsigned Werte behandeln. Lobbyfreigabe, Missionsende und Fehlerabschaltung erhalten. |

- [ ] Die heutige gemeinsame Installation der KI-Wirtschafts-Hooks explizit aufteilen. Eine APIShared-Gruppe garantiert keine atomare Aktivierung fremder Kontext-Hooks. Gemeinsame fachliche Freigabe erst nach Erfolg aller benötigten Teile.
- [ ] KI und Mensch, Schutz an und aus, Ressourcenmangel und Erholung, vorhandene Gebäude, erneuter Kartenstart und gespeicherter Spielstand. Abrisszahl, Waren, Gold und Schlafstatus vor und nach jedem Fall vergleichen.

## Etappe 3 – Einzelne Nachbearbeitungen und Handel

- [ ] [Kontrollgruppen](BugfixesAndQoL/src/LordAndControlGroups/ControlGroupDisbandCleanupRuntime.cs#L74) mit `byte(IntPtr,int,byte)`. Nach tatsächlich ausgeführtem Original die bisherige Einheit entfernen. Sound-Flag und Rückgabebyte unverändert lassen. Gemischte Gruppen, Fremdeinheiten, deaktivierte Bereinigung und Veto testen.
- [ ] [Pestbehandlung](BugfixesAndQoL/src/Plague/PlagueTreatmentFadeFix.cs#L100) mit `void(IntPtr,int)`. Der heutige Vertrag verlangt genau einen Vanilla-Aufruf. Nur umstellen, wenn vetoierende Teilnehmer fachlich verträglich sind. Bei ausgelassenem Original keine Behandlung vortäuschen. Fehler der Phasenkorrektur dürfen die separate Reservierungsbereinigung nach erfolgreichem Original nicht verhindern.
- [ ] [Strg-Handel](BugfixesAndQoL/src/Market/CtrlMarketTradeHook.cs#L292) mit `void(int,int,int)`. Kein Managerparameter. Für Einzelhandel die bestehende Paketlogik und Moduswahl übernehmen. Bei unzureichenden Waren, Gold oder Lager die Vanilla-Fehlermeldung im Normalmodus erhalten. Keine doppelte Paketübermittlung. Kauf, Verkauf, normale Mengen, Tastenzustand und Host/Client abgleichen.

## Etappe 4 – Kandidaten mit zusätzlichen Garantien

| Bereich | Einsatz der API | Voraussetzung für Freigabe |
| --- | --- | --- |
| [Zinnen](BugfixesAndQoL/src/Crenels/CrenelGraphicsHook.cs#L126) | `int(IntPtr,int,int,int)`, Post | MatchesContextRva nur verwenden, wenn der Live-Manager direkt an der geprüften RVA liegt. Meldungen für beobachtete Kacheln auch bei bereits positivem Ergebnis erhalten. Die Referenz des Testmods ist kein Ersatz für die Produktionsprüfung. |
| [Lagergrenzen](BugfixesAndQoL/src/AreaConstruction/StorageEmptyLimitPatch.cs#L138) | `int(IntPtr,int,int)`, Post | Manager, Gebäudetyp, Spieler, Zähler und Fortsetzungsbytes prüfen. Vorhandene und leere Lager sowie Grenzwerte vergleichen. |
| [Heilerziele](ExtraFeatures/src/HealerTargetsRuntime.cs#L108) | `void(IntPtr,int)`, Post | Richtigen UnitManager und tatsächlichen Listenaufbau bestätigen. Zielreihenfolge, Kapazität, Duplikate, Fehlerabschaltung und Leistung prüfen. |
| [Bauvorschau](BugfixesAndQoL/src/BuildPreview/BuildPreviewRuntime.cs#L90) | `void(IntPtr,int,int,short,int)`, Pre und Post | Bisherige Datenzugriffe über eine unabhängig geprüfte Quelle erhalten. Ein Identitätsvergleich allein bietet keinen Zugriff auf Felder. Ohne gleichwertigen sicheren Zugriff vertagen. |
| [KI-Flaggen](ExtraFeatures/src/AiFlagDiseaseTracker.cs#L188) | `void(IntPtr,int)`, State und cleanup | Nur bei eindeutig zuordenbaren verschachtelten Projektilereignissen. Kein anderer Teilnehmer darf fälschlich das gesetzte Spielerkennzeichen erben. |
| [Zuschauer-Bauprüfung](Spectator/src/SpectatorRuntime.Native.cs#L165) | `int(IntPtr,int,int,int)`, Veto und cleanup | Native Ausführung und endgültiges Ergebnis getrennt beobachten. Reguläres Spiel, Editor, Sitzungstausch und Warteschlange prüfen. |
| [Marschtempo](Pathfinding/src/TroopMovement/MarchSelection.cs#L56) | `void(IntPtr,int,int)` | Rekursionsschutz muss während des Originals gelten. Die bisherige Freigabe vor der Tempokorrektur und der Fehlerpfad sind zu erhalten. |
| [Bewegungsmarker](Pathfinding/src/Formations/Markers/LargeMoveTargetMarkerRenderer.cs#L440) | `void(IntPtr)` | Genau ein Frameabschluss und zuverlässige Bereinigung. Rendering und Sprachfeedback getrennt prüfen. |

Managervergleiche funktionieren bei positiven direkten Modul-RVAs. Ein Slot, der einen Heapzeiger enthält, ist kein direkter Manager. Bei dynamischen Instanzen keinen Vergleich durch HasContext ersetzen. Bei jeder Umstellung, die Zugriff auf nicht freigegebene Daten voraussetzt, zuerst einen eigenen fachlichen Vertrag prüfen.

## Bewusst zurückgestellt

- Pathfinding mit Mehrfachaufrufen, alternativen Originalpfaden, Grabenarbeiten, Belagerung, Leiter- und Formationslogik. Ein gemeinsamer Einstieg hat höchstens einen Originalaufruf pro Dispatch. Direkte Originalaufrufe und interne Rekursionsregeln können dadurch ihre Bedeutung verlieren.
- Wasserträger, Pestreservierung, Gerberei und visuelle Zuschauerumschaltung. Selbst eine in umgekehrter Reihenfolge laufende Abschlussphase verhindert nicht, dass andere Pre- oder Post-Teilnehmer vorübergehend veränderten Spielzustand sehen.
- Vorplatzierte KI-Wirtschaft, KI-Angriffslogik, Marktbedarf, ExtraFeatures-Verteidigungsreparatur und spezialisierte ImprovedHunters-Eingriffe. Die dortigen gemeinsamen Installationsbedingungen, Zwischenzustände und eigenen Trampoline separat beurteilen.
- Bestehende APIShared-Fachdienste, verwaltete Hooks, reine Aufrufstellen, Byte-Patches und Eingriffe mitten in Funktionen beibehalten. Erst bei konkret belegtem Bedarf neu bewerten.

## Verbindliche Nachweise je umgestellter Funktion

| Prüfung | Erwartung |
| --- | --- |
| Alte Version gegen neue Version mit identischen Eingaben | Identische Ergebnisse und beabsichtigte Effekte bei alleiniger Nutzung. Im deaktivierten Zustand genau ein unveränderter Originalaufruf. |
| Zwei unabhängig kompilierte Verbraucher | Beide Ladereihenfolgen, verschiedene Prioritäten und Gleichstand testen. Reihenfolge nach Order, GUID und ID. Bei gleichen Zielen genau ein physischer Einstieg. |
| Veto und Wertänderungen | Kein Original nach Veto. Erster Urheber bleibt sichtbar. Post und cleanup laufen. OriginalResult bleibt bei Veto leer. Numerische Überläufe ändern keine Werte. |
| Ausnahmen und Zustände | Fehler vor und nach dem Original sowie in cleanup simulieren. Andere Teilnehmer laufen weiter. Kein privater State bei fehlgeschlagenem Pre. Externe Änderungen lokal absichern. |
| Aktivierung und Rekursion | Deaktivierung während eines Aufrufs wirkt ab dem Folgeaufruf. Pre, Post und cleanup bleiben im selben Aufruf gepaart. Verschachtelte Aufrufe, Threadwechsel und wiederholte Missionen prüfen. |
| Ablehnung | Konflikt, falsche Signatur, unbekannter Hash, abweichende Bytes und zu späte Registrierung führen zu nachvollziehbarer Ablehnung. Keine verlorenen bisherigen Eigentümer oder teilweise aktiven Gruppen. Manipulationen ausschließlich in isolierten Test-Fixtures. |
| Kompatibilität | Allein mit Mindestabhängigkeiten und zusätzlich mit den übrigen Mods, Extender und Fixes. Bestehende Binärverbraucher prüfen. Kein Schreiben an denselben Einstieg aus zwei Installationswegen. |
| Spielverlauf | Neue Einzelspielerpartie, Laden, Karteneditor, Rückkehr zur Lobby, nächste Partie. Für Simulation und gezielte lokale Effekte zusätzlich Host und Client, einschließlich Resync bei relevanten Eingriffen. |
| Leistung | Identische Aufrufzahlen nach Aufwärmen, deaktiviert, ein Teilnehmer, zwei Teilnehmer. Zeit und Allokationen getrennt erfassen. Privater State kann pro Aufruf Speicher kosten. Kritische Pfade zusätzlich unter realer Last messen. |

Für jeden Schritt Modversionen, Git-Stand, Spielhash, Abhängigkeiten, tatsächlich aktive Gruppen, Szenario, erwartete und beobachtete Werte sowie verbleibende Grenzen dokumentieren. Belege ohne produktiven Testcode in den Mods erzeugen.

### Rücknahme und Abschluss

Bei einer Abweichung die nächste Etappe aussetzen und den betreffenden Verbraucher überprüfen. Im laufenden Prozess nur die logische Beteiligung abschalten. Wenn dadurch ein erforderlicher Schutz entfällt, die zugehörige Funktion deaktivieren. Für die Rückkehr zur früheren Installation das Spiel regulär beenden und den geprüften bisherigen Modstand wiederherstellen. Keine doppelte Installation und kein Zurückpatchen veröffentlichter Hooks.

Eine Etappe erst abschließen, wenn die zugehörigen Prüfungen bestanden sind, Restgrenzen dokumentiert wurden und die alte private Installation des migrierten Einstiegs aus dem produktiven Verbraucher entfernt ist.
