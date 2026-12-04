# TeamShuffle

*Read this in [Turkish / Türkçe](README.tr.md).*

Team balancer that shares players out between T and CT according to their strength. Strength is not read from the scoreboard. Every kill is valued by how much it changed the round win chance, the same idea the HLTV, Leetify and FACEIT ratings use, and the result is turned into a rating with a confidence range. Team changes do not fire a death event, so nobody loses rank points.

## Features

- Balances the teams by player count and by **round impact**: the win chance each kill, plant and defuse adds
- Kills are weighted by economy (weapon and utility value of both players), health difference, damage share, flash assists, trades, multi-kills and clutches
- Ratings carry a confidence range: new and returning players move fast, regulars move slowly, long breaks widen the range again
- The win chance model learns from the server's own rounds and keeps a separate side bias per map
- Statistics are collected live and written to disk, the scoreboard is never used; a player with no records counts as the server average
- Teams are changed with `SwitchTeam` so the player is not killed; the move is applied right before the new round starts
- Automatic shuffle: win streak (`streak`), every X rounds (`interval`) or team power gap (`points`); pistol rounds never trigger it
- When the player difference between the teams reaches `shuffle_limitteams`, the counts are evened out at every round start
- Team changing and going to spectator can be blocked, with an immunity flag for spectator
- Valve's own team balance can be switched off
- Turkish / English language support (`lang/`)

## Requirements

