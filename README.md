# NOStrategicOverlay

A BepInEx 5 mod for Nuclear Option. It draws the strategic state of each site on the full-screen map and, on the
host, runs an AI commander for each side that plans a campaign from the mission's objectives, puts up tasks for
players, pays for them, directs idle ground vehicles, warships and AI aircraft, releases and buys
reinforcements and chooses what long-range missiles fire on.

The commander, its personalities and its tasks are described in [docs/wiki.md](docs/wiki.md).

**Version 0.1.0.**

## What it shows

A tag under:

- every airbase, including carriers (bases disabled in the mission are left out). The tag carries the
  name, which the game does not write on the map,
- every factory site (factories that belong to no airbase or to a disabled one and stand outside the
  radius of every base of their side, grouped when close
  together), with its own hexagon marker and grid reference,
- every group of friendly ground units and ships waiting for ammo away from any base or site
  ("Field", amber diamond).

The game draws airbase icons only for your faction, so the mod draws enemy (red) and neutral (grey)
ones itself. A ring around an icon shows a capture: the owner's share in the owner's colour, the rest
in the other side's; on a neutral base a white arc shows the progress. A thin bar under a damaged
friendly site shows standing (side colour), repairable (amber) and lost (grey) buildings or factories.
It is left out where it would cover another icon, marker or objective text.

An enemy or neutral base where nothing is happening shows only its icon and name. A site with nothing
to tell has no card at any zoom, and no placeholder text is written for what is not known.
The labels carry no explanatory sentences: chips, numbers and icons only.

### Zoom levels

There is no hover behaviour; detail grows with zoom only.

| Level | From | Tags |
|-------|------|------|
| Far | zoomed out | Name, request pips, warhead and factory counts |
| Regional | `RegionalZoom` | Words, percentages, damage, next delivery, "on the way" |
| Near | `NearZoom` | A card: requests explained, gauges, every production line by delivery time |

A tag or card that would cover another site's icon, a mission objective marker or a more important
tag folds: to its pips when zoomed out (hidden if it has none), to the name and pips at Regional, to
the one-line tag at Near. From Regional on, airbase names stay visible.

All sizes are scaled so that body text is at least about 13 screen pixels, then by `LabelScale`.

### Chips

| Chip | Colour | Meaning |
|------|--------|---------|
| `DEFEND 64%` | red, blinking | A friendly base is losing control; the share you still hold. |
| `REARM 3` | amber | Friendly ground units or ships there are waiting for ammo (aircraft are not counted). |
| `REPAIR` | amber | A friendly base or factory site has destroyed buildings that can be rebuilt. |
| `CAPTURE 59%` | blue | A capture of an enemy or neutral base is under way. |
| objective name | gold | A mission objective at the site. |

## Mission objectives

A mission objective at an airbase (or at a factory site) adds a gold chip to its tag. A percentage
follows only when the objective has never had more than one position, because it counts the whole
objective. A player who joins late sees only the positions still open, so there it can appear once a
single one is left. These are the positions the game's OBJ tab lists for your faction, so hidden
objectives stay hidden. An objective elsewhere has only the game's own marker. On an idle enemy or
neutral base the chip appears only in the zoomed-in card, as the game marks the objective already.
A `Capture ...` objective chip replaces the `CAPTURE` chip.

## OBJ tab

With `ObjectiveTab = true` the OBJ tab of the map screen gains:

- the airbase name after the grid position of an objective row, such as `Ic75 Karst Airbase`
  (foreign carriers are not named),
- a **Command** section with the commander's stance and tasks (see AI commander),
- a **Logistics** section below the objectives with the friendly `DEFEND`, `REPAIR` and `REARM xN`
  requests, the site and its distance (`-` without an aircraft). Sorted in that order, then by distance,
  or by name. Click a row to centre the map on the site, click the header to collapse the section.
  At most 10 rows, then `+N more`. It is hidden when there is nothing to do, and works with the
  labels switched off.

## AI commander

It runs on the host. A commander for each side reads the mission, what its side has spotted and its own
units, and makes a plan about every `TickSeconds`. The plan becomes a task board for the side's players, and
both sides' idle vehicles, warships and AI aircraft carry it out. Supply, reinforcements, missiles and ships are
described in [docs/wiki.md](docs/wiki.md).

- **Personality:** each side's commander has one, drawn at random unless chosen in the mission setup
  (`Customize`, the faction tab, the dropdown under the faction one).
