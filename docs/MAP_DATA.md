# Kartendaten: gaming.tools, vollständig offline

## Quelle und Abruf

Karten, Marker, Pet-Porträts, EN/DE-Namen und Soul-Beute stammen aus den `.d.json`-Dateien von
<https://aion2.gaming.tools/> und den statischen Dateien, auf die sie zeigen. Der Betreiber hat das am
2026-10-06 erlaubt, mit zwei Bedingungen: kein Web-Scraping, und ein sichtbarer, klickbarer Link
„aion2.gaming.tools“ (siehe `THIRD_PARTY_NOTICES.md`). Website-Seiten ruft der Import nicht ab.
Der Basis-Pfad ist `https://cdn-hosted.gaming.tools/aion2`; Detailkarten liegen unter `/tiles/*.gtpk`,
lokalisierte Daten unter `/data/{en,de}/*.d.json`. Das sind öffentliche Dateien, keine Account-API.

`scripts/fetch_gamingtools_dataset.py` sichert die neun bisher unterstützten, in der Quelle
identifizierbaren Karten, deutsche und englische Karten-/Pet-Kataloge, 436 Beutetabellen aus den
vorhandenen „Tamed From“-Belegen und Marker-Icons. `prepare_gamingtools_portraits.py` sichert die
207 Porträts. `fetch_gamingtools.py` cached jeden Abruf, prüft Pfade und drosselt auf mindestens
1,05 Sekunden Abstand. Bei 403/429 wird abgebrochen. Keine Anmeldung, Cookies, Tokens oder
Spielzugriffe. WebP ist vom Nutzer am 2026-10-04 ausdrücklich freigegeben; die Ausnahme ist auf
öffentliche Bilddateien begrenzt. robots.txt wurde gelesen, CDN-robots.txt lieferte 404.

Alle Rohdaten/Grafiken liegen git-ignoriert unter `imports/gamingtools/`. Die App ruft nichts ab.
Der aktive Builder liest diesen Cache, belegte Faktentabellen unter `data/pets` und die eigene
Cube-Pooltabelle unter `data/maps` (siehe unten).
Alte vom Nutzer beschaffte Importverzeichnisse werden weder gelesen noch gelöscht.

## Reproduktion

```powershell
python scripts/prepare_gamingtools_portraits.py
python scripts/fetch_gamingtools_dataset.py
python scripts/build_tester_data.py --out imports/generated/mapdata-gamingtools
python -m unittest discover -s tests -p "test_*.py"
node --test tests/map-filter.test.cjs
dotnet test Soulcrest.slnx -c Release
python scripts/preview_map.py 5191
```

Der Builder ist offline. `--skip-tiles` aktualisiert nur Marker/Katalog/Manifest und setzt ein
bereits vollständiges Kachelpaket voraus. Der Standard-Ausgabeordner ist `imports/generated/mapdata`.

## Kacheln und Koordinaten

GTPK v2 ist ein unverschlüsselter Tile-Container: 48 Byte Header, 24 Byte pro Indexeintrag,
anschließend WebP-Dateien. Header und Offsets werden geprüft. Seit 2026-10-18 werden die originalen
512-Pixel-WebP-Kacheln bytegleich unter `tiles512/` gespeichert, ohne Neukodierung. Dateistufe z+1,
`tileSize=512` und `minNativeZoom=1` erhalten dieselbe logische Ausdehnung und Referenz-Zoomstufe.
Leaflet und die Trackingreferenz berücksichtigen die Kachelgröße; alte 256-Pixel-Pakete bleiben lesbar.
Die 256×256-Dateien unter `/images/maps/` sind Vorschaubilder. Ein vollständiger erfolgreicher Build
entfernt ausschließlich erkannte generierte alte `tiles/`-Verzeichnisse im Ausgabeordner.
`--skip-tiles` setzt einmalig das neue vollständige Layout voraus.

