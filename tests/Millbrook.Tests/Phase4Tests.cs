using System.Diagnostics;
using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Transport;
using Millbrook.Zoning;

namespace Millbrook.Tests;

public static class TransportTests
{
    /// <summary>A small grid of streets on flat ground with a depot, for transit tests.</summary>
    static City Grid()
    {
        var c = Helpers.FlatCity(160);
        for (int i = 0; i < 4; i++)
        {
            c.BuildRoad(new(100, 100 + i * 120), null, new(500, 100 + i * 120), RoadType.Street);
            c.BuildRoad(new(100 + i * 130, 100), null, new(100 + i * 130, 460), RoadType.Street);
        }
        c.RefreshNetwork();
        return c;
    }

    [Test]
    public static void WalkingFollowsPavementsAndUsesFootpaths()
    {
        var c = Grid();
        var a = new Spot(new(150, 95), c.Roads.NearestSegment(new(150, 100), 10, out float sa), sa);
        var b = new Spot(new(370, 465), c.Roads.NearestSegment(new(370, 460), 10, out float sb), sb);
        c.Walk.Route(a, b, out float len);
        float straight = Vector2.Distance(a.Pos, b.Pos);
        Assert.True(len >= straight && len < straight * 1.7f, $"walk {len:F0} m vs straight {straight:F0} m");
        // a diagonal footpath across a block is a shortcut
        c.BuildFootpath(new(230, 100), null, new(360, 220));
        c.Walk.Route(new Spot(new(230, 95), c.Roads.NearestSegment(new(230, 100), 10, out float s1), s1),
                     new Spot(new(365, 225), c.Roads.NearestSegment(new(360, 220), 10, out float s2), s2), out float viaPath);
        Assert.True(viaPath < 240, $"the footpath shortcut is used ({viaPath:F0} m)");
    }

    [Test]
    public static void RaptorPlansAJourneyOnTheTimetable()
    {
        // a 2 km main road with flats along it, a depot and a bus line
        var c = Helpers.FlatCity(600);
        c.BuildRoad(new(100, 300), null, new(2300, 300), RoadType.Street);
        c.BuildRoad(new(1200, 300), null, new(1200, 600), RoadType.Street);
        c.RefreshNetwork();
        c.Settings.FastGrowth = true;
        c.CreateZone(new Vector2[] { new(400, 250), new(1100, 250), new(1100, 350), new(400, 350) }, ZoneType.Residential, Style.Flats, Tenure.Private);
        c.PlaceService(ServiceType.BusDepot, new(1260, 500));
        c.GrowNow();
        Assert.True(c.Services.Staffing(c.Services.Built(ServiceType.BusDepot).First()) > 0.3f, "the depot has drivers");
        var ids = new List<int>();
        foreach (var x in new[] { 150f, 700f, 1250f, 1800f, 2250f }) ids.Add(c.BuildStop(new(x, 305), StopKind.Bus).Id);
        var line = c.CreateLine(TransitMode.Bus, ids);
        Assert.True(line != null && line.Ok, c.LastMessage + " " + line?.Problem);
        c.Clock.Seconds = GameClock.At(0, 8);
        c.Transit.MarkDirty(line);
        c.Transit.Tick(c.Clock.Seconds);
        Assert.True(line.Pattern.Length == 2, "out and back directions");
        var j = c.Transit.Planner.Plan(new(120, 320), new(2280, 320), c.Clock.Seconds);
        Assert.True(j != null && j.Rides == 1, "a one-ride journey is found");
        var ride = j.Legs.First(l => l.Ride);
        Assert.True(ride.Depart >= c.Clock.Seconds && ride.Arrive > ride.Depart, "ride is timetabled after now");
        Assert.True(c.Transit.Stops[ride.FromStop].Pos.X < 200 && c.Transit.Stops[ride.ToStop].Pos.X > 2200, "boards near the start, gets off near the end");
        Assert.True(j.Duration < 2200 / WalkNetwork.Speed, "quicker than walking");
        // and the buses really run it: someone waiting at the first stop gets to the last
        var p = c.Pop.Persons.First(x => x.Alive && x.IsAdult);
        int done = 0;
        c.Transit.Alighted += t => { if (t == 999_999) done++; };
        c.Transit.Wait(999_999, p.Id, line.Id, ride.Pattern, ride.FromStop, ride.ToStop, c.Clock.Seconds, 3600);
        c.RunFor(1800);
        Assert.True(done == 1, "the rider was carried to their stop");
    }

