# Spielstände im Modpack – Prüfstand 19.12.2026

Geprüfter lokaler Arbeitsstand auf Modpack `develop` ab `ab3232353c284ebba82f703d0dca5c5625fe3531` und APIShared `dev/Serpens66` ab `80c5a1e7ae8bcfea9f36a6b36cee109f6f29e9a2`, jeweils einschließlich der Änderungen dieses Auftrags. Die Ausgangsfassung der Registry stimmt mit APIShared `develop` bei `f9c7d005115bef90908ed30aecdd4bd8356361c2` überein. Spielversion V2.8.2, SHCDE-SE 2.15.2.0, CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.

## Umfang

[Speicherwege und Nachweise](../Shared/Tools/Validation/SaveContracts.psv) führt je Stelle die Quelle, Zustandsregel und den Testbezug. 24 versionierte Registrierungen, 18 direkte Extender-Aufrufe einschließlich der Adapter, vier Slot-Nutzer und zwei indirekte Nutzer für Baukosten und Gerbereien. Das sind 48 Stellen, keine Anzahl gleichzeitig aktiver Mods. Die übrigen durchsuchten Modquellen enthalten keinen eigenen Aufruf dieser Art. Das beweist keine vollständige Rekonstruierbarkeit jedes internen Zustands.

`Shared/Tools/Validation/Test-SaveContracts.ps1 -SelfTest` vergleicht Quellpfade und Aufrufzahlen. Die Prüffälle für fehlende und doppelte Registrierung schlagen wie erwartet an. Bei 25 Stellen steht `baseline-review` für Quellprüfung ohne zugeordneten automatisierten Einzelnachweis. Verlinkte Tests prüfen Teilaspekte. Die Abdeckung aller Übergänge pro Teilnehmer ist offen. Die Prüfung erkennt die angegebenen C#-Aufrufmuster unter `src`. Neue Wrapper und indirekte Aufrufe erfordern eine Erweiterung.

### Mods ohne eigene Registrierung in der Liste

| Mod | Beobachteter Bezug |
| --- | --- |
| BuildingLimit | Modsettings, keine zusätzliche eigene Archivregistrierung gefunden |
| CastlePlanner | Deaktiviert beim Laden die erneute native Burgplatzierung |
| CheatMod | Modsettings und Eingriffe in die laufende Welt |
| ExtendedData | Die untersuchten Trail- und Kartenhandler liegen in APIShared |
| ExtremePowers | Modsettings, keine zusätzliche eigene Archivregistrierung gefunden |
| SerpsModsHost | Schließt den Host explizit aus den automatisch gespeicherten Modsettings aus |
| UnitCosts | Modsettings und native Rekrutierung, Pferdebindung im Rittertest geprüft |
| UnitLimit | Modsettings und prozesslokale Reservierungen. Beim Laden bindet ExtraFeatures die Reservierung erneut. |

## Reproduktion und Verhalten

- Der gemeinsame Steinbedarf behielt die Einheit eines früheren Munitionsauftrags beim Wechsel auf Baumaterial. Der Test in `AiMarket.Tests/Native` reproduzierte vor der Korrektur den Validierungsfehler. Der Produktionspfad ersetzt die Herkunft mit dem neuen Auftrag. Die gemeinsame Erfassung für Spielstand, Checkpoint und Reparatur verwendet denselben Datensatz. Der strenge Leser blieb unverändert. Ein erneuter Versuch im alten Build hat keine garantierte Erfolgsquote.
- Die Burggrabenprüfung scheiterte vor der Änderung an der Deaktivierung durch reine Abfrage. Inaktive Abfragen und fehlgeschlagene Filter lassen den Live-Puffer bestehen. Fehler werden an APIShared gemeldet. Die bestehende Registrierung bleibt optional.
- Bei Ritterumwandlungen ersetzt `KnightPending` den Save-Hook mit Stornierung und verzögertem Speichern. Der neue Eintrag ist für aktuelle Spielstände atomar. Ältere Spielstände ohne Eintrag starten ohne ausstehende Umwandlung. Nur beim Laden einer passenden Mission werden Reservierungen erneut gebunden. Bei ungültiger Zuordnung greift der Stornopfad. Die alten Netzwerkbefehle bleiben lesbar.
- Die Registry vergleicht die unveränderliche Teilnehmerliste per Referenz. Bei Erweiterung prüft sie die Zahl der betroffenen Pflichtteilnehmer erneut. Das setzt die bestehende reine Erweiterung der Liste voraus. Keine neue Tick-Abfrage oder Warteschlange. Während einer unvollständigen nativen Änderung, etwa einer offenen Rettungsoperation, bleiben die bestehenden Sperren wirksam. Eine Überlappung mit einem regulären Spielstand wurde im Test nicht beobachtet. Beschädigte, nicht lesbare oder fehlende Pflichtdaten können einen Schreibvorgang weiterhin verhindern.

