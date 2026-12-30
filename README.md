# NOStrategicOverlay

A BepInEx 5 mod for Nuclear Option that draws the strategic state of each site on the full-screen map.
As host it also orders idle ground vehicles (`[Commander] GiveOrders`, on by default) and pays task rewards.

**Version 0.1.0. Not verified in game yet.** The text and layout rules have unit tests and the plugin
compiles against the game, but nothing has been run inside it.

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
- a **Logistics** section below the objectives with the friendly `DEFEND`, `REPAIR` and `REARM xN`
  requests, the site and its distance (`-` without an aircraft). Sorted in that order, then by distance,
  or by name. Click a row to centre the map on the site, click the header to collapse the section.
  At most 10 rows, then `+N more`. It is hidden when there is nothing to do, and works with the
  labels switched off.

## Command (advisor)

It runs on the host. A commander for each side reads the mission, what its side has spotted and its own
units, and makes a plan about every `TickSeconds`. The plan becomes a task board for the side's players,
and both sides' idle vehicles carry it out (see Ground orders).

- **Multiplayer:** players with the mod read the host's board; a host or client without it is left as it
  was (the host's `/nso` command is listed in `/help`).
- **OBJ tab:** a **Command** section above Logistics with the stance (`ATTACK`, `HOLD`, `REBUILD`) and
  up to 8 tasks: type, target, phase n of m, claim count and distance. Click a row to mark the target, its
  `[ ]` box to claim it or give it up; click the header to collapse it. A claim lasts 10 minutes and ends
  when you are shot down or leave. Tasks are not yet completed or rewarded.
- **DEAD:** destroy the air defences that cover a target before attacking it. Vehicles with a gun but a
  low anti-air rating (tanks, IFVs) are not air defences. Air defences side by side are one target, which
  is finished before another is started; after half an hour of one after another, plus the drive, the
  attack goes in under them.
- **Scouting:** a site counts as looked at when a unit of yours has been within 4 km, or two enemy
  buildings there were spotted at once by anything, a recon missile included.
- **Map:** a teal chip on the target's tag, and a tag of its own for an assembly point or a target away
  from any site. Rearm and repair have no extra chip.
- **Which side:** your own. With `RevealAllWhenHost = true` both, the other one prefixed with its name.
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
- **Never ordered:** vehicles a player deployed or slung, vehicles that hold position, have mission waypoints, are in a formation, are under a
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
| `ObjectiveTab` | `true` | Airbase names and the Logistics section in the OBJ tab |
| `MinMapZoom` | `0.5` | How far the full map zooms out, 0.2 to 1 (the game's own limit is 1) |
| `Enabled` (section `Advisor`) | `true` | As host: the commander, its task board and its log lines |
| `TickSeconds` (section `Advisor`) | `45` | Seconds between plans, 10 to 600 |
| `GiveOrders` (section `Commander`) | `true` | As host: order idle ground vehicles of both sides |
| `DirectAircraft` (section `Commander`) | `true` | As host: choose which AI aircraft the game puts up for both sides, within its limits, and send them on their missions |
| `Tacview` (section `Commander`) | `true` | As host: write the commanders' intent into the game's Tacview recording |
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

A temporary test harness, off by default (`[Experiment] Enabled`), that orders selected units with F8.
It is the one part of the mod that changes the game.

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

## In-game checklist

Not verified in game yet. Check at your own resolution and, if you can, at 1920x1080.

- [ ] Tags appear on the full map, not on the minimap, above the airbase icons and below the tooltip.
- [ ] Text is sharp and readable; the log's `Map view:` line has a plausible `pixelsPerUnit`
      (screen height / 1080).
- [ ] Everything stays with its site while panning and zooming; icons stay clickable.
- [ ] Enemy and neutral icons match the game's friendly ones in size; disabled bases have none.
- [ ] The map's airbase icon option hides the mod's icons too.
- [ ] With the map opened in flight, no airbase icons or rings show, the mod's included; tags stay.
- [ ] Far, Regional and Near appear at comfortable zoom levels (tune `RegionalZoom`, `NearZoom`).
- [ ] Airbase names stay visible from Regional on; crowded tags fold and do not flicker.
- [ ] Tags keep clear of mission objective markers and their texts.
- [ ] Chip icons, rounded plates and the health bars look right; `×` and `·` render.
- [ ] Idle enemy bases show only icon and name.
- [ ] During a capture: ring on the icon, `DEFEND` blinking or `CAPTURE` filling.
- [ ] `REARM` appears when a ground unit runs out of ammo; field and factory sites have a grid
      reference that matches the game's grid.
- [ ] A capture objective adds a gold chip and replaces `CAPTURE`.
- [ ] Cards show gauges and the delivery board without overlapping text; countdowns run.
- [ ] F10 cycles full, compact and off; off removes the mod's icons.
- [ ] F11 writes the dump, with a `map view` line, to `BepInEx/LogOutput.log`.
- [ ] The overlay is still right after a second mission without restarting the game.
- [ ] No frame drops while zooming, and no errors in the log.
- [ ] An enemy carrier is drawn faded where your side last saw it.
- [ ] Disabled bases have no tag, and factories on them show as factory sites.
- [ ] OBJ tab rows at an airbase show the grid position and the name on one line, columns aligned.
- [ ] The Logistics section sits below the objectives, scrolls with them, and matches the theme.
- [ ] Clicking a Logistics row centres the map; the header collapses and expands it.
- [ ] Distances show `-` as spectator and update in an aircraft.
- [ ] Objective rows still expand, collapse and centre the map.
- [ ] On a multiplayer client, objective chips and percentages match the OBJ tab.
- [ ] With `ObjectiveTab = false` the OBJ tab is the game's own.
- [ ] Hovering a base shows no game popup while the labels are on, and shows it again with the labels off.
- [ ] The map zooms out past the game's limit, the log says `Map zoom-out limit set`, and panning
      and clicking still work when zoomed out.

Advisor, as host:

- [ ] Within about 10 s of the mission start the log has `[advisor] commander for ...` for both sides,
      `[advisor] time ...` lines for each step and a plan for each side.
- [ ] No `[advisor] ... failed` lines.
- [ ] The Command section sits above Logistics, stays there, scrolls with the tab and collapses.
- [ ] Target names and grid references are right; clicking a row marks the target.
- [ ] Chips are on the targets' tags; an assembly point has its own tag.
- [ ] Only your side is shown; with `RevealAllWhenHost` both are.
- [ ] No hitch every 45 s; `[advisor] time` lines appear again only for steps over 30 ms.
- [ ] After a second mission, or after changing side, no old targets are left.
- [ ] With `GiveOrders = false` vehicles behave as without the mod.
- [ ] Idle vehicles gather, attack and defend as the Command section says; unused ones return to a base.
- [ ] A player's order to such a vehicle holds; hold position holds; Ctrl+F8 and F8 still work.
- [ ] Turning `GiveOrders` off in a running mission sends vehicles back to the game's own behaviour.
- [ ] No hitch while orders go out.
- [ ] On a multiplayer client: no Command section, no teal chips, no errors, and no `[advisor]` lines
      but one `[advisor] no plan` line for each F11.
