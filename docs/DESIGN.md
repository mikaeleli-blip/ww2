# WW2 Eastern Front — Design Doc (v0.1)

## Pillars
1. **The war, nothing else.** No politics, research or industry screens. Everything serves operations.
2. **Real order of battle.** Historical army groups, fronts, armies, corps and divisions with real names and commanders.
3. **Commanders on the map.** Generals sit on their HQs, with traits and command range.
4. **Plan, then execute.** Frontlines, attack arrows and phase lines, then watch the plan run and adapt.
5. **A living front.** The front is ground held by troops, not a line between provinces. Gaps, salients and pockets emerge.

## Core decisions
| Topic | Decision |
|---|---|
| Engine | Unity 6, 2D map, code-built scene |
| First front | East, from 22 June 1941. West later on the same engine |
| Map | Free-form continuous km coordinates; azimuthal equidistant projection centred on 28°E 52.5°N |
| Scale | Smallest unit is the **division** (Ironfront goes down to battalions; a whole front can't) |
| Time | Real-time with pause; tick = 15 min; speeds 1–5 |
| Visuals | Dark campaign-map style, NATO counters with national flags, red glow on the Soviet side of the front |

## Architecture
- **Sim** (`WW2.Sim`): plain C#, no Unity, headless and testable. `World` owns the map, formations and the control grid.
- **View** (`WW2.Game`): MonoBehaviours read sim state and draw it.
- **Data**: JSON in StreamingAssets, easy to edit and mod.

## Formations
- Hierarchy: army group / front → army / panzer group → corps → division.
- A formation is either **on the map** (it has its own troops and a position) or a **command echelon** (placed at the centre of its units). A German army is a command echelon over its corps; a Soviet army whose rifle corps are not broken out yet is on the map itself.
- Orders can go to any level. A move order shifts everything under the formation by the same offset.
- **Level of detail** follows zoom like a staff map: army groups → armies → corps → divisions.

## Ground and the front
- Control grid, 2 km cells. Each cell is Axis, Soviet, water or neutral.
- Units take enemy ground within their control radius, except ground an enemy unit is closer to or holding.
- The frontline is extracted from the grid with marching squares and smoothed. Pockets and bypassed areas show up on their own.

## Coming systems
- **Combat**: contact → engagement each tick; soft/hard attack, defence, breakthrough, armour, terrain, river crossings, entrenchment, organisation.
- **Supply**: railheads (and the Soviet gauge change), trucks, fuel and ammo; encirclement and surrender.
- **Command**: HQ command radius, traits, order delay (slow Soviet command in 1941).
- **Planning**: front lines, attack arrows, phase lines.
- **Fog of war**: recon reveals counters.
- **Air** later: Luftwaffe superiority in summer 1941, then the VVS recovery.