Weltpositionen werden über `bounds`, `imageWidth` und `imageHeight` in native Bildpixel umgerechnet.
Die Daten verwenden `transformType=original` (beide Achsen unvertauscht); andere Transformtypen
lösen einen Fehler aus. Für die App bleibt die logische Weltgröße 8192 für Altgard, sonst 4096.
Native Bildpixel werden durch die gesamte Kachelpyramiden-Ausdehnung geteilt und entsprechend
skaliert. Leaflet: `lat=-y/2^refZoom`, `lng=x/2^refZoom`; `refZoom=5` für Altgard, sonst 4.
Maximale native Zoomstufe und Referenz-Zoom sind getrennt. Die Kartenerkennung darf keine
Referenz oberhalb von `maxNativeZoom` anfordern.

Die Quelle meldet unbestätigte Kalibrierungen mit Restfehlern von 61,9 bis 548,8 nativen Pixeln.
Das sind Quellangaben, keine eigene Genauigkeitsmessung. Der Import reproduziert diese Koordinaten;
eine Verbesserung gegenüber dem Spiel ist erst mit Passpunkten/Live-Test belegt.

## Marker und Namen

`interactive-map/{id}` liefert benannte Einzelpunkte, Dorf-/Jagdgebietslabels und nach Entity
zusammengefasste Positionen. Kategorien umfassen Kibelisken, Teleportation, Dungeons, Bosse,
Sammelobjekte, Händler, NPCs, Monster und Ressourcen. Rang/Gattung sind Facetten desselben
Monsters: Es wird nicht doppelt gezeichnet. EN/DE-Namen werden anhand identischer Entity-IDs
verknüpft. Kibelisken übernehmen ihre veröffentlichten Namen. Gebietsgrenzen/Polygone fehlen;
Mittelpunkte werden nicht als Grenzen interpretiert.

Ressourcen-Marker tragen ihre Unterart als Namen (`en`/`de`, z. B. Gem → Sapphire/Saphir) und deren
Item-Icon als `iconIndex` (`group.iconPath` der gatherables-Gruppe). Die Legende listet Unterarten,
sobald eine Kategorie mindestens zwei hat; ausgeblendete Unterarten speichert
`MapHiddenKinds` als `Group/Kategorie/Unterart` je Karte.

## Pet-Zuordnung und gespeicherter Fortschritt

- Nur Beuteeinträge `Soul: <Pet> (Bound)` erzeugen direkte Monster→Pet-Zuordnungen.
- „Tamed From“ wird gegengeprüft. Widersprüche landen im Audit und werden nicht aufgelöst.
- Ableitungen nur bei exakt gleichem Monsternamen, eindeutigem direkten Beleg und überprüft
  fehlender Beute; `derivedFrom` bleibt sichtbar. Keine Zuordnung anhand einer Namensendung.
- Pet-Symbole stehen auf einer realen Monsterposition nahe der Mitte einer Spawn-Gruppe
  (3 Prozent der Monsterausdehnung, zusammenhängende Nachbarschaft).
- `catalog-identities.json` bewahrt die bisherigen IDs; neue Einträge nutzen den englischen Slug.
  Acht historische Doppelkennungen bleiben im Import als Kompatibilitätsdaten erhalten.
  Seit der Duplikatmeldung vom 2026-10-11 zeigt die App pro eindeutig belegter numerischer Pet-ID
  genau einen primären Eintrag: `legacyDuplicate` wird nur bei genau einer primären Kennung
  derselben `numericId` zum Alias. Gleicher Name oder gleiches Bild allein genügt nicht.
  Alte Profilwerte bleiben beim reinen Laden unverändert; die Anzeige nutzt den höchsten
  gespeicherten Soul-Stand und vereint Fokusmarkierungen. Erst eine ausdrückliche Speicheraktion
  für dieses Pet normalisiert seine Kennungen. Werte werden nie addiert. Kartensymbole und
  Scan-Referenzen verwenden dieselbe primäre Identität.
- Porträts kommen aus gaming.tools, WebP→PNG für GDI+-Overlays. PNG bewahrt die dekodierten Pixel.

Datenvertrag: `data.js` mit `groups`, `categories`, `icons`, `regions`, `markers`;
Marker `[category,x,y,en,de,iconIndex,petId,extra]`. `pets.json` behält seine bisherigen Felder.
Neue Prüfmetadaten sind additive Felder.

