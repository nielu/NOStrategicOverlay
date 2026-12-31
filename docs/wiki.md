# AI Commander: short guide

## The basics

Each side has its own AI commander. Both run on the host, with or without players.

- **It reads the mission.** It works backwards from victory to find what has to be captured or destroyed.
- **It knows only what its side has seen.** An unscouted base is not treated as empty, so recon matters.
- **It picks a stance:** `ATTACK`, `HOLD` or `REBUILD`.
- **It re-plans every 45 seconds** and tries not to change its mind without a good reason.

### Personalities

So that missions do not always open the same way, each side's commander draws a personality when the mission
starts, unless one is chosen for that side in the mission setup: `Customize`, the faction tab, the second
dropdown. It only shifts how much the commander does of what it already does. The log names each side's
personality, and `F11` repeats it.

| Personality | How it plays |
|---|---|
| `Balanced` | The standard numbers |
| `Aggressive` | Attacks at slightly worse odds, waits half as long, keeps a smaller reserve and garrisons fewer bases |
| `Cautious` | Wants better odds, sends more to defence, keeps a larger reserve and spends more on recon |
| `AirFocused` | Asks for one more aircraft on air cover, strikes and DEAD, values factories and convoys more, scouts more and is less keen to attack under air defences |
| `Raider` | Weighs factories and convoys three times as high, takes riskier routes to them and garrisons fewer bases |
| `Fortress` | Garrisons more bases, keeps a large reserve, sends big defences and attacks only with a clear advantage |
| `Methodical` | Works on air defences for longer before going in under them, jams smaller ones and scouts more |
| `Gambler` | Attacks at thin odds, keeps no reserve and picks more freely among good targets |
| `Quartermaster` | Plays cautiously, puts rearm and repair jobs near the top of the task list and pays more for them |

How they differ in supply, reinforcements, missiles and warships. An empty cell is the standard behaviour, as
described in the sections below.

| Personality | Supply | Vehicles and convoys | Missiles | Warships |
|---|---|---|---|---|
| `Aggressive` | | Sends vehicles at once, buys more often and before an attack runs short, armour first, down to 35% of the starting funds | Smaller salvos against defences | Go closer |
| `Cautious` | | Holds vehicles up to 3 minutes, buys less often, air defence first, keeps 65%, watches for aircraft twice as far | Waits until the defences are gone | Stay farther off |
| `AirFocused` | | Buys air defence first, watches for aircraft 1.5 times as far | | |
| `Raider` | Values enemy supplies 4 times as high and raids them before taking a base no objective names | Buys a bit more often, mechanised first, down to 40% | | |
| `Fortress` | Values defending its own supplies much higher | Holds vehicles up to 5 minutes, air defence first, keeps 60%, watches for aircraft twice as far | | Stay farther off |
| `Methodical` | | Holds vehicles up to 5 minutes, buys less often, air defence first, keeps 60%, watches for aircraft 1.5 times as far | Waits until the defences are gone | |
| `Gambler` | | Sends vehicles at once, buys most often and before an attack runs short, armour first, down to 20% | Smaller salvos against defences | Go closest |
| `Quartermaster` | Values enemy supplies and its own higher, flies up to two supply or repair aircraft without delay | Buys trucks as soon as they are needed and first, down to 40% | | |

### What it controls

| | What it does | What it leaves alone |
|---|---|---|
| Ground vehicles | Gathers them before attacking, defends, scouts, parks spare ones off the runways | Vehicles a player ordered or delivered, mission-scripted or holding units, strategic launchers |
| Reinforcements | Releases spare vehicles from the depots and buys convoys | The mission's reserve |
| Long-range missiles | Chooses what ballistic launchers and warships fire on | The firing itself |
| Warships | Places idle destroyers, frigates, corvettes and patrol boats | Carriers, landing craft, ships under a player's or the mission's order |
| Artillery | Points it at the main attack | Its driving, firing and rearming |
| AI aircraft | Chooses what takes off (within your aircraft limit) and sends it on missions | Player aircraft. AI still dodges missiles and goes home when empty or low |

**Your orders always win.** The commander never gives AI aircraft nuclear weapons.