    [Test]
    public static void ParkingOverflowsToTheNearestCarPark()
    {
        var c = Grid();
        var z = c.CreateZone(new Vector2[] { new(140, 230), new(380, 230), new(380, 330), new(140, 330) }, ZoneType.Commercial, Style.Offices, Tenure.Private);
        c.GrowNow();
        var office = c.Zones.Buildings.First(b => b.Alive && b.Style == Style.Offices);
        var cp = c.PlaceService(ServiceType.CarPark, new(300, 370));
        Assert.True(cp != null, c.LastMessage);
        c.GrowNow();
        for (int i = 0; i < c.Parking.Spaces(office); i++) c.Parking.Take(office.Id);
        int park = c.Parking.Choose(office, out bool street, out double fee);
        Assert.True(park == cp.Id && !street && fee > 0, "full office car park sends drivers to the pay car park");
    }

    [Test]
    public static void TramRailsAndStops()
    {
        var c = Grid();
        Assert.True(c.BuildStop(new(260, 105), StopKind.Tram) == null, "no tram stop without rails");
        int laid = c.LayTramTrack(new(110, 100), new(490, 100));
        Assert.True(laid > 0, c.LastMessage);
        Assert.True(c.BuildStop(new(260, 105), StopKind.Tram) != null, c.LastMessage);
        // a split road keeps its rails
        c.BuildRoad(new(330, 40), null, new(330, 160), RoadType.Street);
        var along = c.Roads.Segments.Where(s => s.Alive && MathF.Abs(s.Center.P[0].Y - 100) < 1 && MathF.Abs(s.Center.P[^1].Y - 100) < 1 && s.Center.PointAt(s.Length / 2).X < 485).ToList();
        Assert.True(along.Count >= 4 && along.All(s => s.Tram), $"rails survive the new junction ({along.Count(s => s.Tram)}/{along.Count})");
    }
}

