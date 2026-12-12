# Bouncy Battles

A tower defense game where you also attack. Every player builds a base on a hex grid, and armies sail between bases across a world map. The last castle standing wins. Built with .NET 10 and Avalonia 11 for Windows, macOS and Linux.

## Running

```sh
dotnet run --project src/BouncyBattles.Desktop
```

Publish a self-contained build with `dotnet publish src/BouncyBattles.Desktop -c Release -r <rid> --self-contained`, using `win-x64`, `osx-arm64`, `osx-x64` or `linux-x64` as the RID.

Command-line options for development:

| Option | Effect |
| --- | --- |
| `--demo` | Starts a match where an AI plays your seat. |
| `--seed N` | Fixes the match seed. |
| `--screenshot DIR` | Saves screenshots to DIR and exits. Without `--demo` it captures the menu. With `--demo` it fast-forwards a match and captures the base, world map, a battle and the game-over screen. |

On Windows the app renders with OpenGL (WGL) first. Set `BB_RENDER` to `software`, `wgl`, `vulkan` or `angleegl` to choose another backend. Avalonia's default, ANGLE on Direct3D, ran at 4 fps on a development machine with both an NVIDIA card and an AMD integrated GPU enabled.

## How to play

- The world map shows each rival's island. The label on each route is the travel time for the army you are drafting.
- Armies cross the sea by ship. Travel time is the crossing time of the sender's ships plus half the march time, which depends on distance and the slowest unit. Everyone starts with rowboats (45s crossing). In the Ships panel you can buy sailships (35s) for 200 gold, then steamships (25s) for 400. Faster ships give your targets less time to react, and everyone gets a toast when a rival upgrades.
- Your island shows a label at each landing point with who is coming, how soon, and how many of each unit.
- Pick which of the target's six sides your army enters from in the Army panel. The side facing you is fastest; each side further around adds a sixth to the travel time, so the far side takes 50% longer. Defenders see a warning at the side each incoming army will enter.
- Your base is a radius-6 hex grid with your castle in the middle. Gold mines add income, and each one costs 25 more than the last. Towers defend, up to 14 of them. Walls are cheap and make ground units chew through or walk around.
- Select a tower and press Upgrade (or `U`) to raise it to level 2 for its price again, then to level 3 for 1.5 times its price. Upgrades don't use a tower slot, and each level makes the tower better at what it already does.
- Buildings other than the castle heal 3% of their max HP per second once they have gone 8 seconds without being hit.
- Draft units in the side panel, pick a target island, and press Send. Units enter the target base from the side you picked.
- Destroying a building pays you half of what its owner spent on it, upgrades included. Killing a unit pays the defender 15% of its cost. Destroying a castle knocks that player out.
- The first 45 seconds are peace time. After 10 minutes the Gold Rush starts: income goes up by 50% now and every 3 minutes after.

Keys: `1`-`6` pick a building, `S` toggles sell mode (click a building to sell it), `Esc` cancels placing, selling or a selection, and otherwise opens Options (music and effects volume, mute, quit), `U` upgrades the selected tower, `Tab` switches maps, `F3` shows fps. Shift-click `+` or `-` to change a unit count by 5.

## Counters

Every unit and every building has at least two counters. The table lives in `Catalog.Counters`, and both the tooltips and the AI read from it.

| Unit | Beaten by | Beats |
| --- | --- | --- |
| Bopper: cheap swarm | Boom Mortar, Pea Shooter | Zapper, Gold Mine |
| Zoomer: fast, raids mines | Goo Tower, Pea Shooter | Boom Mortar, Zapper, Gold Mine |
| Brute: armored, hits towers | Zapper, Goo Tower | Pea Shooter |
| Floaty: flies to the castle | Pea Shooter, Zapper | Boom Mortar, Goo Tower, Bouncy Wall |
| Kaboomer: blows up walls and towers | Boom Mortar, Zapper | Pea Shooter, Goo Tower, Bouncy Wall |

## Project layout

| Project | Contents |
| --- | --- |
| `src/BouncyBattles.Core` | The simulation, with no UI dependencies: hex math, catalog, match, AI. |
| `src/BouncyBattles.Desktop` | The Avalonia app. All art is vector shapes drawn in code. |
| `tests/BouncyBattles.Core.Tests` | Hex math, pathfinding and rule tests, plus full AI-only matches that must end with a winner. |
| `tests/BouncyBattles.Desktop.Tests` | Headless UI tests: build, select, send an army, and render a whole match. |
| `tools/BouncyBattles.SimRunner` | Runs AI-only matches in the console for balance tuning, for example `dotnet run --project tools/BouncyBattles.SimRunner -- 1-20 hard 4`. |

## Toward PvP

The core is set up for lockstep multiplayer, though no networking exists yet.

- The match steps at a fixed 20 Hz and only uses its own seeded `Rng`. The same seed and command log replay the same game, and a test checks this.
- Players change the game only through `GameCommand`s (place, sell, send army). The match applies them at the start of the next tick and logs them with that tick.
- AI opponents implement `IPlayerController` and issue the same commands a human does. A remote peer would be another controller.
- The UI reads state and events and sends commands through `GameSession.Issue`, with the seat fixed at `LocalPlayerId = 0`.

Floating-point math can differ across CPUs and runtimes, so cross-platform lockstep will need fixed-point math or periodic state checksums with resync.

## Audio

Game code asks `AudioDirector` for sounds and music. It picks what to play for each game event and stops a busy fight from stacking dozens of copies of one sound. Only fights in the base on screen are heard. The menu has its own music loop. In a match, calm music plays while you build, and battle music plays while your base is under attack or an army is about to land.

`IAudioBackend` does the playing. The desktop backend uses OpenAL Soft (through Silk.NET) and decodes OGG with NVorbis on its own thread. A browser build would add a Web Audio backend. Without an audio device the game runs silently. Volume settings are saved to `BouncyBattles/audio.json` in the user's app data folder.

## Credits

Fredoka is from [Google Fonts](https://github.com/google/fonts/tree/main/ofl/fredoka) under the SIL Open Font License. See `src/BouncyBattles.Desktop/Assets/Fonts/OFL.txt`.

Music and sound effects are by Juhani Junkala, released under CC0 on OpenGameArt. See `src/BouncyBattles.Desktop/Assets/Audio/CREDITS.txt`.