## Verifikation

APIShared mit `build.bat /nopause /noinstall /source:working /tests:full` und prozesslokalem `DOTNET_TieredCompilation=0`. Ohne diese Einstellung schlug ein bereits vor der Änderung vorhandener Null-Allokationstest bei isoliertem Lauf fehl. 1.017 Core-Tests bestanden. APISharedTests meldete 2.242 bestanden und einen übersprungenen Test (`ScannedFriendConsumersBindOnlyPinnedInternals`). Native KI-Markt-Tests, 6.528 Burggrabenprüfungen, 8.840 ExtraFeatures-Prüfungen, Rettungssuite, 8.108 ModOptions-Prüfungen und 3.552 AutoSend-Prüfungen bestanden. Die Pathfinding-Suite `Movement.Tests` lief mit dem Modverzeichnis als Arbeitsverzeichnis fehlerfrei durch.

Auf dem getrennten Desktop mit den Test-DLLs und dem übrigen installierten Modpack liefen die folgenden UiAcceptance-Szenarien.

| Szenario | Ergebnis | Beobachtung |
| --- | --- | --- |
| SP-extra-features-production-save | 32/32 | Manuell, Quick- und Autosave mit erneutem Laden, Produktionsfortschritt und Neustart. Schrittzeiten 747, 670 und 656 ms einschließlich Testaufwand. |
| SP-worker-production-editor | 10/10 | Produktionszustand im Editor |
| SP-horse-pending-save | 25/25 | Pausiert nach 2,25 von 15 Simulationssekunden. Archiv direkt geöffnet, Einheit 1097, Stall 1094, Platz 1, 2.250.000 Zeiteinheiten. Nach Laden gleicher Fortschritt, Abschluss und Gold 5.000 → 4.925. |

Die Spieltests decken keinen erzwungenen KI-Auftragswechsel und kein Absteigen mit offener Reservierung ab. Die echte Coop-Fortsetzung, sechs KI-Lords, Vergleich beider Dateien und ausgeführte Resyncs sind bis zur Freigabe des zweiten Rechners zurückgestellt.

## Messungen

`AtomicSaveScalesAcrossParticipants` nutzt die echte Registry mit simuliertem Extender und 20 Wiederholungen. Bei 20.000 Nutzbytes ergaben sich folgende Mittelwerte in ms für Erfassung und Auslieferung. Die Teilnehmer simulieren keine Netzwerkpakete.

| Teilnehmer | Vorher | Nachher | Wiederholung |
| ---: | ---: | ---: | ---: |
| 1 | 0,0392 | 0,0393 | 0,0503 |
| 10 | 0,0864 | 0,0691 | 0,0580 |
| 50 | 0,8544 | 0,1285 | 0,0864 |
| 100 | 2,2020 | 0,1969 | 0,1321 |
| 200 | 8,4666 | 0,3934 | 0,2051 |

Bei 50 Teilnehmern mit 20.000, 200.000 und 2.000.000 Nutzbytes wurden 103.800, 643.800 und 6.043.800 Bytes pro Vorgang zugewiesen. Die Laufzeiten betrugen 0,0864, 0,5304 und 3,8508 ms. Separate Messungen der Engine-Sperre, Wartezeit, Dateiüberprüfung, GC-Pausen und des Prozessspeichers fehlen.

PerfProbe im Automationsmodus bei 1280 × 720, gleicher Einzelspielerstand `test_dustyFPS2.sav` (SHA-256 `E8F684E2AB0692F6781AB5FD3992E11DFA0A56A8A773D19C73622107283978DB`), Zoom 0,175, 12 Sekunden Pause und 18 Sekunden Spiel. A ist die vorhandene Installation, B ersetzt APIShared, BugfixesAndQoL und ExtraFeatures. Dieser Vergleich isoliert die Registry nicht.

| Lauf | FPS Pause | FPS Spiel | Frame p95 ms | Ticks/s | längste Ticklücke ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| A1 | 168,7 | 59,4 | 24,721 | 154,6 | 71,2 |
| B1 | 164,6 | 62,3 | 23,954 | 156,1 | 70,9 |
| A2 | 168,3 | 59,3 | 24,276 | 159,5 | 72,1 |
| B2 | 171,9 | 58,6 | 24,204 | 155,3 | 72,7 |

Kein wiederholter Einbruch im Spielbetrieb. Diese Läufe messen keine Speicherpause. Die Testergebnisse erlauben keine Aussage über die Häufigkeit des ursprünglichen Fehlers.