public static class Phase4Gate
{
    static City BuildCity(out double buildSeconds)
    {
        var sw = Stopwatch.StartNew();
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c, new DemoTown.Options { City = true });
        c.Settings.FastGrowth = false;
        c.StartDay();
        buildSeconds = sw.Elapsed.TotalSeconds;
        return c;
    }

    /// <summary>
    /// Phase 4 gate: 50,000 sims through the rush hour. The simulation's cost per frame is measured
    /// at the busiest time; the drawing side is measured by the game's --benchmark mode.
    /// </summary>
    [Test(Slow = true)]
    public static void Phase4_50000SimsThroughTheRushHour()
    {
        var c = BuildCity(out double build);
        Console.WriteLine($"      built the city in {build:F1}s: {c.Pop.Count:N0} people, {c.Zones.Buildings.Sum(b => b.Alive ? b.Homes : 0):N0} homes, {c.Zones.Buildings.Sum(b => b.Alive ? b.Jobs : 0):N0} jobs, {c.Transit.Lines.Count(l => l.Ok)} lines");
        Assert.True(c.Pop.Count >= 50_000, $"at least 50,000 people ({c.Pop.Count})");

        // day 1 teaches everyone how long their commute takes; day 2 is measured
        c.RunFor(GameClock.At(1, 5.5) - c.Clock.Seconds);
        var sw = new Stopwatch();
        double worst = 0, sum = 0; int ticks = 0, peakCars = 0, peakPeds = 0, peakTransit = 0;
        var tickTimes = new List<double>();
        while (c.Clock.Seconds < GameClock.At(1, 10))
        {
            sw.Restart();
            c.Tick();
            double ms = sw.Elapsed.TotalMilliseconds;
            tickTimes.Add(ms);
            sum += ms; ticks++; worst = Math.Max(worst, ms);
            peakCars = Math.Max(peakCars, c.Traffic.Active);
            peakPeds = Math.Max(peakPeds, c.Travel.Peds.Active);
            peakTransit = Math.Max(peakTransit, c.Transit.Riders.Count);
        }
        tickTimes.Sort();
        // let the day finish (afternoon and evening shifts) before counting arrivals
        var (riders, boardings, gaveUp) = (c.Transit.Riders.Count, c.Transit.BoardingsToday, c.Transit.GaveUpToday);
        var lineStats = c.Transit.Lines.Where(l => l.Alive).Select(l => $"        {l.Name,-3} {l.Allocated} vehicles, {l.BoardingsToday,5} boardings by 10:00, punctual {l.Punctuality:P0}, average load {l.AvgLoad:P0}").ToList();
        c.RunFor(GameClock.At(1, 23.9) - c.Clock.Seconds);
        double p99 = tickTimes[(int)(tickTimes.Count * 0.99)];
        // at the fastest speed (×240) the game runs 8 ticks per frame at 60 fps
        double perFrameFastest = sum / ticks * 8;
        var t = c.Pop.Today;
        int trips = t.CarTrips + t.WalkTrips + t.CycleTrips + t.BusTrips + t.TramTrips + t.TaxiTrips + t.LiftTrips;
        Console.WriteLine($"      rush hour 05:30–10:00: {ticks:N0} ticks, avg {sum / ticks:F3} ms, p99 {p99:F2} ms, worst {worst:F1} ms; at ×240 that is {perFrameFastest:F1} ms of a 16.7 ms frame");
        Console.WriteLine($"      peak on the move: {peakCars:N0} cars, {peakPeds:N0} people walking, {peakTransit:N0} on buses/trams or waiting");
        Console.WriteLine($"      work (whole day) {t.WorkArrived:N0}/{t.WorkExpected:N0} arrived, {t.WorkLate:N0} late, avg commute {t.CommuteSeconds / Math.Max(1, t.WorkArrived) / 60:F1} min, car trips failed {t.CarFailed}");
        Console.WriteLine($"      trips: car {Pct(t.CarTrips, trips)}, walk {Pct(t.WalkTrips, trips)}, cycle {Pct(t.CycleTrips, trips)}, bus {Pct(t.BusTrips, trips)}, tram {Pct(t.TramTrips, trips)}, taxi {Pct(t.TaxiTrips, trips)}, lift {Pct(t.LiftTrips, trips)}; boardings {c.Transit.BoardingsToday:N0}, gave up {c.Transit.GaveUpToday}");
        foreach (var ls in lineStats) Console.WriteLine(ls);

        Assert.True(perFrameFastest < 8, "the simulation fits in half a 60 fps frame even at the fastest speed");
        Assert.True(p99 < 4, "no regular hitches");
        Assert.True(t.WorkArrived >= t.WorkExpected * 0.98, "98% of workers reach work");
        Assert.True(t.WorkLate < t.WorkExpected * 0.10, "under 10% late");
        Assert.True(t.CarFailed < t.CarTrips * 0.01, "under 1% of car trips fail (no gridlock)");
        Assert.True(t.BusTrips + t.TramTrips > trips * 0.03, "public transport carries over 3% of trips");
        Assert.True(c.Transit.GaveUpToday < (t.BusTrips + t.TramTrips) * 0.05, "under 5% of riders give up waiting");
        Assert.True(c.Transit.Lines.Where(l => l.Ok).All(l => l.Punctuality > 0.6f), "every line runs mostly to time");
        Assert.True(t.TaxiTrips > 0, "taxis are used");

        // the midnight planning spike
        sw.Restart();
        c.RunFor(GameClock.At(2, 0.2) - c.Clock.Seconds);
        Console.WriteLine($"      midnight (planning 54,000 days) {sw.Elapsed.TotalSeconds:F2}s; save {Save(c):N0} KB");
    }

    static string Pct(int n, int of) => of == 0 ? "0%" : $"{n * 100.0 / of:F1}%";

    static long Save(City c)
    {
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        Assert.True(d.Transit.Lines.Count == c.Transit.Lines.Count && d.Transit.Stops.Count == c.Transit.Stops.Count, "lines and stops survive a save");
        Assert.True(d.Walk.Paths.Count == c.Walk.Paths.Count, "footpaths survive a save");
        Assert.True(d.Roads.Segments.Count(s => s.Tram) == c.Roads.Segments.Count(s => s.Alive && s.Tram), "tram rails survive a save");
        return ms.Length / 1024;
    }
}
