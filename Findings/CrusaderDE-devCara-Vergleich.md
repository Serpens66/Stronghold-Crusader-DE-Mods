# CrusaderDE-devCara und SerpsMods im Vergleich

**26.12.2026 · Lokaler Quellvergleich · UcpDE 0.23.2 Beta**

**Empfehlung für SerpsMods** – Die vorhandenen Systeme für Befehle, Wege, Wirtschaft und Spielstände behalten. UcpDE lohnt sich vor allem für drei Ideen, die sich in bestehende Abläufe integrieren lassen. Die KI könnte ihren Einkauf an der Zahl der Werkstätten ausrichten, Raubziele nach Lordprofil auswählen und zivile Schäden selbstständig reparieren. Den schnellsten Nutzen für Spieler sehe ich bei rotierenden Sicherungen und den Editorwerkzeugen.

Wer UcpDE separat ausprobieren will, sollte mit einem **eigenen Einzelspielerprofil und allen 144 Funktionsschaltern auf aus** beginnen. Dann jeweils eine Ergänzung erproben. Schon die Werkseinstellungen greifen in mehrere SerpsMods-Bereiche ein. Ein deaktivierter SerpsMods-Schalter kann einen bereits installierten Hook weiterhin belegt lassen. Deshalb zuerst auf der UcpDE-Seite abwählen. Die Reihenfolge der Plugins ist keine verlässliche Auswahl der besseren Umsetzung.

## Wegweiser

