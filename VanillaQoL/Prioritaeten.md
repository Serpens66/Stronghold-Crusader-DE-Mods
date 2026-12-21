# VanillaQoL 0.6.1 – Was sich für gemeinsame Vanilla-Partien lohnt

Die entscheidenden Kriterien sind der Nutzen während einer gewöhnlichen Partie, die Auswirkung auf die Bildzeit und ob ein anderer Spieler aus denselben Vanilla-Befehlen denselben Spielzustand erhält. Die [Bestandsaufnahme](Funktionsstand.md) führt die Einzelfunktionen, der [native Abgleich](NativeAudit.md) begründet die Grenzen.

## In 0.6.0 ergänzt

Die Gruppenanzeige bereinigt entlassene Einheiten. Ein zweiter Klick beendet „Hier angreifen“. Der Flächenabriss hat sechs weitere Filter. Die [Analyse](Vanilla-Gleichlauf.md) nennt die Grenzen.

## In 0.5.0 ergänzt

Gegnernähe wird vor der Übergabe jedes Auftrags geprüft. Der Abriss hat ein lokales Filtermenü. Die HP-Karten besitzen Seiten, der Markt zeigt Bestand und Preise. Die Bauplanauswahl enthält auch eingebaute Dateien. Weitere Oberflächen verwalten Lieferungen und Profile. Die Einzelheiten und Grenzen stehen im [Funktionsstand](Funktionsstand.md) und im [Testbericht](Testbericht.md).

## Bereits enthalten

| Bereich | Nutzen und Aufwand | Entscheidung |
| --- | --- | --- |
| Truppenauswahl | Hoch, geringer Zusatzaufwand | Beim Zeigen auf ein Gruppensymbol die HP auf diesen Typ begrenzen. Bestehende Auswahl verwenden. Der Bauplanhinweis und die HP-Anzeige teilen sich den oberen Bildschirmbereich ohne Überlagerung. |
| Baupläne | Hoch bei eigenen Burgen, gering | Fehlende, unlesbare und fehlerhafte AIV-Dateien in Blätterrichtung überspringen, höchstens einmal durch den Katalog gehen. |
| KI-Auswahl | Hoch bei wiederholten Gefechten, gering | Profile für Burg, KI und Drehung sowie auswählbare Standardgegner. Nur der Host ändert die Lobby vor dem Start über den vorhandenen Weg. |
| Zuschauerübersicht | Mittel bis hoch für Zuschauer, gering | Alle 21 Kennzahlen verfügbar, vier davon frei zusammenstellbar. Vorwärts und zurück blättern und nach angezeigter Spalte sortieren. Verluste einschließlich Umwelt wie im Spiel. Bei fehlendem Zugriff freie Felder zeigen und die übrigen Daten behalten. |

## In 0.4.0 hinzugekommen

- Regulärer Reparaturhammer und Shift-Serie für eigene Gebäude mit reinem Holz- oder Steinpreis.
- Raster für 23 Bauwerkzeuge und Bodenwerte für vier Farmen und drei Rohstoffgebäude. Steinbrüche bleiben Einzelaufträge.
- Flächenabriss für gewöhnliche Gebäude, Sperrcursor bei Gegnernähe und Schutz vor unklaren Zielen.
- HP je Typ und Besitzer, Lordkrone, fremde markierte Truppen sowie zusätzliche Gebäudebalken.
- Gegenseitige Projektion lokaler Markierungen und zwei Reihen mit Marktwaren.

Die [Funktionsübersicht](Funktionsstand.md) dokumentiert die Grenzen. Serien geben höchstens einen Auftrag je vier Spielschritte ab. Das ist bei hohem Ping und vielen gleichzeitigen Aktionen noch im gemischten Multiplayer zu prüfen.

## Aufwand oder Risiko überwiegen

- **Formationen, Gruppenwege, Shift-Ziele, Stopp und Regionssuche** betreffen den Weg jedes beteiligten Trupps. Die vorhandene Mod setzt gemeinsame Logik voraus. Eine eigene Vorschau ohne verlässliche Ausführung würde falsche Erwartungen wecken. Auch die exakte Aufstellungslinie entfällt.
- **Einzelgebäudepause, Einzelhandel, Flaggenrotation und alternative Reparaturkosten** ändern Regeln, die der Vanilla-Partner unverändert ausführt. Keine lokalen Eingriffe. Das gilt auch für gemeinsames Pausieren, neue Spielgeschwindigkeiten im Mehrspieler und die Wiederherstellung nach Verbindungsabbruch.
- **Perspektivwechsel und Lord-Sonderaktionen** bleiben ausgenommen. Sie berühren Spieleridentität und laufende Befehle.
- **Zusammengelegte Atlanten und weitergehende Thread-Optimierungen** brauchen eigene Prüfungen von Grafikspeicher, Bildgleichheit und Reihenfolge der Spielzustände. Die bisherigen Bildzeiten rechtfertigen diesen Eingriff nicht. P99 bleibt ein Beobachtungspunkt.
- **Vollständiger Karten- und Burgenkatalog, KI-Bauplanvorhersage und Lobby-Platzprüfung** benötigen interne Ressourcen, Startauswahl und Geländeprüfung. Die lokale Vorschau deckt den häufigsten Anwendungsfall ab. Zufallsauswahl eigener Workshop-Pakete und Uploadprüfung sind getrennte Veröffentlichungsfunktionen.
- **Text und Wartezeiten bei KI-Nachrichten, letztes Videobild, Leerlaufklang** brauchen eine sichere Zuordnung zum konkreten Ereignis. Ein globaler Audiofilter würde andere Befehlsrückmeldungen treffen.
- **Weitere Listen, schwebende Leiste, verschiebbares Datum und eigene Menüelemente** machen großteils vorhandene Bedienwege komfortabler. Layout und Eingabe in mehreren Auflösungen und Sprachen kosten mehr als die zusätzliche Funktion derzeit bringt. Position, Favoriten und Autosave sind über die Konfiguration erreichbar.
- **Automatische Chatmeldungen, gespeicherte aktive Lieferungen und zusätzliche Workshop-Aktionen** bringen bei einem Wechsel der Mitspieler oder des Spielstands Fehlversandrisiken. Die Bestätigung pro Sitzung bleibt erhalten. Editoraktionen, zusätzliche Regionen und Trail-Startoptionen sind für normale Partien nachrangig.
