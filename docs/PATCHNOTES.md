# Soulcrest – Patchnotes

Kurz und für Spieler geschrieben.

## 0.31.0 – 2027-01-02

- **Geändert:** Soulcrest löscht Loot-Sessions nicht mehr, nur weil es mehr als 100 sind. Die Zahl in den Einstellungen bestimmt nur noch, wie
  viele die Liste zeigt. Sessions unter 5 Minuten oder mit weniger als 20 Items löscht Soulcrest weiterhin endgültig, Abyss-Sessions nur nach der
  Dauer. Beide Grenzen schaltest du im Loot-Tab unter „Einstellungen“ mit 0 ab. Schon gelöschte Sessions kommen nicht zurück.
- **Neu:** Im Loot-Tab wählst du einen Zeitraum und siehst, wie viel ungebundene und gebundene Kina darin zusammenkam. Die Sessionliste zeigt dann
  nur diese Sessions. Mit 0.30.0 gelöschte Sessions haben kein Datum und zählen nur bei „Gesamt“.
- **Neu:** Der Pantheon-Tab ist aufgebaut wie im Spiel: links der Kreis mit deinen God Stats, rechts die Karten aus deinem Inventar. Jedes Item
  und jeder God Stat zeigt seinen Combat Score.
- **Neu:** Ein Klick auf einen God Stat zeigt, welche Werte er erhöht und um wie viel. Von dort kommst du direkt zum Wert in der Stat Overview.
- **Neu:** Findet Soulcrest die Einstellungsdatei des Spiels nicht, kannst du sie über „Datei angeben …“ selbst auswählen. Eine kurze Anleitung
  steht dabei. Soulcrest sucht jetzt auch in mehr Ordnern.
- **Verbessert:** Gespeicherte Loot-Sessions laden beim Start deutlich schneller, vor allem wenn es viele sind. Nur der erste Start nach einem
  Update dauert so lange wie bisher.
- **Verbessert:** Market-Kina im Overlay richtet sich nach „Gear-Drops werten“ im Loot-Tab. Schaltest du dort blaues oder grünes Gear aus, zählt
  es auch im Overlay nicht mehr.
- **Verbessert:** Überfällige Bosse zeigen in den Bosslisten jetzt wie im Overlay, seit wann sie fällig sind.
- **Behoben:** Gekaufte Pet-Souls vom Black Cloud Merchant starten keine Loot-Session mehr und zählen in einer laufenden nicht mit. Deine
  Pet-Sammlung zählt sie weiter. Das gilt nur, solange das Overlay für den Black Cloud Merchant eingeschaltet ist.
- **Behoben:** Die Knöpfe auf der Minimap und andere Overlays blieben in Menüs, auf der Weltkarte und beim Herstellen stehen.
- **Behoben:** Die Punktegrenzen der Abyss-Ränge passen jetzt zur aktuellen Season.
- **Behoben:** Für Charaktere, deren HUD du nie verschoben hast, kennt Soulcrest jetzt die Standardposition der Minimap.

## 0.30.0 – 2027-01-02

- **Geändert:** Soulcrest löscht jetzt ältere und kurze Loot-Sessions endgültig, schon beim ersten Start nach dem Update. Es bleiben die
  neuesten 100 Sessions ab 5 Minuten. Items und Kina der gelöschten zählen in den Gesamtzahlen weiter. Die Regeln änderst du im Loot-Tab unter
  „Einstellungen“. Willst du ältere Sessions aufheben, beende Soulcrest und kopiere vor dem Update den Ordner `%LOCALAPPDATA%\Soulcrest`.
- **Geändert:** Eine Loot-Session erscheint erst nach etwa 10 Sekunden. Ein einzelner Fund öffnet kein Overlay mehr, gezählt wird er trotzdem.
  Bei einem seltenen Fund mit Fundhinweis erscheint sie sofort.
- **Neu:** Ein vierter Knopf auf der Minimap öffnet den Progressionsmodus. Du stellst ihn im Spiel ein und startest oder stoppst ihn dort.
- **Neu:** Ein Balken für das Abyss-Punkte-Limit. Er steht im Standardlayout für den Abyss, in eigene Layouts fügst du ihn im Overlay Editor ein.
- **Neu:** Die Sessionliste im Loot-Tab zeigt auch Abyss- und Rangpunkte, jeweils gesamt und pro Stunde.
- **Verbessert:** Die Layouts aus dem Overlay Editor brauchen deutlich weniger Rechenleistung. Die Balken für Tages-Kina und Rang bewegen sich
  dafür nur noch etwa bei jeder zehnten Änderung.
- **Verbessert:** Gespeicherte Loot-Sessions sind viel kleiner. Der erste Start wandelt alte Sessions im Hintergrund um.
- **Verbessert:** Der Marktwert teurer Ausrüstung wird beim Drop festgehalten und ändert sich danach nicht mehr.
- **Behoben:** Ohne Player-Tracking blieben Overlays über Weltkarte, ESC-Menü und anderen Spielfenstern stehen.
- **Behoben:** Schnelle Änderungen an den Filtern im Loot-Tab gingen verloren.
- **Behoben:** Im Loot- und Alerts-Tab gab es eine zweite Scrollbar. Im Loot-Tab waren dadurch unten die Einstellungen abgeschnitten.

## 0.29.0 – 2027-01-01

- **Neu:** Drei Knöpfe auf der Minimap im Spiel: Player-Tracking an und aus, Boss Rush an und aus, und deine eigenen Routen. In den Optionen
  lassen sie sich ausblenden.
- **Neu:** Soulcrest übernimmt Minimap-Position und UI-Größe aus den Einstellungen des Spiels, für jeden Charakter einzeln. Von Hand markieren
  musst du die Minimap nur noch, wenn das nicht passt. Nach Änderungen im Spiel klickst du auf „Spieleinstellungen aktualisieren“.
- **Neu:** Der Loot-Tab hat eine übersichtlichere Sessionliste mit Filter für die Mindestlänge. Blaue, grüne und gewöhnliche Gear-Drops kannst
  du einzeln aus der Wertung nehmen.
- **Verbessert:** Im Loot-Tab zählt Market-Kina jetzt zu den ungebundenen Kina. Gebundene und ungebundene Kina pro Stunde stehen getrennt.
  Fehlt ein Wert, nennt die Session das Item und den Grund.
- **Verbessert:** Boss Rush zeigt klare Farben: Rot kommt noch, Gelb ist fällig, Grün ist gespawnt. Countdowns laufen nach Ladebildschirmen und
  Neustarts weiter und sind je Server und Gebiet getrennt.
- **Verbessert:** Das Genus-Insight-Overlay zeigt neue Rolls sofort. Overlays für Spielmenüs lesen im normalen Spiel viel weniger vom Bild.
- **Behoben:** Ausgeschaltetes Player-Tracking lief in offener Welt und Abyss weiter, wenn eine Loot-Session lief. Jetzt bleibt es aus. Loot
  zählt weiter, nur ohne Positionen.
- **Behoben:** Abgelaufene Bosszeiten zählten nach einem Neustart endlos in Minuten und verdeckten den nächsten festen Termin.
- **Geändert:** Die Overlays zeigen bei Market-Kina kein „+ ?“ mehr. Details stehen im Loot-Tab.

## 0.28.1 – 2027-01-01

- **Behoben:** Der Vergleich von Genus-Insight-Presets lag teils weit daneben und konnte sogar das schlechtere Preset empfehlen. Er beruht jetzt
  auf neuen Messungen im Spiel.
- **Behoben:** Waffen waren im Combat Score deutlich zu niedrig bewertet. Beim Waffenwechsel passt der Unterschied jetzt viel genauer.
- **Verbessert:** Der Combat Score von Ausrüstung, Titeln, Flügeln, Arcana-Karten, Boards und Rolls ist in allen Tabs neu vermessen und genauer.
- **Verbessert:** Gear-Vergleiche rechnen deine Skin-Sammlung mit ein.
- **Geändert:** Live Gear rechnet mit deinen echten Soulbind-Rolls. Target Gear zeigt weiter die höchstmöglichen. So siehst du auch, was
  bessere Rolls noch bringen.
- **Geändert:** Set-Effekte von Arcana und feste Punktwerte gegen eine einzelne Gattung zählen nicht mehr mit. Laut Messung zählt das Spiel
  sie im Combat Score auch nicht.

## 0.28.0 – 2027-01-01

- **Neu:** Der Genus-Insight-Tab zeigt alle deine Presets mit ihrem Combat Score und dem Unterschied zum aktiven Preset. Ein Klick zeigt
  die Rolls eines Presets, im Spiel ändert sich dadurch nichts.
- **Neu:** Auf jeder Gattungskarte steht, wie viel Combat Score ihre Rolls zusammen geben.
- **Neu:** Der Umschalter zwischen Target Gear und Live Gear zeigt den Combat Score beider Seiten und den Unterschied. Ein Pfeil zeigt auf
  das bessere Set. Das gilt für Gear, Arcana, Skill Planner und Daevanion Boards.
- **Neu:** Im Gear-Tab steht unten auf jeder Karte der Combat Score des ganzen Teils mit maximalen Soulbinds. Im Target Gear siehst du dazu
  den Vergleich mit deinem getragenen Teil.
- **Verbessert:** Im Target Gear kannst du jetzt jedes Item auswählen, nicht nur bessere.
- **Verbessert:** Im Stat Overview klappst du Ausrüstung, Titel, Flügel und andere Quellen einzeln auf und zu. Die Rechnung steht jetzt in
  verständlichen Worten da.
- **Verbessert:** Überhöhte Angebote für Ausrüstung verfälschen Market-Kina nicht mehr. Teure Teile werden mit dem üblichen Preis der
  letzten 30 Tage verglichen.
- **Verbessert:** Bei Market-Kina erscheint seltener „+ ?“. Ohne aktuelles Angebot zählt der letzte bekannte Preis, höchstens 30 Tage alt.
- **Behoben:** Nach dem Wechsel auf ein anderes Armband ließen sich teils keine Soulbinds planen.
- **Geändert:** Gewöhnliche Ausrüstung zählt nicht mehr zu Market-Kina. Gewöhnliche Materialien zählen weiter.

## 0.27.0 – 2026-12-31

- **Neu:** Im Gear-Tab wählst du mit Target Gear für jedes Teil ein anderes Item oder eine höhere Verstärkung. Soulcrest zeigt den Unterschied
  im Combat Score aus Grundwerten und Verstärkung. Geplante Soulbinds ziehen mit um.
- **Neu:** Das Soulbind-Overlay zeigt neben dem aktuellen Teil das gewählte Ziel-Item.
- **Neu:** Der Arcana-Tab hat jetzt auch den Umschalter zwischen Target Gear und Live Gear. Live Gear zeigt die besten Karten aus deinem Bestand.
- **Verbessert:** Im Genus-Insight-Overlay bleiben deine Favoriten stehen, Treffer bekommen einen goldenen Haken. Gelockte Slots sind
  matt, und während ein neuer Roll gelesen wird, dreht sich ein Ladering.
- **Verbessert:** Das Genus-Insight-Overlay erkennt das Menü in allen fünf UI-Größen robuster und soll nicht mehr kurz verschwinden.

## 0.26.1 – 2026-12-30

- **Neu:** Die Karte der Mittleren Ebene von Reshanta zeigt jetzt 100 Spuren des Gebieters und 9 Drachenwinde.
- **Neu:** Zehn neue Titel, die Outland-Erfolge und die drei Gemälde Scharfrichter Dhramos, Verräter Ducal und Verwüster Maraka
  sind enthalten.