### Sichtbarer Exklusivfilter und Progressionsgattungen (2026-10-24)

Bei aktivem „Nur kartenexklusive Pets“ erklärt eine hervorgehobene Zeile über der
Karte, dass Pets mit Fundorten auf mehreren Karten ausgeblendet sind. Die Checkbox
bleibt als aktiv gekennzeichnet. Das X schließt nur den Hinweis für die laufende
App-Sitzung, auch über Karten-/Tabwechsel; Neustart oder Aus-/Einschalten zeigt ihn
wieder. Minimap/Weltkarte erhalten keinen zusätzlichen Hinweis. Ein-/Ausblenden
berechnet die Kartenfläche neu, ohne Zoom oder Ausschnitt zurückzusetzen.

Die Pet-Progression hat eigene Checkboxen für Cogni, Natura, Varian und Fera, anfangs
alle ausgewählt. Die gespeicherte Auswahl begrenzt ausschließlich automatische
Pet-Ziele vor Soul-, Abschlussnähe- und Dichtebewertung. Leere Auswahl pausiert diese
Ziele; gewählte Dungeons und Strongholds bleiben aktiv. Ein abgewähltes aktuelles
Pet-Ziel wird sofort verworfen, alte Rückmeldungen werden gegen die aktuelle Auswahl
geprüft. Katalog-Aliasse übernehmen die Gattung ihres primären Pets. Kartenfilter,
manuelle Ziele, Routen und Pet-/Loot-Fortschritt bleiben unabhängig.
Kartenlegende und Progressionsauswahl verwenden für die vier Gattungen dieselben
lokalen Symbole und dieselbe gemeinsame Bildzuordnung wie der Pets-Tab.

Boss Rush: Der Builder verknüpft `maps/{id}.namedSpawns` über die exakte NPC-ID mit den
Boss-Punkten aus `interactive-map/{id}`. Je Karte entsteht `bosses.json` mit `mapId` (numerische
Quellkarte) und `bosses[{spawnId,npcId,en,de,x,y}]`; die Koordinaten durchlaufen dieselbe
Umrechnung wie die Marker. `data.js` enthält diese Angaben ebenfalls additiv. Keine Zuordnung
nach ähnlichem Namen. Fehlende Daten bleiben ohne Boss-Ziel; alte Pakete müssen neu gebaut werden.
Mehrere Spawn-IDs je NPC bleiben ohne belegbare Zuordnung und werden ausgelassen. Eine eindeutig
identifizierte Spawn-ID mit mehreren unterschiedlichen Quellpositionen bleibt dagegen im Katalog:
`x` und `y` sind dann beide `null`. Timer, Porträt und Loot sind verfügbar, ein Navigationsziel und
eine Timerzuordnung zu einem einzelnen Kartenmarker entstehen nicht. Gleiche Quellpositionen
werden nur einmal übernommen; keine willkürliche Position wird gewählt. So sind auch Watcher Kaira
und Guardian Lord Nahma in Abyss A enthalten. Der belegte Katalog umfasst 24 Verteron-Bosse,
8 Bosse in Abyss A und 5 in Chaotic Reshanta Middle; Upper hat keine belegten NamedSpawns.

Seit 2026-10-18 enthalten die sieben belegten Lower-Reshanta-Kalenderbosse optional
`calendarSchedule: {kind:2,timeZoneId:"Europe/Berlin",times:["HH:mm:ss"],weekdays:[0..6]}`.
`kind:2` ist die gemeinsame Weekly-Regel; Wochentag 0 ist Sonntag. Kaira: acht Tageszeiten ab
01:00 alle 180 Minuten; Nahma: Freitag/Sonntag 21:00; Executors: Montag/Donnerstag/Samstag 21:30.
Die Aufnahmezeit und Restzeiten wurden vom Nutzer für die EU-Region bestätigt; aktive Cache-Regeln
und separat geprüfte Kalenderkonfiguration stimmen überein. Der Import verlangt die exakte
Map-/Spawn-/NPC-/Schedule-/Regelsignatur dieser sieben Belege. Keine Kalenderzuordnung über Namen,
ID-Präfixe oder Ähnlichkeit; andere oder veränderte Regeln bleiben ohne Kalender. Das Quellflag
`timezoneVerified:false` bleibt unverändert, die EU-Freigabe beruht auf den zusätzlichen Belegen.
Diese Angaben ergänzen fehlende Timer, bestätigen jedoch weder einen Netzwerkempfang noch einen Spawn.

