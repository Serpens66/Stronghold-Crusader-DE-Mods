# Eigenständiger Mod für Vanilla-Multiplayer

Spieler sollen in Stronghold Crusader DE ihre lokalen Fixes und Komfortfunktionen nutzen können, während die Mitspieler mit unverändertem Vanilla-Spiel teilnehmen. Die gemeinsame Simulation muss synchron bleiben.

## Umfang

- Ein eigenständiger Mod soll alle mit Vanilla vereinbaren lokalen Funktionen und Fixes abdecken. Das schließt Funktionen ein, die dafür umgebaut werden müssen. Beim Flächenabriss wäre zu prüfen, ob sich die Auswahl zuverlässig über gewöhnliche Vanilla-Abrissbefehle ausführen lässt.
- Alle Spielmodi und Oberflächen gehören zum Umfang, einschließlich Einzelspieler, Kampagnen, Trails, Multiplayer, Hauptmenü, Editor und Workshop. Auch rein lokale Funktionen außerhalb des Multiplayers werden berücksichtigt.
- Sinnvolle lokale Verbesserungen aus Fixes und Script Extender gehören ebenfalls zum Umfang. Sie werden eigenständig nachgebildet. Beide Komponenten dienen ausschließlich als Referenz.
- Der Mod muss ohne APIShared und SerpsMods funktionieren und den gemeinsamen Betrieb mit beiden ausschließen.
- Der Mod läuft direkt mit BepInEx ohne Script Extender. Mitspieler brauchen keine Zusatzsoftware.

## Bestandsaufnahme

Das [Feature-Inventar mit Quellen und Prüffällen](./VanillaMultiplayer-Inventar.md) erfasst alle 51 Einträge der vier Client-Kategorien von BugfixesAndQoL, zusätzliche Unterfunktionen, lokale Teile von Hostoptionen und weitere Mods. 33 Einträge erscheinen lokal umsetzbar, 6 benötigen einen Nachweis über Vanilla-Befehle, 9 sind technisch offen, 2 nur teilweise nutzbar und einer setzt Fixes voraus. Die Zahlen beziehen sich ausschließlich auf diese 51 Einträge. Sie sind keine Anzahl bestätigter Funktionen.

Weitere Kandidaten sind Baupläne, Zuschaueranzeigen, die Beliebtheitsmaske, Shift-Reparaturen und Teile der Aufstellungsvorschau. Die Abschnitte zu Fixes und Script Extender erfassen unter anderem die Ballistengrafik, KI-Meldungen, den Werbebildschirm, lokale Tempowahl und Editoraktionen. Übernommen werden nur die nachweislich lokalen Anteile.

## Technische Ausgangslage

Die Kamerabewegung mit Modifikatortasten nutzt MonoMod aus BepInEx. Für Lebensbalken und den Kamerasprung per Mittelklick müssen die heutigen Zugriffe auf Script Extender und APIShared ersetzt werden. Die Lobbytrennung des Extenders entfällt bei einer Installation ohne Extender. Ein vollständiger Spieltest mit einem Vanilla-Mitspieler steht aus.

## Persönliche Einstellungen

- Was in den ursprünglichen Mods standardmäßig aktiv ist, bleibt bei bestätigter Vanilla-Kompatibilität fest aktiv. Dafür gibt es keinen eigenen Schalter.
- Für standardmäßig deaktivierte Funktionen und persönliche Werte genügt eine einfache lokale BepInEx-Konfigurationsdatei. Ein eigenes Einstellungsmenü entfällt.
- Maßgeblich sind die Standardwerte der Mods. Beispiele für eigenständige Werte sind Alt+H für Lebensbalken und 25 % für die Lautstärke der arabischen Leerlaufgeräusche.

## Inkompatible Installationen

Erkennt BepInEx den Script Extender, APIShared oder SerpsMods, überspringt es den neuen Mod und schreibt einen Fehler ins Log. Die übrigen Plugins und Einstellungen bleiben unverändert. Spieler verwalten die Installation selbst. Es gibt weder eine zusätzliche Warnung im Spiel noch eine automatische Umschaltung.