## Supply

- **Attacking:** enemy vehicle depots, ammunition dumps, supply trucks and factories are targets. Dumps side by
  side count as one; a truck has to have been seen recently. A base no objective names comes before a raid on them.
  While the main attack is elsewhere, a depot, dump or truck can still be on the task board as a `STRIKE`.
- **Defending:** your own factories, depots and dumps under threat get defenders.
- **Supply and repair flights:** when vehicles or ships have waited 90 seconds for ammunition, or a base for
  repair, an AI aircraft is put up and the game's pilot flies it. One at a time, and 10 minutes before another
  for the same need. A side limited to one AI aircraft gets none.

## Reinforcements and convoys

- **What can be sent:** only the vehicles the mission stocks above its reserve, and those the commander bought.
- **When:** vehicles for a defence or against enemy aircraft, and ammunition trucks, leave at once. The rest
  wait up to 2 minutes, or until 8 are to spare, and leave together. They come out of a depot near the need.
- **Convoys:** bought with your side's funds only when nothing in stock will do: trucks for units waiting for
  ammunition, air defence against aircraft near your bases, armour or mechanised for an attack short of vehicles.
- **Limits:** at most one every 5 minutes, only the mission's own convoys, never taking the funds below half of
  what the side started with. A side that starts with no funds buys none, and without a working depot nothing is
  released or bought.

## Long-range missiles

The commander chooses the targets of ballistic launchers and warships' long-range missiles. A launcher with no
target from it holds its fire.

- **Escalation:** ballistic launchers fire only once the mission is past its strategic escalation level.
- **Targets:** factories, depots, dumps, air defences and groups of 4 or more vehicles; warships also enemy ships.
  Other buildings are not fired on with conventional warheads, and ballistic missiles skip minor air defences.
- **Air defences:** against missile defences the salvo is made large enough to get through, or the target is left
  alone. Enemy ships are fired on anyway, with what there is.
- **Vehicles:** a single defended vehicle gets at most 8 missiles; a better defended one is left.
- **Nuclear:** only factories and clusters of strategic buildings, never within 3 km of your units, buildings,
  bases or players. A defended one is fired on only if a single launcher has enough warheads to get through.
- A target just fired on is left alone for at least 3 minutes.

## Warships

- One ship goes to cover each place of yours under threat that it can; the others support the main attack, or
  else cover too.
- A ship stands off within gun range, stays clear of stronger enemy ships and coastal guns, and sails round land.
- A ship you have ordered stays yours for the rest of the mission. A ship the mission has ordered is left alone
  until it has been there.
- Targets too far inland are out of reach. Ships with only over-the-horizon missiles against surface targets are
  not moved.

## Playing with it

- **Task board:** map screen, `OBJ` tab, `COMMAND` section. Click a row to mark it on the map.
- **Map chips:** the same tasks appear on the targets.
- **Claiming** is optional. It tells others the task is covered. A claim lapses after 10 minutes if you do nothing.
- **Everyone needs the mod** to see and claim tasks. Players without it can still join.

### CMD tab

On the map screen, the `CMD` button under `MIS` at the side shows your side's commander:

- **Personality and stance.**
- **INTENT:** the target of the main attack and its steps, the current one in brackets. While the commander is
  clearing air defences out of the way, this is the target behind them.
- **NOW:** the main attack, defences and recon, with their step and vehicles (assigned / needed).
- **NEXT:** the attack it has in mind after this.

Click a target row to centre the map on it. In multiplayer everyone needs the same version of the mod's DLL.

### Rewards

When a task is done you get XP and money, with a popup. The reward is shared by how much each player
contributed. Claiming alone pays nothing, unless you flew to within 3 km of the task while holding the claim.
Bigger and more important tasks pay more.

## The tasks