`manifest.json` → `maps[].metersPerPixel`: Spielmeter je Kartenpixel aus den gaming.tools-Grenzen
(Welteinheiten = Zentimeter). Werte: Altgard, Poeta und Abyss A 0,996; Verteron, Ishalgen, Eltnen und
Morheim 1,992; Chaotic Reshanta 0,498. Im Spiel geprüft am 2026-10-06 auf Altgard: 258/998/906 m
gegen 259/997/907 m. Das Spiel misst räumlich (mit Höhe), Soulcrest nur über die Karte.

## Offene Datenlücken

Eltnen/Morheim besitzen deutlich weniger Platzierungen als der vorherige Datenbestand.
Abyss Reshanta B fehlt im neuen Index. Unbelegte Monster bleiben ohne Pet-Zuordnung.
Eigene gesetzte Kartenpunkte können durch geänderte Kalibrierung abweichen; sie werden nicht
stillschweigend überschrieben.

Boss-Rush-Erweiterung (2026-10-09): jeder Eintrag in `bosses.json` trägt zusätzlich `icon`
(lokaler NPC-Porträtpfad), `loot` und `sourceRefs` (NPC-Detailseite). Loot-Items enthalten
`id`, `en`, `de`, `icon` und `rarity`; mehrere Tabellen desselben Items werden per exakter ID
zu einer Pool-Zeile zusammengeführt. Der Import berechnet keine Dropchancen. `loot: null`
bedeutet fehlende Daten; `loot: []` eine vom NPC-Datensatz bestätigte leere Liste. Fetch und
Bildkonvertierung bleiben vom Laufzeitprogramm getrennt; sämtliche Icons kommen aus dem
aktiven, genehmigten gaming.tools-Cache.
Lootdetails stehen ausschließlich in `bosses.json`; `data.js` behält nur die schlanken
Boss-Metadaten für die Karte.

## Monstersuche im Map-Tab (2026-10-14)

Die Suche fasst Monster kartenübergreifend nach Namen zusammen, bevor das Limit von 40 Treffern
greift. EN und DE bleiben durchsuchbar; gleiche sichtbare Namen erscheinen einmal, ihre exakten
englischen Quellnamen bleiben gemeinsam erhalten. Ein belegter gleichnamiger Pet-Treffer wird
in der Monsterkarte mitgeführt; eigenständige NPC-/Orts-Treffer behalten ihre eigene Aktion.
Der Index liest vorhandene lokale data.js-Dateien einmal im Hintergrund. Kein neuer Abruf.

Beim Anklicken werden alle Spawns des konkreten Monsters auf der gewählten Karte hervorgehoben
und vollständig eingepasst, unabhängig von ausgeblendeten Kategorien. Die aktuelle Spielerkarte
hat Vorrang, wenn frische Minimap-/Positionsevidenz vorliegt und dieses Monster dort vorkommt.
Sonst bleibt eine passende aktuell betrachtete Karte erhalten, danach die erste belegte Karte.
Eine betrachtete Spiel-Weltkarte oder veraltete Position beweist keinen neuen Spielerort.
Der Follow-Schalter bleibt gespeichert wie zuvor; der Fokus pausiert das Folgen wie Kartenziehen
sechs Sekunden. Alte verzögerte Marker-Popups dürfen einen neuen Fokus nicht wieder verdecken.

