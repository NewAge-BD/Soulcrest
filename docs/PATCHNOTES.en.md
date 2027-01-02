# Soulcrest – Patch notes

Short and written for players. English edition of `PATCHNOTES.md`, from 0.1.28 on.

## 0.31.0 – 2027-01-02

- **Changed:** Soulcrest no longer deletes loot sessions just because there are more than 100. The number in the settings only controls how many
  the list shows. Soulcrest still permanently deletes sessions shorter than 5 minutes or with fewer than 20 items, Abyss sessions only by
  length. Set either limit to 0 under “Settings” in the Loot tab to switch it off. Sessions that are already deleted do not come back.
- **New:** In the Loot tab, you can choose a period and see how much unbound and bound Kina you gained in it. The session list then only shows
  these sessions. Sessions deleted by 0.30.0 have no date and only count under “Total”.
- **New:** The Pantheon tab is laid out like in the game: the circle with your God Stats on the left, the cards from your inventory on the
  right. Every item and every God Stat shows its combat score.
- **New:** Click a God Stat to see which values it raises and by how much. From there you can go straight to the value in the Stat Overview.
- **New:** If Soulcrest cannot find the settings file of the game, you can pick it yourself with “Choose file …”. Short instructions are
  included. Soulcrest now also searches more folders.
- **Improved:** Saved loot sessions load much faster at startup, especially if you have many. Only the first launch after an update takes as
  long as before.
- **Improved:** Market Kina in the overlay follows the gear drop switches in the Loot tab. If you switch off blue or green gear there, it no
  longer counts in the overlay either.
- **Improved:** Overdue bosses now show in the boss lists how long they have been due, just like in the overlay.
- **Fixed:** Pet souls bought from the Black Cloud Merchant no longer start a loot session and do not count in a running one. Your pet
  collection still counts them. This only works while the overlay for the Black Cloud Merchant is switched on.
- **Fixed:** The buttons on the minimap and other overlays stayed visible in menus, on the world map and while crafting.
- **Fixed:** The point limits of the Abyss ranks now match the current season.
- **Fixed:** For characters whose HUD you never moved, Soulcrest now knows the default position of the minimap.

## 0.30.0 – 2027-01-02

- **Changed:** Soulcrest now permanently deletes older and short loot sessions, starting with the first launch after the update. The newest 100
  sessions of at least 5 minutes are kept. Items and Kina of deleted sessions still count towards the totals. You can change the rules in the
  Loot tab under “Settings”. To keep older sessions, close Soulcrest and copy the folder `%LOCALAPPDATA%\Soulcrest` before you update.
- **Changed:** A loot session only appears after about 10 seconds. A single drop no longer opens an overlay, but it still counts. A rare drop
  with a drop alert shows the session at once.
- **New:** A fourth button on the minimap opens progression mode. You set it up in the game and start or stop it there.
- **New:** A bar for the Abyss Points limit. It is part of the default Abyss layout; you can add it to your own layouts in the Overlay Editor.
- **New:** The session list in the Loot tab also shows Abyss Points and rank points, in total and per hour.
- **Improved:** Layouts from the Overlay Editor need much less processing power. In return, the bars for daily Kina and rank only move about
  every tenth change.
- **Improved:** Saved loot sessions are much smaller. The first launch converts old sessions in the background.
- **Improved:** The market value of expensive gear is fixed when it drops and no longer changes afterwards.
- **Fixed:** Without player tracking, overlays stayed visible over the world map, the ESC menu and other game windows.
- **Fixed:** Quick changes to the filters in the Loot tab were lost.
- **Fixed:** The Loot and Alerts tabs had a second scrollbar. In the Loot tab, it cut off the settings at the bottom.

## 0.29.0 – 2027-01-01

- **New:** Three buttons on the in-game minimap: player tracking on and off, Boss Rush on and off, and your own routes. You can hide them in
  the options.
- **New:** Soulcrest takes the minimap position and UI size from the game settings, separately for each character. You only need to select the
  minimap by hand if that does not fit. After changes in the game, click “Refresh Game Settings”.
- **New:** The Loot tab has a clearer session list with a filter for the minimum length. You can exclude blue, green and common gear drops
  one by one.
- **Improved:** In the Loot tab, Market Kina now counts as unbound Kina. Bound and unbound Kina per hour are shown separately. If a value is
  missing, the session names the item and the reason.
- **Improved:** Boss Rush uses clear colors: red is still to come, yellow is due, green has spawned. Countdowns keep running after loading
  screens and restarts and are separate for each server and region.
- **Improved:** The Genus Insight overlay shows new rolls at once. Overlays for game menus read much less of the picture during normal play.
- **Fixed:** Player tracking that was switched off kept running in the open world and the Abyss while a loot session was active. Now it stays
  off. Loot still counts, only without positions.
- **Fixed:** After a restart, elapsed boss timers counted endlessly in minutes and hid the next fixed spawn time.
- **Changed:** The overlays no longer show “+ ?” for Market Kina. You find the details in the Loot tab.

## 0.28.1 – 2027-01-01

- **Fixed:** The comparison of Genus Insight presets was sometimes far off and could even recommend the worse preset. It is now based on new
  measurements in the game.
- **Fixed:** Weapons were rated much too low in the Combat Score. The difference when switching weapons is now much more accurate.
- **Improved:** The Combat Score of gear, titles, wings, Arcana cards, boards and rolls was measured again and is more accurate in all tabs.
- **Improved:** Gear comparisons now include your skin collection.
- **Changed:** Live Gear uses your actual soulbind rolls. Target Gear still shows the highest possible ones, so you can also see what better
  rolls would add.
- **Changed:** Arcana set effects and flat stats against a single genus no longer count. Measurements show that the game does not count them
  in the Combat Score either.

## 0.28.0 – 2027-01-01

- **New:** The Genus Insight tab shows all your presets with their Combat Score and the difference to the active preset. Click a preset to
  see its rolls. This changes nothing in the game.
- **New:** Each genus card shows how much Combat Score its rolls give together.
- **New:** The switch between Target Gear and Live Gear shows the Combat Score of both sides and the difference. An arrow points to the
  better set. This works in Gear, Arcana, Skill Planner and Daevanion Boards.
- **New:** In the Gear tab, each card shows the Combat Score of the whole piece with maximum soulbinds at the bottom. Target Gear also
  compares it with the piece you are wearing.
- **Improved:** In Target Gear you can now pick any item, not just better ones.
- **Improved:** In the Stat Overview you can expand and collapse gear, titles, wings and other sources one by one. The calculation is now
  written in plain words.
- **Improved:** Overpriced gear offers no longer distort Market Kina. Expensive pieces are compared with the usual price of the last
  30 days.
- **Improved:** Market Kina shows “+ ?” less often. Without a current offer, the last known price counts if it is at most 30 days old.
- **Fixed:** After switching to another bracelet, soulbinds sometimes could not be planned.
- **Changed:** Common gear no longer counts towards Market Kina. Common materials still do.

