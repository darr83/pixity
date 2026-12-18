using System.Diagnostics;
using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Zoning;

namespace Millbrook.Tests;

public static class Helpers
{
    /// <summary>A city on flat ground for small focused tests.</summary>
    public static City FlatCity(int cells = 128)
    {
        var c = new City(new CitySettings { MapCells = cells, FreeBuilding = true }, generateTerrain: false);
        var t = new World.Terrain(cells, 4f);
        Array.Fill(t.H, 5f);
        c.Init(t);
        return c;
    }

    public static string Summary(City c)
    {
        var p = c.Pop;
        return $"pop={p.Count} hh={p.Households.Count(h => h.Alive)} emp={p.Employed} lots={c.Zones.Lots.Count(l => l.Alive)} " +
               $"segs={c.Roads.Segments.Count(s => s.Alive)} funds={c.Council.Funds:F0} arrived={c.Traffic.Arrived} failed={c.Traffic.Failed} rng={c.Rng.State}";
    }
}

public static class GeometryTests
{
    [Test]
    public static void BezierSplitIsContinuous()
    {
        var c = new CubicBezier(new(0, 0), new(10, 30), new(40, -20), new(50, 0));
        c.Split(0.3f, out var a, out var b);
        Assert.True(Vector2.Distance(a.Eval(1), c.Eval(0.3f)) < 1e-3f, "left part ends at split point");
        Assert.True(Vector2.Distance(b.Eval(0.5f), c.Eval(0.65f)) < 1e-3f, "right part re-parameterised");
    }

    [Test]
    public static void ArcIsCircular()
    {
        var arc = CubicBezier.Arc(Vector2.Zero, 20, 0, MathF.PI / 2);
        for (float t = 0; t <= 1; t += 0.1f)
            Assert.True(MathF.Abs(arc.Eval(t).Length() - 20) < 0.05f, "arc stays on the circle");
    }
}