Die Infocard zeigt ein spezifisches Marker-Icon oder das zugeordnete Pet-Porträt, aktuelle
Stufe und verfügbare Souls kompakt in einer Zeile. Die zusätzliche Bedarfsübersicht je Aufstieg
entfällt auf Nutzerwunsch. Historisch verdiente Gesamt-Souls ersetzen nie die verfügbare Balance. MAX,
unbekannt, gespeichert/unbestätigt und manuell bleiben getrennt. Zuordnungen folgen ausschließlich
expliziten Marker-Pet-IDs einschließlich belegter Katalog-Aliasse, nicht Namensähnlichkeiten.
Ohne Zuordnung wird kein Soul-Stand erfunden. Farmkarten bieten zusätzlich belegte andere
Quellmonster desselben Pets an; dort zeigt die Notiz ausdrücklich Pet-Farmorte.


## Cube-Gruppen (2026-10-17)

Die Cube Groups verbinden die möglichen Positionen derselben Hidden-Cube-Spawngruppe.

| Karte | Gruppen | Vorhandene Cube-Marker | Verbindungen |
| --- | ---: | ---: | ---: |
| Altgard | 59 | 1.371 | 1.312 |
| Verteron | 95 | 1.440 | 1.345 |

Der Laufzeitvertrag ist `hiddenCubeGroups[{id,number,name,nameDe,color,markers,connections}]`
plus `marker[7].hiddenCubeGroup`; Marker und Kanten verweisen auf vorhandene Markerindizes.
IDs folgen `<karte>-cubes-spawn-<Zahl>`. Ortsnamen sind nur Anzeigelabels (nächstgelegenes Dorf
oder Jagdgebiet zum Gruppenmittelpunkt). Richtungslose minimale Spannbäume verbinden nur Cubes
derselben Gruppe; benachbarte Gruppen erhalten unterscheidbare Farben. Keine Spawnfolge, aktuelle
Belegung, Spawnkapazität oder Respawnzeit. Die Kategorie `Collectibles/Cube Groups` und die drei
getrennten Ebenenschalter bleiben erhalten; es entstehen keine neuen Marker.


## Kartenleistung (2026-10-18)

Ressourcen-, Orts-, Quest- und Sammelicons werden über gemeinsame Leaflet-Canvas-Pfade gezeichnet.
Bilder werden pro URL gemeinsam geladen; nur Symbole im Zeichenbereich werden gezeichnet. Leaflet
behält Popup, Rechtsklick, Filter und Trefferprüfung. Erkundungsstatus, Kibelisk-Graustufen und
Cube-Gruppenfarben werden beim Zeichnen berücksichtigt. Pet-Porträts behalten ihre DOM-Beschriftungen.
Zoom verändert die Treffer- und Zeichenbounds ohne neue Bildobjekte. Ebenenwechsel bündeln Redraws.
Positionsbestimmung, Spielaufnahme, SIFT und Weltkoordinaten bleiben unverändert; die ursprünglichen
Bildpixel und die Abmessungen der zusammengesetzten Trackingreferenz sind identisch.

Die gemeinsame Zeichenfläche hat einen Puffer und wird beim Verschieben innerhalb dieses Puffers
weiterverwendet. Bei Überschreiten, Zoom, Kartenwechsel oder Ansichtsreset wird neu gezeichnet.
Icon-Rastergrößen werden je Quelle begrenzt zwischengespeichert. Pet-DOM und native Overlays
behalten ihre bisherigen Bildformate. Gemessenes vollständiges lokales Paket: 139,19 statt 374,67 MiB.

## Jagdgebietsüberschriften (2026-10-27)

Marker der exakten Kategorie `Regions/Hunting Ground` zeigen das mitgelieferte
Hunting-Ground-Icon über einem großen, dauerhaft sichtbaren EN-/DE-Namen.
Vorhandene Quellpositionen und Namen bleiben unverändert; fehlende deutsche
Namen verwenden Englisch. Icon und Text bilden einen einzigen Marker mit
bestehendem Popup, Rechtsklick und gemeinsamem Legendenfilter. Bei bisher
unbearbeiteten Karten sind Jagdgebiete anfangs sichtbar; gespeicherte
Kategoriesichtbarkeit wird weiter respektiert. Dörfer behalten ihre Darstellung.

