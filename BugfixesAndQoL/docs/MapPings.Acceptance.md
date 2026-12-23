# Abnahme der Karten-Pings

Stand 9. Dezember 2026. Getesteter Produktivstand `1a86f2873`, Paket-DLL SHA-256 `F69C8B7C286F6E5911220FBC4C0454FC906C974C1D4240C88EACBDFFD5BBD1E1`. Die folgenden Laufnummern beziehen sich auf die lokal aufbewahrten Testnachweise unter `.work/`.

## Vorhandene Nachweise

| Anforderung | Nachweis |
| --- | --- |
| Einzelspieler und Editor, Minimap- und lokaler Einstieg | `.work/a/ping-game/001/e7642c14228b/LogOutput.log`. Noesis klickte den tatsächlichen Minimap-, Verbündeten- bzw. lokalen Editorbutton. Die Zielposition ging über die Produktionsmethode für die tatsächliche Kartenprojektion ein. |
| Weltmarker, Minimap-Wellen, HUD-Skalierung und Dauer | Derselbe Lauf bestätigt beide Pulsdarstellungen, die HUD-Stufen 100 % und 40 % im selben 3840×2160-Viewport und 10,006 s Lebensdauer bei nativer Pause. Der Wechsel vom Einzelspieler zum Editor räumte den noch aktiven Ping auf. |
| Beide Maussteuerungen und Shift-Serie | Der integrierte Lauf `.work/a/ping-live/001/0798ce41d287/LogOutput.log` bestätigt beide Steuerungen in Gefecht und Editor. Die internen Zielklicks setzen Pings auf Spielfeld und Minimap. Maustastenabbruch und Escape brechen ab. Zwei Pings mit Shift folgen aufeinander. Der dritte Ping ohne Shift beendet den Zielmodus. Es gelangt kein Mauszustand an die Engine. Der Höhenpinsel und die Geländehöhe bleiben unverändert. |
| Gezoomte Minimap und Randhinweis | Derselbe Lauf bestätigt für Kachel `(400,400)` den Wechsel von 188 auf 124 Texel und von West nach Süd. Fünf gesichtete Spielaufnahmen zeigen den Marker in beiden Ansichten, die abgeschnittenen Wellen am rechten Rand, den Richtungsindikator bei außerhalb liegendem Zentrum und den zurückgekehrten Marker. Die Messwerte bestätigen das weiche Überblenden am Rand und dieselbe Animationsphase ohne Neustart. |
| Host/Client, „Alle“ und Ausschluss | Paarlauf 164. Beide Richtungen, Kachel, Spielfarbe und beide Pulsdarstellungen. Der erste Minimap-Ping erreichte den anderen Spieler, bevor der Sender den Chat geöffnet hatte. Der spätere Minimap-Ping blieb beim im Chat abgewählten Empfänger aus. |
| Ton und Einzelstummschaltung | Paarlauf 165. Das Horn wurde im Unity-Audiosignal in beide Richtungen identifiziert. Nach der Einzelstummschaltung fehlten Marker und Horn beim Empfänger. Nach dem Aufheben kamen beide wieder an. |
| „Team“ und „Gegner“ mit zwei Steam-Spielern | Paarlauf 180 bestätigt „Team“ mit Zustellung und „Gegner“ mit Ausschluss bei zwei Verbündeten. Paarlauf 181 bestätigt „Gegner“ mit Zustellung bei zwei Gegnern. Beide Peers meldeten die erwarteten Teams aus der laufenden Partie. |
| Lokale Option aus, erneute Partie | Paarlauf 166. Mit ausgeschalteter Option auf dem Host startete die Partie, und der Host blieb bei einem Client-Ping ohne Marker und Horn. Danach spielten dieselben Prozesse auf `Cyclades.map` weiter. Beide PCs zeigten den neuen Ping in Sitzung 2. Die zweite Partie hatte eine andere Steam-Lobby-ID. |
| Zielauswahl mit mehreren Empfängern | `Modsettings.Tests.exe <Workspace> <BugfixesAndQoL.dll> <APIShared-Verzeichnis> --map-ping-routing-only` führt die echte Empfängerauflösung und Versandwarteschlange offline aus. Die erwarteten Vanilla-Auswahlflags sind Testeingaben. Geprüft sind „Alle“, „Team“, „Gegner“, Einzelauswahl, leere Auswahl, KI, getrennte Spieler und ein neuer Steam-Spieler im zuvor ausgewählten Slot. Der Test erreicht Steam nicht. |

