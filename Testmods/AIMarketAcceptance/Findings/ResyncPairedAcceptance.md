# Gemeinsame Resync-Abnahme auf zwei Rechnern

Stand: 12.12.2026. Dies ist ein auszuführender Abnahmeablauf. Ein vorhandener
Hostprozess, ein lokaler Komponentenlauf oder zwei simulierte Peers ersetzen die
folgenden Versuche nicht.

## Vorbereitung

1. Zwei echte Steam-Teilnehmer mit getrennten angemeldeten Spielinstanzen verwenden.
   Kein Mehrfachstart unter derselben Identität und kein erfundener Client.
2. Auf beiden Rechnern bei geschlossenem Spiel dieselben ausgewählten Pakete und
   Einstellungen bereitstellen: Script Extender, das zu prüfende APIShared-Paar aus
   Plugin und Bootstrap-Patcher, Deposit Restoration, MakeDesync und den
   `/devdiag`-Build des Handelsfixes. Paket- und Native-DLL-Hashes festhalten.
   Die aktuellen Mindestversionen stehen in den jeweiligen Manifesten; MakeDesyncs
   private Deposit-Bindung verlangt derzeit Deposit Restoration 0.3.1.
3. Eine private Partie mit Host, menschlichem Client und mindestens einer wirtschaftlich
   aktiven KI starten. Beide Logs müssen echtes Multiplayer mit beiden menschlichen
   Identitäten und übereinstimmender Partie bestätigen. Lokale Sitzungsnummern dürfen
   verschieden sein. Erforderliche Feature- und Resync-Datensatzregistrierungen müssen
   vor dem ersten MP-Lobby-Abgleich abgeschlossen sein.
4. Eine eigene MP-Spielstandkopie mit übermauerten Stein- und Eisenvorkommen verwenden
   (bestehender Deposit-Testfall `test_stone`). Der Client-Lord muss volle Gesundheit
   und mindestens zwei Lebenspunkte haben. Kampf, Bauarbeiten und andere absichtliche
   Zustandsänderungen während des Versuchs unterlassen. Keine normalen Saves überschreiben.
5. Für die Marktprüfung zusätzlich einen **echten** Fünferauftrag mit gelieferter und
   verbrauchter Einzelware nachweisen: nativer Rest4, ursprüngliches Paket5,
   Liefergutschrift1 und Bestand0. Ausreichend Gold und den tatsächlich aktiven nativen
   Rekrutierungspfad bestätigen; freie Bauern allein beweisen diesen Pfad nicht.
   Die Einzelspieler-Save-Fixture ist keine bereits bestätigte MP-Fixture.

Die folgenden Kürzel betätigt der Nutzer selbst am Client. Eine Agentenübernahme
der globalen Tastatur erfordert eine gesonderte ausdrückliche Freigabe. Der bisherige
Hintergrundrunner automatisiert nur eine lokale Instanz; er besitzt keinen geprüften
Remote-Installations-, Lobby-Beitritts- oder Zwei-Rechner-Startweg.

## Native Teilreparaturen und Datenübertragung

| Versuch | Ausführung auf dem Client | Erforderliches Ergebnis auf beiden Peers |
| --- | --- | --- |
| Gleiche private Historien | `Strg+Umschalt+F9` genau einmal. | MakeDesync zieht beim Client-Lord einen Lebenspunkt ab. Vanilla repariert diese Einheitenabweichung. Start und Abschluss erscheinen auf beiden Peers; Lord-Identität und volle Gesundheit werden wiederhergestellt. Bei unveränderten Datensätzen: `requestedRecords=0`, `transferredBytes=0`. |
| Abweichende Vorkommenshistorie | Mit einer unveränderten Kopie derselben Ausgangspartie beginnen; `Strg+Umschalt+F10` genau einmal. | Zusätzlich zur Lebenspunktabweichung fehlt ein privater Eintrag unter einer lebenden Mauer beim Client. Die Hosthistorie wird übertragen und übernommen. Ist Deposit Restoration der einzige registrierte Datensatz, erwartet der Client `requestedRecords=1`, `transferredBytes=320804`. Sonst die tatsächlich registrierten Datensätze und übertragenen Größen auswerten. |
| Wiederholte Reparatur | Nach vollständigem Abschluss des ersten F9-Versuchs denselben F9-Versuch in der laufenden Partie wiederholen. Keine neue Reparatur während einer laufenden anfordern. | Zwei getrennte Start-/Abschlusspaare ohne verlorene Aktivierung, übernommene alte Anfragen oder doppelte Abschlüsse. Die native Reparaturkennung und die gemeinsame Partie zuordnen, nicht allein lokale Uhrzeit oder Sitzungsnummer. |
| Ergebnis der Historie im Spiel | Nach abgeschlossenem F9 beziehungsweise F10 die betreffenden Mauern durch normale synchronisierte Spielbefehle entfernen. | Beide Peers legen dieselben ursprünglichen Stein-/Eisenkacheln frei. Neu gebaute und wieder entfernte Mauern funktionieren weiterhin gleich. |