Eine eigene Leaflet-Ebene über Pet-Porträts hält die Schrift lesbar, während der
Text keine Kartenklicks abfängt. Beim Zoomen skaliert das bestehende Element
begrenzt mit, ohne neue Marker zu erzeugen. Sprachwechsel aktualisiert nur die
betroffenen Namen. Grenzen werden nicht aus den Mittelpunkten erfunden.

Das lokale Originalicon einschließlich blau-goldener Raute ist © NCSOFT;
die App benötigt dafür keine Spieldateien. Vorhandene Marker werden verwendet,
sodass kein neues Kartenpaket für die Beschriftungen erforderlich ist.
## Monster Drops (2026-11-02)

Die Kartenlegende enthält die standardmäßig geschlossene und ausgeschaltete
Gruppe „Monster Drops“. Materialarten und einzelne Items sind für interaktive
Karte, Minimap und Worldmap unabhängig pro Karte wählbar. Itemfilter verwenden
stabile Item-IDs; bestehende Ressourcenfilter behalten ihre bisherigen Schlüssel.

Der separate Fetcher liest den öffentlichen Itemkatalog und alle Details der
Kategorien `items/materials/*` auf Deutsch und Englisch sowie deren Icons. Der
Offline-Builder berücksichtigt nur die eigene `acquisition` eines Items mit
`method: drop` und NPC-Quelle. Exakte NPC-IDs und gegebenenfalls Quellkarten
verbinden diese Belege mit den vorhandenen Monster- und Bossplatzierungen.
Varianten erben keine Dropquellen. Materialarten folgen einer expliziten
Item-ID-Zuordnung. Sichtbar sind Fleisch, Früchte, Leder und Geistersteine;
Veredelungssteine, Balaur-Materialien und sonstige Materialien sind seit der
Nutzerkorrektur vom 2026-11-02 ausgeschlossen, auch aus älteren Kartenpaketen.
Keine Zuordnung über Namen, Nähe, ID-Präfixe oder private Clientdaten.

`data.js` erhält additiv `monsterDrops` mit `schemaVersion: 1`, `items` und
`spawns`. Items enthalten `id`, `en`, `de`, einen lokalen `icon`-Pfad und den
stabilen Materialartschlüssel `type`; Spawnzeilen verknüpfen `marker`, `npcId`
und eindeutige Item-IDs in `items`. `marker` verweist auf die unveränderte
bestehende Markerliste. Die Markerzahl, Petzuordnungen und Koordinaten bleiben
erhalten. Fehlende Quelldateien werden vor Kartendatenschreibvorgängen gemeldet.
Alte Pakete bleiben lesbar und zeigen den Aktualisierungshinweis; ein gültiges
leeres Dropobjekt bedeutet ausschließlich, dass keine Drops für diese Karte
belegt sind.

Nach Auswahl entsteht eine Icongruppe pro Spawn mit bis zu drei Materialicons,
aufsteigend nach Item-ID, und „+N“ für weitere ausgewählte Items. Diese ersetzt
den gewöhnlichen Monsterpunkt derselben Quelle. Das Popup der interaktiven
Karte nennt Quellmonster und belegte Materialien, Rechtsklick verwendet die
bestehende Zielaktion. Native Overlays verwenden dieselben Filter und gecachte
zusammengesetzte Symbole. Die Icongruppen und ihre +N-Anzeige haben auf allen
Kartenansichten einen transparenten Hintergrund. Zähler zählen eindeutige Spawnpunkte statt Dropmengen;
mehrere Materialien desselben Spawns werden im Gruppenzähler nur einmal gezählt.

Materialcache und vorhandenes Kartenpaket lassen sich getrennt aktualisieren:

```powershell
python scripts/fetch_gamingtools_dataset.py --materials-only
python scripts/build_tester_data.py --skip-tiles
```

Der Desktop-Tester berücksichtigt auch Änderungen am neuen Aufbereiter
`monster_drops.py` bei der Prüfung auf veraltete Kartendaten.

Die Abdeckung umfasst belegte Material-Drops mit vorhandenen Platzierungen auf
den unterstützten Karten. Fehlende Quellen beweisen keine Dropfreiheit;
Dropchancen, aktuelle Beute und garantierte Mengen werden daraus nicht abgeleitet.

