# Bedarfsgerechter KI-Handel · Vorschlag für CrynCara

**K15 · Experiment auf `ucpde_public` · Hostoption ab Werk aus.** Der [Vergleich](../../Findings/CrusaderDE-devCara-Vergleich.md#k15) beschreibt den Ausgangspunkt. Dieser Entwurf setzt die veröffentlichten Ideen eigenständig in BugfixesAndQoL um. Er enthält keinen übernommenen UcpDE-Code. Ein paralleler Betrieb beider Kaufeingriffe ist wegen der gemeinsamen nativen Schreibstellen für Weizen und Hopfen ungeprüft und nicht vorgesehen.

## Entscheidung

Knappe Betriebsmittel unmittelbar vor einem freien Kauf neu berechnen. SerpsMods korrigiert zuerst offene Aufträge anhand der belegten Herkunft und der bereits gelieferten Menge. Erst dann darf die neue Regel einen freien Kauf übernehmen. Gehandelt wird weiter durch das Spiel. Der eigene Wunsch existiert nur während dieses Aufrufs.

Der größte praktische Gewinn gegenüber einem länger offenen Wunsch ist die klare Zuständigkeit. Ein Bündnispartner kann bis unmittelbar vor dem Kauf liefern. Auch eine inzwischen aktive Mühle, ein pausierter Betrieb, die aktuelle Goldreserve oder ein nachträglich erteilter Bauauftrag fließen in die Entscheidung ein. Nach einem gescheiterten Kauf bleibt keine selbst geschriebene Bestellung für den nächsten Durchlauf stehen. Das vermeidet einen zusätzlichen Zustand für Spielstände und Resync.

**Preis dieser Entscheidung:** Ein ständig offener, sogar unbezahlbarer fremder Auftrag kann Werkstätten warten lassen. Ein Teilkauf, der die Auslöseschwelle erreicht, beendet das Auffüllen zunächst. Der im Vergleich erwogene dauerhafte Zielbestand wäre aggressiver. Erst ein nachgewiesener Versorgungsnachteil rechtfertigt aus meiner Sicht zusätzliche gespeicherte Auftragsdaten.

## Verhalten im Detail

Die Hostoption `EnableWorkshopTrade` braucht den Hauptmod und `EnableAiMarketOverbuyFix`. Der bestehende Schutz bleibt standardmäßig an. `EnableAiProcurement` bleibt ein eigener Zahlungsweg für konkrete angepasste Kosten. Der bestehende Marktvertrag schließt den Editor aus.

1. [MarketBegin](../src/AI/Market/MarketDemandPersistence.cs) lässt die vorhandene Restmengenrechnung laufen. Eine bereits gelieferte Waffe bleibt angerechnet, auch wenn sie sofort in die Rekrutierung geflossen ist. Baustoffe folgen weiter dem aktuellen Materialziel.
2. [BeginWorkshopTrade](../src/AI/Market/WorkshopTrade.cs) lässt jeden verbleibenden Auftrag zuerst zum Zug kommen. Ausnahme sind eindeutig zugeordnete automatische Mangelpakete für Waren aus einem der 15 `sell_all`-Felder. Nur bei gleicher Sitzung, AIC, Quelle und erwarteter Menge dürfen sie außerhalb von Holznotfall und letztem Aufgebot entfallen. Bei einem solchen Mangelauftrag vermeidet die KI den von CrynCara bei der Ratte beobachteten Verlust von 22 Gold pro Mehl (32 Einkauf, 10 Verkauf). Ein expliziter AIC-Kauf, Bau, Fixes-Auftrag oder unbekannter Eintrag bleibt auch dann geschützt. Absichtlich widersprüchliche AIC-Vorgaben können daher weiter zu Verlusten führen.
3. Ohne offenen Auftrag prüft der Mod den normalen Kaufmodus, Notlagen, sehr niedrige Beliebtheit und Budget. Er zählt lebende, dem Käufer gehörende, nicht schlafende Gebäude direkt aus dem Gebäudebestand. Arbeiterbesetzung, Wegzeiten und Ladungen unterwegs werden nicht geschätzt. Es gibt keinen zusätzlichen Zeittakt oder Gebäude-Cache. Der Scan kostet einen Durchlauf pro geeigneter Kaufentscheidung. Eine Zeitmessung auf großen Karten steht aus.
4. Die [Mengenregel](../src/AI/Market/WorkshopTradePolicy.cs) verwendet halbe Einheiten und ganzzahlige Vergleiche. Bei **Bestand < 0,5 × Bedarf** ist das Ziel **gerundet 0,8 × Bedarf**, begrenzt auf die Verkaufsschwelle. Von diesem Ziel wird der Bestand abgezogen. Bei Gleichheit an der Auslöseschwelle entsteht kein Wunsch. Die normale Verkaufshysterese `trade_minimum` wird vorsichtshalber nicht als zusätzlicher Lagerraum ausgegeben.

| Ware | Gewichteter Bedarf | Höchstens auffüllen bis |
|---|---|---|
| Holz | Bogner + Drechsler | `trade_wood_at` |
| Eisen | Schmiede + Rüstungsschmiede | `trade_resources_at` |
| Mehl | Bäckereien, ab einer Mühle halbiert | `trade_flour_at` |
| Weizen | 4,5 je Mühle | kleinerer Wert aus `sell_food_at` und `trade_resources_at` wegen möglicher Umklassifizierung durch Fixes |
| Hopfen | 1,5 je Brauerei | `trade_resources_at` |
| Bier | Gasthäuser, entfällt bei eigener Brauerei | `trade_ale_at` |

5. Zusatzkäufe lassen mindestens **max(200, base_gold_reserves)** übrig. Der Spielerpreis für ein Stück begrenzt die Menge, der tatsächliche Preis der gewählten Menge muss ebenfalls ins Budget passen. Ungültige Preise führen zu keinem Zusatzkauf. Die Reserve beschränkt keine anderen Vanilla-Aufträge. Die Verkaufsgrenzen gelten für neue Zusatzmengen. Bereits angemeldete Vanilla-Mangelpakete werden nur bei `sell_all` unterdrückt.
6. Zuerst kommt die Ware mit der kleinsten relativen Deckung, dann die größere bezahlbare Menge. Bei Gleichstand gilt Mehl, Weizen, Holz, Eisen, Hopfen, Bier. Ein Aufruf erhält höchstens eine Ergänzung. Nach Rückkehr löscht der Mod nur die noch unveränderte Ergänzung ohne neuen Herkunftsnachweis. Der Kauf selbst, Zahlung, Lagerzugang und Verkaufslogik bleiben beim Spiel. Die vorhandene APIShared-Beobachtung genügt. Es gibt keinen zusätzlichen Hook.

## Was unterscheidet den Vorschlag von den bisherigen Varianten?

| Ansatz | Wann wird die Menge bestimmt? | Stärke und Grenze |
|---|---|---|
| A · Vanilla | Mangelzähler oder konkrete Aufträge | Berücksichtigt vorhandene Spielregeln. Bei leerem Lager kommen nach längerer Knappheit nur zwei Mehl. |
| B · UcpDE | Periodisch aus stehenden Betrieben | Kann früh große Pakete anmelden. Ein inzwischen zu großer Wunsch bleibt bis zur Verarbeitung offen. |
| SerpsMods bisher | Herkunft eines konkreten Auftrags und nachfolgende Warenbewegungen | Schützt Rekrutierung, Bau und Lieferungen. Leitet aus Bäckereien allein keinen zusätzlichen Wunsch ab. |
| D · dieser Entwurf | Frischer Bestand im Kaufaufruf nach der Restmengenkorrektur | Schützt die vorhandenen Aufträge und setzt Verkaufs- und Budgetgrenzen. Freie Gelegenheiten können knapp sein. |

**Beispiel mit zehn Bäckereien.** Bei drei Mehl wären ohne Mühle fünf Stück nötig. Kommt bis zum Kauf ein Mehl an, kauft D vier. Bei zwei gelieferten Mehl ist die Schwelle fünf schon erreicht, D kauft null. Eine inzwischen aktive Mühle senkt die Schwelle auf 2,5 und das Ziel auf vier. Bei drei Mehl entsteht dadurch ebenfalls kein Bedarf. Bei einer Verkaufsgrenze vier bleibt ohne Mühle nur ein Stück zu kaufen. Bei `sell_all` entfällt der Zusatzkauf vollständig.

**Bau und Betrieb konkurrieren um Holz.** Ein nachgewiesener Auftrag über 18 Holz hat Vorrang. Treffen acht Holz ein, entscheidet die bestehende Baustoffrechnung über den Rest. Der Betrieb bekommt weder einen zweiten Auftrag über sechs noch einen neuen Herkunftseintrag im Bauauftrag. Erst eine spätere freie Entscheidung prüft den dann tatsächlich verfügbaren Bestand. Das ist konservativer als das im Vergleich erwogene Maximum zweier gleichzeitiger Ziele, insbesondere wenn die Werkstätten mehr Holz anfordern würden als der Bau.

## Eigene Prüfungen am 26.12.2026

**Stand** · Basis `650074953e8766e94976cfc4ee9972ae8e07e591`, Handelscode `a8f9bc219d4bc2be936ad03a0e8dc1561e4bb4fe`, APIShared 0.125.0 (`1a6fde86c018aa38d4f9fa083335011c4f450eb8`), Script Extender 2.15.2, BugfixesAndQoL 1.0.279 als Entwicklungsbuild ohne Versionssprung. SHA-256 der getesteten Mod-DLL `69FDB3A66440AA66F9275CED03154BFBFC78B6A39C3524CE7E0AD40D2584E0AC`. Die geprüfte Spiel-DLL hat SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Kein gleichzeitig aktives UcpDE oder Fixes-Mod im Spieltest.

| Prüfung | Beobachtung |
|---|---|
| [Logik](../tests/AiMarket.Tests/Logic/WorkshopTradeTests.cs) | 290.311 Prüfungen bestanden. Alle sechs Waren, Produktionsketten, Rundung, Budget, Eigentum und Reihenfolge. Das Mengenraster vergleicht 601 Gewichte × 161 Lagerstände mit einer unabhängigen Dezimalrechnung, `sell_all` und einer Verkaufsgrenze. |
| Bestehender Überkaufschutz | Liefergutschrift, erneute Zuweisung desselben Ziels, getrennte Materialziele, Speicherdaten und Ersatz bei Resync bestanden. Der vorhandene Allokationstest bezieht sich auf die bisherige Buchführung. |
| Nativer Vertrag | Alle 22 bestehenden Schreibstellen, Fremdänderungsprüfung, RedBird und Munitionswechsel bestanden. Der zusätzliche Preisaufruf wurde im Spiel geprüft. |
| Bau und Einstellungen | 49 Ressourcen stimmen mit dem Paket überein, 3.569 Einstellungsprüfungen sowie die eingegrenzte Prüfung von Quellgrenzen, Laufzeit, XAML und Hook-Regeln bestanden. MSBuild meldet beim Modbau die Referenzwarnung MSB3277 für Mono.Cecil. Keine Abhängigkeitsänderung vorgenommen. |
| Einzelspieler, [Testcode](../../Testmods/AIMarketAcceptance/src/WorkshopTrade.cs) | Lauf `4aee7ed686db4ae79514058ae5bde977` bestanden. Im pausierten Spielstand `test_dustynoattack2.sav` hatte Spieler 1 zwanzig aktive Bäckereien. Die Testmod ruft die native Kaufentscheidung gezielt auf. Sie prüft keine natürliche Kaufhäufigkeit. |
| Schutz und Reserve | Bei 2.000 Gold und leerem Mehllager kein Eigenkauf mit `sell_all15`. Ein gezielt über die Herkunftserfassung vorbereiteter Mangelauftrag über zwei Mehl entfiel. Ein gleich großer fremder Auftrag ohne Nachweis wurde ausgeführt. Bei 200 Gold kein Zusatzkauf. |
| Kauf und Lieferung | Verkaufslimit eins führte zu genau einem Mehl, 1.968 Gold, Restauftrag null. Der Folgeaufruf blieb ohne Ausgabe. Mit höherer AIC-Reserve und genau 32 Gold Spielraum folgte ein Teilkauf von einem Stück. Nach physischer Zugabe von 20 Mehl kein weiterer Kauf. |
| Speichern | Eigene Testkopie gespeichert und neu geladen. Kein verwaister Mehlauftrag. Die komplette Fallfolge war nach dem Laden erneut erfolgreich. Quelldatei nicht überschrieben. |
| Mehrspieler, [Prüfung](../../Testmods/MultiplayerAcceptance/src/PairedMarketRest4Steps.cs) | `paired-16698283563e`, Host 19/19, Client 14/14, kein Schritt übersprungen. Auf beiden Rechnern aktiv. Spieler 3, Rekrutierung aus 0x40597, fünf Speere, ein reales Bündnisgeschenk von einem Speer sofort verbraucht, Bestand null, Rest vier. Resync in Tick 2.016. Beide Seiten sahen in Tick 6.904 den Kauf genau dieser vier Speere einschließlich Abbuchung. Der Lauf belegt die Erhaltung des Altauftrags bei aktiver Option. Er prüft keinen zusätzlichen Werkstattkauf im Netzwerk. |
| Testumgebung | Im ersten Paarlauf `paired-9218b55e902e` fehlte MakeDesync für den gezielten Resync. Der Katalog verlangt es jetzt vor Spielstart. Die Tests im separaten Worktree verwenden dieselbe Reservierung wie der Hauptarbeitsbaum. Nach den Läufen prüfte der Runner die Wiederherstellung der Installationen. |

### Zehn Bäckereien im echten Spiel

Lauf `9ad1ea82f7784d09a4ccd2679e7397f6` mit [Einzelspielertest](../../Testmods/AIMarketAcceptance/src/WorkshopTrade.cs) bei `7daed53f73cee5d58f78710fafcad47a52714713`. Im pausierten Spielstand standen 20 aktive Bäckereien und zwei Mühlen zur Verfügung. Der Test setzte vorübergehend die Schlafzustände und stellte sie vor dem Speichern wieder her. Alle Betriebe schlafend ergaben selbst bei leerem Lager keinen Kauf. Anschließend blieben genau zehn Bäckereien aktiv. Jeder Lagerstand wurde einzeln mit 2.000 Gold und hohem Verkaufslimit geprüft. Die folgende Reihe war vor und nach dem Laden identisch.

| Mehl vorher, ohne Mühle | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Gekauft | 8 | 7 | 6 | 5 | 4 | 0 | 0 | 0 | 0 |
| Gold danach | 1.744 | 1.776 | 1.808 | 1.840 | 1.872 | 2.000 | 2.000 | 2.000 | 2.000 |
| Offene Mehlbestellung | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

Mit einer wieder aktivierten Mühle und drei Mehl blieb das Gold bei 2.000. Bei zwei Mehl folgte der Kauf von zwei auf vier für 64 Gold. Auch diese Folge bestand vor und nach dem Laden. Die vorangehenden Fälle zu fremden Aufträgen, Budget und Lieferung liefen jeweils ebenfalls mit.

Der Mehrspielertest stammt aus `9f9f4794362f7d00591dad8ce438ca2342d9bc5e`. Die gemeinsame Reservierung stammt aus `bbbda27f2188fff30ff6de327d3305c24cdfcd86`.

### Wiederholen

1. Im Branch das geprüfte APIShared-Paket bereitstellen. Für den lokalen Worktree zeigte `APIShared` auf das vorhandene SDK. Die angegebene Revision ist dessen Git-Basis bei paralleler Entwicklung. SHA-256 der verwendeten APIShared.dll `7E3DF0524F87DCCAD51276A5A1D34C220A7CDD75FBC79342E042D158E3C69CA2`. Das Spiel nicht parallel verwenden. Den Ausgangsspielstand und für den Paarlauf das Profil [SerpMarketRest4](../../Testmods/AIMarketAcceptance/Fixtures/SerpMarketRest4) bereitstellen.
2. Für den Entwicklungsbuild das Projekt mit `dotnet msbuild BugfixesAndQoL/BugfixesAndQoL.csproj /t:Build /p:Configuration=Debug` bauen. Bei getrenntem SDK die MSBuild-Eigenschaften `ApiSharedDir` auf den Pluginordner und `ModWorkspaceRoot` auf den SDK-Workspace setzen.
3. `$layout` bezeichnet einen separaten Pluginordner mit `000shcdese` und dem so gebauten `BugfixesAndQoL_Serp`. In `$pairLayout` zusätzlich `MakeDesync_Serp` aus Testmods aufnehmen. Die Testwerkzeuge liefern ihre jeweilige Suite und das API-Paar selbst aus. Vor einem Lauf den gemeinsamen Reservierungsstatus prüfen. Bei Wartestatus die Job-ID über `Tests.ps1 wait` weiterführen.

```powershell
$api = (Resolve-Path ./APIShared/BepInEx).Path
dotnet run --project BugfixesAndQoL/tests/AiMarket.Tests/Logic/AiMarket.Logic.Tests.csproj -c Release
./BugfixesAndQoL/Test-Modsettings.ps1 -ApiSharedDir "$api/plugins/APIShared_Serp"
dotnet build BugfixesAndQoL/tests/AiMarket.Tests/Native/AiMarket.Native.Tests.csproj -c Release "/p:ApiSharedDir=$api/plugins/APIShared_Serp"
& ./BugfixesAndQoL/tests/AiMarket.Tests/Native/bin/Release/net481/AiMarket.Native.Tests.exe
./Tests.ps1 doctor -Json
./Tests.ps1 status -Json
./Tests.ps1 build -Test AIMarketAcceptance.workshop-trade -ApiRoot $api
./Tests.ps1 run -Test AIMarketAcceptance.workshop-trade -ApiRoot $api -PluginLayout $layout -Timeout 320 -Json
./Tests.ps1 build -Test paired-market-rest4-host -ApiRoot $api
./Tests.ps1 run -Test paired-market-rest4-host -ApiRoot $api -PluginLayout $pairLayout -Timeout 320 -Json
```

## Was wir zusammen entscheiden sollten

- **Vorrang.** Soll eine dauerhaft unbezahlbare Bestellung andere, erschwingliche Waren blockieren dürfen? Vor einer Änderung die Dauer blockierter Käufe in den Langzeitläufen messen.
- **Verkauf.** Soll `sell_all` auch explizite AIC-Kaufwünsche aufheben? Mein Vorschlag schützt sie und lässt die Entscheidung über widersprüchliche Profile beim Lord-Autor. Für die Ratte getrennt prüfen, ob automatische Mehlkäufe und anschließende Verlustverkäufe wegfallen.
- **Reserve.** Sind 200 Gold als verbleibender Mindestbetrag zu streng? UcpDE prüft die Eintrittsschwelle. D begrenzt zusätzlich die bezahlbare Menge. Das kann bei armen Lords den Aufbau verzögern.

Für eine Balanceentscheidung Szenarien mit und ohne Mühle mit identischer Karte und Startlage je Variante mehrfach ausführen. Vanilla, bisherige SerpsMods, B und D in getrennten Konfigurationen messen. Neben Leerlauf, Brot, Einkäufen, Verkäufen, Gold und Wartezeiten auch Wiederaufbaukosten der Mühle und verfügbare Kaufgelegenheiten protokollieren. Median und Streuung je Aufbau getrennt ausweisen. Die Langzeitreihe, Wirtschaftlichkeit aller sechs Waren, eigene Preis-Modifikatoren und die Kombination mit installiertem Fixes-Mod sind mit den hiesigen Funktionsprüfungen noch offen.