public static class RoadTests
{
    [Test]
    public static void CrossingRoadsMakeAJunction()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(400, 200), RoadType.Street);
        c.BuildRoad(new(200, 50), null, new(200, 400), RoadType.Street);
        var alive = c.Roads.Segments.Where(s => s.Alive).ToList();
        Assert.Equal(4, alive.Count, "four segments after the crossing is split");
        var junction = c.Roads.Nodes.Single(n => n.Alive && n.Segs.Count == 4);
        Assert.True(Vector2.Distance(junction.Pos, new(200, 200)) < 1f, "junction sits at the crossing");
        Assert.Equal(JunctionControl.Priority, junction.Control, "minor crossing is a give-way junction");
    }

    [Test]
    public static void CurvedRoadCrossingTwiceMakesTwoJunctions()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), RoadType.Street);
        c.BuildRoad(new(100, 120), new(250, 400), new(400, 120), RoadType.Street);
        Assert.Equal(2, c.Roads.Nodes.Count(n => n.Alive && n.Segs.Count == 4), "an arch crossing a straight road twice");
    }

    [Test]
    public static void TrafficKeepsLeft()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(400, 200), RoadType.Street); // heading east, A at the west end
        var lanesEast = c.Lanes.LanesOf(LaneGraph.SegDir(c.Roads.Segments.First(s => s.Alive).Id, 1));
        var mid = c.Lanes.Lanes[lanesEast[0]].Path.PointAt(100);
        Assert.True(mid.Y < 200, $"eastbound lane is on the north (left) side, y={mid.Y}");
    }

    [Test]
    public static void RoundaboutFlowsClockwise()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 250), null, new(450, 250), RoadType.ARoad);
        c.BuildRoad(new(250, 50), null, new(250, 450), RoadType.ARoad);
        Assert.True(c.BuildRoundabout(new(250, 250), 22), c.LastMessage);
        var ring = c.Roads.Segments.Where(s => s.Alive && s.Type == RoadType.RoundaboutRing).ToList();
        Assert.True(ring.Count >= 4, "ring made of at least four arcs");
        foreach (var s in ring)
            Assert.True(Geo.Cross(s.Curve.P0 - new Vector2(250), s.Curve.P3 - new Vector2(250)) > 0, "each arc turns clockwise on the map");
        Assert.True(c.Roads.Nodes.Where(n => n.Alive && n.RoundaboutId >= 0).All(n => n.Control == JunctionControl.Roundabout), "ring nodes are roundabout junctions");
        // entries may only turn onto the ring
        foreach (var l in c.Lanes.Lanes.Where(l => l.IsConnector && c.Roads.Nodes[l.Node].RoundaboutId >= 0))
        {
            var from = c.Roads.Segments[LaneGraph.SegOf(l.FromSegDir)];
            var to = c.Roads.Segments[LaneGraph.SegOf(l.ToSegDir)];
            Assert.True(from.Type == RoadType.RoundaboutRing || to.Type == RoadType.RoundaboutRing, "no short cuts across the roundabout");
        }
    }

    [Test]
    public static void RouterFindsWayAroundRoundabout()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 250), null, new(450, 250), RoadType.ARoad);
        c.BuildRoad(new(250, 50), null, new(250, 450), RoadType.ARoad);
        c.BuildRoundabout(new(250, 250), 22);
        int west = c.Roads.NearestSegment(new(100, 250), 5, out float sw);
        int north = c.Roads.NearestSegment(new(250, 100), 5, out float sn);
        var route = c.Router.Route(west, sw, north, sn, out double time);
        Assert.True(route != null && route.Length >= 3, "route exists");
        Assert.True(route.Skip(1).Take(route.Length - 2).All(sd => c.Roads.Segments[LaneGraph.SegOf(sd)].Type == RoadType.RoundaboutRing), "middle of the route is on the ring");
    }

    [Test]
    public static void CarDrivesToItsDestination()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 250), null, new(450, 250), RoadType.ARoad);
        c.BuildRoad(new(250, 50), null, new(250, 450), RoadType.ARoad);
        c.BuildRoundabout(new(250, 250), 22);
        int west = c.Roads.NearestSegment(new(100, 250), 5, out float sw);
        int north = c.Roads.NearestSegment(new(250, 100), 5, out float sn);
        var route = c.Router.Route(west, sw, north, sn, out _);
        int v = c.Traffic.Spawn(route, sw, north, sn, 1, 0);
        Assert.True(v >= 0, "spawned");
        for (int i = 0; i < 600 && c.Traffic.Arrived == 0; i++) c.Tick();
        Assert.Equal(1L, c.Traffic.Arrived, "car arrived");
    }

    [Test]
    public static void SplittingKeepsLotsOnTheirRoad()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), RoadType.Street);
        var z = c.CreateZone(new Vector2[] { new(60, 160), new(440, 160), new(440, 240), new(60, 240) }, ZoneType.Residential, Style.Terrace, Tenure.Private);
        int lots = z.Lots.Count;
        c.BuildRoad(new(250, 100), null, new(250, 300), RoadType.Street); // cuts the street and some lots
        Assert.True(c.Zones.Lots.Where(l => l.Alive).All(l => c.Roads.Segments[l.Seg].Alive), "every lot still faces a live road");
        Assert.True(c.Zones.Lots.Count(l => l.Alive) < lots, "lots under the new road were cleared");
    }
}

public static class ZoningTests
{
    [Test]
    public static void LotsNeverOverlapRoadsOrEachOther()
    {
        var c = Helpers.FlatCity(160);
        c.BuildRoad(new(50, 200), new(300, 160), new(600, 220), RoadType.Street);
        var z = c.CreateZone(new Vector2[] { new(60, 100), new(590, 100), new(590, 320), new(60, 320) }, ZoneType.Residential, Style.Semi, Tenure.Private);
        Assert.True(z != null && z.Lots.Count > 20, $"lots made: {z?.Lots.Count} ({c.LastMessage})");
        var lots = z.Lots.Select(i => c.Zones.Lots[i]).ToList();
        for (int i = 0; i < lots.Count; i++)
        {
            Assert.True(!c.Roads.NearRoad(lots[i].Centre, 0), "lot centre off the road");
            for (int j = i + 1; j < lots.Count; j++)
                Assert.True(!Geo.PolygonsOverlap(lots[i].Corners, lots[j].Corners), "lots don't overlap");
        }
        Assert.True(c.Roads.Segments.Count(s => s.Alive && s.Type == RoadType.Close) >= 1, "deep zone got an access road");
    }

