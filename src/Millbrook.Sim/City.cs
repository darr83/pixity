using System.Numerics;
using Millbrook.Core;
using Millbrook.Economy;
using Millbrook.Leisure;
using Millbrook.Nav;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Society;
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
    /// <summary>Headless fast-forward: journeys are timed rather than driven (no vehicles, walkers or buses),
    /// and the clock steps 30 s at a time. Used for the 20-year soak test.</summary>
    public bool FastForward;
}

/// <summary>
/// The whole simulation. Tools call the command methods; the game calls Tick() as often as the
/// chosen speed needs. Nothing in here knows about Godot.
/// </summary>
public sealed partial class City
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
    public CrossingControl Crossings;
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
    // Phase 5: economy and society
    public Policies Policies;
    public Freight Freight;
    public Labour Labour;
    public Market Market;
    public LandValue Land;
    public Housing Housing;
    public Welfare Welfare;
    public Justice Justice;
    // Phase 6: life and polish
    public Weather Weather;
    public Visitors Visitors;
    public Sport Sport;
    public Football Football;
    public Events Events;
    public Tourism Tourism;
    public Gazette Gazette;
    public Advisers Advisers;
    public readonly Tutorial Tutorial = new();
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
        Crossings = new CrossingControl(this);
        Travel.Peds.Crossings = Crossings;
        Traffic.CrossingBusy = Crossings.Busy;
        Policies = new Policies(this);
        Freight = new Freight(this);
        Labour = new Labour(this);
        Market = new Market(this);
        Land = new LandValue(this);
        Housing = new Housing(this);
        Welfare = new Welfare(this);
        Justice = new Justice(this);
        Weather = new Weather(this);
        Visitors = new Visitors(this);
        Sport = new Sport(this);
        Football = new Football(this);
        Events = new Events(this);
        Tourism = new Tourism(this);
        Gazette = new Gazette(this);
        InitRail();
        Advisers = new Advisers(this);
        Pop.Arrived += (p, t) => { if (t.Purpose == People.Purpose.Leisure) Sport.OnArrived(p, Zones.Buildings[t.To]); };
        Roads.SegmentSplit += Transit.OnSegmentSplit;
        Traffic.TripEnded += (trip, ok) =>
        {
            if (trip >= 0) Travel.OnCarEnded(trip, ok);
            else if (-(long)trip >= TaxiSystem.TripBase) Taxis.OnVehicleLost(-trip - TaxiSystem.TripBase);
            else if (-(long)trip >= Visitors.TripBase) Visitors.OnVehicleEnded(-trip - Visitors.TripBase);
            else if (-(long)trip >= TransitSystem.TripBase) Transit.OnVehicleLost(-trip - TransitSystem.TripBase);
            else if (-(long)trip >= Freight.TripBase) Freight.OnVehicleEnded(-trip - Freight.TripBase, ok);
            else Services.OnVehicleEnded(-trip, ok);
        };
        Traffic.Reached += v =>
        {
            if (-(long)v.TripId >= TaxiSystem.TripBase) Taxis.OnReached(v);
            else if (-(long)v.TripId >= Visitors.TripBase) { }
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

    public float RoadCost(Vector2 a, Vector2? c, Vector2 b, int type) => RoadCost(a, c, b, RoadSpec.Default(type));

    public float RoadCost(Vector2 a, Vector2? c, Vector2 b, RoadSpec spec)
    {
        var curve = c.HasValue ? CubicBezier.Quadratic(a, c.Value, b) : CubicBezier.Line(a, b);
        return curve.ApproxLength() * spec.CostPerMetre;
    }

    public bool BuildRoad(Vector2 a, Vector2? ctrl, Vector2 b, int type) => BuildRoad(a, ctrl, b, RoadSpec.Default(type));

    /// <summary>Builds a road with its parking and bike-lane options. checkAngles refuses junctions
    /// sharper than 20° (the road tool asks for this; generated estates don't need it).</summary>
    public bool BuildRoad(Vector2 a, Vector2? ctrl, Vector2 b, RoadSpec spec, bool checkAngles = false)
    {
        if (!spec.RT.Buildable) { LastMessage = "Can't build that road type"; return false; }
        float cost = RoadCost(a, ctrl, b, spec);
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = "Not enough money"; return false; }
        if (checkAngles && Roads.CheckRoad(a, ctrl, b, spec.Type) is string bad) { LastMessage = bad; return false; }
        var made = Roads.AddRoad(a, ctrl, b, spec, out var err);
        if (made.Count == 0) { LastMessage = err ?? "Can't build there"; return false; }
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        AfterRoadChange();
        LastMessage = $"Built {spec.RT.Name.ToLower()} (£{cost:N0})";
        return true;
    }

    /// <summary>
    /// Changes roads in place (type, parking, bike lanes). Where buildings line the road the
    /// pavements narrow to make room (down to 1.2 m), then front gardens get shorter (keeping at
    /// least 0.6 m); lots whose building would still be in the way are cleared.
    /// </summary>
    public bool UpgradeRoads(IReadOnlyList<int> segs, RoadSpec spec)
    {
        float cost = segs.Sum(id => Roads.UpgradeCost(id, spec));
        if (cost <= 0) { LastMessage = "No change"; return false; }
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = $"Not enough money (£{cost:N0})"; return false; }
        var (clear, trim) = FrontageAfterUpgrade(segs, spec);
        int done = 0; string err = null;
        foreach (var id in segs)
        {
            var e = Roads.Upgrade(id, spec, HasFrontage(id));
            if (e == null) done++; else if (e != "No change") err = e;
        }
        if (done == 0) { LastMessage = err ?? "No change"; return false; }
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        foreach (var (lotId, by) in trim)
        {
            var lot = Zones.Lots[lotId];
            if (!lot.Alive || !Roads.Segments[lot.Seg].Alive) continue;
            var back = Geo.Norm((lot.Corners[2] + lot.Corners[3]) * 0.5f - lot.FrontMid);
            lot.Corners[0] += back * by; lot.Corners[1] += back * by;
        }
        if (trim.Count > 0) Zones.Version++;
        foreach (var lot in clear) if (Zones.Lots[lot].Alive) DemolishLot(lot);
        AfterRoadChange();
        LastMessage = $"Upgraded {done} road{(done == 1 ? "" : "s")} to {Describe(spec)} (£{cost:N0})" +
                      (trim.Count > 0 ? $"; {trim.Count} front gardens made shorter" : "") +
                      (clear.Count > 0 ? $"; {clear.Count} lots cleared" : "");
        return true;
    }

    bool HasFrontage(int seg) => Zones.Lots.Any(l => l.Alive && l.Seg == seg);

    /// <summary>Lots that would be cleared if these roads became 'spec' (for the upgrade preview).</summary>
    public List<int> LotsHitByUpgrade(IReadOnlyList<int> segs, RoadSpec spec) => FrontageAfterUpgrade(segs, spec).clear;

    /// <summary>For an upgrade: lots to clear, and lots whose front edge moves back (and by how much).</summary>
    public (List<int> clear, List<(int lot, float by)> trim) FrontageAfterUpgrade(IReadOnlyList<int> segs, RoadSpec spec)
    {
        var clear = new List<int>(); var trim = new List<(int, float)>();
        var outer = new Dictionary<int, float>();
        foreach (var id in segs) outer[id] = Roads.OuterAfterUpgrade(id, spec, HasFrontage(id));
        foreach (var lot in Zones.Lots)
        {
            if (!lot.Alive || !outer.TryGetValue(lot.Seg, out float hwp)) continue;
            var s = Roads.Segments[lot.Seg];
            if (hwp <= s.HalfWidthWithPavement + 0.01f) continue;
            float front = s.Center.Closest(lot.FrontMid, out _);
            float need = hwp + 0.4f - front;   // lots start 0.4 m behind the pavement
            if (need <= 0.05f) continue;
            float setback = lot.Building >= 0 && Zones.Buildings[lot.Building].Alive ? StyleInfo.Get(Zones.Buildings[lot.Building].Style).Setback : 3f;
            if (need <= setback - 0.6f + 0.01f) trim.Add((lot.Id, need)); else clear.Add(lot.Id);
        }
        return (clear, trim);
    }

    /// <summary>Turns one-way roads round.</summary>
    public bool ReverseRoads(IReadOnlyList<int> segs)
    {
        int n = segs.Count(id => Roads.Reverse(id));
        if (n == 0) { LastMessage = "Only one-way streets can be turned round"; return false; }
        AfterRoadChange();
        LastMessage = "One-way direction reversed";
        return true;
    }

    public static string Describe(RoadSpec spec)
    {
        var parts = new List<string> { spec.RT.Name.ToLower() };
        if (spec.Kerb != Kerbside.Unmarked) parts.Add(RoadType.KerbName(spec.Kerb).ToLower());
        if (spec.Bike != BikeLane.None) parts.Add(RoadType.BikeName(spec.Bike).ToLower());
        return string.Join(", ", parts);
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
        // a new road across the railway becomes a level crossing
        if (Rail.Net.Tracks.Count > 0) Rail.Net.SyncCrossings();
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
        Travel.Clear(); Parking.Clear(); Visitors.AfterLoad();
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
        // rebuild timetables and vehicle allocations now: in fast-forward the transit system never ticks,
        // so without this nobody could plan a bus or tram ride (and no fares or leases) after loading
        Transit.Tick(Clock.Seconds);
    }

    public void OnPersonLeaves(People.Person p)
    {
        Education.LeaveSchool(p);
        Health.Forget(p);
    }

    /// <summary>Builds a school, hospital, station, power station… next to the road nearest p.</summary>
    /// <param name="nudge">The service tool asks for this: slide along the road past a neighbour that is in the way.</param>
    public Building PlaceService(ServiceType type, Vector2 p, bool nudge = false)
    {
        var info = ServiceInfo.Get(type);
        if (info.Unique && Zones.Buildings.Any(x => x.Alive && x.IsService && x.Service == type)) { LastMessage = $"The town already has a {info.Name.ToLower()}"; return null; }
        var b = Services.Place(type, p, out var err, nudge);
        if (b != null && type == ServiceType.Stadium) Football.OnStadiumBuilt(b);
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
        if (Roads.Segments[sa].Type == RoadType.RoundaboutRing || segs.Any(x => !Roads.Segments[x].RT.Trams))
        { LastMessage = "Trams can't run on dual carriageways or one-way streets"; return 0; }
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
        var want = mode == TransitMode.Train ? StopKind.Station : mode == TransitMode.Tram ? StopKind.Tram : StopKind.Bus;
        if (stops.Count < 2) { LastMessage = "A line needs at least two stops"; return null; }
        if (stops.Any(s => !Transit.Stops[s].Alive || Transit.Stops[s].Kind != want)) { LastMessage = mode == TransitMode.Train ? "Train lines call at stations only" : $"Use {(mode == TransitMode.Tram ? "tram" : "bus")} stops only"; return null; }
        if (mode == TransitMode.Train) circular = false;
        var l = Transit.AddLine(mode, stops, circular);
        Transit.Tick(Clock.Seconds); // builds its timetable now
        LastMessage = l.Ok ? $"Line {l.Name} created: {l.Stops.Count} stops, round trip {l.CycleSeconds / 60:F0} min, {l.SuggestedVehicles} {(mode == TransitMode.Train ? "trains" : "vehicles")} suggested"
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
        var firm = Market?.Of(b);
        if (firm != null)
            return b.Style switch
            {
                Style.Shops => $"{firm.Name}, {street}",
                Style.OfficeTower => $"{(new[] { "Pennine", "Exchange", "Mill", "Victoria", "Canal" })[b.Seed % 5]} Tower ({firm.Name}), {street}",
                Style.Offices => $"{firm.Name}, {street} House",
                _ => $"{firm.Name}, Unit {b.Lot % 90 + 1}, {street}",
            };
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
        Market.Sync();
        Pop.Migrate(1, true);
        Pop.MatchJobs();
    }

    /// <summary>After a town is built at once: land values, then everyone's home costs from them.</summary>
    public void Settle()
    {
        Market.Sync();
        Land.Recalculate();
        Pop._settling = true;
        foreach (var hh in Pop.Households)
            if (hh.Alive && hh.Home >= 0 && !hh.Homeless) Housing.SetUpTenure(hh, Zones.Buildings[hh.Home], true);
        Pop._settling = false;
        foreach (var x in Market.All) { var b = Zones.Buildings[x.Building]; x.Cash = MathF.Max(x.Cash, 0); }
        foreach (var p in Pop.Persons) if (p.Alive && p.Job >= 0) p.Wage = Labour.WageFor(p, Zones.Buildings[p.Job]);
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
                want *= Math.Clamp(Zones.Buildings[b.Id].LandValue, 0.5, 1.5);
                if (b.Homes > 0 && b.Tenure == Tenure.Private && Policies.On(PolicyId.RentControls)) want *= 0.6;
                if (Rng.Chance(want * 0.6)) { b.State = BuildState.Building; b.Progress = 0; starts++; Zones.Version++; }
            }
        }
        Pop.Migrate(Demand * 0.5, false);
    }

    // ---------------------------------------------------------------- time

    public void Tick()
    {
        bool fast = Settings.FastForward;
        Clock.Seconds += fast ? FastDt : Dt;
        Traffic.Now = Clock.Seconds;
        if (!fast) Traffic.Step(Dt);
        if (Prof.On) { Prof.Time("events", () => { Pop.ProcessEvents(Clock.Seconds); Travel.Process(Clock.Seconds); }); }
        else { Pop.ProcessEvents(Clock.Seconds); Travel.Process(Clock.Seconds); }
        if (!fast) { Rail.Sim.Tick(Clock.Seconds, Dt); Transit.Tick(Clock.Seconds); Visitors.Process(Clock.Seconds); }
        Services.Process(Clock.Seconds);
        Freight.Process(Clock.Seconds);

        int minute = Clock.Minute;
        if (minute == _lastMinute) return;
        _lastMinute = minute;
        if (!fast) Transit.Minute();
        int hour = Clock.HourOfDay;
        if (hour != _lastHour)
        {
            _lastHour = hour;
            Prof.Time("Utilities.Hourly", () => Utilities.Hourly(hour));
            Weather.Hourly(hour);
            Traffic.WeatherFactor = Weather.TrafficFactor;
            Football.Hourly(hour);
            Events.Hourly(hour);
            if (!fast) Taxis.Refresh();
            if (hour == 2) Prof.Time("Labour.Match", () => Labour.Match());
            if (hour == 4) Prof.Time("DailyGrowth", DailyGrowth);
            if (hour == 6) Prof.Time("Market.Daily", () => Market.Daily(Clock.Day));
            if (hour >= 6 && hour <= 19) Freight.Dispatch();
        }
        int day = Clock.Day;
        if (day != _lastDay)
        {
            _lastDay = day;
            Weather.Daily(day);
            Traffic.WeatherFactor = Weather.TrafficFactor;
            Prof.Time("Pop.NewDay", () => Pop.NewDay(day));
            Sport.NewDay(day); Visitors.NewDay();
            Transit.NewDay(); Taxis.NewDay(); Travel.NewDay(); Freight.NewDay();
            Parking.OnStreetToday = 0; Parking.BaysToday = 0;
            Parking.RecountBays();
            Prof.Time("Education.Returns", () => Education.Returns(day));
            Prof.Time("Life.Daily", () => Life.Daily(day));
            Prof.Time("Education.Daily", () => Education.Daily(day));
            Prof.Time("Health.Daily", () => Health.Daily(day));
            Prof.Time("Emergency.Daily", () => Emergency.Daily(day));
            Prof.Time("Justice.Daily", () => Justice.Daily(day));
            Prof.Time("Welfare.Daily", () => Welfare.Daily(day));
            Prof.Time("Utilities.Daily", () => Utilities.Daily(day));
            Prof.Time("Leisure.Daily", () =>
            {
                if (GameClock.Epoch.AddDays(day).DayOfWeek == DayOfWeek.Sunday) Sport.Weekly(day);
                Football.Daily(day);
                Events.Daily(day);
                Tourism.Daily(day);
                Rail.Daily(day);
            });
            Prof.Time("Pop.PlanDay", () => Pop.PlanDay(day, Clock.Seconds));
            Prof.Time("Advisers", () => { Advisers.Daily(day); Gazette.Daily(day); });
            Council.FundsByDay.Add((day, Council.Funds));
            if (Council.FundsByDay.Count > 800) Council.FundsByDay.RemoveRange(0, Council.FundsByDay.Count - 800);
            if (day % 30 == 0) Prof.Time("MonthEnd", () => MonthEnd(day));
        }
    }

    public const float FastDt = 30f;

    /// <summary>Month end: businesses do their accounts, the labour and housing markets move, households
    /// balance their books, then the council collects and pays.</summary>
    void MonthEnd(int day)
    {
        Transit.Month();
        Rail.Monthly();
        Sport.Monthly(); Football.Monthly(); Tourism.Monthly(day / 30);
        Prof.Time("m.Market", () => Market.Monthly(day));
        Prof.Time("m.Labour", () => Labour.Monthly(day));
        Prof.Time("m.Welfare", () => Welfare.Monthly(day));
        Prof.Time("m.Housing", () => Housing.Monthly(day));
        Prof.Time("m.Land", Land.Recalculate);
        Prof.Time("m.Justice", () => Justice.Monthly(day));
        double policy = Policies.Monthly();
        var w = Welfare;
        var inputs = new Council.Inputs
        {
            CouncilTax = w.CouncilTaxPaid, CtReduction = w.CtReduction, BusinessRates = Market.RatesMonth,
            Benefits = w.BenefitSpend,
            WelfareGrant = (w.PaidJobseeker + w.PaidHousing + w.PaidSickness) * 0.75 + w.PaidChild * 0.5,
            PolicyCosts = Policies.LastMonthCost, PolicyIncome = Policies.LastMonthIncome,
        };
        Council.CollectMonth(Zones, Roads.TotalLength(), Pop.Count, Services.MonthlyUpkeep(), Taxis.Licensed, inputs);
        Council.Balance(Pop.Count);
        Transit.MonthReset();
        Pop.MonthlyMoveOuts();
        UpdateApproval(day);
        Prof.Time("m.Recycle", () => Pop.RecycleSlots(day));
        DeathCare.Records.RemoveAll(r => r.Stage == DeathStage.Done && day - r.Day > 365);
        Emergency.Log.RemoveAll(i => i.Done && Clock.Seconds - i.Time > 86400 * 30);
    }

    public double UnemploymentRate
    {
        get
        {
            int u = Pop.Unemployed, e = Pop.Employed;
            return u + e > 0 ? u / (double)(u + e) : 0;
        }
    }

    void UpdateApproval(int day)
    {
        double services = 70;
        services -= Math.Max(0, UnemploymentRate - 0.04) * 250;
        services -= (Housing.RoughSleepers + Housing.InHostels * 0.3) / Math.Max(1, Pop.Count / 1000.0) * 4;
        services += (Justice.Confidence - 50) * 0.3;
        services -= Math.Max(0, Council.TaxRate - 1) * 40;
        if (Council.Funds < 0) services -= 15;
        services -= Math.Min(15, Health.AvgGpWaitDays * 1.5);
        double target = Math.Clamp(0.55 * Life.AvgHappiness + 0.45 * Math.Clamp(services, 0, 100), 0, 100);
        Council.Approval = Council.Approval * 0.6 + target * 0.4;
        // local elections every four years
        if (day > 0 && day % 1440 == 0)
        {
            Council.LastElectionDay = day;
            Council.LastElection = Council.Approval >= 50 ? $"Re-elected with a {(Council.Approval >= 60 ? "big" : "small")} majority ({Council.Approval:F0}% approval)"
                                 : Council.Approval >= 40 ? $"Held on as a minority council ({Council.Approval:F0}% approval)"
                                 : $"Lost control of the council ({Council.Approval:F0}% approval) — in sandbox you carry on, but voters are unhappy";
            News("Local elections: " + Council.LastElection);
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
        if (Weather.Day != Clock.Day) Weather.Daily(Clock.Day);
        Traffic.WeatherFactor = Weather.TrafficFactor;
        Sport.NewDay(Clock.Day);
        Market.Sync();
        if (Land.Version == 0) Land.Recalculate();
        if (Clock.HourOfDay >= 6 && Clock.HourOfDay < 18) { Market.Daily(Clock.Day); Freight.Dispatch(); }
        Taxis.Refresh();
        Utilities.Hourly(Clock.HourOfDay);
        Education.Daily(Clock.Day);
        Health.Daily(Clock.Day);
        Pop.PlanDay(Clock.Day, Clock.Seconds);
    }
}

/// <summary>Optional timing of the big daily and monthly systems (for the soak test report).</summary>
public static class Prof
{
    public static bool On;
    public static readonly Dictionary<string, double> Ms = new();
    static readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();
    public static void Time(string name, Action a)
    {
        if (!On) { a(); return; }
        double t0 = _sw.Elapsed.TotalMilliseconds;
        a();
        Ms[name] = Ms.GetValueOrDefault(name) + _sw.Elapsed.TotalMilliseconds - t0;
    }
}