- **Verbessert:** Die Beute der fünf Bosse auf der Mittleren Ebene, Texte von Skills und Erfolgen sowie neue Items sind auf dem aktuellen Spielstand.
- **Behoben:** Auf der Karte des Äußeren Reshanta fehlten die meisten Pets. Jetzt sind es 12 statt 4.
- **Behoben:** Im Abyss fehlten in der Session teils die ersten Abyss-Punkte und das erste Kina nach dem Betreten.
- **Behoben:** Achievement- und Genus-Insight-Overlay sprangen an ihren alten Platz zurück, wenn sich beim Verschieben ein
  Spielmenü öffnete.
- **Behoben:** Eine früher aktivierte Daevanion-Route aus dem alten Rechner ließ sich nicht mehr ausschalten. Im Spiel
  erscheint jetzt nur noch die Route aus „Im Spiel verteilen“.
- **Verbessert:** Soulcrest ist intern aufgeräumt. Nicht mehr genutzte Teile sind entfernt.

## 0.26.0 – 2026-12-30

- **Neu:** Live Gear. Der Skill Planner rechnet auf Wunsch mit deiner ausgerüsteten Ausrüstung und deinen eigenen
  Arcana-Karten. Er zeigt, welche Skill-Level damit möglich sind und welche Karten du dafür brauchst. Dein bisheriger Plan
  heißt jetzt Target Gear und bleibt davon unberührt. Damit alle deine Karten bekannt sind, logge dich einmal mit laufendem
  Soulcrest ein.
- **Neu:** Im Gear-Tab stellst du einzelne Soulbind-Slots auf automatisch. Live Gear sagt dir, ob sich ein Neurollen für deine Ziele lohnt.
- **Neu:** Der Board Planner hat ein eigenes Board für Live Gear. Änderungen daran erscheinen direkt in „Im Spiel verteilen“.
- **Neu:** Der Board Planner zeigt zu jeder Node die Kosten und den Combat Score pro Punkt. Eine kurze Anleitung erklärt
  die Planung.
- **Verbessert:** Der Wings-Tab zeigt, wie viel Combat Score du beim Wechsel zu anderen Flügeln gewinnst oder verlierst.
  Die Liste lässt sich nach Seltenheit oder Combat Score sortieren.
- **Behoben:** Im Pantheon fehlten sieben Dekorationen. War eine davon aufgestellt, zeigte der Tab keinen Combat Score.
- **Behoben:** In den Soulbind-Listen im Gear-Tab verschwanden die Combat-Score-Werte. Auch dein aktueller Soulbind zeigt
  jetzt seinen Wert.

## 0.25.2 – 2026-12-29

- **Verbessert:** Im Stat Overview steht jede Quelle in einer eigenen Zeile mit Menge und Combat Score. Linien und
  Hervorhebungen helfen beim Lesen.
- **Verbessert:** Der Stat Overview reagiert schneller, und aufgeklappte Werte bleiben beim Tabwechsel offen.

## 0.25.1 – 2026-12-29

- **Behoben:** Verbindungsfehler, durch den Soulcrest den Charakter in manchen Fällen nicht erkannte. Die Spielverbindung
  wird jetzt auch gefunden, wenn ein Launcher mitläuft oder mehrere Netzwerkadapter aktiv sind.
- **Verbessert:** Die Diagnose zeigt, über welchen Weg das Spiel verbunden ist, ohne Adressen.

## 0.25.0 – 2026-12-29

- **Neu:** Alle Tabs des Combat Score Calculators zeigen, wie viel Combat Score deine Ausrüstung, Titel, Flügel, Pets
  und weitere Quellen bringen. Geschätzte Werte sind mit ≈ markiert.
- **Neu:** Der Stat Overview zeigt zu jedem Wert, woher er kommt. Ein Klick auf eine Quelle öffnet ihren Tab.
- **Neu:** Pantheon-Rechner. Du gibst die gewünschten God Stats ein und bekommst die beste Kombination, auf Wunsch nur aus
  Stücken, die du besitzt.
- **Neu:** Der Gear-Tab vergleicht jeden Soulbind mit deinem Ziel und zeigt, wie viel Combat Score andere Stats bringen.
- **Neu:** Ein Klick auf einen Flügel zeigt seine Herkunft und, wenn er handelbar ist, den aktuellen Marktpreis. Shop-Wings
  lassen sich ausblenden.
- **Verbessert:** Die Top-100-Vorlage nutzt jetzt die Ranglisten im Spiel, auch für den Faustkämpfer. Sie stammen von einem
  EU-Server.
- **Verbessert:** Soulcrest braucht beim Farmen weniger Leistung. Overlays zeichnen nur noch bei Änderungen und mit höchstens
  30 Bildern pro Sekunde.
- **Verbessert:** 30 neue Titel und aktuelle Erfolge.
- **Behoben:** Im Titel-Tab fehlten die vorhandenen Boni, sobald du einen neuen, unbekannten Titel hattest.
- **Behoben:** Das Overlay am Black Cloud Merchant verschwand, wenn mehrere Pets ausverkauft waren.
- **Behoben:** Der zusätzliche Slot eines neuen Ausrüstungsteils ließ sich im Gear-Tab nicht planen.

## 0.24.1 – 2026-12-25

- **Neu:** Stigma-Skills im Skill Planner. Alle 13 Stigma-Skills deiner Klasse mit Beschreibung, Werten je Level und
  Combat Score. Du planst Ziellevel und siehst die Splitterkosten. Deine eigenen Level übernimmt Soulcrest beim
  Login über die Charakterauswahl. Auch im Skill Planner im Browser, dort ohne eigene Level.
- **Neu:** Das Genus-Insight-Overlay zeigt die Güte jedes Rolls direkt in der Statliste des Spiels, dazu die Werte der
  nächsten Seltenheit und deine Wunschstats. Das freie Fenster bleibt wählbar.
- **Neu:** Genus-Insight-Tab neu aufgebaut. Du siehst alle neun Slots mit deinen aktuellen Rolls und zu jedem Slot eine
  Tabelle aller möglichen Stats mit ihren Werten je Seltenheit.
- **Geändert:** Der Loot-Tab ist einfacher. Er zeigt deine gefarmten Items und Kina insgesamt, deine Beute mit Icons und
  die letzten Sessions zum Aufklappen.
- **Entfernt:** Replay, Timeline, Laufweg, Statistik und Tagesansicht im Loot-Tab. Deine gespeicherten Sessions und das
  Loot-Overlay bleiben.
- **Geändert:** Bei aktiven und passiven Skills steht die Abklingzeit nur noch im Skillfenster hinter dem „?“. Eine
  eigene Abklingzeit je Skill lässt sich nicht mehr eintragen, deine Abklingzeitreduktion schon.
- **Behoben:** Das Genus-Insight-Overlay erschien auf Ultrawide-Bildschirmen und bei anderer UI-Größe im Spiel nicht.
- **Behoben:** Updates blieben bei „Anwendungen werden geschlossen“ hängen. Soulcrest beendet sich jetzt schneller, und
  der Installer wartet darauf. Das Update auf 0.24.1 kann einmalig noch einige Minuten dauern.

## 0.23.0 – 2026-12-25

- **Neu:** Top-100-Vorlage im Gear-Tab. Ein Klick setzt für alle 14 Teile die häufigsten Soulbinds der rund
  100 stärksten Charaktere deiner Klasse nach Combat Power. Getragene und selbst gewählte Items bleiben, leere
  Teile bekommen das meistgetragene Item. Sind schon Ziele eingetragen, fragt Soulcrest vorher nach.
- **Neu:** Die Gear-Auswahl zeigt bei jedem Teil zuerst, was diese Charaktere tragen, mit Anteil in Prozent.
- **Neu:** Beides gibt es für alle neun Klassen, jetzt auch für den Faustkämpfer im Skill Planner im Browser.
  Für den Faustkämpfer gibt es noch keine Rangliste. Seine Werte stammen von den 100 stärksten aus 1.800
  zufällig gewählten Charakteren auf Level 45.

## 0.22.0 – 2026-12-24

- **Neu:** Skillbeschreibungen im Skill Planner. Das „?“ neben jedem Skill zeigt Spieltext, Werte beim
  geplanten Level, Abklingzeit, MP-Kosten, Reichweite und alle Spezialisierungen.
- **Neu:** Aktive Skills zeigen die geschätzte Abklingzeit mit der Abklingzeitreduktion deines Charakters.
  Du kannst die Reduktion und die Abklingzeit jedes Skills auch selbst eintragen. Beides wird mit dem Plan
  oder Preset gespeichert.
- **Neu:** Boards von Hand anpassen. Linksklick fügt eine Node mit dem günstigsten Weg hinzu, Rechtsklick
  entfernt sie. „Automatisch berechnen“ stellt die geplante Route wieder her.
- **Neu:** Skill Planner im Browser, mit Gear, Arcana und Boards, ohne Installation:
  https://newage-bd.github.io/Soulcrest/
- **Verbessert:** Eine Legende neben jedem Board zeigt, wie viele Nodes du je Stat und Skill gewählt hast
  und wie viele es gibt. Die Stat-Karten nennen auch die Gesamtzahl.
- **Verbessert:** 40 neue Items der Reihen „Celestial Dragon Lord“ und „Demonic Dragon Lord“ sowie aktuelle
  Werte für Skills, Marchutan und die Faustkämpfer-Boards. Items, die es im Spiel nicht gibt, stehen nicht mehr
  zur Auswahl.
- **Behoben:** Das Daevanion-Overlay flackerte und übersah auf Ultrawide-Bildschirmen einzelne Nodes.

## 0.21.0 – 2026-12-24

- **Neu:** Daevanion Board Planner. Du legst fest, wie viele Nodes du je Stat und Skill haben
  willst, und Soulcrest plant die Route für alle Boards einschließlich Marchutan. Skills aus dem Skill
  Planner haben Vorrang.
- **Neu:** Mit „Im Spiel verteilen“ zeigt das Daevanion-Overlay Schritt für Schritt, welche Node als
  Nächstes dran ist oder zurückgenommen werden sollte. Käufe und Rücknahmen zählen sofort mit.
- **Neu:** Das Daevanion-Overlay unterstützt jetzt auch das Marchutan-Board.
- **Neu:** Overlay im Soul-Binding-Menü. Es zeigt, welche Soulbinds du behalten und welche du ersetzen
  solltest, samt Chance pro Versuch. Abschalten kannst du es im Gear-Tab.
- **Verbessert:** Das Arcana-Overlay erscheint auch im Extract-Menü.
- **Verbessert:** Der Philosopher-Slot lässt sich im Gear-Tab pro Teil ein- und ausschalten. Getragene
  Soulbinds übernimmst du direkt als Ziel, „Ziele leeren“ setzt ein Teil zurück.
- **Verbessert:** Manasteine im Gear-Tab zeigen die Farbe ihrer Stufe.
- **Verbessert:** Der Skill Planner zeigt den Combat Score jedes Skills beim geplanten Level. Geschätzte
  Werte sind mit ≈ markiert.
- **Verbessert:** Boards nutzen die volle Breite und lassen sich mit der Maus verschieben und zoomen.
- **Behoben:** Ein Ziel im Philosopher-Slot galt als erreicht, wenn derselbe Soulbind in einem normalen
  Slot steckte.

## 0.20.0 – 2026-12-22

- **Neu:** Presets pro Charakter. Skill Planner, Soulbinds, Arcana und Zubehörziele gehören jetzt zum
  Charakter statt zur Klasse und lassen sich unter eigenem Namen speichern, bis zu 20 je Charakter.
  Die Liste zeigt zu jedem Preset die geplanten Skills auf Level 20.
- **Neu:** Die Charakterseiten zeigen auf Wunsch auch andere gespeicherte Charaktere. Die Overlays
  bleiben beim eingeloggten Charakter.