F9 und F10 sind **keine Vollreparatur-Auslöser**: Beide verursachen dieselbe native
Einheitenabweichung; F10 verändert zusätzlich private Moddaten. Ein größerer
privater Datensatz oder ein langer Resync beweist keine vollständige native
Kachel-/Gebäude-/Spielerreparatur.

## Markt- und Abschlussgrenzen

Die externe MakeDesync-Sonde kopiert die nativen Kaufzellen und privaten
Gutschriften unmittelbar vor und nach den Markt-Callbacks bei `Started` und
`Completed`. Die Beobachter laufen beiderseits der Marktregistrierung mit
Ordnung −100 unter dem Engine-Monitor und führen keine Käufe oder Schreibzugriffe aus.

- Je Callbackgrenze müssen beide Logs `pendingUnchanged=True` und
  `creditsUnchanged=True` ausweisen. Vanilla darf zwischen den beiden Grenzen
  Spielerrecords vom Host übernehmen. Erst danach wird der vorbereitete Hostbestand
  vor dem frühen `Completed`-Beobachter veröffentlicht.
- Bei `Started` sind die Writer anschließend gesperrt. Bei `Completed` werden die
  zugelassenen Writer wieder aktiv. Rest 4 darf durch die Callbacks weder auf 5
  steigen noch auf 0 fallen.
- In der vorbereiteten Partie muss `stage=start` auf beiden Peers mindestens eine
  passende Teilgutschrift zeigen. Für denselben Reparaturversuch muss `stage=complete`
  auf beiden Peers `pass=True`, positive `partialBefore`, `partialAfter` und
  `retainedFromStart` liefern. Die erwarteten `partialSlots` müssen denselben
  Spieler und dieselbe Ware bezeichnen, berechnet als `Spieler * Goods + Ware`.
  Der Probe-Eintrag setzt das ursprüngliche Paket 5, nativen Rest 4,
  Liefergutschrift 1 und Bestand 0 voraus.
- Nach Freigabe den tatsächlichen Kauf der verbleibenden vier Waren getrennt
  beobachten. Ein später neu eröffneter Auftrag zählt nicht als Nachweis des
  fortgesetzten Fünferauftrags.
- Am frühen Abschlussbeobachter muss die Deposit-Historie bereits übernommen und
  gegen die reparierte Karte gefiltert sein. Der späte Beobachter bestätigt die
  wieder aktivierten Deposit-Writer. Host und Client protokollieren SHA-256 ihrer
  endgültigen Historie plus Kartengröße; die Werte müssen übereinstimmen.

Ein lokaler Lauf mit `COMPONENT_ONLY`, `nativeChoresExecuted=False` oder
`dataTransportExecuted=False` prüft diese Besitzerlogik nur als Komponente. Er
erfüllt keinen der nativen oder Zwei-Rechner-Abnahmepunkte dieses Dokuments.

## Weitere verpflichtende Fälle und derzeitige Blocker

| Fall | Voraussetzung und Abnahmeregel |
| --- | --- |
| Tatsächliche native Vollreparatur | Noch kein geprüfter automatischer Auslöser vorhanden. Vor Durchführung einen eng begrenzten, vollständig auditierten Auslöser im separaten Testmod ergänzen. Native Reparaturrecords müssen die tatsächlich betroffenen Kategorien belegen. Derselbe Daten-/Markt-/Abschlussvergleich wie oben gilt; F10 allein erfüllt diesen Fall nicht. |
| Erfasste Kachel ist nach Reparatur keine Mauer mehr | Benötigt eine kontrollierte native Rasterabweichung mit nachgewiesener Hostfassung ohne Mauer und einer tatsächlich ausgeführten Kachelreparatur. Der alte private Eintrag muss danach auf beiden Peers null sein. Keine ungeprüften Rasterwrites oder willkürlichen IDs verwenden. Dieser Stimulus ist im vorhandenen MakeDesync nicht implementiert. |
| Anbieterfehler | Vor Lobbybeitritt auf beiden Peers denselben begrenzten Testdatensatz registrieren: Schema1, maximal ein Byte; Capture liefert ein konstantes Byte; der Client wirft in Prepare absichtlich, der Host bereitet regulär vor. Der eigene Commitzähler bleibt0. Beide Peers müssen die gemeinsame Welt terminal sperren; keine `Completed`-Meldung und keine wieder aktivierten Writer. Der Testanbieter gehört ausschließlich in den externen Testmod und ist gegenwärtig noch nicht vorhanden. |
| Abbruch/Teilnehmerverlust | In einem separaten Wegwerfversuch den Client während einer nachgewiesenen laufenden Übertragung manuell trennen. Host muss den Teilnehmerwechsel erkennen und darf den nativen Abschluss nicht durch eine synthetische Bestätigung freigeben. Keine erfolgreiche Abschlussmeldung auf dem überlebenden Peer. Dieser Fall ersetzt den Anbieterfehlertest nicht. |

