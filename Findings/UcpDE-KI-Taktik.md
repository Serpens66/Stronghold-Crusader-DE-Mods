# KI-Taktik · Raubziele und Belagerungstürme

Entwurf vom 28.12.2026 auf `ucpde_public`. Die Implementierung ist eigenständig. Die ersten Tests verwendeten SerpsMods mit den neuen Regeln ohne UcpDE und ohne Fixes-Mod. Die bestehenden Überschneidungen bei Befehlen und Hooks bleiben für eine gemeinsame Veröffentlichung relevant.

<a id="k35"></a>

## K35 · Ersatz für ein gescheitertes Raubziel

[Profile](../BugfixesAndQoL/src/AI/Raid/RaidFocusProfiles.cs) · [Entscheidung](../BugfixesAndQoL/src/AI/Raid/AiRaidRetargetFixRuntime.cs) · [Vergleich](CrusaderDE-devCara-Vergleich.md#k35)

**Bedienung.** Bei eingeschalteter Raubzielkorrektur vor der Partie im Hostfeld „Raubziele nach Lordprofil“ eine Zuordnung eintragen. Das Feld ist ab Werk leer. Beispiel für eine allgemeine Vorgabe und zwei Ausnahmen ist `*=Food,2=Industry,3=Native`. Die Zahlen sind die positiven AIC-Kennungen aus dem Spielzustand des Angreifers (`r_AILordMinusOne`), keine Startplätze. Für selbst erstellte Lords die Zuordnung vor dem Übertragen eines Presets prüfen. Eine feste Nummer ist keine dauerhaft eindeutige Identität einer Lorddatei.

| Eintrag | Entscheidung |
|---|---|
| Leer, keine Übereinstimmung oder `Native` | Bisherige Reihenfolge. Eine konkrete Ausnahme geht vor dem Stern. |
| `Food` | Unter anderem Kornspeicher, Mühlen, Bäckereien und Farmen zuerst |
| `Industry` | Unter anderem Steinbrüche, Eisenminen und Waffenbetriebe zuerst |
| `HighValue` | Bestimmte Gebäudetypen wie Waffenkammer, Kaserne, Markt und Kirchen zuerst. Es gibt keine Berechnung eines Goldwerts. |
| Doppelte Kennung, ungültige Kategorie oder Syntax | Gesamte Zuordnung verwerfen und den Grund als `AI_RAID_PROFILE_INVALID` melden. Die Raubzielkorrektur bleibt aktiv. |

**Warum die Entscheidung hier fällt.** Die native Liste aus 0x29190 prüft die Nahkampferreichbarkeit noch nicht. 0x2C620 wählt anhand einer von drei Tabellen mit je 47 Typen. Bei gleichem Rang gewinnt der letzte Eintrag. Der Stamm kann ein Ziel schon gespeichert haben, obwohl der Angriff über 0x3E200, 0x199C70 und 0x11E960 keinen brauchbaren Angriffspunkt ergibt. Erst 0xDA020 und 0x123090 ermitteln und bewerten die möglichen Positionen. [Audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/RAID_RETARGET.md)

Nach einer belegten Ablehnung prüft der vorhandene Fix Spieler, Gruppe, Zielidentität und Kandidatenliste. Der Entwurf zieht dann die gewünschte Kategorie nach vorn. Die relative Reihenfolge innerhalb beider Teile bleibt erhalten. Der unveränderte Befehlsweg prüft unmittelbar vor dem Versuch erneut Identität, Eigentümer und bereits abgelehnte Ziele derselben Gruppe. Ein neuer Versuch gegen ein unerreichbares Vorzugsziel kann also stattfinden. Erst die Rückmeldung des Spiels entscheidet, ob die Gruppe weiter suchen darf. Maximal vier Versuche pro Gruppe und Tick. Ein unbekanntes Ergebnis ist kein Beweis der Unerreichbarkeit.

**Abgrenzung.** Die Erstauswahl und ein funktionierender Angriff bleiben bestehen. Das Profil ersetzt weder die Distanzsuche von Nearest Raid Target noch UcpDEs Risikoabwägung oder Truppteilung. Lokale `.lordjson`-Dateien werden nicht auf jedem Rechner unabhängig gelesen. Die Hosteinstellung erlaubt einen gemeinsamen Test ohne Abhängigkeit von einem Fremdmod. Der Host kann jetzt den festen Fokus aus einer ausgewählten Datei übernehmen. Nur ein System sollte den Angriffsbefehl absetzen.

### Einmaliger Import durch den Host

[Import](../BugfixesAndQoL/src/AI/Raid/RaidFocusImport.cs) · [Eingabe](../BugfixesAndQoL/src/Settings/BugfixesAndQoLViewModel.cs) · [Beispiellord](../Testmods/InGameTestFramework/Fixtures/DiagTowerSiege/DiagTowerSiege.lordjson)

1. Vor dem Spiel etwa `*=@DiagTowerSiege,2=Industry,3=Native` eintragen und das Feld verlassen. Das Beispiel ergibt `*=Food,2=Industry,3=Native`.
2. Der Host sucht `DiagTowerSiege/DiagTowerSiege.lordjson` in `CustomLords` und `ExtendedLords` unter den lokalen Spieldaten. Bei abweichenden Namen geht auch `2=@Ordner/Datei`. Die linke Seite bestimmt weiterhin, für welche Angreifer der Fokus gilt. Der Dateiname stellt keine automatische Verbindung zu einem Lobbyplatz her.
3. Der Block `"aictactics":{"RaidTargetPolicy":"NearestReachable","RaidFocus":"Food"}` liefert die Kategorie. Die Schreibweise mit `AICTactics_` bei den Feldnamen funktioniert ebenfalls. Ohne Policy oder mit `Native` bleibt die Spielreihenfolge bestehen. `RandomNearby`, `Opportunistic` und `NearestReachable` erlauben den festen Fokus. Deren Suchverfahren, Gewichtungen und Zufallsentscheidungen werden nicht importiert.
4. Übertragen und gespeichert wird die aufgelöste Zuordnung. Nach einer Änderung der Lorddatei den Import wiederholen. Auf dem Client ist die Datei dafür entbehrlich. Ein tatsächlich als Gegner ausgewählter eigener Lord kann unabhängig davon die üblichen Spieldateien benötigen.

Bei fehlender oder doppelter Datei, ungültigem JSON, fehlendem Taktikblock, unzulässiger aktiver Kategorie oder mehrfach vergebenem AIC-Schlüssel bleibt die vorherige Eingabe wirksam. Die Grenzen liegen bei 512 Zeichen, acht verschiedenen Dateiverweisen und 1 MiB pro Datei. Die Tests decken unter anderem den Wechsel zwischen beiden Ordnern, mehrdeutige Feldnamen und Unicode-Pfade mit 254 und 314 Zeichen ab. Der Import ist ausschließlich an das Eingabefeld gebunden. Ein synchronisierter Wert löst keinen Dateizugriff aus.

<a id="k51"></a>

## K51 · Ist die vorgesehene Seite nutzbar?

[Prüfer](../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeDockPolicy.cs) · [KI-Planung](../Pathfinding/src/UnitCommands/Siege/DiagonalSiegeTowerAiTargets.cs) · [Vergleich](CrusaderDE-devCara-Vergleich.md#k51)

Die vorhandene Hostoption für diagonales Andocken bleibt ab Werk aus. Bei aktiver Option verwenden KI-Planung und diagonales Andocken dieselbe Prüfung der Kontaktlinie und der Brückenfläche.

- **Anfahrt.** Die KI ergänzt nach 0x10DF60 Kandidaten für diagonale Mauern. Eine Zeile für die Südostseite benötigt einen erreichbaren Standplatz genau dort. Früher genügte bei gesperrtem Südosten ein Treffer auf der Nordwestseite. Der Gegenfall ist in allen vier Richtungen nachgestellt.
- **Übergang.** Alle drei Kontaktfelder der diagonalen Brücke müssen aktive Mauerfelder sein. Eines muss ohne das hohe Zinnenbit 0x400000 auskommen. Die zweite Mauerreihe ist kein Ersatz. Das 3×3-Feld und die beiden zusätzlichen Deckfelder müssen innerhalb der aktiven Karte liegen und die Hindernisprüfung bestehen. Die bestehende Ausnahme für den durchlässigen Gebäudetyp bleibt erhalten.
- **Umplanung.** Eine abgelehnte Seite erzeugt keine neue Zeile und verbraucht keinen Abstandseintrag. Die Suche läuft mit der anderen Seite und den übrigen Mauerfeldern weiter. Bei der nächsten Planung ist ein freigewordener Platz sofort wieder zulässig. Keine Sperre allein aufgrund der Wartezeit einer Kolonne.
- **Grenze.** Ein erfolgreicher nativer Achsentreffer aus 0x181E30 behält Vorrang. Ein bestätigter niedriger Kontakt ist eine geometrische Voraussetzung. Er beweist keinen durchgehenden Weg einer bestimmten Einheit bis zum Lord. Eine laufende Kolonne, das Folgen des Heeres und UcpDEs Zeitsteuerung werden nicht übernommen. Die zusätzliche Prüfung verändert keine gespeicherten Zustände und setzt keinen neuen Hook. [Audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/CRENELATED_WALLS.md)

## Gemeinsamer Betrieb mit CrynCara

| Funktion | Zuständigkeit für den gemeinsamen Entwurf | Warum |
|---|---|---|
| Raubziel | CrynCaras Lorddatei liefert die Kategorie. Die Spiel-KI wählt zuerst. Serps bestehende Korrektur entscheidet über einen Ersatzbefehl. | UcpDEs `KiRaub.cs` kann die Zielkennung des Trupps selbst ändern und über `0x199C70` einen Befehl senden. Ein zweiter Entscheider könnte einen soeben korrigierten Auftrag wieder verändern. Beim Test der Kombination den UcpDE-Befehlsweg für dieselben Gruppen ausnehmen. |
| Turm | Pathfinding übernimmt Platzprüfung und Deck. Eine spätere Geleitlogik darf den Zustand beobachten und nach einem bestätigten Verlust neu planen. | UcpDEs `Belagerungstuerme.cs` und Pathfinding beanspruchen beide den Einstieg `0x181E30`. Die gemeinsame Fassung braucht einen einzigen Hook. Vor einem gemeinsamen Lauf die zweite Registrierung entfernen und die Live-Bytes prüfen. Eine ausgeschaltete Spieloption allein garantiert das nicht. |

Der Profilimport verwendet Daten aus dem Lordformat. Er benötigt keine UcpDE-DLL. Ein gemeinsamer Lauf beider unveränderter Hook-Pakete ist dadurch nicht freigegeben. Für einen Austausch von Quellcode die Lizenzfrage vorab mit CrynCara klären.

## Nachweise vom 28.12.2026

| Teil | Beobachtung |
|---|---|
| Raubziele | [Profiltests](../BugfixesAndQoL/tests/AiRaidRetarget.Tests/Program.cs) bestanden. Leeres Profil, fehlerhafte Listen, Vorrang einzelner Lords, gleichrangige Mühlen und zwei unabhängige Kandidatenlisten. Zusätzlich 23 Aktivierungs- und 27 Absicherungsprüfungen bestanden. |
| Einstellungen | Im ursprünglichen Lauf 3.588, mit dem neuen Importfeld 3.579 Prüfungen der gebauten Mod, Einstellungen und XAML bestanden. Die Prüfung erfasst nun auch eigenständige Textfelder. Die Zahl umfasst den gesamten geprüften Einstellungsbereich. |
| Andocken | [Bewegungstests](../Pathfinding/tests/Movement.Tests/DiagonalSiegeDockTests.cs) ohne Fehler. Vier Richtungen mit jeweils acht Zinnenmustern, isolierte Rückseite, zerstörte Mitte, blockiertes und wieder freies Deck sowie inaktive Randfelder. Das ursprüngliche Durchlassen inaktiver Felder wurde für die zusätzliche diagonale Fläche bewusst verschärft. |
| [Spieltest](../Testmods/RuntimeAiAcceptance/src/TacticsSteps.cs) | `SP-ai-tactics` im pausierten `test_dustynoattack2.sav`, Lauf `ae7ebe6c42294e869a72ef51f9a958ca`, vier von vier Schritten bestanden. Bei AIC 31 kam `*=Food` an. Eine absichtlich umgekehrte Testliste aus vorhandenen Gebäuden erhielt die Bäckerei zuerst. Die aktivierte Turmregel fand auf 2.247 Mauerfeldern 1.789 geeignete Kontaktlinien. Die beiden Diagonalen eines Feldes werden separat gezählt. Das sind keine 1.789 bestätigten Standplätze. |
| Testkorrekturen | Im ersten Lauf konnte die Testmod den Zeigerkonstruktor nicht direkt auflösen. Der Kartenzugriff wird jetzt zentral erzeugt. Im zweiten Lauf war die interne Methode zum Dekodieren der Koordinaten für den Test nicht sichtbar. Die explizite Abfrage mit Sichtbarkeitsprüfung behob das. Nach dem erfolgreichen Lauf wurden Installation und Einstellungen verifiziert zurückgesetzt. |

### Weitere Prüfungen im Spiel

| Lauf | Beobachtung |
|---|---|
| `SP-pathfinding-diagonal-tower-ai` · `8cc533edc4684c1791b8f58960a968b6` | 31 von 31 Schritten bestanden. Der Test steuert einen bemannten KI-Turm. Nach dem Turmverlust blieben in den drei Abbauprüfungen keine Andockmarkierungen zurück. |
| `MP-diagonal-tower-host` · `paired-35ba0cecb991` | Zwei Rechner auf `4spielerkarte.map`, Host 18/18 und Client 11/11. Beide durchliefen den synchronisierten Aufbau mit Zinnen und Übergang. Der Test setzt gezielte Befehle und prüft keinen autonomen KI-Angriff. Beide Installationen wurden anhand der Dateiprüfsummen wiederhergestellt. |
| `SP-pathfinding-diagonal-tower-saveload` · `343af51c932b40478eaa68ab9ad90913` | 35/35. Drei Speerträger warteten 1.300 Simulationsticks vor dem Turm. Beim Speichern stand Nr. 27 auf (376,317). Er erreichte nach dem Laden (374,314) ohne neuen Befehl. Nr. 28 und 29 erhielten danach nacheinander den Marschbefehl und erreichten dasselbe Feld. Turmfläche und erreichbare Mauerfelder blieben auch beim zweiten Laden mit Zinnen gleich. |
| `SP-pathfinding-diagonal-tower-ai-siege` · `3bb041d2a01a440cbf3d548c243502ee` | 20/20. Die KI DiagTowerSiege griff den angelegten Mauerring selbstständig an. Nach rund 19.087 Beobachtungsticks dockte Turm 273 auf (297,405) an. Drei erreichbare Übergänge bei (296,402), (295,403) und (294,404). Die vier Kamerarichtungen zeigen den Anschluss. Beobachtet wurde das Andocken, der Durchmarsch einer kompletten KI-Armee war kein Erfolgskriterium. |
| `MP-raid-focus-host` · `paired-7e307dc59f73` | Host 20/20, Client 13/13, beide mit Fixes 1.31.1.0. Der Client setzte vor dem Beitritt `*=Industry`. Der Host importierte `*=@DiagTowerSiege`. Beide lasen in der echten Netzwerkpartie `*=Food` aus und bestanden anschließend den Turmtest. Dies prüft die Synchronisierung der Einstellung und den Übergang, keine KI-Ersatzentscheidung im MP. |
| `SP-ai-tactics` · `52eca914d67744a8ad5be06a2599491b` | 4/4 mit Fixes 1.31.1.0. Ungültige Eingabe bewahrte Industry. Import ergab Food. Zwei echte KI-Nahkampfgruppen erhielten Befehle gegen getrennte Ziele. Der Verlust des ersten Ziels und die spätere Ersatzwahl der zweiten Gruppe sind unten getrennt ausgewertet. |

<a id="raid-mp"></a>

### Autonomer KI-Raubzug im Multiplayer

**Bestanden am 28.12.2026.** [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-raid-autonomous-host.json) · [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-raid-autonomous-client.json) · [Trefferprüfung](../Testmods/MultiplayerAcceptance/src/PairedRaidFarmSteps.cs) · [Paarvergleich](../Testmods/InGameTestFramework/tools/RaidFarmEvidence.ps1)

Lauf `paired-1936c75bb98b` mit zwei Rechnern, 30/30 Schritten auf dem Host und 20/20 auf dem Client. Testquellen `fd226a434d6456d60e1243b28f20787329ae9c03`. Produktionsstand `f002f21320941f064a7e7806e880dc46409ec33f`, BugfixesAndQoL 1.0.279, Fixes 1.31.1, Script Extender 2.15.2 und APIShared 0.127.5. Die geprüfte Spiel-DLL und der SDK-Commit sind unten angegeben.

Auf `4spielerkarte.map` spielten zwei verbündete Menschen gegen KI 3 mit dem Testlord `RaidTunnelersGuild`. Die Startplätze waren 0, 2 und 1. Beide Rechner bestätigten die aktive Raubzielkorrektur, `*=Food`, die Tunnelgräber-Zulassung und das KI-Profil mit Gilde. Der Host baute regulär einen Apfelhof bei (390,367) mit Gebäudeanker (385,362). Die KI übernahm Rekrutierung, Gruppenbildung, Zielwahl und Angriff selbst. Der Test erzeugte keine Kampfeinheit und erteilte keinen Angriffsbefehl.

| Simulationstick | Auf beiden Rechnern beobachtet |
|---|---|
| 4.900 | Erste Stichprobe mit Tunnelgräber 1036 in Gruppe 4489/1138, Raubslot 184. |
| 5.975 | Angriffszustand 107, Zielkennung 1051 des Apfelhofs von Spieler 1, noch 100 Trefferpunkte. |
| 5.996 | Die Schadensmeldung für Gebäude 54/1051 nennt dieselbe KI und Gruppe. Die Trefferpunkte sinken von 100 auf 80. |

**Synchronität.** 242 von 242 gemeinsamen Stichproben im Abstand von jeweils 25 Ticks stimmten überein. Die neun zusätzlichen Client-Stichproben ab Tick 6.075 liegen hinter der letzten Hostmessung und sind vom Vergleich ausgenommen. Keine Stichprobe zeigte einen Tunneleingang. Die Installationen beider Rechner wurden per Dateiprüfsummen verifiziert wiederhergestellt. Alle 18 Offline-Tests des Laufwerkzeugs bestanden.

**Aussagegrenze.** Der Hof war erreichbar. Es gab keinen belegten Ersatzbefehl. Der Test zeigt einen funktionierenden autonomen Raubzug bei aktivem Profil. Er belegt weder einen Einfluss von Food auf die Erstauswahl noch die Ersatzwahl in einer Netzwerkpartie. Die gezielt ausgelöste Ersatzwahl im Einzelspieler ist separat dokumentiert.

**Wiederholung.** Für `$raidLayout` die Pluginordner 000shcdese, BugfixesAndQoL_Serp und fixes bereitstellen. Der Generator stellt die geprüfte Gildenburg und das KI-Profil bereit. Die Tests verwenden die oben verlinkten Szenarien aus dem Katalog. Die vom Generator zusätzlich ausgegebenen Guild-Szenarien haben andere Einstellungen. Wie bei den übrigen Tests über die gemeinsame Warteschlange starten.

```powershell
./Testmods/InGameTestFramework/tools/New-RaidPairedScenarios.ps1 -Case Guild
./Tests.ps1 doctor -Json
./Tests.ps1 status -Json
./Tests.ps1 build -Test MP-raid-autonomous-host -ApiRoot $api
./Tests.ps1 run -Test MP-raid-autonomous-host -PluginLayout $raidLayout -ApiRoot $api -Timeout 850 -Json
```

<a id="raid-retry-mp"></a>

### Automatische Ersatzwahl nach unerreichbarem Raubziel im Multiplayer

**Bestanden am 29.12.2026.** Lauf `paired-625bde161bbe`, Host 34/34, Client 23/23. [Host](../Testmods/MultiplayerAcceptance/scenarios/MP-raid-retry-host.json) · [Client](../Testmods/MultiplayerAcceptance/scenarios/MP-raid-retry-client.json) · [Testaufbau und Beobachter](../Testmods/MultiplayerAcceptance/src/PairedRaidRetrySteps.cs) · [Auswertung](../Testmods/InGameTestFramework/tools/RaidFarmEvidence.ps1).

Friedrich rekrutierte seine Ritter selbst. Der Test gab seiner lebenden Raubgruppe einmalig den eingeschlossenen Apfelhof als Erstziel vor. Die Mod erkannte das Scheitern und wählte den offenen Hof selbst. Der Test gab weder das Ergebnis der Wegsuche noch den Ersatzbefehl vor. Damit ist die automatische Korrektur im Multiplayer belegt. Der vorherige [autonome Lauf](#raid-mp) prüfte die eigenständige Erstauswahl separat.

| Tick | Übereinstimmender Befund auf beiden PCs |
|---|---|
| 600 und 650 | Der zweite Hof 89/1105 am Anker (425,384) war von 60 Mauerfeldern des Hosts umschlossen. Der offene Hof 88/1096 stand bei (385,362). |
| 3.540, 3.820 und 6.980 | Der Test ersetzte vor dem Erstbefehl jeweils ein fehlendes Mauerstück. Beim Zielwechsel war der Ring vollständig. |
| 7.680 | Rittergruppe 4321/3150 in Raubslot 180 erhielt den Auftrag gegen 89/1105. Die native Suche meldete einmal keinen Angriffspunkt, null gültige und null unklare Ergebnisse. Die Mod verarbeitete den offenen Versuch noch im selben Tick und bestätigte für 88/1096 einen gespeicherten Ersatzbefehl mit Angriffspunkt. |
| 7.700 | Die beiden Ritter 2031 und 2108 führten die globale Zielkennung 1096. Der Hof hatte noch 100 Trefferpunkte. |
| 9.179 | Dieselbe Gruppe traf 88/1096. Die Trefferpunkte fielen von 100 auf 30. |

**Prüfumfang.** Alle 372 gemeinsamen Stichproben im Abstand von 25 Ticks stimmten überein. Acht spätere Client-Stichproben hatten keinen Hostvergleich. Die Paarprüfung verlangt identische Gruppen-, Gebäude- und globale Kennungen, denselben Slot sowie dieselben Wechsel- und Trefferticks. Ein Treffer allein reicht nicht. Die [Offline-Prüfung](../Testmods/InGameTestFramework/tools/Test-RaidFarmEvidence.ps1) akzeptierte das passende Paar und wies zehn fehlerhafte Kombinationen zurück. Die 18 Tests des Laufwerkzeugs bestanden ebenfalls. Beide Installationen wurden nach dem Lauf anhand der Dateiprüfsummen wiederhergestellt.

**Einordnung.** Die Simulation verwendete die aktive Raubzielkorrektur mit `*=Food`. Beide Höfe gehören zur selben Kategorie. Der Lauf misst keinen Vorteil gegenüber einer anderen Profilpriorität. Weil der Test den ersten Befehl direkt vor dem Korrekturaufruf im Simulationstick auslöste, lässt sich aus dem Wechsel im selben Tick keine allgemeine Reaktionszeit ableiten.

**Verworfene Versuche.** Ein Spielstart blieb vor der Lobby hängen. Die ersten Maueraufbauten scheiterten an einem verweigerten Feld und einer Geländekante. Ein regulärer Angriff traf den offenen Hof ohne nachgewiesenen Zielwechsel. Bei einem vorgegebenen Erstziel gegen Spieler 1 und nativem Gegner 2 brach die Mod erwartungsgemäß ohne Ersatzbefehl ab (`nativeTargetPlayerMismatch:2/1`). Weitere Läufe zeigten einen zu späten Erstbefehl, eine Lücke im Ring und einen Auftrag ohne bestätigte Ablehnung unmittelbar nach der Rekrutierung. Der endgültige Aufbau prüft die Allianz, den nativen Gegner, beide Hofidentitäten und die geschlossene Mauer. Er wartet mindestens 200 Ticks ab der ersten beobachteten aktiven Rittergruppe und mindestens 50 Ticks nach der letzten Reparatur.

**Wiederholung.** Teststand `9b49151fb9d5aa901b4d62413de22a11a63bc801`, Produktionsstand `0e877bcb36e8344f1176738d6c482fa03b31def5`. Gleiches Pluginlayout und SDK wie beim autonomen Lauf. Auf `4spielerkarte.map` verbünden sich der Client und Friedrich gegen den Host. Startplätze 0, 2 und 1. Die Tunnelgräber-Zulassung ist aus. Der Host baut beide Höfe regulär. Die zweite Parzelle wird vor Ort auf geeigneten Baugrund einschließlich Mauerumfeld geprüft. Feste Gebäude-IDs und Trefferzeiten sind keine Voraussetzung für weitere Läufe.

Im vollständigen Workspace stellt der Generator mit `-Case FarmControl -FarmX 390 -FarmY 367` die beiden Dateien bereit. Im schmalen Worktree wurden die identischen Dateien aus dem Hauptworkspace unter `Testmods/InGameTestFramework/obj/RaidLordBundle/CustomLords/RaidFarmControl` als `RaidFarmControl.lordjson` und `RaidFarmControl.aivjson` bereitgestellt. Quellen sind `Helpers/VanillaAICExporter/Exports/20260810_180435_game-steam-24651686/Frederick.lordjson` und `CastlePlanner/BepInEx/plugins/CastlePlanner_Serp/VanillaAIV/frederick1.aivjson`. Der Paarläufer prüft beide SHA-256-Werte. Die generierten FarmControl-Szenarien dienen einem anderen Prüfziel. Für den Wechsel die folgenden Katalogtests verwenden.

```powershell
./Testmods/InGameTestFramework/tools/Test-RaidFarmEvidence.ps1
./Tests.ps1 doctor -Json
./Tests.ps1 status -Json
./Tests.ps1 build -Test MP-raid-retry-host -ApiRoot $api
./Tests.ps1 run -Test MP-raid-retry-host -PluginLayout $raidLayout -ApiRoot $api -Timeout 880 -Json
```

### Was der Raid-Test im Einzelspieler belegt

- In der geladenen Partie nutzte der Test zwei freie Raid-Rollen von KI 2. Die Spiel-KI rekrutierte die Testgruppen nicht selbst. Der Test erzeugte Speerträger, wartete auf die native Initialisierung und prüfte die Gruppen über die Erkennung der Mod.
- Stamm 11 erhielt Gebäude 404, Stamm 12 Gebäude 330. Der Test zerstörte 404. Die Prüfung lehnte 404/676467 anschließend ab und akzeptierte weiterhin 330/17602. Das zweite Gebäude fehlte jedoch in der nativen Liste von 100 Zielen. Die Warnung `selectedBuildingMissingFromCandidateList:330/100` zeigt den vorgesehenen Abbruch ohne Ersatzversuch. Die Existenz allein genügt also nicht.
- Danach gab der Test Stamm 12 Angriffsaufträge aus der echten Kandidatenliste, bis das Spiel keinen Angriffspunkt fand. Das betraf Kirche 19. Die Korrektur bestätigte einen Ersatz und der Stamm speicherte das lebende Ziel 243/8481, eine Weizenfarm. Der Test prüft die geänderte Identität und den Erfolg der Korrektur. Den Gebäudetyp protokolliert er separat. Die Weizenfarm passt zu Food. Ob die unveränderte Spielreihenfolge in dieser Situation dasselbe ergeben hätte, wurde nicht gemessen.
- Im ersten Importlauf fehlte die Normalisierung der von Unity gelieferten Schrägstriche. Ein zusätzlicher Test reproduzierte den Fehler und bestand nach der Korrektur. Im ersten Angriffslauf waren die neu erzeugten Einheiten noch nicht kampfbereit. Die Prüfung wartet jetzt auf den echten Lebenszustand und prüft die globale Kennung erneut. Alle eigenen Läufe meldeten eine verifizierte Wiederherstellung. Der temporäre Lord und die vier Testlayouts wurden entfernt.

**Stand und Wiederholung.** Raid-Spieltest `cd582d53c06bd2aae32d6fc90de53c517290cc18`, MP-Profiltest `acc2640a8c5f80bafee2c4b20ee5e95b5e456125`. Kolonnentest `d2c223d1bf5bafaa716942865b60f86a9ed2fe37`, Pfadkorrektur `b1c30fc7f7416da60202d9b7591e139f0fca8be6`. Import `ac9d76d165dc06a1bf5bb2d3641ee96b7c37e6a8`. Basis des Auftrags `24ddec7e9073b9121a791747ae331396eb197184`. K35 `731788a3a383c38b3d0dcb479a6c672a6016ed11`, K51 `0c4b7dd43e4afd7af86274788936925e9415917a`, Spieltest `c2dd5f06d1ed804c1987fabe336a24e577b6ff44`. Script Extender 2.15.2 und APIShared 0.127.5 bei `93b8b1be77b5c00ddf7e5bf82d10321875f35bb7`. Spiel-DLL SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Beide Mods als Debug-Entwicklungsbuild ohne Versionswechsel. Der Pathfinding-Build meldete CS0162 in Moved.RegionFallback und CS0649 in FormationRuntime.Preview und DebugLogHelper.

Im Worktree die geprüften Quellen verwenden. `$workspace` zeigt auf den Hauptworkspace mit APIShared, `$game` auf die Installation. Für die Turmtests in `$layout` die drei Pluginordner 000shcdese, BugfixesAndQoL_Serp und Pathfinding_Serp aus Extender und den beiden frischen Builds bereitstellen. Für die beiden Profiltests enthält `$mitFixes` zusätzlich den installierten Ordner `fixes`. APIShared und Testmodule liefert der Runner.

Die Szenarien nutzen `4spielerkarte.map`, den vorhandenen Testlord `DoNothing` und für die Profiltests bzw. die autonome Belagerung auf dem Host den Ordner [DiagTowerSiege](../Testmods/InGameTestFramework/Fixtures/DiagTowerSiege) unter `CustomLords`. Nur in ein freies Ziel kopieren und danach die unveränderte Testkopie wieder entfernen. Für die Raid-Prüfung muss außerdem `test_dustynoattack2.sav` vorhanden sein. Die Szenarien einzeln in die gemeinsame Warteschlange stellen. Bei `waiting` den Auftrag mit `./Tests.ps1 wait -Job $id -Seconds 75 -Json` weiterführen.

```powershell
$api = "$workspace/APIShared/BepInEx"
$sdk = "$api/plugins/APIShared_Serp"
foreach ($mod in 'BugfixesAndQoL','Pathfinding') {
    dotnet msbuild "$mod/$mod.csproj" /t:Build /p:Configuration=Debug "/p:ApiSharedDir=$sdk" "/p:ModWorkspaceRoot=$workspace"
}
./BugfixesAndQoL/tests/AiRaidRetarget.Tests/Run.ps1 -GameDir $game -ExtenderDir "$game/BepInEx/plugins/000shcdese" -ApiSharedDir $sdk
./BugfixesAndQoL/Test-Modsettings.ps1 -ApiSharedDir $sdk
dotnet msbuild Pathfinding/tests/Movement.Tests/Movement.Tests.csproj /t:Build "/p:ApiSharedDir=$sdk" "/p:ModWorkspaceRoot=$workspace"
Push-Location Pathfinding
try { & ./tests/Movement.Tests/bin/Movement.Tests.exe } finally { Pop-Location }
./Tests.ps1 doctor -Json
./Tests.ps1 status -Json
./Tests.ps1 build -Test SP-ai-tactics -ApiRoot $api
./Tests.ps1 build -Test SP-pathfinding-diagonal-tower-saveload -ApiRoot $api
./Tests.ps1 run -Test SP-ai-tactics -PluginLayout $mitFixes -ApiRoot $api -Timeout 390 -Json
./Tests.ps1 run -Test SP-pathfinding-diagonal-tower-ai -PluginLayout $layout -ApiRoot $api -Timeout 430 -Json
./Tests.ps1 run -Test SP-pathfinding-diagonal-tower-saveload -PluginLayout $layout -ApiRoot $api -Timeout 550 -Json
./Tests.ps1 run -Test SP-pathfinding-diagonal-tower-ai-siege -PluginLayout $layout -ApiRoot $api -Timeout 1700 -Json
./Tests.ps1 run -Test MP-diagonal-tower-host -PluginLayout $layout -ApiRoot $api -Timeout 430 -Json
./Tests.ps1 run -Test MP-raid-focus-host -PluginLayout $mitFixes -ApiRoot $api -Timeout 670 -Json
```

**Vor einer gemeinsamen Veröffentlichung.** Mit CrynCara die Zuständigkeit für Befehle und Hook-Registrierungen sowie die Lizenz klären. Der Profilabgleich und ein autonomer Raubzug wurden im Multiplayer geprüft. Die automatische Ersatzwahl ist im Einzelspieler und im Multiplayer nachgewiesen. Offen bleibt der Test einer gemeinsamen UcpDE-Binärfassung. Die Langzeitmessung der KI-Wirtschaft bleibt ein separater Auftrag.
