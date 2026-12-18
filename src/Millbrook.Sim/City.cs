using System.Numerics;
using Millbrook.Core;
using Millbrook.Economy;
using Millbrook.Nav;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Transport;
using Millbrook.World;
using Millbrook.Zoning;

namespace Millbrook;

public sealed class CitySettings
{
    public ulong Seed = 20311;
    public int MapCells = 512;
    public float CellSize = 4f;
    /// <summary>Builds and fills lots instantly (for tests and the demo town).</summary>
    public bool FastGrowth;
    public bool FreeBuilding;
}

/// <summary>
/// The whole simulation. Tools call the command methods; the game calls Tick() as often as the
/// chosen speed needs. Nothing in here knows about Godot.
/// </summary>
public sealed class City
{
    public const float Dt = 0.5f; // seconds of game time per tick

    public readonly CitySettings Settings;
    public readonly Rng Rng;
    public readonly GameClock Clock = new();
    public Terrain Terrain;
    public RoadNetwork Roads;
    public readonly LaneGraph Lanes = new();
    public readonly Router Router = new();
    public readonly TrafficSim Traffic = new();
    public ZoneManager Zones;
    public Population Pop;
    public readonly Council Council = new();
    public ServiceManager Services;
    public Education Education;
    public Health Health;
    public Emergency Emergency;
    public DeathCare DeathCare;
    public Utilities Utilities;
    public Life Life;
    public WalkNetwork Walk;
    public TransitSystem Transit;
    public TaxiSystem Taxis;
    public Parking Parking;
    public Travel Travel;
    public TerrainGenerator.Result Map;
    public string LastMessage;
    public readonly List<(double time, string text)> NewsLog = new();

    int _lastMinute, _lastHour, _lastDay;
    public double Demand = 0.3; // residential pull, 0..1

    public City(CitySettings settings = null, bool generateTerrain = true)
    {
        Settings = settings ?? new CitySettings();
        Rng = new Rng(Settings.Seed);
        if (generateTerrain)
        {
            Map = TerrainGenerator.Generate(Settings.Seed, Settings.MapCells, Settings.CellSize);
            Init(Map.Terrain);
        }
    }

    public void Init(Terrain terrain)
    {
        Terrain = terrain;
        Roads = new RoadNetwork(Terrain);
        Zones = new ZoneManager(Roads, Terrain);
        Pop = new Population(this);
        Services = new ServiceManager(this);
        Education = new Education(this);
        Health = new Health(this);
        Emergency = new Emergency(this);
        DeathCare = new DeathCare(this);
        Utilities = new Utilities(this);
        Life = new Life(this);
        Walk = new WalkNetwork(this);
        Transit = new TransitSystem(this);
        Taxis = new TaxiSystem(this);
        Parking = new Parking(this);
        Travel = new Travel(this);
        Travel.Attach();
        Roads.SegmentSplit += Transit.OnSegmentSplit;
        Traffic.TripEnded += (trip, ok) =>
        {
            if (trip >= 0) Travel.OnCarEnded(trip, ok);
            else if (-(long)trip >= TaxiSystem.TripBase) Taxis.OnVehicleLost(-trip - TaxiSystem.TripBase);
            else if (-(long)trip >= TransitSystem.TripBase) Transit.OnVehicleLost(-trip - TransitSystem.TripBase);
            else Services.OnVehicleEnded(-trip, ok);
        };
        Traffic.Reached += v =>
        {
            if (-(long)v.TripId >= TaxiSystem.TripBase) Taxis.OnReached(v);
            else if (-(long)v.TripId >= TransitSystem.TripBase) Transit.OnReached(v);
        };
        _lastMinute = Clock.Minute; _lastHour = Clock.HourOfDay; _lastDay = Clock.Day;
        RefreshNetwork();
    }

    internal void SyncClockMarkers() { _lastMinute = Clock.Minute; _lastHour = Clock.HourOfDay; _lastDay = Clock.Day; Pop.Today.Day = Clock.Day; }

