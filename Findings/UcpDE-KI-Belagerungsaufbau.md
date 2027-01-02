# KI-Belagerung · Zeltplätze und Ersatzingenieure

[Übersicht](UcpDE-Integration.md) · [Vergleich K53](CrusaderDE-devCara-Vergleich.md#k53) · [Vergleich K54](CrusaderDE-devCara-Vergleich.md#k54)

## Entscheidung

Drei voneinander unterscheidbare Optionen in BugfixesAndQoL. Alle sind Host-Einstellungen und standardmäßig aus. Zusätzliche Ausbildung setzt das Nachschicken voraus. Bei einem ersten Vergleich würde ich die Platzierung und das Nachschicken zusammen einschalten und die Goldausgaben für zusätzliche Ausbildung separat bewerten.

| Einstellung | Verhalten |
|---|---|
| `AiTentSites` | Alternative Plätze beim KI-Belagerungsaufbau und Freigabe verwaister Platzreservierungen |
| `AiTentCrew` | Fehlende Ingenieure aus dem freien eigenen Bestand schicken |
| `AiTentRecruit` | Falls Personal fehlt, einen Bauern über die Ingenieursgilde ausbilden |

## K53 · Standort

[Implementierung](../BugfixesAndQoL/src/SiegeCrew/AiTentSites.cs). CrynCaras Zeltversuch wiederholt den Auftrag später und baut bei Erfolg selbst. Wir lassen die ursprüngliche Routine über Bau, Kosten, Gruppenzuordnung und Befehl entscheiden. Der Vorteil ist, dass keine ausstehende Bauanforderung beim Laden oder nach dem Tod des Gruppenführers rekonstruiert werden muss. Die Alternativen gelten für den aktuellen Aufruf. Ein Hindernis, das erst viele Takte später verschwindet, erfordert einen neuen Auftrag der KI.

- Die reguläre Offensive wählt pro Gerät eine Gruppe. Der Eingang bei `0x1134D0` bleibt für andere Aufträge, insbesondere den abweichenden Befehl 21, unverändert. Im Zweig mit Zeltbefehl 15 und Distanzwert 60 prüft die Erweiterung Eigentümer, Anführer und Gerätetyp.
- Die native Suche `0xEA760` prüft zuerst bis Tiefe 100 und bei Misserfolg bis 200. Der Wert 60 bezeichnet die Geländemetrik der Zielburg. Er ist keine Schussweite. Bei Katapult, Tribok und Feuerballiste lautet die Reihenfolge 60, 66, 54, 72. Bei Ramme, Turm und Schild gilt 60, 54, 66, 48. Der Ansatz bevorzugt bei Fernwaffen einen größeren Abstand, sobald die ursprüngliche Entfernung scheitert.
- Jede Vorauswahl verwendet die normale Suche einschließlich aktiver Fixes-Regeln. Zusätzlich müssen die neun Felder des Platzes frei sein, zur Wegkomponente des Anführers gehören und mindestens einen freien Ausgang haben. Feindliche Einheiten innerhalb von acht Feldern sperren den Ort. Pro Entfernung wird ein Kandidat bewertet. Die lokale Prüfung sagt weder einen vollständigen Weg des fertigen Geräts noch Schutz vor Fernbeschuss voraus.
- Der separate Weg über `0x1137C0` nutzt eine Liste mit Platznummern. Auch `0x113930` verwendet die Suche `0xEB690`. Diese gemeinsame Suche bleibt unverändert. Alle 100 Takte werden aufgegebene Reservierungen auf einer freien Fläche ohne Spieler-Einheiten im Umkreis geprüft. Bei noch passender Gruppe mit Mitgliedern bleibt der Platz gesperrt. Die Freigabe entfernt nur die Reservierungswerte, keine Einheiten oder Gebäude.

## K54 · Personal

[Implementierung](../BugfixesAndQoL/src/SiegeCrew/AiTents.cs). Der Abgleich erfolgt alle 50 Simulationstakte. Wie bei UcpDE zählen pro Zelt die angekommenen und anmarschierenden Ingenieure. Für bestehende Besatzungen bleiben die bisherigen Regeln des Modpacks zuständig.

| Gerät | Soll gemäß `0xBCE20` |
|---|---:|
| Tragbarer Schild | 1 |
| Katapult, Feuerballiste | 2 |
| Tribok | 3 |
| Belagerungsturm, Rammbock | 4 |

1. Von der Sollzahl den tatsächlichen Zeltbestand und die lebenden eigenen Ingenieure mit Zustand 8, Zielnummer und globaler Zielkennung abziehen. Ein neu belegter Gebäudeslot erbt dadurch keinen alten Anmarsch.
2. Unter freien, nicht gruppierten Ingenieuren im Umkreis von 200 Feldern den nächstgelegenen mit begehbarem Zugang wählen. Bei Gleichstand entscheidet die kleinere Einheiten-ID. Bestehende Gerätebindungen werden über Nummer und globale Kennung geprüft.
3. Den Bewegungsauftrag über den Script Extender auslösen. Erst nach Erfolg die Zeltzuordnung eintragen. Der native Ingenieurablauf `0x14AED0` überprüft beim Eintreffen die Identität und den verbleibenden Bedarf. Der Auftrag geht an den einzelnen Ingenieur. Der bereits bestehende Gruppenbefehl wird nicht erneut ausgegeben.
4. Bei Restbedarf greift optional die bezahlte Ausbildung. Eine eigene aktive Ingenieursgilde, mindestens zwei wartende Bauern, mindestens 500 Gold vor dem Kauf und ein erreichbarer Zugang sind Voraussetzungen. Die native Rekrutierung `0x1819D0` entscheidet über Preis und Zulassung. Pro Spieler und Prüftermin höchstens ein Versuch. Laufende Umwandlungen mit Ingenieur als Zieltyp sperren eine weitere Bestellung. Die 500 Gold sind eine Startschwelle, keine garantierte Restreserve.

**Abstimmung mit APIShared.** Der parallel entwickelte Dienst übernimmt gültige Gruppenaufträge nach der Ausbildung. Er rekrutiert selbst keine Ersatzleute und sendet den speziellen Befehl 15 nicht erneut. Wir ändern keine Gruppengrößen oder Rollenspeicher. Wenn die KI einen neuen Ingenieur anderweitig bindet, wird er nicht aus seiner Gruppe herausgelöst.

## Spieltests am 29.12.2026

[Prüfroutine](../Testmods/MultiplayerAcceptance/src/PairedTentSupplySteps.cs) · [Einzelspieler](../Testmods/MultiplayerAcceptance/scenarios/SP-tent-supply.json) · [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-tent-supply-host.json) · [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-tent-supply-client.json)

| Lauf | Ergebnis | Spielzustand |
|---|---|---|
| SP `45d968da710b4412a03135abd71a9978` | 20/20 | KI 2, Gruppe 3, Zelt 45/1142 |
| Steam privat `paired-0d947b0e2672` | Host 31/31, Client 22/22 | KI 3, Gruppe 5, Zelt 53/1166 auf beiden Rechnern |

Auf beiden PCs wurden alle drei Optionen bestätigt. Die sieben Ereignisse und alle 52 gemeinsamen Beobachtungen von Takt 25 bis 1.300 waren nach Entfernung der lokalen Logzeit identisch. Sechs weitere Clientbeobachtungen nach dem Ende der Hostmessung sind im Vergleich ausgenommen. Keine Desync-Meldungen in der Auswertung. Prüfbilder beider PCs und des erfolgreichen Einzelspielerlaufs gesichtet. Die Testwarteschlange bestätigte die Wiederherstellung der Plugin- und Patcherbestände.

### Beobachtungen und Testgrenzen

- Die Testwelt auf `4spielerkarte.map` erzeugt eine freie Fläche bei (482,363) und drei Ingenieure. Für die Reservierung setzt der Test vorübergehend einen Listeneintrag auf die aktive Gruppe, danach auf eine abweichende globale Kennung. Im ersten Fall blieb der Platz reserviert, im zweiten wurde er freigegeben.
- Für den Bau in Takt 624 bietet die Entfernungsprüfung genau eine passende Kachel mit Wert 66 an. Nach dem Aufruf wird die ursprüngliche Entfernungstabelle unmittelbar wiederhergestellt. Das Spiel baute das Katapultzelt bei Kachel 136253 und beauftragte den Gruppenführer. Der Test stößt die native Entscheidung selbst an. Er misst die Ausweichwahl und den echten Bau, keine spontane Wahl des Angriffszeitpunkts.
- In Takt 625 war der Anführer unterwegs. Von zwei bereitgestellten freien Ingenieuren erhielt nur der nähere den Auftrag. Der Test tötete ihn in Takt 626. Bei Takt 675 sprang die Reserve ein. Bei Takt 979 waren jeweils zwei Ingenieure im Zelt. Im MP waren dies Anführer 69 und Ersatz 71 nach Verlust von 70.
- Die Ausbildung wurde separat am selben Zelt geprüft. Dafür reduzierte der Test die Besetzungszahl vorübergehend um eins und stellte die Gilde und drei freie Bauern in der Spielertabelle ein. Bei 499 Gold blieb die Kasse unverändert. Bei 1.000 Gold buchte die Spielroutine 30 Gold für genau einen Ingenieur ab. Die sofortige Wiederholung buchte nichts weiter ab. Der Auftrag betraf im MP Bauer 74, im SP Bauer 70. Die Testwerte wurden vor dem nächsten Spieltakt zurückgesetzt. Ausbildung bis zum Abschluss und anschließende Ankunft dieses Rekruten wurden hier nicht gemessen.
- Keine Langzeittests, kein erzwungener Resync und kein Laden während eines laufenden Zeltaufbaus. Das kontrollierte Szenario verwendet das Katapult. Die anderen fünf Typen sind hinsichtlich des Sollbedarfs im kompilierten Code geprüft. Terrain, gegnerischer Beschuss, ein autonomer KI-Feldzug, die spätere Geräteübernahme und paralleler Betrieb mit UcpDE selbst brauchen bei Bedarf eigene Abnahmen.

### Vorläufe

Ein erster Start scheiterte vor dem Laden an der Sichtbarkeit der Steam-Sitzung. Im folgenden Lauf erkannte die Initialisierung den vorhandenen Extender-Eingriff beim Bewegungsbefehl. Die endgültige Fassung verwendet dessen veröffentlichte Funktion mit Rückgabewert. Ein wartender Auftrag wurde vor Start zurückgezogen, um die globale Zielkennung auf das durch Befehl 15 verwendete Feld umzustellen. Ein weiterer Vorlauf deckte die falsche Indexierung einer lebenden Gruppe auf. Der aktuelle Code verwendet `TryGetTribeById`. Der Kontrollfall für die noch belegte Reservierung ist dauerhaft enthalten.

## Reproduktion und Stand

- Ausgangsstand `47c7eea417018e3665d8db5cfb150c504a720a18`. Mod `fd249d67e82228b623a50806fbd2a7e5fb45fe05`. Tests `dbcede692bdce7b19f2d437a22674c68ab6ad626`. Vergleichsquelle CrusaderDE-devCara `64cfe60b6893b1e10feb6304f1e0ff8ec9c73c1b`.
- Script Extender 2.15.2, Fixes 1.31.1. APIShared 0.127.5, lokale Entwicklung auf Basis von `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7` einschließlich paralleler Änderungen. SHA-256 der verwendeten APIShared.dll `8795EF00853D0CB48E88FB669ECC9A5EA3683ED75177032F7DE61E6A2E3E41E2`. BugfixesAndQoL 1.0.279 Debug `4913837EBDBCFC669C4060F3731E65E542B6DDC619189169150334C6E5222B4C`. [Native Befunde und Spielhash](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_SIEGE_START.md#siege-tent-dispatch-and-arrival).
- Die Modprüfung über Test-SharedBoundaries, 3.784 Prüfungen am gebauten Mod, die HostClientPresetTests und die Validierung der MultiplayerAcceptance-Suite bestanden. Für die Presettests wurde die aktuelle `APIShared/src/Internal/RuntimeIO.cs` über einen temporären MSBuild-Import mitkompiliert. Der Modbuild meldete die bekannte Referenzwarnung MSB3277. Der Linter für die native Wissensbasis meldete im isolierten Git-Export vor und nach den beiden Ergänzungen dieselben 15 Befunde zu fehlenden Zuordnungen und Referenzen. Keine neuen Meldungen.
- Vor der Wiederholung `Tests.ps1 doctor -Json` ausführen. In einem separaten Pluginverzeichnis `000shcdese`, `fixes` und `BugfixesAndQoL_Serp` bereitstellen. Für `SP-tent-supply` und `MP-tent-supply-host` jeweils `Tests.ps1 build -Test <Name> -ApiRoot <APIShared/BepInEx>` und `Tests.ps1 run -Test <Name> -PluginLayout <Verzeichnis> -ApiRoot <APIShared/BepInEx> -Timeout 620 -Json` verwenden. Bei Warteposition die Reservierung über `Tests.ps1 wait -Job <ID> -Seconds 45` betreuen. Für die MP-Auswertung die Zeilen mit `TENT_` und `OBSERVE run=` aus den beiden Player-Protokollkopien pro Takt vergleichen.