## 0.27.0 – 2026-12-31

- **New:** In the Gear tab, Target Gear lets you pick another item or a higher enhancement for each piece. Soulcrest shows the Combat Score
  difference from base stats and enhancement. Planned soulbinds move along.
- **New:** The soulbind overlay shows your chosen target item next to the current piece.
- **New:** The Arcana tab now has the switch between Target Gear and Live Gear too. Live Gear shows the best cards you own.
- **Improved:** In the Genus Insight overlay your favorites stay in place and hits get a golden check mark. Locked slots are dimmed,
  and a loading ring turns while a new roll is being read.
- **Improved:** The Genus Insight overlay detects the menu more reliably in all five UI sizes and should no longer disappear briefly.

## 0.26.1 – 2026-12-30

- **New:** The Middle Reshanta map now shows 100 Empyrean Traces and 9 updrafts.
- **New:** Ten new titles, the Outland achievements and the three artworks Executioner Dramos, Turncoat Ducal and Ravager Marakha
  are included.
- **Improved:** Loot of the five bosses in Middle Reshanta, skill and achievement texts and new items match the current game version.
- **Fixed:** Most pets were missing from the Outer Reshanta map. It now shows 12 instead of 4.
- **Fixed:** In the Abyss, the first Abyss Points and Kina gained after entering were sometimes missing from the session.
- **Fixed:** The Achievement and Genus Insight overlays jumped back to their old position if a game menu opened while you
  were moving them.
- **Fixed:** A Daevanion route activated earlier in the old calculator could no longer be turned off. The game now only
  shows the route from “Assign in game”.
- **Improved:** Internal cleanup. Parts that were no longer used are gone.

## 0.26.0 – 2026-12-30

- **New:** Live Gear. The Skill Planner can now calculate with your equipped gear and the Arcana cards you own. It shows
  which skill levels are possible and which cards you need for them. Your existing plan is now called Target Gear and is
  not affected. Log in once with Soulcrest running so that all your cards are known.
- **New:** In the Gear tab you can set individual soulbind slots to automatic. Live Gear tells you whether a reroll helps your targets.
- **New:** The Board Planner has a separate board for Live Gear. Changes to it show up directly in “Assign in game”.
- **New:** The Board Planner shows the cost and the Combat Score per point of each node. A short guide explains how to
  plan.
- **Improved:** The Wings tab shows how much Combat Score you gain or lose by switching to other wings. You can sort the
  list by rarity or Combat Score.
- **Fixed:** Seven decorations were missing in the Pantheon. If you had placed one of them, the tab showed no Combat Score.
- **Fixed:** Combat Score values disappeared in the soulbind lists in the Gear tab. Your current soulbind now shows its
  value as well.

## 0.25.2 – 2026-12-29

- **Improved:** The Stat Overview lists each source on its own line with its amount and Combat Score. Lines and
  highlights make it easier to read.
- **Improved:** The Stat Overview responds faster, and expanded values stay open when you switch tabs.

## 0.25.1 – 2026-12-29

- **Fixed:** A connection error that kept Soulcrest from detecting the character in some cases. The game connection is now
  also found when a launcher is running or several network adapters are active.
- **Improved:** The diagnostics show how the game is connected, without addresses.

## 0.25.0 – 2026-12-29

- **New:** Every tab of the Combat Score Calculator shows how much Combat Score your gear, titles, wings, pets and other
  sources give. Estimated values are marked with ≈.
- **New:** The Stat Overview shows where each value comes from. Click a source to open its tab.
- **New:** Pantheon calculator. Enter the God Stats you want and get the best combination, optionally using only pieces you
  own.
- **New:** The Gear tab compares each soulbind with your target and shows how much Combat Score other stats would give.
- **New:** Click a wing to see where it comes from and, if it can be traded, its current market price. Shop wings can be
  hidden.
- **Improved:** The Top 100 preset now uses the in-game rankings, including for the Brawler. They come from one EU server.
- **Improved:** Soulcrest needs less performance while farming. Overlays only redraw when something changes, at up to 30
  frames per second.
- **Improved:** 30 new titles and current achievements.
- **Fixed:** The Titles tab showed no owned bonuses as soon as you had a new, unknown title.
- **Fixed:** The Black Cloud Merchant overlay disappeared when several pets were sold out.
- **Fixed:** The extra slot of a new gear piece could not be planned in the Gear tab.

## 0.24.1 – 2026-12-25

- **New:** Stigma skills in the Skill Planner. All 13 Stigma skills of your class with description, values per level and
  Combat Score. Plan target levels and see the shard cost. Soulcrest reads your own levels when you log in from
  character selection. Also in the browser version, without your own levels.
- **New:** The Genus Insight overlay shows how good each roll is directly in the game's stat list, along with the values
  of the next rarity and your favorite stats. You can still use the free window.
- **New:** Rebuilt Genus Insight tab. See all nine slots with your current rolls, and for each slot a table of every
  possible stat with its values per rarity.
- **Changed:** The Loot tab is simpler. It shows your total farmed items and Kina, your loot with icons, and your recent
  sessions, which you can expand.
- **Removed:** Replay, timeline, walked route, statistics and day view in the Loot tab. Your saved sessions and the loot
  overlay stay.
- **Changed:** For active and passive skills, the cooldown is now only in the skill window behind the "?". You can no
  longer enter a cooldown for a single skill, but you can still enter your cooldown reduction.
- **Fixed:** The Genus Insight overlay did not appear on ultrawide screens or with a different in-game UI size.
- **Fixed:** Updates got stuck while closing applications. Soulcrest now closes faster, and the installer waits for it.
  This one update to 0.24.1 can still take a few minutes.

## 0.23.0 – 2026-12-25

- **New:** Top 100 preset in the Gear tab. One click sets the most used soulbinds of your class's roughly 100
  strongest characters by Combat Power for all 14 pieces. Items you wear or picked yourself stay, empty pieces
  get the most worn item. If you already have targets, Soulcrest asks first.
- **New:** The gear list shows what these characters wear first for each piece, with the share in percent.
- **New:** Both work for all nine classes, now including the Brawler in the browser version of the Skill
  Planner. There is no ranking for the Brawler yet. Its data comes from the 100 strongest of 1,800 randomly
  picked level 45 characters.

## 0.22.0 – 2026-12-24

- **New:** Skill descriptions in the Skill Planner. The "?" next to each skill shows the game text, values
  at the planned level, cooldown, MP cost, range and all specializations.
- **New:** Active skills show the estimated cooldown with your character's cooldown reduction. You can also
  enter the reduction and the cooldown of each skill yourself. Both are saved with the plan or preset.
- **New:** Edit boards by hand. Left-click adds a node with the cheapest path, right-click removes it.
  "Calculate automatically" brings back the planned route.
- **New:** Skill Planner in the browser, with gear, Arcana and boards, no installation needed:
  https://newage-bd.github.io/Soulcrest/