## Kartenwechsel und Lobby-ID

- Vanilla ändert die Kartenauswahl in der verfügbaren Frontend-Lobby vor dem ersten Kartenstart (`FRONT_Multiplayer.cs`, Kartenauswahl und `StartGame`/`StartSave`). Beim Start verlassen **Host und Client** die Steam-Startlobby (`Platform_Multiplayer.cs`, `monitorHostGameStart`, Startpaket 4 und `LeaveLobby`). Die normalen Ausstiege gehen zurück ins Frontend.
- Die reguläre Koop-Fortsetzung, BugfixesAndQoLs Rückkehr nach Spielende und das Laden aus einer laufenden Partie verwenden eine neu angelegte Steam-Lobby. APIShared kann für einen speziellen Verbraucher eine erhaltene Lobby weiterverwenden, verlangt für die direkte Wiederholung aber dieselbe verifizierte Karte, dieselben Teilnehmer und dasselbe Setup (`MissionLifecycleService.MultiplayerRestart.cs`, `CheckArguments`). Der im Spiel verwendete CastlePlanner-Vorschauweg nutzt diese Beschränkung für dieselbe Karte.
- Daraus ergibt sich für den geprüften Spielstand kein regulärer **anderer** Kartenstart nach einer Partie unter derselben Steam-ID. Der unterstützte Zwei-Partien-Ablauf ist durch Lauf 166 belegt. Der Sitzungstest prüft zusätzlich, dass alte Ping-Pakete wegen der alten Sitzungskennung verworfen werden.

## Integrierter Einzelspieler- und Editorlauf

`Testmods/PingAcceptance/scenarios/SP-ping-input-and-minimap.json` startet ein lokales Gefecht auf `4spielerkarte.map` und danach eine neue, ungespeicherte Editorkarte. Das Testlayout benötigt BugfixesAndQoL, APIShared, den Script Extender und UiAcceptance. Der eigenständige PingTest bleibt aus dem Testlayout entfernt.

- `PingTest.TargetInput` öffnet den Zielmodus über den echten Minimap-Button. Für beide Mausbelegungen liefert der Testmod gedrückte, gehaltene und losgelassene Tasten an das laufende `EditorDirector.Update`. Geprüft werden beide Abbruchwege, zwei Pings mit gedrücktem Shift und ein abschließender Ping ohne Shift auf Spielfeld und Minimap sowie die ausbleibende Weitergabe sämtlicher Maustastenphasen an die Engine. Im Editor ist dabei der Höhenpinsel ausgewählt. Sein Werkzeugzustand und die Geländehöhe müssen unverändert bleiben. Die physischen Windows-Eingaben und die Verarbeitung der Escape-Taste durch das Betriebssystem benötigen bei Bedarf eine separate manuelle Abnahme.
- `PingTest.MinimapTransform` beobachtet einen einzelnen Marker bei zwei echten Radar-Zoomstufen, nach einer abgeschlossenen Kartenrotation, beim Übergang über die rechte Schnittkante und bei der Rückkehr ins Bild. Der Test prüft die Positionen der Noesis-Formen, den Clip des Minimap-Canvas, den Randhinweis und den unveränderten Animationsstart. Die Spielaufnahmen `ping-transform-centered`, `-rotated`, `-edge`, `-outside` und `-returned` liegen neben dem Log.

