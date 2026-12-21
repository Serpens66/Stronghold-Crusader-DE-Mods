# VanillaQoL 0.6.1 im gemischten Multiplayer

Die [Bestandsaufnahme](Funktionsstand.md) und der [Testbericht](Testbericht.md) beschreiben den aktuellen Stand. Die Tabelle zu 0.4.2 weiter unten dokumentiert die ursprüngliche Auswahl der Aufgaben. Der echte Test mit zwei Rechnern steht aus.

## Prüfliste für Host und Gast

Auf einem PC nur das Komplettpaket, auf dem anderen ein unverändertes Spiel derselben Version. Mit Testkopien arbeiten. Je eine Runde als Host und als Gast durchführen. In jeder Runde die Auftragsfolge, den betroffenen Spieler, den Spielschritt und die Bestände beider Seiten festhalten. Bei Abweichung die Aktionen beenden und beide Logs sichern.

1. In der Lobby Karte nach Herkunft und Spielerzahl sortieren, Auswahl nach Rückkehr prüfen. Einen Lord mit Profil hinzufügen, entfernen und erneut hinzufügen. Fehlende lokale KI-Dateien dürfen keine Ersatzwahl erzwingen. Gäste dürfen keine Lobbywerte über die Übersicht setzen.
2. Drei gleichartige beschädigte Gebäude mit ausreichend Holz oder Stein auswählen. Shift-Reparatur starten. Ein Feind erreicht das zweite Gebäude vor dessen Auftrag. Nach Abzug muss es bis zum nächsten Klick beschädigt bleiben. Die ursprüngliche Gebäudeauswahl muss erhalten bleiben. HP und Bestände müssen auf beiden Seiten übereinstimmen. Mit Verbündetem, knappen Vorräten und Pause wiederholen.
3. Häuser per Shift platzieren, einen Einzelabriss prüfen. Danach normal ziehen, Filter wechseln und den Starttyp mit Shift erzwingen. Auf leerem Boden beginnen, abbrechen und mit teilweise erfassten Gebäuden wiederholen. Garten, Galgen, Zwinger und Fallgrube einzeln und in Serie vergleichen. Lagerverbund teilweise und ganz erfassen, Tor mit und ohne Brücke, Turm, Mauer, Treppe, Pech, ausgehobenen Graben und isolierte Dekoration prüfen. Eine längere Reihe mit Zinnen in einem Zug abreißen und auf stehen gebliebene Nachbarstücke prüfen. Auf eine markierte Mauer kurz vor der Ausführung eine Einheit bewegen. Position, Erstattung und Besitz kontrollieren.
4. Eine große gemischte Auswahl durchblättern. Bauplan wechseln, drehen und verschieben. Am Markt kaufen und verkaufen. Anzeigen dürfen lokal verschieden sein. Kein zusätzlicher Einheiten- oder Bauauftrag darf entstehen. Eine Gruppe entlassen, während eine andere bestehen bleibt. „Hier angreifen“ zweimal anklicken, während die Gruppe läuft. Danach Boden, Mauer und Gebäude einzeln angreifen. Die Bewegung muss beim Abbrechen weiterlaufen. Stopp separat testen.
5. Mit einem Verbündeten eine Lieferung bestätigen. Menge, Intervall, Reserve, Empfängerlimit, Pause und manuellen Versand prüfen. Holz und Pech auch unter gleichzeitigen Bauaufträgen prüfen. Bei Bündniswechsel darf kein weiterer Versand erfolgen. Nach Laden und Spielerwechsel muss die Vorlage inaktiv sein.
6. Speichern und denselben Stand mit Mod, ohne Mod und wieder mit Mod laden. Keine alten Aufträge oder aktiven Regeln. Erst bei gleichem Spielstand auf beiden PCs und ohne Resync ist diese Kombination praktisch bestätigt.

---

## Historischer Vergleich von VanillaQoL 0.4.2 und Modpack – verbleibende Unterschiede

Abgleich am 21.12.2026 auf develop, Grundlage 4da71b3941ffc785955b71f53180596285785e23 plus Arbeitsstand. APIShared ec19ab11aa505d0006bbc56a10d5709c8ce84b3d. Der [Einzelstand](Funktionsstand.md) enthält 109 Einträge, davon 39 enthalten, 33 teilweise, 16 offen und 21 entfallen. Sie überschneiden sich und enthalten auch nicht lokale sowie abgewählte Funktionen. Die 51 Optionen in den vier Client-Kategorien von [BugfixesAndQoL](../BugfixesAndQoL/src/Settings/ModSettingsPresentation.Topics.cs) haben alle eine Zuordnung. Davon sind 29 enthalten, 16 teilweise, 5 offen und eine entfällt. Dieser Vergleich ist ein Quellabgleich. Ein gemeinsamer Test aller Funktionen mit einem Vanilla-Mitspieler steht noch aus.