- **Neu:** Der Arcana-Tab zeigt deine drei Arcana-Sets und welches gerade aktiv ist. Mit einem Klick
  wechselst du zwischen Set und Ziel-Build. Fehlende Skills stehen unter der jeweiligen Karte.
- **Neu:** Der Stat Overview wird pro Charakter gespeichert und ist auch ohne laufendes Spiel sichtbar.
- **Neu:** Season-2-Inhalte: 234 Ausrüstungsteile, darunter Horned Dragon Lord, dazu Namen und Icons
  für über 1.100 Loot-Items, 24 Flügel, 44 Titel, 40 Erfolge und 5 Pantheon-Dekorationen.
- **Verbessert:** Das Arcana-Overlay erkennt Karten zuverlässiger und liest auch den Tooltip im
  Verbesserungsmenü. Grün heißt Ziellevel genau erreicht, Gelb darüber, Orange noch nicht erreicht.
- **Verbessert:** Der Arcana-Rechner lässt möglichst viele deiner ausgerüsteten Skills auf ihrer Karte.
- **Verbessert:** Soulcrest braucht weniger Arbeitsspeicher, und die Overlays ruckeln seltener.
- **Verbessert:** Cradle of Nihility und Submerged Life Temple (Stufe 1 bis 3) gelten bei den Pets als
  verfügbar. Maximierte Pets mit Dungeonquelle erscheinen beim Black Cloud Merchant grün.
- **Behoben:** Titel, Flügel, Pantheon, Erfolge und CP landeten beim Charakterwechsel teilweise beim
  vorherigen Charakter. Bereits falsch gespeicherte Stände korrigiert der nächste Login.
- **Behoben:** Angriff, Verteidigung, Präzision, Ausweichen und kritische Werte fehlten im Stat
  Overview bei allen Klassen außer Kleriker.
- **Behoben:** Market-Kina ließ Preise aus, vor allem bei neuen Season-2-Items.
- **Behoben:** Ausrüstung und Arcana-Sets gelten nach einem Kartenwechsel nicht mehr als veraltet.
- **Behoben:** Texte in anderen Overlays konnten verrutschen, sobald Genus Insight angezeigt wurde.

## 0.19.1 – 2026-12-22

- **Verbessert:** Animationen in den Live-Overlays laufen deutlich flüssiger, mit bis zu 60 statt
  bisher rund 9 Bildern pro Sekunde.
- **Verbessert:** Stat Overview zeigt 58 weitere Werte, darunter einzelne Zustandseffekte,
  Elementwerte und Sprinttempo. Werte, die das Spiel bei 0 nicht sendet, erscheinen als 0 statt als
  unbekannt.
- **Behoben:** Tageswert für Bound Kina, tägliches Sammellimit und Abyss-Farmstand sind an Season 2
  angepasst. Seit dem Update fehlten sie oder stimmten nicht.
- **Behoben:** Der Gear-Tab zeigt alle Soulbinds mit Namen und Raten als Prozentwert. In der
  deutschen Oberfläche passten einige Soulbinds nie zum gewählten Ziel.

## 0.19.0 – 2026-12-21

- **Neu:** Arcana-Rechner in der Werteübersicht. Er verteilt eingetragene Wunschlevel auf die sechs
  Karten. Für jede Karte lässt sich das Set wählen, God Stats und Set-Effekte werden angezeigt. Die
  Wünsche werden pro Klasse gespeichert.
- **Neu:** Optionales Arcana-Overlay beim Öffnen, Ausrüsten und Aufwerten von Arcana. Es markiert
  Wunschskills und Ausschlüsse und zeigt fehlende Wunschskills mit Icon und Ziellevel.
- **Neu:** Skill Planner. Er verteilt Skillpunkte, Daevanion-Level, Arcana-Level und Soulbinds so,
  dass die eingetragenen Ziellevel genau erreicht werden. Zusätzlich zeigt er den höchsten
  erreichbaren Wert je Skill.
- **Neu:** Der Gear-Tab zeigt die erkannte Ausrüstung mit ihren Soulbinds. Er markiert erreichte,
  fehlende und übrige Bindungen und berechnet die Chancen beim Neubinden.
- **Neu:** Das Daevanion-Board zeigt den Mindestbedarf an Punkten für die geplanten Skillziele und
  Marchutan als siebtes Board.
- **Neu:** Faustkämpfer (Brawler) wird als Klasse erkannt, auch bei Gegnern im Killfeed. Er hat
  eigene Daevanion-Boards und Arcana.
- **Behoben:** 16 Skillbilder in Arcana und auf dem Daevanion-Board zeigten ein falsches Motiv.

## 0.18.6 – 2026-12-19

- **Behoben:** Nach dem Season-2-Update erkennt Soulcrest den eigenen Charakter wieder. Damit laufen
  auch die Funktionen wieder an, die auf den eigenen Charakter warten.
- **Behoben:** Genus Insight unterstützt die fünf Presets je Gattung aus Season 2 und erkennt auch
  Preset 4 und 5 in der Menüleiste. Bisher blieb das Overlay verborgen.
- **Behoben:** Die mitgelieferte .NET-Laufzeit enthält die Korrektur für die ASP.NET-Core-Sicherheitslücke
  CVE-2026-136568.

## 0.18.5 – 2026-11-24

- **Neu:** Overlay-Widget „Tägliches Sammellimit“ unter Lifeskill mit Fortschrittsbalken bis 1.000.
  Es zeigt den Tagesstand vom Server, auch ohne laufende Session.
- **Neu:** Genus Insight zeigt fünf Seltenheitsbahnen von Common bis Heroic auf einer gemeinsamen
  Skala. Die farbigen Grenzwerte stehen jeweils unter der Mitte ihres Bereichs.
- **Geändert:** Die AP-Widgets zählen jetzt alle dazugewonnenen AP, unabhängig von der Herkunft und
  auch in normalen Instanzen.
- **Geändert:** Karte 23 heißt wie im Spiel „Chaotisches Äußeres Reshanta“ und ist mit allen
  Markern aufbereitet.
- **Geändert:** Im Overlay-Editor stehen Sichtbarkeitsbedingungen, Fensterstatus und Aktivierung
  zusammen. Darstellung und Aufnahmen haben eigene Bereiche.
- **Geändert:** Die zuletzt abgerufenen Exchange-Preise bleiben lokal gespeichert, falls
  aion2.exchange vorübergehend nicht erreichbar ist.
- **Behoben:** Gesperrte Overlay-Editor-Fenster entsperren sich nicht mehr bei Alt+Tab. Die Sperre
  bleibt auch nach einem Neustart erhalten.
- **Behoben:** Die Overlay-Vorschau konnte Soulcrest im Abyss vorübergehend blockieren.
- **Behoben:** Das Genus-Insight-Overlay bleibt bei neuen Rolls sichtbar.
- **Verbessert:** Auf dem Daevanion-Brett läuft die Lichtspur gleichmäßiger, und der Tooltip-Abgleich
  braucht weniger Leistung.

## 0.18.4 – 2026-11-18

- **Geändert:** Die tägliche Monster-Kina bis 1.000.000 wird jetzt als gebundene Kina geführt. Der
  Tagesbalken und die Kina-Zähler in der Open World zeigen das Bound-Icon, Session und Verlauf
  weisen gebundene Kina mit eigener Stundenrate aus.
- **Geändert:** Die Open-World-Vorlage im Overlay-Editor zeigt gebundene statt ungebundene Kina.
  Bestehende Fenster, die nur für die Open World eingerichtet sind, werden einmalig umgestellt.
  Position und Design bleiben erhalten, vorher wird eine Sicherung angelegt.
- **Behoben:** Eine laufende Session konnte abbrechen, wenn Laufwegpunkte verspätet eintrafen.
  Dadurch blendete sich das Overlay nach kurzem Erscheinen wieder aus.
- **Behoben:** Wurde Soulcrest mitten in einer laufenden Spielverbindung gestartet, konnte ein
  ungültiger Datenblock die Erkennung von Loot blockieren. Die Diagnose warnt jetzt, wenn Pakete
  ankommen, aber keine Nachrichten gelesen werden.

## 0.18.3 – 2026-11-13

- **Neu:** Zwei Overlay-Widgets für den Abyss: „Gebundene Kina“ und „Gebundene Kina pro Stunde“, mit
  eigenem Icon. Sie zählen gebundene Kina getrennt von ungebundener Kina und fließen in die
  Abyss-Session ein. Der erste Kina-Zugang nach dem Betreten dient als Ausgangswert.
- **Geändert:** Die Abyss-Vorlage im Overlay-Editor zeigt jetzt gebundene statt ungebundene Kina.
  Bestehende Fenster, die nur für den Abyss eingerichtet sind, werden einmalig umgestellt. Position
  und Design bleiben erhalten, vorher wird eine Sicherung angelegt.
- **Behoben:** Overlay-Editor-Fenster werden beim Start nicht mehr zu früh gezeichnet. Das konnte
  vereinzelt einen Darstellungsfehler auslösen. Abgebrochene Darstellungen zählen in der Diagnose
  nicht mehr als Fehler.

## 0.18.2 – 2026-11-13

- **Behoben:** Overlay-Editor-Fenster werden bei Windows-Skalierung über 100 % in der richtigen
  Pixelgröße erzeugt. Bisher konnte das zu einem Darstellungsfehler führen, sodass ein Fenster fehlte.
- **Behoben:** Der Händler-Soulcounter erkennt den Shugo-Shop zuverlässiger, auch wenn im Bild
  zusätzliche Konturen stören. Die Prüfung bleibt genauso streng.
- **Verbessert:** Die Diagnose nennt jetzt, warum ein Overlay-Editor-Fenster nicht sichtbar ist, und
  den Fehlercode einer fehlgeschlagenen Darstellung.
## 0.18.1 – 2026-11-12

- **Geändert:** Das Daevanion-Brett ist wieder besser lesbar: große Werte auf dem runden Hintergrund,
  Kürzel unter dem Rahmen und Doppelboni in getrennten Spalten. Die sparsamere Erkennung und Animation
  bleiben erhalten.
- **Behoben:** In der Monstersuche der Karte wird die aktive Kartenschaltfläche wieder markiert.
- **Behoben:** Das Daevanion-Brett war in der deutschen Oberfläche teilweise englisch beschriftet.
- **Behoben:** Die Diagnose der Loot-Sessions meldet Speicherfehler der Aufzeichnung jetzt mit.
## 0.18.0 – 2026-11-12

- **Neu:** Genus Insight als eigenes Static Overlay: Eine verschiebbare Seitenleiste neben der Statliste
  im Pet-Genus-Menü zeigt alle neun Slots mit Wert, Min-/Max-Bereich, Wunschstat-Sternen und „MAX“ beim
  Höchstwert. Ein- und ausschalten unter Overlay Editor → Static Overlays.
- **Neu:** Favorit Stats im Genus-Insight-Tab: Stats einmal global markieren, sie gelten dann in allen
  passenden Slots. Einzelne Slots lassen sich weiterhin abweichend einstellen.
- **Neu:** „Im Dungeon zeigen“ im Pet-Katalog öffnet die Dungeonkarte mit allen belegten Fundorten und
  hebt das gewählte Pet hervor. Der Katalog enthält jetzt 65 Pets mit Dungeonquellen, auch im Shop-Overlay.
- **Neu:** Der Exchange-Marktserver wird automatisch aus dem erkannten eigenen Charakter zugeordnet; eine
  manuelle Auswahl bleibt möglich. Online-Marktpreise sind jetzt immer aktiv.
- **Neu:** Theme „Dark“ unter Optionen: neutrales Graphitdesign für das Hauptfenster. Overlays bleiben
  unverändert.