| Task | What to do | What to bring | Done when |
|---|---|---|---|
| `ATTACK` | Take a base | Troops or vehicles; APCs and IFVs capture best. Or clear the defenders | The base is yours |
| `DEFEND` | Hold a base under threat | Anything that kills the attackers | The threat is destroyed or gone for 2 minutes, the base is still yours and at least one attacker died |
| `STRIKE` | Destroy factories, a convoy or supplies | Bombs or missiles | All the listed targets are destroyed |
| `DEAD` | Destroy air defences | Anti-radiation missiles or stand-off weapons | All the listed air defences are destroyed |
| `SEAD` | Jam a radar site while the task above it is carried out | An aircraft with a jamming pod (not the self-protection ECM pod) | At least 20 seconds of jamming and the covered task succeeds |
| `CAP` | Cover a threatened base | Air-to-air weapons | You shot down an aircraft near the base and the cover is no longer needed |
| `RECON` | Look at an unscouted site | A fly-past or a recon missile | Your side has seen the site |
| `REARM` | Resupply units out of ammo | Rearm truck or container | The waiting units are served |
| `REPAIR` | Rebuild a damaged base | Repair vehicle | Nothing repairable is left broken |
| `NUKE` | Destroy a high-value target | A nuclear weapon | At least half the targets are destroyed by it |

**Linked tasks:** a `+SEAD` row sits under the task it covers. One player jams while another strikes.

**About `NUKE`:** it only appears when the mission's escalation level allows nuclear weapons, your side has
warheads and the target has been spotted. It is withdrawn, unpaid, if your own vehicles get within 3 km or the
target becomes yours.

## Seeing the commander's intent in Tacview

When you host and the game is recording (Tacview), the recording also shows what each commander meant to do.
Open the file in Tacview after the match. Boscali is violet and Primeva orange, as their units are.

- **Markers** (waypoints) sit on each operation's target, labelled like `ATTACK Kuria GATHER 5/8`, and on the
  place an attack gathers (`ASSEMBLY ATTACK Kuria`), with a lock line to the target. They go when the operation
  ends, the assembly marker as soon as the group sets off.
- **Unit labels** say what a vehicle or AI aircraft under orders is on: `ATTACK Kuria`, `GARRISON Kuria`,
  `ARTILLERY Kuria`, `CAP Kuria`, or `PARK` for a vehicle sent back to a base.
- **Bookmarks** on the timeline mark a new stance, a new main attack (or `attack called off`) and finished
  tasks (`Boscali DONE ATTACK Kuria`).

The recording shows both sides whatever `RevealAllWhenHost` says, so it is not one to share during a match.
`[Commander] Tacview = false` turns all of this off.

## Settings

In `BepInEx/config/com.noms.strategicoverlay.cfg` (the host's settings apply to the commander):

| Setting | Default | Effect |
|---|---|---|
| `[Commander] GiveOrders` | true | Ground units follow the plan |
| `[Commander] DirectAircraft` | true | The commander chooses and steers AI aircraft |
| `[Commander] Supply` | true | Attacks enemy supplies, defends its own, flies supply and repair runs (the runs need `DirectAircraft`) |
| `[Commander] Reinforcements` | true | Releases spare vehicles from the depots; off, the game does |
| `[Commander] BuyConvoys` | true | Buys convoys with the side's funds; needs `Reinforcements` |
| `[Commander] Launchers` | true | Chooses what long-range missiles fire on; off, the game does |
| `[Commander] Ships` | true | Places idle warships |
| `[Commander] Tacview` | true | Writes the commanders' intent into the game's Tacview recording |
| `[Commander] BoscaliPersonality`, `PrimevaPersonality` | Random | `Random` or a personality, for that side; also set in the mission setup and applied at mission start |
| `[Tasks] Enabled` | true | Task board completion and rewards |
| `[Tasks] RewardMultiplier` | 1 | Scales every reward |
| `[Advisor] Enabled` | true | Turns the whole commander off |

Keys: `F10` cycles map labels. `F11` writes the current plan to `BepInEx/LogOutput.log`.

## Known limits

- The commander gets vehicles only from the mission's stock and convoys.
- A ship you have ordered cannot be handed back to the commander.
- Warships avoid only enemies your side knows about, and coastal guns only up to 10 km of reach.
- SEAD works only against radar air defences.
- There are no timed strikes or holding orbits; linked tasks are coordinated only loosely.
- If the host changes side, claims are reset.
