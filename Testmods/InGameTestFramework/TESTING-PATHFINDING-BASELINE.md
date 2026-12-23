# Vorbereitete Pathfinding-Baseline-Tests

Die ausgeführten Läufe und ihre Belege stehen in den [Ingame-Ergebnissen](RESULTS-PATHFINDING-BASELINE.md).

Stand: 14.12.2026. Nur Quellcode, Offline-Pruefungen und Build ohne Installation;
kein Spieltest gestartet. Produktionsmods wurden fuer diese Vorbereitung nicht geaendert.

Die [17 Laufzeitfragen](../../_inspect/CrusaderDE-Native-Baseline/PATHFINDING_INGAME_TESTS.md)
bleiben der fachliche Auftrag. Der [maschinenlesbare Katalog](../PathfindingAcceptance/pathfinding-baseline-tests.json)
ordnet jeder Frage vorhandene Szenarien/Quellen, Methode und noch fehlende Evidenz zu.
`partial` bedeutet, dass nutzbare Vorbereitung vorhanden ist, die gesamte Frage aber
noch nicht durch den vorhandenen Testcode beantwortet werden kann. `conditional`
braucht zuerst einen echten Ausgangsfall. Kein Katalogstatus ist ein Spieltestergebnis.

## Neu vorbereitet

| Szenario | Zweck und Methode | Verbleibende Grenze |
|---|---|---|
| `SP-pathfinding-spearman-provenance.json` | Neue leere Editorkarte, freier ebener verbundener Korridor; Speertraeger von Create-Rueckkehr vor dem ersten Tick ueber Initialisierung, ersten Laufauftrag und 1600 Ticks verfolgen. Identitaet, echtes Alter, PCL, Hoehe, Retry, AI/Resume, HP, Auswahl/Tod, Auftrag und Tribe-GlobalId protokollieren. | Kontrollfall, keine autonome KI-Reproduktion. Ein vorgeschlagener Store ist kein bestaetigter Store. Exakter nativer Schreiber/Caller bleibt unbekannt; `NOT_REPRODUCED` ist kein Produktfehler. |
| `SP-pathfinding-baseline-building-orders.json` | Editor mit gepruefter feindlicher Mauerring-/Treppen-/Graben-/Leitergeometrie, festgelegten Besitzern/Teams und ruhiger KI-Auswahl. Vorhandene G14-Pruefer beobachten echte Auftraege, Ankunft, Gebaeudeschaden und Geschosse. | Belegt building36/ordinary9/ground5-Kontrollen; beobachtet noch nicht beide internen nativen Schleifen oder den voll bemannten Siege-P12-Fall. Vollstaendige Radius-/Footprint-Grenzmatrix fehlt. Deferred-Move-Sentinels sind ausdrueckliche Testinstrumentierung. |
| `SP-pathfinding-baseline-moving-target.json` | Kontroll- und Angriffsphase im festen Gefecht mit DoNothing, festen Startpositionen und aufgebauter feindlicher Leiter; regulaerer Tribe-Auftrag waehrend des Aufstiegs. Ziel bleibt fuer die volle 300-Tick-Fortsetzungsprobe erhalten. | Prueft gezielt Bewegung/Auftragsfortsetzung; HP-Reserve und Schutz nach erstem echten Kronentreffer sind Testeingriffe. Kein Nachweis normaler Kampfdauer oder echten HUD-Klicks. SP zuerst, danach passende reale MP-Abnahme. |

Der Editor ist fuer kleine Geometrien und deterministische Besitz-/Gelaendefaelle
bevorzugt. Ein Gefecht bleibt fuer regulaere feindliche Tribe-Angriffe und spaeter
autonome KI/Rekrutierung erforderlich. Der Editor allein ersetzt diesen Nachweis
nicht. [Details zur Zielschutz- und Fortsetzungsprobe](TESTING-BASELINE-MOVING-TARGET.md).

## Wiederverwendung und offene Instrumentierung

Zwei weitere Szenarien sind vorbereitet. `SP-pathfinding-baseline-ladder-defense.json`
prüft zuerst den ungestörten Angriff über dieselbe slotlose Leiter. Danach
beobachtet der Test gebundenes Klettern, Umstoßen und den Fall des Kletterers
pro Simulationstick und vor dessen Löschung. Die Auftragsannahme und die
Global-IDs gehören zum Nachweis. Das Szenario nutzt das vorhandene Gefecht mit
passivem Gegner für die reguläre Speerträger-Verteidigung.

`SP-pathfinding-baseline-candidate-snapshot.json` verfolgt einen lebenden
gegnerischen Testakteur durch Aufnahme und Entfernung aus der nativen Liste.
Der Test liest nur den gezählten Präfix und protokolliert Besitzer, Phase,
Anzahl, Slot und Global-ID. Beobachtete veraltete Mitgliedschaft erscheint
gesondert im Log. Der Zielauswähler und Wechsel von Besitzer, Team oder
Reittier bleiben offen. Der Katalog nennt auch die vorhandenen konkreten
Kampfgruppen-, Tor- und Assassin-Schritte.

Bestehende Leitern-/Routenketten-, Queue-/Patrouillen-, Oberflaechen-/Arbeiter-,
Persistenz- und Host/Client-Szenarien werden weiterverwendet; schon bestandene
Abnahmen werden dadurch nicht erneut als offen bezeichnet. Der Katalog nennt
die konkreten Dateien und zu pruefenden Aktionen.