- **Neu:** Der Overlay Editor weist darauf hin, wenn Loot erst nach einem Teleport einer Karte zugeordnet
  werden kann.
- **Verbessert:** Loot-Marktwerte nutzen den aktuell niedrigsten Angebotspreis; nur ohne aktuelles Angebot
  dient der 24h-Durchschnitt als Ersatz. Preise werden höchstens alle zehn Minuten neu abgefragt, auch
  nach einem Neustart.
- **Verbessert:** Itemnamen erscheinen überall in ihren Ingame-Farben: Loot, Karte, Overlays und
  Ausrüstung.
- **Verbessert:** Das Daevanion-Brett sieht aus wie im Spiel, mit hellen aktiven Statflächen und
  Skillbildern. Erkennung und Animation brauchen weniger Leistung.
- **Verbessert:** Genus Insight und der Stats-Tab erkennen jetzt 87 der 89 Genus-Stats.
- **Behoben:** Genus-Werte fehlten im Overlay, obwohl das Pet-Genus-Menü offen war.
- **Behoben:** Loot-Sessions konnten beim Pausieren mit einem Speicherfehler abbrechen.
## 0.17.1 – 2026-11-10

- **Behoben:** Die Diagnose für den Händler-Soulcounter zeigt wieder, warum das Overlay ausgeblendet
  ist: keine Angebote, Layout nicht erkannt, altes Bild, Aufnahme-Aussetzer oder Darstellungsfehler.
  Sie meldet nur noch „in Ordnung“, wenn das Overlay tatsächlich sichtbar ist und aktuelle Daten hat.

## 0.17.0 – 2026-11-09

- **Geändert:** Loot-Sessions außerhalb des Abyss pausieren nach 20 Sekunden ohne neuen Loot, die Pause
  zählt nicht zur Sessionzeit. Neuer Loot innerhalb von zwei Minuten setzt dieselbe Session fort, sonst
  endet sie. Teleport und Kartenwechsel beenden sie ebenfalls.
- **Geändert:** Kleine Sessions werden automatisch gelöscht statt nur ausgeblendet: alle abgeschlossenen
  Sessions mit weniger als 20 Items, auch bereits gespeicherte. Die Schwelle ist einstellbar, 0 schaltet
  das Löschen ab. Souls und Währungen zählen nicht; Abyss-Aufenthalte bleiben immer erhalten.
- **Neu:** Diagnose für alle Funktionen: einzeln, nach Gruppe oder alle auswählen und als ZIP auf dem
  Desktop speichern. Optional lässt sich der eigene AION2-Spielverkehr höchstens 5 Minuten aufnehmen.
  Nichts wird automatisch versendet.
- **Neu:** Jedes Fenster im Overlay Editor hat ein eigenes Schloss, um es direkt im Spiel zu entsperren,
  zu verschieben und zu skalieren. „In Aufnahmen anzeigen“ lässt sich je Fenster einstellen.
- **Neu:** Boss Rush filtert auf Bosse mit eigener Unique-Ausrüstung und auf Bosse mit eingerichtetem
  Alert.
- **Geändert:** Boss-Karten in Alerts öffnen sich per Klick auf die ganze Karte. Die Timer-Leiste
  verlinkt direkt zur Boss-Auswahl, und die Haupttabs scrollen bei schmalem Fenster.
- **Behoben:** Automatische Boss-Töne blieben teils stumm, obwohl der Tontest funktionierte.

## 0.16.0 – 2026-11-09

- **Neu:** Stat Overview mit Grund-, Gottheits-, Haupt- und Nebenwerten aus deinen eigenen
  Netzwerkdaten, dazu Bereiche für Daevanion Board mit Overlay-Planung, Wings, Gear, Pets,
  Genus Insight, Pantheon, Achievements und Titles.
- **Neu:** Achievements mit Fortschritt und Belohnungsstufen, Suche, Fraktionsfilter, Favoriten und
  einem Achievement-Tracker im Overlay (Meldungsdauer einstellbar).
- **Neu:** Titel, Flügel und Pantheon als Sammlungen je Charakter mit Besitz, Boni und
  Freischaltwegen; fehlende Besitzboni lassen sich gezielt filtern.
- **Neu:** Genus Insight mit Live-Rolls und Favoriten-Overlay.
- **Neu:** **Overlay Editor** ersetzt den Overlay-Tab: eigene Overlays aus Live-Modulen (Drops,
  Kina, AP, Rangpunkte, Killfeed, Rangfortschritt u. a.), Presets und Themes, Platzierung direkt im
  Spiel.
- **Neu:** Optionale Online-Marktpreise von aion2.exchange (abschaltbar): neue Beute erhält beim
  Fund einen Netto-Richtwert nach einstellbaren Gebühren, der eingefroren wird. Server je Charakter
  wählbar.
- **Neu:** Geschätzte PvP-Assists im Killfeed und in Abyss-Sessions, als geschätzt
  gekennzeichnet. Weitere eigene Tode nach einer Wiederbelebung werden gezählt.
- **Behoben:** AP-Gewinne zählen nach AP-Ausgaben weiter; eine weitere AP-Belohnungsform wird
  erfasst.
- **Neu:** Monster-Drops als Materialfilter in der Kartenlegende; neue Dungeon-Soulquellen für
  zwölf Pets.
- **Neu:** Boss-Vorwarnungen aus gespeicherten Terminen; der Invasions-Countdown zielt auf den
  nächsten Start zur halben Stunde.
- **Geändert:** Das Loot-Overlay gruppiert Ausrüstungsdrops nach Seltenheit; Overlays blenden bei
  Datenupdates nicht mehr kurz aus.

## 0.15.1 – 2026-10-28

- **Behoben:** Im öffentlichen Download zeichnete der Loot-Tracker keine Sessions auf, Abyss Rank
  Tracker und Killfeed blieben leer. Open World und Abyss werden jetzt erkannt.
- **Behoben:** Das Daevanion-Overlay flackert beim Hovern über Nodes nicht mehr. Ein Tooltip in der
  Boardmitte blendet es nicht mehr aus. Nach einem großen Tooltip ist es sofort wieder da, und es
  reagiert schneller.
- **Neu:** Der Loot-Tracker blendet sehr kleine Sessions standardmäßig aus (höchstens 3 Aktivitäten,
  einstellbar 1–10). Die Tagessummen bleiben vollständig. „Kleine löschen“ entfernt sie nach
  Bestätigung.
- **Neu:** Die Replay-Karte lässt sich zoomen (Plus/Minus, Umschalt+Mausrad, bis 8x). Sessions ohne
  gerendertes Replay zeigen ein Routen-Vorschaubild.
- **Behoben:** Bei schneller Replay-Wiedergabe sind keine Kachelgrenzen mehr auf der Karte zu sehen.

## 0.15.0 – 2026-10-28

- **Neu:** Abyss-Sessions im Loot-Tracker: Ein bestätigter Eintritt startet die Session, das
  Verlassen beendet sie. Erfasst werden AP, Kina, Rangpunkte und Sammelbeute; Tode, Pausen und
  Kartenwechsel im Abyss teilen den Aufenthalt nicht.
- **Neu:** HUD **Abyss Rank Tracker**: Gesamt-Rangpunkte mit Punkte-Stufe, den Originalicons und der
  nächsten Schwelle, dazu Session-Rangpunkte netto und Rangpunkte pro Stunde. Ein Aufstieg wird mit
  einer ruhigen Icon-Entwicklung und dezentem Klang gezeigt (reduzierte Bewegung und Lautstärke
  einstellbar).
- **Neu:** Killfeed unter dem Rank Tracker mit den letzten zehn eigenen PvP-Kills und Toden, Klasse
  und Rang des Gegners als Icon und rangabhängigem Hintergrund; Arten einzeln abwählbar.
- **Neu:** AP-Farmstand gegen das wöchentlich steigende AP-Cap, AP/h oder AP/min wählbar. Eigene AP-
  und Rangpunkt-Gewinne außerhalb des Abyss zählen in der normalen Open-World-Session mit.
- **Neu:** Open-World-PvE und Sammeln laufen in einer gemeinsamen Session mit Ansichten Gesamt, PvE,
  Lifeskill und Abyss.
- **Neu:** Session-Replay: gelaufene Route und gemeinsame Timeline mit Abspielen, Rückwärts,
  10-Sekunden-Sprüngen und 0,25x bis 8x; Kills, Tode, Sammelstellen und Beute mit Originalicons.
  Dazu eine Sessionstatistik, im Abyss nach Gegnerklasse und -rang.
- **Neu:** Loot-Overlay: Option „Nur bei laufender Session anzeigen“, Lifeskill-Block, Sortierung
  nach Seltenheit; grüne und blaue Ausrüstung werden wie weiße zusammengefasst.
- **Neu:** Jagdgebiete erscheinen auf der Karte mit Originalicon und großen Gebietsnamen.
- **Geändert:** Neuer, kurzer Standard-Dropklang.
- **Behoben:** Mehrere Fälle, in denen Beute verloren ging oder die Aufzeichnung stoppte, etwa bei
  Drops kurz vor 07:00 UTC, beschädigten Zwischenspeichern oder sehr langen Abyss-Aufenthalten.

## 0.14.0 – 2026-10-26

- **Neu:** Tab **Loot-Tracker**: Sessions mit Kina (gebunden/ungebunden), Kina/h, Items, Souls und
  gelaufener Route, je Charakter mit Combat Score und Gear Score, gruppiert nach Farmtagen
  (07:00–07:00 UTC). Jede Session lässt sich einzeln öffnen und löschen.
- **Neu:** Open-World-PvE wird automatisch aufgezeichnet: Eigene Beute startet eine Session, nach
  zwei Minuten ohne Beute (einstellbar) endet sie. Nach 1.000.000 Tages-Kina folgt eine
  „Limited Kina Session“. Dungeon-Runs erhalten eigene Einträge.
- **Neu:** Lifeskill-Sessions: Sammelerfolge und Fehlversuche bilden eine Farmroute zwischen den
  Sammelstellen, die sich auf der Karte anzeigen und als Route übernehmen lässt.
- **Neu:** Loot-Overlay mit Tages-Kina, Session-Kina, Kina/h und Beuteliste mit Item-Icons und
  Qualitätsfarben; weiße Ausrüstung erscheint gesammelt als „Common Gear“. Hintergrundtransparenz
  einstellbar, optional automatisch bei Sessionstart.
- **Neu:** Besondere Drops (Unique, Epic, Mythic, Special) leuchten animiert und melden sich kurz
  mit eigenem Klang; je Seltenheit einstellbar, auch mit eigener MP3.
- **Neu:** Boss-Rush-Wegführung auf Ingame-Weltkarte, Minimap und Soulcrest-Karte: gespawnte Bosse
  grün mit Spawn-Dauer, der nächste Spawn rot mit Countdown, weitere Folgeziele einstellbar,
  unbestätigte Marker verblasst. Gespawnte Bosse verschwinden nach einer Minute; ein Schalter
  zeigt auch ältere.
- **Geändert:** „Loot & Pet-Fortschritt“ heißt jetzt „Pet-Fortschritt“.

## 0.13.0 – 2026-10-24

- **Neu:** Progressionsmodus: Cogni, Natura, Varian und Fera lassen sich einzeln für die automatischen
  Pet-Ziele auswählen, mit ihren Icons. Die Auswahl bleibt gespeichert; ohne Gattung pausieren nur die
  Pet-Ziele, Sealed Dungeons und Strongholds laufen weiter.
- **Neu:** Ist auf der Karte der Filter „Nur kartenexklusive Pets“ aktiv, erscheint ein Hinweis und
  die Checkbox ist hervorgehoben, damit fehlende Pets nicht wie ein Datenfehler wirken.