## Nachweise und Ergebnisentscheidung

Paarlauf 224 vom 13. Dezember 2026 erreichte auf beiden PCs das gleiche
KI-Profil, die aktive Mission und das synchronisierte Startbudget.
Der Host bestätigte die Test-Waffenkammer und löste den nativen
Verbündeten-Transfer über einen Speer aus. Anschließend beobachteten beide Seiten
einen erfolgreichen nativen Speerkauf vor Freigabe des Vierer-Restkaufs.
Der Test endete beim Nachweis des Teilauftrags vor der angeforderten
Reparatur. Kaufmenge, Gold, physischer Speerbestand und die zugeordnete
Auftragsquelle waren in diesem Lauf noch nicht im Fehlerpfad erfasst.
Die Testbeobachtung gibt diese Werte beim nächsten vorzeitigen Kauf aus.
Lauf 225 protokollierte anschließend auf beiden PCs denselben nativen Kauf.
Die KI hatte bereits 1979 Gold. Der Kauf von vier Speeren für 80 Gold erhöhte
den Bestand auf fünf. Ein Speer war als Geschenk verbucht. Die Fixture hatte
noch keine Rekrutierung beobachtet. `0x40597` war direkt vor dem Kauf im
zugehörigen privaten Tracker gespeichert. Der Lauf endete vor dem Resync.
Die Testwelt hält das rekrutierungsfähige Budget bis zum Reparaturabschluss
jetzt auf beiden Peers begrenzt und berücksichtigt dabei auch vorgemerktes
Gold. Die Testbegrenzung endet mit der Freigabe des Vierer-Kaufs.

In Lauf 226 wurde der geschenkte Speer verbraucht. Auf beiden PCs protokollierte
die Sonde auf Tick 6616 am Anfang und am Ende derselben echten Reparatur
denselben Auftragsdatensatz `94:40597:40D62:33:5:4:1:0`. Der Client hatte seinen
Teilnachweis nach 63 Sekunden erreicht und löste die Einheitenreparatur aus.
Der Host-Schritt war nach 60 Sekunden abgelaufen. Dadurch fehlte die Freigabe
für den tatsächlichen Kauf der vier offenen Speere. Der Paarlauf verlangt
nun den Teilnachweis des Hosts und des Clients vor der Reparatur und lässt
beiden dafür dasselbe Zeitfenster.

Lauf 227 bestand die vollständige Abnahme des Vierer-Restkaufs. Beide Peers
bestätigten Einheit 160, dieselbe Quelle und den Stand `5/4/1/0` vor dem
Start. Auf Tick 6416 blieb der Datensatz `94:40597:40D62:33:5:4:1:0`
an beiden Reparaturgrenzen gleich. Beide Peers beendeten diese native
Reparatur mit 20 übereinstimmenden Provider-Records und 0 übertragenen
Bytes. Nach gemeinsamer Budgetfreigabe bestätigten beide Peers auf Tick
10754 denselben nativen Kauf von vier Speeren, mit vier verbuchten Waren
und dem passenden Goldabzug. Dieser Lauf belegt die Fortsetzung eines
übereinstimmenden Marktauftrags über die native Reparatur hinweg.

Pro Versuch beide BepInEx-Logs und die zugehörigen nativen Reparaturaufnahmen sichern.
Mindestens `MAKE_DESYNC_READY`, `MAKE_DESYNC_ARMED`, `MAKE_DESYNC_APPLIED`,
`MAKE_DESYNC_RESYNC_STARTED`, `MAKE_DESYNC_RESYNC_COMPLETED` und
`RESYNC_DATA_COMPLETED` derselben Partie zuordnen. Empfang/Versand allein sind
kein Ausführungsnachweis. Falsche Identitäten, fehlende Marker, ausgelassene
Callbacks oder unbestätigte native Kategorien ergeben **BLOCKED/FAIL**, kein PASS.

Ein terminaler Fehlertest besteht nur mit dokumentiertem Stillstand der Simulation,
ausbleibendem Abschluss und gesperrten Schreibern auf beiden Peers. Ein abgestürzter
Prozess oder ein Timeout des Prüfskripts allein bestätigt diese Semantik nicht.
Eigene Saves, temporäre Testpakete und Einstellungen anschließend wiederherstellen
und anhand des vorherigen Inventars prüfen. Historische Logs bleiben unverändert.