- **Improved:** A legend next to each board shows how many nodes you selected per stat and skill and how
  many there are. The stat cards also show the total.
- **Improved:** 40 new items of the "Celestial Dragon Lord" and "Demonic Dragon Lord" sets, and current
  values for skills, Marchutan and the Brawler boards. Items that do not exist in the game can no longer
  be selected.
- **Fixed:** The Daevanion overlay flickered and missed some nodes on ultrawide screens.

## 0.21.0 – 2026-12-24

- **New:** Daevanion Board Planner. Choose how many nodes you want for each stat and skill, and
  Soulcrest plans the route for all boards, including Marchutan. Skills from the Skill Planner come
  first.
- **New:** With "Assign in game", the Daevanion overlay shows step by step which node to take next or
  to refund. Purchases and refunds count right away.
- **New:** The Daevanion overlay now supports the Marchutan board, too.
- **New:** Overlay in the Soul Binding menu. It shows which soulbinds to keep and which to replace,
  with the chance per roll. You can turn it off in the Gear tab.
- **Improved:** The Arcana overlay also appears in the Extract menu.
- **Improved:** The Philosopher slot can be turned on or off for each item in the Gear tab. You can
  confirm worn soulbinds as targets directly, and "Clear targets" resets an item.
- **Improved:** Manastones in the Gear tab show the color of their tier.
- **Improved:** Skill Planner shows the Combat Score of each skill at its planned level. Estimated
  values are marked with ≈.
- **Improved:** Boards use the full width and can be moved and zoomed with the mouse.
- **Fixed:** A Philosopher slot target counted as reached when the same soulbind was in a normal slot.

## 0.20.0 – 2026-12-22

- **New:** Presets per character. Skill Planner, soulbinds, Arcana and accessory targets now belong to
  the character instead of the class and can be saved under your own names, up to 20 per character.
  The list shows the skills each preset plans at level 20.
- **New:** The character pages can also show your other saved characters. Overlays stay with the
  logged-in character.
- **New:** The Arcana tab shows your three Arcana sets and which one is active. One click switches
  between a set and your target build. Missing skills are listed below each card.
- **New:** Stat Overview is saved per character and stays visible when the game is not running.
- **New:** Season 2 content: 234 gear pieces including Horned Dragon Lord, names and icons for more
  than 1,100 loot items, 24 wings, 44 titles, 40 achievements and 5 Pantheon decorations.
- **Improved:** The Arcana overlay recognizes cards more reliably and also reads the tooltip in the
  enhancement menu. Green means exactly on target level, yellow above it, orange not there yet.
- **Improved:** The Arcana calculator keeps as many of your equipped skills on their card as possible.
- **Improved:** Soulcrest uses less memory, and the overlays stutter less often.
- **Improved:** Cradle of Nihility and Submerged Life Temple (stages 1 to 3) now count as available
  for pets. Maxed pets with a dungeon source appear green at the Black Cloud Merchant.
- **Fixed:** When switching characters, titles, wings, Pantheon, achievements and CP sometimes ended up
  on the previous character. The next login corrects entries that were already saved wrong.
- **Fixed:** Attack, Defense, Accuracy, Evasion and critical stats were missing in Stat Overview for
  every class except Cleric.
- **Fixed:** Market Kina left out prices, mostly for new Season 2 items.
- **Fixed:** Gear and Arcana sets no longer count as outdated after a map change.
- **Fixed:** Text in other overlays could shift as soon as Genus Insight was shown.

## 0.19.1 – 2026-12-22

- **Improved:** Animations in the live overlays run much more smoothly, at up to 60 instead of
  about 9 frames per second.
- **Improved:** Stat Overview shows 58 more values, including individual status effects, elemental
  stats and sprint speed. Values the game does not send at 0 now appear as 0 instead of unknown.
- **Fixed:** The daily bound Kina total, daily gathering limit and Abyss farm total are adapted to
  Season 2. Since the update they were missing or wrong.
- **Fixed:** The Gear tab shows all soulbinds by name and rates as percentages. In the German
  interface, some soulbinds never matched the selected target.

## 0.19.0 – 2026-12-21

- **New:** Arcana calculator in the Stat Overview. It spreads your target levels across the six
  cards. You can pick the set for each card, and god stats and set effects are shown. Targets are
  saved per class.
- **New:** Optional Arcana overlay when you open, equip and upgrade Arcana. It marks wanted and
  excluded skills and shows missing wanted skills with icon and target level.
- **New:** Skill Planner. It distributes skill points, Daevanion levels, Arcana levels and soulbinds
  so your target levels are reached exactly. It also shows the highest reachable level per skill.
- **New:** The Gear tab shows your detected equipment with its soulbinds. It marks reached, missing
  and spare bindings and calculates the odds when you rebind.
- **New:** The Daevanion board shows the minimum points needed for your planned skill targets, and
  Marchutan as a seventh board.
- **New:** Brawler is recognized as a class, also for opponents in the kill feed. It has its own
  Daevanion boards and Arcana.
- **Fixed:** 16 skill images in Arcana and on the Daevanion board showed the wrong artwork.

## 0.18.6 – 2026-12-19

- **Fixed:** After the Season 2 update, Soulcrest recognizes your own character again. Features that
  wait for your character start working again too.
- **Fixed:** Genus Insight supports the five presets per genus from Season 2 and also detects presets
  4 and 5 in the menu bar. Before, the overlay stayed hidden.
- **Fixed:** The bundled .NET runtime includes the fix for the ASP.NET Core security vulnerability
  CVE-2026-136568.

## 0.18.5 – 2026-11-24

- **New:** "Daily Gathering Limit" overlay widget under Lifeskill, with a progress bar up to 1,000. It
  shows the daily total from the server, even without a running session.
- **New:** Genus Insight shows five rarity lanes from Common to Heroic on a shared scale. The colored
  limits sit under the middle of each range.
- **Changed:** The AP widgets now count all AP gained, whatever the source and also in normal
  instances.
- **Changed:** Map 23 is now named "Chaotic Outer Reshanta" as in the game and comes with all its
  markers.
- **Changed:** In the Overlay Editor, visibility conditions, window status and activation sit
  together. Appearance and recordings have their own sections.
- **Changed:** The last fetched Exchange prices stay stored locally in case aion2.exchange is briefly
  unavailable.
- **Fixed:** Locked Overlay Editor windows no longer unlock on Alt+Tab. The lock also survives a
  restart.
- **Fixed:** The overlay preview could briefly block Soulcrest in the Abyss.
- **Fixed:** The Genus Insight overlay stays visible on new rolls.
- **Improved:** On the Daevanion board, the light trail runs more evenly and tooltip matching uses
  less processing power.

## 0.18.4 – 2026-11-18

- **Changed:** The daily monster Kina up to 1,000,000 is now tracked as bound Kina. The daily bar and
  the Kina counters in the Open World show the bound icon, and the session and history list bound
  Kina with its own hourly rate.
