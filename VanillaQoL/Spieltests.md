# Vanilla QoL – manuelle Abnahme

Die manuellen Tests stehen aus. Für 0.6.1 zuerst die [kurze Multiplayer-Prüfliste](Multiplayer-Abgleich.md) als Host und Gast durchgehen. Die ausgeführten Einzelspielertests und die statische Multiplayer-Prüfung stehen im [Testbericht](Testbericht.md). Bitte während der Tests keine produktiven Spielstände überschreiben. Für sämtliche Löschversuche eigens erstellte Kopien verwenden. Nach jedem Durchlauf Spielversion, Host, Mod-PC, Kartennamen, Spielzeit, Ergebnis, erstes abweichendes Ereignis und gegebenenfalls Logzeit notieren.

## 1. Vorbereiten

- [ ] Beide PCs haben dieselbe SHCDE-Version und dieselbe eingebaute Karte. Falls nötig die Steam-Downloads vorab abschließen. Für einen Kontrolllauf beide PCs ohne Loader starten. Startplätze, Teams, Regeln, Rohstoffstufe und KI festlegen und für alle Wiederholungen beibehalten.
- [ ] Auf PC A das Komplettpaket in die saubere Installation entpacken. PC B bleibt vollständig unverändert, auch ohne BepInEx. Hauptmenü und anschließend eine Partie aufrufen. Im neuesten Startabschnitt von `BepInEx/LogOutput.log` nach `Vanilla QoL initialized`, `frontend active`, `HUD active` und Fehlern suchen. Eine Startmeldung allein belegt keine funktionierenden Hooks.
- [ ] Die Datei `BepInEx/config/VanillaQoL_Serp.cfg` erscheint. Einen persönlichen Wert ändern, das geschlossene Spiel mit dem Paket aktualisieren und den Wert nach Neustart kontrollieren.
- [ ] Optional auf einer separaten Testinstallation die bekannten Konflikte jeweils einzeln mit ihren üblichen Voraussetzungen herstellen. Bei Script Extender, APIShared und SerpsMods den BepInEx-Fehler und das Ausbleiben der Vanilla-QoL-Startmeldung prüfen. Kein neuer Dialog des Mods. Nicht mit dieser Installation dem Vanilla-Test beitreten.

## 2. Gemischte Partien

### Ergänzungen für 0.3.1

- [ ] Als Zuschauer Seite sechs öffnen und mit Alt+Shift+K zurückblättern. Angstfaktor, Armee und Beliebtheit vergleichen. Mit OverviewSort = 6 nach der zweiten sichtbaren Spalte sortieren. Nach dem Wechsel zum aktiven Spieler darf keine Tabelle sichtbar bleiben.
- [ ] Zwei eigene Truppentypen gemeinsam auswählen, nacheinander auf die Symbole zeigen und die HP-Summen vergleichen. Mit geöffnetem Bauplan auf die Position der Beschriftung achten.
- [ ] Im Hostdialog RandomLordPool = 0,1 und AvoidDuplicateRandomLords = true ausprobieren. Die ersten beiden einzeln gezogenen Gegner sollen verschieden sein, sofern beide verfügbar sind. Der Gast muss dieselben Gegner sehen. Danach den Host tauschen.
- [ ] Bei geschlossenem Spiel zwischen zwei LordProfile-Namen wechseln. Derselbe Lord muss in beiden Profilen verschiedene Burgen und Drehungen behalten. Den leeren Profilnamen mit bisherigen Einstellungen prüfen.
- [ ] Eine Kopie einer fehlerhaften AIV-Datei vor und hinter eine gültige Datei legen. Mit Alt+N und Alt+Shift+N muss die nächste gültige Vorschau erscheinen.

### Ergänzungen für 0.3.0