## Der HUD-Ruckler

[VanillaQoL](src/AlliesPip.cs) verschiebt nur den fälligen Lesezugriff der geschlossenen Verbündetenanzeige. Die [Schlachtmessungen](Testbericht.md) belegen das Ergebnis. Der [Modpack-Baustein](../BugfixesAndQoL/src/VanillaPerformance/MeritDataLockOptimization.cs) liefert bei belegter Sperre grundsätzlich eine unabhängige Kopie derselben Sitzung. Fehlt der erste Datensatz, musste auch die Hinweisleuchte vorher synchron warten. Der neue Schutz lässt die Frist in diesem Fall fällig und fordert Daten beim Simulationsthread an. Ist die Sperre frei, bleibt sie bis zum Ende des Originalaufrufs im Besitz des HUD-Threads. Der vorhandene Mechanismus für Erfolge und Speichern bleibt erhalten.

Die [Regressionstests](../BugfixesAndQoL/tests/EnginePresentation.Tests/Program.cs) mit dem Produktionscode und simulierten Spielobjekten prüfen den ersten Abruf bei belegter und freier Sperre, den späteren Abruf mit vorhandenem Datensatz, Fehlerpfade und Sitzungswechsel. 82 Prüfungen bestanden. Der [Abgleich mit der installierten Assembly](../BugfixesAndQoL/tests/EnginePresentation.Tests/ActualGameIlAudit.cs) bestätigt auch Indikatorfelder und die Reihenfolge der Fristsetzung. Ein Spielstart mit dem geänderten Modpack war nicht Teil dieser Tests.

Im Modpack müssen Clientfunktionen und Vanilla-Optimierungen eingeschaltet sein. Beide sind standardmäßig an. Der Schutz setzt die aktive Sitzungsbrücke voraus. Dialoge und andere synchrone Erstabfragen können weiterhin warten. Ein langer Simulationsschritt wird durch diese Anzeigeänderung nicht kürzer.

## Lokal machbar mit überschaubarem Risiko für den Gleichlauf

| Bereich | Was noch fehlt | Warum es bisher fehlt |
|---|---|---|
| Truppenkarten und Lebensbalken | Weitere Seiten für große gemischte Auswahlen, flexiblere Anordnung, Alt+H ändern oder löschen | [TroopCards](src/TroopCards.cs) begrenzt die Karten nach Fenstergröße. [HealthDisplay](src/HealthDisplay.cs) prüft H fest. Nur bereits sichtbare Einheiten berücksichtigen. |
| Bau- und Abrissvorschau | Einzelne Bodenfelder einfärben, Rasterplätze detaillierter kennzeichnen, Filter für bereits unterstützte Ziele, mehr Sperrgründe | Summen, Raster und Gegnerwarnung existieren. Benötigt eine günstige Aktualisierung bei Bewegung und Zoom. Anzeigen bleiben vorläufig, weil sich Belegung und Waren bis zur Ausführung ändern können. |
| Markt und Dateidialoge | HD-Layout vollständig nachbilden, Aktionsleiste für Karten und Spielstände, lokale Lord-, AIV- und AIC-Listen ausbauen | Warenzugriff und zentrale Dateiaktionen existieren. Zusätzliche Noesis-Elemente müssen Eingaben, Skalierung und Sprachen beherrschen. |
| Zuschauer | Verschiebbares Datum, klassische Werkzeugleiste, Karten- und Werteraster, zusätzliche Statistikansichten | [ObserverPanel](src/ObserverPanel.cs) bietet sechs Tabellen und konfigurierbare Werte. Eigene Layouts und Mausbedienung fehlen. Nur die bestehende Zuschauerrolle verwenden. |
| Burgplanung | Sonderformen und Symbole, bessere Darstellung der Tiefe, Katalog mit eingebauten AIVs | [Blueprint](src/Blueprint.cs) kennt vier Gruppen und lokale Dateien. Die internen Ressourcen und die Darstellung jeder Bauform müssen einzeln zugeordnet werden. |
| Vor der Partie | Profilwahl per Menü, bessere Auswahllisten, lokale Prüfung von Lord-Dateien vor dem Upload | Profile und Standardgegner sind vorhanden. Eine verlässliche Prüfung muss alle Paketbestandteile erfassen. Kein automatischer Upload. |
| Einzelspieler und Editor | Autosave-Menü, Geschwindigkeitsregler passend zu den Tasten, Trail- und Gefechtsoptionen, Aktualisierung der Regionsanzeige | Teilweise über Konfiguration oder Hotkeys erreichbar. Keine Änderungen am MP-Tempo. Zusätzliche Startoptionen auf Einzelspieler begrenzen. |
| Lieferungen | Vorlagen mit erneuter Bestätigung je Partie | Aktive Regeln werden bewusst nicht übernommen. Nach Laden oder Spielerwechsel könnten Empfänger und Reserven unpassend sein. |