- **Changed:** The Open World preset in the Overlay Editor shows bound instead of unbound Kina.
  Existing windows set up only for the Open World are switched over once. Position and design are
  kept, and a backup is made first.
- **Fixed:** A running session could break off when route points arrived late. This made the overlay
  disappear again shortly after it showed up.
- **Fixed:** When Soulcrest was started in the middle of a running game connection, an invalid data
  block could stop loot from being detected. Diagnostics now warn when packets arrive but no
  messages are read.

## 0.18.3 – 2026-11-13

- **New:** Two overlay widgets for the Abyss: "Bound Kina" and "Bound Kina per hour", with their own
  icon. They count bound Kina separately from unbound Kina and feed into the Abyss session. The first
  Kina gain after entering serves as the starting value.
- **Changed:** The Abyss preset in the Overlay Editor now shows bound instead of unbound Kina.
  Existing windows set up only for the Abyss are switched over once. Position and design are kept,
  and a backup is made first.
- **Fixed:** Overlay Editor windows are no longer drawn too early at startup. This could occasionally
  cause a rendering error. Cancelled renderings no longer count as errors in diagnostics.

## 0.18.2 – 2026-11-13

- **Fixed:** Overlay Editor windows are created at the correct pixel size with Windows scaling above
  100 %. Before, this could cause a rendering error so that a window was missing.
- **Fixed:** The merchant soul counter detects the Shugo shop more reliably, even when extra outlines
  get in the way. The check stays just as strict.
- **Improved:** Diagnostics now tell why an Overlay Editor window is not visible and show the error
  code of a failed rendering.
## 0.18.1 – 2026-11-12

- **Changed:** The Daevanion board is easier to read again: large values on the round background,
  abbreviations below the frame and double bonuses in separate columns. The lighter detection and
  animation stay.
- **Fixed:** The monster search on the map highlights the active map button again.
- **Fixed:** The Daevanion board was partly labelled in English in the German interface.
- **Fixed:** Loot session diagnostics now also report save errors of the recording.
## 0.18.0 – 2026-11-12

- **New:** Genus Insight as its own static overlay: a movable sidebar next to the stat list in the pet
  genus menu shows all nine slots with value, min/max range, wish-stat stars and "MAX" at the highest
  value. Turn it on or off under Overlay Editor → Static Overlays.
- **New:** Favourite stats in the Genus Insight tab: mark a stat once globally and it applies to every
  matching slot. Individual slots can still be set differently.
- **New:** "Show in dungeon" in the pet catalogue opens the dungeon map with every confirmed location and
  highlights the selected pet. The catalogue now lists 65 pets with dungeon sources, also in the shop
  overlay.
- **New:** The Exchange market server is assigned automatically from your detected character; manual
  selection stays possible. Online market prices are now always on.
- **New:** "Dark" theme under Options: a neutral graphite design for the main window. Overlays stay
  unchanged.
- **New:** The Overlay Editor tells you when loot can only be assigned to a map after a teleport.
- **Improved:** Loot market values use the current lowest offer; the 24h average is only a fallback when
  there is no current offer. Prices are refreshed at most every ten minutes, also after a restart.
- **Improved:** Item names show their in-game colours everywhere: loot, map, overlays and gear.
- **Improved:** The Daevanion board looks like in game, with bright active stat fields and skill images.
  Detection and animation use less performance.
- **Improved:** Genus Insight and the Stats tab now recognise 87 of the 89 genus stats.
- **Fixed:** Genus values were missing from the overlay although the pet genus menu was open.
- **Fixed:** Loot sessions could stop with a save error when pausing.
## 0.17.1 – 2026-11-10

- **Fixed:** Diagnostics for the merchant soul counter show again why the overlay is hidden: no
  offers, layout not detected, outdated image, capture dropouts or rendering errors. It only reports
  "healthy" when the overlay is actually visible and has current data.

## 0.17.0 – 2026-11-09

- **Changed:** Loot sessions outside the Abyss pause after 20 seconds without new loot, and the pause
  does not count towards session time. New loot within two minutes resumes the same session, otherwise
  it ends. Teleports and map changes end it as well.
- **Changed:** Small sessions are now deleted automatically instead of hidden: every finished session
  with fewer than 20 items, including ones already saved. The threshold is adjustable, and 0 turns the
  cleanup off. Souls and currencies don't count; Abyss visits are always kept.
- **New:** Diagnostics for every feature: pick single features, groups or everything and save a ZIP to
  your desktop. Optionally record your own AION2 game traffic for up to 5 minutes. Nothing is sent
  automatically.
- **New:** Every Overlay Editor window has its own lock to unlock, move and resize it right in game.
  "Show in recordings" can be set per window.
- **New:** Boss Rush can filter to bosses with their own unique gear and to bosses with an alert set up.
- **Changed:** Clicking anywhere on a boss card in Alerts opens it. The timer bar links straight to boss
  selection, and the main tabs scroll in narrow windows.
- **Fixed:** Automatic boss sounds sometimes stayed silent even though the sound test worked.

## 0.16.0 – 2026-11-09

- **New:** Stat Overview with primary, god, main and sub stats from your own network data, plus
  sections for the Daevanion Board with overlay planning, Wings, Gear, Pets, Genus Insight,
  Pantheon, Achievements and Titles.
- **New:** Achievements with progress and reward tiers, search, faction filter, favourites and an
  achievement tracker overlay (notice duration adjustable).
- **New:** Titles, wings and Pantheon as per-character collections with ownership, bonuses and
  unlock paths; missing ownership bonuses can be filtered.
- **New:** Genus Insight with live rolls and a favourites overlay.
- **New:** **Overlay Editor** replaces the Overlay tab: build your own overlays from live modules
  (drops, Kina, AP, rank points, kill feed, rank progress and more), presets and themes, placement
  directly in game.
- **New:** Optional online market prices from aion2.exchange (can be turned off): new loot gets a
  net reference value after adjustable fees when it drops, and that value is frozen. Server
  selectable per character.
- **New:** Estimated PvP assists in the kill feed and Abyss sessions, labelled as estimated.
  Further own deaths after a revival are counted.
- **Fixed:** AP gains keep counting after spending AP; an additional AP reward form is recorded.
- **New:** Monster drops as a material filter in the map legend; new dungeon soul sources for
  twelve pets.
- **New:** Boss pre-warnings from saved schedules; the invasion countdown targets the next start
  on the half hour.
- **Changed:** The loot overlay groups equipment drops by rarity; overlays no longer blink briefly
  on data updates.

## 0.15.1 – 2026-10-28

- **Fixed:** In the public download the Loot Tracker recorded no sessions, and the Abyss Rank
  Tracker and kill feed stayed empty. Open world and Abyss are now detected.
- **Fixed:** The Daevanion overlay no longer flickers while you hover nodes. A tooltip over the board
  centre no longer hides it, it comes back right after a large tooltip, and it reacts faster.