- **Behoben:** Die Aufstiegsanimation im Loot-Overlay fehlte in den neuen Themes. Sie ist zurück und
  wiederholt sich jetzt, bis die Meldung ausblendet.

## 0.12.0 – 2026-10-22

- **Neu:** Daevanion-Overlay: Stat-Hervorhebung. Rechts neben dem Board wählst du einzelne Stats aus;
  passende Nodes bekommen einen umlaufenden Lichtzug, auch bei ausgeblendeten Ergänzungen. Die Auswahl
  bleibt gespeichert, „Alle Highlights aus“ setzt sie zurück.
- **Neu:** Ein Schalter „Overlay an/aus“ oben rechts am Board blendet die Node-Ergänzungen direkt aus
  und wieder ein, ohne Alt oder Entsperren. Die Auswahl bleibt gespeichert.
- **Neu:** Aktivierte Stat-Nodes erscheinen heller und leicht in ihrer Node-Farbe getönt.
- **Behoben:** Tooltips über dem Board lassen das Daevanion-Overlay nicht mehr flackern; nur die
  verdeckten Nodes werden ausgespart.
- **Behoben:** Die Icons auf der Ingame-Weltkarte flackern nicht mehr, wenn das Fenstersymbol der
  Weltkarte nicht erkannt wird.

## 0.11.1 – 2026-10-22

- **Geändert:** Die Option „Bei visueller Erkennung in Instanzen ruhen“ lässt sich jetzt auch bei
  eingeschaltetem Netzwerk-Tracking einstellen, solange keine Netzwerk-Ortserkennung verfügbar ist.
- **Behoben:** Beschädigte Kartenzwischenspeicher werden erkannt und automatisch neu aufgebaut.
- **Behoben:** Pet-Level und Soul-Fortschritt werden immer als zusammengehöriger Stand angezeigt.
- **Behoben:** Soulcrest beendet sich zuverlässiger, ohne dass die Hängererkennung nachläuft.

## 0.11.0 – 2026-10-21

- **Neu:** Mehrere Vorwarnzeiten für Bosse, Events, Resets und eigene Alerts: 2, 5, 10 und 15 Minuten
  frei kombinieren und um eigene Zeiten ergänzen. „Aus“ pausiert die Erinnerung und behält die Auswahl;
  bisherige Einstellungen werden übernommen.
- **Neu:** Die Karte merkt sich Zoom und Ausschnitt für jede Karte einzeln, auch über Neustarts.
- **Geändert:** Daevanion-Overlay: Stat-Nodes haben jetzt eine Fassung in der Farbe des Nodes (grün,
  blau, orange) mit größeren Zahlen; das Kürzel steht unter dem Rahmen, Doppelboni in zwei Spalten.
- **Geändert:** Der Netzwerkschalter heißt jetzt „Netzwerk-Tracking“.

## 0.10.2 – 2026-10-21

- **Neu:** Das Daevanion-Overlay unterstützt jetzt auch das Board **Ariel** in allen acht Klassen,
  einschließlich der PvE- und Boss-Boni und der Doppelboni.

## 0.10.1 – 2026-10-21

- **Behoben:** Das Daevanion-Overlay verschwand, solange levelbare Nodes blau leuchteten. Es bleibt
  jetzt auch während der Animation sichtbar.

## 0.10.0 – 2026-10-21

- **Neu:** Daevanion-Overlay: Ist ein Daevanion-Board im Spiel geöffnet, zeigt Soulcrest auf jedem Node
  direkt, was er bringt: Skill-Nodes mit ihrem Skillbild und „+1“, Stat-Nodes mit Kürzel und genauem
  Bonus (z. B. „Crit +5“). Für Nezekan, Zikel, Vaizel, Triniel und Azphel in allen acht Klassen, auf
  Deutsch und Englisch.
- **Neu:** Das Overlay richtet sich automatisch am Board aus und ist immer durchklickbar. Die Klasse
  erkennt Soulcrest selbst; ein- und ausschalten, Kürzellegende und Vorschau aller Boards gibt es im
  Overlays-Tab.

## 0.9.1 – 2026-10-20

- **Neu:** Tab **Overlays**: alle acht Overlays an einem Ort, mit Einstellungen, Vorschau, Sprache,
  Sichtbarkeit in Aufnahmen und Hotkeys. Die Fachansichten verlinken direkt dorthin.
- **Neu:** Platzierungsmodus: Alle Overlays erscheinen mit Beispieldaten auf dem Spielmonitor (auch ohne
  laufendes Spiel) und lassen sich verschieben und skalieren, wahlweise mit 16-Pixel-Raster und Einrasten.
  Escape übernimmt den letzten Stand.
- **Neu:** „Wann anzeigen“ für alle Overlays gemeinsam: nur wenn AION 2 im Vordergrund ist (Standard)
  oder immer.
- **Neu:** Progressionsmodus: Option „Höchste Mob-Dichte zuerst“. Sie wählt das Pet mit den meisten
  Spawns auf der aktuellen Karte und führt zum dichtesten Farmbereich (200 m Umkreis) statt zum
  nächstgelegenen Spawn.
- **Neu:** Overlay-Themes im Overlays-Tab: Aion2 (stilisiert oder neutral), Obsidian, Nordlicht, Runen
  und Soulcrest legacy. Das Händler-Overlay behält seinen bisherigen Stil.
- **Geändert:** Das Aion2-Theme ist der neue Standard. Wer bisher ausdrücklich das alte Aussehen gewählt
  hat, behält „Soulcrest legacy“.
- **Verbessert:** Verblasste Marker auf der Minimap haben keine Hintergrundflächen mehr und verdecken
  weniger.

## 0.8.3 – 2026-10-20

- **Verbessert:** Nach einer Instanz (z. B. Abyss → Altgard) erkennt Soulcrest die neue Karte schneller:
  Während der Ruhe in Instanzen schaut es alle 2 Sekunden nach und prüft dabei mehrere Karten auf einmal.
- **Verbessert:** „My Routes“ ist kompakter: Wiederholen ist direkt erreichbar, lange Ziellisten zeigen
  die ersten drei Einträge und den Rest zusammengefasst.
- **Behoben:** Die Wiederholen-Einstellung einer Route bleibt jetzt dauerhaft gespeichert.
- **Behoben:** Das Händler-Overlay flackerte bei manchen Shop-Ansichten.

## 0.8.2 – 2026-10-18

- **Entfernt:** Die DPS-Vorschau ist vorerst wieder entfernt.

## 0.8.1 – 2026-10-18

- **Neu:** Tab **DPS** als frühe Vorschau: lokal gespeicherte Kämpfe mit Auswahl nach Lauf, Versuch
  und Teilnehmer, Skill- und Buff-Details und Boss-HP; auch ehemalige Gruppenmitglieder bleiben
  sichtbar. Unbekannte oder unvollständige Werte werden als solche gekennzeichnet, nicht als 0. Die
  Messung ist noch nicht für alle Kämpfe bestätigt.
- **Geändert:** Boss-Erinnerungen verschwinden, sobald ihr Countdown abläuft, auch ohne
  Spawn-Bestätigung.

## 0.8.0 – 2026-10-18

- **Neu:** Timer-Leiste im Spiel: eine schlanke Symbolleiste mit Countdowns für Events und Bosse,
  ohne Hintergrund, Größe 60–200 %, Bereiche wählbar, mit Vorschau im Timer-Menü.
- **Neu:** Boss-Erinnerungen erscheinen als eigene Hinweise, auch wenn das Timer-HUD aus ist, und
  bleiben bis zum bestätigten Spawn stehen. Die Anzeigedauer stellst du einmal zentral ein.
- **Neu:** Der Patchnotes-Tab ist ein durchsuchbarer Versionsleser.
- **Neu:** Das Händler-Overlay zeigt die Pet-Kategorie über dem Namen und die Zahl der Spawnpunkte je
  Farmkarte.
- **Verbessert:** Die Bossliste sortiert bestätigte Spawns zuerst; Bosszeiten bleiben dauerhaft
  erhalten. Fehlende Zeiten der Lower-Reshanta-Bosse werden aus dem Spielkalender ergänzt.
- **Verbessert:** Events in Alerts sind aufklappbar; die Overlay-Bereiche sind wählbar. Die
  Boss-Suche findet Reshanta-Karten auch unter „Abyss“. Neues Symbol für Dimensional Invasion.
- **Verbessert:** Die interaktive Karte lädt kompaktere Daten und zeichnet ihre Symbole flüssiger.
- **Geändert:** „Loot & Pet Progress“ blendet sich aus, solange nichts anzuzeigen ist.
- **Entfernt:** Der Boss-Lootpool im Boss-Rush-Tab.

## 0.7.6 – 2026-10-17

- **Geändert:** Cube Groups zeigen jetzt die echten Spawngruppen der Hidden Cubes statt Gebieten:
  Altgard 59, Verteron 95 Gruppen. Die Linien verbinden die möglichen Positionen derselben Gruppe;
  Spawnfolge, Belegung und Respawnzeiten bleiben unbekannt.

## 0.7.5 – 2026-10-16

- **Neu:** Ebene **Cube Groups** (unter Hidden Cube, getrennt für Karte, Minimap und Weltkarte):
  Auf Altgard und Verteron sind die Hidden Cubes eines Gebiets zu einer farbigen Gruppe verbunden,
  zum bequemen Abfliegen. Jeder Cube gehört zum nächstgelegenen Dorf oder Jagdgebiet; die Linien
  verbinden die echten Spawnpositionen. Das „?“ in der Legende erklärt die Ebene.

## 0.7.4 – 2026-10-16

- **Neu:** Pet-Aufstiege werden im Fortschritts-Overlay gefeiert: Stufe 1 und 2 leuchten 30 Sekunden
  lang direkt in der Fokus- oder „Letzte Beute“-Zeile auf, MAX bekommt eine eigene grüne Erfolgskarte.
  Pets auf MAX erscheinen nicht mehr unter „Letzte Beute“.
- **Behoben:** Das Händler-Overlay blinkte, fiel nach einer Weile aus oder sprang um ein Pixel.

## 0.7.2 – 2026-10-15

- **Verbessert:** Das Overlay auf der geöffneten Weltkarte zieht beim Verschieben und Zoomen spürbar
  direkter nach: frischere Bilder, ein kürzerer Weg bei HDR (im Mittel etwa 12 ms weniger
  Verzögerung, live gemessen).
- **Verbessert:** Das Diagnosepaket schlüsselt die Weltkarten-Verzögerung nach Aufnahme, Zeichnen und
  Anzeige auf.

## 0.7.1 – 2026-10-14

- **Neu:** Die Monstersuche im Map-Tab zeigt jedes Monster einmal, über alle Karten (DE/EN). Die Auswahl
  hebt alle Spawns hervor und zoomt passend; eine kompakte Infokarte zeigt Stufe und Soul-Stand des
  Pets und wechselt auf Wunsch zur Farmkarte.
- **Verbessert:** Die Stufenauswahl der Pets-Ebene ist eindeutiger: Haken bei „Stufen anzeigen“ für
  Stufe 1, Stufe 2 und MAX.
- **Verbessert:** Weniger CPU-Last: Die interaktive Karte zeichnet Spieler und Ziele sparsamer, das
  Overlay auf Minimap und Weltkarte bereitet Bilder ohne Rückstau vor (gemessen etwa 10–20 % weniger
  Last, kürzere Overlay-Verzögerung).

## 0.7.0 – 2026-10-14