## Zusätzliche Dungeon-Soulquellen (2026-11-04)

Der eingebettete `PetAcquisitionCatalog` ergänzt zwölf bestehende Pets um belegte
Soul-Drops in sieben Dungeonfamilien. `data/pets/dungeon-soul-sources.json` enthält
Originalnamen DE/EN, Soul-Item und Quellmonster, Quellenreferenzen und das Datum.
Modus und Dropchance bleiben unbekannt. Die Liste funktioniert auch mit einem
älteren Kartenpaket und wird ausschließlich lokal gelesen.

Im Pets-Tab erscheinen Kennzeichnung, Quellenfilter, Dungeon und Quellmonster.
Die Suche berücksichtigt deren deutsche und englische Namen. Diese Quellenliste
ändert keine `Spawns`-/`Monsters`-Counts, Marker oder Koordinaten; eine Kartenaktion
benötigt weiterhin positive Positionen auf einer tatsächlich verfügbaren Karte.
Fortschritt, Soul-IDs, Aliasse und deduplizierte Netzwerkzählung bleiben unabhängig.
Die Händlerkategorie `Special` bedeutet weiterhin nur keinen Farmort auf den drei
bisherigen Regionen und wird durch einen Dungeonfundort nicht überschrieben.


## Eigener Boss-Droppool (2026-11-09)

Boss-Loot enthält zusätzlich `ownPool`: ausschließlich die direkte veröffentlichte
NPC-Lootzeile mit `tableKind == "own"` setzt diesen Wert. Bei mehrfacher exakter
Item-ID wird die Mitgliedschaft vereinigt; eine eigene Zeile genügt unabhängig von
der Reihenfolge. Namen, Icons, ID-Präfixe und Containerinhalte begründen keine
Mitgliedschaft. `own` meint den NPC-eigenen Pool, keine globale Exklusivität über
Fraktionen oder Bossvarianten. Fehlende Metadaten qualifizieren nicht.

Der Boss-Rush-Filter verbindet eigene Poolmitgliedschaft und Unique-Seltenheit mit der
bereits gebündelten exakten Ausrüstungsklassifikation. Allgemeine Unique-Drops und
Unique-Materialien zählen nicht. Alte Kartenpakete bleiben ohne aktivierten Filter
kompatibel; der Testeraufbereiter erzeugt die zusätzliche Metainformation offline.

## Dungeon-Petkarten (2026-11-12)

Die separate Dungeonansicht im Pet-Katalog verwendet vollständige Kartenbilder
und die geprüfte Produktprojektion `data/pets/dungeon-map-pins.json`. Sie umfasst
65 Pets, 46 Kartenvarianten und 3.341 bekannte Quellmonsterpositionen auf 15 Bildern.
Jede Position benötigt die exakte Pet-, NPC- und Kartenbindung des Soulquellenkatalogs.
NPC-Präsenz allein, Namensgleichheit oder ein fehlender Koordinatenwert erzeugen
keinen Pin. Geteilte Bilder verschmelzen die Spawnlisten verschiedener Varianten nicht.

Die Projektion verwendet natürliche Bildpixel mit Ursprung links oben. Die gleiche
gleichförmige, zentrierte Bounds-Umrechnung wie beim bestehenden Kartenimport
geschieht einmalig während der Vorbereitung. Die eigene Leaflet-Instanz verwendet
danach ausschließlich `[-y, x]`, ohne Weltkarten-Referenzzoom oder DPI-Skalierung.
Die Ansichten beruhen auf der vorhandenen Kartenkalibrierung; Livegenauigkeit und
separate Etagen sind nicht zusätzlich belegt. Es werden keine Z-Schwellen erfunden.

`scripts/dungeon_pet_maps.py` prüft Bildhash, tatsächliche Bildabmessungen,
Quellenbindung und Koordinaten, bevor der Offline-Builder Dateien schreibt.
`data/maps/dungeon-images/` enthält die vollständigen aufbereiteten Produktbilder.
Im Kartenpaket liegen sie getrennt unter `dungeon-maps/`, die Metadaten unter
`dungeon-maps.json`. Der zusätzliche Manifestabschnitt `dungeonPetMaps` enthält
einen Fingerprint über Katalog und Bilder. Er beteiligt sich an Paket-/Testerupdates.
Die neun bisherigen Einträge in `manifest.maps` und deren Tracking bleiben gleich.