- **New:** The Loot Tracker hides very small sessions by default (at most 3 activities, adjustable
  1–10). Daily totals stay complete. "Delete small" removes them after confirmation.
- **New:** The replay map can be zoomed (plus/minus, Shift+mouse wheel, up to 8x). Sessions without
  a rendered replay show a route thumbnail.
- **Fixed:** Fast replay playback no longer shows tile seams on the map.

## 0.15.0 – 2026-10-28

- **New:** Abyss sessions in the Loot Tracker: a confirmed entry starts the session and leaving
  ends it. AP, Kina, rank points and gathered loot are recorded; deaths, breaks and map changes
  inside the Abyss do not split the stay.
- **New:** **Abyss Rank Tracker** HUD: total rank points with a points tier, the original icons and
  the next threshold, plus net session rank points and rank points per hour. A rank-up is shown
  with a calm icon evolution and a subtle sound (reduced motion and volume adjustable).
- **New:** Kill feed below the Rank Tracker with your last ten own PvP kills and deaths, the
  opponent's class and rank as icons and a rank-based background; each type can be turned off.
- **New:** AP farm progress against the weekly rising AP cap, AP/h or AP/min selectable. Your own
  AP and rank point gains outside the Abyss also count in the normal open-world session.
- **New:** Open-world PvE and gathering run in one shared session with Overall, PvE, Lifeskill and
  Abyss views.
- **New:** Session replay: the route you walked and a shared timeline with play, reverse,
  10-second jumps and 0.25x to 8x; kills, deaths, gathering spots and loot with original icons.
  Plus session statistics, in the Abyss by opponent class and rank.
- **New:** Loot overlay: "Only show during a running session" option, a Lifeskill block, sorting by
  rarity; green and blue gear is grouped like white gear.
- **New:** Hunting grounds appear on the map with their original icon and large area names.
- **Changed:** New, short default drop sound.
- **Fixed:** Several cases where loot was lost or recording stopped, for example drops shortly
  before 07:00 UTC, damaged caches or very long Abyss stays.

## 0.14.0 – 2026-10-26

- **New:** **Loot Tracker** tab: sessions with Kina (bound/unbound), Kina/h, items, souls and the
  route you walked, per character with Combat Score and Gear Score, grouped by farm days
  (07:00–07:00 UTC). Each session can be opened and deleted individually.
- **New:** Open-world PvE is recorded automatically: your own loot starts a session, which ends after
  two minutes without loot (adjustable). After 1,000,000 daily Kina a "Limited Kina Session"
  follows. Dungeon runs get their own entries.
- **New:** Lifeskill sessions: successful and failed gathering builds a farm route between gathering
  spots, which you can show on the map and keep as a route.
- **New:** Loot overlay with daily Kina, session Kina, Kina/h and a loot list with item icons and
  quality colours; white gear is grouped as "Common Gear". Adjustable background transparency,
  optionally shown automatically when a session starts.
- **New:** Special drops (Unique, Epic, Mythic, Special) glow with an animation and announce
  themselves briefly with their own sound; configurable per rarity, including your own MP3.
- **New:** Boss Rush guidance on the in-game world map, minimap and Soulcrest map: spawned bosses in
  green with time since spawn, the next spawn in red with a countdown, more follow-up targets
  adjustable, unconfirmed markers faded. Spawned bosses disappear after one minute; a switch shows
  older ones too.
- **Changed:** "Loot & pet progress" is now called "Pet progress".

## 0.13.0 – 2026-10-24

- **New:** Progression mode: Cogni, Natura, Varian and Fera can be chosen individually for automatic
  pet targets, with their icons. Your choice is saved; with no genus selected only pet targets pause,
  sealed dungeons and strongholds continue.
- **New:** When the map filter "Map-exclusive pets only" is active, a notice appears and the checkbox
  is highlighted, so missing pets don't look like a data error.
- **Fixed:** The level-up animation in the loot overlay was missing in the new themes. It is back and
  now repeats until the notification fades.

## 0.12.0 – 2026-10-22

- **New:** Daevanion overlay: stat highlighting. Pick individual stats to the right of the board;
  matching nodes get a light trail running around them, even with the additions hidden. Your
  selection is saved, and "Clear all highlights" resets it.
- **New:** An "Overlay on/off" switch at the top right of the board hides and shows the node additions
  directly, without Alt or unlocking. Your choice is saved.
- **New:** Activated stat nodes appear brighter with a subtle tint of their node colour.
- **Fixed:** Tooltips over the board no longer make the Daevanion overlay flicker; only the covered
  nodes are left out.
- **Fixed:** Icons on the in-game world map no longer flicker when the world map's window symbol is
  not recognised.

## 0.11.1 – 2026-10-22

- **Changed:** The option "Rest in instances during visual detection" can now also be set with network
  tracking on, as long as no network location detection is available.
- **Fixed:** Damaged map caches are detected and rebuilt automatically.
- **Fixed:** Pet level and soul progress are always shown as one consistent state.
- **Fixed:** Soulcrest shuts down more reliably without the freeze detection lingering.

## 0.11.0 – 2026-10-21

- **New:** Multiple advance warnings for bosses, events, resets and custom alerts: combine 2, 5, 10 and
  15 minutes freely and add your own times. "Off" pauses the reminder and keeps your selection;
  existing settings carry over.
- **New:** The map remembers zoom and view for each map separately, also across restarts.
- **Changed:** Daevanion overlay: stat nodes now have a frame in the node's colour (green, blue, orange)
  with larger numbers; the abbreviation sits below the frame, double bonuses in two columns.
- **Changed:** The network switch is now called "Network tracking".

## 0.10.2 – 2026-10-21

- **New:** The Daevanion overlay now also supports the **Ariel** board in all eight classes, including
  its PvE and boss bonuses and double bonuses.

## 0.10.1 – 2026-10-21

- **Fixed:** The Daevanion overlay disappeared while levelable nodes were glowing blue. It now stays
  visible during the animation.

## 0.10.0 – 2026-10-21

- **New:** Daevanion overlay: when a Daevanion board is open in the game, Soulcrest shows on every node
  what it gives: skill nodes with their skill image and "+1", stat nodes with an abbreviation and the
  exact bonus (e.g. "Crit +5"). For Nezekan, Zikel, Vaizel, Triniel and Azphel in all eight classes, in
  English and German.
- **New:** The overlay aligns itself to the board automatically and is always click-through. Soulcrest
  detects your class by itself; the on/off switch, abbreviation legend and a preview of all boards are
  in the Overlays tab.

## 0.9.1 – 2026-10-20

- **New:** **Overlays** tab: all eight overlays in one place, with settings, previews, language,
  visibility in recordings and hotkeys. The feature views link straight to it.
- **New:** Place mode: all overlays appear with sample data on the game monitor (even without the game
  running) and can be moved and resized, optionally with a 16-pixel grid and snapping. Escape keeps the
  last state.