- **Neu:** Beim Black Cloud Merchant steht unter jedem Pet-Angebot dein Soul-Stand (z. B. 0/5, MAX) und
  wo das Pet gefarmt wird (Abyss, Altgard, Verteron oder „Special“ ohne Farmort auf diesen Karten).
  MAX ist grün, Special bernsteinfarben, fehlende Pets (0/5) hellgold hervorgehoben. Ein- und
  ausschaltbar unter Optionen → Overlays; das Overlay ist immer durchklickbar.
- **Geändert:** Pets bilden eine gemeinsame Sammlung ohne Trennung nach Server. Der bisherige Stand
  wird übernommen (mit Sicherung vorher), manuelle Korrekturen bleiben.
- **Verbessert:** Souls zählen jetzt auch, wenn Soulcrest mitten im Spiel gestartet wird.

## 0.6.3 – 2026-10-13

- **Behoben:** Im Rift (und bei anderen neuen Server-Verbindungen) stoppte die Soul-Zählung nach etwa
  13 Sekunden. Neue Verbindungen werden jetzt zusätzlich erfasst, ohne die laufende Erfassung
  zurückzusetzen.
- **Verbessert:** Das Diagnosepaket unterscheidet die Ursachen von Erfassungslücken genauer.

## 0.6.2 – 2026-10-13

- **Behoben:** Pet-Stufen und Erkundung wurden nach dem Login manchmal nicht übernommen (weitere
  Login-Varianten, verlorene erste Pakete einer neuen Verbindung). Jetzt live nach mehreren direkten
  Charakterwechseln bestätigt.
- **Behoben:** Die Soul-Zählung konnte zeitweise stoppen; Pet-Aufstiege und der erste Erwerb eines Pets
  werden zuverlässig übernommen, auch auf Maximalstufe.
- **Behoben:** Eine fehlerhafte Teilliste beim Login verwirft nur noch sich selbst; Pets, Quests und
  Kibelisken werden unabhängig voneinander bestätigt.
- **Behoben:** Nach einer Instanz (z. B. Abyss → Altgard) wurde die neue Karte manchmal nicht erkannt.

## 0.6.1 – 2026-10-13

- **Neu:** Abgeschlossene Sealed Dungeons und Strongholds werden aus dem Spiel übernommen: direkt beim
  Abschluss und beim Login aus dem vollständigen Erkundungsstand. Kibelisken werden beim Binden und
  beim Login abgehakt. Erkundung zeigt nur noch „abgeschlossen“ oder „ohne Abschluss“.
- **Behoben:** Die Soul-Zählung stoppte manchmal nach wenigen Souls, wenn das Spiel eine zusätzliche
  Verbindung öffnete. Unbekannte Datenformate halten die Zählung nicht mehr an.
- **Behoben:** Boss-Timer wurden kurz nach dem Empfang als unbestätigt angezeigt; sie bleiben jetzt
  für die ganze Sitzung gültig, bis die Verbindung abbricht.
- **Verbessert:** Das Setup erklärt, dass für Pets und Erkundung einmal die Charakterauswahl (erneuter
  Login) nötig ist, und zeigt je Bereich, ob die Daten schon da sind.

## 0.6.0 – 2026-10-12

- **Neu:** Pet-Stufen, verfügbare Souls und der Erkundungsfortschritt des eingeloggten Charakters
  werden passiv aus dem eigenen Spielverkehr erkannt, ohne Scans. Eine Statuskarte zeigt, ob die
  Erkennung aktiv ist. Bisherige Stände bleiben erhalten (vor der Umstellung wird eine Sicherung
  angelegt), manuelle Korrekturen haben Vorrang.
- **Neu:** Boss-Timer stehen direkt an den Boss-Symbolen der interaktiven Karte.
- **Neu:** Die Kartenlegende hat drei Spalten: Minimap, interaktive Karte und Weltkarte lassen sich
  getrennt einstellen, auch für Orte, NPCs und Monster.
- **Neu:** Sealed-Dungeon-Stationen der Leveling-Routen tragen ihren Namen statt „Stop“.
- **Verbessert:** Boss Rush, Erkundungsfortschritt und Alerts sind übersichtlicher für 16:9
  aufgebaut; die Legende ist kompakter.
- **Entfernt:** Pet-Scan und Exploration-Scan per Texterkennung sowie die Windows-OCR-Sprachpakete im
  Installer. Dungeons und Strongholds werden nicht mehr durch Annäherung oder Betreten abgehakt; der
  Status kommt aus dem Spiel und lässt sich in der Erkundungsübersicht korrigieren.

## 0.5.0 – 2026-10-12

- **Neu:** Tab **Alerts** mit Event-Timern für EU-Server (deutsche Zeit): Shugo Festival, Dimensional
  Invasion, Spacetime Rift (mit Portalphase), Abyss Siege sowie täglicher und wöchentlicher Reset.
  Zeitachse über 12, 24 oder 48 Stunden, laufende und nächste Events, Erinnerungen mit Vorwarnung
  zum Einschalten.
- **Neu:** Eigene Erinnerungen: stündlich, täglich, wöchentlich, alle N Tage, im Minutenabstand oder
  einmalig, je mit Overlay und/oder Ton.
- **Neu:** Boss-Erinnerungen aus den erfassten Boss-Timern, gemeinsam in Alerts und Boss Rush: pro Boss
  Vorwarnung aus, 2, 5, 10, 15 Minuten oder eigene Zeit.
- **Neu:** Töne: kurzer Standard-Doppelton oder eigene MP3-Dateien aus einer gemeinsamen Bibliothek,
  direkt an jeder Event- und Bosskarte wählbar und testbar.
- **Neu:** Overlays für Timer, Kurzbenachrichtigungen (auch bei ausgeblendeter Minimap sichtbar) und
  eine Event-Zeitachse (standardmäßig aus); alle kompakt, frei skalierbar per Ziehgriff, mit Schloss,
  Alt-Freigabe und eigenen Hotkeys.
- **Neu:** Der Karten-Tab zeigt eine kompakte Timer-Liste aller Events und ausgewählten Bosse.
- **Behoben:** Die interaktive Karte sprang nach dem Wegteleportieren wiederholt zum Abyss zurück
  (veraltete Position oder Aufnahme).

## 0.4.7 – 2026-10-11

- **Verbessert:** Der Installer zeigt beide OCR-Sprachen (Englisch und Deutsch) mit ihrem Status;
  bereits installierte Pakete sind als installiert markiert. Deutsch ist optional und hilft, wenn das
  Spiel auf Deutsch läuft oder du die Spielsprache wechselst. Maßgeblich ist die Sprache des Spiels,
  nicht die der Soulcrest-Oberfläche.

## 0.4.6 – 2026-10-11

- **Neu:** Das Loot-Overlay zeigt unter dem Monsternamen klein und grau den Soul-Namen
  (`Soul: <Pet>`). Das Fokus-Pet erscheint nicht mehr zusätzlich unter „Letzte Beute“; seine Drops der
  letzten Minute stehen als +N auf der Fokuskarte.
- **Neu:** Der Pet-Scan läuft direkt im Setup; markierte Ergebnisse werden bei „Weiter“ übernommen.
- **Verbessert:** Der Exploration-Scan erkennt Karte und geöffnete Liste selbst und folgt ihnen, auch
  beim Wechsel. Der Start sitzt jetzt oben im Exploration-Tab.
- **Verbessert:** Gekürzte Ortsnamen („Versiegelter Dunge…“, lange Dungeon-Namen) werden mit den
  vollständigen deutschen und englischen Namen abgeglichen; Kartenbeschriftungen daneben stören nicht
  mehr. Der Abschluss-Haken wird auch bei sehr kleiner und sehr großer UI-Skalierung gefunden.
- **Behoben:** Ein Overlay ließ sich manchmal trotz losgelassener Alt-Taste weiter verschieben. Das
  Schloss zeigt jetzt den echten Zustand und sperrt sofort.

## 0.4.5 – 2026-10-11

- **Neu:** Erkundungsübersicht im Exploration-Tab: Zähler je Kategorie, Suche (DE/EN), Filter
  Offen/Erledigt/Gesperrt und eine Checkliste. Sie folgt automatisch der Karte, auf der du im Spiel
  bist (lässt sich fixieren), schlägt den nächsten offenen Ort vor und nennt die Voraussetzungen
  gesperrter Dungeons.
- **Verbessert:** Der Progressionsmodus folgt einem Kartenwechsel im Spiel (z. B. Altgard → Abyss),
  auch wenn „Spieler verfolgen“ aus ist.
- **Verbessert:** Pet-Scan-Tab überarbeitet: drei Schritte, Suche und Filter, Prüfbedürftiges zuerst,
  Korrekturen direkt in der Zeile, Sammelübernahme markierter Ergebnisse.
- **Behoben:** Die Pet-Liste zeigt nur noch Pets mit belegter Soul-ID; doppelte Einträge (z. B.
  Modified Karnif) sind zusammengeführt, „Gatekeeper“ ist kein eigenes Pet mehr. Abgeschnittene Namen
  wie „Aultrossts Doppelga…“ werden richtig zugeordnet.
- **Geändert:** Spieler-Tracking und „Spieler verfolgen“ sind neu standardmäßig an; gespeicherte
  Einstellungen bleiben.

## 0.4.4 – 2026-10-11

- **Behoben:** Beim Wechsel der Karte konnte die interaktive Karte mit einem Fehler hängen bleiben
  (veraltete Zielmarker der vorherigen Karte).
- **Verbessert:** Der Exploration-Scan liest auch ausgegraute, kontrastarme Erkundungslisten und
  Ultrawide-Auflösungen zuverlässiger; ein Abschluss braucht weiterhin zwei eindeutige Lesungen.
- **Verbessert:** Neue Scan-Kachel mit drei Schritten, Start/Stopp und getrennten Zählern; die
  Scanhilfe im Spiel hat eine klare Legende (Grün = Name zweimal gelesen).

## 0.4.3 – 2026-10-11

- **Neu:** Sealed Dungeons werden beim Betreten abgehakt, auch ohne Progressionsmodus: Nach einer Position
  im Abschlussradius muss eine Instanz folgen. Vorbeigehen hakt nichts mehr ab. Strongholds genügt
  weiterhin der Radius.
- **Verbessert:** Zielmarker für Sealed Dungeons, Kibelisken und Quests sehen jetzt aus wie die der
  Ressourcen: Ring um das Spielsymbol, Linie ab dem Rand, Icon und Entfernung neben dem Ring. Das gilt
  in allen Modi (markiert, Progression, Leveling-Routen).

## 0.4.2 – 2026-10-10

- **Behoben:** Im Ring markierter Ressourcen und Versteckter Kuben liegt kein zusätzliches Symbol mehr,
  wenn die Kategorie auf der Karte eingeblendet ist; das Spielsymbol bleibt sichtbar.

## 0.4.1 – 2026-10-10

- **Verbessert:** Zielmarker im Spiel verdecken die Ressourcensymbole nicht mehr: Der Ring liegt um das
  Symbol, Pfeile beginnen und enden am Ringrand. Markierte Ressourcen und Versteckte Kuben zeigen ihr
  Icon neben dem Ring statt des Namens, die Entfernung bleibt.

## 0.4.0 – 2026-10-10

- **Neu:** Leveling-Routen für Asmodier und Elyos, Episode 2–6 mit Levelbereich. Die Route führt Station
  für Station über die Karte, merkt sich den Fortschritt pro Charakter und setzt nach einem Neustart fort.
  Monsteraufgaben zweigen zum nächsten passenden Spawn ab.
- **Neu:** Leveling-Overlay im Spiel mit aktueller Station, Fortschritt und Weiter/Zurück.
- **Neu:** Der Progressionsmodus verfolgt mehrere Ziele zugleich: Pets, Sealed Dungeons und Strongholds
  beliebig kombiniert, das nächstgelegene offene Ziel zuerst. „Am nächsten an der vollen Stufe“ ist jetzt
  eine Option unter „Ziel je Pet“.
