<div align="center">

<img src="docs/images/logo.png" width="96" alt="Soulcrest-Logo">

# Soulcrest

**Der kostenlose Begleiter für Aion 2.**<br>
Dein Combat Score bis zur letzten Quelle aufgeschlüsselt, Offline-Karte, Pet- und Soul-Tracking, ein kompletter Build-Planer, Loot-Sessions und Overlays direkt im Spiel.

[![Neueste Version](https://img.shields.io/github/v/release/NewAge-BD/Soulcrest?label=Version&color=2dd4bf)](../../releases/latest)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-3b82f6)](#voraussetzungen)
[![Lizenz: PolyForm Noncommercial](https://img.shields.io/badge/Lizenz-PolyForm%20Noncommercial-a78bfa)](LICENSE.md)

**[Download für Windows](../../releases/latest)** · **[Skill Planner im Browser](https://newage-bd.github.io/Soulcrest/)** · [Patchnotes](docs/PATCHNOTES.md) · [English](README.md)

</div>

![Interaktive Karte von Altgard mit Pet-Spawns, Kibelisken und geplanter Route](docs/images/de/map.webp)

Soulcrest läuft lokal auf deinem PC, ist [passiv](#sicherheit-was-soulcrest-macht-und-was-nicht) und auf Deutsch und Englisch verfügbar.
Die App-Screenshots zeigen Beispieldaten.

## Sieh, woher dein Combat Score kommt

Soulcrest schlüsselt die Werte deines Charakters bis zum einzelnen Item, Titel, Flügel und Board auf und zeigt,
**wie viel Combat Score jedes davon bringt**.

![Angriff und Verteidigung, aufgeschlüsselt nach Ausrüstung, Titeln, Flügeln und Daevanion Boards, jede Zeile mit ihrem Combat Score](docs/images/de/combat-score.webp)

- **Jede Quelle in einer eigenen Zeile**: Ausrüstung, Skin-Sammlung, Titel, Flügel, Genus Insight, Pantheon, Pets und Daevanion Boards,
  jeweils mit Menge und Combat Score.
- **Vom Grundwert zum Ergebnis**: sieh, was Macht, Zerstörung oder Gerechtigkeit in Prozent dazugeben und was gar nicht zum Combat Score zählt.
- **Ein Klick weiter**: Ein Klick auf eine Quelle öffnet ihren Tab. Dort siehst du, was du verbessern kannst.
- **Ehrliche Zahlen**: Der Score wird aus den Daten deines eigenen Charakters errechnet. Schätzungen sind mit ≈ markiert, Unbekanntes bleibt
  nicht zugeordnet.

Mehr dazu: [Build planen](#build-planer) und [Combat Score in den übrigen Tabs](#combat-score-und-sammlungen).

## Was Soulcrest kann

| | |
|---|---|
| **[Combat Score](#sieh-woher-dein-combat-score-kommt)** | Zeigt, was jeder Teil deines Charakters beiträgt |
| **[Karte und Navigation](#karte-und-navigation)** | Neun Karten offline, mit deiner Position, Zielen und Routen |
| **[Pets und Souls](#pets-und-souls)** | Zählt jedes Soul und führt dich zum nächsten Pet |
| **[Build-Planer](#build-planer)** | Skills, Gear, Soulbinds, Arcana und Daevanion Boards in einem Plan |
| **[Sammlungen](#combat-score-und-sammlungen)** | Pantheon, Flügel, Titel, Genus Insight und Erfolge mit ihrem Combat Score |
| **[Overlays im Spiel](#overlays-im-spiel)** | Dein Plan direkt in den Spielmenüs |
| **[Loot und Abyss](#loot--und-abyss-sessions)** | Automatische Sessions mit Items, Kina, AP und Rangpunkten |
| **[Events und Bosse](#events-und-bosse)** | Timer, Alerts und Wegführung zum nächsten Boss |

## Karte und Navigation

- **Neun Karten der Elyos, der Asmodier und des Abyss, offline**: Pet-Spawns, Soul-Monster, Kibelisken, versiegelte Dungeons,
  Garnisonen, Feldbosse, Ressourcen, Monster-Drops und Hidden Cubes, mit Suche und Filtern.
- **Spieler-Tracking**: Soulcrest findet dich auf der Minimap und folgt dir auf der eigenen Karte.
- **Overlay auf der Ingame-Karte** mit Linien zu deinen Zielen und der Entfernung in Metern.
- **Routen**: eigene Ziele setzen, Farmrouten speichern oder den Leveling-Routen beider Fraktionen folgen.
- **Erkundungsfortschritt** je Charakter für Dungeons, Garnisonen und Kibelisken.

## Pets und Souls

![Pet-Sammlung mit Stufen und Soul-Fortschritt](docs/images/de/pets.webp)

- **Soul-Tracker**: zählt jedes aufgesammelte Soul für das richtige Pet.
- **Pet-Fortschritt**: Stufen und verfügbare Souls werden automatisch erkannt, ohne Fenster-Scan.
- **Soul-Quellen**: sieh, auf welchen Karten und in welchen Dungeons die Souls eines Pets droppen.
- **Progressionsmodus**: führt immer zum nächsten Pet, das noch Souls braucht, oder zum dichtesten Farmgebiet.
- **Overlay beim Black Cloud Merchant**: dein Soul-Stand direkt unter jedem angebotenen Pet.

## Build-Planer

Plane mit **Target Gear** deinen Wunsch-Build oder wechsle zu **Live Gear** und sieh, was mit deiner ausgerüsteten Ausrüstung und
deinen eigenen Arcana-Karten schon möglich ist. Für alle neun Klassen, mit bis zu 20 Presets je Charakter.

![Skill Planner im Live-Gear-Modus mit den besten eigenen Arcana-Karten](docs/images/de/skill-planner.webp)

- **Skill Planner**: verteilt Skillpunkte, Board-Level, Arcana und Soulbinds so, dass deine Ziellevel erreicht werden.
  Mit Stigma-Skills, Skillbeschreibungen und Abklingzeiten.
- **Gear**: Ziel-Items, Verstärkung und Soulbinds wählen, Unterschied im Combat Score und Chance je Wurf sehen. Die
  **Top-100-Vorlage** übernimmt die meistgenutzten Soulbinds deiner Klasse.
- **Arcana**: findet die besten Karten und Sets für deine Ziel-Skills.
- **Daevanion Board Planner**: Du gibst an, wie viele Nodes du je Stat und Skill möchtest, Soulcrest plant die Route auf allen
  sieben Boards.

<table>
<tr>
<td width="50%"><img src="docs/images/de/gear.webp" alt="Gear-Tab mit Ziel-Items und Soulbinds"></td>
<td width="50%"><img src="docs/images/de/board.webp" alt="Daevanion Board mit geplanter Route"></td>
</tr>
<tr>
<td align="center">Ziel-Gear und Soulbinds</td>
<td align="center">Geplante Route auf einem Daevanion Board</td>
</tr>
</table>

### Skill Planner im Browser

Den Skill Planner mit Gear, Arcana und Daevanion Boards gibt es auch ohne Installation:
**[newage-bd.github.io/Soulcrest](https://newage-bd.github.io/Soulcrest/)**. Er läuft vollständig in deinem Browser; der Quellcode
liegt in [`web/skill-planner`](web/skill-planner).

## Combat Score und Sammlungen

![Pantheon-Rechner mit der besten Kombination](docs/images/de/pantheon.webp)

- **Pantheon-Rechner**: gewünschte God Stats eingeben und die beste Kombination erhalten, auf Wunsch nur aus eigenen Stücken.
- **Flügel und Titel**: vorhandene und fehlende Boni. Bei Flügeln siehst du auch die Herkunft und, falls handelbar, den Marktpreis.
- **Genus Insight**: deine aktuellen Werte und alle möglichen Stats je Slot.
- **Erfolge**: Fortschritt und Belohnungen, mit Tracker-Overlay für deine Favoriten.

## Overlays im Spiel

Soulcrest zeigt deinen Plan neben dem passenden Spielmenü. Du entscheidest, welche Overlays du sehen möchtest.

<table>
<tr>
<td width="50%"><img src="docs/images/overlay-soul-binding.webp" alt="Soul-Binding-Menü mit Ziel-Soulbinds und Chance je Wurf"></td>
<td width="50%"><img src="docs/images/overlay-genus-insight.webp" alt="Genus-Insight-Menü mit Qualität der Werte und Wunschstats"></td>
</tr>
<tr>
<td align="center"><b>Soul Binding</b>: was bleibt, was neu gerollt wird</td>
<td align="center"><b>Genus Insight</b>: wie gut jeder Wert ist</td>
</tr>
</table>

![Daevanion-Overlay mit der nächsten Node](docs/images/de/daevanion-overlay.webp)

**Daevanion**: zeigt, was jede Node bringt, und beim Verteilen im Spiel, welche Node als Nächstes dran ist.

Dazu kommen Overlays für Arcana, Karte, Pet-Fortschritt, Bosse, Events und Erfolge. Im **Overlay Editor** baust du eigene Fenster
aus Live-Modulen wie Drops, Kina, AP, Rangfortschritt und Killfeed:

![Overlay Editor mit drei eigenen Overlay-Fenstern](docs/images/de/editor.webp)

## Loot- und Abyss-Sessions

![Loot Tracker mit Items, Kina und letzten Sessions](docs/images/de/loot.webp)

- **Automatische Sessions** für Open World, Sammeln und Abyss, mit Items, gebundenem und ungebundenem Kina und Werten pro Stunde.
- **Abyss**: AP, Rangpunkte, Rangfortschritt und ein Feed deiner eigenen Kills, Tode und geschätzten Assists.
- **Seltene Drops** melden sich mit Animation und Ton.
- **Marktwerte** mit Preisen von [aion2.exchange](https://aion2.exchange/), nach einstellbaren Gebühren. Neue Beute behält den Wert
  zum Zeitpunkt des Drops; fehlende Preise bleiben unbekannt.

## Events und Bosse

![Events und Alerts mit Timern und Zeitachse](docs/images/de/alerts.webp)

- **Timer** für Spacetime Rift, Dimensional Invasion, Shugo Festival, Abyss Siege und Resets, als Liste, Zeitachse oder Overlay.
- **Eigene Alerts** mit Vorwarnzeiten und Tönen.
- **Boss Rush Mode**: Spawnzeiten der Feldbosse und Wegführung zum nächsten Boss auf der Karte.

## Installation

1. Lade die **Setup**-Datei aus dem [neuesten Release](../../releases/latest) und starte sie.
2. Folge beim ersten Start dem kurzen Tutorial (Minimap vergrößern und markieren).
3. Installiere [Npcap](https://npcap.com/) für alles, was automatisch erkannt wird. Das Setup bietet an, den offiziellen Installer
   zu laden und zu starten; Npcap ist nicht enthalten.

Dein Fortschritt liegt in `%LOCALAPPDATA%\Soulcrest` und verlässt deinen PC nicht.

### Voraussetzungen

- Windows 10 2004 oder neuer, 64 Bit
- Microsoft Edge WebView2 Runtime (in Windows 11 enthalten)
- Npcap für das Netzwerk-Tracking (Souls, Pets, Loot, Charakterdaten)
- Aion 2 im **randlosen Fenster** (kein exklusives Vollbild)

## Sicherheit: was Soulcrest macht und was nicht

Soulcrest ist **passiv**. Es liest Bildpunkte des Spielfensters (Windows Graphics Capture) und zeichnet eigene Overlay-Fenster.

| Soulcrest macht | Soulcrest macht nie |
|---|---|
| Das Bild des Spielfensters lesen | Spielspeicher lesen oder schreiben |
| Den eigenen Netzwerkverkehr des Spiels mit Npcap **nur lesen** | Spielverkehr verändern, senden oder entschlüsseln |
| Eigene Fenster über dem Spiel zeichnen | Etwas ins Spiel einschleusen oder Spieldateien ändern |
| Deine Daten lokal verarbeiten und speichern | Eingaben ans Spiel senden oder Aktionen automatisieren |

Soulcrest liest außerdem eine lokale Einstellungsdatei des Spiels, **nur lesend**: UI-Größe und Minimap-Position deiner Charaktere, beim Start und
auf den Knopf **Spieleinstellungen aktualisieren**.

Nur zwei Funktionen gehen online:

- **Marktpreise** von aion2.exchange. Übertragen werden nur Markt- und Item-IDs, keine Charakter- oder Profildaten. Der Markt wird
  über deinen Charakter erkannt. Schaltest du die automatische Erkennung ab und wählst keinen Server, werden keine Preise abgefragt.
- **Update-Suche** bei GitHub. Unter Info abschaltbar; ein Installer wird nur auf deinen Klick geladen.

Das Netzwerk-Tracking lässt sich in den Optionen abschalten. Details: [docs/SAFETY.md](docs/SAFETY.md).

Die Nutzung von Zusatzprogrammen in Onlinespielen geschieht auf eigenes Risiko.

## Aus dem Quellcode bauen

```powershell
python scripts/fetch_gamingtools_dataset.py   # Karten- und Pet-Daten vom CDN von aion2.gaming.tools (etwa 1 Anfrage/s)
python scripts/build_tester_data.py           # erzeugt imports/generated/mapdata
dotnet build Soulcrest.slnx -c Release
dotnet test Soulcrest.slnx -c Release
dotnet run --project src/Soulcrest.App
./scripts/Build-Installer.ps1                  # Installer mit Inno Setup 7
```

Benötigt werden das .NET 10 SDK (festgelegt in `global.json`), Python 3 und für den Installer Inno Setup 7. Die Kartendaten sind nicht
Teil dieses Repositorys; bitte die Abrufgrenze des Skripts beibehalten.

## Credits

- Karten-, Marker-, Pet-Porträt- und Namensdaten: [aion2.gaming.tools](https://aion2.gaming.tools/), mit Erlaubnis verwendet.
- [Leaflet](https://leafletjs.com/), [OpenCvSharp](https://github.com/shimat/opencvsharp),
  [SharpPcap](https://github.com/dotpcap/sharppcap) und weitere, siehe [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Unterstützen

Soulcrest ist und bleibt kostenlos. Wenn du die Entwicklung unterstützen möchtest:
[ko-fi.com/newage57976](https://ko-fi.com/newage57976)

## Lizenz

Der Quellcode von Soulcrest steht unter der [PolyForm Noncommercial License 1.0.0](LICENSE.md): nutzen, ändern und weitergeben ist
erlaubt, aber nicht kommerziell. Spielinhalte und die Daten von aion2.gaming.tools sind davon ausgenommen.

Inoffizielles Fanprojekt, nicht mit NCSOFT verbunden oder von NCSOFT unterstützt. Aion, Aion 2 und alle Spielinhalte sind Marken oder
Eigentum der NCSOFT Corporation.