- **New:** "When to show" for all overlays together: only while AION 2 is in the foreground (default)
  or always.
- **New:** Progression mode: option "Highest mob density first". It picks the pet with the most spawns on
  the current map and leads to its densest farm area (200 m radius) instead of the nearest spawn.
- **New:** Overlay themes in the Overlays tab: Aion2 (stylised or neutral), Obsidian, Northern Lights,
  Runes and Soulcrest legacy. The merchant overlay keeps its previous style.
- **Changed:** The Aion2 theme is the new default. Anyone who explicitly chose the old look before keeps
  "Soulcrest legacy".
- **Improved:** Faded markers on the minimap no longer have background plates and cover less.

## 0.8.3 – 2026-10-20

- **Improved:** After an instance (e.g. Abyss → Altgard) Soulcrest recognises the new map faster: while
  resting in instances it looks every 2 seconds and checks several maps at once.
- **Improved:** "My Routes" is more compact: Repeat is directly accessible, long target lists show the
  first three entries and summarise the rest.
- **Fixed:** A route's Repeat setting is now saved permanently.
- **Fixed:** The merchant overlay flickered in some shop views.

## 0.8.2 – 2026-10-18

- **Removed:** The DPS preview has been removed for now.

## 0.8.1 – 2026-10-18

- **New:** **DPS** tab as an early preview: locally stored fights with selection by run, attempt and
  participant, skill and buff details and boss HP; former group members stay visible. Unknown or
  incomplete values are marked as such, not shown as 0. Measurement is not yet confirmed for all
  fights.
- **Changed:** Boss reminders disappear as soon as their countdown runs out, even without a spawn
  confirmation.

## 0.8.0 – 2026-10-18

- **New:** In-game timer bar: a slim icon bar with countdowns for events and bosses, no background,
  size 60–200 %, selectable sections, with a preview in the timer menu.
- **New:** Boss reminders appear as notices of their own, even with the timer HUD off, and stay until
  the spawn is confirmed. You set the display duration once, centrally.
- **New:** The patch notes tab is a searchable version reader.
- **New:** The merchant overlay shows the pet category above the name and the number of spawn points per
  farm map.
- **Improved:** The boss list sorts confirmed spawns first; boss times are kept permanently. Missing
  times of the Lower Reshanta bosses are filled in from the game calendar.
- **Improved:** Events in Alerts can be expanded; overlay sections are selectable. The boss search also
  finds Reshanta maps under "Abyss". New Dimensional Invasion symbol.
- **Improved:** The interactive map loads more compact data and draws its symbols more smoothly.
- **Changed:** "Loot & Pet Progress" hides itself while there is nothing to show.
- **Removed:** The boss loot pool in the Boss Rush tab.

## 0.7.6 – 2026-10-17

- **Changed:** Cube Groups now show the actual spawn groups of the Hidden Cubes instead of areas:
  59 groups on Altgard, 95 on Verteron. The lines connect the possible locations of the same group;
  spawn order, occupancy and respawn times remain unknown.

## 0.7.5 – 2026-10-16

- **New:** **Cube Groups** layer (below Hidden Cube, separate for map, minimap and world map): on
  Altgard and Verteron the Hidden Cubes of one area are joined into a coloured group, so you can fly
  them off easily. Each cube belongs to the nearest village or hunting ground; the lines connect the
  real spawn locations. The "?" in the legend explains the layer.

## 0.7.4 – 2026-10-16

- **New:** Pet level-ups are celebrated in the progress overlay: levels 1 and 2 light up for 30 seconds
  right in the focus or "Recent loot" row, MAX gets its own green success card. Pets at MAX no longer
  appear under "Recent loot".
- **Fixed:** The merchant overlay flickered, dropped out after a while or jumped by one pixel.

## 0.7.2 – 2026-10-15

- **Improved:** The overlay on the open world map follows panning and zooming noticeably more directly:
  fresher frames and a shorter HDR path (about 12 ms less delay on average, measured live).
- **Improved:** The diagnostics package breaks down the world map delay into capture, drawing and
  display.

## 0.7.1 – 2026-10-14

- **New:** The monster search in the map tab lists every monster once, across all maps (EN/DE).
  Selecting one highlights all its spawns and zooms to fit; a compact info card shows the pet's level
  and soul count and switches to its farm map on request.
- **Improved:** The pet layer's level selection is clearer: tick level 1, level 2 and MAX under
  "Show levels".
- **Improved:** Less CPU load: the interactive map draws the player and targets more efficiently, and
  the minimap and world map overlay prepares frames without backlog (measured roughly 10–20 % less load,
  shorter overlay delay).

## 0.7.0 – 2026-10-14

- **New:** At the Black Cloud Merchant every pet offer shows your soul count below it (e.g. 0/5, MAX) and
  where the pet is farmed (Abyss, Altgard, Verteron or "Special" without a farm spot on these maps).
  MAX is green, Special amber and missing pets (0/5) light gold. Turn it on or off under Options →
  Overlays; the overlay is always click-through.
- **Changed:** Pets form one shared collection, no longer split by server. Your existing progress is
  taken over (backed up first) and manual corrections stay.
- **Improved:** Souls now count even when Soulcrest is started in the middle of a game session.

## 0.6.3 – 2026-10-13

- **Fixed:** In the Rift (and on other new server connections) soul counting stopped after about
  13 seconds. New connections are now captured in addition, without resetting the running capture.
- **Improved:** The diagnostics package tells the causes of capture gaps apart more precisely.

## 0.6.2 – 2026-10-13

- **Fixed:** Pet levels and exploration were sometimes not taken over after login (more login variants,
  lost first packets of a new connection). Now confirmed live after several direct character switches.
- **Fixed:** Soul counting could stop for a while; pet level-ups and the first acquisition of a pet are
  taken over reliably, also at max level.
- **Fixed:** A faulty partial list at login now only discards itself; pets, quests and Kibelisks are
  confirmed independently of each other.
- **Fixed:** After an instance (e.g. Abyss → Altgard) the new map was sometimes not recognised.

## 0.6.1 – 2026-10-13

- **New:** Completed sealed dungeons and strongholds are taken over from the game: right when you
  complete them and at login from the full exploration state. Kibelisks are ticked off when you bind
  them and at login. Exploration now only shows "completed" or "not completed".
- **Fixed:** Soul counting sometimes stopped after a few souls when the game opened an additional
  connection. Unknown data formats no longer stop the counting.
- **Fixed:** Boss timers showed as unconfirmed shortly after they arrived; they now stay valid for the
  whole session until the connection drops.
- **Improved:** The setup explains that pets and exploration need the character selection once (log in
  again) and shows per area whether the data has arrived.

## 0.6.0 – 2026-10-12

- **New:** Pet levels, available souls and the exploration progress of the logged-in character are
  detected passively from your own game traffic, without scans. A status card shows whether detection
  is active. Existing progress is kept (a backup is made before the switch) and manual corrections take
  precedence.
