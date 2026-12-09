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
| Lokale Option aus, erneute Partie | Paarlauf 166. Mit ausgeschalteter Option auf dem Host startete die Partie, und der Host blieb bei einem Client-Ping ohne Marker und Horn. Danach spielten dieselben Prozesse auf `Cyclades.map` weiter. Beide PCs zeigten den neuen Ping in Sitzung 2. Die zweite Partie hatte eine andere Steam-Lobby-ID. |
| Zielauswahl mit mehreren Empfängern | `Modsettings.Tests.exe <Workspace> <BugfixesAndQoL.dll> <APIShared-Verzeichnis> --map-ping-routing-only` führt die echte Empfängerauflösung und Versandwarteschlange offline aus. Die erwarteten Vanilla-Auswahlflags sind Testeingaben. Geprüft sind „Alle“, „Team“, „Gegner“, Einzelauswahl, leere Auswahl, KI, getrennte Spieler und ein neuer Steam-Spieler im zuvor ausgewählten Slot. Der Test erreicht Steam nicht. |

## Kartenwechsel und Lobby-ID

- Vanilla ändert die Kartenauswahl in der verfügbaren Frontend-Lobby vor dem ersten Kartenstart (`FRONT_Multiplayer.cs`, Kartenauswahl und `StartGame`/`StartSave`). Beim Start verlassen **Host und Client** die Steam-Startlobby (`Platform_Multiplayer.cs`, `monitorHostGameStart`, Startpaket 4 und `LeaveLobby`). Die normalen Ausstiege gehen zurück ins Frontend.
- Die reguläre Koop-Fortsetzung, BugfixesAndQoLs Rückkehr nach Spielende und das Laden aus einer laufenden Partie verwenden eine neu angelegte Steam-Lobby. APIShared kann für einen speziellen Verbraucher eine erhaltene Lobby weiterverwenden, verlangt für die direkte Wiederholung aber dieselbe verifizierte Karte, dieselben Teilnehmer und dasselbe Setup (`MissionLifecycleService.MultiplayerRestart.cs`, `CheckArguments`). Der im Spiel verwendete CastlePlanner-Vorschauweg nutzt diese Beschränkung für dieselbe Karte.
- Daraus ergibt sich für den geprüften Spielstand kein regulärer **anderer** Kartenstart nach einer Partie unter derselben Steam-ID. Der unterstützte Zwei-Partien-Ablauf ist durch Lauf 166 belegt. Der Sitzungstest prüft zusätzlich, dass alte Ping-Pakete wegen der alten Sitzungskennung verworfen werden.

## Integrierter Einzelspieler- und Editorlauf

`Testmods/UiAcceptance/scenarios/SP-ping-input-and-minimap.json` startet ein lokales Gefecht auf `4spielerkarte.map` und danach eine neue, ungespeicherte Editorkarte. Das Testlayout benötigt BugfixesAndQoL, APIShared, den Script Extender und UiAcceptance. Der eigenständige PingTest bleibt aus dem Testlayout entfernt.

- `PingTest.TargetInput` öffnet den Zielmodus über den echten Minimap-Button. Für beide Mausbelegungen liefert der Testmod gedrückte, gehaltene und losgelassene Tasten an das laufende `EditorDirector.Update`. Geprüft werden beide Abbruchwege, zwei Pings mit gedrücktem Shift und ein abschließender Ping ohne Shift auf Spielfeld und Minimap sowie die ausbleibende Weitergabe sämtlicher Maustastenphasen an die Engine. Im Editor ist dabei der Höhenpinsel ausgewählt. Sein Werkzeugzustand und die Geländehöhe müssen unverändert bleiben. Die physischen Windows-Eingaben und die Verarbeitung der Escape-Taste durch das Betriebssystem benötigen bei Bedarf eine separate manuelle Abnahme.
- `PingTest.MinimapTransform` beobachtet einen einzelnen Marker bei zwei echten Radar-Zoomstufen, nach einer abgeschlossenen Kartenrotation, beim Übergang über die rechte Schnittkante und bei der Rückkehr ins Bild. Der Test prüft die Positionen der Noesis-Formen, den Clip des Minimap-Canvas, den Randhinweis und den unveränderten Animationsstart. Die Spielaufnahmen `ping-transform-centered`, `-rotated`, `-edge`, `-outside` und `-returned` liegen neben dem Log.

Der Abschlusslauf vom 9. Dezember 2026 bestand alle 19 Schritte. Das Spiel lief auf einem eigenen, nie aktivierten Win32-Desktop. Die Transaktion stellte Spielstände, Einstellungen, Plugins, Patcher und das bisherige Spiellog wieder her und verifizierte ihre Integrität. Der Client war an diesem Lauf unbeteiligt.

## Kleinster Live-Test für die gleichzeitige Empfängerauswahl

Ein privates Skirmish auf einer bekannten Karte mit mindestens drei menschlichen Plätzen reicht. Host H und Spieler A sind in Team 1, Spieler B ist in Team 2. Auf allen drei PCs läuft dieselbe BugfixesAndQoL-Fassung mit dem passenden APIShared-Paket und aktivierten Karten-Pings. Alle stehen auf derselben Karte und haben die Chat-Stummschaltung für diesen Test ausgeschaltet. Gegenüber dem bestehenden Zweieraufbau fehlt genau ein weiterer gleichzeitig verbundener menschlicher Steam-Teilnehmer. Der vorhandene Paar-Runner steuert zwei PCs. Der dritte Spieler kann für diesen Test regulär beitreten und seine Ansicht protokollieren.

H wählt jeweils die Chat-Ziele, schließt den Chat und setzt über den Minimap-Button einen Ping auf eine eindeutige, vorher bekannte Kachel. Jede Person hält für dieselbe Kachel und dasselbe Zeitfenster fest, ob ein Marker erschien und das Horn ertönte. H sieht seinen eigenen Marker bei jedem Schritt.

| Einstellung bei H | A | B |
| --- | --- | --- |
| Alle | Marker | Marker |
| Team | Marker | keiner |
| Gegner | keiner | Marker |
| Einzelauswahl B mit sichtbaren Häkchen | keiner | Marker |
| Einzelauswahl A mit sichtbaren Häkchen | Marker | keiner |

Mit zwei PCs lassen sich Team- und Gegnerauswahl in getrennten Konfigurationen weiter prüfen. Bei zwei Verbündeten muss „Team“ den Peer erreichen und „Gegner“ ihn ausschließen. Bei zwei Gegnern erreicht „Gegner“ den Peer; Vanilla bietet „Team“ ohne Verbündeten nicht an. Nur der Dreiertest belegt gleichzeitig Zustellung an einen ausgewählten und Ausbleiben bei einem anderen verbundenen Empfänger.
