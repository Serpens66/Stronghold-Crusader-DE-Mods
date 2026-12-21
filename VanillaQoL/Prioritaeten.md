# VanillaQoL 0.3.1 – Was sich für gemeinsame Vanilla-Partien lohnt

Die entscheidenden Kriterien sind der Nutzen während einer gewöhnlichen Partie, die Auswirkung auf die Bildzeit und ob ein anderer Spieler aus denselben Vanilla-Befehlen denselben Spielzustand erhält. Die [Bestandsaufnahme](Funktionsstand.md) führt die Einzelfunktionen, der [native Abgleich](NativeAudit.md) begründet die Grenzen.

## In dieser Fassung umgesetzt

| Bereich | Nutzen und Aufwand | Entscheidung |
| --- | --- | --- |
| Truppenauswahl | Hoch, geringer Zusatzaufwand | Beim Zeigen auf ein Gruppensymbol die HP auf diesen Typ begrenzen. Bestehende Auswahl verwenden. Der Bauplanhinweis und die HP-Anzeige teilen sich den oberen Bildschirmbereich ohne Überlagerung. |
| Baupläne | Hoch bei eigenen Burgen, gering | Fehlende, unlesbare und fehlerhafte AIV-Dateien in Blätterrichtung überspringen, höchstens einmal durch den Katalog gehen. |
| KI-Auswahl | Hoch bei wiederholten Gefechten, gering | Profile für Burg, KI und Drehung sowie auswählbare Standardgegner. Nur der Host ändert die Lobby vor dem Start über den vorhandenen Weg. |
| Zuschauerübersicht | Mittel bis hoch für Zuschauer, gering | Alle 21 Kennzahlen verfügbar, vier davon frei zusammenstellbar. Vorwärts und zurück blättern und nach angezeigter Spalte sortieren. Verluste einschließlich Umwelt wie im Spiel. Bei fehlendem Zugriff freie Felder zeigen und die übrigen Daten behalten. |

## Nur nach gesonderter Entscheidung

| Funktion | Nutzen | Weshalb die Umsetzung groß ist |
| --- | --- | --- |
| Shift-Reparatur | Vor allem zusammen mit normalen Gebäuden | DLL_GameAction übergibt die Gebäude-ID über ein globales Feld. Ein Wechsel der sichtbaren Auswahl pro Gebäude ist nicht erforderlich. Zu prüfen sind eigene, lebende Ziele, zulässige Kosten, Gegnerabstand, Nebenwirkungen auf die Auswahl und bereits eingereihte Reparaturen. Der zusätzliche Reparaturhammer ist noch nicht enthalten. |
| Flächenbau und Linien | Hoch für häufige Baufolgen | Typabhängige Grundfläche, Gräben, Pech, Steinbrüche, bereits bezahlte Teilstücke und abgebrochene Klickfolgen brauchen je eigene Tests. Die Vorschau der Bodenanforderungen gehört zuerst gelöst. |
| Flächenabriss und Sperrcursor | Hoch, aber folgenreicher Fehlklick | Unterschiedliche Befehle für Mauern und Gebäude, Filter und Mehrfachtreffer. Eine Vorschau muss die tatsächlich entfernten Objekte inklusive Tor und Brücke treffen. |

## Aufwand oder Risiko überwiegen

- **Formationen, Gruppenwege, Shift-Ziele, Stopp und Regionssuche** betreffen den Weg jedes beteiligten Trupps. Die vorhandene Mod setzt gemeinsame Logik voraus. Eine eigene Vorschau ohne verlässliche Ausführung würde falsche Erwartungen wecken. Auch die exakte Aufstellungslinie entfällt.
- **Einzelgebäudepause, Einzelhandel, Flaggenrotation und alternative Reparaturkosten** ändern Regeln, die der Vanilla-Partner unverändert ausführt. Keine lokalen Eingriffe. Das gilt auch für gemeinsames Pausieren, neue Spielgeschwindigkeiten im Mehrspieler und die Wiederherstellung nach Verbindungsabbruch.
- **Perspektivwechsel, Kontrollgruppenbereinigung, Lord-Sonderaktionen und Angriff abbrechen** berühren Spieleridentität, Auswahl oder Befehlsmodi. Ein falscher Abbruch kann einen echten Stopp auslösen. Die reine Anzeige und Kamera haben das günstigere Verhältnis von Nutzen zu Risiko.
- **Zusammengelegte Atlanten und weitergehende Thread-Optimierungen** brauchen eigene Prüfungen von Grafikspeicher, Bildgleichheit und Reihenfolge der Spielzustände. Die bisherigen Bildzeiten rechtfertigen diesen Eingriff nicht. P99 bleibt ein Beobachtungspunkt.
- **Vollständiger Karten- und Burgenkatalog, KI-Bauplanvorhersage und Lobby-Platzprüfung** benötigen interne Ressourcen, Startauswahl und Geländeprüfung. Die lokale Vorschau deckt den häufigsten Anwendungsfall ab. Zufallsauswahl eigener Workshop-Pakete und Uploadprüfung sind getrennte Veröffentlichungsfunktionen.
- **Doppelte Projektion der Kartenmarkierungen** benötigt die exakt zur hochgeladenen Minikarte gehörende Abbildung. Eine Übermittlung an Vanilla-Spieler ist damit noch nicht gelöst. Beide lokalen Markierungswege bleiben.
- **Text und Wartezeiten bei KI-Nachrichten, letztes Videobild, Leerlaufklang** brauchen eine sichere Zuordnung zum konkreten Ereignis. Ein globaler Audiofilter würde andere Befehlsrückmeldungen treffen.
- **Alternative Marktanordnung, weitere Listen, schwebende Leiste, verschiebbares Datum und eigene Menüelemente** machen großteils vorhandene Bedienwege komfortabler. Layout und Eingabe in mehreren Auflösungen und Sprachen kosten mehr als die zusätzliche Funktion derzeit bringt. Position, Favoriten und Autosave sind über die Konfiguration erreichbar.
- **Automatische Chatmeldungen, gespeicherte aktive Lieferungen und zusätzliche Workshop-Aktionen** bringen bei einem Wechsel der Mitspieler oder des Spielstands Fehlversandrisiken. Die Bestätigung pro Sitzung bleibt erhalten. Editoraktionen, zusätzliche Regionen und Trail-Startoptionen sind für normale Partien nachrangig.