- [ ] Eigene gemischte Auswahl einschließlich Lord treffen lassen. HP-Summe beim Abwählen, Heilen und Sterben beobachten. Fremde Gruppe markieren und wieder abwählen. Mittelklick auf eine eigene Gruppe außerhalb des Bildes.
- [ ] Alt+H mehrfach schalten. Beschädigtes eigenes Gebäude, verdeckte Truppe, Kameradrehung, Zoom, Kartenwechsel und ausgeblendetes HUD prüfen.
- [ ] Beide Torhausgrößen im Detail und abgeflacht anvisieren. Klickanimation und dauerhaftes Ziel getrennt ansehen. Mit normaler Mauer und erhöhtem Dach vergleichen.
- [ ] Schutt neben dem Graben von Süden und Westen betrachten. Graben zuschütten und neu graben. Einblenden der Gerberei über mehrere Produktionszyklen, Pause und Neuladen prüfen.
- [ ] Als Spieler den AIV-Plan bei weit entfernter Kamera öffnen. Als Zuschauer Seite fünf mit Gold, Armee, Beliebtheit und Bevölkerungsmaximum vergleichen. Als aktiver Spieler darf die Tabelle nicht erscheinen.
- [ ] Mit verbündetem Mitspieler die Empfängergrenze exakt erreichen, beim nächsten Intervall überschreiten und nach Verbrauch wieder unterschreiten. Bei Wechsel des Bündnisses oder Laden darf kein automatischer Versand fortbestehen.

### Ergänzungen für 0.2.0

- [ ] Als Host für einen Standardlord Drehung und Burg auswählen und den Dialog verlassen. Den Lord entfernen und neu hinzufügen. Auf beiden PCs dieselbe Einstellung und nach dem Start dieselbe Burg kontrollieren. Mit einem eigenen Lord samt Konfiguration wiederholen. Als Gast dürfen lokal gespeicherte Vorlieben die Wahl des Hosts nicht ersetzen.
- [ ] Die MP-Liste darf höchstens eine explizite Burg je Lord enthalten. Im Einzelspieler mehrere wählen, zum Multiplayer wechseln und die Trennung kontrollieren. Bei fehlender oder geänderter Datei muss die Standardauswahl intakt bleiben. Koop und Trail-Editor separat prüfen.
- [ ] Zufälligen Einzellord mit und ohne AvoidDuplicateRandomLords wählen. Die verfügbare DLC-Auswahl gilt weiterhin. Bei erschöpfter Auswahl darf das Spiel Duplikate wählen.
- [ ] Alt+T im Einzelspieler zum Schreiben und mit Esc zum Abbrechen verwenden. Nach beiden Aktionen müssen Spieltasten wieder funktionieren. Im Multiplayer müssen die reguläre Chattaste und Empfängerwahl unverändert arbeiten.
- [ ] Alt+P über einer Kachel auslösen, Kamera verschieben, drehen und zoomen. Der Ring soll vier Sekunden lang am Feld bleiben. Über UI-Elementen darf kein Weltmarker entstehen. PC B sieht keinen Ring.
- [ ] Mit der AIV-Schaltfläche einen lokalen und einen eingebauten Plan auswählen. Größe und Deckkraft ändern. Mit Alt+B schließen. Mit Alt+M erneut zentrieren, mit Alt+Shift+N zurückblättern. Bei verstecktem HUD sowie bei Briefing und Menü dürfen die Zusatzschaltflächen nicht stören.
- [ ] Im Zuschauerplatz die Kronentaste sowie Alt+L, Alt+K und Alt+J testen. Produktionsmengen und Verluste am Spielende mit der Statistik vergleichen. Als aktiver Spieler darf die Krone nicht erscheinen.
- [ ] Im Dateidialog eine Testkopie auswählen. Kontextmenü, Namen im Bestätigungsfenster, Abbrechen und F6 prüfen. Bei einem Kartenwechsel dürfen keine unerwarteten Löschaktionen ausgelöst werden. Nur separaten Testkopien zustimmen.

Die komplette Folge einmal mit PC A als Host und einmal mit PC B als Host ausführen. Für Warenlieferungen ein gemeinsames Team und einen festen KI-Gegner einrichten. Für den Kampf gegeneinander eine zweite Partie mit getrennten Teams verwenden.