## Plausibel, aber eine technische Bedingung ist offen

| Bereich | Grenze und möglicher lokaler Anteil |
|---|---|
| Audio und Video | Effekt 180 allein genügt am verwalteten Empfänger nicht. [Der Modpack-Filter](../BugfixesAndQoL/src/Buildings/ArabianIdleSoundRuntime.cs) prüft zusätzlich den Einheitentyp und die bestätigte Situation aus APIShared. Ein eigenständiger Zugriff auf diese Herkunftsdaten fehlt. Beim letzten Videobild ist nur die Sichtbarkeit des Elements gesichert. Textmeldungen und KI-Videos lokal ausblenden, ohne die Ereigniswarteschlange oder Abklingzeit zu ändern, erfordert eindeutige Ereigniszuordnung. |
| Grafik und Leistung | Zusammengefasste Sprite-Atlanten erfordern Tests auf Speicherbedarf, Texturformate und Bildgleichheit. Eine optische Korrektur der Bergfriedflagge und das Ausblenden der Originalnachbilder setzen eine zuverlässige Zuordnung im Renderpuffer voraus. Der native Erzeugungspfad bleibt unangetastet. |
| Weitere Wartezeiten | Eine breitere Zwischenspeicherung von Rangdaten wäre für reine Anzeigen denkbar. [Deliveries](src/Deliveries.cs) nutzt aktuelle Rangdaten vor Aufträgen. Verzögerte Erfolgswerte müssen vor dem Speichern vorliegen. Die gemessene Spitze begründet keine pauschale Veränderung dieser Pfade. |
| Burgplanung und Gegnerwahl | Lobby-Platzprüfung benötigt Gelände und Startpositionen. Für eine KI-Vorschau muss die tatsächlich gewählte Burg bekannt sein. Zufallsauswahl von Workshop-Lords setzt eindeutig identische verfügbare Inhalte voraus. |
| Auswahl und Befehle | Angriff abbrechen, Kontrollgruppen nach Entlassung bereinigen, Lord-Sonderaktionen, Ziellinien und Cursor benötigen eindeutige Zustände. Ein falscher Abbruch kann einen echten Befehl auslösen. Keine eigene Shift-Warteschlange oder Formation. |
| Serienaufträge | Pech- und Grabenlinien, zusätzliche Abrissklassen und Bauwerkzeuge sind nur bei geeigneten einzelnen Vanilla-Aufträgen denkbar. Kosten, Abbruch, Zielidentität und Wiederholung müssen je Werkzeug stimmen. Steinbrüche bleiben einzeln. Reparaturen mit weiteren Rohstoffen bleiben ausgeschlossen, solange der volle Preis nicht sichergestellt ist. |
| Weitere Modi | Truppenaktionen im Editor benötigen einen Vanilla-Kartenrundlauf. Eine lokale Sicherung bei Abbruch setzt einen gültigen Speicherzeitpunkt voraus. Ein automatischer Wiederbeitritt oder eine gemeinsame Wiederherstellung ist damit nicht gelöst. |

## Ausgeschlossen oder bewusst abgewählt

Keine neue Formation oder Perspektivübernahme, keine Änderung der Zuschauerrolle. Kein Einzelhandel in anderen Mengenschritten, keine Einzelgebäudepause, keine neuen MP-Tempolimits, keine abweichende KI, Wegfindung, Kosten- oder Startregeln. Gemeinsame Pings erfordern einen vom Gegenüber verstandenen Befehl. Die vorhandenen Markierungen sind lokal. Die Regionssuche und Gruppenoptimierungen haben keinen nachgewiesenen gleichwertigen lokalen Ersatz. Beim Fixes-Mod sind Ballistenposition und Teile der Medienunterdrückung berücksichtigt. Änderungen an Truppentempo und Gruppenzugehörigkeit sind nicht als reine Anzeige belegt. Extender-Infrastruktur, Skripte und eigene Paketformate sind außerhalb des eigenständigen Mods.

Details zu den geprüften Vanilla-Pfaden stehen im [nativen Abgleich](NativeAudit.md) und im [Inventar](../VanillaMultiplayer-Inventar.md).