    /// <summary>Rebuilds lanes, routing and traffic after any road change.</summary>
    public void RefreshNetwork()
    {
        if (Lanes.NetworkVersion == Roads.Version) return;
        Traffic.PrepareForRebuild();
        Lanes.Build(Roads);
        Router.Build(Roads, Lanes);
        Traffic.Attach(Roads, Lanes, Router);
    }

    // ---------------------------------------------------------------- commands

    public float RoadCost(Vector2 a, Vector2? c, Vector2 b, int type)
    {
        var curve = c.HasValue ? CubicBezier.Quadratic(a, c.Value, b) : CubicBezier.Line(a, b);
        return curve.ApproxLength() * RoadType.Get(type).CostPerMetre;
    }

    public bool BuildRoad(Vector2 a, Vector2? ctrl, Vector2 b, int type)
    {
        float cost = RoadCost(a, ctrl, b, type);
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = "Not enough money"; return false; }
        var made = Roads.AddRoad(a, ctrl, b, type, out var err);
        if (made.Count == 0) { LastMessage = err ?? "Can't build there"; return false; }
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        AfterRoadChange();
        LastMessage = $"Built {RoadType.Get(type).Name.ToLower()} (£{cost:N0})";
        return true;
    }

    public bool BuildRoundabout(Vector2 c, float radius)
    {
        float cost = MathF.Tau * radius * RoadType.Get(RoadType.RoundaboutRing).CostPerMetre;
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = "Not enough money"; return false; }
        int id = Roads.BuildRoundabout(c, radius, out var err);
        if (id < 0) { LastMessage = err; return false; }
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        AfterRoadChange();
        LastMessage = $"Built roundabout (£{cost:N0})";
        return true;
    }

    public void RemoveRoad(int segId)
    {
        Roads.RemoveSegment(segId);
        AfterRoadChange();
    }

    void AfterRoadChange()
    {
        RefreshNetwork();
        foreach (var lotId in Zones.LotsInConflict()) DemolishLot(lotId);
    }

    public ZonePlan PreviewZone(IReadOnlyList<Vector2> poly, ZoneType type, Style style, Tenure tenure)
        => Zones.Plan(poly, type, style, tenure);

    /// <summary>Confirms a zone: builds its access roads, lays out lots and, for private land, sells them.</summary>
    public Zone CreateZone(IReadOnlyList<Vector2> poly, ZoneType type, Style style, Tenure tenure)
    {
        var plan = Zones.Plan(poly, type, style, tenure);
        if (plan.Error != null) { LastMessage = plan.Error; return null; }
        if (!Settings.FreeBuilding && !Council.CanAfford(plan.RoadCost)) { LastMessage = "Not enough money for the new roads"; return null; }
        int roadType = type == ZoneType.Industrial ? RoadType.Street : RoadType.Close;
        foreach (var (a, c, b) in plan.NewRoads)
            Roads.AddRoad(a, c, b, roadType, out _);
        if (!Settings.FreeBuilding) Council.SpendOnRoads(plan.RoadCost);
        RefreshNetwork();
        var zone = Zones.Create(poly, type, style, tenure, Clock.Day);
        if (zone.SaleIncome > 0) Council.SellLots(zone.SaleIncome);
        LastMessage = zone.Lots.Count == 0 ? "No lots fitted" :
            $"{zone.Lots.Count} lots zoned" + (zone.SaleIncome > 0 ? $", sold for £{zone.SaleIncome:N0}" : ", kept as council housing");
        if (Settings.FastGrowth) GrowNow();
        return zone;
    }

    public void DemolishLot(int lotId)
    {
        var lot = Zones.Lots[lotId];
        if (lot.Building >= 0) Empty(Zones.Buildings[lot.Building]);
        Zones.KillLot(lotId);
    }

    /// <summary>Everyone out: households leave town, workers lose their jobs, patients and pupils go home.</summary>
    void Empty(Building b)
    {
        foreach (var hh in b.Households.ToList()) Pop.MoveOut(Pop.Households[hh]);
        foreach (var w in b.Workers.ToList()) Pop.Fire(Pop.Persons[w]);
        if (!b.IsService) return;
        foreach (var p in Pop.Persons)
        {
            if (!p.Alive) continue;
            if (p.School == b.Id) Education.LeaveSchool(p);
            if (p.Gp == b.Id) p.Gp = -1;
            if (p.Location == b.Id && p.Activity is People.Activity.Hospital or People.Activity.CareHome)
            {
                Health.Forget(p);
                p.Activity = People.Activity.Home;
                p.Location = Pop.Households[p.Household].Home;
            }
        }
        Services.States.Remove(b.Id);
    }

    /// <summary>A building destroyed by fire: emptied and pegged out to be rebuilt.</summary>
    public void LoseBuilding(Building b)
    {
        Empty(b);
        b.Damage = 0;
        b.State = b.IsService ? BuildState.Building : BuildState.Planned;
        b.Progress = 0;
        Zones.Version++;
    }

    /// <summary>Running totals shown in the panels, as one array for the save file.</summary>
    internal int[] Counters
    {
        get => new[] { Emergency.Fires, Emergency.BuildingsLost, Emergency.Crimes, Emergency.CrimesSolved, Emergency.MedicalCalls, Emergency.MedicalDeaths,
                       Health.GpVisitsTotal, Health.AdmissionsTotal, Health.BirthsInHospital, Health.HomeBirths,
                       DeathCare.Burials, DeathCare.Cremations, DeathCare.OutOfTown,
                       Education.GcsesAwarded, Education.ALevelsAwarded, Education.DegreesAwarded, Education.ToUniversity,
                       Life.Retirements, Life.LeftHome, Life.CouplesFormed, Utilities.BagsCollected, Utilities.BinRounds };
        set
        {
            int i = 0;
            Emergency.Fires = value[i++]; Emergency.BuildingsLost = value[i++]; Emergency.Crimes = value[i++]; Emergency.CrimesSolved = value[i++]; Emergency.MedicalCalls = value[i++]; Emergency.MedicalDeaths = value[i++];
            Health.GpVisitsTotal = value[i++]; Health.AdmissionsTotal = value[i++]; Health.BirthsInHospital = value[i++]; Health.HomeBirths = value[i++];
            DeathCare.Burials = value[i++]; DeathCare.Cremations = value[i++]; DeathCare.OutOfTown = value[i++];
            Education.GcsesAwarded = value[i++]; Education.ALevelsAwarded = value[i++]; Education.DegreesAwarded = value[i++]; Education.ToUniversity = value[i++];
            Life.Retirements = value[i++]; Life.LeftHome = value[i++]; Life.CouplesFormed = value[i++]; Utilities.BagsCollected = value[i++]; Utilities.BinRounds = value[i++];
        }
    }

    /// <summary>Rebuilds service rolls and beds from the people after loading a save.</summary>
    internal void AfterLoad()
    {
        Services.AfterLoad(); Emergency.AfterLoad(); DeathCare.AfterLoad(); Utilities.AfterLoad();
        Travel.Clear(); Parking.Clear();
        foreach (var hh in Pop.Households) hh.CarCounted = false;
        foreach (var p in Pop.Persons)
        {
            if (!p.Alive) continue;
            if (p.Hospital >= 0 && Zones.Buildings[p.Hospital].Alive) Services.State(Zones.Buildings[p.Hospital]).Patients.Add(p.Id);
            if (p.Activity == People.Activity.CareHome && p.Location >= 0) Services.State(Zones.Buildings[p.Location]).Patients.Add(p.Id);
            p.GpQueued = false; p.WaitingList = false;
        }
        Utilities.Hourly(Clock.HourOfDay);
        Education.Daily(Clock.Day);
    }

    public void OnPersonLeaves(People.Person p)
    {
        Education.LeaveSchool(p);
        Health.Forget(p);
    }

    /// <summary>Builds a school, hospital, station, power station… next to the road nearest p.</summary>
    public Building PlaceService(ServiceType type, Vector2 p)
    {
        var b = Services.Place(type, p, out var err);
        var info = ServiceInfo.Get(type);
        LastMessage = b == null ? err : $"{info.Name} built (£{info.Cost:N0}); {info.Jobs} jobs to fill";
        if (b != null && Settings.FastGrowth) Pop.MatchJobs();
        return b;
    }

    // ---------------------------------------------------------------- transport commands

    public const float FootpathCostPerMetre = 60, TramTrackCostPerMetre = 1400, StopCost = 12_000, RankCost = 8_000;

    public Footpath BuildFootpath(Vector2 a, Vector2? ctrl, Vector2 b)
    {
        var curve = ctrl.HasValue ? CubicBezier.Quadratic(a, ctrl.Value, b) : CubicBezier.Line(a, b);
        float cost = curve.ApproxLength() * FootpathCostPerMetre;
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = "Not enough money"; return null; }
        var f = Walk.AddPath(a, ctrl, b, out var err);
        if (f == null) { LastMessage = err; return null; }
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        LastMessage = $"Footpath built (£{cost:N0})";
        return f;
    }

    /// <summary>Lays tram rails along the quickest road route between two points.</summary>
    public int LayTramTrack(Vector2 a, Vector2 b)
    {
        int sa = Roads.NearestSegment(a, 25, out float s0), sb = Roads.NearestSegment(b, 25, out float s1);
        if (sa < 0 || sb < 0) { LastMessage = "Start and end on a road"; return 0; }
        var route = Router.Route(sa, s0, sb, s1, out _);
        if (route == null) { LastMessage = "No road route between those points"; return 0; }
        // and back again: one-way roads (roundabouts) need rails for the return trip too
        var back = Router.Route(sb, s1, sa, s0, out _) ?? Array.Empty<int>();
        var segs = route.Concat(back).Select(LaneGraph.SegOf).Distinct().Where(x => !Roads.Segments[x].Tram).ToList();
        if (Roads.Segments[sa].Type == RoadType.RoundaboutRing || segs.Any(x => Roads.Segments[x].Type == RoadType.DualCarriageway))
        { LastMessage = "Trams can't run on dual carriageways"; return 0; }
        float cost = segs.Sum(x => Roads.Segments[x].Length) * TramTrackCostPerMetre;
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = $"Not enough money (£{cost:N0})"; return 0; }
        foreach (var x in segs) Roads.Segments[x].Tram = true;
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        Transit.Version++;
        LastMessage = segs.Count == 0 ? "Already has rails" : $"Laid {segs.Sum(x => Roads.Segments[x].Length):N0} m of tram track (£{cost:N0})";
        return segs.Count;
    }

    public void RemoveTramTrack(int seg)
    {
        if (seg < 0 || !Roads.Segments[seg].Tram) return;
        Roads.Segments[seg].Tram = false;
        foreach (var st in Transit.Stops.Where(x => x.Alive && x.Kind == StopKind.Tram && x.Seg == seg).ToList()) Transit.RemoveStop(st.Id);
        Transit.Version++;
    }

    public Stop BuildStop(Vector2 p, StopKind kind)
    {
        float cost = kind == StopKind.TaxiRank ? RankCost : StopCost;
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = "Not enough money"; return null; }
        var st = Transit.AddStop(p, kind, out var err);
        if (st == null) { LastMessage = err; return null; }
        if (!Settings.FreeBuilding) Council.SpendOnService(cost);
        LastMessage = $"{(kind == StopKind.TaxiRank ? "Taxi rank" : kind == StopKind.Tram ? "Tram stop" : "Bus stop")} \"{st.Name}\" built";
        return st;
    }

    public Line CreateLine(TransitMode mode, IReadOnlyList<int> stops, bool circular = false)
    {
        var want = mode == TransitMode.Tram ? StopKind.Tram : StopKind.Bus;
        if (stops.Count < 2) { LastMessage = "A line needs at least two stops"; return null; }
        if (stops.Any(s => !Transit.Stops[s].Alive || Transit.Stops[s].Kind != want)) { LastMessage = $"Use {(mode == TransitMode.Tram ? "tram" : "bus")} stops only"; return null; }
        var l = Transit.AddLine(mode, stops, circular);
        Transit.Tick(Clock.Seconds); // builds its timetable now
        LastMessage = l.Ok ? $"Line {l.Name} created: {l.Stops.Count} stops, round trip {l.CycleSeconds / 60:F0} min, {l.SuggestedVehicles} vehicles suggested"
                           : $"Line {l.Name} created but not running: {l.Problem}";
        return l;
    }

    public void News(string text)
    {
        NewsLog.Add((Clock.Seconds, text));
        if (NewsLog.Count > 120) NewsLog.RemoveAt(0);
    }

    // ---------------------------------------------------------------- names

    static readonly string[] Streets = { "Canal Row", "Mill Lane", "Station Road", "Church Street", "Victoria Road", "Albert Street", "Moor Lane", "Brook Street", "Peel Road", "Cotton Street", "Chapel Street", "Park Avenue", "Bridge Road", "Weaver Close", "Heather Way", "Hollins Road", "Spinners Way", "Clough Lane" };
    public string StreetName(int seg) => Streets[Rng.Hash(seg / 3) % Streets.Length];

    static readonly string[] Places = { "Victoria", "Heather", "Moor", "Brook", "Hollins", "Clough", "Weaver", "Spinners", "Albert", "Chapel", "Peel", "Mill", "Canal", "Station", "Church", "Park" };

    /// <summary>A place name for a service building that no other building of the same type already uses.</summary>
    string ServicePlace(Building b, string preferred)
    {
        var used = new HashSet<string>();
        foreach (var o in Services.Built(b.Service))
        {
            if (o.Id >= b.Id) continue;
            used.Add(ServicePlace(o, StreetName(o.Seg).Split(' ')[0]));
        }
        if (!used.Contains(preferred)) return preferred;
        for (int i = 0; i < Places.Length; i++)
        {
            var c = Places[(int)((Rng.Hash(b.Id) + (ulong)i) % (ulong)Places.Length)];
            if (!used.Contains(c)) return c;
        }
        return preferred;
    }

    /// <summary>A readable name for any building ("14 Canal Row", "Moor Lane Primary School"…).</summary>
    public string Describe(Building b)
    {
        string street = StreetName(b.Seg);
        string place = street.Split(' ')[0];
        if (b.IsService) place = ServicePlace(b, place);
        if (b.IsService)
            return b.Service switch
            {
                ServiceType.PrimarySchool => $"{place} Primary School",
                ServiceType.SecondarySchool => $"{place} High School",
                ServiceType.College => "Millbrook Sixth Form College",
                ServiceType.GpSurgery => $"{place} Medical Centre",
                ServiceType.Hospital => "Millbrook General Hospital",
                ServiceType.CareHome => $"{place} House care home",
                ServiceType.FireStation => "Millbrook Fire Station",
                ServiceType.PoliceStation => "Millbrook Police Station",
                ServiceType.AmbulanceStation => "Millbrook Ambulance Station",
                ServiceType.FuneralDirector => $"{(new[] { "Holt", "Ashworth", "Pickup", "Greenhalgh" })[b.Seed % 4]} & Sons Funeral Directors",
                ServiceType.Cemetery => $"{place} Cemetery",
                ServiceType.Crematorium => "Millbrook Crematorium",
                _ => ServiceInfo.Get(b.Service).Name + ", " + street,
            };
        int no = (b.Lot % 60) * 2 + 1;
        return b.Style switch
        {
            Style.Shops => $"{(new[] { "FreshWay", "The Red Lion", "Patel's News", "Brookside Bakery", "Mill Café", "Valley Chippy", "Hair by Gemma", "Pennine Pharmacy", "Corner Hardware", "Bloom Florist" })[b.Seed % 10]}, {street}",
            Style.Offices => $"{street} House offices",
            Style.OfficeTower => $"{(new[] { "Pennine", "Exchange", "Mill", "Victoria", "Canal" })[b.Seed % 5]} Tower offices, {street}",
            Style.Tower => $"{(new[] { "Heather", "Moorside", "Clough", "Brook", "Ashworth" })[b.Seed % 5]} House (tower), {street}",
            Style.Factory or Style.Warehouse => $"Unit {b.Lot % 90 + 1}, {street}",
            Style.Flats => $"{(new[] { "Mill", "Canal", "Weaver", "Brook", "Moor" })[b.Seed % 5]} Court, {street}",
            _ => $"{no} {street}",
        };
    }

    // ---------------------------------------------------------------- growth

    /// <summary>Finishes all planned buildings and fills them at once.</summary>
    public void GrowNow()
    {
        foreach (var b in Zones.Buildings)
            if (b.Alive && b.State != BuildState.Built) { b.State = BuildState.Built; b.Progress = 1; }
        Zones.Version++;
        Pop.Migrate(1, true);
        Pop.MatchJobs();
    }

    void DailyGrowth()
    {
        // demand: jobs pull people in; many vacant homes push it down
        int vacantJobs = Zones.Buildings.Where(b => b.Alive).Sum(b => b.VacantJobs);
        int vacantHomes = Zones.Buildings.Where(b => b.Alive).Sum(b => b.VacantHomes);
        int unemployed = Pop.Unemployed;
        Demand = Math.Clamp(0.25 + (vacantJobs - unemployed) / 400.0 - vacantHomes / 2000.0 + (Life.AvgHappiness - 60) / 100.0, 0.05, 1.0);

        // construction: planned lots start building; building lots progress over ~2 days
        int starts = 0;
        foreach (var b in Zones.Buildings)
        {
            if (!b.Alive) continue;
            if (b.State == BuildState.Building)
            {
                b.Progress += 0.5f;
                if (b.Progress >= 1) { b.State = BuildState.Built; Zones.Version++; }
            }
            else if (b.State == BuildState.Planned && starts < 60)
            {
                double want = b.Homes > 0 ? Demand : 0.25 + Math.Min(0.6, Pop.Count / 4000.0);
                if (Rng.Chance(want * 0.6)) { b.State = BuildState.Building; b.Progress = 0; starts++; Zones.Version++; }
            }
        }
        Pop.Migrate(Demand * 0.5, false);
        Pop.MatchJobs();
    }

    // ---------------------------------------------------------------- time

    public void Tick()
    {
        Clock.Seconds += Dt;
        Traffic.Step(Dt);
        Pop.ProcessEvents(Clock.Seconds);
        Travel.Process(Clock.Seconds);
        Transit.Tick(Clock.Seconds);
        Services.Process(Clock.Seconds);

        int minute = Clock.Minute;
        if (minute == _lastMinute) return;
        _lastMinute = minute;
        Transit.Minute();
        int hour = Clock.HourOfDay;
        if (hour != _lastHour)
        {
            _lastHour = hour;
            Utilities.Hourly(hour);
            Taxis.Refresh();
            if (hour == 2) Pop.MatchJobs();
            if (hour == 4) DailyGrowth();
        }
        int day = Clock.Day;
        if (day != _lastDay)
        {
            _lastDay = day;
            Pop.NewDay(day);
            Transit.NewDay(); Taxis.NewDay(); Travel.NewDay();
            Parking.OnStreetToday = 0;
            Education.Returns(day);
            Life.Daily(day);
            Education.Daily(day);
            Health.Daily(day);
            Emergency.Daily(day);
            Utilities.Daily(day);
            Pop.PlanDay(day, Clock.Seconds);
            Council.FundsByDay.Add((day, Council.Funds));
            if (day % 30 == 0)
            {
                Transit.Month();
                Council.CollectMonth(Zones, Roads.TotalLength(), Pop.Count, Services.MonthlyUpkeep(), Taxis.Licensed);
                Transit.MonthReset();
                Pop.MonthlyMoveOuts();
            }
        }
    }

    /// <summary>Runs the simulation forward without drawing.</summary>
    public void RunFor(double seconds)
    {
        double end = Clock.Seconds + seconds;
        while (Clock.Seconds < end) Tick();
    }

    /// <summary>Plans the rest of today; call once after a town is set up.</summary>
    public void StartDay()
    {
        Taxis.Refresh();
        Utilities.Hourly(Clock.HourOfDay);
        Education.Daily(Clock.Day);
        Health.Daily(Clock.Day);
        Pop.PlanDay(Clock.Day, Clock.Seconds);
    }
}