- [ ] Lobby über die Liste und per Steam-Einladung finden. Einmal ablehnen und einmal annehmen. Sperrliste nur mit einer Testeinladung erproben und dann bei geschlossenem Spiel zurücksetzen. Chat mit mehreren langen Zeilen, Scrollen und gelbe Spielerfarbe prüfen.
- [ ] Alle bereit, Start und mindestens zehn Minuten spielen. Lager und Markt bauen, produzieren, Einheiten rekrutieren, bewegen, kämpfen lassen. Regelmäßig Sicht, Zeit, gemeinsame Gebäudezustände und Kampfverlauf abgleichen. Verbindungsabbruch, Hänger, Resync oder abweichende Simulation als Fehler werten.
- [ ] Beim Verschieben der Kamera mit Strg und Alt zoomen, Minikarte schnell ziehen, mit aktivem Bauwerk klicken. Platzierung über der Karte abbrechen, während eigene Truppen ausgewählt sind. Kein versehentlicher Marsch. Mittelklick auf ein Truppensymbol und auf die Minikarte. Der Ring ist nur auf A sichtbar.
- [ ] Markt öffnen und mehrfach vor- und zurückblättern. Symbole müssen zur nächsten Ware passen. Gesperrte Waren überspringen, Markttaste in der Unterseite erneut drücken. Kauf und Verkauf samt Gold und Bestand gegen den Vanilla-Kontrolllauf prüfen. Automatischen Verkauf auf 0 stellen und anschließend ausschalten.
- [ ] Alle fünf Schaltflächen bei gedrückten Modifikatortasten auf die korrekte Beschriftung prüfen. Warenmenge mit +25 und −25 wählen. Strg ergibt 5, Shift 125, beides zusammen 25. Bei zu wenig Vorrat, bei Abbruch und beim Anfordern darf keine unerwünschte Lieferung erfolgen. Einmal regulär senden und bei beiden Spielern Ankunft und Abzug prüfen.
- [ ] Für die periodische Lieferung Alt beim Bestätigen halten. Erste Rückfrage ablehnen. Dann eine einzelne Regel bestätigen. Mit mindestens zwei Intervallen prüfen, dass pro Intervall höchstens die vereinbarte Menge eingeht. Unter der Reserve aussetzen, nach Auffüllen fortsetzen. Empfängerwechsel, Ablehnung, Pause, Alt beim Bestätigen zum Entfernen sowie Alt beim Schließen des Sendedialogs prüfen. Auch nach Neuladen und Kartenwechsel darf keine alte Regel weiterlaufen.
- [ ] Mit Bogenschützen, Armbrüsten und arabischer Balliste kämpfen. Zusatzspuren dürfen nicht nach Szenenwechsel hängen bleiben. Karte drehen und skalieren. Die Anzeigeoptionen von A dürfen keine Änderung an Schaden oder Ressourcen von B auslösen.
- [ ] Friedenszeit und Missionsziel beobachten. Nach einer Nachricht auf das Video rechtsklicken und eine unmittelbar folgende Nachricht prüfen. Keine unbeteiligte Sprache abbrechen. Bei aktiviertem HoldVideoFrame auf ein sichtbares letztes Bild und vollständige Freigabe der Minikarte achten.
- [ ] Alt+B mit eigener AIV-Datei, Alt+N, Alt+R und Kameradrehung prüfen. Unbekannte Typen sind magenta. Es dürfen weder Gebäude noch Aufträge oder Kosten entstehen.
- [ ] Shift mit beiden Tempotasten im Multiplayer prüfen. Es gelten die normalen MP-Rechte und das gemeinsame Spieltempo. Spielende und beide Statistikseiten einschließlich Sortierung und Teamzeichen prüfen.
- [ ] Falls die Testwelt eine echte Zuschauerrolle erlaubt, Alt+L dort öffnen und wieder schließen. Als aktiver Spieler muss die Vergleichsliste verborgen bleiben. Datum ohne HUD und Sortierung mit einer zweiten Konfiguration testen.

## 3. Spielstände in beide Richtungen

Jede Zeile mit beiden Hostrollen prüfen. Einen separaten Spielstand vor Abschluss von Bau, Lieferung und Marsch erstellen. Nach dem Laden mindestens fünf Spielminuten weiterlaufen lassen, laufende Aufträge mit dem Kontrolllauf vergleichen und neue Befehle auf beiden PCs testen.

| Speichern | Laden | Erwartung |
|---|---|---|
| Vanilla und Vanilla | Vanilla und Vanilla | Referenz für Karte, Plätze und laufende Aufträge |
| Paket und Vanilla | Paket und Vanilla | Normales MP-Laden, keine neu gestartete Lieferregel |
| Paket und Vanilla | Vanilla und Vanilla | Fortsetzung ohne Mod, Loader oder Zusatzdateien |
| Vanilla und Vanilla | Paket und Vanilla | Normale Übernahme ohne Konvertierung |
| Paket und Vanilla | Nur Paket, alleine als Host | Einzelner bereiter Mensch im normalen MP-Ladedialog, Originaldatei bleibt erhalten |