- **New:** Boss timers show right at the boss symbols on the interactive map.
- **New:** The map legend has three columns: minimap, interactive map and world map can be set
  separately, also for places, NPCs and monsters.
- **New:** Sealed dungeon stops of the leveling routes carry their name instead of "Stop".
- **Improved:** Boss Rush, exploration progress and Alerts are laid out more clearly for 16:9; the
  legend is more compact.
- **Removed:** The pet scan and exploration scan by text recognition and the Windows OCR language packs
  in the installer. Dungeons and strongholds are no longer ticked off by approaching or entering them;
  their status comes from the game and can be corrected in the exploration overview.

## 0.5.0 – 2026-10-12

- **New:** **Alerts** tab with event timers for EU servers (German time): Shugo Festival, Dimensional
  Invasion, Spacetime Rift (with portal phase), Abyss Siege plus daily and weekly reset. Timeline over
  12, 24 or 48 hours, running and next events, opt-in reminders with a warning ahead.
- **New:** Your own reminders: hourly, daily, weekly, every N days, at a minute interval or once, each
  with overlay and/or sound.
- **New:** Boss reminders from the captured boss timers, shared between Alerts and Boss Rush: per boss
  a warning off, 2, 5, 10, 15 minutes or a time of your own.
- **New:** Sounds: a short standard double tone or your own MP3 files from a shared library, chosen and
  tested right on every event and boss card.
- **New:** Overlays for timers, short notifications (visible even when the minimap is hidden) and an
  event timeline (off by default); all compact, freely resizable with a drag handle, with lock, Alt
  unlock and hotkeys of their own.
- **New:** The map tab shows a compact timer list of all events and selected bosses.
- **Fixed:** The interactive map kept jumping back to the Abyss after teleporting away (stale position
  or capture).

## 0.4.7 – 2026-10-11

- **Improved:** The installer shows both OCR languages (English and German) with their status; packs
  already installed are marked as such. German is optional and helps when the game runs in German or you
  switch the game language. What matters is the game's language, not Soulcrest's interface language.

## 0.4.6 – 2026-10-11

- **New:** The loot overlay shows the soul name in small grey text under the monster name
  (`Soul: <Pet>`). The focus pet no longer appears under "Recent loot" as well; its drops of the last
  minute show as +N on the focus card.
- **New:** The pet scan runs right inside the setup; marked results are applied on "Next".
- **Improved:** The exploration scan detects the map and the open list by itself and follows them, also
  when they change. Its start now sits at the top of the Exploration tab.
- **Improved:** Cut-off place names (long dungeon names) are matched against the full English and German
  names; map labels next to them no longer get in the way. The completion tick is found at very small
  and very large UI scales too.
- **Fixed:** An overlay could sometimes still be moved after Alt was released. The lock now shows the
  real state and locks at once.

## 0.4.5 – 2026-10-11

- **New:** Exploration overview in the Exploration tab: counters per category, search (EN/DE),
  Open/Done/Locked filters and a checklist. It follows the map you are on in the game automatically (can
  be pinned), suggests the nearest open place and names the requirements of locked dungeons.
- **Improved:** The progression mode follows a map change in the game (e.g. Altgard → Abyss), even with
  "Follow player" turned off.
- **Improved:** Reworked pet scan tab: three steps, search and filters, results to check first,
  corrections right in the row, applying all marked results at once.
- **Fixed:** The pet list only shows pets with a confirmed soul ID; duplicates (e.g. Modified Karnif) are
  merged and "Gatekeeper" is no longer a pet of its own. Cut-off names such as "Aultrossts Doppelga…"
  are matched correctly.
- **Changed:** Player tracking and "Follow player" are now on by default; saved settings stay.

## 0.4.4 – 2026-10-11

- **Fixed:** Switching maps could leave the interactive map stuck with an error (stale target markers of
  the previous map).
- **Improved:** The exploration scan reads greyed-out, low-contrast exploration lists and ultrawide
  resolutions more reliably; completing still needs two unambiguous readings.
- **Improved:** New scan tile with three steps, start/stop and separate counters; the in-game scan helper
  has a clear legend (green = name read twice).

## 0.4.3 – 2026-10-11

- **New:** Sealed dungeons are ticked off when you enter them, even without the progression mode: an
  instance has to follow a position within the completion radius. Walking past no longer ticks them off.
  Strongholds still only need the radius.
- **Improved:** Target markers for sealed dungeons, Kibelisks and quests now look like the resource
  markers: a ring around the game's symbol, the line starting at its rim, icon and distance beside the
  ring. This applies in every mode (marked, progression, leveling routes).

## 0.4.2 – 2026-10-10

- **Fixed:** No extra symbol sits inside the ring of marked resources and hidden cubes when their category
  is shown on the map; the game's own symbol stays visible.

## 0.4.1 – 2026-10-10

- **Improved:** In-game target markers no longer cover the resource symbols: the ring lies around the
  symbol, and arrows start and end at its rim. Marked resources and hidden cubes show their icon beside
  the ring instead of their name; the distance stays.

## 0.4.0 – 2026-10-10

- **New:** Leveling routes for Asmodians and Elyos, episodes 2–6 with their level range. The route leads
  stop by stop across the map, remembers the progress per character and continues after a restart.
  Monster tasks branch off to the nearest matching spawn.
- **New:** In-game leveling overlay with the current stop, progress and Next/Back.
- **New:** The progression mode follows several targets at once: pets, sealed dungeons and strongholds in
  any combination, the nearest open target first. "Closest to the full level" is now an option under
  "Goal per pet".
- **New:** Overlays can be operated directly: a lock button to unlock them, moving with Alt held. All
  overlay shortcuts can be set freely under Options.
- **New:** While the ESC menu is open, Soulcrest hides its overlays.
- **New:** Routes are saved in Soulcrest's own `.soulroute` format. Existing routes are taken over
  automatically, and the leveling routes are added.
- **Improved:** The pet scan overlay marks every card the result list asks you to check, including
  uncertainly recognised and unknown locked pets.
- **Improved:** Tidier map tab: explanations sit behind a ? symbol.
- **Improved:** Boss Rush loot sorted by rarity and colour-coded.
- **Fixed:** The pet scan overlay also appears when the pet window covers the minimap.

## 0.2.8 – 2026-10-09

- **New:** Boss Rush with its own tab. Soulcrest reads the field boss spawns passively from the game
  traffic (open the in-game boss list once), leads you from boss to boss in spawn order and links the
  next spawn as a dashed line. It can also be toggled in the right map sidebar.
- **New:** Boss overlay with the upcoming spawns, portraits and countdowns; count, size and position
  adjustable.
- **New:** Alerts for selected bosses with advance warning, display duration and optional sound.
- **New:** Expandable loot pools for each boss with item icons, German/English names and search.
- **Improved:** Boss timers survive teleports and an app restart.
- **Improved:** Modern in-game overlays. Loot tiles show their rarity in colour; the loot focus follows
  the marked pet or the progression target.