    [Test]
    public static void PrivateZonesSellSocialZonesRent()
    {
        var c = Helpers.FlatCity(160);
        c.Settings.FreeBuilding = false;
        c.Settings.FastGrowth = true;
        c.BuildRoad(new(50, 200), null, new(600, 200), RoadType.Street);
        double before = c.Council.Funds;
        var priv = c.CreateZone(new Vector2[] { new(60, 160), new(320, 160), new(320, 240), new(60, 240) }, ZoneType.Residential, Style.Terrace, Tenure.Private);
        Assert.True(c.Council.Funds - before > priv.Lots.Count * 5000, "private lots sold up front");
        double mid = c.Council.Funds;
        var soc = c.CreateZone(new Vector2[] { new(330, 160), new(590, 160), new(590, 240), new(330, 240) }, ZoneType.Residential, Style.Terrace, Tenure.Social);
        Assert.True(Math.Abs(c.Council.Funds - mid) < 1, "social lots are not sold");
        Assert.True(c.Zones.Buildings.Where(b => b.Tenure == Tenure.Social).All(b => b.Households.Count > 0), "social homes occupied");
        c.Council.CollectMonth(c.Zones, c.Roads.TotalLength(), c.Pop.Count, c.Services.MonthlyUpkeep());
        var m = c.Council.History[^1];
        Assert.True(m.SocialRents > 0 && m.CouncilTax > 0, $"rent {m.SocialRents} and council tax {m.CouncilTax} collected");
    }
}

public static class SaveTests
{
    [Test]
    public static void SaveAndLoadRoundTrip()
    {
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c);
        c.StartDay();
        c.RunFor(1800);
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        Assert.Equal(c.Pop.Count, d.Pop.Count, "population");
        Assert.Equal(c.Roads.Segments.Count(s => s.Alive), d.Roads.Segments.Count(s => s.Alive), "segments");
        Assert.Equal(c.Zones.Buildings.Count(b => b.Alive), d.Zones.Buildings.Count(b => b.Alive), "buildings");
        Assert.True(Math.Abs(c.Council.Funds - d.Council.Funds) < 0.01, "funds");
        Assert.Equal(c.Lanes.Lanes.Count, d.Lanes.Lanes.Count, "lanes rebuilt identically");
        d.RunFor(2400);
        Assert.True(d.Traffic.Spawned > 0, "loaded city keeps running");
        Console.WriteLine($"      save size {ms.Length / 1024} KB");
    }

    [Test]
    public static void SameSeedSameCity()
    {
        string Run()
        {
            var c = new City(new CitySettings { FastGrowth = true });
            DemoTown.Build(c);
            c.StartDay();
            c.RunFor(3 * 3600);
            return Helpers.Summary(c);
        }
        var a = Run(); var b = Run();
        Assert.Equal(a, b, "deterministic");
    }
}