Die App bindet Bilder per SHA-256 an ihre eingebetteten Positionen. Fehlende oder
veraltete Bilder werden ausdrücklich gemeldet. Kein Download, Clientzugriff,
Spielertracking oder Speichern von Weltkartenansichten wird durch den Dialog ausgelöst.
Private Herkunft und Werkzeuge bleiben vom öffentlichen Produktvertrag getrennt.


## Chaotic Outer Reshanta und gezieltes Cache-Update (24.11.2026)

Die aktuellen DE-/EN-Quelldaten führen Karte23 als „Chaotisches Äußeres Reshanta“ /
„Chaotic Outer Reshanta“. Die bestehende interne Kennung `chaotic-upper-reshanta`
bleibt erhalten, damit gespeicherte Auswahlen und Routen weiter passen. Der aktuelle
Aufbereitungsstand übernimmt den neuen Namen und die geänderten Marker; Geometrie
und Kachelbytes sind unverändert. Eine zusätzliche vierte Abyss-Karte wird nicht
allein aus einem neuen Namen abgeleitet.

Der normale Cache ruft vorhandene Dateien nicht erneut ab. Ein gezieltes Update
bestehender Daten nutzt `--refresh` ausschließlich für die genannten öffentlichen
CDN-Datensätze und die gewählte Sprache:

```powershell
python scripts/fetch_gamingtools.py --refresh --locale en interactive-map interactive-map/23 maps/23
python scripts/fetch_gamingtools.py --refresh --locale de interactive-map interactive-map/23 maps/23
python scripts/fetch_gamingtools_dataset.py
python scripts/build_tester_data.py
```

Raw- und dekodierte JSON-Dateien werden gemeinsam aktualisiert, nachdem beide
neuen Darstellungen geprüft sind. Bei Abruf- oder JSON-Fehlern bleiben die bisherigen
Dateien erhalten. Drosselung, CDN-Pfadprüfung und Abbruch bei403/429 gelten unverändert.
Der reguläre Datasetabruf ergänzt referenzierte fehlende Bilder; er erhält ansonsten
seinen bisherigen Cache. Die App selbst startet weiterhin keinen Kartenabruf.

### Vollständiger Markerabgleich für Outer Reshanta

Ein einzelnes Kartenupdate einschließlich DE/EN, Kachelpaket und referenzierter
Markerbilder ist ohne erneuten Abruf der Pet-/Materialkataloge möglich:

```powershell
python scripts/fetch_gamingtools_dataset.py --maps 23 --refresh
python scripts/build_tester_data.py
```

Der am 24.11.2026 geprüfte Stand enthält 1.576 Monsterpositionen, 72 Positionen
funktionaler NPCs, 32 Flugringe, acht Aufwinde, zwei Kibelisken, zwei Händler,
zwei Lagerverwalter, zwei Festungslabels und fünf Jagdgebietslabels. Das ergibt
1.701 ursprüngliche Marker und zusätzlich 91 Pet-Farmgruppen für vier belegte
Pets. Jagdgebiete verwenden wie auf den anderen Karten dauerhaft beschriftete
Mittelpunkte; Gebietsgrenzen werden daraus nicht abgeleitet. Monsterkategorien
bleiben wie bisher über die Legende einschaltbar.

Die Quelle enthält für diese Karte keine Ressourcen, Hidden Cubes oder
Named-Spawns für Boss Rush. Ihre Kalibrierung ist weiterhin als unbestätigt
mit 61,9 nativen Pixeln Restfehler gekennzeichnet. Die 21 Original-WebP-Kacheln
bleiben bytegleich. Die Netzwerkstatusanzeige bevorzugt bei exakt passender
Welt-/Abyss-Karte den lokalisierten Paketnamen; konkrete Dungeonlayer und Modi
behalten ihren unabhängig erkannten Namen.
