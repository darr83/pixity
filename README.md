# Millbrook – Phases 1 to 3

A free-form pixel city builder for **Godot 4.8 .NET** (C#, .NET 10).
This build covers the plan's Phase 1 (foundations), Phase 2 (zoning and people) and Phase 3 (life and services).

## Opening it

1. Install the **.NET 10 SDK** (Godot 4.8 .NET requires it).
2. Open **Godot 4.8 .NET**, choose *Import*, and pick `game/project.godot`.
3. Press **Build** (the hammer), then **Run**. The demo town loads with about 10,000 people starting their Monday.

Keep the whole folder together: the game project references the simulation library in `src/`.

## Controls

| Action | Keys / mouse |
| --- | --- |
| Pan | WASD / arrows, or drag with the middle mouse button |
| Zoom | Mouse wheel, `+` / `-` |
| Rotate 90° | `Q` / `E` |
| Speed | `Space` pause, `1` `2` `3` (10×, 60×, 240× time-lapse) |
| Tools | `I` inspect, `R` roads, `O` roundabout, `Z` zoning, `V` services, `B` bulldoze, `Esc` back to inspect |
| Roads | `1`–`5` road type, `C` straight/curved, `Shift` snaps to 15°, right-click stops |
| Roundabout | `[` `]` or Ctrl+wheel to resize |
| Zoning | Click points, double-click or `Enter` to confirm, `Backspace` undo point |
| Services | `Tab` changes group, `1`–`9` or Ctrl+wheel picks the building, click beside a road to build |
| Budget | `M` opens the council budget (tax rate, service budgets, last month's accounts) |
| Overlays | Buttons at the bottom right: power, water, bins, health, schools, happiness, police, fire cover |
| Inspect | Click a car or building; double-click or `F` follows a car |
| Save / load | `F5` / `F9` (saved to Godot's user folder) |
| Look | `P` toggles the palette snap, `F2` changes pixel size (2×, 3×, 4×) |

## What's in it

**Phase 1 – foundations**
- Generated valley: hills, hedged patchwork fields, woodland, a river and a lake.
- Pixel renderer: the 3D scene renders at low resolution, is scaled up with nearest-neighbour, gets a 1-pixel outline and is snapped to a fixed modern palette. The camera is orthographic isometric, rotates in 90° steps and snaps to whole pixels.
- Free-draw roads: straight or curved (Bézier), 5 road types plus roundabouts. Crossing roads split into junctions automatically. Bridges form over water; the ground is shaped under roads.
- Lanes on the left (UK). Roundabouts flow clockwise. Junctions are give-way, traffic lights (major/major) or roundabout, each set automatically.
- Traffic: Intelligent Driver Model car following, lane changes, reserved junction paths (no blocking the box), lights, give-way rules, roundabout capacity control, and detours when the road ahead is full.
- Routing: A* with landmarks (ALT) over road directions, with live congestion feeding back into route costs.

**Phase 2 – zoning and people**
- Zones drawn point to point. The generator adds closes into deep land, splits the road frontage into lots facing the kerb and fits buildings: terraces, semis, detached, flats, shops, offices, factories and warehouses, with gardens, hedges, driveways and parked cars.
- **Social / Private switch** for residential zones: private lots are sold once; social homes stay with the council for monthly rent and house lower-income households.
- Every sim is a person with a household, age, education, job, shift, wage and car. Households move in, people are matched to jobs, plan their day and make real trips. Car trips are real cars on the road. Walking and lifts are timed trips until Phase 4 adds walking paths and buses.
- Demand-driven construction (pegged plots, then scaffolding, then houses), monthly council finances, binary saves.

**Phase 3 – life and services**
- 19 council buildings in five groups, each with its own pixel model: primary and secondary schools, sixth form college; GP surgery, hospital (A&E, wards, maternity, helipad), care home; fire, police and ambulance stations; funeral director, cemetery (headstones fill up as plots are used), crematorium; gas power station, wind turbines (turning), substations, water pumping station, water towers, sewage works and waste depot.
- Services need staff: they hire qualified locals, and recruit from private-sector jobs when the town is short. Staffing and budget set quality.
- **Life cycle**: babies are born (in hospital when there is one), start primary at 4, secondary at 11, take GCSEs at 16 and A-levels at 18 (results depend on years of attainment, school quality and parents), may go to university and come back with a degree, find work, retire, leave home, move in together, get ill and die. Each sim keeps a life story you can read in the inspector.
- **Health**: health drifts with age and living conditions; illness rolls (worse in winter); GP lists and appointment queues; referrals and hospital waiting lists; beds; 999 calls; care homes for frail older people.
- **Emergency**: fires, burglaries and 999 calls. The nearest station with a free crew sends a vehicle on blue lights (it may pass red lights and doesn't wait to give way); response times are recorded. Fires spread damage until a crew arrives and can destroy a building.
- **Death care** (not graphic): the funeral director's hearse collects, a funeral is booked a week or two later, the family travel to it, then burial or cremation. With no funeral director, an out-of-town contractor comes after a few days.
- **Utilities**: power supply and demand with substation coverage and rolling cuts (hospital protected); water supply and coverage; sewage capacity (overloads pollute the river); weekly bin rounds by lorry, with bags piling up where collections are missed.
- **Council**: tax rate and five service budgets, government grant per resident, utility bills, upkeep, and paupers' funerals. Happiness comes from health, work, school, services, safety, bills and grief.
- Town news appears in the Gazette bar at the bottom of the screen.

## Tests

Run from the repo root (no NuGet packages needed):

```
dotnet run -c Release --project tests/Millbrook.Tests            # fast tests
dotnet run -c Release --project tests/Millbrook.Tests -- --slow  # plus the phase gates
dotnet run -c Release --project tests/Millbrook.Tests -- services-report 60   # day-by-day services report
```

Results from this build:

| Gate | Result |
| --- | --- |
| Phase 1: 2,000 cars flow without gridlock | 2,000 cars at once for a game hour, 8,692 trips done, 0.13% gave up |
| Phase 2: 10,000 sims commute and the town grows | 10,326 people; on day 2, 7,155 of 7,155 workers reached work, 4 late, 0.4% of car trips failed |
| Phase 3: a sim is born, schooled, employed, treated and buried | Born at Millbrook General Hospital → primary school → GCSEs → A-levels → office job → GP → hospital → treated → cremated (the test fast-forwards birthdays) |
| Phase 3: the town's services keep up for 120 days (with a save and load halfway) | 100% school and work attendance, GP waits under half a day, fire 3.4 / police 3.9 / ambulance 3.8 min average response, all funerals kept up, power and water everywhere, council in surplus |

There is also an in-game end-to-end check that builds the town, drives every tool, saves, loads and takes screenshots:

```
godot --path game -- --autotest=/path/for/screenshots
```

## Layout

```
src/Millbrook.Sim/    simulation (no Godot): Core, World, Roads, Nav, Traffic, Zoning, People, Services, Economy, Save, DemoTown
tests/Millbrook.Tests tiny test runner, unit tests and phase gates
game/                 Godot project: scripts/Render, scripts/Tools, scripts/Ui, scripts/Testing, shaders
```

## Known limits (planned for later phases)

- Ageing runs in real time, so a lifetime takes many game years; the life-journey test skips ahead by changing birthdays.
- The demo town's budget runs a healthy surplus; balancing for a harder challenge comes with later phases (the plan keeps the game sandbox-only).
- Saves from Phase 2 still load (version 1); they start with no service buildings.
- No buses, trams, railway or walking paths yet (Phase 4). Non-car trips are timed.
- Cars on the road when you save arrive instantly on load.
- Sims are stored as classes for now; moving them to struct arrays is an optimisation for later if needed.
- Speeds are time-lapse: cars drive at real speeds and the clock runs at real time, so ×60 makes them move very fast on screen.