## Auslieferung

Es gibt genau ein Komplettpaket mit BepInEx und dem Mod für eine frische Spielinstallation. Spieler entpacken es ins Spielverzeichnis. Auch Updates sollen persönliche Konfigurationswerte erhalten.

## Vorgeschlagene Umsetzung

1. **Eigenständigen Start prüfen.** Ein minimales BepInEx-Plugin gegen die echten Spiel-Assemblies bauen. Abhängigkeiten und Startverhalten in sauberer Umgebung und bei jedem der drei Konflikte kontrollieren. Die bestehenden Mods bleiben unverändert.
2. **Lokale Grundlagen bereitstellen.** Einstellungen, Sprachtexte, Spielmodus, Eingaben, Lade- und Menüwechsel ohne Extender prüfen. Zuerst eine Kamerafunktion und eine HUD-Anzeige als repräsentative Fälle durch den vollständigen Ablauf führen.
3. **Lokale Funktionen übertragen.** Anzeige, Ton, Lobby, Listen, Minikarte und persönliche Bedienung nach Inventar bearbeiten. Vor jedem nativen Eingriff den vollständigen betroffenen Vanilla-Pfad untersuchen. Leistungseingriffe nur nach Ergebnisvergleich übernehmen.
4. **Befehle einzeln prüfen.** Mit Shift-Reparatur und Warenversand beginnen, die bereits reguläre Spielaktionen aufrufen. Danach Linien, Abriss, Bau, automatische Lieferungen und Aufstellungen nach Zieltyp untersuchen. Keine eigenen Netzwerkpakete, keine einseitige Änderung der Spielwelt und keine Pflichtdaten im Spielstand. Abgelehnte oder teilweise ausgeführte Befehle dürfen sich nicht verdoppeln.
5. **Kontextabhängige Funktionen abgrenzen.** Baupläne und Statistik nur mit zulässiger Sicht, Mod-Inhalte ohne Vanilla-Gegenstück getrennt ausweisen. Lokale Autosaves, Trail-Korrekturen, Editorfunktionen und Workshop-Bedienung jeweils im passenden Kontext prüfen. Bei einem Moduswechsel dürfen lokale Sonderfälle keine Multiplayer-Regeln verändern.
6. **Paket abnehmen.** Für jeden Eintrag Ergebnis und Grenzen dokumentieren. Genau ein ZIP mit BepInEx, Mod und nötigen Begleitdateien prüfen. Die manuelle Testliste deckt auch die umgebauten Funktionen ab.

## Prüfung und Übergabe

Codex prüft den Code, baut und kontrolliert das Komplettpaket und liefert eine konkrete manuelle Testliste. Der Nutzer führt die echten Multiplayer-Tests selbst durch. Bis deren Ergebnisse vorliegen, bleibt die Multiplayer-Kompatibilität praktisch unbestätigt.

### Vorgeschlagener Testablauf

Auf einem PC läuft das Komplettpaket, auf dem anderen das unveränderte Spiel ohne BepInEx, APIShared oder Testmod. Beide übernehmen abwechselnd die Hostrolle. In beiden Richtungen werden Lobbybeitritt, Bereitmachen, Spielstart und eine laufende Partie mit Bauen, Kämpfen und den umgebauten Komfortfunktionen geprüft. Beide Spieler vergleichen die Ergebnisse der Befehle und achten auf Abbrüche oder Desyncs.

### Spielstände mit und ohne Mod

Die Testliste umfasst das Neuladen bei gleicher Installation und beide Wechselrichtungen. Spielstände müssen ohne modabhängige Pflichtdaten auskommen.

- Eine gemischte Partie speichern und mit zwei unveränderten Vanilla-Installationen fortsetzen.
- Eine Vanilla-Partie speichern und mit dem Komplettpaket auf einem der beiden PCs fortsetzen.

Bei jedem Test nach dem Laden die Simulation weiterlaufen lassen, laufende Vanilla-Aufträge mit einem Kontrolllauf vergleichen und neue Befehle auf beiden PCs prüfen. Persönliche Einstellungen bleiben lokal.