- [CounterStrikeSharp](https://github.com/roflmuffin/CounterStrikeSharp)

## Installation

1. Copy the compiled `TeamShuffle` folder to the server:
   ```
   csgo/addons/counterstrikesharp/plugins/TeamShuffle/
   ```
2. Restart the server or run `css_plugins load TeamShuffle`.

## Commands

| Command | Description | Permission |
| --- | --- | --- |
| `css_shuffle` | Shuffles the teams; the split is calculated at the end of the round and applied at the start of the next one | `@css/generic` **or** `@css/ban` |
| `css_debugshuffle` | Writes the team powers and the player breakdown to the console | `@css/root` |

`css_karistir` is registered as well by default.

## Configuration

```
csgo/addons/counterstrikesharp/configs/plugins/TeamShuffle/TeamShuffle.json
```

| Setting | Type | Default | Description |
| --- | --- | --- | --- |
| `shuffle_mode` | string | `"points"` | `off`, `streak`, `interval` or `points` |
| `shuffle_streak_round` | int | `3` | `streak`: shuffles after this many rounds won in a row by one side |
| `shuffle_interval_round` | int | `5` | `interval`: shuffles this many rounds after the previous shuffle |
| `shuffle_points_ratio` | float | `0.3` | `points`: shuffles when the stronger team leads the weaker one by this share (`0.3` = 30%) |
| `shuffle_points_min_round` | int | `3` | `points`: minimum rounds that must pass since the previous shuffle |
| `shuffle_cmd` | string | `"css_shuffle,css_karistir"` | Shuffle commands, separated by commas |
| `shuffle_cmd_flag` | string | `"@css/generic,@css/ban"` | Flags for the shuffle command |
| `shuffle_debug_cmd` | string | `"css_debugshuffle"` | Breakdown commands, separated by commas |
| `shuffle_debug_flag` | string | `"@css/root"` | Flags for the breakdown command |
| `disable_valve_balance` | bool | `true` | Sets `mp_autoteambalance 0` and `mp_limitteams 0` |
| `disable_changeteam` | bool | `true` | Players cannot change their own team, a joining player is placed in the proper team |
| `disable_select_spec` | bool | `true` | Players cannot go to spectator |
| `shuffle_spec_immune_flag` | string | `"@css/ban"` | Players with these flags can still go to spectator; left empty, everyone can |
| `shuffle_min_players` | int | `4` | Below this the plugin does not interfere at all (at least 2) |
| `shuffle_priority` | int | `1` | Side that gets the extra player when the player count is odd: `0` off, `1` the team behind on score, `2` T, `3` CT. Used by the shuffle, by the automatic evening out and when a joining player is placed |
| `shuffle_limitteams` | int | `2` | The counts are evened out when the difference reaches this number (at least 2) |
| `rating_prior_rounds` | int | `30` | How many rounds a new player needs before their own play outweighs the server average |
| `rating_memory_rounds` | int | `500` | Roughly how many recent rounds the rating remembers; older rounds fade out |
| `rating_inactive_days` | int | `30` | After this many days away the rating becomes as uncertain as a new player's again |
| `rating_economy_weight` | float | `0.35` | How much the equipment value gap changes a kill (rifle on pistol counts less, pistol on rifle more), `0` = off |
| `rating_health_weight` | float | `0.3` | How much the health gap changes a kill (22 HP killing 100 HP counts more), `0` = off |
| `rating_style_weight` | float | `1` | Multiplier for the headshot, wallbang, noscope, through-smoke, blind and in-air bonuses, `0` = off |
| `rating_damage_share` | float | `0.35` | Part of a kill's value shared between everyone who damaged the victim |
| `rating_flash_share` | float | `0.15` | Part of a kill's value given to the flash assister |
| `rating_trade_window` | float | `4` | Seconds within which a death counts as traded |
| `rating_trade_refund` | float | `0.5` | Part of the death penalty given back when the death is traded |
| `rating_multikill_bonus` | float | `0.03` | Extra value per kill after the first in one life |
| `rating_clutch_bonus` | float | `0.04` | Extra value per extra enemy in a won clutch (1v3 = 2 ×) |
| `rating_round_end_share` | float | `0.5` | Part of the remaining win chance shared between the players alive when the round ends |
| `rating_learn` | bool | `true` | Lets the win chance model learn from the server's rounds |
| `shuffle_tolerance_ratio` | float | `0.15` | Power gap up to this share still counts as balanced (`0.15` = 15%) |
| `shuffle_announce` | bool | `true` | Announces the shuffle to everyone in chat |

Messages can be edited through `lang/tr.json` / `lang/en.json`.

## Scoring

Each moment of a round has a T win chance based on alive players, bomb plant and the equipment of both sides. When a kill changes that chance, the change is the kill's value:

```
kill value  = win chance change
killer      = value × (1 - damage share - flash share) × economy × health × style
damage      = value × damage share, split by damage dealt to the victim
flash       = value × flash share to the flash assister
victim      = -value × economy (half of it comes back if traded)
```

A 5v5 opening kill is worth about 0.23, the last kill of a 5v1 almost nothing, a 1v2 kill about 0.32. Bomb plants, defuses and the players alive at round end get their share of the rest.

The round total feeds a rating with a confidence range (Kalman filter, the idea behind Glicko and TrueSkill). Players are shown on a scale where `1.00` is the server average. Players without records count as `1.00`.

Players are sorted from strongest to weakest and handed out one by one to whichever team has the lower score at that moment, while the counts are kept equal. Players are then swapped between the two teams to shrink the gap further. If the gap over the weaker team stays below `shuffle_tolerance_ratio`, nobody is moved. When the player count is odd, the extra player goes to the side `shuffle_priority` picks.

## Usage Example

```
!shuffle
```

> `Teams will be shuffled at the end of the round.`
> At the end of the round: `Teams shuffled (manual), 4 players will switch at the start of the next round.`

## Notes

- Statistics are stored permanently in `players/<steamid>.json`, so a player comes back with their history every time. The win chance model is kept in `model.json`.
- Updating from an older version: the config is rewritten in the new layout (the old file is kept as `TeamShuffle.v1.json`) and every player's rating is started from their old kill and death record the first time they join.
- The plugin does nothing during warmup or while the player count is below `shuffle_min_players`; players pick their team freely.
- The blocks only apply to the player's own `jointeam` command; team changes made by admins and other plugins are not blocked.
- Bots are left out of both the shuffle and the scoring.
