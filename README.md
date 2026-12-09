# EQ Parser

A damage parser for EverQuest logs, built for boxed groups. It reads **every character's log at once** and merges
them, so each fight shows everyone's spells, DoTs, damage shields and heals: one log alone only sees its own
character's spells.

## Run

Download `EQParser.exe` from the [latest release](../../releases/latest) and run it; there is nothing to install.
To run from source instead:

```powershell
dotnet run --project src/EQParser.App -c Release
```

Or build a single `dist\EQParser.exe` that runs on any 64-bit Windows PC with nothing else installed:

```powershell
.\publish.ps1
```

Turn logging on in game (`/log on` on each character). The app finds the default Daybreak `Logs` folder; use
**Browse...** for another one. Pick how much history to load and press **Start**; it then follows the logs live.

- **Fight list:** each encounter (a pull, adds included). **Follow live** keeps the newest one selected.
  Ctrl-click or Shift-click several fights to combine them into one report; Ctrl+A gives the whole session.
- **Copy parse:** puts a one-line summary of the selected fights on the clipboard, ready to paste into chat.
- **Damage:** per player (pets folded into owners, or not), then per ability for the selected player: hits,
  misses, hit %, average, min, max and crit %.
- **Timeline:** DPS over time per player, with smoothing; hover for exact values; dashed lines are kills,
  red ones are your deaths.
- **Damage taken:** per character, per mob and attack, and what was avoided (miss, dodge, parry, riposte, block).
- **Healing:** per healer, per spell and target, with overheal.
- **Casts:** what each character (and each mob) cast, sang or activated in the selected fights, with how many
  casts were interrupted, fizzled or resisted, and who woke a mesmerized mob.
- **Deaths:** each death on your side, with the hits and heals of the 12 seconds before it.
- **Mob history:** for every mob in the loaded time: kills, average, fastest and slowest kill, average damage
  to kill it (close to its hit points), group DPS, and XP per kill and per minute of fighting.
- **XP and loot:** per zone: hunting time, kills and XP per hour (percent of a level), levels, AA points,
  coin per hour, what was sold, and what was looted. Select a zone for the per-character numbers.
- **Timeline extras:** the red area is the damage the group took; the small marks along the bottom are casts.
  Both can be switched off, and both show in the hover box.
- **Class column:** worked out from the spells and disciplines each character uses, looked up in the game's
  `spells_us.txt` (beside the `Logs` folder). A `/who` line overrides the guess and adds the level.
- **Active and Specials columns:** Active is how long each character was actually doing something (pauses over
  10 seconds left out); Specials counts the tagged hits per ability: Double Bow Shot, Twincast, Flurry and so on.
- **Buffs:** bars showing when each lasting spell or discipline was up during the selected fights. Lengths come
  from `spells_us.txt`, so focus-item extensions are not included.
- **Trends:** each character's DPS in every listed fight, oldest on the left, averaged over 1 to 25 fights: the
  place to see whether a change to a character moved its numbers.
- **Names:** correct what a name is (player, pet or mob), its class or its pet owner, and give characters a group
  label. **By group** then totals each group on one row. Corrections are remembered.
- **Raid members without a log:** anyone attacking a mob your characters are fighting is treated as on your side.
- **Export:** right-click any table to copy it or save it as a CSV file.
- **Hide names:** shows each character as its class ("Ranger", or "Rogue 1" and "Rogue 2"; "Player 1" when the class
  is not known) in every tab, the meter and the copied parse, for screenshots. Pets become "Shaman's pet".
- **Pop-out meter:** a small always-on-top DPS meter for the current fight, with each character's DPS over the
  last six seconds beside the whole-fight figure.

Fights are saved (`%APPDATA%\EQParser\fights-*.bin`, 60 days) together with how far each log was read, so the
next start reads only what the game wrote since. The time box then only chooses how far back the list goes; picking
a time earlier than anything saved reads the logs again from there. **Re-read logs** forgets the saved fights.

## How it works

| File | Job |
| --- | --- |
| `Core/LineParser.cs` | One regex per line shape; replaces "You", "YOUR", "itself" with real names. |
| `Core/LogMerger.cs` | Removes the copies of one action seen in several logs (same event within 2 s, at most once per log). |
| `Core/FightTracker.cs` | One fight per NPC (ends on death or 30 s quiet); overlapping fights form an encounter. |
| `Core/EntityRegistry.cs` | Who is friendly: log owners, pets (`told you, '...Master.'`, `X`s pet`), and anyone they heal. |
| `Core/Stats.cs` | All the numbers for one encounter, or several combined: damage, healing, casts, deaths. |
| `Core/Trends.cs` | Each character's DPS per fight, for the trend chart. |
| `Core/Progress.cs` | The numbers for the whole loaded time: XP, coin and loot per zone, and the mob history. |
| `Core/SpellClasses.cs` | Which classes have each spell, from the game's spell file; used to name each character's class. |
| `Core/FightStore.cs` | Saves fights and log positions between runs. |
| `Core/LogSession.cs` | Seeks each log to the start time (binary search), loads history, then tails the files. |

## Checking the parser

```powershell
dotnet run --project src/EQParser.Cli -c Release -- selftest
dotnet run --project src/EQParser.Cli -c Release -- coverage "<Logs folder>" 24
dotnet run --project src/EQParser.Cli -c Release -- report "<Logs folder>" 2
dotnet run --project src/EQParser.Cli -c Release -- session "<Logs folder>" 24
dotnet run --project src/EQParser.Cli -c Release -- storetest "<Logs folder>" 24
```

`session` prints the zone, mob, cast and death numbers; `storetest` saves the fights, loads them again and
compares. `EQParser.exe --snapshot <folder>` saves a picture of every tab and closes.

`coverage` lists combat-looking lines the parser does not understand, most common first: add a regex
for any that matter and a `Check(...)` line to `selftest`.
