using System.Numerics;
using Millbrook.Core;
using Millbrook.Economy;
using Millbrook.Nav;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.Traffic;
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
    public TerrainGenerator.Result Map;
    public string LastMessage;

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
        Traffic.TripEnded += (trip, ok) => Pop.OnCarTripEnded(trip, ok);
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
        if (lot.Building >= 0)
        {
            var b = Zones.Buildings[lot.Building];
            foreach (var hh in b.Households.ToList()) Pop.MoveOut(Pop.Households[hh]);
            foreach (var w in b.Workers.ToList()) Pop.Fire(Pop.Persons[w]);
        }
        Zones.KillLot(lotId);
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
        Demand = Math.Clamp(0.25 + (vacantJobs - unemployed) / 400.0 - vacantHomes / 2000.0, 0.05, 1.0);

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

        int minute = Clock.Minute;
        if (minute == _lastMinute) return;
        _lastMinute = minute;
        int hour = Clock.HourOfDay;
        if (hour != _lastHour)
        {
            _lastHour = hour;
            if (hour == 2) Pop.MatchJobs();
            if (hour == 4) DailyGrowth();
        }
        int day = Clock.Day;
        if (day != _lastDay)
        {
            _lastDay = day;
            Pop.NewDay(day);
            Pop.PlanDay(day, Clock.Seconds);
            Council.FundsByDay.Add((day, Council.Funds));
            if (day % 30 == 0)
            {
                Council.CollectMonth(Zones, Roads.TotalLength());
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
    public void StartDay() => Pop.PlanDay(Clock.Day, Clock.Seconds);
}