[Werkseinstellungen](#standard) · [Technische Überschneidungen](#technik) · [133 optionale Schalter](#register) · [27 weitere Projekte](#projekte) · [Prioritäten](#prioritaeten)

- [1. KI-Handel und Warenhilfe](#k1)
- [2. Burgwirtschaft, Bau und Reparatur](#k2)
- [3. KI-Profile, Verteidigung und Angriffe](#k3)
- [4. Tore, Wege und Einheitenbefehle](#k4)
- [5. Belagerung, Geschütze und Tunnel](#k5)
- [6. Bauen, Vorschau und Gelände](#k6)
- [7. Jagd, Produktion, neue Waren und Limits](#k7)
- [8. Missionsstart, Spielstände, Editor und Anzeige](#k8)

Die Zahlen in den Tabellen führen zur Detailbewertung. **Prüffälle und Kombinationen sind Vorschläge.** Wo die Projekte schon zusammenarbeiten, ist der vorhandene Aufrufweg angegeben. Die Schalterbezeichnungen stammen aus UcpDE. Serp steht jeweils für den genannten Mod im Pack.

## Was hier verglichen wird

- [Fremdprojekt](<../../Fremde Mods/CrusaderDE-devCara/README.md>) auf `main`, Commit `64cfe60b6893b1e10feb6304f1e0ff8ec9c73c1b`, sauber, lokal acht Commits hinter dem gespeicherten origin/main. Kein Update des fremden Arbeitsbaums. Die Links dorthin setzen die lokale Ordnerstruktur voraus.
- SerpsMods auf `develop`, Basis `9d8360f999e7faf0a817b6160d4621c011351753`. Paketumfang anhand der [Payload](../SerpsMods/Payload/BepInEx/plugins/) und der jeweiligen Entwicklungsquellen, darunter BugfixesAndQoL 1.0.279, Pathfinding 0.1.43, ExtraFeatures und ImprovedHunters. Der Vergleich gilt für den Quellstand. Eine bestimmte Steam-Auslieferung oder die aktuell gespeicherten persönlichen Einstellungen können abweichen.
- **Prüftiefe** – Alle 28 Pluginprojekte auf oberster Ebene inventarisiert und alle 144 Konfigurationsschlüssel unten zugeordnet. Bei den zentralen Überschneidungen sind Konfiguration, Registrierung, Entscheidungslogik und Gegenstück im Pack verglichen. Bei Randfunktionen stützt sich die Einordnung auf Manifest und Funktionsbeschreibung. „Ergänzung“ bedeutet, dass im überprüften Paket kein gleichwertiges Angebot erkennbar war. Es ist keine Kompatibilitätszusage.
- **Bewertung** – Vorrang haben im Pack ein klar begrenzter Eingriff, Spieler- und Hostkontrolle, Anschluss an andere Mods, Verhalten bei Laden und nachvollziehbare Fehlerbehandlung. Bei taktischer Vielfalt, Bedienkomfort und neuen Spielregeln zählt der zusätzliche Nutzen. Keine eigenen Spiel- oder Leistungsmessungen, kein Build, kein vollständiger Maschinencode-Audit. Adressen unten vergleichen deklarierte Modziele. Es werden keine neuen Aussagen über intern ungesichertes Spielverhalten vorausgesetzt.

<a id="standard"></a>

## Die elf standardmäßig eingeschalteten Funktionen

Quellen sind der [Katalog](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/patches.json>), der [Einstieg](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Plugin.cs>) und die [Versionshinweise](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/release/RELEASE_NOTES_0.23.2.md>). Die Projektübersicht nennt noch 145/10. Die ältere deutsche Anleitung beschreibt APIShared als optional. Pluginattribut und Manifest verlangen inzwischen APIShared ab 0.84.1. Vorhandene Konfigurationen können durch die Umstellung alter Schlüsselnamen andere Werte behalten.

| UcpDE ab Werk an | Entscheidung bei vorhandenem Pack | Begründung | Details |
|---|---|---| --- |
| `ai_demolish_eco` | Aus, BugfixesAndQoL verwenden | UcpDE beendet den Notverkauf am Einstieg für alle Kategorien. Der Pack besitzt hier bereits eine schaltbare Notabrissregel. | [2.1](#k21) |
| `ai_demolish_walls` | Ebenfalls aus | Der separate Schutz nur für Befestigungen ist die feinere UCP-Alternative für Spieler, die Wirtschaftsspielraum lassen wollen. Bei wirksamem Komplettstopp entfällt der zusätzliche Nutzen innerhalb dieser Routine. | [2.1](#k21) |
| `ai_access` | Aus, Pack bevorzugen | UCP überspringt einen Abrisszweig. Serp untersucht Zugang, Bergfried und Verbindungen. Damit lässt sich eine vorübergehende Blockade von dauerhaft unbrauchbarer Lage unterscheiden. | [2.2](#k22) |
| `ai_rebuild` | Aus, Pack bevorzugen | UCP räumt mehrere Hindernistypen. Serp begrenzt die Turmruinen-Entfernung auf passende eigene Ruinen und behandelt Überbaukonflikte gesondert. Vorteil bei sich überschneidenden Burgen. | [2.3](#k23) |
| `ai_nosleep` | Aus, Pack bevorzugen | Der UCP-Hook löscht elf feste Einträge. Serps Richtlinie prüft den aktiven Planer und führt 21 Gebäudetypen namentlich. UCP hat den engeren Umfang, falls bewusst nur eine Teilmenge gewünscht ist. | [2.1](#k21) |
| `ai_rebuild_walls` | Separater Versuch | Senkt die Schwelle für beschädigte Mauern von 12 auf 1. Seit 0.23 separat schaltbar. Ergänzt die Ruinenbehandlung, berührt die Reparaturregeln von ExtraFeatures. Ressourcenverbrauch bei Dauerbeschuss mitprüfen. | [2.3](#k23) · [2.4](#k24) |
| `ai_tethers` | Optional für sparsame KI | Unterbindet ein automatisches Zusatzjoch. Serps Behandlung vorplatzierter Betriebe und die Steinablage lösen andere Probleme. Bei langen Transportwegen könnte ein zusätzliches Joch nützlich sein. | [2.6](#k26) |
| `ai_towerengines` | Interessant für große AIVs | Zehn statt fünf Plätze je Geräteart. UCP verwaltet Plätze 6–10 separat samt Speicherung und Wiedererkennung vorhandener Geräte. Serps Platzierung auf besetzten Türmen löst keine Kapazitätsfrage. | [5.2](#k52) |
| `ai_recruitstate_initialtimer` | Nur als Balanceoption | Frühere Rekrutierung durch Schwelle 200 statt 4800. Verändert die Eröffnung und den Zeitpunkt, zu dem Gold für Gebäude fehlt. Starttruppen in StartConditions wären nur eine einmalige Ausstattung. | [3.1](#k31) |
| `ai_assaultswitch` | Situationsabhängig | Bindet die KI beim laufenden Angriff stärker an ihren Gegner. Serps Engage-Korrektur behandelt erreichbare Teilziele. Zieltreue ist für koordinierte Angriffe attraktiv, bei blockiertem Gegner kann Flexibilität besser sein. | [3.4](#k34) |
| `ai_resources_rebuy_flour` | Einzeln erproben | Verkürzt die Wartezeit bei fehlendem Mehl von 36 auf 2. Serps Marktkorrektur behandelt die noch offene Menge. Früheres Bestellen kann auch vor einer ohnehin anstehenden Mühlenlieferung Geld verbrauchen. | [1.3](#k13) |

Damit würde ich **fünf der elf Vorgaben wegen direkter Überschneidung abwählen**. Die übrigen sechs sind einzeln zu bewertende Regeländerungen. Die Zahl fünf ist eine Empfehlung und keine Zählung kollidierender Hookstellen.

<a id="technik"></a>

## Wie sich die technischen Ansätze unterscheiden

UcpDE bindet in `Plugin.Awake` die Schalter unter `[Functions]`, startet einige API- und UI-Teile direkt und wartet in einem eigenen Thread auf die Spielbibliothek. Von 144 Einträgen enthalten **85** mindestens einen Byte-Eingriff oder Hook, **2** ausschließlich SE-Werte und **57** keines dieser Felder mit Eingriffen. Gerade die letzte Gruppe enthält umfangreichen C#-Code. Ein leeres Patch-Array sagt wenig über die Wirkung aus.

In `Plugin.Anwenden` werden die erwarteten Live-Bytes einer Funktion vor den Schreibvorgängen verglichen. Eine Abweichung überspringt die Gruppe. Eine explizit abgelehnte Registrierung ebenfalls. Das ist bei vielen unabhängig wählbaren Kleinfunktionen praktisch. Die Grenzen sind im Code sichtbar.

- `Anmelden` lässt bei fehlender Reflexionsmethode oder Ausnahme die Anwendung ohne Registrierung zu. Bei einer regulären Konfliktantwort bricht es ab. Beide Fälle im Log unterscheiden.
- Die Vorprüfung erfasst die deklarierten Stellen. Für manche Funktionen folgen C#-Initialisierung und Rückrufbindung erst nach der Meldung `applied`. Bei anderen erfolgt die UI-Anmeldung schon vorher. Auch `queued` zählt zum Gesamtwert. Dieser Zähler belegt keine funktionierende Spielwirkung.
- Serps [NativePatchGuard](../Shared/Runtime/Native/NativePatchGuard.cs) bietet zusätzlich die Kontrolle veröffentlichter Spannen. Für gemeinsam benötigte Entscheidungen sind die bereits verwendeten APIShared-Dienste günstiger. Zwei Verbraucher können allerdings auch ganz ohne Bytekonflikt denselben Wert oder Auftrag beeinflussen.
- UCP nutzt [VersionedSaveData](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Spielstand.cs>) beispielsweise für Geräteplätze, Außenposten und Lieferregeln. Der Helfer protokolliert Anmeldefehler. Pro Funktion bleibt zu klären, was beim Fehlen des Eintrags geschieht. Bei [Turmgeraete.cs](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Turmgeraete.cs>) ist die Übernahme vorhandener Geräte besonders wertvoll.

### Belegte Schnittpunkte im Quellcode

Installierte CrusaderDE.dll, [CURRENT.json](../_inspect/CrusaderDE-Native-Baseline/CURRENT.json) und Manifest stimmen beim SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` überein. Auch die MD5 der Datei entspricht der Angabe im UCP-Katalog. Die folgenden RVAs bezeichnen ausschließlich den Vergleich der beiden Quellstände. Tatsächliche Installation, Reihenfolge und Live-Bytes wurden nicht gemessen.

| UCP-Schalter | Gegenstelle im Pack | Konsequenz |
|---|---|---|
| `ai_demolish_eco`, `ai_rebuild` | [Notabriss](../BugfixesAndQoL/src/AI/Economy/AIEmergencyDemolitionNativeContract.cs) bei `0x2D810`, [Turmruinen](../BugfixesAndQoL/src/AI/Fixes/AITowerRuinRepairFix.cs) bei `0x5D055` | Gleiche Einstiege bzw. Prüfstelle. Bei der Turmruine fällt mit der UCP-Gruppe auch deren zusätzliche Hindernisauswahl weg. |
| `ai_defense` | [Verteidiger](../BugfixesAndQoL/src/AI/Fixes/AiDefensePatrolNativeDefinition.cs) ab `0x40C97` über 15 Bytes | UCP beginnt bei `0x40C9F` innerhalb dieser Spanne. Das Aussparen des nachfolgenden APIShared-Vergleichs allein genügt hier nicht. |
| `ai_attackwave` | [Mauerziel](../BugfixesAndQoL/src/AI/Fixes/AiWallTargetingFix.cs) bei `0x10ECC3` | Dieselbe Reservierungsentscheidung. Für zusätzliche Angriffswellen die taktische Regel vom Freigeben eines Mauerstücks trennen. |
| `ai_improved_resource_purchase` | [Markt](../BugfixesAndQoL/src/AI/Market/MarketDemandSites.cs) bei `0x2A4D0` und `0x2A4F4` | Der Start von Rohstoffkauf folgt erst nach erfolgreicher Patchgruppe. Bei Ablehnung fehlt gerade die interessante Mengenlogik. |
| `o_firemen_spread` | [Brandziel](../BugfixesAndQoL/src/Buildings/WaterboyNativeDefinition.cs) bei `0xB8F40` | Beide wollen den Zielentscheid steuern. Nur einen Rechner einsetzen. |
| `o_gatehouse_capture_fix` | [Toreroberung](../BugfixesAndQoL/src/GatehouseLivingCapture/NativeDefinition.cs) ab `0xB7540` über 18 Bytes | UCP beginnt bei `0xB7549`. Zusätzlich enthält die Gruppe eine eigene Lordgewichtung. |
| `o_siege_tower_dock` | [Diagonales Andocken](../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeTowerDock.cs) bei `0x181E30` | Gleicher Funktionseinstieg. Auch bei logisch abgeschalteter Option die Installation prüfen. |
| `ai_lord_hunt` | [Leiterregistrierung](../Pathfinding/src/UnitCommands/Ladders/NativeLadderHooks.cs) bei `0x3C7B1`, `0x3C805`, `0x3C839` | UCP schreibt je fünf Bytes innerhalb von je 13 als `Observe` registrierten Bytes. Pathfinding beobachtet hier, es ist kein zweiter Schreibzugriff belegt. Ein gemeinsamer Betrieb muss diese Erwartung klären. |

Die letzten beiden Fälle fehlen in der [Kompatibilitätsliste des Autors](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/README.md#L313>). Dort werden außerdem `ai_demolish_walls`, `ai_access`, `ai_keep_stores`, `ai_running_units` und `u_assassins_shortcut` als Konfliktfälle genannt. Ein gemeinsamer Lauf mit BugfixesAndQoL 1.0.246, Pathfinding 0.1.17 und APIShared 0.84.1 blieb laut Autor fünf Spielminuten mit Standardwerten und 30 mit fast allen Funktionen ohne Absturz. Mit Vorgaben blieben drei UCP-Funktionen aus. Der Autor hat die Einzelwirkungen dabei ausdrücklich offengelassen. Für 0.23.2 gibt es laut Versionshinweisen keine MP-Abnahme.

<a id="k1"></a>

## 1. KI-Handel und Warenhilfe

[Auslöser](#k11) · [Mengenformel](#k12) · [Konflikte](#k13) · [Rechenbeispiel](#k14) · [Kombinationsvorschlag](#k15) · [Verkauf](#k16) · [Bündnishilfe](#k17)

**Kurzurteil** – UcpDE erkennt anhand der Gebäude, wie viel eine Wirtschaft ungefähr braucht. SerpsMods verfolgt, welcher Teil einer konkreten Bestellung noch offen ist. Ich würde mit Mehl beginnen, den errechneten Zielbestand direkt vor dem Kauf erneut prüfen und die bestehende Zuordnung von Bau-, Waffen- und Munitionsbedarf erhalten. Die beiden heutigen Eingriffe für Weizen und Hopfen belegen dieselben Stellen.

<a id="k11"></a>

### 1.1 Was löst einen Kauf aus?

Die entscheidende Trennung ist die zwischen **Bedarf anmelden**, **offene Menge korrigieren** und **bezahlen**. Wer bei null Mehl die Produktion schneller starten möchte, ändert die erste Entscheidung. Wer Doppelkäufe nach einer Lieferung verhindert, braucht die zweite. Wer bei einer benutzerdefinierten Rekrutierung fehlendes Material zum Marktpreis mitbezahlt, löst die dritte Aufgabe. Für SerpsMods sind alle drei sinnvoll.

| Weg | Auslöser | Ergebnis |
|---|---|---|
| Bisheriger Mangelnachkauf | Aktivierte Mangelprüfung und länger leerer Bestand. Zähler über 36 für Holz, Eisen, Mehl, über 72 für Hopfen. Die Zähler zählen Prüfungen | Bei leerem Bestellfeld fünf Holz oder je zwei Eisen, Mehl bzw. Hopfen |
| Bisheriger AIC-Kauf | Der Lord unterschreitet eine konfigurierte Warenschwelle | Für Weizen und Hopfen wie für mehrere Nahrungsmittel ein Paket der Größe `buy_food_amount`. Eine erneute Zuweisung kann die bisherige Menge ersetzen |
| UCP · `ai_improved_resource_purchase` | Anzahl stehender Verbraucher, Gold und Bestand | Erhöht bei Bedarf die offene Menge für sechs Waren. Schalter ab Werk aus |
| Serp · `EnableAiMarketOverbuyFix` | Beobachtete Bestellung, danach Bestandsänderungen und nächste Marktentscheidung | Korrigiert ausschließlich nachweisbar zugeordnete offene Wünsche. Hostoption ab Werk an |
| Serp · `EnableAiProcurement` | Konkreter Auftrag mit angepassten Kosten, gültiger Markt und tatsächlicher Bezahlvorgang | Im dokumentierten APIShared-Vertrag ab 0.118.1 wird für fehlendes Material Gold reserviert. Es geht direkt in den Auftrag, ohne Lagerzugang und ohne offenen Marktauftrag |

Belege im [Audit der Bestellungen und Prioritäten](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_ECONOMY_OBSERVATION.md), [Serp-Marktvertrag](../BugfixesAndQoL/docs/AiMarketNativeContract.md) und [Zahlungsvertrag](../APIShared/docs/PURCHASE_COSTS.md). Die direkte Beschaffung bei angepassten Kosten ist kein allgemeiner Versorger für Bäckereien. Sie löst auch keine abgebrochene Vorprüfung, die den Bezahlvorgang nie erreicht.

<a id="k12"></a>

### 1.2 Die Mengenregel von UcpDE

[Rohstoffkauf](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Rohstoffkauf.cs>) zählt je Spieler Gebäude nach Typ, Eigentümer und Zustand. Ein stehender Betrieb zählt auch dann, wenn ihm Personal fehlt oder er pausiert. Es fließen weder die letzten Produktionsmengen noch Lieferungen auf dem Weg ein. Der erste Termin wird um sieben Takte pro Spielernummer versetzt. Danach prüft UCP je KI standardmäßig alle 80 Takte. Für alle im selben Takt fälligen und ausreichend reichen KIs wird einmal gemeinsam gezählt. Der nächste Takt kann eine neue Zählung auslösen.

| Ware | Grundzahl N | Faktor F | Wirkung der Voreinstellung |
|---|---|---:|---|
| Holz | Bogner und Drechsler | 1 | Andere Holzverwendungen wie Burgbau haben eigene Bedarfe |
| Eisen | Schmiede und Rüstungsschmiede | 1 | Die konkrete Produktwahl wird nicht gewichtet |
| Mehl | Bäckereien | 1 oder 0,5 | Schon eine stehende Mühle halbiert beide Werte, weitere ändern den Faktor nicht |
| Weizen | Mühlen mal drei | 1,5 | Eine Mühle entspricht 4,5 gewichteten Verbrauchern |
| Hopfen | Brauereien | 1,5 | Eigenanbau wird nicht gesondert abgezogen |
| Bier | Gasthäuser | 1 | Nur bei aktivem Bierkauf und keiner einzigen Brauerei |

Für den gewichteten Bedarf **B = N × F** gelten folgende Schritte.

1. Bei weniger als 200 Gold oder ohne Verbraucher entsteht aus dieser Prüfung kein neuer Wunsch.
2. Erst bei **Lager < 0,5 × B** auslösen. Gleichheit reicht nicht. Die Schwelle wird nicht auf ganze Stück gerundet.
3. **Ziel = runden(0,8 × B)**. Bei einer exakten Hälfte rundet der Code von null weg. **Bedarf = Ziel − Lager**.
4. Nur eine positive Menge oberhalb des bisherigen Wunsches eintragen. Im Ergebnis steht das Maximum der beiden Mengen. Die bisherige Menge wird weder addiert noch bei sinkendem Bedarf von dieser Routine zurückgenommen.

| Beispiel | Schwelle | Ziel | Lager | Neuer Bedarf bei leerem Bestellfeld |
|---|---:|---:|---:|---:|
| 2 Bäckereien ohne Mühle | 1 | 2 | 0 | 2 Mehl |
| 10 Bäckereien ohne Mühle | 5 | 8 | 3 | 5 Mehl |
| Dieselben mit einer Mühle | 2,5 | 4 | 3 | 0 Mehl |
| 1 Bäckerei mit Mühle | 0,25 | 0 | 0 | 0 Mehl trotz unterschrittener Schwelle |
| 3 Mühlen | 6,75 | 11 | 2 | 9 Weizen |
| 8 Brauereien | 6 | 10 | 3 | 7 Hopfen |
| 10 Bogner und 5 Drechsler | 7,5 | 12 | 2 | 10 Holz |
| 5 Schmiede und 5 Rüstungsschmiede | 5 | 8 | 5 | 0 Eisen |

Die einzelne Bäckerei ist ein nützlicher Grenzfall. Mit eigener Mühle ergibt 0,8 × 0,5 nur 0,4. Wer für kleine Burgen immer eine Notlieferung erlauben will, muss dafür bewusst ein Minimum von einem Stück wählen. Das wäre eine Änderung der UCP-Regel.

Alle Werte unter `[BetterPurchase]` sind konfigurierbar. `MinGold=200` ist eine Eintrittsbedingung. Bei genau 200 darf die KI Wünsche für mehrere Waren gleichzeitig anmelden. Eine verbleibende Reserve ist damit nicht gewährleistet. `BuyBelow=0.5` und `FillUpTo=0.8` bestimmen den Abstand der beiden Grenzen. Hinzu kommen `FlourFactorWithMill=0.5`, `WheatHopsFactor=1.5`, `MillCountsAs=3`, `AleWithoutBrewery=true`, `IntervalSeconds=2` und die Protokollierung `Log=true`.

**Sonderfall zusätzliche Waren.** Bei der ersten Taktverarbeitung versucht UCP, in [AiPurchases](<../../Fremde Mods/CrusaderDE-devCara/xCara_Core/src/AiPurchases.cs>) die Mengenfunktion zu setzen. Für registrierte Zwischenwaren wie Wachs und Rohhaut gilt Faktor eins. Core ermittelt Verbraucher, Markt, Preis und zulässige Kaufmenge und führt den Kauf im eigenen Prüfzyklus aus. Serps Nachweis einer offenen Grundspielbestellung kann diese Transaktionen nicht allein aus der ähnlichen Formel ableiten. Für Überschussberichte getrennt erfassen.

<a id="k13"></a>

### 1.3 Welche Regeln UCP ersetzt und welche Serp schützen muss

Der Katalog überspringt bei `0x2AD99` den Mangelnachkauf und ersetzt die Schreibstellen für Weizen und Hopfen bei `0x2A4D0` und `0x2A4F4`. Damit entfällt auch der Nutzen von `ai_resources_rebuy_flour`, `ai_resources_rebuy_wood` und `ai_resources_rebuy_iron` in diesem Pfad. Diese drei Optionen allein verkürzen nur Wartezeiten. Äpfel, Käse und Brot sind von den drei Eingriffen nicht betroffen. Die UCP-Regel kann beispielsweise bei einer KI ohne Mühle auf Weizenkauf verzichten, auch wenn der Lordautor einen Weizenvorrat wünscht.

Serp beobachtet über [MarketDemandSites](<../BugfixesAndQoL/src/AI/Market/MarketDemandSites.cs>) und [MarketPendingDemandFix](<../BugfixesAndQoL/src/AI/Market/MarketPendingDemandFix.cs>) 22 native Erzeugerstellen und bindet erkannte zusätzliche Fixes-Anforderungen ein. Gerade die beiden AIC-Stellen werden dafür benötigt. Die UCP-Patchgruppe parallel einzuschalten kann deshalb bereits an der Vorprüfung scheitern. Selbst bei getrennten Schreibstellen bliebe das Problem der Herkunft. Ein größerer Fremdwunsch kann die Zuordnung ungültig machen, ein gleich großer fremder Schreibvorgang kann ununterscheidbar bleiben. Die Zahl im Bestellfeld allein verrät ihren Zweck nicht.

| Regel in [MarketDemandTarget](<../BugfixesAndQoL/src/AI/Market/MarketDemandTarget.cs>) | Beispiel | Richtige Behandlung |
|---|---|---|
| Feste Menge | Fünf Schwerter bestellt, fünf geliefert, drei gleich ausgerüstet | Null nachkaufen. Verbrauch hebt eine bestätigte Lieferung nicht wieder auf |
| Bauziel | Dem Bau fehlen acht Holz. Noch vor Baubeginn werden weitere zwei verbraucht | Fehlmenge für den noch offenen Bau neu bestimmen. Den vorhandenen Holzaufschlag separat erhalten. Ein bereits erreichtes Ziel bleibt beendet |
| Automatische Munition | Ein leeres Gerät fordert Stein an und erhält anderweitig Munition | Herkunft und Gerätezustand erneut prüfen. Kein pauschales Zehnerpaket für jede Steinbestellung |
| **Vorschlag für Werkstätten** | Eine Mühle wird gebaut, während Mehl bestellt ist | Mit der neuen Produktionslage das Ziel neu berechnen. Nur den eigenen Anteil senken oder beenden |

Die KI verarbeitet bei einem Marktdurchlauf höchstens einen erfolgreichen Kauf. Der untersuchte Normalpfad prüft unter anderem Nahrung, Weizen, Holz, Stein, Eisen, Pech, Hopfen, Bier und Mehl vor den Waffen. Sonderlagen wie der letzte Widerstand ändern die Auswahl. Häufige kleine Nachbestellungen können deshalb später einsortierte Waffen verzögern. Das ist eine zu messende Möglichkeit. Die Häufigkeit im Spiel ist hier offen.

<a id="k14"></a>

### 1.4 Beispiel einer vermeidbaren Überbestellung

Zehn Bäckereien ohne Mühle, Ziel acht, Anfangsbestand drei. Es kommt vor dem Kauf eine Lieferung an. Jede Tabellenzeile ist ein eigener Ausgang desselben Versuchs. Angenommen sind genügend Gold und Lagerplatz sowie kein weiterer Schreiber. Die letzte Spalte zeigt den Vorschlag für Serp.

| Bestand beim Kauf | Ursprünglicher Wunsch | UCP allein kauft | Bestand danach | Serp mit aktivem Werkstattziel kauft |
|---:|---:|---:|---:|---:|
| 3 | 5 | 5 | 8 | 5 |
| 4 | 5 | 5 | 9 | 4 |
| 5 | 5 | 5 | 10 | 3 |
| 7 | 5 | 5 | 12 | 1 |
| 8 | 5 | 5 | 13 | 0 |
| 12 | 5 | 5 | 17 | 0 |

UCP steigt bei ausreichendem Bestand aus und lässt den alten Wunsch stehen. Die [Kaufentscheidung](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_MARKET_LIFECYCLE.md) übernimmt die gespeicherte Menge. Deshalb können bei sieben Einheiten Mehl noch fünf gekauft werden. Das ist ein aus dem Code abgeleiteter Ablauf, keine gemessene Partie.

**Warum überhaupt noch eins kaufen?** Das ist eine bewusste Auswahl der Strategie. Eine begonnene Auffüllung läuft bis zum Ziel acht. Ohne aktive Auffüllung lösen sieben Mehl gar nichts aus. Wer möglichst wenig Gold binden will, kann stattdessen schon ab Erreichen der unteren Schwelle abbrechen. Für die erste Umsetzung würde ich die begonnene Auffüllung abschließen, damit sich die Anzahl kleiner Marktbesuche begrenzen lässt.

<a id="k15"></a>

### 1.5 Integration in die bestehende Marktentscheidung

**Empfehlung** – Den Überkaufschutz eigenständig aktiviert lassen. Eine zusätzliche Hostoption für Werkstattbedarf zunächst ausschalten. Erst bei ausdrücklicher Aktivierung die neue Planung in den vorhandenen Ablauf integrieren.

1. **Bedarf je Ware und KI getrennt führen.** Neben dem bisherigen Herkunftsnachweis vermerken, ob eine Auffüllung läuft und welches Ziel sie trägt. Ein Bauwunsch muss auch nach dem Ende der Auffüllung identifizierbar bleiben. Eine vierte Berechnungsart allein reicht nicht aus, wenn dabei die bisherige Herkunft überschrieben wird.
2. **Am bisherigen Entscheidungspunkt aktualisieren.** Vor der Kaufentscheidung in `BeforeDecision` die bisherige Korrektur ausführen. Für Werkstätten die aktuelle Verbraucherzahl und den Bestand lesen. Nur bei unterschrittener Schwelle neu starten. Ein laufendes Ziel endet bei Erfüllung, fehlenden Verbrauchern oder abgeschalteter Regel. Vorhandene Gebäudeereignisse auf vollständige Abdeckung prüfen, bevor eine eigene periodische Vollzählung vorgesehen wird.
3. **Nur bekannte, gemeinsam nutzbare Mengen zusammenführen.** Braucht der Bau 18 und die Werkstatt sechs frei verfügbare Holz, zunächst 18 anfordern. Nach acht gelieferten Holz den Bau nach seiner bisherigen Kostenregel bewerten und das Werkstattziel aus dem Bestand neu berechnen. Nach tatsächlichem Verbrauch neu disponieren. Reserviertes Material, separate direkte Zahlungen und zweckgebundene Lieferungen nicht pauschal als frei verfügbar annehmen.
4. **Schreibrecht begrenzen.** Eine unbekannte offene Menge unverändert lassen. Wenn die zusammengeführte Menge durch einen erkannten anderen Auftrag ersetzt wird, beide Nachweise neu beurteilen. Bei einer abgelehnten Transaktion keinen Eingang gutschreiben. Nach erfolgreicher Ausführung eigene Käufe von echten Fremdlieferungen unterscheiden. Dasselbe Stück darf weder zweimal bestellt noch zweimal gutgeschrieben werden.
5. **Speichern und Wiederherstellen.** Bei Lager sieben unterscheidet nur die Information „Auffüllung läuft“ zwischen null und eins. Diese Entscheidung muss bei Laden und Resync erhalten bleiben. Bestehende Spielstände ohne Zusatzdaten beginnen ohne angenommene Werkstattbestellung. Pausiertes Laden und direktes erneutes Speichern dürfen keine neue Bestellung erzeugen.

| Wahl | Wirkung | Wann sinnvoll |
|---|---|---|
| Bisherige Planung | Serps Korrektur bleibt wie heute. Keine neue Nachfrage | Standard und Vergleichsbasis |
| Ergänzend | Autorenvorgaben und nachgewiesene Pakete bleiben gültig. Werkstätten melden zusätzlichen Fehlbestand an | Erste Wahl für eigene Lords. Große bewusst konfigurierte AIC-Pakete bleiben möglich |
| Dynamisch | Nur die ausgewählten Werkstatt- und AIC-Wünsche durch skalierende Ziele ersetzen | Für große Wirtschaften oder gezielt neu abgestimmte Profile. Bau, Rekrutierung und Sonderfälle bleiben separat |

Als Ausgangspunkt 0,5 und 0,8 übernehmen, je Ware schaltbar. Für **zusätzliche** Käufe zunächst eine echte Goldreserve von 200 erproben. Bei 230 Gold und zehn Gold je Stück darf der Zusatzanteil höchstens drei Stück kosten. Einen schon bestehenden Bauauftrag dadurch nicht kürzen. Den effektiven Marktpreis einschließlich aktiver Preisregeln verwenden. Bei einer Überschneidung mit der Verkaufsreserve nur den zusätzlichen Zielbestand begrenzen. Waffenwartezeit, Produktionsstillstand, Goldverbrauch und kurzfristige Rückverkäufe zusammen auswerten.

**Eigene Produktion verfeinern.** Zuerst UCP als reproduzierbare Referenz verwenden. Dann die Zahl versorgter Betriebe berücksichtigen. Bei 20 Bäckereien ohne Mühle ist das UCP-Ziel 16, mit einer wie mit acht Mühlen acht. Eine Alternative senkt den Zusatzbedarf schrittweise nach nutzbarer Mahlleistung und verfügbarem Weizen. Ebenso bei Bier die Zahl der Gasthäuser und nutzbaren Brauereien vergleichen. Ein mangels Rohstoff wartender Bäcker bleibt Verbraucher. Eine absichtlich stillgelegte Werkstatt ist anders zu behandeln. Ohne gemessene Liefer- und Verarbeitungsraten wäre eine exakte neue Faktorentabelle Scheingenauigkeit.

<a id="k16"></a>

### 1.6 Verkaufsgrenzen, Stein und Marktpreise

`ai_storage_max` greift über [KiLager](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiLager.cs>) bei ausgewählten Rohstoffen und Waffen in die Verkaufsreserve ein. Im Normalfall kommen zu einem lordabhängigen Höchstwert ein AIC-Anteil und die offene Bestellung hinzu. Bei geringer Beliebtheit gelten andere Regeln, bei bestimmten Notlagen oder aktivem Komplettverkauf bleibt UCP außen vor. Die angegebene Höchstzahl ist also keine starre Lagergrenze. Stein gehört nicht zu dieser Liste.

Serps [AiStoneReserveFix](<../BugfixesAndQoL/src/AI/Fixes/AiStoneReserveFix.cs>) berücksichtigt den noch ausstehenden Burgbau. Der Schutz vor Verkauf über den tatsächlichen Bestand begrenzt die Ausführung. [ExtraFeaturesRuntime.MarketPriceMultipliers](<../ExtraFeatures/src/ExtraFeaturesRuntime.MarketPriceMultipliers.cs>) beeinflusst wiederum den Preis. **Alle drei Entscheidungen behalten.** Eine individualisierte Obergrenze für beispielsweise Hopfen ergänzt sie sinnvoll. Das Werkstattziel darf sich dabei nicht selbst hochrechnen, indem seine eigene offene Menge erst die Verkaufsreserve und diese anschließend wieder das Kaufziel erhöht.

**Prüffall** – Eine Brauerei fällt aus, Hopfen ist bestellt und der Lord gerät in Geldnot. Gewünschte Ergebnisse sind eine neu bewertete Zusatzmenge, weiterhin mögliche Notverkäufe und keine Pendelbewegung zwischen Zukauf und sofortigem Verkauf. Parallel prüfen, ob der Stein für den teuersten noch geplanten Turm verschont bleibt.

<a id="k17"></a>

### 1.7 Lieferungen unter Verbündeten

**Fester Tribut oder Auffüllen.** [Verbuendete](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Verbuendete.cs>) erfasst den abgeschickten Auftrag und wiederholt ihn monatlich, quartalsweise oder jährlich. Der nächste Termin wird vor dem Versuch gesetzt. Ein nicht ausführbarer Termin wird damit übersprungen. Eine konfigurierte Abgabe vermindert die Wiederholungsmenge aufgerundet. Bei elf Stück und zehn Prozent werden neun zur Übertragung angefragt. Die erste Lieferung bleibt unverändert. [AutoSendPolicy](<../BugfixesAndQoL/src/AutoSend/AutoSendPolicy.cs>) kennt Senderreserve, Mindest- und Höchstbestand beim Empfänger sowie Intervalle von 1 bis 300 Spielsekunden. [AutoSendSaveCodec](<../BugfixesAndQoL/src/AutoSend/AutoSendSaveCodec.cs>) erhält die Regeln. Für eine laufende Notversorgung ist Serp besser, für einen festen Vertrag UCP.

**Kombination** – Pro Sender, Empfänger und Ware einen Modus wählen. Termin, Reserve und tatsächliche Ausführungsmenge im selben Regelwerk führen. Wiederholungen dürfen keine neue Regel durch ihre eigene Lieferung erzeugen. Einen ausgefallenen Termin standardmäßig verfallen lassen. Gegenprobe mit vollem Lager, anschließend freiem Lager, Bündniswechsel und Laden kurz vor dem Termin. Keine aufgestauten Doppellieferungen.

**KI-Hilfe** – [KiWaren](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiWaren.cs>) sucht bei unbezahlbarem Wunsch einen ruhigen Verbündeten mit Überschuss und ohne eigenen offenen Bedarf derselben Ware. Die Warenliste lässt Hopfen, Weizen und Bier aus. Nahrung kommt erst unter fünf Versorgungstagen infrage. Geprüft wird der Preis des ganzen Wunsches. Auch wer sich einen Teil leisten könnte, kann daher Hilfe bekommen. Nach der ersten erfolgreichen Warenhilfe endet die Warensuche für diesen Empfänger im Durchlauf. Bedrohte arme KIs können auch Gold bekommen. Nach erfolgreichem Senden reduziert UCP selbst das Wunschfeld. Serp beobachtet ebenfalls Wareneingänge. Damit entstehen zwei Stellen, die dieselbe Hilfe verrechnen könnten. Ob die aktuelle Kombination doppelt verrechnet oder die Zuordnung verwirft, hängt vom konkreten Ablauf ab. Für eine Integration nur die tatsächlich übertragene Menge einmal der Marktlogik melden. Bei fünf bestellten und drei angekommenen Stück bleiben bei einem festen Paket zwei offen, auch wenn sofort eines verbraucht wird.

[Verbuendetenhilfe](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Verbuendetenhilfe.cs>) bietet außerdem militärischen Entsatz. Dafür muss ein Lord überhaupt verfügbar sein. Eine gerade entsandte Armee darf nicht gleichzeitig einer neuen Angriffswelle zugerechnet und umgelenkt werden. Den Hilfsauftrag nur durch seinen eigenen Auslöser beenden. Im Pack ist das eine zusätzliche KI-Strategie, keine weitere AutoSend-Einstellung.

<a id="k2"></a>

## 2. Burgwirtschaft, Bau und Reparatur

<a id="k21"></a>

### 2.1 Notabriss, Wohnhäuser und Produktionsstillstand

**Geldnot.** `ai_demolish_eco` beendet die Abrissroutine unmittelbar. `ai_demolish_walls` überspringt darin den Teil für Befestigungen. [AIEmergencyDemolitionDispatch](<../BugfixesAndQoL/src/AI/Economy/AIEmergencyDemolitionDispatch.cs>) lässt abhängig vom Schalter den konkreten Abriss aus und kann bei einer fehlgeschlagenen Entscheidung das Original aufrufen. Der aufrufende Notfallablauf bleibt bestehen. Wer die gesamte Wirtschaft vor Panikabriss schützen will, hat mit Serp bereits die gewünschte Regel. Für Spieler, die in Geldnot den Verkauf eines Betriebs akzeptieren, aber keine Bresche in der Mauer wollen, bietet UCP die präzisere Variante.

**Integration** – Ein Auswahlfeld „normal / nur Befestigungen schützen / gesamten Notabriss verhindern“ innerhalb des vorhandenen Serp-Einstiegs. Den Abriss einer echten Ruine, eine vom Spieler veranlasste Löschung und einen geplanten Überbau ausnehmen. Vergleich mit demselben mittellosen Lord, einer stillgelegten Werkstatt und intakter Außenmauer. Dabei auch prüfen, ob der Lord nach neuem Geldeingang wieder regulär handelt.

**Wohnraum.** `ai_housing_delete` und Serps [AIEconomyProtectionHook](<../BugfixesAndQoL/src/AI/Economy/AIEconomyProtectionHook.cs>) überschneiden sich beim Schutz bewohnbarer Hütten. UCP kann zusätzlich unter fünf freien Wohnplätzen nachbauen oder bei weniger als acht wartenden Bauern am Feuer. Der erste Wert misst Wohnraum, der zweite verfügbare Arbeitskräfte. Nach einer großen Rekrutierung kann die zweite Regel trotz vieler freier Betten anschlagen. ExtraFeatures verändert die Kapazität am Lagerfeuer, `o_shfy_peasantspawnrate` den Zuzug. Keine dieser Größen ist ein direkter Ersatz für freie Wohnplätze.

**Entscheidung** – Schutz und Wachstum getrennt konfigurieren. Als Standard die Reserve freier Plätze verwenden, den Lagerfeuermodus nur als Alternative anbieten. Dessen Schwelle muss zur eingestellten Kapazität passen. Bei maximal fünf wartenden Bauern wäre ein Ziel von acht unerreichbar. Messgrößen sind zusätzliche Hütten, ungenutzte Betten und Wartezeit bis zur ersten besetzten Werkstatt.

**Stillstand.** `ai_nosleep` setzt elf Einträge nach der Rohstoffprüfung zurück. [AIResourceShortageSleepPolicy](<../BugfixesAndQoL/src/AI/Economy/AIResourceShortageSleepPolicy.cs>) prüft Spieler und aktiven Planer und umfasst 21 benannte Typen einschließlich Rohstoffgewinnung und Versorgung. Der breitere Schutz ist im Pack leichter mit anderen Einstellungen abzustimmen. Für eine möglichst enge Änderung wäre die Auswahl „nur Verarbeiter“ nützlich. Eine stillstehende Bäckerei mit fehlendem Mehl muss als Nachfrage zählen, eine absichtlich deaktivierte Produktion darf daraus keinen Kaufzwang ableiten. Vor und nach einer Mehllieferung deshalb Arbeitsstatus und Einkauf separat vergleichen.

<a id="k22"></a>

### 2.2 Zugang, eingeschlossene Gebäude und Lager

UCP bietet drei verschiedene Entscheidungen. `ai_access` überspringt einen Abrisszweig, `ai_demolish_trapped` schützt eingeschlossene Gebäude an anderer Stelle, `ai_keep_stores` nimmt Kornspeicher und Waffenkammern gezielt aus. Das kann eine absichtlich ungewöhnliche Burg erhalten. Eine unbrauchbare Werkstatt bleibt bei einer pauschalen Ausnahme allerdings ebenfalls stehen.

[AIBuildingTemporaryAccessClassifier](<../BugfixesAndQoL/src/AI/Economy/AIBuildingTemporaryAccessClassifier.cs>) prüft Eigentümer, Gebäudeeingang, Bergfried und Verbindungen. [AiStableAccessRuntime](<../BugfixesAndQoL/src/AI/Economy/AiStableAccessRuntime.cs>) behandelt Ställe gesondert. [AIPreplacedBuildingFixRuntime](<../BugfixesAndQoL/src/AI/Prebuilt/AIPreplacedBuildingFixRuntime.cs>) berücksichtigt bereits auf der Karte vorhandene Hindernisse und freundliche Tore. **Serp ist für vorübergehende Blockaden die bessere Grundlage.** Eine UCP-artige dauerhafte Ausnahme würde ich nur für ausdrücklich gewählte Gebäudeklassen anbieten.

**Beispiel** – Zwei Kornspeicher haben zunächst keinen Weg. Beim ersten wurde nur die Tür überbaut, beim zweiten ist die gesamte Insel getrennt. Zunächst mit der Idee aus [Tueren](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Tueren.cs>) einen alternativen Eingang suchen, danach den Weg erneut bewerten. Der erste Speicher kann wieder funktionieren. Beim zweiten entscheidet eine bewusste Erhaltungsregel. Ein fehlgeschlagener Datenzugriff ist kein Beweis dauerhafter Unerreichbarkeit.

<a id="k23"></a>

### 2.3 Überbau, Ruinen und niedrige Mauern

`ai_rebuild` erweitert die Menge räumbarer Hindernisse um Ruinen, Steinbruchplattformen und Geräteplätze. [AITowerRuinRepairFix](<../BugfixesAndQoL/src/AI/Fixes/AITowerRuinRepairFix.cs>) konzentriert sich auf die zum Turm passende eigene Ruine. [BetterAIOverbuildPolicy](<../BugfixesAndQoL/src/AI/Fixes/BetterAIOverbuildPolicy.cs>) und [BetterAIOverbuildConflictState](<../BugfixesAndQoL/src/AI/Fixes/BetterAIOverbuildConflictState.cs>) schützen wichtige Gebäude, reservierte Bereiche und erkennen wiederholte Abriss-/Aufbaukonflikte. Für überlappende Burgen ist diese Unterscheidung wichtiger als die Zahl der räumbaren Typen.

**Kombination** – Serps Eigentums-, Plan- und Konfliktprüfung vor jede zusätzliche Ausnahme stellen. Eine eigene aufgegebene Plattform am geplanten Turmplatz darf anders behandelt werden als ein benutzter Geräteplatz des Nachbarn. Beim zweiten Lord darf selbst bei identischem Gebäudetyp kein fremder Besitz allein wegen eines Planeintrags verschwinden. Darum keine pauschale Vereinigung der Typenlisten.

`ai_rebuild_walls` ist seit UCP 0.23 separat. Die Schwelle eins statt zwölf bezieht viel niedriger verbliebene Mauerteile ein. [AIDefenseRepairRuntime](<../ExtraFeatures/src/AIDefenseRepairRuntime.cs>) und [EnemyProximityPolicy](<../ExtraFeatures/src/EnemyProximityPolicy.cs>) betreffen unter anderem Bauverzögerung und Gefahr. Die UCP-Schwelle als Merkmal eines Kandidaten behandeln. Erst danach über Zeitpunkt, Gegnernähe und Budget entscheiden. An einer gerade geschlagenen Bresche darf eine aktive Bausperre nicht durch die niedrigere Schwelle unterlaufen werden.

<a id="k24"></a>

### 2.4 KI-Reparatur von Wirtschaftsgebäuden

[AiRepair](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/AiRepair.cs>) sortiert nach relativem Schaden, bei Gleichstand nach Gebäudenummer. Voreinstellungen sind 60 Spielsekunden Abstand, mindestens 20 Prozent Schaden, mehr als 2.000 Gold und 15 Kacheln Feindabstand. Brennende Gebäude scheiden aus. Ist der erste Kandidat gesperrt oder zu teuer, kommt der nächste an die Reihe. Der Mod kann fehlendes Holz und Stein kaufen. Bei diesem Zukauf prüft er das Restgold. Die Eingangsschwelle allein garantiert bei einer Reparatur aus vorhandenem Material keine durchgehende Restreserve.

**Vorteil UCP** – Auch eine noch stehende, schwer beschädigte Mühle kann berücksichtigt werden. **Vorteil Serp** – Für Verteidigungsbauten sind in [AIDefenseRepairRuntime.SaveData](<../ExtraFeatures/src/AIDefenseRepairRuntime.SaveData.cs>) und [AIDefenseRepairRuntime.Resync](<../ExtraFeatures/src/AIDefenseRepairRuntime.Resync.cs>) bereits eigene Zustände vorgesehen. Ein allgemeiner zweiter Reparaturdurchlauf sollte diese Schutzfristen nicht umgehen.

**Vorschlag** – Zunächst nur zivile Gebäude mit vorhandenem Material reparieren. Preis aus derselben Quelle wie beim Spieler beziehen, Goldreserve nach allen Kosten prüfen und maximal einen Erfolg pro Intervall erlauben. Eine spätere Beschaffung darf nur einem Auftrag zugeordnet sein. Beispiel mit Turm, brennender Mühle und zwei gleich beschädigten Bäckereien. Ist die erste Bäckerei in Feindnähe, darf nur die zweite bezahlt werden. Laden unmittelbar vor dem Termin muss denselben Kandidaten ergeben.

<a id="k25"></a>

### 2.5 Einzelreparatur und Shift-Sammelreparatur

[Reparatur](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Reparatur.cs>) ergänzt im Einzelspieler über das Gebäudepanel einen Knopf für beschädigte eigene Gebäude ohne regulären Reparaturknopf. Beim Ausführen werden Identität, Besitz, Zustand und Vorrat geprüft. Holz und Stein gehen in die Reparatur, Gold wird nach bestätigter Reparatur abgezogen. Der Name `o_repair_all_buildings` meint hier die Auswahl reparierbarer Gebäudetypen. Ein Klick repariert ein Gebäude.

[BuildingRepairHudRuntime](<../ExtraFeatures/src/BuildingRepairHudRuntime.cs>) unterstützt auch Eisen und Pech, [ShiftRepairAllBuildingsHook](<../BugfixesAndQoL/src/Buildings/ShiftRepairAllBuildingsHook.cs>) setzt beim ausgewählten Gebäude an und versucht weitere berechtigte Reparaturen. **Serp gewinnt für das Pack** durch gemeinsame UI und das Zusammenspiel mit individuellen Baupreisen. Von UCP lohnt sich die unmittelbare Kostendarstellung am Knopf, sofern der Platz reicht. Bei zwei beschädigten Pechgebäuden und nur einmal ausreichendem Pech muss die Auswahl zuerst repariert werden. Bei einem Besitzerwechsel zwischen Klick und Ausführung darf niemand für das fremde Gebäude zahlen.

<a id="k26"></a>

### 2.6 Steinbrüche, Transport und Ochsenjoche

`ai_tethers` schaltet ein automatisches Zusatzjoch ab. [OxTethers](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/OxTethers.cs>) bietet eine eigene dynamische Verteilung nach Steinbrüchen und Steinlast, mit Obergrenzen und Entfernung überschüssiger Joche nach Verlust eines Bruchs. Eine vorberechnete Antwort wird bei veränderter Anzahl freier Gebäudeplätze verworfen. Serp hat mit [QuarryPileTargetSelectionPolicy](<../BugfixesAndQoL/src/Buildings/QuarryPileTargetSelectionPolicy.cs>), [QuarryKeepCenterPolicy](<../BugfixesAndQoL/src/Buildings/QuarryKeepCenterPolicy.cs>) und [QuarryLayout](<../BugfixesAndQoL/src/AreaConstruction/QuarryLayout.cs>) andere Stellschrauben. Sie beeinflussen Ablage und Anordnung. [AiStoneReserveFix](<../BugfixesAndQoL/src/AI/Fixes/AiStoneReserveFix.cs>) entscheidet, wie viel Stein für den Bau bleiben soll.

**Kombination** – Zuerst eine sinnvolle Ablage bestimmen, dann den Transportbedarf beobachten. Bei zwei Brüchen neben dem Lager kann das zusätzliche Joch unnötig sein. Beim entfernten dritten Bruch kann es den Rückstau abbauen. Die dynamische Variante ist für Karten mit stark verschiedenen Wegen interessanter. Einen automatischen Abriss erst nach gesonderter Prüfung von Zuordnung und laufender Lieferung zulassen. Je Variante gelieferten Stein, wartenden Stein und gebundene Arbeiter vergleichen. Eine hohe Zahl von Jochen allein belegt keinen guten Durchsatz.

<a id="k27"></a>

### 2.7 Feuerwehr und erneute Entzündung

[Feuerwehr](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Feuerwehr.cs>) übernimmt zunächst den regulären Zielvorschlag. Gibt es einen Brand, vergleicht UCP weitere erreichbare Teambrände. Als Kosten dienen die größere der beiden Achsendifferenzen und standardmäßig zwölf Kacheln Zuschlag je bereits anreisendem Helfer. Mehr als 40 Kacheln zusätzlich zum nächsten Brand sind ausgeschlossen. Bestehende Ziele werden über Gebäudenummer und globale Identität zugeordnet.

**Beispiel** – Ein Feuer ist fünf Kacheln entfernt, ein Helfer ist unterwegs. Seine Wertung ist 17. Ein unbesetztes Feuer in 15 Kacheln gewinnt. Bei 20 Kacheln kann der zweite Helfer denselben nahen Brand wählen. [WaterboyReservationLedger](<../BugfixesAndQoL/src/Buildings/WaterboyReservationLedger.cs>) verwaltet dagegen Ansprüche je Spieler und Gebäude beziehungsweise Verbund. [WaterboyTargetReservationRuntime](<../BugfixesAndQoL/src/Buildings/WaterboyTargetReservationRuntime.cs>) erlaubt die Ablösung eines noch laufenden Helfers durch einen näheren und schützt laufendes Löschen.

**Entscheidung** – Serps Reservierung ist bei vielen gleichzeitigen Bränden besser vorhersagbar. UCP bietet eine nützliche Begrenzung sehr langer Umwege. Den Umweg als optionale Grenze unter noch freien Zielen verwenden. Eine zweite Kraft für denselben Brand nur als ausdrücklich gewünschte Regel zulassen. Verbundbrand, einzelne Farm und verbündeten Helfer getrennt prüfen. `o_firecooldown` verändert dagegen die Wiederentzündung von 2.000 auf 4.000 Zähleinheiten. Das ist eine eigene Balanceoption, keine Verbesserung der Verteilung.

<a id="k3"></a>

## 3. KI-Profile, Verteidigung und Angriffe

<a id="k31"></a>

### 3.1 Burgwahl, Lordprofil und Startphase

Serps [AiAivSelectionCodec](<../BugfixesAndQoL/src/Lobby/AiAivSelectionCodec.cs>) und die Lobby verwalten Kandidaten, Reihenfolge und die Auswahl eigener Burgen. [CastlePlanner](../CastlePlanner/README.md) prüft Platzierung und zeigt Pläne. [xCara_CastleSettingsDE](<../../Fremde Mods/CrusaderDE-devCara/xCara_CastleSettingsDE/Plugin.cs>) ergänzt nach der tatsächlichen Burgwahl einzelne Werte aus dem zur Burg passenden Abschnitt eines eigenen Lords. [KiTaktik](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiTaktik.cs>) kann profilspezifische Regeln beziehen. Bei einer offenen Wirtschaftsburg und einer kleinen Felsenburg desselben Lords ist ein unterschiedliches Farmlimit sinnvoller als zwei vollständige Kopien desselben Lords.

**Kombination** – Serp behält Auswahl und Prüfung. Erst für den gewählten Plan werden dessen Abweichungen auf das Grundprofil gelegt. Den vollständig aufgelösten Stand je Spieler vor dem ersten KI-Entscheid festhalten. Gleicher Dateiname aus verschiedenen Quellen, zweimal derselbe Lord mit verschiedenen Plänen und ein fehlender Abschnitt sind die wichtigen Gegenproben. Bei geladenen Spielen darf eine nachträglich geänderte lokale Datei keine laufende Burg umkonfigurieren. CastleRocksDE bringt weitere Bauelemente mit. In der Vorschau deren tatsächliche Fläche darstellen oder ausdrücklich als unbekannt kennzeichnen.

`ai_recruitstate_initialtimer` verschiebt die Anfangsschwelle von 4.800 auf 200. [KiRekruten](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiRekruten.cs>) kann Verteidigung, Angriff, Ausfall und Raub gewichten und eine defensive Anfangszeit vorgeben. StartConditions verteilt dagegen eine einmalige Armee. Ein Lord mit vielen Starttruppen und gleichzeitig massiv beschleunigter Rekrutierung kann früh viel Gold verbrauchen. Startarmee, Freigabezeit und Rollenanteile getrennt halten. Für einen Rush-Lord ist UCP stärker, für identische Ausgangsbedingungen StartConditions. Früheste tatsächliche Rekrutierung und verbleibendes Baugold vergleichen.

<a id="k32"></a>

### 3.2 Mauerverteidiger und Außenpatrouille

Bei einer Sollstärke von zwölf Mauerverteidigern, acht vorhandenen Verteidigern und sechs Patrouillensoldaten übersteigt die Summe das Soll. Auf der Mauer fehlen trotzdem vier. `ai_defense` führt eine zusätzliche Zählung und verschiebt die Vergleichsschwelle um den Patrouillenanteil. [AiDefensePatrolFix](<../BugfixesAndQoL/src/AI/Fixes/AiDefensePatrolFix.cs>) zählt die Rollen zum Entscheidungszeitpunkt, berücksichtigt die Ausschlüsse der Rekrutierungsquote und nutzt [AiDefensePatrolPolicy](<../BugfixesAndQoL/src/AI/Fixes/AiDefensePatrolPolicy.cs>) für den Vergleich der Burgverteidiger mit dem Soll.

**Urteil** – Bei gleicher Zählbasis führen beide Wege zur gleichen Entscheidung. Serp ist im Pack vorzuziehen, weil die Regel direkt ausdrückt, welche Gruppe nachbesetzt werden soll und die gemeinsame Quotenlogik berücksichtigt. Beide greifen in dieselbe Entscheidung ein. Eine zusätzliche Schwellenkorrektur wäre redundant. Bestehende Patrouillen bleiben erhalten. Nach vier passenden Neuzugängen muss sich die Priorität wieder ändern. Getrennt prüfen, ob Zusatzeinheiten aus anderen Quellen tatsächlich zum Soll zählen sollen.

<a id="k33"></a>

### 3.3 Verteidigerplätze, Ausfälle und Verstärkung

[AivDefenderPositionFix](<../BugfixesAndQoL/src/AI/Fixes/AivDefenderPositionFix.cs>) öffnet zuvor übersprungene Positionen der mitgelieferten Burgpläne für Pikeniere sowie europäische und arabische Schwertkämpfer. Eigene AIVs benötigen diese Importkorrektur nicht. `ai_sortie_groups_protect` lässt dagegen die arabischen Schwertkämpferpositionen fünf bis acht ohne eigene Gruppen, um laut UCP-Katalog Leibwache und Ausfälle zu schützen. Beide Maßnahmen betreffen verschiedene Phasen. Sichtbare Positionen im Plan belegen noch keine nutzbare Gruppenzuordnung.

[KiVerteidiger](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiVerteidiger.cs>) legt Startrolle und stationäres oder patrouillierendes Verhalten je Typ fest. [xCara_DefenderBalanceDE · Balance](<../../Fremde Mods/CrusaderDE-devCara/xCara_DefenderBalanceDE/src/Balance.cs>) zählt alle 100 Takte lebende Verteidiger je Posten und Klasse, verteilt freie Kräfte bis zu einer Differenz von höchstens eins und kann bedrohte Posten verstärken. Standardmäßig sollen Geber die Hälfte ihrer bisherigen Höchstbesetzung behalten. [xCara_DefenderBalanceDE · Waiting](<../../Fremde Mods/CrusaderDE-devCara/xCara_DefenderBalanceDE/src/Waiting.cs>) lässt bei noch fehlenden Türmen warten und hält die ursprünglichen Ziele für die Wiederherstellung fest.

**Kombination** – Erst importieren, dann nutzbare Positionen identifizieren, Rollenbedarf entscheiden und zuletzt freie Soldaten verteilen. Bei acht und zwei untätigen gleichartigen Verteidigern wären fünf und fünf sinnvoll. Ist der zweite Turm zerstört, muss die Verteilung dessen Verfügbarkeit berücksichtigen. Keine im Kampf gebundene Einheit für kosmetischen Gleichstand abziehen. Vor einer Übernahme der UCP-Auslassung gerade die Plätze vier bis neun mit gleichzeitig aktiver Leibwache und Ausfall vergleichen. Ein pauschaler Verzicht auf vier Plätze würde den Nutzen der Importkorrektur schmälern.

<a id="k34"></a>

### 3.4 Gegner, Alarm und Sammelplatz

[KiZielwahl](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiZielwahl.cs>) unterscheidet den Gegner eines Feldzuges vom Raubgegner, kann Provokation verlangen und eine Mindestgröße für Raubgruppen setzen. `ai_assaultswitch` hält einen laufenden Angriff beim Gegner. [KiAngriffDE](<../../Fremde Mods/CrusaderDE-devCara/KiAngriffDE/Plugin.cs>) ergänzt Angriffsprofile, Rückzug und die Gewichtung von Reserven. [KiSammeln](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiSammeln.cs>) berücksichtigt vorgezogene bemannte Befestigungen statt ausschließlich das Burginnere. Serps [AiEngagePhaseSixFixRuntime](<../BugfixesAndQoL/src/AI/Engage/AiEngagePhaseSixFixRuntime.cs>) setzt später an, wenn eine konkrete Gruppe ein Gebäude nicht erreicht.

**Urteil** – UCP ist stärker für strategische Unterschiede zwischen Lords. Serp erhält den engeren Auftrag bei lokal unbrauchbaren Zielen. Bindung an einen Gegner und Wechsel eines Gebäudes innerhalb seiner Burg sind vereinbar. Wird nur die Mühle unzugänglich, ein anderes Gebäude desselben Lords versuchen. Scheidet der Lord aus, muss die Bindung enden. Bei einem vorgeschobenen Schützenturm darf eine verlegte Sammelstelle die Armee nicht dauerhaft vom eigentlichen Angriff abhalten. Einen Rückzugsbefehl höher gewichten als einen automatischen neuen Sturmauftrag.

<a id="k35"></a>

### 3.5 Raubziele und Aufteilung der Trupps

[Serps Raid-Fix](../BugfixesAndQoL/src/AI/Raid/AiRaidRetargetFixRuntime.cs) greift bei einem unbrauchbaren Nahkampfziel ein und erhält die bisherige Priorität erreichbarer Gebäude. [KiRaub](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiRaub.cs>) erlaubt gezielt andere Prioritäten, prüft Gefahr und Angriffsmöglichkeit und kann Gruppen aufteilen. Es berücksichtigt sogar den Zielmerker von xCara_NearestRaidTargetDE. Für eine originalgetreue Korrektur gewinnt Serp, für unterscheidbare Lords UCP.

**Kombination** – Dem Lordprofil die Auswahl unter zulässigen Kandidaten überlassen. Ein Plünderer darf eine nahe Mühle vor einem weiter entfernten Waffenlager wählen. Ohne Profil gilt die bisherige Reihenfolge. Derselbe Entscheider verwirft zerstörte oder unerreichbare Ziele. Zwei unabhängige Befehlsgeber könnten einander auch dann korrigieren, wenn sie technisch verschiedene Stellen verwenden. Gegenprobe mit zwei Gruppen, einem blockierten Nahziel und Zielzerstörung beim Anmarsch.

**Dritte Variante** – [xCara_NearestRaidTargetDE · Raid](<../../Fremde Mods/CrusaderDE-devCara/xCara_NearestRaidTargetDE/src/Raid.cs>) sucht für den betreffenden Nahkampftrupp ein näher gelegenes erreichbares Gebäude des bereits gewählten Typs. So bleibt aus einem Auftrag gegen eine Getreidefarm ein Angriff auf eine Getreidefarm. [KiRaub](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiRaub.cs>) kann dagegen nach Nahrung, Industrie oder Wert priorisieren und bis zu vier Gruppen bilden. Die kleinste zulässige Gruppengröße begrenzt die Aufteilung. Eine Gruppe aus sieben Mann darf bei Minimum vier nicht in vier und drei zerfallen.

Für das Pack drei klar unterscheidbare Strategien anbieten. Erstens das bisherige Ziel bis zum tatsächlichen Fehlschlag behalten. Zweitens den Gebäudetyp erhalten und die Strecke verkürzen. Drittens das Lordprofil über Kategorie und Risiko entscheiden lassen. Im Vergleichsfall stehen eine nahe bewachte Farm, eine entfernte freie Farm und eine näher gelegene unbewachte Mühle zur Wahl. Anhand der getroffenen Wahl lässt sich der Mehrwert jeder Variante erklären. [KiTrupps](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiTrupps.cs>) verwaltet abgezweigte Gruppen außerhalb der normalen Slots. Nach dem Laden ist auch die Rückgliederung zu prüfen, nicht allein die aktuell gewählte Gebäudenummer.

<a id="k36"></a>

### 3.6 Mauerangriff, Durchbruch und untätige Angreifer

[AiWallTargetingFix](<../BugfixesAndQoL/src/AI/Fixes/AiWallTargetingFix.cs>) erlaubt mehreren Angreifern dasselbe erreichbare Mauerstück. `ai_attackwave` trifft dieselbe Sperre und kann mit `ai_wall_assault` zusätzliche Angriffsrunden steuern. [KiMauersturm](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiMauersturm.cs>) hat einen weiteren Hebel. Von 6 + N Entscheidungen sollen vier auf Mauern, zwei auf Türme oder Tore und N auf Gebäude entfallen. Bei N = 2 entspricht das als Auswahlregel 50, 25 und 25 Prozent. Fehlende Ziele verändern die tatsächlich angegriffenen Anteile.

[KiSturm](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiSturm.cs>) sucht für untätige Nahkämpfer zunächst Mauer- und danach Gebäudeziele. `ai_breach_orders` lässt bei erfolgloser erster Gruppe weitere Gruppen zum Lord versuchen. Serps [AiEngageWallFixRuntime](<../BugfixesAndQoL/src/AI/Engage/AiEngageWallFixRuntime.cs>) und [AiEngagePhaseSixMultiplayer](<../BugfixesAndQoL/src/AI/Engage/AiEngagePhaseSixMultiplayer.cs>) behandeln Wand- beziehungsweise Gebäudefehlschläge und ihre gemeinsame Auswertung. Das nützt auch einer KI ohne spezielles Profil.

**Kombination** – Reservierung nur einmal lockern. Danach die Zielklasse nach Profil wählen und bei einem nachgewiesenen Fehlschlag andere erreichbare Ziele zulassen. Einen bereits laufenden Anmarsch, ein Gefecht oder eine bewusst wartende Reserve nicht als Leerlauf werten. Gegenprobe mit einem einzigen zugänglichen Mauerstück, zwei Gruppen und einer Bresche, von der aus nur die zweite Gruppe zum Lord gelangt. Die erste darf ein Gebäude angreifen, während die zweite den Durchbruch nutzt.

<a id="k37"></a>

### 3.7 Außenposten und Wechsel nach dem Tod des Gegners

[AiOutpostRetargetFix](<../BugfixesAndQoL/src/AI/Fixes/AiOutpostRetargetFix.cs>) prüft bestehende Gruppe, Besitzer und bisheriges Ziel. Solange der Gegner nicht verloren hat und sein Lord existiert, gibt es keinen Anlass für eine Umleitung. Eine unzulässige Neuwahl wird zurückgenommen. [Aussenposten](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Aussenposten.cs>) konfiguriert Wachen, Rekrutierung und Wellen. [AussenpostenWellen](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/AussenpostenWellen.cs>) teilt Wellen nach Aufgaben wie Graben, Angriff oder Geleit, wählt bei Zielverlust neu und kann Einheiten dem Heer zuordnen. Hier liegt eine echte Überschneidung bei der Neuwahl vor.

**Entscheidung** – Serps begrenzte Korrektur für reguläre Wellen beibehalten. Für getrennte UCP-Gruppen den gültigen Gegner einmal bestimmen und danach ein aufgabengerechtes Ziel wählen. Beim Anschluss ans Heer endet die Zuständigkeit des Außenpostens. Beispiel mit zwei Wellen nach dem Tod des ersten Lords. Eine bleibt beim Außenposten, die andere ist bereits im Heer. Nur die erste darf weiterhin durch die Außenpostensteuerung umgelenkt werden.

<a id="k38"></a>

### 3.8 Ausfall, Kiting, Schilde und Ritterangriff

[xCara_SortieControlDE · Sortie](<../../Fremde Mods/CrusaderDE-devCara/xCara_SortieControlDE/src/Sortie.cs>) behandelt den Einsatz der Ausfallgruppen und deren Rückkehr. [xCara_KitingArchersDE · Kiting](<../../Fremde Mods/CrusaderDE-devCara/xCara_KitingArchersDE/src/Kiting.cs>) lässt Schützen zurückweichen oder berittene Schützen kreisen. [xCara_ShieldEscortDE · Escort](<../../Fremde Mods/CrusaderDE-devCara/xCara_ShieldEscortDE/src/Escort.cs>) ordnet Schilde den zu schützenden Truppen zu. [xCara_KnightChargeDE · Charge](<../../Fremde Mods/CrusaderDE-devCara/xCara_KnightChargeDE/src/Charge.cs>) trennt Annäherung, ersten Treffer und erneute Bereitschaft. Serps Aufstellung, Wegwahl und gemeinsames Marschtempo beantworten andere Fragen. Sie legen keinen taktischen Abstand zum Verfolger fest.

**Wo die Kombination sinnvoll ist** – Solche KI-Manöver als zeitlich begrenzte Aufträge mit einem eindeutigen Rückkehrziel führen. Beispiel mit einer Schützengruppe und vorgezogenen Schilden. Wenn die Schützen ausweichen, darf die Formationslogik sie nicht im nächsten Schritt an dieselbe gefährdete Stelle zurückschicken. Schilde brauchen weiterhin ein erreichbares Schutzziel. Bei Rittern muss nach dem ersten Treffer der Bonus verbraucht bleiben, auch wenn zwischendurch die Gruppe wechselt. Im normalen Pack würde ich diese Verhaltensänderungen wegen ihrer Kampfwirkung ausgeschaltet lassen.

<a id="k4"></a>

## 4. Tore, Wege und Einheitenbefehle

<a id="k41"></a>

### 4.1 Messpunkt, Schließzeit und Einzeltore

[GatehouseDE](<../../Fremde Mods/CrusaderDE-devCara/GatehouseDE/Plugin.cs>) setzt über APIShared getrennte Werte für Menschen und KI. Die Vorgabe von 17,5 Kacheln und 2,5 Sekunden gilt jeweils für beide. Der frühere Schalter `o_responsivegates` gehört nicht mehr zum UCP-Katalog. [ExtraFeaturesViewModel](<../ExtraFeatures/src/ExtraFeaturesViewModel.cs>) bietet vier Hostwerte, [GatehouseAutomationRuntime](<../ExtraFeatures/src/GatehouseAutomationRuntime.cs>) und [GatehouseAutomationSaveState](<../ExtraFeatures/src/GatehouseAutomationSaveState.cs>) ergänzen individuelle Regeln. [Torwege](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Torwege.cs>) und [GatehouseDistanceOriginRegistration](<../BugfixesAndQoL/src/GateRouting/GatehouseDistanceOriginRegistration.cs>) wählen für die Mittelpunktoption dieselbe Einstellung `BuildingBoundsCenter`.

**Entscheidung** – Für eine Installation ohne die restlichen Funktionen ist GatehouseDE handlich. Im Pack die vier Werte als Preset anbieten und ExtraFeatures zuständig lassen. Den Mittelpunkt separat wählen. Verändert man gleichzeitig Radius und Messpunkt, lässt sich eine vermeintlich schnellere Reaktion schlecht zuordnen. Gegenprobe mit gleichem Abstand von allen vier Seiten, je einem menschlichen und einem KI-Tor und einem einzeln deaktivierten Automatismus. Nach Laden müssen die Ausnahmen erhalten sein.

<a id="k42"></a>

### 4.2 Feindliche Durchgänge, Erreichbarkeit und Entsatz

Drei unterschiedliche Fragen dürfen nicht in einer gemeinsamen Ja/Nein-Option verschwinden.

| Frage | UCP | SerpsMods und Empfehlung |
|---|---|---|
| Darf die Route ein offenes Feindtor verwenden? | [Torwege](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Torwege.cs>) behandelt die Durchfahrt während der Kachelsuche als gesperrt. Eroberte Tore und ein Start im Tor werden besonders behandelt | [EnemyGatePathfindingPolicy](<../Pathfinding/src/GateRouting/EnemyGatePathfindingPolicy.cs>) und die Befehlsintegration beziehen Vorschau und Wegwahl ein. Serp als gemeinsame Grundlage für Lauf-, Angriffs- und Jagdwege |
| Muss das Tor wegen eines Gegners schließen? | `o_gatehouse_reachable_only` kann die Schließung verwerfen. Assassinen und erkannte Brücken sind Sonderfälle | [SynchronizedGatehouseReachabilityPolicy](<../Pathfinding/src/GateRouting/SynchronizedGatehouseReachabilityPolicy.cs>) berücksichtigt die äußeren Zugänge einer angeschlossenen Brücke. Serp für Burgen mit Graben bevorzugen |
| Darf ein Verbündeter kurzfristig durch? | [KiTore](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiTore.cs>) merkt sich für die Entsatzlogik Toridentität und Frist, greift in die Schließabfrage ein und kann öffnen | Eine begrenzte Ausnahme nur für automatisch gesteuerte Tore. Manuelle Sperre, Besitzwechsel und Ende der Hilfe müssen Vorrang haben |

**Prüffall** – Feind auf getrenntem Plateau, Verbündeter vor der Brücke und Soldat im Tor. Der Soldat muss herauskommen. Der Feind darf allein wegen seiner Nähe keinen unerwünschten Umweg für den Verbündeten erzeugen. Danach einen tatsächlich erreichbaren Angreifer hinzufügen. Eine befristete Hilfe darf das Tor nicht dauerhaft für ihn offen halten. Serps Zugbrückenschutz bei überstandenem Treffer bleibt separat. Ein zerstörtes Tor verliert jede zugehörige Ausnahme.

<a id="k43"></a>

### 4.3 Eroberung, Assassinen und Fernkampfschaden

`o_gatehouse_capture_fix` verbindet die Prüfung sterbender Einheiten mit einer eigenen Gewichtung für den Lord. Der zweite UCP-Eingriff gibt ihm bei ursprünglichem Gewicht null den Wert zehn. [CaptureDecision](<../BugfixesAndQoL/src/GatehouseLivingCapture/CaptureDecision.cs>) entfernt nur eine bestehende Berechtigung, wenn die Einheit laut gemeinsamer Prüfung nicht mehr wirklich lebt. [AssassinCapturedGateProtectionPolicy](<../BugfixesAndQoL/src/Assassins/AssassinCapturedGateProtectionPolicy.cs>) betrifft wiederum die Wahl eines bereits eroberten Tores als Angriffsziel.

**Serp ist für die reine Korrektur vorzuziehen.** Lordgewicht separat als Spielregel ausweisen. Ein allein stehender Lord, ein sterbender Verteidiger und ein bereits erobertes Tor müssen drei unterscheidbare Resultate liefern. `o_gatehouse_ranged_damage` verändert zusätzlich den erlittenen Fernkampfschaden auf dem großen Torhaus, standardmäßig auf 50 Prozent. Eine korrekt platzierte Zielmarkierung in Serp sagt nichts über diesen Schaden aus. Die Schadensregel nur in einem Balanceprofil bewerten.

<a id="k44"></a>

### 4.4 Assassinen nach Nahkampf und alternative Kletterwege

[Wege](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Wege.cs>) merkt sich bei `u_assassins_resume` das Ziel eines Kletterbefehls und ermöglicht bei passendem Ziel erneut die Klettersuche. Bei `u_assassins_shortcut` wird ab 30 Schritten geprüft, ob der Kletterweg mindestens 25 Prozent kürzer ist. Bei 40 Schritten Fußweg liegt die Vergleichsgrenze bei 30. Das ist eine für Spieler leicht verständliche Präferenz.

[AssassinAStarPolicy](<../Pathfinding/src/Assassins/AssassinAStarPolicy.cs>) und [AssassinClimbCostPolicy](<../Pathfinding/src/Assassins/AssassinClimbCostPolicy.cs>) berücksichtigen den zeitlichen Aufwand. [AssassinCombatResumePolicy](<../Pathfinding/src/Assassins/AssassinCombatResumePolicy.cs>), [AssassinClimbCancellationPolicy](<../Pathfinding/src/Assassins/AssassinClimbCancellationPolicy.cs>) und die gespeicherten Kletteraufträge trennen Kampfunterbrechung, expliziten Abbruch und Fortsetzung. Ein kürzerer Kletterweg kann länger dauern. Ein identischer Zielpunkt kann zu zwei verschiedenen Spieleraufträgen gehören.

**Kombination** – Serps Weg- und Auftragsmodell behalten. Optional eine Mindestersparnis in erwarteter Zeit vorsehen, wenn Spieler eine deutliche Präferenz für ebene Wege wünschen. Keine zweite Routenberechnung außerhalb des Modells. Test mit zwei Mauern, Nahkampf vor der ersten, anschließend Stop und neuem Ziel auf gleicher Kachel. Der alte Auftrag darf nach Stop oder Laden nicht wieder erscheinen.

<a id="k45"></a>

### 4.5 Festhängende Arbeiter, Türen und Bauen über Einheiten

| Zeitpunkt | Maßnahme | Welchen Fall sie löst |
|---|---|---|
| Vor dem Mauerbau | [MauerArbeiter](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/MauerArbeiter.cs>) verschiebt einen betroffenen Bauauftrag und setzt zulässige eigene Zivilisten über den Umsetzungsdienst beiseite | Erhalt eines noch funktionierenden Arbeitswegs, sofern ein sicherer Nachbarplatz existiert |
| Nach Überbau einer Tür | [Tueren](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Tueren.cs>) überprüft Gebäude gestaffelt und lässt einen neuen Eingang suchen | Mehrere Arbeiter können durch dieselbe blockierte Türkachel betroffen sein |
| Nach einer konkreten Geländeänderung | Serps [GeneralRescueObserver](<../BugfixesAndQoL/src/TrappedUnitRescue/GeneralRescueObserver.cs>) und [CivilianRemovalPolicy](<../BugfixesAndQoL/src/TrappedUnitRescue/CivilianRemovalPolicy.cs>) unterscheiden Truppen, Zivilisten und Sonderzustände | Gezielte Rettung nach Mauer-, Graben- oder Brückenbau. Bei ziviler Entfernung kann Fracht verloren gehen |
| Nach wiederholtem Wegfehler | [Wege](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Wege.cs>) trennt Pausenwege von Arbeitswegen. Standardmäßig kann nach fünf Fehlversuchen ein Ersatzarbeiter nötig werden | Auch Störungen ohne unmittelbar beobachteten Bauvorgang |

**Vorschlag** – Erst vermeiden, dann den gemeinsamen Zugang reparieren, zuletzt über die einzelne Einheit entscheiden. Die UCP-Vorbeugung ist attraktiv, wo Serps spätere Bereinigung Ladung kosten würde. Vor der Umsetzung müssen die endgültige Baulinie und ein freier Platz feststehen. Eine laufende Rekrutierung, ein Tier am Joch und ein gewöhnlicher Träger dürfen nicht gleich behandelt werden. Während des Versetzens weder Fracht kopieren noch den bereits eingereihten Auftrag ein zweites Mal bezahlen.

**Gegenprobe** – Zwei beladene Arbeiter kreuzen eine Linie, ein dritter steht an einer später blockierten Tür. Beim Abbruch der Vorschau darf niemand bewegt werden. Nach einem bestätigten Bau muss jede Warenmenge genau einmal verortbar sein. Bei einer tatsächlich abgetrennten Insel einen klaren Abschluss statt endloser Neuversuche vorsehen.

<a id="k46"></a>

### 4.6 Häufigkeit von Wegaktualisierungen

`o_increase_path_update_tick_rate` verkürzt das Intervall laut Katalog von 200 auf 50 Takte. `o_path_rebuild_limit` begrenzt dagegen einen vollständigen Neuaufbau nach misslungener Rekonstruktion auf standardmäßig einen je 200 Takte. Diese Schalter betreffen verschiedene Auslöser. Serps [Routensuche](../Pathfinding/src/Engine/) teilt Suchen für Gruppen und behandelt unter anderem Tore, Leitern, Feuer und Seuche.

**Urteil** – Zuerst unterscheiden, ob eine zulässige neue Verbindung zu spät erkannt wird oder häufig dieselbe unmögliche Route gesucht wird. Im ersten Fall ist ein zeitnahes Aktualisieren nach einer tatsächlichen Öffnung sinnvoll. Im zweiten sollte die fehlerhafte Kante eingegrenzt werden. Ein pauschaler Mindestabstand kann den Wiederaufbau auch dann verzögern, wenn inzwischen eine echte Bresche entstanden ist. An derselben Burg Zeit bis zum ersten nutzbaren Weg und Anzahl vollständiger Neuberechnungen vergleichen. Es liegt kein Laufzeitvergleich vor.

<a id="k47"></a>

### 4.7 Shift-Wege, Angriffsmarsch und Befehlsende

[Wegpunkte](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Wegpunkte.cs>) korrigiert den Eingabezähler, damit eine abgeschlossene Route bei einem neuen Shift-Klick nicht wiederholt wird. [ExtendedShiftCommandQueueModel](<../Pathfinding/src/CommandQueue/ExtendedShiftCommandQueueModel.cs>) und [ExtendedShiftCommandQueueRuntime](<../Pathfinding/src/CommandQueue/ExtendedShiftCommandQueueRuntime.cs>) verwalten bis zu 128 Lauf- und Angriffsziele mit sichtbaren Wegpunkten und explizitem Stop. Für lange gemischte Routen gewinnt Serp. Ein zusätzlicher Zählerreset wäre besonders an einem Seitenwechsel der langen Warteschlange riskant.

[Kampfmarsch](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Kampfmarsch.cs>) ergänzt die Entscheidung, während einer Route einen Gegner zu bekämpfen. **Integration** – Einen als Angriffsmarsch markierten Wegpunkt behalten, während der Kampf läuft. Erst nach tatsächlichem Abschluss weiterschalten. Ein ausdrücklicher neuer Auftrag oder Stop beendet die Rückkehr zum alten Ziel. Prüffall mit elf Punkten, Kampf am zehnten und anschließendem neuen Shift-Klick nach dem Ende. Weder der erste Punkt noch der gerade bekämpfte Gegner darf ungefragt erneut ausgewählt werden.

<a id="k48"></a>

### 4.8 Rekruten, Sammelpunkte und Marschtempo

[Rekruten](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Rekruten.cs>) setzt eine Anfangshaltung nach Truppentyp und erlaubt eine abweichende Wahl am Rekrutierungsgebäude. [Sammelpunkt](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Sammelpunkt.cs>) macht die vorhandene Ziffernauswahl über Knöpfe erreichbar. Die Knöpfe allein schaffen keine zusätzlichen Plätze. [Rekrutenkampf](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Rekrutenkampf.cs>) koppelt das Rennen ausgewählter Klassen an aggressive Haltung. `o_recruit_ranged_fight`, `o_recruit_fight_through` und `o_horsearcher_rally_shoot` erweitern das Kampfverhalten während des Wegs.

Serps [SynchronizedMovementCadencePatch](<../Pathfinding/src/TroopMovement/SynchronizedMovementCadencePatch.cs>) koordiniert Geschwindigkeit, Laufverhalten und Gelände. `ai_running_units` greift bei `0x184203` ebenfalls in den Bewegungsrhythmus ein. Der UCP-Schalter richtet sich an KI-Streitkolbenträger, Speerträger, Schleuderer und Sklaven. Die Serp-Option für menschliche Rekruten und ExtraFeatures für rennende Mönche haben andere Zielgruppen.

**Entscheidung** – Haltung und sichtbare Sammelpunktwahl aus UCP ergänzen. Eine einzige Berechnung entscheidet über Laufwunsch, Gruppe und Geländeeinfluss. Der Nutzer sollte defensiv zum Sammelpunkt rennen können, ohne damit aggressives Verhalten auszulösen. Rekrut aus der Kaserne, Starttruppe, nach Laden vorhandener Soldat und gerade abgesessener Ritter müssen unterscheidbar bleiben. Prüfen, ob ein Bogenschütze nach einem Zwischenkampf noch zum gewählten Sammelpunkt gelangt und ob ein gemischter Trupp in einer Furt zusammenbleibt.

<a id="k5"></a>

## 5. Belagerung, Geschütze und Tunnel

<a id="k51"></a>

### 5.1 Andocken, Übergang und Geleit

**Wo kann der Turm stehen?** [Belagerungstuerme](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Belagerungstuerme.cs>) fragt zunächst die bisherige Suche ab. Scheitert sie, untersucht UCP diagonale Stellungen und folgt der zusammenhängenden Mauer desselben Besitzers standardmäßig bis zu vier Schritte. Die feste Suchreihenfolge entlang der Mauer ist wichtig, weil der fahrende Turm sein gespeichertes Ziel wiedererkennen muss. [DiagonalSiegeTowerDock](<../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeTowerDock.cs>) beansprucht denselben Einstieg. [DiagonalSiegeTowerDeck](<../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeTowerDeck.cs>) behandelt zusätzlich den begehbaren Übergang über drei Felder und die Höhenfrage. Ein gefundener Stellplatz allein nützt wenig, wenn danach kein Soldat auf die Mauer kommt.

**Wann neu suchen?** Die zusätzliche UCP-KI prüft alle zwei Spielsekunden. Sie begrenzt die Suche nach Entfernung und Zahl der Proben, respektiert Rückzug und sperrt ein Ziel nach 30 Sekunden ohne Annäherung für zwei Minuten. Ohne geeignetes Ziel kann der Turm dem Heer folgen. Das hilft bei dauerhaft blockierten Abschnitten. Eine wartende eigene Kolonne kann aber ebenfalls 30 Sekunden stillstehen.

**Kombination** – Pathfinding entscheidet über Standplatz, Deck und Wiederherstellung. [DiagonalSiegeTowerAiTargets](<../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeTowerAiTargets.cs>) dürfte bei Ablehnung Nachbarsegmente nach UCP-Vorbild vorschlagen. Erst den neuen Platz samt erreichbarem Übergang bestätigen, dann den bisherigen Auftrag ersetzen. Gegenprobe an einer besetzten Ecke mit hoher Zinne, freiem Nachbarstück, Laden während der Überquerung und Verlust des Turms.

[Turmgeleit](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Turmgeleit.cs>) bindet bis zu neun eigene Fernkämpfer aus dem Nahbereich von drei Feldern und überprüft das Geleit im Abstand von 40 Ticks. Die Soldaten laufen mit. [Turmknopf](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Turmknopf.cs>) macht die Zuordnung ausdrücklich wählbar und setzt das Geleit voraus. Für Spieler würde ich diese Variante vorziehen. Ein Bogenschütze mit eigener Shift-Route bleibt frei. Ein direkter Spielerbefehl löst das Geleit und ein zerstörter Turm gibt alle Begleiter frei.

<a id="k52"></a>

### 5.2 Geräte auf Burgtürmen

[Turmgeraete](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Turmgeraete.cs>) erweitert vier Gerätekategorien durch temporären Austausch der verwalteten Plätze. Die Plätze sechs bis zehn erhalten eigenen Speicherzustand. Vorhandene Geräte lassen sich übernehmen. Das bringt großen AIVs etwas, auch wenn jedes Dach leer ist. [TowerWeaponPlacementPatch](<../BugfixesAndQoL/src/Buildings/TowerWeaponPlacementPatch.cs>) lockert dagegen die Blockade durch anwesende Einheiten. Schon der erste Geschützplatz kann davon profitieren. [BuildingLimitRuntime.TowerSiege](<../BuildingLimit/src/BuildingLimitRuntime.TowerSiege.cs>) reserviert angeforderte Plätze beim Setzen. Eine zusätzliche KI-Verwaltungsstelle ist keine Erlaubnis, ein gesetztes Baulimit zu überschreiten.

**Kombination** – Drei Fragen getrennt beantworten. Darf dieser Lord noch ein Gerät bauen? Ist das Dach gültig und ohne anderes Gerät? Welcher Planplatz verwaltet das Ergebnis? UCP ist für die dritte Frage überlegen. Serp sollte die ersten beiden entscheiden. Bei einem Limit von sechs und fünf vorhandenen Geräten zwei gleichzeitige Aufträge versuchen. Nach Laden müssen genau die tatsächlich gebauten Geräte belegt sein, auch wenn zwischenzeitlich der fünfte Turm zerstört wurde.

<a id="k53"></a>

### 5.3 Zeltstandort und Wiederholungen

- [Zeltversuch](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Zeltversuch.cs>) probiert nach einem Fehlschlag bis zu drei Alternativen. [xCara_RaidTentSpawningFixDE · SpotSearch](<../../Fremde Mods/CrusaderDE-devCara/xCara_RaidTentSpawningFixDE/src/SpotSearch.cs>) prüft rund um den Bergfried zusammenhängenden Raum und die freie 3×3-Fläche. Das ist bei einem eingeschlossenen Startplatz gezielter als mehrere gleichartige Versuche.
- [Fernzelte](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Fernzelte.cs>) sucht für Katapult und Tribok einen Distanzbereich zur gegnerischen Verteidigung. [Zeltplaetze](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Zeltplaetze.cs>) öffnet die Wiederverwendung einer Position nach Wegfall der Gruppe unter Belegungs- und Feindprüfungen. Diese Fragen werden erst nach dem Entschluss relevant, welches Gerät gegen welches Ziel gebaut werden soll.
- [xCara_MoreSiegeEnginesDE · Control](<../../Fremde Mods/CrusaderDE-devCara/xCara_MoreSiegeEnginesDE/src/Control.cs>) erweitert die Geräteplanung. [xCara_RaidSiegeRamsDE · Rams](<../../Fremde Mods/CrusaderDE-devCara/xCara_RaidSiegeRamsDE/src/Rams.cs>) gibt dem fertigen Raubzug-Rammbock eine eigene Aufgabe. Werden zusätzliche Geräte bestellt, steigen zugleich Bedarf an freien Plätzen, Ingenieuren und Einheitenkapazität.

**Entscheidung** – Die xCara-Suche für den jeweiligen Auftrag als Kandidatenquelle verwenden. Erreichbarkeit, Abstand, freie Fläche und Reservierung gemeinsam prüfen. Alle Wiederholungen teilen sich ein Versuchslimit. Eine bereits vergebene Stelle erst nach Ende des Bauauftrags freigeben. Zwei Zelte, ein freies Feld und ein abgebrochener erster Bau zeigen, ob die zweite Gruppe warten und den Platz danach übernehmen kann.

<a id="k54"></a>

### 5.4 Ingenieure vor, während und nach dem Bau

UCP trennt den allgemeinen Ingenieurbestand nach Aufgaben von der konkreten Nachbesetzung. [Zeltingenieure](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Zeltingenieure.cs>) ermittelt alle 50 Ticks je Zelt den Sollbedarf abzüglich anwesender und bereits anmarschierender Ingenieure. Dabei zählt die Identität des Zeltes einschließlich Global-ID. Nachrücker müssen eigene freie Ingenieure ohne Gruppenbindung sein. Das ist ein guter Ansatz, wenn auf dem Hinweg jemand stirbt. Eine höhere allgemeine Rekrutierungszahl allein bringt den Ersatz noch nicht ans richtige Zelt.

[AiCrewReadinessPatch](<../BugfixesAndQoL/src/SiegeCrew/AiCrewReadinessPatch.cs>) berücksichtigt die Rekrutierungsphase. [AutoCrewBindingPatch](<../BugfixesAndQoL/src/SiegeCrew/AutoCrewBindingPatch.cs>) schützt bestehende Bindungen einschließlich Zelt und Gerätebedienung. [SiegeCrewFirePatch](<../BugfixesAndQoL/src/SiegeCrew/SiegeCrewFirePatch.cs>) behandelt Besatzungsverluste bei Feuer für acht Gerätetypen. Serp ist daher die bessere Grundlage für die gesamte Lebensdauer. Die UCP-Rechnung eignet sich als Auslöser einer Ersatzanforderung.

**Beispiel** – Vier Mann benötigt, zwei im Zelt, einer unterwegs. Genau einen freien Ingenieur reservieren. Stirbt der Anmarschierende, darf ein weiterer folgen. Wird das Zelt inzwischen zum Gerät, müssen die Bindungen übergehen. Ein neues Zelt mit derselben laufenden Nummer darf diese Leute nicht erben. Die allgemeine KI-Zählung darf einen bereits abkommandierten Bediener nicht erneut als frei melden.

<a id="k55"></a>

### 5.5 Beschuss, Schutz, Munition und Öl

[SiegeTargeting](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/SiegeTargeting.cs>) bewertet Ziele, reagiert auf zerstörte Ziele und verteilt Beschuss. [KiBedraengen](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiBedraengen.cs>) koordiniert das Vorrücken zum gemeinsamen Beschuss anhand der äußeren Befestigung. [KiGeraeteschutz](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiGeraeteschutz.cs>) ordnet Nahkämpfer vor und Schützen hinter den Geräten an und schützt auch Zelte. Das sind die stärkeren Werkzeuge gegen einzeln vorfahrende, ungeschützte Katapulte. [FixesHarassmentOrderCorrection](<../BugfixesAndQoL/src/SiegeCrew/FixesHarassmentOrderCorrection.cs>) betrifft die Übergabe der Befehlsargumente. Sie entscheidet nicht, wann eine ganze Gruppe feuerbereit ist.

**Vorschlag** – UCP liefert Gruppenposition und Zielpriorität. Erst einsatzbereite Geräte einplanen, einen Ausfall aus der Gruppe entfernen und bei Zielverlust nur die betroffenen Geräte neu verteilen. [SiegeAmmoRestockPolicy](<../BugfixesAndQoL/src/UnitOrders/SiegeAmmoRestockPolicy.cs>) bleibt für Nachschub zuständig. Ein leeres Katapult braucht Munition, ein zerstörtes Ziel braucht Neubewertung. Warten alle Geräte auf das leere Katapult, ist ein zeitlich begrenztes Warten sinnvoll.

[Geschosse](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Geschosse.cs>) verändert Werte bei der Geschosserzeugung. Zielversatz, Ölmenge, Gebäudeschaden und Beschränkung auf Bodenziele ändern die Kampfbilanz. Die optische Flugspur im Pack und die Wahl eines Weges um Feuer sind davon unabhängig. Erst die Zielverteilung bei gleichen Geschosswerten vergleichen. Danach Treffer auf Mauer, Gebäude und Boden einzeln prüfen. Auf diese Weise lässt sich ein Vorteil durch bessere Koordination von zusätzlichem Schaden unterscheiden.

<a id="k56"></a>

### 5.6 Tunnelgräber vom Raubzug bis zum Einsturz

**Zulassung** – [ApiBausteine](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/ApiBausteine.cs>) und [BugfixesAndQoLPlugin](<../BugfixesAndQoL/src/BugfixesAndQoLPlugin.cs>) verwenden beide `AiRaidAdmission`. UCP prüft auch die Unterstützung des Falls ohne Gilde durch die API. Serps Weiterwahl des nächsten geeigneten Typs ist bei fehlender Gilde entscheidend. Eine Anmeldung für die Zulassung reicht. Mit und ohne Gilde prüfen, ob der nächste Rekrutierungsplatz tatsächlich genutzt wird.

**Befehl und Bauplatz** – [Tunnelknopf](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Tunnelknopf.cs>) bietet für eine reine Gräberauswahl einen einmaligen Angriffsbefehl. Serp behandelt Annahme, Stop, Rechtsklick und die Eingabe mehrerer Tunnel. [TunnelPlacementDistancePolicy](<../BugfixesAndQoL/src/Buildings/TunnelPlacementDistancePolicy.cs>) prüft für den menschlichen Bau außerhalb des Editors unter anderem den feindlichen Randbereich. Den Knopf als zweiten Zugang zur selben Auftragsverarbeitung nutzen. Abbruch verbraucht keinen Gräber. Eine gemischte Auswahl darf den Sondermodus nicht festhalten.

**Ziel und Folgen** – [Tunnelziel](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Tunnelziel.cs>), [Tunnelstopp](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Tunnelstopp.cs>) und [Tunnelschutz](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Tunnelschutz.cs>) verändern Ziel, Ende und Verwundbarkeit. Haltung, Auswählbarkeit und KI-Treffpunkt beeinflussen die Anfahrt. Unterquerung, vorzeitiger Einbruch und Einsturzschaden bestimmen den Erfolg. [Bresche](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Bresche.cs>) kann den sofortigen Wiederaufbau zeitweise sperren. UCP bietet hier das umfangreichere Regelwerk. Für das Pack würde ich Bedienung und Balance separat anbieten. Eine aktive Bausperre muss auch für die KI-Reparatur aus Kapitel 2 gelten. Nach ihrem Ablauf muss der nächste erlaubte Bauversuch wieder möglich sein.

<a id="k6"></a>

## 6. Bauen, Vorschau und Gelände

<a id="k61"></a>

### 6.1 Ziehen, mehrfach setzen und gedrückt halten

[Schnellbau](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Schnellbau.cs>) versucht während des Ziehens wiederholt zu bauen, sobald Platz und Rohstoffe genügen. Für eine geschwungene Folge von Gebäuden ist das bequem. [AreaConstructionFeature](<../BugfixesAndQoL/src/AreaConstruction/AreaConstructionFeature.cs>) und [PlacementInput](<../BugfixesAndQoL/src/AreaConstruction/PlacementInput.cs>) berechnen eine Vorschau und setzen beim Loslassen. Das ist bei Reihen, Lücken und knappem Lager besser vorhersehbar. Für Steinbrüche gibt es mit [QuarryLayout](<../BugfixesAndQoL/src/AreaConstruction/QuarryLayout.cs>) eine eigene Anordnung und mit [QuarryNetwork](<../BugfixesAndQoL/src/AreaConstruction/QuarryNetwork.cs>) eine eigene Übermittlung.

**Kombination** – Eine Geste startet entweder eine Vorschau oder fortlaufendes Setzen. Dieselbe Platzprüfung samt Preis und Limit verwenden. Ein erfolgreicher Bau von Markt, Kaserne, Söldnerposten, Beduinenlager oder einer der beiden Gilden darf gemäß `o_unique_preview` das Werkzeug beenden. Ein Fehlversuch sollte es aktiv lassen. Mit Holz für zwei von drei Gebäuden müssen genau die zwei angezeigten erfolgreichen Setzungen abgerechnet werden. Loslassen darf den letzten Auftrag nicht wiederholen.

[Dauerklick](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Dauerklick.cs>) wiederholt nach einem Umschalt-Klick Käufe, Verkäufe und Rekrutierungen bis zu 200 Mal, solange Umschalt gehalten wird und der Zeiger ruhig auf der Schaltfläche bleibt. Umschalt bringt bereits größere Schritte mit. Serps Strg-Funktion ändert die Stückzahl eines Marktkaufs. Beides lässt sich gut kombinieren, wenn jede Wiederholung die aktuelle Menge, Restgeld, Waren und Kapazität neu prüft. Bei Wechsel des Fensters oder Verlassen des Knopfs sofort abbrechen. Ein wiederholter Einzelkauf darf nicht in eine Folge von Standardpaketen umspringen.

<a id="k62"></a>

### 6.2 Rote Bodenwarnung und erlaubter Baugrund

[Farmboden](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Farmboden.cs>) bearbeitet die Vorschau von Weizen, Hopfen, Milch und Äpfeln über `processTestMap`. [FarmPreviewPolicy](<../BugfixesAndQoL/src/BuildPreview/FarmPreviewPolicy.cs>) berücksichtigt dieselben Farmen und zusätzlich Rohstoffbetriebe. Serp unterscheidet Bedeckung und Grünanteil, wertet das ganze 9×9- beziehungsweise 10×10-Feld aus und färbt bei blockiertem Bau nur passende dunkle Felder um. Für Stein, Eisen und Pech verlangt die Vorschau acht, vier beziehungsweise ein Rohstofffeld. Das ist die bessere gemeinsame Anzeige.

**Der interessante Unterschied liegt bei Milchfarmen.** `o_dairy_thin_scrub` erlaubt dünnes Gestrüpp bei weiterhin vollständig fruchtbarer Fläche. Eine gemeinsame Vorschau muss dann die zusätzliche Grünbedingung für genau diesen Fall anpassen. Ist der Bau allein wegen eines Arbeiters blockiert, könnte die alte Auswertung sonst fälschlich den Boden hervorheben. Prüfen mit vollständig bedeckter Fläche unter 50 Grünpunkten, zunächst frei, dann mit Hindernis, danach mit einer unfruchtbaren Kachel. Andere Farmen behalten ihre Anforderungen.

<a id="k63"></a>

### 6.3 Mauerverlauf und Reparatur

[Mauerwinkel](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Mauerwinkel.cs>) rastert beliebige Winkel mit Bresenham. [Mauerfluss](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Mauerfluss.cs>) kann um Hindernisse herum suchen und einen Auftrag auf Reparaturen beschränken. [Mauerreparatur](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Mauerreparatur.cs>) bewahrt Formen wie Stufen und Zinnen. [LinePolicy](<../BugfixesAndQoL/src/PitchMoatLines/LinePolicy.cs>) bearbeitet verwandte Ziehgesten für Pech und Graben. Wer eine Mauer um einen Felsen führen möchte, bekommt mit UCP den größeren Funktionsumfang. Eine automatisch gebogene Pechlinie könnte dagegen die vom Spieler geplante Falle verändern.

**Vorschlag** – Werkzeug und Modus vor der Linienberechnung festlegen. Dieselbe geordnete Feldliste für Vorschau, Kosten und Ausführung verwenden. Im Reparaturmodus dürfen Lücken offen bleiben. Für einen Neubau den Umweg samt Mehrkosten vorher anzeigen. Beim Ziehen über eine zerstörte Treppe, eine beschädigte Zinne und ein absichtlich offenes Tor prüfen, dass die Form erhalten und nur die gewünschte Arbeit bezahlt wird.

<a id="k64"></a>

### 6.4 Zinnenhöhe und tatsächliche Angreifbarkeit

[Zinnenhoehe](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Zinnenhoehe.cs>) orientiert sich beim Ziehen durch den Spieler an der höchsten Mauer und erhöht um acht. [Mauerwege](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Mauerwege.cs>) und die Begehbarkeitsoption helfen Truppen auf erhöhten Abschnitten und beim Verlassen solcher Felder. Ein erreichbarer Laufweg oben garantiert noch keinen direkten Zugang von außen. [CrenelPolicy](<../BugfixesAndQoL/src/Crenels/CrenelPolicy.cs>) erhält durch unterschiedliche Höhen auch niedrige Einstiege und bezieht diagonale Abschnitte ein. Für belagerbare Burgen würde ich Serps Höhenmodell wählen.

**Kombination** – Freie UCP-Linien zuerst berechnen. Anschließend die Höhen über den gesamten Abschnitt einschließlich Anschluss an bestehende Mauern vergeben. Prüfen, ob Leiter, Turm und Assassine jeweils an einen zulässigen Einstieg gelangen und ein Verteidiger von dort weiterlaufen kann. Nach Reparatur und Laden dieselbe Prüfung wiederholen. Eine rein optisch geschlossene Zinnenreihe ist kein ausreichender Nachweis.

<a id="k65"></a>

### 6.5 Graben graben, zuschütten und wiederherstellen

`o_moat_first_reservation` korrigiert die Behandlung des ersten Reservierungsplatzes. [MoatCandidateField](<../Pathfinding/src/UnitCommands/Moat/MoatCandidateField.cs>) und [FriendlyMoatGroupSlots](<../Pathfinding/src/UnitCommands/Moat/FriendlyMoatGroupSlots.cs>) verteilen Arbeitsziele und Zugänge einer Gruppe. Ein korrekt behandelter erster Platz hilft dem ersten Arbeiter. Für den zweiten Arbeiter mit blockiertem Zugang braucht man zusätzlich die Suche nach Alternativen. Diese Verteilung würde ich Pathfinding überlassen.

[KiGraben](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/KiGraben.cs>) merkt sich bereits fertiggestellte eigene Grabenfelder und kann nach einer Ruhephase von 30 Sekunden zugeschüttete Abschnitte erneut vorsehen. Das ist eine wertvolle Ergänzung für eine Burg, die nach einem Angriff sonst offen bleibt. [ElevatedMoatRuntime](<../ExtraFeatures/src/ElevatedMoatRuntime.cs>) und [FriendlyMoatTraversalProvider](<../Pathfinding/src/Engine/FriendlyMoatTraversalProvider.cs>) betreffen Gelände und erlaubte Durchgänge. Sie beantworten eine andere Frage als die Wiederherstellung.

**Kombination** – Die KI meldet den fehlenden Abschnitt an. Vor der Vergabe aktuelle Eigentumsverhältnisse, erlaubte Gräber, bewusst geänderten Bauplan und Zugang am Tor prüfen. Mit zwei Gräbern, verbündeter Einheit auf der Zufahrt und erneutem Angriff testen. Ein blockierter Auftrag darf weder beide Arbeiter binden noch eine absichtlich freigelassene Zufahrt schließen.

<a id="k66"></a>

### 6.6 Schmieden und vorgebaute Werkstätten

[Schmiede](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Schmiede.cs>) erfasst Gebäude über die Global-ID und stellt eine neue Schmiede bei Fortschritt null einmalig von Schwertern auf Streitkolben um. Das verhindert dauerndes Zurückstellen durch diese Regel, erkennt aber allein am Fortschritt keine bewusste Produktwahl. [PrebuiltAiWorkshopBothFixRuntime](<../BugfixesAndQoL/src/AI/Prebuilt/PrebuiltAiWorkshopBothFixRuntime.cs>) behandelt die Einstellung vorgebauter KI-Werkstätten. Bei einer AIV mit ausdrücklich gewähltem Mischbetrieb ist die Erhaltung des Plans wichtiger.

**Priorität** – Zuerst Kartenverbote, dann explizite Wahl des Spielers oder Burgplans, zuletzt der gewünschte Standard für neue unkonfigurierte Gebäude. Laden bei Fortschritt null und Wiederaufbau mit neuer Global-ID getrennt prüfen. Ein schon gewähltes Schwert muss nach dem Laden ein Schwert bleiben.

<a id="k7"></a>

## 7. Jagd, Produktion, neue Waren und Limits

<a id="k71"></a>

### 7.1 Jagdziel und Schutz der Zuchttiere

Der UCP-Jagdfix korrigiert die Wahl naher Hirsche und die Sicht auf das Ziel. Das ist die überschaubare Wahl für eine Partie mit der üblichen Beute. [ImprovedHunters](../ImprovedHunters/README.md) berücksichtigt mehrere Arten, voraussichtlichen Fleischgewinn, Zeit, Erreichbarkeit und Rückweg. Ein nahes Tier jenseits eines Hindernisses kann so gegen ein weiter entferntes auf derselben Seite verlieren. Für ein Pack mit Tierzucht ist Serps Bewertung die bessere Grundlage.

**Bereits vorhandene Zusammenarbeit** – [Schaeferei](<../../Fremde Mods/CrusaderDE-devCara/xCara_SheepAndCloth/src/Schaeferei.cs>) erkennt ImprovedHunters über den Pluginbestand. Die Jagdregel der Schäferei schützt einen Zuchtbestand von standardmäßig sechs Tieren. [Butcher](<../../Fremde Mods/CrusaderDE-devCara/xCara_Ensrick_LivestockAndLeather/src/Butcher.cs>) unterscheidet ebenfalls die eigene Beutewahl von der durch ImprovedHunters. Ein Kommentar zur Fremdunterstützung allein wäre hier irreführend. [HunterTargetSelectionFeature](<../ImprovedHunters/src/HunterTargetSelectionFeature.cs>) fragt tatsächlich `HunterTargetPolicies.AllowsChoice` ab. Auch der Kadaverpfad in [HunterCorpseChoiceFeature](<../ImprovedHunters/src/HunterCorpseChoiceFeature.cs>) ist relevant. Die Erkennung eines geladenen Plugins belegt noch nicht, dass bei jeder Schalterkombination genau ein aktiver Anbieter übrig bleibt.

**Kombination** – Der Tierhalter bestimmt, ob ein Tier für diesen Beruf überhaupt zur Verfügung steht. ImprovedHunters sortiert nur die erlaubten Kandidaten. Für sechs und sieben Schafe, einen Metzger, zwei Jäger und einen bereits toten Fund getrennt prüfen. Wenn der erste Jäger das siebte Tier beansprucht, muss die zweite Auswahl die Zuchtreserve weiterhin respektieren. Bei abgeschalteter erweiterter Jagd muss die Grundauswahl funktionsfähig bleiben.

<a id="k72"></a>

### 7.2 Hühner, Kühe, Rohhaut und Gerberfleisch

[ApiBausteine](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/ApiBausteine.cs>) meldet für `c_no_chicken` den Festwert null. ImprovedHunters koppelt die Zahl von 0 bis 100 an die Hühnerjagd. Wer Hühner entfernen will, kann bei aktiver erweiterter Jagd dort null wählen. Die KI-Bewertung eines Jagdhüttenstandorts muss denselben Bestand sehen. Die UCP-Schalter für Kinder, Mütter, Betrunkene und Gaukler unterdrücken einzelne Erscheinungen. Eine Obergrenze für rekrutierbare Soldaten lässt sich daraus nicht ableiten.

`o_cows_stay` erhält Kühe bei fehlendem Bauern. [Gerberfleisch](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Gerberfleisch.cs>) erzeugt nach der Häuteabgabe einen befristeten, technisch als Hirsch dargestellten Kadaver zur Abholung. Bleibt der Jäger aus, fehlt der Ertrag. [TannerMeatPolicy](<../ImprovedHunters/src/TannerMeatPolicy.cs>) teilt die Ausbeute aus drei Häuten je nach Einstellung zwischen Rüstungsproduktion und direktem Fleischgewinn auf. Das gibt dem Spieler eine nachvollziehbare wirtschaftliche Wahl. UCP erzeugt die interessantere Zusammenarbeit zwischen Berufen.

**Mit LivestockAndLeather ändert sich die Ausgangslage.** [TannerHides](<../../Fremde Mods/CrusaderDE-devCara/xCara_Ensrick_LivestockAndLeather/src/TannerHides.cs>) bevorzugt vorhandene Rohhaut, unterbindet bei vorhandenem Metzger die eigene Schlachtung und nimmt Weber aus. Rohhaut aus dem Lager ist kein Beleg für eine eben geschlachtete Kuh. Ein Kadaver nach jeder Verarbeitung könnte bei zugekaufter Rohhaut Fleisch ohne lokales Schlachttier erzeugen.

**Empfehlung** – Herkunft und Ausbeute beim Schlachten festlegen. Bei lokaler Schlachtung denselben Fleischanteil entweder direkt gutschreiben oder als abholbaren Kadaver bereitstellen. Zugekaufte Haut bleibt Haut. Bei ausgefallenem Bauern die Kuh erhalten, ihre Reservierung nach Tod oder Abbruch lösen. Gegenprobe mit einem importierten Fell, einer geschlachteten Kuh und Laden vor Abholung. Fleisch, Häute und Rüstung pro Tier bilanzieren.

<a id="k73"></a>

### 7.3 Priester, Beliebtheit und Produktion

| Entscheidung | UcpDE | SerpsMods und Empfehlung |
|---|---|---|
| Kirche und Kathedrale | Zwei Priester je Neubau, Schalter getrennt | [ChurchPriestCountRuntime](<../ExtraFeatures/src/ChurchPriestCountRuntime.cs>) behandelt Bestand und Varianten mit zwei bzw. drei Priestern. Serps Bestandspflege behalten, getrennte Sollwerte anbieten |
| Religion und Bier | Stronghold-Vorgaben mit Religionswert null und Bierstufen 25/50/100/100, periodisch erneut angewendet | [PopularityRuntime](<../ExtraFeatures/src/PopularityRuntime.cs>) eignet sich für frei gewählte Werte. UCP-Werte als auswählbare Vorlage in dieselben Felder übernehmen |
| Produktionsbonus | [ApiBausteine](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/ApiBausteine.cs>) meldet den festen Bonus null | ExtraFeatures für konfigurierbare Produktion verwenden. Null ist ein sinnvoller Vorlagenwert, wenn der Spieler diesen Bonus entfernen will |

Bei zwei laufenden Wertgebern könnte eine bewusste Änderung beim nächsten Abgleich verloren gehen. Deshalb die Vorlage einmal anwenden. Nach dem Laden einer vorhandenen Kirche, dem Neubau einer Kathedrale und dem Wechsel einer Variante müssen Personalzahl, Anzeige und tatsächlicher Bonus weiterhin zur selben Auswahl passen. Mehr Priester und ein Religionsbonus von null können beabsichtigt sein. Der wirtschaftliche Nutzen der zusätzlichen Arbeiter ist dann gesondert zu beurteilen.

<a id="k74"></a>

### 7.4 Core, Gebäudevarianten und neue Produktionsketten

[xCara_Core · Admission](<../../Fremde Mods/CrusaderDE-devCara/xCara_Core/src/Admission.cs>) begrenzt den Einsatz auf Einzelspieler und Editor. Auch eine passende Lobbykonfiguration allein erweitert diesen Einsatzbereich nicht. Fischerei, Honig, Schafe, Stoff, Vieh und Leder ergänzen eigenständige Waren und Varianten. Die Stärke von xCara ist, Verbraucher, Produzenten und Darstellung gemeinsam hinzuzufügen. Serps Kosten- und Limitregeln haben ihren Vorteil bei einheitlichen Vorgaben über viele Gebäude hinweg.

[BuildingLimitRuntime.BuildingLimits](<../BuildingLimit/src/BuildingLimitRuntime.BuildingLimits.cs>) unterscheidet Varianten bei der Regelauswahl. [ActiveBuildingCache](<../BuildingLimit/src/ActiveBuildingCache.cs>) dient dem Zählen. [BuildingCostsRuntime](<../BuildingCosts/src/BuildingCostsRuntime.cs>) stellt die Preisfrage auch für die KI. Für eine Variante mit demselben Grundgebäude muss explizit feststehen, ob sie eine eigene Obergrenze hat, zusätzlich auf das Grundgebäude zählt oder nur dessen Regel erbt. Sonst kann etwa eine neue Werkstatt einen normalen Betrieb verdrängen, obwohl der Spieler zwei getrennte Kontingente erwartet.

**Praktischer Ablauf** – Beim Bau die Variante identifizieren, zulässige Zahl und Preis bestimmen, den Auftrag reservieren und erst bei Erfolg abrechnen. Bei Abriss die richtige Variante freigeben. Für neue Zwischenwaren je einen Test vom Ausgangsstoff über Werkstatt, Lager und Markt bis zum Verbraucher durchführen. Für Wachs und Rohhaut auch den direkten Core-Einkauf aus Kapitel 1 einbeziehen. Ein pauschaler zweiter Einkauf nach Gebäudetyp würde dieselbe Kette zweimal versorgen.

<a id="k75"></a>

### 7.5 Sultanskaserne, UnitLimit und UnitCosts

**Was bereits funktioniert** – [xCara_SultansBarracks · Limits](<../../Fremde Mods/CrusaderDE-devCara/xCara_SultansBarracks/src/Limits.cs>) sucht [UnitLimitIntegration](<../UnitLimit/src/UnitLimitIntegration.cs>) per Reflexion und verwendet aus `TryGetCapacity` die Obergrenze. Bei zusätzlicher Tweaker-Grenze zählt der kleinere Wert. Den zurückgegebenen Istbestand verwirft xCara. Es zählt selbst die Trägereinheiten der Variante einschließlich Initialisierungszustand und bereits anmarschierender Rekruten. Das ist eine echte Anbindung mit eigener Zähllogik.

**Warum ein Vergleich der Zahlen nötig ist** – Bei einem Limit von zehn, neun fertigen Soldaten und einem Rekruten auf dem Weg ist der nächste Platz aus Sicht der Kaserne schon belegt. Ein Vergleich allein über fertige Soldaten ergäbe noch einen Platz. Ob die beiden realen Zähler hier abweichen, muss mit der jeweiligen Variante gemessen werden. Zwei Bestandszahlen zu addieren wäre ebenfalls falsch, weil sie sich überschneiden.

[xCara_SultansBarracks · Recruiting](<../../Fremde Mods/CrusaderDE-devCara/xCara_SultansBarracks/src/Recruiting.cs>) prüft freien Platz, gibt bei fehlendem Bauern einen entnommenen Säbel zurück und verrechnet nach dem Rekrutierungsaufruf eigenes Gold und Waren. [UnitCostsRuntime](<../UnitCosts/src/UnitCostsRuntime.cs>) kennt ebenfalls angepasste Kosten. Zwei vorhandene Bezahlpfade sind kein Nachweis einer Doppelabbuchung. Zuerst muss feststehen, welchen davon der konkrete Variantenauftrag erreicht.

**Kombination** – Die Kaserne meldet Trägertyp, Variante, Spezialwaren und offene Aufträge. UnitLimit liefert die gemeinsame Kapazitätsentscheidung. Aus Variantenpreis und konfigurierten Änderungen entsteht eine Rechnung für Anzeige und Ausführung. Ein einziger Abschluss verbraucht Gold, Säbel und weitere Waren. Bei fehlendem Bauern, abgebrochenem Auftrag und gleichzeitigem letztem Platz jeweils Bestände vor und nach dem Auftrag vergleichen.

<a id="k76"></a>

### 7.6 Stallplätze, Aufsitzen und Pferdezucht

[Stallpferde](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Stallpferde.cs>) löst nach standardmäßig 90 Sekunden die Bindung an den Stall. Das ermöglicht fortlaufenden Nachschub. [KnightDismountRuntime.StableHorses](<../ExtraFeatures/src/KnightDismountRuntime.StableHorses.cs>) behandelt die Verbindung beim Ab- und Aufsitzen. [UnitExtraHorseCostPolicy](<../UnitCosts/src/UnitExtraHorseCostPolicy.cs>) entscheidet über zusätzliche Pferdekosten. Ein freier Produktionsplatz, ein noch vorhandenes Reittier und eine Bezahlung sind drei verschiedene Größen.

[xCara_HorsePens · Recruiting](<../../Fremde Mods/CrusaderDE-devCara/xCara_HorsePens/src/Recruiting.cs>) berücksichtigt für menschliche Pferdebogenschützen und Kamellanzenreiter bereits vorgemerkte Tiere und koppelt die Entnahme an den tatsächlichen Rekrutierungsvorgang, sobald der Bauer unterwegs ist. Beim Laden sind solche Aufträge schon bezahlt. KI und Missionen ohne erlaubte Ställe sind ausgenommen. [PenHorses](<../../Fremde Mods/CrusaderDE-devCara/xCara_SultansBarracks/src/PenHorses.cs>) verbindet die Sultanskaserne mit der Pferdehaltung. Diese Logik ist für eine physische Zucht sinnvoller als eine pauschale Zeitfreigabe. Für die einfachere Ritterproduktion ohne Zucht ist die UCP-Frist die leichter verständliche Balanceoption.

**Kombination** – Je Einheitstyp die Quelle festlegen. Ein Tier beim Auftrag vormerken und beim Erfolg genau einmal entnehmen. Die Frist darf nur Stallkapazität freigeben. Ein abgestiegener Ritter behält seine bestehende Zuordnung, solange das Pferd verfügbar ist. Mit einem Pferd zwei Rekruten anfordern, vor Ankunft speichern und anschließend ab- und aufsitzen. Weder Laden noch erneutes Aufsitzen sollte ein zweites Tier kosten.

<a id="k77"></a>

### 7.7 Fischerboote und Pathfinding

[ShipNativeNavigation](<../../Fremde Mods/CrusaderDE-devCara/xCara_Ensrick_Fishery/src/Boats/ShipNativeNavigation.cs>) versucht für die Wegabfrage bei `0xE2610` den gemeinsamen Weg über [PclBrokerRoute](<../../Fremde Mods/CrusaderDE-devCara/xCara_Ensrick_Fishery/src/Boats/PclBrokerRoute.cs>). Die Registrierung berücksichtigt Aufrufer und aufgerufene Funktion. Ohne Vermittlung kommt der eigene Eingriff nur an unveränderter Stelle infrage. Andernfalls bleibt die vorhandene Antwort bestehen. [UnitCommandPathRuntime.AttackHooks](<../Pathfinding/src/UnitCommands/Native/UnitCommandPathRuntime.AttackHooks.cs>) zeigt die Pathfinding-Seite. Das ist ein besseres Muster für die Zusammenarbeit als zwei unabhängig installierte Umleitungen.

**Grenze des Nachweises** – Bei `0xDB650` enthält die Fischerei eine eigene Prüfung mit Umleitung. Der Wert kommt auch in [NativeDetourContracts](<../Pathfinding/src/UnitCommands/Native/NativeDetourContracts.cs>) und der Prüfung von Aufrufzielen vor. Ein geprüfter Aufruf und ein überschriebener Einstieg sind technisch verschieden. Aus der Adresse allein folgt keine belegte zweite aktive Umleitung. Mit und ohne Pathfinding die tatsächliche Wahl des Anbieters prüfen. Ein Boot muss das erlaubte Wasserziel erreichen, während eine Landeinheit denselben Weg weiterhin ablehnt.

<a id="k8"></a>

## 8. Missionsstart, Spielstände, Editor und Anzeige

<a id="k81"></a>

### 8.1 Bergfried, Burgplan und Darstellung

[Bergfried](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Bergfried.cs>) verändert beim menschlichen Start bis einschließlich Takt 40 die Richtung des Bergfrieds. Scheitert die gedrehte Grundfläche, versucht UCP die ursprüngliche Ausrichtung. [KeepFlagRotationPolicy](<../BugfixesAndQoL/src/AI/Fixes/KeepFlagRotationPolicy.cs>) betrifft die Fahne. [xCara_LordGraphics · Bergfried](<../../Fremde Mods/CrusaderDE-devCara/xCara_LordGraphics/src/Bergfried.cs>) und [Minikarte](<../../Fremde Mods/CrusaderDE-devCara/xCara_LordGraphics/src/Minikarte.cs>) betreffen die Darstellung. Eine passende Textur korrigiert keinen falsch ausgerichteten Zugang.

**Kombination** – Eine explizite Ausrichtung aus einem Burgentwurf respektieren. Bei freier Wahl die UCP-Ausrichtung versuchen, danach Fahne und Grafik aus der tatsächlich gebauten Orientierung ableiten. An einer Kartenkante mit blockierter Drehung prüfen, ob genau ein Bergfried samt erreichbarem Feuer entsteht. Für LordGraphics und DervishSkinDE zusätzlich einen eigenen Lord und eine Einheitenvariante prüfen, damit die visuelle Zuordnung weder Besitzerfarbe noch Erkennbarkeit der Einheit verfälscht.

<a id="k82"></a>

### 8.2 Kreuzzüge, Startpakete und Kartenverbote

[Startressourcen](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Startressourcen.cs>) bucht zusätzliche Waren des lokalen Menschen in einem frühen Fenster zwischen Takt 40 und 400. [Kreuzzug](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Kreuzzug.cs>) liest je Kreuzzug `ucpde_missions.txt` beziehungsweise den älteren deutschen Dateinamen. Es erlaubt Titel, alle oder einzelne Missionen und Spieler. Gold ist der Gesamtwert, Waren und Truppen sind Zuschläge. Ein Missionsneustart aktiviert die Regel erneut, ein geladener Spielstand soll seine bestehenden Werte behalten.

[TrailCustomizationFeature](<../BugfixesAndQoL/src/Lobby/TrailCustomizationFeature.cs>) bindet die Missionsanpassung an die Lobby. [StartConditionsMapSessionState](<../StartConditions/src/StartConditionsMapSessionState.cs>) und [StartConditionsRuntime.StartResources](<../StartConditions/src/StartConditionsRuntime.StartResources.cs>) trennen den laufenden Kartenstart und die Vergabe. StartConditions bietet getrennte Einstellungen für Menschen und KI sowie Setzen und Ergänzen. Damit ist Serp als gemeinsamer Ausführer besser geeignet. UCP liefert die interessantere Möglichkeit, für einen bestimmten Gegner einer konkreten Mission eine eigene Ausstattung mitzugeben.

**Vorschlag für die Rangfolge** – [Kartenverbote](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Kartenverbote.cs>) vereinigt Verbote aus Karte und Lobby. Diese Einschränkungen zuerst ermitteln. Gesperrte Autorenvorgaben erhalten, für freigegebene Felder die Hostwahl verwenden, übrige Werte aus der Mission übernehmen. Einen Zuschlag je Quelle genau einmal in das endgültige Paket rechnen. Vor dem Start Herkunft und Summe anzeigen.

**Beispiel** – Die Mission setzt 4.000 Gold und ergänzt 50 Holz. Eine freigegebene Hostwahl setzt Gold auf 3.000. Das Ergebnis sind 3.000 Gold und 50 zusätzliches Holz. Bei gesperrtem Gold bleiben 4.000. Neustart erzeugt wieder dieselbe Ausgangslage. Laden nach dem Verbrauch von 20 Holz darf keine weiteren 50 liefern. Für verbotene Waffen vorab festlegen, ob das Verbot auch Startgüter oder nur ihre Herstellung betrifft.

<a id="k83"></a>

### 8.3 Autosave, Rotation und Wiederherstellung

[LocalAutosaveRuntime](<../BugfixesAndQoL/src/Lobby/LocalAutosaveRuntime.cs>) schreibt in ein Zwischenverzeichnis, prüft die Dateistruktur und ersetzt danach `Autosave - Singleplayer.sav`. [Autosave](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Autosave.cs>) beobachtet Dateien mit Präfix `autosave`, ignoriert eigene Rotationskopien und kopiert nach zwei Sekunden Ereignisruhe auf 1 bis 20 Plätze, standardmäßig fünf. Serp hat den besseren Nachweis eines abgeschlossenen eigenen Schreibvorgangs. UCP bietet mehr Rücksprungpunkte und erfasst auch fremd erzeugte Sicherungen.

**Kombination** – Eigene Sicherungen nach erfolgreicher Prüfung direkt rotieren. Den Dateiwächter nur für andere Produzenten verwenden. Erst nach vollständiger neuer Kopie den ältesten Platz ersetzen. Vier erfolgreiche Sicherungen auf drei Plätzen müssen die letzten drei Stände erhalten. Ein fünfter abgebrochener Versuch darf keinen davon verdrängen. Beim Laden auch den Zustand von Lieferregeln, Geräteplätzen und laufenden Rekrutierungen vergleichen.

[SaveDeletionPolicy](<../BugfixesAndQoL/src/Lobby/SaveDeletionPolicy.cs>) setzt auf Bestätigung. [Papierkorb](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Papierkorb.cs>) verschiebt per Entf den Spielstand oder die Karte unter einem Namen mit Zeitstempel und holt per Strg+Z die letzte Datei zurück. Bei Namenskonflikten wird umbenannt. Für versehentliches Löschen ist UCP stärker. Den bisherigen Dialog für endgültiges Löschen behalten und normales Entfernen über einen gemeinsamen Papierkorb führen. Bei zwei gleichnamigen Ständen müssen beide Dateien nach Wiederherstellung noch einzeln ladbar sein.

<a id="k84"></a>

### 8.4 Editor und Kartenpflege

[VanillaMapEditorHook](<../BugfixesAndQoL/src/Lobby/VanillaMapEditorHook.cs>) betrifft den Zugang zum Editor. [EditorAutosave](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/EditorAutosave.cs>) sichert eine bereits benannte Karte zunächst temporär. Zum Überschreiben oder Entfernen prüft UCP Namensmuster, eigene Merkliste, Länge und Schreibzeit. Bei Kollision weicht es auf bis zu fünf Namen aus. Eine neuere Sicherung aus einer früheren Sitzung bleibt geschützt. Das ist besonders wertvoll nach einem Absturz. Die fünf Namen dienen der Konfliktvermeidung und sind keine garantierte Historie von fünf Kartenständen.

**Empfehlung** – Nach dem Öffnen eine jüngere Sicherung anbieten, eine Wiederherstellung unter neuem Namen ermöglichen und das Original erhalten. Den Fall einer fremden, gleichnamigen Datei und einer extern geänderten Sicherung mitprüfen. Für unbenannte Karten braucht man eine gesonderte Entscheidung über den ersten Speicherort.

[Editorwerkzeuge](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Editorwerkzeuge.cs>) ergänzt unter anderem Schaum, Sträucher, Steine und eine Kartensperre. [EditorPflanzen](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/EditorPflanzen.cs>) und [EditorHerden](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/EditorHerden.cs>) erweitern die Auswahl. Die Herdengröße folgt zweimal der Pinselgröße minus eins. Stufe sieben ergibt 13 Tiere. Radierfilter und Objektzähler sind auch neben CastlePlanner sinnvoll. Erst Zähler und Filter übernehmen, weil ihr Effekt an einem gemischten Feld aus Pflanze, Tier und Mauer leicht kontrollierbar ist. Eine Kartensperre nur auf ausdrückliche Wahl beim Speichern anwenden und für die eigene Arbeitskopie getrennt behandeln.

<a id="k85"></a>

### 8.5 Zoom und Kameraführung

[Zoom](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Zoom.cs>) verändert die erlaubte Stufe und merkt sich beim Mausrad den Weltpunkt unter dem Zeiger. Nach der Skalierung gleicht die Kamera die Verschiebung unter Beachtung des Kartenrandes aus. Die Gleitdauer ist konfigurierbar. [ResolutionAwareZoomHook](<../BugfixesAndQoL/src/CameraDisplay/ResolutionAwareZoomHook.cs>) und [ResolutionAwareZoomPolicy](<../BugfixesAndQoL/src/CameraDisplay/ResolutionAwareZoomPolicy.cs>) liefern die auflösungsabhängige Abstufung. Serp ist für vergleichbare Bildausschnitte geeigneter, UCP für präzises Heranzoomen auf ein Gebäude.

**Kombination** – Serp bestimmt die nächste erlaubte Stufe. Die Kamera übernimmt genau einmal den UCP-Ausgleich für das Mausrad. Tastaturzoom behält den bisherigen Bezugspunkt. An Kartenrand und Bildschirmmitte bei zwei Auflösungen prüfen, ob derselbe Turm unter dem Zeiger bleibt, soweit die Randbegrenzung es zulässt. Ein zweiter Ausgleich würde den Zielpunkt überfahren.

<a id="k86"></a>

### 8.6 Zuschauer, Wiederholungen und Zufall

[xCara_SpectatorOverlayDE · Reader](<../../Fremde Mods/CrusaderDE-devCara/xCara_SpectatorOverlayDE/src/Reader.cs>) berechnet den Angriffsfortschritt aus Armee abzüglich Ingenieuren im Verhältnis zu Auslöseschwelle plus Zuschlag. Das ist ein Maß für die Truppenstärke. Ein Verlust kann den Balken wieder verkürzen, eine volle Anzeige sagt keinen exakten Angriffszeitpunkt vorher. [OverviewRuntime](<../Spectator/src/LordOverview/OverviewRuntime.cs>) und [OverviewPresentationPolicy](<../Spectator/src/LordOverview/OverviewPresentationPolicy.cs>) bieten den besseren Ort zur Einordnung neben anderen Lordwerten. Nur bei zulässiger Zuschauersicht anzeigen, mit Zähler und Schwelle beschriften und bei unbekannter Schwelle ausblenden.

[Rekorder](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Rekorder.cs>) protokolliert Einzelspielerbefehle und periodische Prüfsummen. [Zufall](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Zufall.cs>) setzt bei entsprechendem Wert den Zufallszustand im ersten Simulationstakt. [RandomEventsCalendar](<../RandomEvents/src/RandomEventsCalendar.cs>) verwaltet einen eigenen gespeicherten Ereigniskalender. Wer einen abweichenden Angriff nachvollziehen möchte, braucht neben dem Startwert dieselben Profile, Einstellungen, Modstände und den Ereigniszustand. Die erste abweichende Prüfsumme grenzt die Suche ein. Sie identifiziert noch keine Ursache.

[Wetter](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Wetter.cs>) erzeugt sichtbare Effekte. Eine tatsächliche Änderung von Ernte oder Brandrisiko wäre eine zusätzliche Simulationsregel. Für RandomEvents nur die Darstellung an Beginn und Ende des vorhandenen Ereignisses koppeln. [Kartenfoto](<../../Fremde Mods/CrusaderDE-devCara/UcpDE/Kartenfoto.cs>) eignet sich zur Dokumentation einer Burg vor und nach einem Angriff. Ein Bild belegt weder offene Aufträge noch Warenmengen.

<a id="k87"></a>

### 8.7 Spieltempo, Eingaben und Minikarte

[MultiplayerGameSpeedPolicy](<../BugfixesAndQoL/src/Multiplayer/MultiplayerGameSpeedPolicy.cs>) regelt unter anderem normale und große Schritte von 5 und 25. [SpeedPart](<../../Fremde Mods/CrusaderDE-devCara/xCara_SpeedAndInputDE/src/SpeedPart.cs>) behandelt die Ausführung bei hohem Tempo, [FrameStart](<../../Fremde Mods/CrusaderDE-devCara/xCara_SpeedAndInputDE/src/FrameStart.cs>) die frühe Eingabeverarbeitung und [Merge](<../../Fremde Mods/CrusaderDE-devCara/xCara_SpeedAndInputDE/src/Merge.cs>) die Darstellung. Das sind unterschiedliche Aufgaben. Für synchrones Einstellen des Solltempos würde ich Serp behalten. Über den Nutzen des anderen Zeitablaufs entscheiden erst gemessene Simulationstakte, Bildzeiten und Zeit vom Klick bis zum sichtbaren Ergebnis auf derselben Karte.

**Konkrete Überschneidung am Radar** – [MinimapRefreshThrottle](<../BugfixesAndQoL/src/VanillaPerformance/MinimapRefreshThrottle.cs>) meldet bei APIShared ein Intervall von 100 ms an. [RadarPresentation](../APIShared/src/Presentation/Radar/RadarPresentation.cs) kennt die Aufrufstelle `0x86B9B` und den Funktionseinstieg `0xF5A40`. [xCara_SpeedAndInputDE · Export](<../../Fremde Mods/CrusaderDE-devCara/xCara_SpeedAndInputDE/src/Export.cs>) leitet den Aufruf bei `0x86B9B` selbst um. APIShared beobachtet diese Stelle und greift am Funktionseinstieg ein. Das sind keine zwei belegten Schreibzugriffe auf dieselben Bytes. Eine veränderte Aufrufstelle kann dennoch die Prüfung betreffen und ein ausgelassener Aufruf erreicht den nachgelagerten Anbieter nicht.

**Kombination** – Das Intervall zentral festlegen. Bei hoher Geschwindigkeit nur eine Stelle über das Überspringen entscheiden lassen. LordGraphics liefert die Farben für das nächste tatsächlich gezeichnete Bild. Bei schneller Besitzänderung und Pause prüfen, wie lange eine veraltete Farbe sichtbar bleibt. Vor einem Urteil sowohl die Zahl der Neuzeichnungen als auch die angezeigte Aktualität messen.

<a id="register"></a>

## Register der 133 optionalen Schalter

Zusammen mit der Standardtabelle bildet dieses Register den gesamten Katalog ab. **Pack** empfiehlt den vorhandenen Anbieter. **Teilen** benennt sinnvoll trennbare Aufgaben für eine Integration. **Wahl** hängt vom gewünschten Spielverhalten ab. **Zusatz** bezeichnet zusätzlichen Funktionsumfang. Keine dieser Kategorien bescheinigt die sichere gemeinsame Installation.

| Urteil | UcpDE-Schalter | Gegenstück und Entscheidung | Details |
|---|---|---| --- |
| Pack | `o_shfy_religion`, `o_shfy_resourcequantity`, `o_shfy_beer` | ExtraFeatures für Religion, Bier und Produktion. UCP als Vorlage für ein Stronghold-Preset. | [7.3](#k73) |
| Wahl | `o_shfy_peasantspawnrate`, `ai_housing_build`, `ai_housing_campfire` | Zuzug, Wohnraumreserve oder Bauern am Feuer. Andere Entscheidungen als die Lagerfeuerkapazität in ExtraFeatures. Nur eine Bauregel wählen. | [2.1](#k21) |
| Pack | `ai_demolish_trapped`, `ai_housing_delete`, `ai_keep_stores` | KI-Abriss und Speichererhalt mit der Zugangsprüfung abstimmen. Ein pauschaler Schutz eingeschlossener Gebäude kann auch eine Sackgasse konservieren. | [2.1](#k21) · [2.2](#k22) |
| Teilen | `ai_resources_rebuy_iron`, `ai_resources_rebuy_wood`, `ai_storage_max`, `ai_improved_resource_purchase` | Eisen, Holz, Verkaufslimits und Werkstattbedarf mit Serps offener Marktmenge koordinieren. Gleichzeitigen An- und Verkauf derselben Ware prüfen. | [1.2](#k12) · [1.5](#k15) · [1.6](#k16) |
| Zusatz | `ai_ox_tethers_dynamic` | Dynamische Joche nach Steinlast und Verlusten. Als eigene Logistikregel gegen die einfache Sperre aus der Standardliste vergleichen. | [2.6](#k26) |
| Teilen | `o_repair_all_buildings`, `ai_repair` | Spielerreparatur bei ExtraFeatures, zivile KI-Priorisierung aus UCP. | [2.4](#k24) · [2.5](#k25) |
| Teilen | `o_firecooldown`, `o_firemen_spread` | Wiederentzündung ist eine eigenständige Balancefrage. Brandzuweisung bei Serp lassen. | [2.7](#k27) |
| Teilen | `o_ally_deliveries`, `o_ai_ally_goods`, `o_ai_ally_relief` | AutoSend für Menschen. Kalenderlieferungen sowie KI-Hilfe in Waren und Truppen sind eigenständige Erweiterungen. | [1.7](#k17) |
| Teilen | `ai_defense`, `ai_sortie_groups_protect`, `ai_defender_behaviour`, `ai_engineer_count` | Serp für Nachbesetzung anhand der Mauerrolle. UCP für Ausfallgruppen und Startverhalten prüfen. Ingenieurzählung gemeinsam mit Crew und Rekrutierung betrachten. | [3.2](#k32) · [3.3](#k33) · [5.4](#k54) |
| Teilen | `ai_idle_attackers`, `ai_ladder_retry`, `ai_breach_orders`, `ai_wall_assault`, `ai_attackwave` | Serp für Mauerreservierung und Engage. UCP für untätige Angreifer, neue Leiterversuche, Breschen und lordabhängigen Sturm. Vor einem neuen Befehl vorhandene Aufträge respektieren. | [3.6](#k36) |
| Wahl | `ai_target_choice`, `ai_recruit_policy`, `ai_rally_distance`, `ai_raid_targets`, `ai_lord_hunt` | UCP bietet Gegnerwahl, Rekrutierungsprofile, Sammelabstand und Raubpolitik. Lordjagd wegen der Leiterstellen zurückstellen. | [3.4](#k34) · [3.5](#k35) · [4.8](#k48) |
| Zusatz | `ai_siege_scatter`, `ai_siege_drop_destroyed`, `ai_siege_harass_together`, `ai_siege_screen`, `ai_catapult_targets` | Streuung, Zielverlust, gemeinsamer Beschuss, Schutz und Zielbewertung erweitern die Belagerungs-KI. Keine Entsprechung zur reinen Munitionsverteilung. | [5.5](#k55) |
| Teilen | `ai_siege_tent_retry`, `o_siege_tent_range`, `o_siege_tent_spots_free`, `o_siege_tent_engineers` | Zeltplatz, Distanz und Wiederholung sind UCP-Stärken. Nachbesetzung mit Serps SiegeCrew auf bereits gebundene Ingenieure prüfen. | [5.3](#k53) · [5.4](#k54) |
| Teilen | `o_siege_tower_dock`, `ai_siege_tower_walls`, `o_siege_tower_escort_order`, `o_siege_tower_escort` | Pathfinding für Andocken. UCP ergänzt Zielsuche und Geleit. Geleitknopf benötigt das Geleit. | [5.1](#k51) |
| Teilen | `ai_moat_repair`, `o_moat_first_reservation` | Serps Platzvergabe beim Zuschütten behalten. KI-Nachgraben eines eigenen Grabens ist eine andere Aufgabe. | [6.5](#k65) |
| Wahl | `o_increase_path_update_tick_rate`, `o_worker_unstuck`, `o_path_rebuild_limit` | Wegaktualisierung und Begrenzung des Neuaufbaus ändern den Rhythmus. Arbeiter nach Fehlversuchen aufzugeben unterscheidet sich von Serps Rettung nach Bau. Kein belegter Geschwindigkeitsgewinn. | [4.5](#k45) · [4.6](#k46) |
| Pack | `u_assassins_resume`, `u_assassins_shortcut`, `o_gatehouse_enemy_routes`, `o_gatehouse_reachable_only`, `o_gatehouse_centred` | Pathfinding für Kletter- und Torwege, BugfixesAndQoL für den Messpunkt. | [4.1](#k41) · [4.2](#k42) · [4.4](#k44) |
| Wahl | `o_gatehouse_ranged_damage`, `o_gatehouse_capture_fix` | Lebendprüfung bei Serp. Lordgewicht und Fernkampfschaden auf Toren sind zusätzliche Spielregeln. | [4.3](#k43) |
| Teilen | `o_recruit_stance`, `o_recruit_run`, `o_recruit_ranged_fight`, `ai_running_units`, `o_rally_buttons`, `o_recruit_terrain_speed`, `o_recruit_fight_through`, `o_horsearcher_rally_shoot` | Lauf- und Geländeregel bei Pathfinding. UCP ergänzt Haltung, Knöpfe zur Sammelpunktwahl und Kämpfen auf dem Weg. KI-Rennen separat bewerten. | [4.8](#k48) |
| Teilen | `o_shift_waypoints`, `o_attack_move` | Serps Warteschlange behalten, Angriffsmarsch als eigenen Auftrag betrachten. | [4.7](#k47) |
| Zusatz | `o_projectile_target_bias`, `o_projectile_modifier`, `o_oil_amount`, `o_oil_building_damage`, `o_oil_ground_only` | Geschossziel, Geschosswerte und Ölregeln ändern Kämpfe. Optische Geschossspuren erfüllen eine andere Aufgabe. | [5.5](#k55) |
| Zusatz | `o_wall_flow`, `o_wall_repair_only`, `o_wall_any_angle`, `o_wall_repair_keep` | Freie Winkel, Umgehung, reine Reparatur und Erhalt der Mauerform. Fluss und reine Reparatur bauen auf freien Winkeln auf. | [6.3](#k63) |
| Pack | `o_crenel_heights`, `o_wall_paths`, `o_crenel_walkable` | Zinnenhöhen und Übergänge mit Serps Belagerungsregeln konsistent halten. | [6.4](#k64) |
| Zusatz | `o_outpost_jobs`, `o_outpost_wall_guards`, `o_outpost_control` | Außenposten pro Standort, Wellenaufgaben und Wachen. Serps Zielkorrektur deckt nur einen Ausschnitt ab. | [3.7](#k37) |
| Zusatz | `o_tunnel_cave_in`, `o_tunnel_under_town`, `o_tunneler_attack_button`, `o_tunnel_stop_at_walls`, `o_tunneler_unpickable`, `o_tunneler_stance`, `o_tunneler_protect`, `o_tunnel_collapse_damage`, `o_tunnel_targets`, `o_breach_no_build`, `ai_tunnel_meeting` | Tunnelverlauf, Zielsuche, Schutz, Haltungen, Einsturzschaden und Bausperre verändern das Belagerungsspiel deutlich. Als separates Regelpaket bewerten. | [5.6](#k56) |
| Pack | `ai_raid_tunnelers` | Beide melden Tunnelgräber über AiRaidAdmission an. UCP prüft zusätzlich die API-Implementierung für die fehlende Gilde. Eine Anmeldung für die Regel reicht. | [5.6](#k56) |
| Teilen | `o_fast_placing`, `o_unique_preview`, `o_wall_over_workers`, `o_doors_relocate`, `o_farm_soil_red` | Flächenbau und Rettung bei Serp. Fortlaufendes Setzen, Werkzeugende, Arbeiter- und Türversetzung sowie rote Bodenvorschau einzeln abgrenzen. | [6.1](#k61) · [6.2](#k62) · [4.5](#k45) |
| Teilen | `o_player_keep_rotation`, `o_trail_missions`, `o_map_bans`, `o_start_resources` | StartConditions für Gold, Waren und Armeen je Seite. UCP für Ausrichtung des Bergfrieds, Missionsdaten und Kartenverbote. Flaggenrotation dreht kein Gebäude. Startgüter nur einmal gewähren. | [8.1](#k81) · [8.2](#k82) |
| Zusatz | `o_save_recyclebin`, `o_autosave_rotation`, `o_editor_autosave` | Papierkorb mit Wiederherstellung, rotierende Sicherungen und Editor-Backups ergänzen den Speicherzeitpunkt. Lösch- und Wiederherstellungspfad gemeinsam prüfen. | [8.3](#k83) · [8.4](#k84) |
| Zusatz | `o_editor_counts`, `o_editor_plants`, `o_editor_herds`, `o_editor_eraser`, `o_editor_tools` | Objektzähler, Pflanzen, Herdengröße, Radierfilter und Editorwerkzeuge ergänzen Kartenöffnung und CastlePlanner. | [8.4](#k84) |
| Teilen | `o_shop_autoclick`, `o_smooth_zoom` | Wiederholung per Umschalt-Klick und Mauszoom. Wiederholung mit Serps Einermengen und Zoomstufen abstimmen. | [6.1](#k61) · [8.5](#k85) |
| Zusatz | `o_recorder`, `o_map_screenshot`, `o_weather`, `o_random_seed` | Aufzeichnung, Kartenbild, Wetter und Startzufall. Für Vergleichsläufe interessant. Gleicher Startwert allein garantiert keine identische Wiederholung mit Mods. | [8.6](#k86) |
| Wahl | `o_dairy_thin_scrub`, `o_cows_stay`, `o_blacksmith_maces` | Baugrund für Milchfarmen, Kuherhalt und Schmiedestart. Bei vorgebauten Werkstätten muss die im Burgplan gewählte Produktion Vorrang haben. | [6.2](#k62) · [7.2](#k72) · [6.6](#k66) |
| Pack | `o_tannery_meat`, `o_hunter_targeting`, `c_no_chicken` | ImprovedHunters für Gerberei, Jagd und Hühnerbestand. Kadaver als alternative Lieferform prüfen. | [7.1](#k71) · [7.2](#k72) |
| Wahl | `o_stable_rework` | Zeitlich frei werdende Stallplätze verändern die Ritterkapazität. Vor Kombination mit Auf- und Absitzen dieselbe Pferdebelegung abgleichen. | [7.6](#k76) |
| Wahl | `w_church_priests`, `w_cathedral_priests` | ExtraFeatures für Varianten und Bestand, UCP für zwei Priester je Gebäude mit separater Wahl. | [7.3](#k73) |
| Zusatz | `c_no_child`, `c_no_mother`, `c_no_drunk`, `c_no_jester` | Einzelne zivile Erscheinungen abschalten. Kein Ersatz für UnitLimit. | [7.2](#k72) |

<a id="projekte"></a>

## Die 27 weiteren Projekte

Die folgenden Namen sind die Ordner im [Fremdprojekt](<../../Fremde Mods/CrusaderDE-devCara/>). Bei xCara-Mods ist das Präfix `xCara_` in der Tabelle weggelassen. `tools` enthält unter anderem Abnahmewerkzeuge, `archive` ältere Versuche und `docs` Material zu den Wirtschaftspaketen. Sie zählen hier nicht als Spielerplugins.

| Projekte | Nutzen gegenüber SerpsMods und Empfehlung | Details |
|---|---| --- |
| GatehouseDE | [Plugin.cs](<../../Fremde Mods/CrusaderDE-devCara/GatehouseDE/Plugin.cs>) setzt Abstand und Wiederöffnung getrennt für KI und Menschen über APIShared. ExtraFeatures bietet diese vier Hostwerte sowie Steuerung einzelner Tore. Für das Pack gewinnt ExtraFeatures. GatehouseDE ist eine schlanke eigenständige Wahl. Der alte UCP-Schalter für schnellere Tore ist entfallen. | [4.1](#k41) |
| KiAngriffDE, CastleSettingsDE, CastleRocksDE | Angriffsprofile, burgabhängige AIC-/Taktikwerte und Felsen im Bauplan. Ergänzen CastlePlanner und die Auswahl eigener Lords. Besonders sinnvoll sind unterschiedliche Taktiken für verschiedene Burgen desselben Lords. Bei fehlenden Zusatzdaten sollte der normale Lord spielbar bleiben. | [3.1](#k31) · [3.6](#k36) |
| NearestRaidTargetDE, RaidSiegeRamsDE, RaidTentSpawningFixDE, MoreSiegeEnginesDE | [NearestRaidTargetDE](<../../Fremde Mods/CrusaderDE-devCara/xCara_NearestRaidTargetDE/README.user.md>) bevorzugt erreichbare nahe Gebäude desselben Typs. Das ist der Mittelweg zwischen Serps reiner Korrektur und UCPs freier Zielpolitik. Rammenführung, Zeltplatzierung und wiederholte Gerätebeschaffung sind zusätzliche Aufgaben. Beschaffung mit Kosten, verfügbaren Ingenieuren und Limits abgleichen. | [3.5](#k35) · [5.3](#k53) |
| ShieldEscortDE, SortieControlDE, DefenderBalanceDE, KitingArchersDE, KnightChargeDE | Schildposition, Rückzug, Verteilung auf Verteidigerplätze, Ausweichen und Sturmangriff. DefenderBalance ist am interessantesten als Ergänzung zur Serp-Nachbesetzung. Erst ermitteln, wer fehlt, dann geeignete freie Plätze verteilen. Kiting und Sturmangriff ändern die Kampfbalance und gehören in ein getrennt wählbares Profil. | [3.3](#k33) · [3.8](#k38) |
| Core, HoneyAndCandles, SheepAndCloth, Ensrick_LivestockAndLeather, Ensrick_Fishery, SultansBarracks, HorsePens | Eigene Produktionsketten, Waren, Gebäudevarianten, Truppen und Tierzucht gehen über Kosten- und Limitregler weit hinaus. xCara ist für neue Inhalte stärker. Serps Systeme bleiben für allgemeine Regeln sinnvoll. Für jede neue Ware oder Variante gezielt Markt, Baupreis, Produktionsbonus, Lager, KI, Startgüter und Speichern prüfen. Core 1.2.2 und Fishery 0.1.1 nennen Einzelspieler und Editor als Einsatzbereich. | [7.1](#k71) · [7.4](#k74) · [7.5](#k75) · [7.6](#k76) · [7.7](#k77) |
| OrderHouse, OrderRule, OrderGuests | Ordensgebäude, Sonderregeln und Gäste. Laut Projektübersicht Entwürfe. Als Szenarioidee interessant, als Ersatz eines Pack-Bausteins ungeeignet. | Kein direktes Gegenstück |
| LordGraphics, DervishSkinDE | Lordabhängige Darstellung und Einheitenskin. Vor allem visuelle Ergänzungen. Bei eigenen Lords und Varianten prüfen, welche Grafikzuordnung gilt. | [8.1](#k81) |
| SpectatorOverlayDE | Kompakte KI-Anzeige mit Angriffsfortschritt. [Spectator](../Spectator/README.md) bietet mehr Perspektiven, Statistik und Teststeuerung. Den Fortschrittsbalken nur bei belastbarer Bedeutung und zulässiger Sicht im vorhandenen Lordpanel ergänzen. | [8.6](#k86) |
| SpeedAndInputDE | Behandelt Simulationsrhythmus, Radar und frühe Eingaben, etwa in [FrameStart.cs](<../../Fremde Mods/CrusaderDE-devCara/xCara_SpeedAndInputDE/src/FrameStart.cs>). Serp bietet Geschwindigkeitsbedienung und selteneres Neuzeichnen der Minikarte. Beim Radar nur einen Anbieter verwenden. Für tatsächliche Geschwindigkeit und Eingabelatenz ist ohne Messung kein Sieger belegbar. | [8.7](#k87) |

BuildingCosts, BuildingLimit, UnitCosts, UnitLimit und RandomEvents werden durch die fremden Spezialregeln nicht als Gesamtsystem ersetzt. Für die Kombination sind Preise, Zulassung neuer Typen und die Zuständigkeit für zufällige Effekte wichtiger als ähnliche Namen. Die neben dem Pack vorhandenen Entwürfe und VanillaQoL wurden nicht als weitere mitgelieferte Anbieter gezählt.

<a id="prioritaeten"></a>

## Reihenfolge für eine mögliche Integration

1. **Sicherungen und Editor** – Rotation, Papierkorb und Objektzähler zuerst. Die Wirkung ist gut sichtbar. Prüfen, ob ein Spielstand mit Moddaten nach Rotation und Wiederherstellung vollständig ladbar ist und die ursprüngliche Karte erhalten bleibt.
2. **KI-Wirtschaft** – Ein Verbrauchsziel für Mehl als überschaubares Beispiel, anschließend zivile Reparatur. Bestehende [Markttests](../BugfixesAndQoL/tests/AiMarket.Tests/) um Teilbelieferung, konkurrierende Bauanforderung und Laden zwischen Anforderung und Kauf ergänzen.
3. **KI-Profile** – Eine zusätzliche Raubpriorität mit Standardverhalten ohne Profil. [Raid-Tests](../BugfixesAndQoL/tests/AiRaidRetarget.Tests/) um Gleichstand, zwei Gruppen und verlorenes Ziel erweitern. Danach Verteidigerverteilung und dynamische Ochsenjoche getrennt bewerten.
4. **Später** – Zusätzliche Geräteplätze, freie Mauerformen und neue Kampflogik benötigen mehr Nachweise. Für Geräteplätze insbesondere alte Spielstände, Zerstörung und Wiederaufbau der Plätze 5, 6 und 10 sowie erneutes Speichern direkt nach Laden vergleichen.

Für jeden Kandidaten zuerst SerpsMods allein, UcpDE allein und anschließend die abgegrenzte Kombination mit derselben Karte und denselben Lords vergleichen. Vor der Bewertung die tatsächlich aktiven Anbieter je Funktion protokollieren. Für Mehrspieler zusätzlich gleiche Einstellungen, tatsächliche Ausführung auf beiden Rechnern, Speichern, Laden und Resync nachweisen. Der ältere lokale Versuch aus den Versionshinweisen reicht für eine Empfehlung im Steam-Multiplayer nicht aus.

**Umgang mit den Quellen** – Die [Lizenzdatei des Projekts](<../../Fremde Mods/CrusaderDE-devCara/LICENSE.md>) weist UcpDE gesondert als GPL-3.0 aus und beschränkt die Weiterverwendung der übrigen privaten Inhalte. Für ein öffentliches Paket bei jedem Einzelprojekt den konkreten veröffentlichten Stand und dessen Lizenz prüfen. Diese Übersicht enthält eigene Bewertungen und verweist auf lokale Quellen. Es wurde kein Fremdcode ins Pack übernommen.