Der Abschlusslauf vom 9. Dezember 2026 bestand alle 19 Schritte. Das Spiel lief auf einem eigenen, nie aktivierten Win32-Desktop. Die Transaktion stellte Spielstände, Einstellungen, Plugins, Patcher und das bisherige Spiellog wieder her und verifizierte ihre Integrität. Der Client war an diesem Lauf unbeteiligt.

## Empfängerauswahl mit zwei Steam-Spielern

Paarlauf 164 belegt Pings an „Alle“ und den Ausschluss des einzigen anderen Spielers über dessen Chat-Häkchen. Paarlauf 165 belegt die Einzelstummschaltung. Die Läufe 180 und 181 prüfen „Team“ und „Gegner“ mit denselben zwei Steam-Spielern in zwei privaten Gefechten.

Beide PCs verwenden dasselbe BugfixesAndQoL- und APIShared-Paket. Die Karten-Pings sind aktiviert, Host und Client haben einander im Chat hörbar geschaltet. Der Host wählt das Chat-Ziel und pingt über den Minimap-Button eine pro Fall eindeutige Kachel. Der Host sieht seinen eigenen Ping in jedem Fall. Der Client protokolliert je Kachel und Zeitfenster, ob der Ping angekommen ist.

| Teamaufstellung | Chat-Auswahl des Hosts | Beobachtung auf dem Client | Kachel |
| --- | --- | --- | --- |
| Host und Client in Team 1 | Team | Weltmarker und Minimap-Wellen sichtbar | `515,385` |
| Host und Client in Team 1 | Gegner | Kein Ping im Beobachtungszeitraum. Der Host sieht seinen eigenen Marker. | `515,393` |
| Host in Team 1, Client in Team 2 | Gegner | Weltmarker und Minimap-Wellen sichtbar | `524,385` |

Der Offline-Test deckt die Empfängerauswahl mit mehreren gleichzeitig verbundenen Teilnehmern bis zur echten Versandwarteschlange ab. Die gleichzeitige Zustellung an einen ausgewählten und der Ausschluss eines anderen verbundenen Steam-Empfängers bleiben mit zwei Personen im Live-Test unbeobachtbar.

Der Nachlauf verwendet `Testmods/InGameTestFramework/tools/Run-Paired.ps1`. Die beiden Szenariopaare liegen unter `Testmods/PingAcceptance/scenarios`.

- `MP-ping-allies-{host,client}.json` führt „Team“ mit Zustellung und „Gegner“ mit Ausschluss aus. Ein Vanilla-KI-Gegner ermöglicht das Gefecht mit beiden Menschen im selben Team. Der Client setzt die Logmarke vor dem Ausschluss-Ping, damit auch ein kurzzeitig angezeigter Marker erkannt wird.
- `MP-ping-opponents-{host,client}.json` prüft „Gegner“ mit Zustellung. Beide Rechner bestätigen die tatsächlichen Teams und eine offene Chat-Verbindung vor dem Senden.

Am 9. Dezember 2026 bestanden Host und Client alle **81 Schritte** ohne Desync. Die Berichte und Spielaufnahmen liegen unter `.work/a/paired/180` und `.work/a/paired/181`. Der Test verwendet dieselbe Produktions-DLL aus `1a86f2873`. Der Drei-Spieler-Live-Nachweis bleibt mit den verfügbaren Teilnehmern offen.

Nach beiden Gefechten waren die Spiele geschlossen. Der Runner stellte die ursprünglichen Plugins und Patcher auf beiden PCs wieder her und verglich die vollständigen Dateihashes. Der zusätzliche Vergleich mit den Vorabkopien bestätigte die beiden Spieleinstellungen und alle 125 Spielstände einschließlich der drei Autosaves. Die Nachweise liegen unter `.work/a/ping-team/001`.
