# EQ Parser

A damage parser for EverQuest logs, built for boxed groups. It reads **every character's log at once** and merges
them, so each fight shows everyone's spells, DoTs, damage shields and heals: one log alone only sees its own
character's spells.

## Run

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
- **Pop-out meter:** a small always-on-top DPS meter for the current fight.

## How it works

| File | Job |
| --- | --- |
| `Core/LineParser.cs` | One regex per line shape; replaces "You", "YOUR", "itself" with real names. |
| `Core/LogMerger.cs` | Removes the copies of one action seen in several logs (same event within 2 s, at most once per log). |
| `Core/FightTracker.cs` | One fight per NPC (ends on death or 30 s quiet); overlapping fights form an encounter. |
| `Core/EntityRegistry.cs` | Who is friendly: log owners, pets (`told you, '...Master.'`, `X`s pet`), and anyone they heal. |
| `Core/Stats.cs` | All the numbers for one encounter. |
| `Core/LogSession.cs` | Seeks each log to the start time (binary search), loads history, then tails the files. |

## Checking the parser

```powershell
dotnet run --project src/EQParser.Cli -c Release -- selftest
dotnet run --project src/EQParser.Cli -c Release -- coverage "<Logs folder>" 24
dotnet run --project src/EQParser.Cli -c Release -- report "<Logs folder>" 2
```

`coverage` lists combat-looking lines the parser does not understand, most common first: add a regex
for any that matter and a `Check(...)` line to `selftest`.
