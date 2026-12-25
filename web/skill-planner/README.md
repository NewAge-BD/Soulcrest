# Skill Planner im Web

Eigenständige Webversion von Skill Planner, Gear, Arcana und Daevanion Board Planner. Statische Dateien,
keine Abhängigkeiten, kein Server und keine Daten vom Spiel oder vom Rechner des Nutzers.

```powershell
python scripts/build_skill_planner_web.py     # fertige Seite nach artifacts/skill-planner-web
python -m http.server 5192 --bind 127.0.0.1 --directory artifacts/skill-planner-web
node --test tests/skill-planner-web.test.cjs  # mit SKILL_PLANNER_FULL=1 alle Board-Fälle
```

Der Ordner `artifacts/skill-planner-web` läuft auf jedem Webserver, auch in einem Unterverzeichnis.
Direkt per Doppelklick (`file://`) geht es nicht, weil Browser dort Module und Worker sperren.

Nach Änderungen an Skills, Boards, Gear oder Arcana-Regeln der App Katalog und Referenzen neu erzeugen:

```powershell
dotnet run --project scripts/skill-planner-web -c Release -- web/skill-planner/data/catalog.json tests/fixtures/skill-planner-web/reference.json
```

- `js/milp.js`, `skills.js`, `arcana.js`: exakte Verteilung wie in der App.
- `js/boards.js`: Routensuche. Jede Route ist gültig, das Optimum aber nicht bewiesen.
- `js/planner.js`: Plan einer Klasse mit allen Berechnungen; `view-*.js` zeigen ihn an.
- `data/top-players.json`: Häufigkeiten von Ausrüstung und Soulbinds je Klasse, ohne Namen. `data/skill-info.json`: Skilltexte.
- Stigma-Skills: Daten und Bilder kommen beim Build aus `data/combat/stigma-skills.json` der App, hier liegt keine Kopie.
- `texts.en.json`: nur Texte, die es in der App nicht gibt. Alle anderen kommen aus `Localization/en.json`.

Der Code steht unter der [PolyForm Noncommercial License 1.0.0](../../LICENSE.md); Spielinhalte und die Daten von aion2.gaming.tools sind ausgenommen.
Der sichtbare Link auf aion2.gaming.tools in der Fußzeile ist Bedingung der Datennutzung.
