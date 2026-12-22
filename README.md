# Millbrook – version 1 plus the railway (Phases 1 to 7)

A free-form city builder for **Godot 4.8 .NET** (C#, .NET 10), drawn in a clean, modern low-poly style.
This build covers the plan's Phase 1 (foundations), Phase 2 (zoning and people), Phase 3 (life and services), Phase 4 (getting around), Phase 5 (economy and society) and Phase 6 (life and polish), which made the version 1 release candidate, and Phase 7, the railway, the first thing after version 1.

## Opening it

1. Install the **.NET 10 SDK** (Godot 4.8 .NET requires it).
2. Clone this repository (or download it as a zip), open **Godot 4.8 .NET**, choose *Import*, and pick `project.godot` in the top folder.
3. Press **Build** (the hammer), then **Run**. A new game starts on an empty map: the valley, the river and one A-road coming in from the south edge, which is the city's link to the outside world (freight, imports and commuters use it). Everything else is yours to build, with £12m in the bank (enough for the first streets, power, water and a school).
4. The game opens on a **title screen**: continue, new game, load, settings and quit. A new game can be an empty map, an empty map with the **tutorial**, the ready-made demo town (about 10,000 people) or the demo city (54,000 people, used for the Phase 4 to 7 gates). Run with `godot --path . -- --demo` to open on the demo town, or add `--shot=file.png [--zoom=5]` to save one screenshot of the opening view and quit.

Keep the whole folder together: the game project references the simulation library in `src/`. The game's `Millbrook.csproj` leaves `src/` and `tests/` out of the game assembly, and `.gdignore` files keep them out of the Godot editor.

## Controls

| Action | Keys / mouse |
| --- | --- |
| Pan | WASD / arrows, or drag with the middle mouse button |
| Zoom | Mouse wheel, `+` / `-` |
| Rotate 90° | `Q` / `E` |
| Speed | `Space` pause and resume, `1` `2` `3` `4` (10×, 60×, 240×, 960× time-lapse), `.` skip ahead by days, weeks or months |
| Undo | `Ctrl+Z` takes back your last roads, zones or service buildings, with the money |
| Menu | `Esc` drops the tool in hand, closes panels, then opens the menu |
| Tools | `I` inspect, `R` roads, `O` roundabout, `Z` zoning, `V` services, `T` transport, `J` junctions, `Y` railway, `B` bulldoze, `Esc` back to inspect |
| Transport | `1`–`8`: bus stop, tram stop, taxi rank, tram rails, footpath, new bus line, new tram line, remove. Lines: click stops in order, `Enter` or double-click to create, click the first stop again for a circular line |
| Railway | `Y`, then `1`–`5`: track, station, depot, new train line, remove. Track: click the start and the end (`C` adds a bend point); it snaps to track and joins it smoothly; right-click stops. Train line: click stations in order, `Enter` or double-click to create |
| Lines | `L` opens lines and timetables: vehicles, headways (peak, off-peak, evening, Sunday), fares, double-deckers, carriages per train, colour; taxi licences, fare cap and car park charge |
| Roads | `1`–`9` road type, `C` straight/curved, `K` kerbside (bays, pay & display, yellow lines), `G` bike lanes, `U` upgrade mode, `Shift` snaps angles to 15°, `Alt` frees a bend from the road end, right-click stops |
| Upgrade roads | In upgrade mode (`U`) click a road to change it to the chosen type, kerbside and bike lanes; `Shift`-click changes the whole street; click a one-way street again to turn it round |
| Roundabout | `[` `]` or Ctrl+wheel to resize |
| Zoning | Click points (they snap to roads, junctions, corners and square guide lines; `Alt` places freely, `Shift` snaps to 15°). Click the first point again, double-click or `Enter` to confirm, `Backspace` undo point |
| Zone layout | In the zoning panel: **Streets**, **Cul-de-sacs** or **No new roads** (just the roads already there). `Shift+A` switches to **along a road**: click a road to line one side or both, `Shift`-click for the whole street |
| Bulldozer | `B`, then click one thing, or drag a box over an area. The cost shows first, and clearing an area asks before it does anything |
| Junctions | `J`, then click a junction: traffic lights or signs (`L` swaps), green time, a priority / give way / stop sign for each road in, arrows for each lane, and a crossing on each arm. `2` zebra and `3` push-button put a crossing anywhere along a road; `4` removes one |
| Services | `Tab` changes group (education, health, emergency, death care, utilities, transport, welfare, justice, leisure, tourism), `1`–`9` or Ctrl+wheel picks the building, click beside a road to build |
| Council | **Council** in the top bar (or `M`): Budget (tax, service budgets, accounts, borrowing), Economy (jobs, wages, businesses), Housing, Welfare (benefit levels, strict/generous rules), Justice (case log) and Policies |
| Overlays | **Map layers** at the bottom right: power, water, bins, health, schools, happiness, police, fire cover, bus & tram coverage, parking, land value, crime, jobs, money |
| Inspect | Click a car, bus, tram, cab, van, lorry, walker, stop or building (shops and firms show their accounts); double-click or `F` follows a vehicle or walker |
| Town life | **Town life** in the top bar (or `G`): advisers, events calendar (book and cancel events), the football club, visitors and the Gazette |
| Settings | **Menu → Settings**: sound, music, interface size, full screen, graphics quality and autosave. `N` turns the music on and off |
| Save / load | `F5` quick-saves and `F9` loads the last save. The menu has named saves with their people, money and date, and three rolling autosaves |

## What's in it

**Phase 1 – foundations**
- Generated valley: hills, hedged patchwork fields, woodland, a river and a lake.
- Renderer: an orthographic isometric camera that rotates in 90° steps, lit by a sun that tracks the time of day (see *Art style* below; the original pixel filter was replaced by the clean look).
- Free-draw roads: straight or curved (Bézier), 9 road types plus roundabouts. Crossing roads split into junctions automatically. Bridges form over water; the ground is shaped under roads. (See *Road building* below.)
- Lanes on the left (UK). Roundabouts flow clockwise. Junctions are give-way, traffic lights (major/major) or roundabout, each set automatically.
- Traffic: Intelligent Driver Model car following, lane changes, reserved junction paths (no blocking the box), lights, give-way rules, roundabout capacity control, and detours when the road ahead is full.
- Routing: A* with landmarks (ALT) over road directions, with live congestion feeding back into route costs.

**Phase 2 – zoning and people**
- Zones drawn point to point. The generator adds closes into deep land, splits the road frontage into lots facing the kerb and fits buildings: terraces, semis, detached, flats, shops, offices, factories and warehouses, with gardens, hedges, driveways and parked cars.
- **Social / Private switch** for residential zones: private lots are sold once; social homes stay with the council for monthly rent and house lower-income households.
- Every sim is a person with a household, age, education, job, shift, wage and car. Households move in, people are matched to jobs, plan their day and make real trips. Car trips are real cars on the road.
- Demand-driven construction (pegged plots, then scaffolding, then houses), monthly council finances, binary saves.

**Phase 3 – life and services**
- 19 council buildings in five groups, each with its own model: primary and secondary schools, sixth form college; GP surgery, hospital (A&E, wards, maternity, helipad), care home; fire, police and ambulance stations; funeral director, cemetery (headstones fill up as plots are used), crematorium; gas power station, wind turbines (turning), substations, water pumping station, water towers, sewage works and waste depot.
- Services need staff: they hire qualified locals, and recruit from private-sector jobs when the town is short. Staffing and budget set quality.
- **Life cycle**: babies are born (in hospital when there is one), start primary at 4, secondary at 11, take GCSEs at 16 and A-levels at 18 (results depend on years of attainment, school quality and parents), may go to university and come back with a degree, find work, retire, leave home, move in together, get ill and die. Each sim keeps a life story you can read in the inspector.
- **Health**: health drifts with age and living conditions; illness rolls (worse in winter); GP lists and appointment queues; referrals and hospital waiting lists; beds; 999 calls; care homes for frail older people.
- **Emergency**: fires, burglaries and 999 calls. The nearest station with a free crew sends a vehicle on blue lights (it may pass red lights and doesn't wait to give way); response times are recorded. Fires spread damage until a crew arrives and can destroy a building.
- **Death care** (not graphic): the funeral director's hearse collects, a funeral is booked a week or two later, the family travel to it, then burial or cremation. With no funeral director, an out-of-town contractor comes after a few days.
- **Utilities**: power supply and demand with substation coverage and rolling cuts (hospital protected); water supply and coverage; sewage capacity (overloads pollute the river); weekly bin rounds by lorry, with bags piling up where collections are missed.
- **Council**: tax rate and five service budgets, government grant per resident, utility bills, upkeep, and paupers' funerals. Happiness comes from health, work, school, services, safety, bills and grief.
- Town news appears in the Gazette bar at the bottom of the screen.

**Phase 4 – getting around**
- **Walking network**: pavements along every road (crossing at junctions) plus footpaths you draw. Walkers really walk their route and are drawn on the pavements; cyclists ride the same routes faster.
- **Buses and trams**: stops on any road (trams need rails, laid along the roads between two points), lines made by clicking stops in order, out-and-back or circular. Timetables by time of day; vehicles come out of their depot in the morning, run the timetable through real traffic, lay over at the ends and go back at night. Riders queue at stops and board in order up to the vehicle's capacity (single-decker 45, double-decker 80, tram 200); boarding time depends on how many get on, so busy buses run late. Timing points hold early vehicles. Running times are learned from real running and feed the timetable. Trams have signal priority at roundabouts and give-way junctions.
- **RAPTOR journey planner** over the live timetable, up to three rides with short walks between stops.
- **Taxis**: licensed firms with black cabs and minicabs (drivers are sims on shifts); a dispatcher sends the nearest free cab; empty cabs go to the nearest rank with space. Metered fares with a night rate and a council fare cap.
- **Parking**: workplaces and services have limited spaces; when full, drivers use a council car park within 500 m (and pay) or circle for a space. Surface and multi-storey car parks.
- **Mode choice**: every trip prices walking, cycling, driving, bus/tram, taxi and lifts (time × value of time + money + discomfort) and picks with a logit model.
- **Money**: fares and parking charges come in as they're paid; pensioners travel free (the council pays the operator); vehicle leases and running costs go out. Taxi firms pay a licence fee per cab.
- **City (50k)**: tower-block estates on the north bank and to the south, an office quarter across the river, a second bridge, more services, three more bus lines and the tram extended over the river.

**Phase 5 – economy and society**
- **Businesses**: every shop, office, factory and warehouse is a named business (22 kinds: newsagents, bakeries, cafés, pubs, takeaways, salons, accountants, software firms, call centres, food factories, textile mills, distribution centres…) with staff, stock, cash, prices and a reputation. Customers choose shops by distance, price and reputation; pubs and takeaways get evening trade. Each month a business pays wages, rent, business rates and energy; one that keeps losing money cuts staff, then closes, and the empty unit is later re-let to someone new.
- **Supply chain**: factories make goods and export the surplus; warehouses stock up from factories; shops are restocked by delivery van or lorry from the nearest warehouse or factory, or (dearer) from importers outside. Every delivery, import and export is a real van or lorry in traffic, to and from the roads leaving the map.
- **Labour market**: a job board of vacancies; job seekers apply to nearby posts that fit their qualifications and employers pick (a criminal record, a long gap or poor health counts against you; Job Centre claimants search more often). Wages for eight occupations follow shortages and surpluses; experience and promotions raise pay; people are dismissed, contracts end, firms make redundancies. Commuters fill posts from outside the city, and the long-term unemployed may find work beyond it.
- **Land value** per 64 m square from jobs within reach, schools, GPs, police cover, public transport, water and views, minus industry, noise, pollution and crime. It sets house prices, rents, council tax bands A–H, business rents and how soon empty lots get built on.
- **Housing market**: owners, mortgages, private renters and council tenants. Rents and prices rise when homes are scarce and follow incomes. Households move when their home is too small, too dear or too far from work; grown-up children move out when they can afford to; overcrowded families with nowhere to go may leave.
- **Household money**: each month income (pay, pensions, benefits) against rent or mortgage, council tax, food, energy and transport. Shortfalls use savings, then become debt; months of arrears lead to eviction, then a hostel place or sleeping rough, and the social housing waiting list (homeless families first; council tenants evicted for arrears wait a year).
- **Welfare** (fictional benefits): jobseeker's allowance, housing support, child support, sickness support, council tax reduction; benefit levels and strict/generous rules are yours to set, and central government pays back most of the cost. **Job Centres** (sign people on, faster matching, retraining courses), **hostels** and **food banks** (run by charities only while the council pays grants).
- **Crime and justice** (detailed, never graphic): burglary, theft, shoplifting, assault, vandalism and vehicle crime, each with a place, time, victim, value and a suspect with motive (debt, no job, no home, unhappiness, a record). Police respond to the serious ones; detectives work a caseload helped by CCTV, witnesses and a quick response. Charged cases go to the **magistrates'** or **crown court** (daily capacity, backlogs, collapsed cases); sentences are fines, community service (which tidies the streets), probation or **prison**. A record makes work harder to find; probation and the rehabilitation scheme cut reoffending. Victims' happiness drops and some move away. Every case is in a sortable case log and in the people's life stories.
- **Policies** (cards with a monthly cost): living wage, free school meals, rent controls, late-night licensing, adult retraining, rehabilitation, victim support, neighbourhood policing, small business rate relief and food bank grants. **Borrowing** (10-year loans), a monthly **approval rating** and local elections every four years (in sandbox, losing is a warning).
- **Fast-forward** mode for headless runs: journeys are timed rather than driven, so 20 years of the 54,000-person city take about 18 minutes. Slots of people who left long ago are reused, so memory doesn't grow.
- The demo town gains a Job Centre, hostel, food bank, magistrates' court, probation office, CCTV and a distribution park; the city adds a business park, crown court and prison.

**Phase 6 – life and polish**
- **Seasons and weather**: spring, summer, autumn and winter follow the calendar, and each day rolls a sky (sunny, cloudy, showers, rain, fog, snow, heatwave) that comes in spells. Rain and snow make people less keen to walk or cycle, slow the traffic a little and keep crowds away from outdoor events; sunny days lift the mood. On screen the light greys over, rain and snow fall round the camera, fog closes in, snow settles on roofs and fields (roads stay clear), and the trees turn orange in autumn.
- **Sport**: a park, playing fields, a leisure centre (with a free swimming policy for children and pensioners) and a football ground. Residents go and play, which keeps them healthier and happier. Regulars form local clubs (Sunday league football, cricket, running and swimming), and the Sunday league results are in the paper.
- **Millbrook Town FC**: build the ground and the club starts the next August in a 24-team league, playing home and away on Saturdays and Tuesday evenings. Fans walk and drive to home games, away fans come by coach, and the pubs and takeaways near the ground do well. Results move the town's mood. Finish in the top two to go up, as long as the ground is big enough: add stands (five stages, 2,500 to 34,000 seats) from the Town life panel. The ground grows on screen with each stand; there are floodlights, a crowd in the stands and players on the pitch on match days.
- **Events calendar**: the town holds its own weekly market, park runs, a summer fair, bonfire night, the Christmas lights switch-on, Remembrance Sunday and New Year's Eve. You can book a music festival, carnival parade, town 10k or concert, choosing the venue, size, stewards and police. Each event draws a crowd (residents and visitors), costs money to put on, brings in tickets and spending in nearby shops, and gets a rating: too many people for the venue, no stewards or trouble with no police all bring it down, and so does rain. Crowds, stages, stalls and bonfires appear on the venue.
- **Tourism**: an attraction score from landmarks, the hills and the river, heritage, shops and cafés, nightlife, events and reviews (less for crime and pollution). Day-trippers arrive by car and coach, hotel guests stay over and spend more, and a tourist tax policy brings in a little more. Museum, hotel and visitor centre buildings.
- **The Millbrook Gazette**: a paper every Monday morning with the week's news, the figures, sport, what's on, visitors, the weather and letters from residents.
- **Advisers**: your officers check the town every morning and list what needs doing (no power or water, full schools, waiting lists, homelessness, traffic jams, unstaffed events, the budget…), most urgent first, with a fix and a **Show** button that takes you there.
- **Tutorial**: eleven steps from an empty valley to a working small town, each finishing by itself when you've done it.
- **Sound**: made as the game plays, with no sound files: the hum of traffic under the camera, wind, rain, birdsong on fine mornings, the football crowd, sirens on blue-light runs, a quiet music bed, and clicks and thuds for the tools.
- **Balancing**: social care, libraries and the town hall cost more per resident as the town grows (£2 a month plus £2 for each thousand people, levelling off at 50,000), so a big city no longer piles up money. New games start with £12m. The **finance officer** (a button on the Council budget page) can keep the books near balance for you by nudging council tax 5% at a time.
- Saves are version 7; saves from Phases 2 to 6 still load. Older saves have no signs, lane control or crossings, so their junctions work as they always did. Roundabout lanes, lights and arrows fit in the same version 7 save, so saves made before roundabout control load with plain roundabouts.

## Playing a new town (the playability update)

**Building**
- **Street layouts.** A zone no longer needs its roads laid first. Draw the outline and the game fits a grid of streets with back-to-back rows, or closes off the nearest road, joins them to the roads around it and fills them with lots. The preview shows every street, lot and cost, and turns with the layout you pick.
- **Zone along a road.** Click a road to line it with homes, shops, offices or industry on one side or both.
- **Redevelopment.** With *Clear what's in the way* on, zoning over old buildings buys them out and rebuilds; the price is in the preview.
- **Undo** for roads, zones and service buildings. Demolition and redevelopment can't be undone, so they ask first.

**A town that grows for a reason**
- **Demand** for homes, shops, offices and industry is worked out every morning from the people who live there: shops follow customers, offices follow people with A-levels who need work, factories follow everyone else looking. The bars in the top bar say why when you hover over them, and an empty plot says what it is waiting for.
- **Money moves every day** instead of in one lump at the month end. The month's accounts still add up to the penny.
- **Milestones.** A game from the empty valley passes nine sizes, from hamlet (100 people) to city (50,000), each with a one-off growth grant. Nothing is locked. A small support grant helps the council while the town is under 10,000 people.
- **Small-town services**: a National Grid link (power without a wind turbine and a substation), a solar farm, a reed-bed sewage works and a 320-place community high school, so a village doesn't have to pay for city-sized buildings.
- **Skip ahead** (`.`): jump days, weeks or months. Journeys are timed instead of driven while it runs.

**Looks**
- New interface with one set of panels, icons and type (Inter), scaled to fit the window.
- Hedged fields with crops in rows, copses and riverside trees; ground, brick, slate, tarmac, glass and water each have their own surface; scenery carries on past the edge of the map and fades into the haze.
- Warmer sun, softer shade, glowing windows and lamps at night, and the same colours on every graphics card.

Saves are now version 9. Older saves still load; they carry on without milestones.

## Road building

- **Snapping.** The start and end of a road snap to **road ends** (white ring, grabbed from about twice as far as anything else), **junctions** (amber ring) and **onto roads** (a T-junction). A point within a few metres of a junction joins the junction instead of leaving a sliver of road. Snapping reaches about 14 pixels at any zoom.
- **Guides.** Drawing from a road end, the cursor locks onto blue guide lines straight on, at 90° and at 45°; drawing towards a road, the end snaps to the square T-junction. `Shift` snaps every angle to 15° (measured from the road you started on) and lengths to whole metres.
- **Smooth curves.** In curved mode a road started at a road end bends away along that road's line, so the join has no kink (`Alt` frees it). Hovering over another road end then shows the one curve that meets both ends smoothly; one click builds it. After each piece the next one starts from its end, so a long road can be drawn in a chain.
- **Checks.** Junctions and crossings sharper than 20° are refused, with the reason shown under the cursor before you click.
- **Road types**: close, street, high street, A-road, dual carriageway, and new **country lane** (narrow, cheap, grass verges, no lights), **one-way street** (two lanes, flows the way you draw it, with arrows), **avenue** (two lanes each way with a tree-lined central reservation) and **industrial road** (wide lanes for lorries).
- **Kerbside**: unmarked (residents park outside), **parking bays** (2 m each side; anyone visiting within about 200 m parks there free when their destination's spaces are full), **pay & display** (the same, charging the council's parking tariff, with a machine on the pavement), **single yellow** (no parking 8:00–18:30) and **double yellow** (no parking at any time). Terraced homes park on the street outside, so on yellow lines they have to find a bay, a car park or a space round the corner. High streets and industrial roads come with double yellow lines.
- **Bike lanes**: a **painted lane** (1.5 m beside the traffic) or a kerbed **cycle track** (2 m between the kerb and the pavement, which can also run beside a dual carriageway). Cyclists ride in them, a fifth faster, and go a little out of their way to use them. Keen cyclists (about one in eight) ride anyway; as many again will cycle only where bike lanes cover a good share of the roads at both ends of their trip.
- **Upgrades** (`U`): change any road's type, kerbside or bike lanes in place, one road at a time or a whole street with `Shift`. One-way streets turn round with a second click. A wider road takes room from the pavements first (down to 1.2 m) and then shortens front gardens (leaving at least 0.6 m), so homes stay; the preview outlines the gardens that get shorter and shows in red any lot that would have to go, with the cost.
- Saves from before this update load with each road type's usual kerbside and no bike lanes.

## How roads join (UK hatch markings)

Roads now meet the way they do on British streets instead of overlapping at the ends:

- **Junctions are one paved shape.** Where three or more roads meet, or a road bends at a node, the roads stop short and a single surface fills the junction, with **rounded kerb corners** and the pavement and kerbstones following them round. The radius suits the roads (about 3 m for closes, up to 6 m for main roads), and the outside of a bend is rounded too.
- **Sharp forks** (under about 55°) get a **hatched gore**: the lane edges meet, the area between them is hatched and ends at a kerbed nose about 4 m wide, instead of a thin spike of pavement.
- **Roads that change width taper.** Joining an A-road to a street, or a close to a street, the wider road narrows smoothly. Where lanes end (a dual carriageway or avenue joining a road with one lane each way) the lost lanes are **closed off by hatching in the middle**, which then narrows with the road. The avenue's tree-lined island ends where the hatching starts.
- **Ghost islands.** At a T junction on an A-road or dual carriageway, the main road gets a **hatched central area** either side of the side road, the classic UK "ghost island" that shelters drivers waiting to turn right.
- **Roundabout splitters.** Each two-way road into a roundabout gets a **hatched splitter** between the traffic going in and coming out, widest at the give-way line.
- **Which hatching.** Diagonal stripes (TSRGD diagram 1040) are used where the traffic either side goes opposite ways. **Chevrons** (diagram 1040.4) are used where it goes the same way, such as the fork where a one-way street splits in two or two one-way streets merge; the chevrons point the way the traffic goes.

This is drawing only: traffic, junction boxes and saves are exactly as before, so every save loads and the phase gates are unaffected. The shapes are worked out in `src/Millbrook.Sim/Roads/RoadJoins.cs` (tested in `RoadJoinTests`) and drawn by `RoadView`. `godot --path . -- --hatchshots=DIR` builds a showcase of every kind of join on an empty map and takes screenshots.

## Junctions and crossings

Open the **Junctions** tool (`J`) and click any junction where three or more roads meet. The roads into it are outlined in colours that match the panel.

- **Traffic lights on or off.** Any junction can have lights put in (£12,000) or taken out. Without lights it runs on signs and road markings. **Reset** hands it back to the game (lights where two main roads cross, give way elsewhere). With lights you can set how long each green lasts, from 8 to 60 seconds.
- **Signs.** Each road into a junction can be left on automatic (bigger roads go first), made the **priority** road, or given a **give way** or **stop** sign (£300). Give way means waiting for a gap of about 3.5 seconds in the traffic that has priority. At a stop sign every car comes to rest at the line first, even on an empty road. The stop line, give-way dashes and the sign on its pole are drawn to match.
- **Lane control.** For each lane into the junction, switch left, straight on and right on or off. That makes a right-turn-only lane, two lanes turning left, or a banned turn (switch a turn off in every lane and routes stop using it). Arrows are painted in the lanes. Drivers change lane in good time.
- **Crossings.** A **zebra** (£4,000: stripes and flashing beacons) makes drivers stop for anyone crossing or about to step out. A **push-button crossing** (£15,000) makes walkers wait for the green man, and gives traffic at least 15 seconds between. At traffic lights a push-button crossing becomes a stage of the lights when all traffic is held. Crossings go on any arm of a junction (from the panel), or anywhere along a road with the crossing buttons, which cuts the road in two at that point.
- **Roundabouts.** Click a roundabout (its ring or island) with the Junctions tool:
  - **Lanes round the ring**: one lane (as built) or **two lanes** (£240 a metre of ring; the island and the ends of the roads in give way to the wider road, and the ring needs a radius of at least 12 m). With two lanes every lane of a road in joins the ring: the kerbside lane takes the outer lane, the others the inner lane, and both lanes may leave at any exit (spiral markings).
  - **Lane arrows on each road in**, by exit: left, ahead and right (anything past straight on, including all the way round). Drivers move into the lane for their exit before the give-way line. With no arrows set, the kerbside lane is for left and ahead and the offside lane for ahead and right. Every exit must keep at least one lane, so arrows sort traffic rather than ban turns. On a one-lane ring, painting arrows on a two-lane road in lets both lanes join the ring.
  - **Traffic lights** (£6,000 an entry): each entry takes turns with the traffic already on the ring just before it, with stop lines on the ring too. The green time (8–60 s) applies at every entry. A push-button crossing on an arm becomes a stage of those lights. **Give way** takes them out; **Reset** clears the lights and the arrows (the ring keeps its lanes and the crossings stay).
  - **Crossings** on the roads in: a zebra or push-button crossing on any arm, from the panel or with the crossing buttons near the roundabout. Not on the ring itself.
  - Roundabouts you don't touch work exactly as before.
- **Walkers** now go round the corners of a junction and cross each road kerb to kerb, instead of cutting through the middle. They pick the side of each street that means the least crossing, and they go a little out of their way to use a zebra or push-button crossing rather than cross a main road without one.

## The railway (Phase 7)

Open the **Railway** tool (`Y`). It has five modes.

- **Track** (£3,200 a metre, £12,200 on a viaduct over water). Click where it starts and where it ends. It is always double track, drawn like a road but with gentle curves only (radius 140 m or more) and gentle slopes. Start or finish on track that is already there and the new piece leaves along its line, which is how you carry a line on and how you make a junction or a branch. The preview is green with the length and cost, or red with the reason it can't be built. Roads the track crosses get a **level crossing** with barriers and flashing lights. Take the track to the edge of the map and it joins the **main line** to the rest of the country.
- **Station** (£2.5m). Click beside a straight or gently curved stretch. You get two 170 m platforms (long enough for eight carriages), canopies, a footbridge and a station building on the side you clicked, with a path to the nearest road. People walk to a station from up to 800 m; buses, trams and taxi ranks nearby bring more, and the journey planner mixes train, bus and tram in one trip.
- **Depot** (£6m). Sidings and a shed for six trains. Trains come out of it in the morning and go back at night.
- **New train line.** Click stations in the order the trains call. The yellow markers at the edge of the map are the main line: start or end a line there and its trains run off the map and come back. In **Lines and timetables** (`L`) a train line has the same settings as a bus line (trains, how often at peak, off-peak, evening and Sunday, fare, colour) plus **carriages**: 3 to 8, 100 passengers each, so 300 to 800 a train.
- **Remove** lifts a stretch of track, a station or a depot.

How it runs:

- **Signals.** The line is cut into blocks of about 320 m and a junction is a block of its own. Only one train is ever in a block; a train brakes to a stand at a red signal and goes when the block ahead clears. Signal lamps show red or green. Trains keep to the left-hand line and change ends at a terminus.
- **Level crossings.** The barriers come down about half a minute before a train arrives and go up once it has passed. Cars, buses and lorries queue at them.
- **Trains from outside.** Once a running train line reaches the edge of the map, some of the city's **tourists** (45%), **commuters** into the city (40%) and residents with **jobs elsewhere** (30%) travel by train instead of by road. Away fans and festival crowds come by train too, and a rail link lifts the town's draw for visitors by a quarter. They pay 2.5 times the line's fare (a longer journey). The main-line marker shows how many are waiting to come in.
- **Money.** Each carriage costs £4,000 a month to lease and 30p a minute to run. Track costs £1.20 a metre a month, a station £12,000 and a depot £30,000 (staff and maintenance). Fares go to the council like bus fares.
- The **demo town** and **demo city** come with a railway: a main line across the map with stations, a branch, a depot and two train lines.
- Saves from before this update load with no railway (save format 8).

## Building polish

- **Zone outlines** snap to junctions and road ends (amber ring), the corners of zones and lots already there (so plots next door share a corner and leave no gap), the middle of a road, and blue guide lines square to the last edge or to the road you started from. Coming back to a road, the point squares itself off the last one. Clicking the first point again closes the plot.
- **Footpaths** snap to the ends of other paths and to the pavement of the nearest road.
- **Service buildings** slide along the road to the nearest spot that fits when a neighbour or a side road is in the way, so they sit right next door instead of being refused.
- **Bulldozer**: roads can be picked anywhere on their surface, and from a little further away when zoomed out.

## Tests

Run from the repo root (no NuGet packages needed):

```
dotnet run -c Release --project tests/Millbrook.Tests            # fast tests
dotnet run -c Release --project tests/Millbrook.Tests -- --slow  # plus the phase gates
dotnet run -c Release --project tests/Millbrook.Tests -- services-report 60   # day-by-day services report
dotnet run -c Release --project tests/Millbrook.Tests -- transport-report 1 city quiet   # hour-by-hour travel in the 50k city
dotnet run -c Release --project tests/Millbrook.Tests -- new-town 24                        # plays a new game for 24 months, a line a month
dotnet run -c Release --project tests/Millbrook.Tests -- economy-report 240 city          # month-by-month economy, fast-forward (add 'real' to drive every trip)
```

Results from this build:

| Gate | Result |
| --- | --- |
| Phase 1: 2,000 cars flow without gridlock | 2,000 cars at once for a game hour, 9,553 trips done, none gave up |
| Phase 2: 10,000 sims commute and the town grows | 10,326 people; on day 2, 7,101 of 7,101 workers reached work, 52 late, 0.2% of car trips failed |
| Phase 3: a sim is born, schooled, employed, treated and buried | Born at Millbrook General Hospital → primary school → GCSEs → A-levels → office job → GP → hospital → treated → cremated (the test fast-forwards birthdays) |
| Phase 4: 50,000 sims through the rush hour | 54,194 people; 05:30–10:00 averages 0.07 ms of simulation per tick (p99 0.3 ms), so even at ×240 the simulation takes about 0.6 ms of a 16.7 ms frame. All 25,333 workers got to work, 5% late, 8 car trips failed; 4,190 bus and tram boardings, 41 riders gave up waiting |
| Phase 5: a 20-year headless run stays stable | The 54,197-person city ran 20 game years in fast-forward (19 min), with a save and load at year 10. Each year every reading stayed in range: population 56k–68k (it levels off at about 68k), unemployment 14% falling to 7%, 95–99% of businesses trading (271 closures, 263 re-lets), 23–350 people homeless, crime 32–44 per 1,000 a year with 12–13% solved, happiness 59–60, approval 46–57, wages and rents within bounds. Memory 48 → 57 MB over years 2–9 and 60 → 70 MB over years 11–20 (about 1 KB per resident), with 16,126 person slots reused |
| Phase 6: life stays balanced for 20 years (version 1 release candidate) | The 54,197-person city with its leisure quarter, football club, events and visitors ran 20 game years (24 min) with a save and load at year 10, the finance officer on. Funds stayed between £3.2m and £60.5m (they ended at over £1bn before balancing); the council made £1–8 a resident a month, council tax stayed at 85–95%, happiness 64–70, approval 50–60. Population 56k–68k. The club played 21 seasons (it tops its league but can't go up until stands are added), 2,128 events were held, the attraction score rose from 54 to 66–69 and visitors from about 5,000 to 7,500–11,500 a month. The Phase 5 gate (no finance officer) still passes, ending at £107m |
| Phase 7: the railway carries the city | The 54,197-person city gets a railway from the demo builder (2.1 km of main line edge to edge, a 0.9 km branch, 5 stations, a depot, 2 level crossings, two train lines). Four full days are driven tick by tick with a save and load after the first, then a year in fast-forward. No two trains were ever in one block. Residents' train trips grew from 106 on day 1 to 856 on day 4, and about 100–200 people a day came in from outside and went home again; both lines ran 100% on time; drivers were held at level crossings about 250–330 times a day and work attendance stayed at 100%. After the year the council's funds had gone from £1.9m to £14.0m, with 113,562 arrivals by train and railway upkeep of £93,550 a month |
| A new game: twenty months from the empty valley | A sensible player's town passes 1,000 people, never runs out of money, earns its first milestones and covers its running costs (`NewTownTests`, about 6 seconds) |
| Phase 3: the town's services keep up for 120 days (with a save and load halfway) | 100% school and work attendance, GP waits under half a day, fire 3.4 / police 3.9 / ambulance 3.8 min average response, all funerals kept up, power and water everywhere, council in surplus |

**Frame rate.** The 60 fps half of the gate needs a real graphics card, so there is a benchmark that builds the 50k city, runs it to the rush hour and measures every frame at ×10 and ×60:

```
godot --path . -- --benchmark=benchmark.txt --quit
```

In this cloud workspace (software rendering, no GPU) it runs at 7.5 fps, but the CPU side of each frame is only about 2 ms of simulation plus 1.6 ms of scene updates at ×60, so the rest is drawing. Run it on your PC to check the 60 fps target.

`godot --headless --path . -- --uitest` plays the first few minutes of a new game with the real tools and menus in about ten seconds (roads, undo, zoning, services, skipping ahead, saving, loading, demolition, every panel) and fails if anything goes wrong. `--showcase=DIR` builds a small market town and photographs it at several times of day.

There is also an in-game end-to-end check that builds the town, drives every tool, saves, loads and takes screenshots:

```
godot --path . -- --autotest=/path/for/screenshots
```

The Phase 6 play-through starts a new game with the tutorial and follows every step with the player's own money, then goes to a match in the demo town, books a festival, reads the advisers and the Gazette, shows each kind of weather and the seasons, saves, loads and runs flat out. It writes a screenshot per step and fails if anything goes wrong:

```
godot --path . -- --playtest=/path/for/screenshots
godot --path . -- --demo --weather=snow --shot=snow.png --zoom=2      # one screenshot in any weather (sunny, cloudy, showers, rain, fog, snow, heatwave)
godot --path . -- --junctionshots=/path/for/screenshots              # junction control, crossings in use, the junction tool and zone snapping
godot --path . -- --railshots=/path/for/screenshots [--big]          # the railway: stations, trains, a level crossing, the depot and the railway tool
godot --path . -- --roundaboutshots=/path/for/screenshots            # a two-lane signalled roundabout, zebras on a one-lane one, the roundabout panel
godot --path . -- --hatchshots=/path/for/screenshots                 # how roads join: kerb corners, tapers, ghost islands, splitters, gores and chevrons
```

## Art style (clean look)

The game is drawn in a clean, modern style: soft sunlight with shadows, ambient occlusion, a sky that turns from dawn to dusk to night, and nothing pixelated. Every building is generated from a seed, so no two look the same.

- **Homes** (`scripts/Render/Homes.cs`): terraces share brick and slate along the row and semis share a roof across the pair, then each house picks its own door colour, windows (sash, casement, Georgian or modern uPVC), bay, porch, chimney, roof light, solar panels or satellite dish. Detached houses can be gabled, hipped or have a front wing and garage. Gardens get patios, fences, sheds and wheelie bins; front boundaries are hedges, walls, railings or open.
- **Work** (`scripts/Render/Work.cs`): shopfronts in each business's colours with fascias, awnings and things outside (café tables, florist's crates, pub signs, a pharmacy cross), and a "to let" look when a shop closes. Offices, glass office towers, factories that show their trade (silos, chimneys, timber) and warehouses with loading docks.
- **Council buildings** (`scripts/Render/Civic.cs` and `ServiceView.cs`): all 32 are built from the same kit, with framed windows, entrance canopies, appliance-bay shutters, totem signs and proper depot sheds.
- **Streets**: kerbs, lamp posts every 32 m that light the road at night, stop lines at traffic lights, give-way lines where a smaller road meets a bigger one, glass bus shelters, flames and smoke on fires, bin bags when collections are missed, and scaffolding with boards and netting on building sites.
- **Models made in Blender**: cars (hatchback, saloon, estate, SUV, MPV), the fire engine, police car, ambulance, hearse, bin lorry, single and double-decker buses, two-car trams, black cabs, minicabs, vans, lorries, 12 kinds of people (adults, children, teens, older people, pupils in their school's colours, and police, paramedics, fire crews, nurses and bin crews in uniform), five kinds of tree and street furniture.

The Blender models are generated by a script, so they can be changed and rebuilt:

```
pip install bpy            # Blender as a Python module (Python 3.13)
python art/blender/build_assets.py              # writes assets/models/*.glb
python art/blender/build_assets.py -- cars      # one group only
```

Godot imports the `.glb` files; the game flattens each model into vertex colours, where a material's name says which parts take the car's paint, the person's clothes, skin or hair, or glow at night.

To take the art screenshots (a town at the morning rush, each building type, evening and night):

```
godot --path . -- --artshots=/path/for/screenshots [--only=06_,svc_]
```

To take the road building screenshots (every road type, bays and yellow lines, bike lanes, the snapping and upgrade previews):

```
godot --path . -- --roadshots=/path/for/screenshots
```

## Layout

```
src/Millbrook.Sim/    simulation (no Godot): Core, World, Roads, Nav, Traffic, Zoning, People, Services, Transport, Economy, Leisure (weather, sport, football, events, tourism, Gazette, advisers, tutorial), Rail (track, signals, trains, main line), Save, StartingMap, DemoTown, DemoRail
tests/Millbrook.Tests tiny test runner, unit tests and phase gates
project.godot         Godot project (top folder): Millbrook.csproj, scenes, scripts/Render, scripts/Tools, scripts/Ui, scripts/Audio, scripts/Testing, shaders
```

## Known limits (planned for after version 1)

- Undo goes back through building only. Demolition, redevelopment, upgrades and junction changes can't be undone.
- Street layouts are straight grids and closes. They don't yet follow curved roads or steep hills, and lots are left out where the ground doesn't suit.
- The scenery past the edge of the map is a picture: nothing can be built there and traffic vanishes at the edge.

- Railway: people who come in from outside by train are counted at the station, not drawn walking through the town, and railway staff are a monthly cost, not jobs for residents. A small town with no tourists and no commuters gets no outside passengers; the demo town's railway is quiet for that reason.
- Railway: on the first day after a line opens nobody from outside travels (they are booked each morning). Residents take a few days to switch to the train.
- Railway: the track crosses roads on the level only. There are no bridges over roads or under them, no tunnels, and track can't cross other track except at a junction. Viaducts are for water.
- Railway: a train that ends its run at a station on a through line stands in the platform while it changes ends, which holds up the train behind. End a line at the end of the track, or run it off the map.
- Railway: laying or lifting track sends every train back to the depot while the timetables are redrawn. All track is double, there are no sidings other than the depot's, and no freight trains.
- Railway: on hilly ground the land is cut and banked up bluntly along the track, which leaves bare slopes. A road is ramped to meet the track at a level crossing. Barriers are a single arm on each side.
- Railway: the demo town's own train fares don't cover the lease of its trains; the city's main line pays its way through outside passengers. Trains mid-journey when you save start again from the depot on load.

- Events don't close roads: a carnival parade is a crowd in the market square, not a procession down the high street.
- Football is one club in a fictional pyramid; other teams exist only as names and results. Concerts and festivals are drawn as a crowd, a stage and lights, not as performers.
- Weather is one sky for the whole map each day (showers come and go by the hour). Snow doesn't block roads, and there's no flooding.
- Sound is generated as the game plays and is simple by design (no sound files); the music is a soft chord loop.
- The tutorial follows what you build, but it doesn't point at the screen or stop you doing other things.
- Visitors' cars and coaches drive in from the map edge and back the same day or after their stay; hotel guests aren't drawn walking about the town.

- Ageing runs in real time, so a lifetime takes many game years; the life-journey test skips ahead by changing birthdays.
- Saves from Phase 2 still load (version 1); they start with no service buildings. Phase 4 saves (version 3) load with a fresh economy: businesses, tenures and land values are set up on loading.
- Commuters into the city and residents working outside it are counted, not driven. Factories' raw materials are bought from outside without lorries. There is one kind of goods (crates).
- Business rent goes to landlords outside the city; the state pension is paid by central government. Losing an election is a warning only (sandbox).
- Fast-forward (used by the 20-year test) times journeys instead of driving them; the game uses it while you skip ahead, so the traffic you see afterwards starts afresh.
- Community service tidies the streets (less litter) but the work parties aren't drawn yet.
- No bus lanes, park and ride or bus stations yet.
- Roads: parking bays, yellow lines and bike lanes are always on both sides of a road. Bike lanes stop at junctions. Cyclists ride beside the traffic but cars don't slow for them.
- Roads: which bays are taken isn't saved, so after loading the bays start empty and fill again as people drive.
- Roads: an upgrade that widens a road along terraced houses can still clear them when the room runs out (terraces have short front gardens); the preview shows those lots in red before you click.
- Walkers don't bump into each other. They book each crossing when they set off, so someone whose trip is cancelled part-way can leave a zebra "busy" for a few seconds with nobody on it.
- Crossings: drivers wait before the junction for a crossing on the road they are turning into, rather than in the middle of it. A driver held more than 45 seconds at a very busy zebra edges through. Cyclists don't use crossings.
- Crossings: putting one part-way along a road cuts the road there, and the cut stays if the crossing is removed. Removing a road that a crossing or sign was on removes them too.
- Roundabouts: there are no signs on the roads in (they always give way to the right), and lane arrows choose exits by direction (left, ahead, right) rather than by exit number. A ring is one lane or two all the way round. On a signalled roundabout each entry runs its own two-stage cycle, not coordinated with the next entry, so ring traffic can meet a red soon after a green. Drivers who can't get into their lane within 20 seconds go from the lane they're in.
- Roundabouts: arrows are painted only where they apply (two lanes round, or arrows you've set); a road in that is too short shows none.
- Road joins: the hatching is paint only. Drivers don't use a ghost island as a right-turn lane, and lanes next to hatching keep their full width in the simulation.
- Road joins: roundabout entries keep their old square join with the ring (no flared kerbs yet), and level crossings and dead ends are drawn as before. A taper is drawn only where two roads meet end to end in a straight line; at a junction, roads of different widths meet the junction's paved shape as they are.
- Road joins: in a very tight spot (a short road between two junctions) the kerb corners get a smaller radius so they still fit, and may look square.
- Junctions: signs are drawn as plain shapes without lettering. There is no yellow box and no part-time or filter-arrow signals; lights give each pair of opposite roads a turn.
- Junctions: lane control is kept only while the road has the same number of lanes; upgrading it to a different type puts the lanes back to automatic.
- The pedestrian signal shows red or green to traffic only (no separate green man lamp yet).
- Anyone mid-journey when you save (including bus and tram riders) arrives instantly on load; buses and trams start again from their depots.
- Cars on the road when you save arrive instantly on load.
- Sims are stored as classes for now; moving them to struct arrays is an optimisation for later if needed.
- Art: a detached house's front wing leaves a small gap where it meets the main roof, seen from behind.
- Art: lamp light pools are flat discs, so on a steep hill part of a pool can dip under the road.
- Art: traffic lights show one lamp (red or green) rather than a full three-aspect head.
- Speeds are time-lapse: cars drive at real speeds and the clock runs at real time, so ×60 makes them move very fast on screen.