public static class GateTests
{
    /// <summary>Phase 1 gate: 2,000 cars flow through a road network without gridlock.</summary>
    [Test(Slow = true)]
    public static void Phase1_2000CarsWithoutGridlock()
    {
        var c = Helpers.FlatCity(620);
        // 7 x 7 grid of gently curved roads, A-roads every third line, a roundabout in the middle
        for (int i = 0; i < 7; i++)
        {
            float k = 300 + i * 300;
            int type = i % 3 == 0 ? RoadType.ARoad : RoadType.Street;
            c.BuildRoad(new(250, k), new(1300, k + (i % 2 == 0 ? 25 : -25)), new(2200, k), type);
            c.BuildRoad(new(k, 250), new(k + (i % 2 == 0 ? -25 : 25), 1300), new(k, 2200), type);
        }
        Assert.True(c.BuildRoundabout(new(1200, 1200), 26), c.LastMessage);
        Assert.True(c.BuildRoundabout(new(300, 1200), 22), c.LastMessage);
        Console.WriteLine($"      network: {c.Roads.TotalLength() / 1000:F1} km of road, {c.Lanes.Lanes.Count(l => !l.IsConnector)} lanes, {c.Roads.Nodes.Count(n => n.Alive && n.Control == JunctionControl.Lights)} junctions with lights");
        var rng = new Rng(5);
        var segs = c.Roads.Segments.Where(s => s.Alive && s.Type != RoadType.RoundaboutRing && s.Length > 30).ToList();
        int trip = 0;
        var sw = Stopwatch.StartNew();
        double simEnd = c.Clock.Seconds + 3600;
        long peak = 0;
        long arrivedAtStart = 0;
        while (c.Clock.Seconds < simEnd)
        {
            int tries = 0;
            while (c.Traffic.Active < 2000 && tries++ < 60)
            {
                var a = segs[rng.Next(segs.Count)]; var b = segs[rng.Next(segs.Count)];
                float sa = rng.Range(a.TrimA + 5, a.Length - a.TrimB - 5), sb = rng.Range(b.TrimA + 5, b.Length - b.TrimB - 5);
                var route = c.Router.Route(a.Id, sa, b.Id, sb, out _);
                if (route != null) c.Traffic.Spawn(route, sa, b.Id, sb, ++trip, rng.Next(8));
            }
            c.Tick();
            peak = Math.Max(peak, c.Traffic.Active);
            if (Environment.GetEnvironmentVariable("MB_DEBUG") != null && (int)c.Clock.Seconds % 600 == 0 && c.Clock.Seconds % 1 == 0)
                DebugDraw.Write(c, $"/tmp/traffic_{(int)c.Clock.Seconds}.ppm", new(200, 200), new(2250, 2250));
            if (c.Clock.Seconds > simEnd - 3000 && arrivedAtStart == 0) arrivedAtStart = c.Traffic.Arrived;
        }
        if (Environment.GetEnvironmentVariable("MB_DEBUG") != null)
            foreach (var v in c.Traffic.Vehicles.Where(v => v.Alive && v.Stuck > 100).Take(25)) Console.WriteLine("      " + c.Traffic.Diagnose(v));
        long completed = c.Traffic.Arrived + c.Traffic.Failed;
        double failRate = c.Traffic.Failed / (double)Math.Max(1, completed);
        double throughputLast = c.Traffic.Arrived - arrivedAtStart;
        Console.WriteLine($"      detours {c.Traffic.Detours}, forced merges {c.Traffic.ForcedMerges}");
        Console.WriteLine($"      peak cars {peak}, arrived {c.Traffic.Arrived}, failed {c.Traffic.Failed} ({failRate:P2}), avg speed {c.Traffic.AvgSpeed:F1} m/s, " +
                          $"last 50 min arrivals {throughputLast}, {sw.Elapsed.TotalSeconds:F0}s real for 1 game hour");
        Assert.True(peak >= 2000, "2,000 cars on the road at once");
        Assert.True(failRate < 0.01, $"under 1% of trips gridlocked ({failRate:P2})");
        Assert.True(throughputLast > 4000, "traffic keeps flowing all hour");
    }

    /// <summary>Phase 2 gate: 10,000 sims commute every day and the town grows by itself.</summary>
    [Test(Slow = true)]
    public static void Phase2_10000SimsCommute()
    {
        var sw = Stopwatch.StartNew();
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c);
        Console.WriteLine($"      built town in {sw.Elapsed.TotalSeconds:F1}s: " + Helpers.Summary(c));
        Console.WriteLine($"      homes {c.Zones.Buildings.Where(b => b.Alive).Sum(b => b.Homes)}, jobs {c.Zones.Buildings.Where(b => b.Alive).Sum(b => b.Jobs)}, unemployed {c.Pop.Unemployed}");
        Assert.True(c.Pop.Count >= 10000, $"at least 10,000 sims (got {c.Pop.Count})");
        c.StartDay();
        sw.Restart();
        // run to the end of day 2 (two working days: Monday from 06:00, then Tuesday)
        int peakCars = 0;
        while (c.Clock.Seconds < GameClock.At(2, 0)) { c.Tick(); peakCars = Math.Max(peakCars, c.Traffic.Active); }
        var days = c.Pop.History.Where(d => d.WorkExpected > 0).ToList();
        foreach (var d in days)
            Console.WriteLine($"      day {d.Day}: work trips {d.WorkArrived}/{d.WorkExpected} (late {d.WorkLate}), car {d.CarTrips} (failed {d.CarFailed}), walk {d.WalkTrips}, lift {d.LiftTrips}, avg commute {d.CommuteSeconds / Math.Max(1, d.WorkArrived) / 60:F1} min");
        Console.WriteLine($"      {sw.Elapsed.TotalSeconds:F1}s real for {days.Count} game days, peak cars on the road {peakCars}, route searches {c.Router.Searches}, detours {c.Traffic.Detours}");
        var tue = days.Last();
        Assert.True(tue.WorkArrived >= tue.WorkExpected * 0.97, "97% of workers reach work");
        Assert.True(tue.CarFailed <= tue.CarTrips * 0.01, "under 1% of car trips fail");
        Assert.True(tue.WorkLate <= tue.WorkExpected * 0.10, "under 10% late");
    }
}