- **Neu:** Overlays lassen sich direkt bedienen: Schloss-Knopf zum Entsperren, Verschieben mit gehaltener
  Alt-Taste. Alle Overlay-Tastenkürzel sind unter Optionen frei belegbar.
- **Neu:** Bei geöffnetem ESC-Menü blendet Soulcrest seine Overlays aus.
- **Neu:** Routen werden im eigenen Format `.soulroute` gespeichert. Vorhandene Routen übernimmt
  Soulcrest automatisch, die Leveling-Routen kommen dazu.
- **Verbessert:** Das Pet-Scan-Overlay markiert alle Karten, die die Ergebnisliste zum Prüfen anzeigt,
  auch unsicher erkannte und unbekannte gesperrte Pets.
- **Verbessert:** Aufgeräumter Karten-Tab: Erklärungen stehen hinter einem ?-Symbol.
- **Verbessert:** Boss-Rush-Loot nach Seltenheit sortiert und farbig markiert.
- **Behoben:** Das Pet-Scan-Overlay erscheint auch, wenn das Pet-Fenster die Minimap verdeckt.

## 0.2.8 – 2026-10-09

- **Neu:** Boss Rush mit eigenem Tab. Soulcrest liest die Field-Boss-Spawns passiv aus dem Spielverkehr
  (Bossliste im Spiel einmal öffnen), führt dich in Spawn-Reihenfolge von Boss zu Boss und hängt den
  nächsten Spawn als gestrichelte Linie an. Auch rechts im Kartenmenü schaltbar.
- **Neu:** Boss-Overlay mit den nächsten Spawns, Porträts und Countdowns; Anzahl, Größe und Position
  einstellbar.
- **Neu:** Alerts für ausgewählte Bosse mit Vorwarnzeit, Anzeigedauer und optionalem Signalton.
- **Neu:** Aufklappbare Lootpools pro Boss mit Item-Icons, deutschen/englischen Namen und Suche.
- **Verbessert:** Boss-Timer bleiben nach Teleports und einem Neustart erhalten.
- **Verbessert:** Modernisierte Ingame-Overlays. Loot-Kacheln zeigen ihre Seltenheit in Farbe; der
  Loot-Fokus folgt dem markierten Pet oder dem Fortschrittsziel.
- **Verbessert:** Strg+Alt+L entsperrt Loot- und Boss-Overlay gemeinsam zum Verschieben.
- **Verbessert:** Das Setup zeigt während der Installation des Windows-OCR-Pakets einen laufenden Balken
  und den Hinweis, dass das einige Minuten dauern kann.
- **Geändert:** Der Tab „Pet-Fenster“ heißt jetzt „Pet Scan“.

## 0.2.7 – 2026-10-08

- **Neu:** Alle Fortschrittsscans (Pets, Kibelisken, Dungeons, Garnisonen) funktionieren mit dem deutschen
  Spielclient.
- **Neu:** Der Pet-Scan zeigt auf jeder Karte den erkannten Namen und Wert. Mit Strg + Linksklick auf den
  Wert lässt er sich direkt korrigieren.
- **Neu:** Die Sprache der Namen im Loot-Overlay ist unter Optionen wählbar; standardmäßig folgt sie dem
  Spiel.
- **Verbessert:** Der Pet-Scan liest Kartenwerte deutlich sicherer: Er prüft die Stufe im Kreis gegen den
  Zähler, verwirft Bilder während des Scrollens und markiert widersprüchliche Werte zum Prüfen.
- **Verbessert:** Der Pet-Scan startet schneller.
- **Verbessert:** Zeigt die Dungeon- oder Garnisonenliste 100 %, übernimmt der Erkundungs-Scan die ganze
  Kategorie; Durchscrollen entfällt. Unter 100 % zählen nur Orte mit Abschluss-Haken in derselben Zeile.
- **Verbessert:** Gekürzte deutsche Ortsnamen und „Eingang zu …“ werden sicherer zugeordnet.
- **Geändert:** Neues Soulcrest-Logo.

## 0.2.5 – 2026-10-07

- **Neu:** Das Setup führt jetzt auch zum Pet-Scan und fragt nach der Erkundung: Wer mit dem Charakter
  schon alles erkundet hat, hakt mit einem Klick alles ab (mit Rückgängig), sonst geht es zum
  Erkundungs-Scan.
- **Geändert:** Das Loot-Tracker-Overlay zeigt den Namen des Monsters, das du jagst, statt des Pet-Namens
  (z. B. „Soft Breeze Spirit“ statt „Lesser Wind Spirit“).
- **Verbessert:** Kleine, stark gezoomte Minimaps über strukturarmem Gelände (Küste, Sand) verlieren die
  Position nicht mehr ständig; solange die Karte sauber mitläuft, hält Soulcrest die Position.
- **Verbessert:** Die Hinweise der Scans sind in Aufnahmen sichtbar, wenn „Overlays in Aufnahmen sichtbar“
  gewählt ist.
- **Behoben:** Der Pet-Scan verwechselt Pets nicht mehr, die sich nur in der Farbe unterscheiden (z. B.
  Stone Spirit und Odyle Stone Spirit).
- **Behoben:** Ein unbekanntes Pet zeigte beim Scan kurz den Stand eines anderen.
- **Verbessert:** Das Diagnosepaket enthält das letzte Bild des Pet-Scans.

## 0.2.4 – 2026-10-07

- **Neu:** Gefahrenzonen der Wachen. Die Wachen an den Kibelisken töten Spieler der anderen Fraktion mit
  einem Schlag; Soulcrest zeigt um sie eine rote, halbtransparente Zone auf Minimap und Vollbildkarte.
  Im Setup wählst du deine Fraktion: Elyos sehen die Zonen auf Altgard, Asmodier auf Verteron. Radius
  (Standard 40 m) und Karten unter Optionen → Overlays.
- **Neu:** Das Pet-Overlay lässt sich im entsperrten Modus (Strg+Alt+L) an jeder Ecke größer oder kleiner
  ziehen; alles skaliert mit.
- **Geändert:** Markierte Pets tragen im Overlay den Namen des Monsters, das ihre Soul fallen lässt
  (z. B. „Drana Mutant“ statt „Drana Mutant Brute“).

## 0.2.3 – 2026-10-07

- **Verbessert:** Das Overlay folgt der Karte jetzt fast ohne Verzögerung (rund 20 statt 150 ms). Die
  Aufnahme hat neue Spielbilder oft verworfen und mit veralteten gearbeitet, besonders mit HDR.
- **Verbessert:** Beim Ziehen der Weltkarte bleibt das Overlay auf der Karte; vorher hielten Liste und
  Leisten am Rand es fest.
- **Verbessert:** Wechsel zwischen Weltkarte und kleiner Karte in rund 0,2 statt 2–3 Sekunden.
- **Verbessert:** Deutlich weniger Prozessorlast bei offener Weltkarte.

## 0.2.2 – 2026-10-07

- **Verbessert:** Bei offener Weltkarte folgt das Ingame-Overlay der Karte flüssig und hängt beim
  Verschieben nicht mehr nach.

## 0.2.1 – 2026-10-07

- **Neu:** Patchnotes gibt es jetzt auch auf Englisch; Soulcrest zeigt sie in der Sprache der Oberfläche,
  auch im Update-Hinweis.
- **Verbessert:** Die Windows-Titelleiste ist dunkel wie Soulcrest; unter Windows 11 hat sie die Farbe der
  Kopfzeile.
- **Behoben:** Wird eine laufende Route mit „Alle entfernen“ beendet oder durch eine andere ersetzt, ist
  ihr Wiederholen danach aus.
- **Behoben:** Ein Fehler, der sich ständig wiederholt, öffnet nicht mehr Hinweisfenster über
  Hinweisfenster: höchstens eines gleichzeitig, derselbe Fehler höchstens einmal pro Minute.

## 0.2.0 – 2026-10-07

- **Neu:** Soulcrest 0.2 – der erste öffentliche Abschnitt: frei auf GitHub, mit Updates aus der App heraus.
- **Neu:** Der Progressionsmodus beachtet die Freischalt-Reihenfolge der Sealed Dungeons. Auf Verteron
  öffnen Distorted Cave → Fissure Cave → Rift Cave nacheinander, auf Altgard Lost Ruin → Twisted Pit →
  Rift Fissure; die Ruinen der Uralten Stadt Roah erst nach allen anderen Sealed Dungeons der Karte.
  Gesperrte Dungeons überspringt er, das Popup auf der Karte nennt, was noch fehlt.
- **Geändert:** Rechtsklick auf Kibelisks, Sealed Dungeons und Strongholds markiert sie wieder als Ziel.
  Binden bzw. Abhaken steht jetzt im Popup beim Linksklick.
- **Behoben:** Der Schalter „Gebiete“ ist weg; er blendete nichts ein. Die Gebietsnamen schaltet die
  Ebene „Regions“.

## 0.1.31 – 2026-10-07

- **Neu:** HDR-Aufnahme. Läuft der Monitor in HDR, nimmt Soulcrest das Spiel in voller HDR-Tiefe auf und
  rechnet es für die Erkennung um. Bisher kam das Bild auf HDR-Monitoren stark überstrahlt an.
- **Neu:** Routen haben eine einheitliche Farbe. Ein Klick auf den Farbpunkt vor der Route wählt sie;
  Stopps und Linien auf der Karte und im Spiel nehmen sie an. Neue Routen bekommen die nächste freie Farbe.
- **Verbessert:** Updates laden nur noch rund 100 MB statt 400 MB, solange sich die Kartendaten nicht
  ändern. Das Update läuft still durch und startet Soulcrest danach neu.
- **Verbessert:** Markierte Ziele und Routenstopps zeigen ihr Symbol, auch wenn ihre Ebene ausgeblendet ist.
- **Geändert:** Kartenseite aufgeräumt: Tracking sowie Ziele und Routen stehen je in einer Kachel,
  Erklärungen hinter „Hilfe“. Die Pet-Filter (Stufen, nur kartenexklusive) stehen jetzt unter „Pets“ in
  den Ebenen, „Gebiete“ in deren Kopfzeile.

## 0.1.30 – 2026-10-07

- **Neu:** Soulcrest ist öffentlich auf GitHub: <https://github.com/NewAge-BD/Soulcrest>. Jede Version
  gibt es dort als Windows-Installer unter „Releases“.
- **Neu:** Update-Suche. Nach dem Start sucht Soulcrest nach einer neuen Version und zeigt ihre
  Patchnotes; „Jetzt aktualisieren“ lädt den Installer, prüft ihn und startet ihn. Unter Info gibt es
  „Nach Updates suchen“ und den Schalter für die Suche beim Start.
- **Neu:** Unter Info lässt sich Soulcrest freiwillig über Ko-fi unterstützen.
- **Geändert:** Lizenz PolyForm Noncommercial 1.0.0 (nicht kommerziell nutzbar).
- **Entfernt:** Das alte Loot-Tracking per Texterkennung; Souls zählt nur noch der Netzwerk-Tracker.

## 0.1.29 – 2026-10-07

- **Neu:** Reiter „Patchnotes“ zeigt, was sich in jeder Version geändert hat. Die installierte Version
  ist markiert.

## 0.1.28 – 2026-10-07

- **Verbessert:** Das Spieler-Tracking braucht etwa halb so viel CPU. Unterwegs sank die Last im Test
  von 1,4 auf 0,7 Prozessorkerne, im Stand auf unter einen halben.
