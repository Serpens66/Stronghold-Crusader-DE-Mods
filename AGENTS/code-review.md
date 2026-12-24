# Code-Prüfungen: Befunde und Korrekturen verifizieren

**Lesen, wenn:** Code, ein Mod, ein Diff oder ein Konzept auf Fehler, Probleme, Risiken oder Verbesserungen geprüft werden soll (Review, Audit, „Bugs suchen“), auch als Teil eines größeren Auftrags, oder wenn Korrekturen für gefundene Fehler vorgeschlagen bzw. eingebaut werden. Gilt zusätzlich zur Root-`AGENTS.md`.

Ziel: Schon die erste Antwort enthält nur belastbare Befunde. Eine spätere Nachfrage „nochmal genau prüfen“ darf keine gemeldeten Fehler mehr als Fehlalarm entlarven.

## Ablauf: erst sammeln, dann verifizieren, dann melden

Allgemeine Richtlinie: [Befunde einzeln verifizieren](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/reviews-und-pruefungen.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich. Abhängigkeiten hier insbesondere gegen APIShared, Shared, Script Extender, Fixes-Mod und Vanilla prüfen. Bei nativer Verhaltensabhängigkeit zusätzlich [native-analysis.md](native-analysis.md) lesen.

## Einstufung und Format

Allgemeine Richtlinie: [Einstufung und Nachweis von Befunden](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/reviews-und-pruefungen.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich.

## Typische Fehlalarme in diesem Workspace

Vor der Meldung gezielt ausschließen:

- Null-Checks oder Initialisierungsprüfungen, die Lifecycle oder Aufrufreihenfolge bereits garantieren.
- Vermutete Races in Code, der nachweislich nur auf dem Main Thread läuft.
- „Fehlendes Unhook/Unsubscribe/Dispose“ bei bewusst dauerhaft verwurzelten Hooks und Subscriptions ([runtime-lifecycle.md](runtime-lifecycle.md), [native-hooks.md](native-hooks.md)).
- Annahmen über Unity-, BepInEx-, Extender- oder Fixes-Verhalten ohne Prüfung der Quelle bzw. des lokalen Klons.
- Verhalten, das absichtlich Vanilla entspricht.
- Fehler im Script Extender oder Fixes-Mod als Fehler des eigenen Mods ([external-components.md](external-components.md)).
- Rein theoretische Überläufe oder Indexfehler außerhalb der realen Wertebereiche; IDs, Indizes und Enums nach [ids-enums.md](ids-enums.md) prüfen.
- Den bewusst akzeptierten Extender-Auswahlrandfall nicht als neuen Befund wiederholen; Entscheidung und Grenzen unter [external-components.md](external-components.md#bewusst-akzeptierter-auswahl-randfall).

## Korrekturen genauso streng prüfen

Allgemeine Richtlinie: [Korrekturen genauso streng prüfen](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/reviews-und-pruefungen.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich. SHCDE-Ergänzung: MP-Synchronität, Editor, Save-Laden sowie Kompatibilität mit Script Extender, Fixes-Mod und APIShared einbeziehen. Bewusst veröffentlichte Hooks nach [native-hooks.md](native-hooks.md) behandeln.

## Unteragenten

Allgemeine Richtlinie: [Zusammenarbeit](<D:/CDesktopLink/Unterlagen/AI Agent Tools/Richtlinien/allgemeines-arbeiten.md>). Die SHCDE-Ergänzungen dieser Datei bleiben maßgeblich. Bei größeren Reviews kann eine unabhängige Widerlegung der Kandidaten helfen; der koordinierende Chat verifiziert weiterhin selbst.