Noch zusaetzlichen Code benoetigen insbesondere exakter Richtungsbyte-Writer
(PF-T01), genaue native Such-/Budgetzuordnung (PF-T03), verschachtelter
Assassin-Zweig und Floodzustand (PF-T04), Mehrfachkontakt-Ausgaben (PF-T05),
interne Befehl36-Schleifen/P12 (PF-T06), Kandidatenlisten- und Paarcache-Nutzung
(PF-T08/09), volle Radiusmatrix (PF-T10) und einzelne Verteidigungs-/Kampfgruppen-
Abnahmen (PF-T11/12). Erfolgreiche Bewegung oder Tick-Sampling ersetzen diese
Beobachtungen nicht. Dafuer wurden keine spekulativen konkurrierenden nativen
Hooks installiert. PF-T07 benoetigt eine normale Queue-/Slot-Reuse-Sequenz;
PF-T16 einen echten Legacy-Record/Creator, bevor ein sinnvoller Spieltest moeglich ist.

`PathfindingHazardTest` kann produktseitig gesperrte Optionen durch Test-Leases
untersuchen; dies bleibt isolierte Diagnose. Ein solcher Lauf ist kein Nachweis
einer regulaer freigegebenen Kombination. Standalone `SlotlessLadder` nicht mit
konkurrierenden nativen Pathfinding-Hooks laden.

## Offline-Pruefung

Vom Workspace aus, ohne Spiel-/Clientzugriff:

    dotnet run --project Testmods/InGameTestFramework/tests/BaselinePreparation -- "D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\Meine Mods\Testmods\PathfindingAcceptance"
    dotnet run --project Testmods/InGameTestFramework/tests/MovingTargetProof/Proof.Tests.csproj -c Release

Die erste Pruefung kompiliert den echten Runtime-Szenarioparser und gemeinsamen
JSON-Parser als eigenstaendiges CLI-Programm ohne Unity-/Spielreferenzen. Sie
prueft alle 17 Katalogeintraege, referenzierte Dateien, aktivierte Szenarien,
Peer-Rollen, erforderliche Aktionen, positive Timeouts und Erwartungsbereiche.
Sechs Negativfaelle pruefen unter anderem doppelte Schritt-IDs, falsche Peer-Rolle,
fehlende Aktion und ungueltige Warte-/Erwartungswerte. Sie validiert nicht die
Laufzeitverfuegbarkeit einer Capability oder einer Karte. Der echte Runner prueft
seine registrierten Handler weiterhin beim Start.

Zehn weitere Grenztests pruefen die tatsaechlich von der neuen Fortsetzungsprobe
verwendete Auswertung, insbesondere tote/ersetzte Ziele, fehlende Landung,
unterdrueckten Schaden und verkuerzte Beobachtung. Offline-Erfolg ist kein
Ingame-PASS.

Build ohne Installation mit dem vorhandenen Workspace-APIShared-Paket:

    powershell.exe -NoProfile -ExecutionPolicy Bypass -File Testmods/InGameTestFramework/build.ps1 -NoInstall -ApiSharedDir "D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\Meine Mods\APIShared\BepInEx\plugins\APIShared_Serp"

Momentaufnahme: Der erste Build gegen das installierte APIShared scheiterte an
bereits vorhandenen `HorseLinkSteps`-Referenzen auf dort fehlendes `StableHorseAccess`.
Der ausgewaehlte Workspace-SDK-Stand muss beim spaeteren Spieltest auch als
zusammengehoeriges Plugin-/Patcher-Paar bereitgestellt werden. Nicht nur das
Testmod-Paket in einen beliebigen aelteren SDK-Stand kopieren. SDKs hier weder
neu gebaut noch installiert.

## Ergebnis der Vorbereitung

Build mit dem vorhandenen Workspace-SDK erfolgreich; 374 kompilierte Spielmember
gegen die echte installierte Assembly als oeffentlich bestaetigt. JSON-/Lifecycle-
und begrenzte Quellenpruefungen bestanden. 17 Katalogeintraege und 14 Szenarien
mit dem echten Parser geprueft; sechs Negativkontrollen und zehn Fortsetzungs-
Grenztests bestanden. Die vorhandenen Mono.Cecil-Versions- und unbenutztes-Feld-
Compilerwarnungen bleiben bestehen. Kompakter [Pruefnachweis](baseline-preparation-check.json).
Diese Ergebnisse belegen keine erfolgreiche Ausfuehrung im Spiel.

## Erst beim spaeteren Ausfuehrungsauftrag

Vorher andere Chats abstimmen und aktuelle Anforderungen/Belege abgleichen.
Vorhandenen gesicherten Hintergrundrunner nutzen, passendes Paketlayout waehlen,
Einstellungen/Saves sichern, reale Missionsinitialisierung und Tickfortschritt
pruefen und danach Wiederherstellung verifizieren. Keine globalen Eingaben ohne
gesonderte Freigabe. Kein ungepruefter Steam-URL-Ersatz fuer den Hintergrundstart.
Fuer MP echte Host-/Clientidentitaet, Pakete, Settings und gemeinsamen Tickbezug
belegen. Eine ungeeignete Ausgangslage als Testfehler klassifizieren und zuerst
den Aufbau korrigieren; nicht wiederholen, bis zufaellig PASS erscheint.
