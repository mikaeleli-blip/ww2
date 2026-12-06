# WW2 — Eastern Front

Operational WW2 wargame in Unity. Think Hearts of Iron IV with everything but the war stripped out: real formations, real commanders, a living frontline, and you as the operational commander.

First front: **the East, from 22 June 1941 (Operation Barbarossa)**. The West comes later on the same engine.

- Design: [docs/DESIGN.md](docs/DESIGN.md)
- Roadmap: [docs/ROADMAP.md](docs/ROADMAP.md)
- Assets and art: [docs/ASSETS.md](docs/ASSETS.md)

## Open it
Unity **6000.6.5f1** (same as Ironfront and Medieval Town). Open the folder in Unity Hub, then press Play. `Assets/Scenes/Main.unity` is created on first open and the game boots from code.

## What's in it now
- Map of the whole front, Baltic to Black Sea, Leningrad to Bucharest (1642 × 1920 km, 1 km cells), with the **22 June 1941 borders**.
- Order of battle for 22 June 1941 at army group / front, army / panzer group and corps level (84 formations, with commanders).
- Counters change with zoom: army groups and fronts → armies and panzer groups → corps. HQs one level up show as commander plates behind their troops.
- Live frontline: ground changes hands as formations move; the front is drawn as a white line with a red glow on the Soviet side.
- Select a formation and right-click to move it; everything under it moves too. Terrain, marshes, night and river crossings slow them down.
- **Combat**: moving into the enemy attacks. Fights run every 15 minutes on men, tanks, guns and organisation, with terrain, dug-in positions, river crossings, night, frontage and (for now) Luftwaffe air support. Beaten units fall back; units with nowhere to go are trapped and can be destroyed. Attacks that run out of steam stall until the troops recover.
- Counters show organisation and strength bars; battles show as crossed swords; hover an enemy with a unit selected to see the attack odds; a battle log lists retreats, stalls and destroyed units (click to jump there).

Not yet: supply and encirclement, divisions, AI. See the roadmap.

## Controls
Pan with WASD, the arrows, or right/middle-drag (Shift = faster). Zoom with the wheel or +/−. Space pauses, 1–5 sets speed.
Left-click a counter to select, right-click the map to move it (into the enemy = attack), Backspace halts, Esc deselects.
Q/E force a higher/lower detail level, R follows the zoom again. L shows leader names. T/P terrain/political map, G grid, H home view, F1 help.

## Layout
- `Assets/Scripts/Sim`: simulation core, plain C# with no UnityEngine references (map, clock, formations, control grid, frontline, rivers, combat in `World`, all balance numbers in `Tuning.cs`)
- `Assets/Scripts/Game`: Unity view layer (camera, map, frontline, counters, HUD)
- `Assets/StreamingAssets/Maps/East1941`: generated map (`map.json`, `terrain.png`)
- `Assets/StreamingAssets/Scenarios/Barbarossa1941/scenario.json`: order of battle, hand-editable (positions in lon/lat)
- `tools/build_map.py`: regenerates the map from Natural Earth: `python tools/build_map.py <geojson-dir>` (needs shapely, pillow, numpy)
- `tools/test_sim.sh` + `tests/SimTests.cs`: headless tests for the sim core (needs mono)

## Data and accuracy
Coast, lakes, rivers and modern borders come from [Natural Earth](https://www.naturalearthdata.com/) (public domain). Post-war Soviet reservoirs are removed.
Hand-entered and approximate (flagged `approx` in the data): the 1941 border changes (German–Soviet demarcation line, Memel, northern Transylvania, Carpatho-Ukraine), terrain regions (Pripyat Marshes, forests, Carpathians), every unit position, and the 22 June strengths (men, tanks, guns). The OOB names and commanders are from memory of standard references and should get a sourced check before the division pass.