- **Behoben:** Eine kurz gesperrte Datei (Virenscanner, Sicherung) lässt Soulcrest nicht mehr abstürzen
  und beendet nicht mehr das Tracking. Soulcrest versucht das Speichern erneut und zählt die Souls
  weiter.
- **Behoben:** Der Loot-Tracker verpasst keine Souls mehr, wenn sich gerade eine Netzwerkverbindung
  öffnet.
- **Neu:** Unerwartete Fehler landen in `logs\errors.log` (auch im Diagnosepaket). Bei Fehlern im
  Fenster erscheint ein Hinweis, Soulcrest läuft weiter.

## 0.1.27 – 2026-10-07

- **Neu:** Das Setup prüft Npcap und das Windows-OCR-Paket. Fehlt etwas, lädt es auf Wunsch den
  offiziellen Npcap-Installer von npcap.com und lässt Windows das OCR-Paket installieren. Dafür fragt
  Windows einmal nach Administratorrechten.
- **Neu:** Kurzes Einrichtungs-Tutorial beim ersten Start. Ein Video zeigt, wie man im Spiel die Minimap
  vergrößert, daneben markierst du den Minimap-Bereich. „▶ Setup starten“ oben in den Optionen öffnet
  es jederzeit wieder.
- **Geändert:** Der Questrunner ist vorerst wieder entfernt und archiviert. Er kommt überarbeitet
  zurück.

## 0.1.26 – 2026-10-07

- **Neu:** Questrunner-Modus. Auf der Karte unter Tracking mit ▶ starten. Karte und Overlay im Spiel
  zeigen die letzten 3 Schritte grau und die nächsten 3 farbig, dazu eine Linie mit Entfernung zum
  aktuellen Schritt. Die Anzahl stellst du im Popup eines Schritts mit − / + ein.
- **Neu:** Die Questlines liegen bei. Asmodier und Elyos haben je alle Episodenquests von Stufe 1–45,
  mit Questtexten und Zielorten aus den gaming.tools-Questdaten. Der Fortschritt wird je Charakter
  gespeichert.
- **Neu:** Questlog lesen. Unter Optionen → Questlog den Quest-Tracker markieren. Im Questrunner-Modus
  springt Soulcrest dann von selbst zum offenen Ziel. Bisher nur der englische Client.
- **Neu:** Weiter geht es auch bei Ankunft am Ziel (10 m) oder mit ◀ / ▶ in der Kachel.
- **Neu:** Der Questrunner-Reiter zeigt rechts eine Karte. Ein Klick auf die Schrittnummer zeigt den
  Schritt dort.
- **Verbessert:** Das Spieler-Tracking ruht in Instanzen ohne Karte und spart so Leistung. Nach dem
  Ladebildschirm läuft es von selbst wieder an.
- **Behoben:** Soulcrest löscht veraltete Karten-Vorlagen fürs Tracking. Bisher sammelten sich bei
  jedem Kartendaten-Update mehrere hundert MB an. Die Protokolle bleiben unter 2 MB.

## 0.1.25 – 2026-10-06

- **Neu:** Questrunner, Teil 1 (Aufnahme und Editor). Im Reiter „Questrunner“ eine Aufnahme starten
  und an jedem Questziel mit Strg+Alt+S oder „Schritt setzen“ im Panel über dem Spiel einen Schritt
  setzen. Danach öffnet sich ein Notizfeld.
- **Neu:** Schritte rasten auf einen Kibelisk, Sealed Dungeon, Stronghold oder NPC im Umkreis von
  12 m ein. „Ohne Ort“ ist für Instanzen und Kartenwechsel, „Neue Quest“ beginnt die nächste Quest.
- **Neu:** Der Editor benennt um, sortiert, ordnet zu und löscht. Auf der Karte stehen nummerierte
  Schritte und die gelaufene Wegspur; Schritte lassen sich dort mit der Maus verschieben.
- **Behoben:** Der Kibelisk „Shulak Street Stall“ wird erkannt (bisher zweimal als „Steel Hammer
  Temporary Trading Post“ geführt). Bisherige Haken ziehen mit um.
- **Verbessert:** Der Kibelisk-Scan verzeiht einen falsch gelesenen Buchstaben, z. B. „Idun's Lake“.
- **Geändert:** Die Kartendaten stammen mit Erlaubnis von aion2.gaming.tools; Karte und Info
  verlinken die Seite jetzt.

## 0.1.24 – 2026-10-06

- **Neu:** Kartenseite neu aufgeteilt. Ebenen und Suche links, Tracking, Wegführung, Ziele, Routen und
  Anzeige rechts; beide Seiten lassen sich am Kartenrand einklappen.
- **Neu:** Kibelisks auf der Karte: gebundene in Farbe, nicht gebundene grau, ohne grünen Haken.
- **Verbessert:** Wechselt das Tracking die Karte (Teleport), bleibt die Zoomstufe erhalten und die
  Karte zentriert auf dich.
- **Behoben:** Bei vielen Suchtreffern wurde die Trefferliste zu Punkten zusammengequetscht.
- **Behoben:** Ein Klick auf einen Monster-Treffer blendete die ganze Monster-Ebene dauerhaft ein.
  Jetzt werden nur die Fundorte dieses Namens hervorgehoben, „Aufheben“ nimmt sie wieder weg.

## 0.1.23 – 2026-10-06

- **Neu:** Reiter „Scan Exploration Progress“: Sealed Dungeons, Strongholds und Kibelisks werden in
  einem Scan eingelesen. Soulcrest erkennt selbst, welche Liste auf der Weltkarte offen ist. Er
  ersetzt die drei Einzelreiter.
- **Neu:** Kibelisk-Liste scannen. „Bind Complete“ hakt ab, „Binding Incomplete“ nimmt den Haken zurück,
  nicht entdeckte Kibelisks gelten als nicht gebunden. Gekürzte Namen werden zugeordnet.
- **Behoben:** Unter der Kartensuche erschien statt der Treffer ein Kasten mit Punkten. Das war die
  Vorschlagsliste des eingebauten Browsers; sie ist jetzt abgeschaltet.

## 0.1.22 – 2026-10-06

- **Neu:** Entfernung in Spielmetern an Rechtsklick- und Progressionszielen im Overlay, z. B. „Ninir ·
  258 m“. Im Spiel geprüft: 259/997/907 m gegen 258/998/906 m.
- **Neu:** Soulcrest erkennt nach jedem Ladebildschirm den eingeloggten Charakter und wechselt das
  Erkundungsprofil von selbst. Unbekannte Charaktere bekommen ein Profil; ein unbenanntes
  „Character 1“ wird dabei übernommen, die Haken bleiben (bei laufendem Loot-Tracking).
- **Neu:** Kibelisks werden je Charakter abgehakt, sobald du sie erreichst. Der Haken ist auf der Karte
  sichtbar und per Rechtsklick rücknehmbar.

## 0.1.21 – 2026-10-06

- **Neu:** Markierst du ein Pet (Rechtsklick oder Progressionsmodus), zeigen Karte und Ingame-Karte
  alle seine Spawn-Stellen und die Monster, die seine Soul droppen, als rote Punkte. Das gilt auch,
  wenn Filter das Pet sonst ausblenden.
- **Geändert:** Per Rechtsklick markierte Pets verschwinden nicht mehr bei Ankunft, sondern erst, wenn
  das Pet die nächste Stufe erreicht. Pets in gespeicherten Routen verschwinden weiter bei Ankunft.
- **Neu:** Pet-Ziele im Overlay zeigen den Soul-Stand der Stufe, z. B. „Superior Water Spirit 24/25“.
- **Behoben:** Zielnamen im Overlay werden am Kartenrand nicht mehr abgeschnitten.

## 0.1.20 – 2026-10-05

- **Neu:** Ressourcen-Unterarten in der Legende, z. B. Edelsteine → Saphir, Diamant, Rubin. Jede mit
  eigenem Icon und einzeln ein- und ausblendbar.
- **Neu:** Auf der Karte und der Ingame-Karte zeigt jede Ressource das Icon ihrer Sorte, Diamanten und
  Rubine sind also direkt unterscheidbar.
- **Verbessert:** Die Auswahl der Unterarten wird je Karte gespeichert; die Suche blendet eine
  ausgeblendete Unterart automatisch ein.

## 0.1.19 – 2026-10-05

- **Neu:** Routen speichern. Eine mit Shift+Rechtsklick markierte Folge (ab 2 Zielen) speicherst du in
  der neuen Kachel „Routen“ unter einem eigenen Namen.
- **Neu:** ▶ ruft eine gespeicherte Route jederzeit wieder auf und ersetzt die markierten Ziele.
- **Neu:** Wiederholmodus ⟳ je Route: Nach dem letzten Ziel beginnt die Runde von vorn, auch nach
  einem Neustart von Soulcrest.
- **Geändert:** Erreichst du in einer Folge ein späteres Ziel, verschwinden übersprungene Ziele davor
  gleich mit.

## 0.1.18 – 2026-10-05

- **Verbessert:** Das Spieler-Tracking braucht pro Suche etwa 60 statt 300 ms.
  - Ob die Weltkarte offen ist, erkennt Soulcrest am Symbol oben links (Idee aus der Community 😉).
  - Die Minimap wird beim Mitverfolgen verkleinert gelesen.
- **Verbessert:** Stehst du still, sucht das Tracking seltener, bis alle 2 s. Bei Bewegung sofort wieder
  normal.
- **Neu:** Der Diagnosebericht zeigt den aktuellen Suchtakt.

## 0.1.17 – 2026-10-05

- **Neu:** Mit Rechtsklick oder Shift+Rechtsklick gesetzte Ziele verschwinden, sobald du sie erreichst,
  wie im Fortschrittsmodus. Bei einer Kette führt die Linie danach vom Spieler zum nächsten Ziel.
- **Neu:** Den Abschlussradius kannst du jetzt auch bei „Ziele“ einstellen; 0 schaltet das
  Verschwinden ab.
- **Geändert:** Standard-Abschlussradius 15 statt 40 Kartenpixel. Ein unveränderter alter Wert wird
  automatisch umgestellt.

## 0.1.16 – 2026-10-05

- **Behoben:** Soulcrest hing sekundenlang, teils über 40 s, solange im Spiel die große Weltkarte offen
  war. Das Ingame-Overlay wird jetzt im Hintergrund gezeichnet und ist rund 7-mal schneller.
- **Verbessert:** Pet- und Ressourcensymbole auf der Ingame-Karte werden einmal vorgezeichnet und
  danach nur noch kopiert.

## 0.1.15 – 2026-10-05

- **Neu:** Fortschrittsmodus „Pets · Closest to completion“ führt zum Pet, dem die wenigsten Souls zur
  vollen Stufe fehlen. Bei Gleichstand gewinnt das nähere.
- **Neu:** Ressourcen und Versteckte Kuben, die in der Kartenlegende eingeblendet sind, erscheinen auch
  auf Minimap und Vollbildkarte.
- **Neu:** Rechtsklick auf Sealed Dungeon oder Garnison: Ziel setzen oder entfernen, Haken setzen oder
  entfernen.
- **Neu:** Hänger-Wächter im Diagnosebericht (Abschnitt „Hänger“).
- **Verbessert:** Ressourcen, Kuben und Orte zeigen ihr Legenden-Icon und wachsen beim Zoomen wie die
  Pet-Symbole.
- **Verbessert:** Die Legendenauswahl wird pro Karte gespeichert.
- **Verbessert:** Exploration-Tabs reagieren schneller.

## 0.1.14 – 2026-10-04

- **Neu:** Eigenes Programmsymbol.

## 0.1.13 – 2026-10-04

- **Behoben:** Der gelbe Windows-Aufnahmerand lässt sich wieder abschalten, wie in Grindcrest.
