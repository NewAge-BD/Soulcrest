<div align="center">

<img src="docs/images/logo.png" width="96" alt="Soulcrest logo">

# Soulcrest

**The free companion app for Aion 2.**<br>
Your Combat Score broken down to the last source, offline map, pet and soul tracking, a complete build planner, loot sessions and overlays right in the game.

[![Latest release](https://img.shields.io/github/v/release/NewAge-BD/Soulcrest?label=release&color=2dd4bf)](../../releases/latest)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-3b82f6)](#requirements)
[![License: PolyForm Noncommercial](https://img.shields.io/badge/license-PolyForm%20Noncommercial-a78bfa)](LICENSE.md)

**[Download for Windows](../../releases/latest)** · **[Skill Planner in the browser](https://newage-bd.github.io/Soulcrest/)** · [Patch notes](docs/PATCHNOTES.en.md) · [Deutsch](README.de.md)

</div>

![Interactive map of Altgard with pet spawns, Kibelisks and a planned route](docs/images/en/map.webp)

Soulcrest runs locally on your PC, is [passive](#safety-what-soulcrest-does-and-does-not-do) and comes in English and German.
The app screenshots show example data.

## See where your Combat Score comes from

Soulcrest breaks your character's stats down to the single item, title, wing and board, and shows **how much Combat Score each of them gives**.

![Attack and Defense broken down into equipment, titles, wings and Daevanion boards, each line with its Combat Score](docs/images/en/combat-score.webp)

- **Every source on its own line**: equipment, appearance collection, titles, wings, Genus Insight, Pantheon, pets and Daevanion boards,
  each with its amount and its Combat Score.
- **From base value to result**: see what Might, Destruction or Justice add in percent, and what does not count for the Combat Score at all.
- **One click further**: click a source to open its tab and see what you could improve there.
- **Honest numbers**: the score is calculated from your own character's data. Estimates are marked with ≈, unknown parts stay unassigned.

More: [planning your build](#build-planner) and [Combat Score in all other tabs](#combat-score-and-collections).

## What it does

| | |
|---|---|
| **[Combat Score](#see-where-your-combat-score-comes-from)** | Shows what each part of your character contributes |
| **[Map and navigation](#map-and-navigation)** | Nine maps offline, with your position, targets and routes |
| **[Pets and souls](#pets-and-souls)** | Counts every soul and leads you to the next pet |
| **[Build planner](#build-planner)** | Skills, gear, soulbinds, Arcana and Daevanion boards in one plan |
| **[Collections](#combat-score-and-collections)** | Pantheon, wings, titles, Genus Insight and achievements with their Combat Score |
| **[In-game overlays](#overlays-in-the-game)** | Your plan shown directly in the game menus |
| **[Loot and Abyss](#loot-and-abyss-sessions)** | Automatic sessions with items, Kina, AP and rank points |
| **[Events and bosses](#events-and-bosses)** | Timers, alerts and guidance to the next boss |

## Map and navigation

- **Nine maps of the Elyos, the Asmodians and the Abyss, offline**: pet spawns, soul monsters, Kibelisks, Sealed Dungeons,
  Strongholds, field bosses, resources, monster drops and hidden cubes, with search and filters.
- **Player tracking**: Soulcrest finds you on the in-game minimap and follows you on its own map.
- **Overlay on the in-game map** with lines to your targets and the distance in metres.
- **Routes**: set your own targets, save farm routes or follow the leveling routes for both factions.
- **Exploration progress** per character for dungeons, Strongholds and Kibelisks.

## Pets and souls

![Pet collection with level and soul progress](docs/images/en/pets.webp)

- **Soul tracker**: counts every soul you pick up and credits it to the right pet.
- **Pet progress**: levels and available souls are detected automatically, no window scan needed.
- **Soul sources**: see on which maps and in which dungeons a pet's souls drop.
- **Progression mode**: always leads you to the nearest pet that still needs souls, or to the densest farm area.
- **Black Cloud Merchant overlay**: your soul count directly below each pet on offer.

## Build planner

Plan your **Target Gear** build, or switch to **Live Gear** and see what your equipped gear and your own Arcana cards
can already reach. Works for all nine classes, with up to 20 presets per character.

![Skill Planner in Live Gear mode with the best Arcana cards you own](docs/images/en/skill-planner.webp)

- **Skill Planner**: distributes skill points, board levels, Arcana and soulbinds so that your target levels are reached.
  Includes Stigma skills, skill descriptions and cooldowns.
- **Gear**: choose target items, enhancement and soulbinds, see the Combat Score difference and the chance per roll. The
  **Top 100 preset** fills in the most used soulbinds of your class.
- **Arcana**: finds the best cards and sets for your target skills.
- **Daevanion Board Planner**: say how many nodes you want per stat and skill, Soulcrest plans the route on all seven boards.

<table>
<tr>
<td width="50%"><img src="docs/images/en/gear.webp" alt="Gear tab with target items and soulbinds"></td>
<td width="50%"><img src="docs/images/en/board.webp" alt="Daevanion board with a planned route"></td>
</tr>
<tr>
<td align="center">Target gear and soulbinds</td>
<td align="center">Planned route on a Daevanion board</td>
</tr>
</table>

### Skill Planner in the browser

The Skill Planner with gear, Arcana and Daevanion boards also runs without installation:
**[newage-bd.github.io/Soulcrest](https://newage-bd.github.io/Soulcrest/)**. It works entirely in your browser; its source is in
[`web/skill-planner`](web/skill-planner).

## Combat Score and collections

![Pantheon calculator with the best combination of pieces](docs/images/en/pantheon.webp)

- **Pantheon calculator**: enter the God Stats you want and get the best combination, optionally only from pieces you own.
- **Wings and titles**: owned and missing bonuses. Wings also show where they come from and, if tradable, their market price.
- **Genus Insight**: your current rolls and every possible stat for each slot.
- **Achievements**: progress and rewards, with a tracker overlay for your favorites.

## Overlays in the game

Soulcrest draws your plan next to the matching game menu. You decide which overlays you want to see.

<table>
<tr>
<td width="50%"><img src="docs/images/overlay-soul-binding.webp" alt="Soul Binding menu with target soulbinds and the chance per roll"></td>
<td width="50%"><img src="docs/images/overlay-genus-insight.webp" alt="Genus Insight menu with roll quality and favorite stats"></td>
</tr>
<tr>
<td align="center"><b>Soul Binding</b>: what to keep, what to reroll</td>
<td align="center"><b>Genus Insight</b>: how good each roll is</td>
</tr>
</table>

![Daevanion overlay with the next node to buy](docs/images/en/daevanion-overlay.webp)

**Daevanion**: shows what every node gives and, with "Assign in game", which node to take next.

There are also overlays for Arcana, the map, pet progress, bosses, events and achievements. In the **Overlay Editor** you build your own
windows from live modules such as drops, Kina, AP, rank progress and kill feed:

![Overlay Editor with three custom overlay windows](docs/images/en/editor.webp)

## Loot and Abyss sessions

![Loot Tracker with total items, Kina and recent sessions](docs/images/en/loot.webp)

- **Automatic sessions** for open-world farming, gathering and the Abyss, with items, bound and unbound Kina and hourly rates.
- **Abyss**: AP, rank points, rank progress and a feed of your own kills, deaths and estimated assists.
- **Rare drops** announce themselves with an animation and sound.
- **Market estimates** with prices from [aion2.exchange](https://aion2.exchange/), after adjustable fees. Each new drop keeps the value
  it had at that moment; missing prices stay unknown.

## Events and bosses

![Events and alerts with timers and a timeline](docs/images/en/alerts.webp)

- **Timers** for the Spacetime Rift, Dimensional Invasion, Shugo Festival, Abyss Siege and resets, as a list, timeline or overlay.
- **Your own alerts** with advance warnings and sounds.
- **Boss Rush Mode**: spawn times of the field bosses and guidance to the next one on the map.

## Install

1. Download the **Setup** file from the [latest release](../../releases/latest) and run it.
2. Follow the short tutorial on first start (enlarge and mark the minimap).
3. For everything that is detected automatically, install [Npcap](https://npcap.com/). The setup offers to download and install
   the official installer; Npcap is not bundled.

Your progress is stored in `%LOCALAPPDATA%\Soulcrest` and never leaves your PC.

### Requirements

- Windows 10 2004 or later, 64-bit
- Microsoft Edge WebView2 Runtime (included in Windows 11)
- Npcap for network tracking (souls, pets, loot, character data)
- Aion 2 in **borderless window** mode (not exclusive full screen)

## Safety: what Soulcrest does and does not do

Soulcrest is **passive**. It reads pixels of the game window (Windows Graphics Capture) and draws its own overlay windows.

| Soulcrest does | Soulcrest never does |
|---|---|
| Read the image of the game window | Read or write game memory |
| Read your own game's network traffic with Npcap, **read-only** | Change, send or decrypt game traffic |
| Draw its own windows over the game | Inject anything into the game or change game files |
| Process and store your data locally | Send input to the game or automate actions |

Soulcrest also reads one local settings file of the game, **read-only**: the UI size and the minimap position of your characters. It does
so when it starts and when you click **Refresh Game Settings**.

Soulcrest goes online for two things only:

- **Market prices** from aion2.exchange. Only market and item IDs are sent, no character or profile data. The market is detected
  from your character. If you turn the automatic detection off and choose no server, no prices are requested.
- **Update check** on GitHub. You can turn it off under Info; an installer is only downloaded when you click.

Network tracking can be turned off in the options. Details: [docs/SAFETY.md](docs/SAFETY.md) (German).

Using any third-party tool with an online game is at your own risk.

## Build from source

```powershell
python scripts/fetch_gamingtools_dataset.py   # map and pet data from the aion2.gaming.tools CDN (about 1 request/s)
python scripts/build_tester_data.py           # builds imports/generated/mapdata
dotnet build Soulcrest.slnx -c Release
dotnet test Soulcrest.slnx -c Release
dotnet run --project src/Soulcrest.App
./scripts/Build-Installer.ps1                  # Inno Setup 7 installer
```

Requires the .NET 10 SDK (pinned in `global.json`), Python 3 and, for the installer, Inno Setup 7. The map data is not part of
this repository; please keep the fetch script's rate limit.

## Credits

- Map, marker, pet portrait and name data: [aion2.gaming.tools](https://aion2.gaming.tools/), used with permission.
- [Leaflet](https://leafletjs.com/), [OpenCvSharp](https://github.com/shimat/opencvsharp),
  [SharpPcap](https://github.com/dotpcap/sharppcap) and more, see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Support

Soulcrest is free and stays free. If you would like to support its development:
[ko-fi.com/newage57976](https://ko-fi.com/newage57976)

## License

The Soulcrest source code is licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE.md): you may use, change and
share it, but not commercially. Game content and the aion2.gaming.tools data are not covered by this license.

Unofficial fan project, not affiliated with or endorsed by NCSOFT. Aion, Aion 2 and all game content are trademarks or property
of NCSOFT Corporation.