- **Tasks:** the OBJ tab's **Command** section lists up to 8 with type, target, phase, claim count and distance.
  Click a row to mark the target, its `[ ]` box to claim it or give it up; click the header to collapse it. A
  claim lasts 10 minutes and ends when you are shot down or leave. Finished tasks pay XP and money.
- **CMD:** the `CMD` button under `MIS` at the side of the map shows your commander's personality, stance,
  intent, what it is doing now and what it has in mind next.
- **Multiplayer:** players with the mod read the host's board; a host or client without it is left as it
  was (the host's `/nso` command is listed in `/help`).
- **DEAD:** destroy the air defences that cover a target before attacking it. Vehicles with a gun but a
  low anti-air rating (tanks, IFVs) are not air defences. Air defences side by side are one target, which
  is finished before another is started; after half an hour of one after another, plus the drive, the
  attack goes in under them.
- **Scouting:** a site counts as looked at when a unit of yours has been within 4 km, or two enemy
  buildings there were spotted at once by anything, a recon missile included.
- **Map:** a teal chip on the target's tag, and a tag of its own for an assembly point or a target away
  from any site. Rearm and repair have no extra chip.
- **Which side:** your own. With `RevealAllWhenHost = true` both, the other one prefixed with its name.
- **Tacview:** when you host, the game's recording also shows what each commander meant to do.
- **Log:** `[advisor]` lines with each side's plan, every candidate and its score parts, written when
  the plan changes. The log always holds **both** sides' plans. F11 writes the current plan of the
  shown sides.

It does not command vehicles that hold position, have mission waypoints to come, are still under a
player's or the mission's order (many types stay put where they were sent), are held by the order
experiment, or rearm, repair or collect wrecks by themselves. Each new mission, and a change of the host's
side, starts it from nothing.

## Ground orders

With `[Commander] GiveOrders = true` the host's commanders order idle ground vehicles of both sides.

- **Attack:** gather at the assembly point, then go when the plan says strike. **Defend:** go to the base.
  Vehicles that wait are spread out, on dry ground and off the runways; at a base they stay inside its
  capture radius, even if that leaves no room to keep well off a runway.
  **Recon:** one vehicle drives to the target. Garrisons go to their base. A vehicle the commander has moved
  and no longer needs drives to the nearest own base and waits; one it never moved is left to the game.
- **Artillery** is only told to fire on the main attack's target; without one it chooses for itself.
- **Never ordered:** strategic missile launchers (with `Launchers` on), vehicles a player deployed or slung, vehicles that hold position, have mission waypoints, are in a formation, are under a
  player's or the mission's order, rearm, repair or collect wrecks, or had their own objective-seeking off.
- **A player's order wins.** The vehicle is given back at once and left alone until it has arrived and stands.
- A vehicle that makes no progress for 3 minutes, or whose order something else keeps replacing, is left
  alone for 10 minutes. Orders are ignored on bridges and tried again.
- Every vehicle gets its own behaviour back when orders are turned off, the mission or your side changes, or
  the plan fails. Log lines start with `[orders]`.

## Keys

| Key | Action |
|-----|--------|
| F10 | Cycle the overlay: full (detail follows zoom), compact (always the zoomed-out level), off (also removes the icons the mod draws) |
| F11 | Write the labels, the map measurements, per-base building and hangar counts (own side only, unless enemy details are revealed) and, once per game start, the cargo catalogue to `BepInEx/LogOutput.log` |

## Config

`BepInEx/config/com.noms.strategicoverlay.cfg`, created on the first start.

| Setting | Default | Meaning |
|---------|---------|---------|
| `ToggleKey` | `F10` | Cycle the overlay |
| `DumpKey` | `F11` | Dump to the log |
| `RefreshSeconds` | `2` | Seconds between data refreshes while the map is open (at least 0.5) |
| `ClusterDistance` | `1500` | Factories and waiting units closer than this (metres) share a tag |
| `RevealAllWhenHost` | `false` | Show enemy details; has an effect only when you are the host |
| `ObjectiveTab` | `true` | Airbase names, the Command and Logistics sections in the OBJ tab, and the `CMD` button |
| `MinMapZoom` | `0.5` | How far the full map zooms out, 0.2 to 1 (the game's own limit is 1) |
| `Enabled` (section `Advisor`) | `true` | As host: the commander, its task board and its log lines |
| `TickSeconds` (section `Advisor`) | `45` | Seconds between plans, 10 to 600 |
| `GiveOrders` (section `Commander`) | `true` | As host: order idle ground vehicles of both sides |
| `DirectAircraft` (section `Commander`) | `true` | As host: choose which AI aircraft the game puts up for both sides, within its limits, and send them on their missions |
| `Supply` (section `Commander`) | `true` | As host: attack enemy supplies, defend your own and fly supply and repair runs (the runs need `DirectAircraft`) |
| `Reinforcements` (section `Commander`) | `true` | As host: choose which spare vehicles leave the depots, when and where |
| `BuyConvoys` (section `Commander`) | `true` | As host: buy convoys with the side's funds; needs `Reinforcements` |
| `Launchers` (section `Commander`) | `true` | As host: choose what ballistic launchers and warships' missiles fire on |
| `Ships` (section `Commander`) | `true` | As host: place idle warships |
| `Tacview` (section `Commander`) | `true` | As host: write the commanders' intent into the game's Tacview recording |
| `BoscaliPersonality`, `PrimevaPersonality` (section `Commander`) | `Random` | That side's commander; also set in the mission setup, applied at mission start |
| `Enabled` (section `Tasks`) | `true` | As host: put up tasks and pay for finished ones |
| `RewardMultiplier` (section `Tasks`) | `1` | Scales every task's reward, 0 to 10 |
| `<Type>Reward` (section `Tasks`) | varies | Size of one task type's reward, 0 to 20 |
| `HideGameBasePopup` | `true` | Hides the game's hover popup over bases while the labels are on. It is the only place that lists hangars by type: press F10 until the labels are off to see it |
| `RegionalZoom` | `10` | Zoom from which tags carry words and numbers, in map units per kilometre |
| `NearZoom` | `40` | Zoom from which cards open, in the same unit |
| `LabelScale` | `1` | Size of tags and cards, 0.5 to 3 |

The log says `Map view: ... unitsPerKm=... pixelsPerUnit=... uiFactor=... level=...` each time the map
is opened; F11 writes the same for the current zoom. Use `unitsPerKm` divided by `uiFactor` to choose
the two zoom settings. At the game's default zoom level 1 the map has about 11 units per kilometre.

`MinMapZoom` patches the game's map controls. If a game update moves that code, the map keeps the
game's limit and a warning is logged.

## Fog of war

- Friendly sites show everything.
- Enemy and neutral airbases show icon and name, and a capture in progress. The zoomed-in card adds
  how many of their factories your side is tracking.
- Enemy and neutral factory sites show only factories your side is tracking, as a count.
- Both counts cover factories your side is currently tracking and that still stand; destroyed ones
  drop out.
- An enemy carrier is shown where your side last saw it, and not at all if it never did.
- With `RevealAllWhenHost = true` on the host, enemy details are shown too.

## Order experiment

A debug tool, off by default (`[Experiment] Enabled`), host only: F8 orders selected units or restricts what launchers
and ship missiles fire on, F9 releases and buys vehicles.

## Build and deploy

Needs the .NET 8 SDK, the game, and BepInEx 5 installed in the game folder. Close the game, then:

```powershell
.\deploy.ps1
# game installed elsewhere:
.\deploy.ps1 -GameDir 'D:\Games\Nuclear Option'
```

Tests and build without deploying:

```powershell
Remove-Item env:MSBuildSDKsPath -ErrorAction SilentlyContinue
dotnet test tests/Core.Tests
dotnet build -c Release
```

## Releases

Tests run on GitHub for every pull request. The plugin needs the game's files, so its dll is built here and
uploaded as a release:

```powershell
.\release.ps1            # development build of the current commit, a pre-release tagged dev-<short sha>
.\release.ps1 0.2.0      # public release, from master only
.\release.ps1 -DryRun    # check, test and build without publishing
```

The commit must be on GitHub already, with nothing uncommitted in `src` or `tests`. It needs the GitHub CLI
(`gh`), signed in.

## Remove

Delete `BepInEx/plugins/NOStrategicOverlay.dll` and, if you like,
`BepInEx/config/com.noms.strategicoverlay.cfg` from the game folder.

## Known limits

- On a multiplayer client hangar damage is not synced, so usable hangars can be overstated.
- A client that joins late does not know about buildings already deleted.
- `REPAIR` appears only for buildings the game can rebuild (on the host, up to 30 s after the last damage).
- On a multiplayer client the percentage of "reach units" objectives can be stale or stay at 0%.
- Tags are not moved, only folded, so names and pips of sites very close together can overlap.
- Cards hang below their site and are not moved back onto the screen; pan to read one at an edge.
- Countdowns advance at each data refresh.
- The game hides airbase icons when the map is opened in flight; the mod's icons and capture rings do
  the same. Tags stay.