- **Improved:** Ctrl+Alt+L unlocks the loot and boss overlays together for moving.
- **Improved:** While setup installs the Windows OCR package, the bar keeps moving and a note says this
  can take a few minutes.
- **Changed:** The "Pet window" tab is now called "Pet Scan".

## 0.2.7 – 2026-10-08

- **New:** All progress scans (pets, Kibelisks, dungeons, strongholds) work with the German game client.
- **New:** The pet scan shows the recognised name and value on every card. Ctrl + left-click on the value
  corrects it right away.
- **New:** The language of the names in the loot overlay can be chosen under Options; by default it follows
  the game.
- **Improved:** The pet scan reads card values much more reliably: it checks the level in the circle
  against the counter, ignores pictures taken while scrolling and marks conflicting values for checking.
- **Improved:** The pet scan starts faster.
- **Improved:** When the dungeon or stronghold list shows 100%, the exploration scan completes the whole
  category; no scrolling needed. Below 100%, only places with a completion check in the same row count.
- **Improved:** Truncated German place names and "Eingang zu …" are matched more reliably.
- **Changed:** New Soulcrest logo.

## 0.2.5 – 2026-10-07

- **New:** The setup now also leads to the pet scan and asks about exploration: if your character has
  explored everything already, one click checks it all off (with undo); otherwise it takes you to the
  exploration scan.
- **Changed:** The loot tracker overlay shows the name of the monster you hunt instead of the pet's name
  (e.g. "Soft Breeze Spirit" instead of "Lesser Wind Spirit").
- **Improved:** Small, strongly zoomed minimaps over plain ground (coast, sand) no longer keep losing the
  position; while the map moves along cleanly, Soulcrest holds the position.
- **Improved:** The scans' hints show in recordings when "Show overlays in recordings" is on.
- **Fixed:** The pet scan no longer mixes up pets that differ only in colour (e.g. Stone Spirit and Odyle
  Stone Spirit).
- **Fixed:** An unknown pet briefly showed another pet's progress during the scan.
- **Improved:** The diagnosis package contains the last picture of the pet scan.

## 0.2.4 – 2026-10-07

- **New:** Guard danger zones. The guards at the Kibelisks kill players of the other faction with one hit;
  Soulcrest shows a red, half-transparent zone around them on the minimap and the full-screen map. In the
  setup you pick your faction: Elyos see the zones on Altgard, Asmodians on Verteron. Radius (default
  40 m) and maps under Options → Overlays.
- **New:** The pet overlay can be dragged bigger or smaller at any corner while unlocked (Ctrl+Alt+L);
  everything scales along.
- **Changed:** Marked pets carry the name of the monster that drops their soul in the overlay (e.g.
  "Drana Mutant" instead of "Drana Mutant Brute").

## 0.2.3 – 2026-10-07

- **Improved:** The overlay now follows the map almost without delay (about 20 instead of 150 ms). The
  capture often dropped new game pictures and worked with old ones, especially with HDR.
- **Improved:** While the world map is dragged, the overlay stays on the map; before, the list and bars
  at the edges held it back.
- **Improved:** Switching between the world map and the small map takes about 0.2 instead of 2–3 seconds.
- **Improved:** Clearly less processor load while the world map is open.

## 0.2.2 – 2026-10-07

- **Improved:** With the world map open, the in-game overlay follows the map smoothly and no longer
  trails behind while it is moved.

## 0.2.1 – 2026-10-07

- **New:** Patch notes are now available in English too; Soulcrest shows them in the interface language,
  also in the update notice.
- **Improved:** The Windows title bar is dark like Soulcrest; on Windows 11 it takes the colour of the
  top bar.
- **Fixed:** When a running route is ended with "Remove all" or replaced by another one, its repeat
  switch is off afterwards.
- **Fixed:** An error that keeps recurring no longer opens notice after notice: at most one at a time,
  the same error at most once a minute.

## 0.2.0 – 2026-10-07

- **New:** Soulcrest 0.2 – the first public stage: free on GitHub, with updates right from the app.
- **New:** Progression mode follows the unlock order of the sealed dungeons. On Verteron, Distorted
  Cave → Fissure Cave → Rift Cave open one after the other, on Altgard Lost Ruin → Twisted Pit → Rift
  Fissure; the Ruins of the Ancient City of Ru only after every other sealed dungeon of the map. Locked
  dungeons are skipped, and the map popup says what is still missing.
- **Changed:** Right-clicking Kibelisks, sealed dungeons and strongholds marks them as a target again.
  Binding or checking them off is now in the left-click popup.
- **Fixed:** The "Regions" switch is gone; it did not show anything. Region names are switched by the
  "Regions" layer.

## 0.1.31 – 2026-10-07

- **New:** HDR capture. If your monitor runs in HDR, Soulcrest captures the game in full HDR depth and
  converts it for recognition. Before, the picture arrived heavily overexposed on HDR monitors.
- **New:** Routes have one colour. Click the colour dot in front of a route to pick it; its stops and
  lines on the map and in the game take it on. New routes get the next free colour.
- **Improved:** Updates download only about 100 MB instead of 400 MB as long as the map data stays the
  same. The update runs quietly and restarts Soulcrest afterwards.
- **Improved:** Marked targets and route stops show their icon even when their layer is hidden.
- **Changed:** Tidier map page: tracking as well as targets and routes each share one tile, explanations
  sit behind "Help". The pet filters (levels, map-exclusive only) are now under "Pets" in the layers.

## 0.1.30 – 2026-10-07

- **New:** Soulcrest is public on GitHub: <https://github.com/NewAge-BD/Soulcrest>. Every version is
  available there as a Windows installer under "Releases".
- **New:** Update search. After the start Soulcrest looks for a new version and shows its patch notes;
  "Update now" downloads the installer, checks it and starts it. Under Info you find "Check for updates"
  and the switch for the search at start.
- **New:** Under Info you can support Soulcrest on Ko-fi, entirely voluntarily.
- **Changed:** Licence PolyForm Noncommercial 1.0.0 (no commercial use).
- **Removed:** The old loot tracking by text recognition; souls are counted by the network tracker only.

## 0.1.29 – 2026-10-07

- **New:** The "Patch notes" tab shows what changed in each version. The installed version is marked.

## 0.1.28 – 2026-10-07

- **Improved:** Player tracking needs about half the CPU. On the move the load dropped from 1.4 to 0.7
  processor cores in the test, standing still to less than half a core.
- **Fixed:** A file locked for a moment (virus scanner, backup) no longer crashes Soulcrest or stops the
  tracking. Soulcrest retries the save and keeps counting the souls.
- **Fixed:** The loot tracker no longer misses souls while a network connection is being opened.
- **New:** Unexpected errors go to `logs\errors.log` (also in the diagnosis package). For errors in the
  window a notice appears and Soulcrest keeps running.