Für reines Vanilla beide Spiele vorher schließen und die Paketdateien einschließlich des Loaders aus dem Spielordner herausnehmen. Persönliche Dateien separat aufbewahren. Beim Rückwechsel das geprüfte ZIP erneut entpacken. Beim Wechsel in der Gegenrichtung einen frisch unter Vanilla erzeugten Stand verwenden.

## 4. Einzelspieler, Editor und Workshop

- [ ] Auflösung beim Start, nach Alt+Tab und bei Menüwechsel testen. Kamera und Zoom bei 1080p und höher testen. Vor dem ersten HUD-Aufbau darf kein Fehler entstehen. Die Hauptmenüwerbung sollte ausbleiben.
- [ ] Gefecht mit und ohne Startgold spielen. Briefing für menschliche und KI-Slots vergleichen. Benutzerdefinierten Trail erstellen, erneut laden und Goldmenge vergleichen. Nervöse Lord-Meldungen und Beliebtheitsmaske bei 39, 40, 59 und 60 prüfen.
- [ ] Truppenpanel mit 8, 9, 16, 17, 24 und 25 unterschiedlichen Typen öffnen und wieder verkleinern. Keine leeren Seiten. Ziele und Briefing auf verbleibende Zeit prüfen.
- [ ] Tempotasten mit und ohne Shift verwenden. Nach einem Wert über 90 direkt in eine MP-Partie wechseln. Keine Übernahme des Sondertempos. AutosaveMinutes auf 1 setzen und eine Minute pausieren. Nur aktive lokale Zeit soll zählen. Die Datei `VanillaQoL Autosave.sav` anschließend in Vanilla laden. Kein lokales Autosave während eines MP-Spiels.
- [ ] Editor öffnen, Originalkarte laden und mit neuem Namen speichern. Original unverändert lassen. F6, Spielerzahl, Tooltip, Herkunft, klassische Kartengrößen, gemerkte Auswahl und fehlende Dateien prüfen. Löschdialog für eigene Karten, Saves und lokale Trails zuerst abbrechen und dann nur eine Kopie löschen. Kein Löschangebot für Originalkarten oder Workshop-Trails.
- [ ] Einen vorhandenen Workshop-Download beobachten. Die Auswahl nach einem ohnehin vorgesehenen, autorisierten Testupload prüfen. Für diesen Test keine fremden Inhalte hochladen.
- [ ] Hauptmenü, Editor, Einzelspieler, Multiplayer und zurück ohne Neustart durchlaufen. Auf alte Markierungen, veraltete Lieferregeln, falsche HUD-Zustände und doppelte Eingaben achten.

Die [Funktionsübersicht](Funktionsstand.md) erklärt, welche Abweichungen zur vollständigen Modsammlung zu erwarten sind.


## Ergänzung für 0.4.0

- [ ] Jeweils als Host und Gast mit Vanilla-Gegenstelle testen. Vor und nach Shift-Reparatur Holz, Stein und HP auf beiden PCs vergleichen. Gebäude mit Gold, Eisen, Pech oder ohne Materialpreis dürfen keinen Zusatzhammer erhalten. Bei Gegnernähe und Materialmangel auf abgelehnte Aufträge achten.
- [ ] Shift halten, Linie und Rechteck in beide Richtungen ziehen. Auf Feldern mit Hindernissen, knappem Holz und bei Erreichen der Baugrenze prüfen, welche Gebäude tatsächlich entstanden sind. Rechtsklick und Esc testen. Steinbruch einzeln setzen.
- [ ] Im Abrissmenü per Rechtsklick Rechteck, alle Filter, Einzelkategorien und gespeicherte Auswahl nach Neustart prüfen. Ohne Shift ziehen, mit Shift den Starttyp wählen und während des Ziehens wechseln. Keine Auswahl mit Shift auf leerem Boden. Menü mit Esc schließen. Einzelklick sowie Abriss mit beiden Gesten an vollständig und halb umschlossenen Häusern, bei fremdem Gebäude, Tor mit Brücke und nahe Gegnern prüfen. Beide PCs müssen dieselben Gebäude und Erstattungen sehen. Nachladen mit und ohne Mod prüfen. Keine alte Serie darf weiterlaufen.
- [ ] Bei allen vier Drehungen und mehreren Zoomstufen in beide Richtungen markieren. Die Gegenstelle darf keine Markierung erhalten. Lord, mehrere Truppentypen, fremde Gebäude und die 20 Markttasten in mehreren Auflösungen prüfen.
