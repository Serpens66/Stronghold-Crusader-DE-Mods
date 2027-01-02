# K24 · Zivile Gebäude der KI reparieren

Zurück zur [Integration](UcpDE-Integration.md) und zum [Vergleich mit UcpDE](CrusaderDE-devCara-Vergleich.md#k24).

## Entscheidung

Der Host kann in ExtraFeatures unter Gebäude **KI repariert zivile Gebäude** einschalten. Die Option ist standardmäßig aus und setzt **Weitere Gebäude reparieren** sowie den aktiven Mod voraus. Damit rechnet die KI über dieselbe Reparaturfunktion wie ein Spieler ab. BugfixesAndQoL, KI-Handel und UcpDE müssen dafür nicht installiert sein. Einen parallelen Betrieb mit einer zweiten automatischen Reparatur sollte man vermeiden.

Aus CrynCaras Ansatz übernehmen wir die Gewichtung nach Schaden, das Weitersuchen bei teuren oder unsicheren Zielen und die Zeitbegrenzung. Der [eigene Ablauf](../ExtraFeatures/src/AiCivilRepair.cs) kauft nichts. So konkurriert er nicht mit dem KI-Einkauf um Nachbestellungen. Fehlt Material, entscheidet die KI beim nächsten Termin anhand des dann vorhandenen Bestands neu. Ein späterer Zukauf braucht einen einzelnen, erneut geprüften Auftrag mit Preisgrenze für Kauf und Reparatur zusammen.

## Auswahl

1. Jeder Spielerplatz hat einen Termin pro 2.400 Kartentakte (60 Spielsekunden). Platz 1 beginnt bei 300, Platz 2 bei 600 und Platz 8 bei 2.400. Dazwischen entfällt die Gebäudesuche. Der gespeicherte Kartentakt bestimmt die nächste Gelegenheit. Es gibt keinen nachzuholenden Auftrag. Im Multiplayer müssen beide Seiten der Simulationsfunktion zustimmen.
2. Nur KI-Spieler mit lebendem Lord und mehr als 2.000 Gold kommen infrage. Die Positivliste umfasst Wohnhäuser, Rohstoffgewinnung und Ochsenjoche, Landwirtschaft, Produktionswerkstätten einschließlich Waffenproduktion, Nahrung, Markt, Gastwirtschaft, Heiler, Wasserversorgung und Kirchen. Militärbauten, Mauern, Tore, Türme, Bergfried, Außenposten, Lagerplatz und reine Dekoration bleiben außen vor. Die Fristen für den Wiederaufbau der Verteidigung gelten separat.
3. Das Gebäude muss leben, darf nicht brennen und muss mindestens 20 % seiner maximalen Trefferpunkte verloren haben. Die KI bevorzugt den größten **prozentualen** Schaden. Bei Gleichstand gewinnt die kleinere Gebäudenummer. Verglichen wird mit ganzzahligen Kreuzprodukten.
4. Eine lebende gegnerische Einheit in weniger als 15 Feldern Abstand sperrt das Ziel. Der Entwurf misst die kürzeste Luftlinie zum quadratischen Belegungsraster. UcpDE nutzt den größeren der beiden Achsabstände zum umschließenden Rechteck. Diagonal bei 12 und 12 Feldern würde UcpDE also noch sperren, dieser Entwurf erlaubt die Reparatur. Unregelmäßige Gebäude können vom Raster abweichen.
5. Die KI prüft Holz, Stein, Eisen, Pech und Gold gegen die aktuellen Baukosten. Pro positiver Kostenart gilt der abgerundete Schadensanteil mit mindestens einer Einheit. Nach Zahlung müssen mindestens 2.000 Gold bleiben. Auch ein stärker beschädigtes, unbezahlbares Gebäude blockiert kein günstigeres Ziel.
6. Vor der Ausführung prüft die KI Slot, globale ID, Besitzer und Zustand erneut. Pro Termin gibt es höchstens einen Aufruf. Ein Veto eines anderen Mods führt zu keinem zweiten Versuch im selben Takt.

## Technische Grundlage

Die geprüfte CrusaderDE.dll hat SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Die native Baseline `BUILDING_REPAIR.md` dokumentiert Kosten (0xB6F70), HUD (0xD51A0), Spielerauftrag (0xD4EE0), Ausführung (0xD5030) und Schadenstabelle (0x2E6710). Der Simulationstakt benötigt weder die lokale Gebäudeauswahl noch ein zusätzliches Netzwerkpaket. `GameBuildingManagerAPI.Repair` löst die Reparaturereignisse des Extenders aus. Vanilla bezahlt Holz und Stein. Der aktive APIShared-Dienst prüft Zusatzkosten vorab und belastet Eisen, Pech und Gold nach verifizierter vollständiger Heilung. Der Entwurf schreibt weder Lebenspunkte noch Inventar direkt.

## Nachweise

### Multiplayer am 29.12.2026

Privater Steam-Lauf `paired-5494a2a94785` mit Host und Client auf `4spielerkarte.map`. [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-civil-host.json) und [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-civil-client.json) prüften die übernommenen Einstellungen. Das [Testszenario](../Testmods/MultiplayerAcceptance/src/PairedCivilSteps.cs) erzeugte die Gebäude bei Takt 895 und setzte vor der regulären Entscheidung bei Takt 900 kontrolliert Schaden, Feuer und Preise. Im ersten Versuch scheiterte die Zustandsprüfung direkt nach dem Platzieren. Der korrigierte Aufbau lässt fünf Takte für die Initialisierung.

| Gebäude | Befund bei KI 3 |
|---|---|
| Bäckerei 65, feindlicher Armbrustschütze in der Nähe | Trotz kleinerer Nummer blieb sie beschädigt. |
| Turm 66 und brennende Mühle 67 | Beide blieben bei einem Fünftel ihrer Trefferpunkte. |
| Haus 68 mit 75 % Schaden und 100 Gold Baupreis | Die fälligen 75 Gold hätten die Reserve unterschritten. Das Haus blieb beschädigt. |
| Bäckerei 69 | 150 → 300 von 300 Trefferpunkten, Holz 37 → 32, Gold 2.005 → 2.000. |
| Bäckerei 70 mit gleichem Schaden | Blieb bei 150 von 300 Trefferpunkten. |

Für die Bäckereien setzte der Test den Goldanteil des Baupreises vorübergehend auf 10. Die vorherigen Preise wurden nach dem Aufruf wiederhergestellt. Auf beiden Rechnern stimmten alle drei Reparaturmeldungen und alle 44 gemeinsamen Beobachtungen von Takt 25 bis 1.100 überein. Host 29/29, Client 21/21 Schritte bestanden. Beide Prüfbilder wurden gesichtet. Das belegt einen kontrollierten Reparaturtermin, keinen Langzeittest oder erzwungenen Resync.

### Einzelspieler und Spielstand

Im [SP-Szenario](../Testmods/RuntimeAiAcceptance/scenarios/SP-civil.json) prüft der [Testcode](../Testmods/RuntimeAiAcceptance/src/CivilRepairSteps.cs) zuerst, dass die Option nach dem Zurücksetzen aus ist. Erst danach aktiviert er sie. Der erste Lauf bestätigte das Laden und die Reparatur bei Takt 216.600. Der erweiterte Lauf `d1aaebe4a819455facbbd71d46157d13` bestand alle sieben Schritte.

- Bei Takt 214.620 wurde ein bestehendes Gebäude von KI 2 auf 25 Trefferpunkte gesetzt (Slot 21, globale ID 760598).
- Bei 216.600 reichte das Eisen für die vorübergehend erhöhten Kosten nicht. Das Gebäude blieb beschädigt. Holz blieb bei 61, Gold bei 4.000. Ein Vorlauf ohne Isolation hatte eine Bestandsänderung gezeigt. Der Spielstand enthält weitere beschädigte Gebäude, unter anderem Steinbruch 416 mit 110/300 Trefferpunkten. Deshalb blendet der Test andere Schäden für genau diese Entscheidung aus und stellt sie noch im selben Takt wieder her.
- Gespeichert bei 218.900, nach dem Laden bei 218.906 geprüft. Dasselbe Gebäude hatte unmittelbar vor der Entscheidung bei 219.000 weiterhin 25 Trefferpunkte und unmittelbar danach volle Gesundheit. Der Test stellt für diesen Termin ausreichend Gold und Holz bereit. Er misst die Reparaturentscheidung, nicht die natürliche Entwicklung der Vorräte.

## Reproduktion und Stand

- Ausgangsstand `fb3780fbec2b07f0b1add5fc9e6eddb96fdb8587`, Implementierung `8802cf70630e73f54406f3ca96c887a14e074472`, Testquellen `bdff8264cf099993eb1df84a5a347f9a317fb050`.
- APIShared 0.127.5 aus `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`, Script Extender 2.15.2, Fixes 1.31.1. SHA-256 der getesteten ExtraFeatures.dll `3003176B16483C0CA33497C6680CCE3D7F0E8E792CC1DCDB5203503498CB9E61`.
- Debug-Build von ExtraFeatures, gemeinsame Quellprüfung, `verify-repair.ps1` und `Test-CompiledContracts.ps1` unter Windows PowerShell bestanden. Die Einstellungsprüfung umfasst 17.978 Prüfungen inkl. aller 21 Sprachdateien. Ein erster Durchlauf deckte die fehlende Zuordnung im Suchkatalog auf. Sie ist im getesteten Stand korrigiert.
- Zum Wiederholen in einem eigenen Pluginverzeichnis `000shcdese`, `fixes` und `ExtraFeatures_Serp` ablegen. Mit `Tests.ps1 doctor -Json` die Umgebung prüfen. Jeweils `Tests.ps1 build -Test <Name> -ApiRoot <APIShared/BepInEx>` und danach `Tests.ps1 run -Test <Name> -PluginLayout <Verzeichnis> -ApiRoot <APIShared/BepInEx> -Timeout 620 -Json` verwenden. Die Testnamen sind `MP-civil-host` und `SP-civil`. Der MP-Test benötigt den zweiten Rechner, der SP-Test den vorhandenen Spielstand `test_dustynoattack2.sav`. Beide laufen über die gemeinsame Warteschlange.
- Die Testläufe bestätigten die Wiederherstellung der Installationen. Separate Ingame-Nachweise für jede Gebäudeart, positive Abbuchungen aller fünf Materialien gleichzeitig und einen Konflikt mit einer zweiten Reparaturautomatik fehlen.
