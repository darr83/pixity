using System.Numerics;
using Millbrook.Core;
using Millbrook.Rail;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Services;
using Millbrook.Transport;

namespace Millbrook.Tests;

/// <summary>Phase 7: the railway. Track rules, level crossings, block signalling, train lines and the main line.</summary>
public static class RailTests
{
    /// <summary>A 2 km flat map with a railway running west–east across the middle (y = 1000) and a road beside it (y = 1070).</summary>
    static City Line(bool toEdge = false)
    {
        var c = Helpers.FlatCity(512);
        c.BuildRoad(new(100, 1070), null, new(1900, 1070), RoadType.Street);
        Assert.True(c.BuildTrack(new(toEdge ? 4 : 100, 1000), null, new(1000, 1000)), c.LastMessage);
        Assert.True(c.BuildTrack(new(1000, 1000), null, new(1900, 1000)), c.LastMessage);
        return c;
    }

    static void At(City c, double hour, int day = 0)
    {
        c.Clock.Seconds = GameClock.At(day, hour);
        c.SyncClockMarkers();
    }

    static void Run(City c, double seconds, Action each = null)
    {
        int n = (int)(seconds / City.Dt);
        for (int i = 0; i < n; i++)
        {
            c.Tick();
            if (i % 10 == 0) { var bad = c.Rail.Sim.Verify(); Assert.True(bad == null, $"{bad} at {c.Clock.Date:HH:mm:ss}"); }
            each?.Invoke();
        }
    }

    static Stop StopOf(City c, Station st) => c.Transit.Stops[st.Stop];

    // ---------------------------------------------------------------- track

    [Test]
    public static void TrackMustCurveGentlyAndJoinSmoothly()
    {
        var c = Helpers.FlatCity(512);
        Assert.True(c.BuildTrack(new(200, 1000), null, new(1000, 1000)), c.LastMessage);
        var net = c.Rail.Net;
        Assert.Equal(1, net.Tracks.Count(t => t.Alive), "one track");
        Assert.True(net.Tracks[0].MaxSpeed > 30, "straight track is fast");

        // a tight bend is refused, a gentle one is fine
        Assert.False(c.BuildTrack(new(200, 600), new(300, 600), new(300, 700)), "a 100 m quarter turn is too tight");
        Assert.True(c.LastMessage.Contains("tight"), c.LastMessage);
        Assert.True(c.BuildTrack(new(200, 300), new(700, 300), new(1100, 600)), c.LastMessage);

        // carrying on from the end of the line: the new track leaves along the old one, even if the target is off to one side
        Assert.True(c.BuildTrack(new(1000, 1000), null, new(1700, 1250)), c.LastMessage);
        var joined = net.Tracks.Last(t => t.Alive);
        float turn = MathF.Abs(Geo.TurnAngle(new Vector2(1, 0), Geo.Norm(joined.Curve.Deriv(0.001f))));
        Assert.True(turn < 0.05f, $"leaves along the line of the old track (turn {turn:F2})");
        Assert.True(joined.MaxSpeed < 36 && joined.MaxSpeed > 13, $"curves have a speed limit ({joined.MaxSpeed:F0} m/s)");

        // a branch from the middle of a track cuts it and makes a junction; trains can't run between the two branches
        Assert.True(c.BuildTrack(new(600, 1000), null, new(1300, 760)), c.LastMessage);
        var junction = net.Nodes.First(n => n.Alive && Vector2.Distance(n.Pos, new(600, 1000)) < 3);
        Assert.Equal(3, junction.Tracks.Count, "three tracks meet at the new junction");
        int stem = junction.Tracks.First(id => net.Tracks[id].Other(junction.Id) is int o && net.Nodes[o].Pos.X < 500);
        var others = junction.Tracks.Where(id => id != stem).ToList();
        Assert.True(net.Allowed(junction.Id, stem, others[0]) && net.Allowed(junction.Id, stem, others[1]), "both branches lead on from the stem");
        Assert.False(net.Allowed(junction.Id, others[0], others[1]), "no turning back from one branch into the other");

        // tracks can't cross on the flat, or turn sharply off an existing line
        Assert.False(c.BuildTrack(new(800, 900), null, new(800, 1100)), "crossing another track");
        Assert.True(c.LastMessage.Contains("cross") || c.LastMessage.Contains("angle"), c.LastMessage);
        Assert.False(c.BuildTrack(new(400, 1000), new(400, 1200), new(420, 1500)), "a right-angle branch");
    }

    [Test]
    public static void TrackKeepsClearOfBuildingsAndBuildingsOfTrack()
    {
        var c = Helpers.FlatCity(512);
        c.BuildRoad(new(300, 900), null, new(900, 900), RoadType.Street);
        var b = c.PlaceService(ServiceType.GpSurgery, new(600, 925));
        Assert.NotNull(b, c.LastMessage);
        Assert.False(c.BuildTrack(new(200, b.Centre.Y), null, new(1000, b.Centre.Y)), "track through a surgery");
        Assert.True(c.LastMessage.Contains("Buildings") || c.LastMessage.Contains("road"), c.LastMessage);
        Assert.True(c.BuildTrack(new(200, 1000), null, new(1000, 1000)), c.LastMessage);
        c.BuildRoad(new(300, 1060), null, new(900, 1060), RoadType.Street);
        // a lot that would reach back on to the railway is refused
        var onTrack = c.Zones.FitServiceLot(new(600, 1040), 34, 70, out _, out _, out var err);
        Assert.True(onTrack == null && err.Contains("railway"), $"lots keep off the railway ({err})");
    }

    // ---------------------------------------------------------------- level crossings

    [Test]
    public static void RoadsCrossOnLevelCrossingsThatCloseForTrains()
    {
        var c = Helpers.FlatCity(512);
        c.BuildRoad(new(600, 700), null, new(600, 1300), RoadType.Street);     // there first
        Assert.True(c.BuildTrack(new(100, 1000), null, new(1900, 1000)), c.LastMessage);
        c.BuildRoad(new(1300, 700), null, new(1300, 1300), RoadType.Street);   // built across the line afterwards
        var net = c.Rail.Net;
        var track = net.Tracks.First(t => t.Alive);
        Assert.Equal(2, track.Crossings.Count, "two level crossings");
        foreach (var (s, node) in track.Crossings)
        {
            var n = c.Roads.Nodes[node];
            Assert.True(n.Alive && n.RailCrossing && n.Segs.Count == 2, "the road has a crossing point where the railway is");
            Assert.True(Vector2.Distance(n.Pos, track.Center.PointAt(s)) < 3, "at the right place");
        }
        // a shallow crossing or one at a road junction is refused
        c.BuildRoad(new(300, 1100), null, new(900, 1100), RoadType.Street);
        Assert.False(c.BuildTrack(new(100, 1040), null, new(1500, 1160)), "crossing a road at a shallow angle");

        // a car heading over the first crossing is held while a train goes by, then carries on
        var sim = c.Rail.Sim;
        var train = sim.Place(RailNetwork.Dt(track.Id, 1), 150, 4, -1, -1, 0);
        Assert.NotNull(train, "train placed");
        Assert.True(sim.SetRoute(train, track.Id, 1700, -1, 0, 0), "train routed along the line");
        int crossingNode = track.Crossings[0].roadNode;
        int a = c.Roads.NearestSegment(new(600, 800), 5, out float sa), z = c.Roads.NearestSegment(new(600, 1250), 5, out float sz);
        var route = c.Router.Route(a, sa, z, sz, out _);
        int car = -1;
        bool closedSeen = false, onCrossingWhileTrainThere = false, arrived = false;
        c.Traffic.TripEnded += (trip, ok) => { if (trip == 77) arrived = ok; };
        for (int i = 0; i < 1200; i++)
        {
            if (i == 20) car = c.Traffic.Spawn(route, sa, z, sz, 77, 0);
            c.Tick();
            bool closed = sim.CrossingClosed(crossingNode);
            closedSeen |= closed;
            if (car >= 0 && c.Traffic.Vehicles[car].Alive)
            {
                c.Traffic.Pose(c.Traffic.Vehicles[car], out var pos, out _, out _);
                bool trainOver = train.Head > 600 - 150 + 150 - 2 && train.Head - train.Length < 600 + 2;   // the train spans x = 600
                if (trainOver && MathF.Abs(pos.Y - 1000) < 3.5f) onCrossingWhileTrainThere = true;
            }
        }
        Assert.True(closedSeen, "the barriers came down");
        Assert.True(c.Traffic.LevelCrossingStops >= 1, "the car was held at the crossing");
        Assert.False(onCrossingWhileTrainThere, "the car was never on the crossing with the train");
        Assert.True(arrived, "the car got across afterwards");
        Assert.False(sim.CrossingClosed(crossingNode), "and the barriers went back up");
    }

    // ---------------------------------------------------------------- stations and depots

    /// <summary>On hilly ground a road is ramped to meet the track, and neither buries the other.</summary>
    [Test]
    public static void LevelCrossingsMeetOnHills()
    {
        var c = Phase6Tests.Town();
        DemoRail.Build(c);
        int seen = 0;
        foreach (var t in c.Rail.Net.Tracks.Where(t => t.Alive))
            foreach (var (s, node) in t.Crossings)
            {
                seen++;
                Assert.True(MathF.Abs(c.Roads.Nodes[node].Height - t.HeightAtS(s)) < 0.06f, $"the road meets the track ({c.Roads.Nodes[node].Height:F2} m against {t.HeightAtS(s):F2} m)");
                for (float q = MathF.Max(0, s - 36); q < MathF.Min(t.Length, s + 36); q += 3)
                    Assert.True(c.Terrain.HeightAt(t.Center.PointAt(q)) < t.HeightAtS(q) + 0.25f, $"the track isn't buried {q - s:F0} m from the crossing ({c.Terrain.HeightAt(t.Center.PointAt(q)):F2} m of ground, track at {t.HeightAtS(q):F2} m)");
            }
        Assert.True(seen > 0, "the demo railway has level crossings");
    }

    [Test]
    public static void StationsDepotsAndTheMainLineBecomeStops()
    {
        var c = Line(toEdge: true);
        var net = c.Rail.Net;
        Assert.True(net.Nodes.Any(n => n.Alive && n.Portal), "track to the edge of the map is a main-line connection");
        var st = c.BuildStation(new(600, 1030));
        Assert.NotNull(st, c.LastMessage);
        var stop = StopOf(c, st);
        Assert.True(stop.Alive && stop.Kind == StopKind.Station && stop.Station == st.Id, "the station has a stop");
        Assert.True(stop.Seg >= 0 && Vector2.Distance(stop.Pos, new(600, 1000)) < 30, "people reach it from the road beside it");
        Assert.True(st.Entrance.Y > 1000, "the station building is on the side that was clicked");
        Assert.True(c.Transit.Stops.Any(s => s.Alive && s.Portal >= 0 && s.Name.StartsWith("Main line")), "the main line is a stop trains can run to");
        Assert.Equal(null, c.BuildStation(new(700, 1030)), "another station right next to it");
        Assert.Equal(null, c.BuildStation(new(600, 500)), "a station away from the track");
        var depot = c.BuildTrainDepot(new(1500, 970));
        Assert.NotNull(depot, c.LastMessage);
        // lifting the track takes the station and its stop with it
        c.RemoveTrack(st.Track);
        c.Transit.RebuildNow();
        Assert.False(st.Alive || stop.Alive, "station and stop go with the track");
    }

    // ---------------------------------------------------------------- signalling

    [Test]
    public static void OnlyOneTrainInEachBlock()
    {
        var c = Line();
        var net = c.Rail.Net; var sim = c.Rail.Sim;
        var east = net.Tracks.First(t => t.Alive && net.Nodes[t.B].Pos.X > 1500);
        var west = net.Tracks.First(t => t.Alive && net.Nodes[t.A].Pos.X < 500);
        Assert.True(net.BlocksOn(RailNetwork.Dt(west.Id, 1)) >= 3, "a 900 m track has several signal blocks");
        // one train stands on the eastern track; another comes up behind it
        var ahead = sim.Place(RailNetwork.Dt(east.Id, 1), 500, 4, -1, -1, 0);
        var behind = sim.Place(RailNetwork.Dt(west.Id, 1), 120, 4, -1, -1, 1);
        Assert.True(ahead != null && behind != null, "both placed");
        Assert.Equal(null, sim.Place(RailNetwork.Dt(east.Id, 1), 480, 4, -1, -1, 2), "no room where a train already stands");
        Assert.True(sim.SetRoute(behind, east.Id, 800, -1, 0, 0), "routed past the standing train");
        Run(c, 240);
        Assert.True(behind.Speed < 0.1f && !behind.Arrived, "the second train is held at a signal");
        float gap = (900 + 500 - ahead.Length) - behind.Head;
        Assert.True(gap > 5 && gap < 500, $"it stopped behind the first, a block or less back (gap {gap:F0} m)");
        Assert.True(sim.SignalStops >= 1, "a signal stop was counted");
        // the first moves off: the second follows and reaches its target
        Assert.True(sim.SetRoute(ahead, east.Id, 880, -1, c.Clock.Seconds, 0), "first train moves on");
        Run(c, 400);
        Assert.True(ahead.Arrived, "first train arrived");
        Assert.False(behind.Arrived, "the second can't reach a point the first is standing on");
        Assert.True(behind.Head > 900 + 300, $"but it has closed up behind it ({behind.Head:F0})");
    }

    [Test]
    public static void TrainsTakeTurnsAtAJunction()
    {
        var c = Line();
        Assert.True(c.BuildTrack(new(1000, 1000), null, new(1850, 580)), c.LastMessage);
        var net = c.Rail.Net; var sim = c.Rail.Sim;
        var junction = net.Nodes.First(n => n.Alive && Vector2.Distance(n.Pos, new(1000, 1000)) < 3);
        Assert.Equal(3, junction.Tracks.Count, "junction");
        var west = net.Tracks.First(t => t.Alive && (net.Nodes[t.A].Pos.X < 500 || net.Nodes[t.B].Pos.X < 500));
        var main = net.Tracks.First(t => t.Alive && t.Id != west.Id && MathF.Abs(net.Nodes[t.Other(junction.Id)].Pos.Y - 1000) < 5);
        var branch = net.Tracks.First(t => t.Alive && t.Id != west.Id && t.Id != main.Id);
        // two trains come in towards the junction from the main line and the branch, both for the west
        int mainIn = RailNetwork.Dt(main.Id, main.B == junction.Id ? 1 : -1), branchIn = RailNetwork.Dt(branch.Id, branch.B == junction.Id ? 1 : -1);
        var t1 = sim.Place(mainIn, 300, 6, -1, -1, 0);
        var t2 = sim.Place(branchIn, net.LengthOf(branchIn) - 600, 6, -1, -1, 1);
        Assert.True(t1 != null && t2 != null, "placed");
        Assert.True(sim.SetRoute(t1, west.Id, 300, -1, 0, 0) && sim.SetRoute(t2, west.Id, 600, -1, 0, 0), "both routed through the junction");
        int nodeBlock = net.NodeBlock(junction.Id);
        var holders = new HashSet<int>();
        Run(c, 600, () => { int o = sim.OwnerOf(nodeBlock); if (o >= 0) holders.Add(o); });
        Assert.Equal(2, holders.Count, "each train held the junction in turn");
        Assert.True(t1.Arrived || t2.Arrived, "at least the first through arrived");
        Assert.Equal(0L, sim.BlockClashes, "no two trains ever shared a block");
    }

    // ---------------------------------------------------------------- lines

    static (City c, Line line, Station[] st) ThreeStationLine(bool toEdge = false, int trains = 2)
    {
        var c = Line(toEdge);
        var a = c.BuildStation(new(350, 1030)); Assert.NotNull(a, c.LastMessage);
        var b = c.BuildStation(new(1250, 1030)); Assert.NotNull(b, c.LastMessage);
        var d = c.BuildStation(new(1750, 1030)); Assert.NotNull(d, c.LastMessage);
        Assert.NotNull(c.BuildTrainDepot(new(700, 960)), c.LastMessage);
        var stops = new List<int> { a.Stop, b.Stop, d.Stop };
        if (toEdge) stops.Insert(0, c.PortalStopNear(new(4, 1000)));
        var line = c.CreateLine(TransitMode.Train, stops);
        Assert.NotNull(line, c.LastMessage);
        line.Vehicles = trains;
        c.Transit.MarkDirty(line);
        return (c, line, new[] { a, b, d });
    }

    [Test]
    public static void TrainLineRunsToItsTimetable()
    {
        var (c, line, st) = ThreeStationLine();
        At(c, 5.5);
        c.Tick();
        Assert.True(line.Ok, $"line runs: {line.Problem}");
        Assert.Equal(2, line.Allocated, "two trains from the depot");
        Assert.Equal(400, line.Capacity, "four cars of 100");
        Assert.True(line.CycleSeconds > 300 && line.CycleSeconds < 1500, $"sensible round trip ({line.CycleSeconds:F0} s)");
        var sim = c.Rail.Sim;
        var linesUsed = new HashSet<int>();
        int maxOnMap = 0;
        Run(c, 6 * 3600, () =>
        {
            foreach (var t in sim.Trains) if (t.Alive && !t.Outside && t.Speed > 5) linesUsed.Add(sim.HeadSpot(t).dt);
            maxOnMap = Math.Max(maxOnMap, sim.OnMap);
        });
        Assert.Equal(2, maxOnMap, "both trains came out");
        Assert.True(line.RunsToday >= 20, $"runs both ways all morning ({line.RunsToday})");
        Assert.True(line.Punctuality > 0.85f, $"on time ({line.Punctuality:P0} of {line.LateCount} calls)");
        Assert.True(linesUsed.Any(d => RailNetwork.DirOf(d) > 0) && linesUsed.Any(d => RailNetwork.DirOf(d) < 0), "trains run on the left-hand line each way (they change ends at the terminus)");
        Assert.Equal(0L, sim.BlockClashes, "no block clashes");
        // longer trains
        c.SetCars(line, 8);
        Assert.Equal(800, line.Capacity, "eight cars of 100");
        // at night they go back to the depot
        Run(c, 13 * 3600);
        Assert.True(c.Clock.HourOfDay < 2, "past midnight");
        Assert.Equal(0, sim.OnMap, "trains are back in the depot overnight");
        Assert.True(c.Council.Current.FleetCosts > 0, "running costs were charged");
    }

    [Test]
    public static void JourneyPlannerUsesTrainsAndBusesTogether()
    {
        var (c, line, st) = ThreeStationLine();
        // a bus from the north of the map down to the middle station
        c.BuildRoad(new(1250, 1070), null, new(1250, 1900), RoadType.Street);
        var b1 = c.BuildStop(new(1255, 1850), StopKind.Bus); var b2 = c.BuildStop(new(1255, 1100), StopKind.Bus);
        Assert.True(b1 != null && b2 != null, c.LastMessage);
        c.Settings.FastGrowth = true;
        var busDepot = c.PlaceService(ServiceType.BusDepot, new(700, 1100));
        Assert.NotNull(busDepot, c.LastMessage);
        busDepot.Jobs = 0;   // no townspeople in this test: the depot runs itself
        var bus = c.CreateLine(TransitMode.Bus, new[] { b1.Id, b2.Id });
        At(c, 7.5);
        c.Tick();
        Assert.True(line.Ok && bus.Ok, $"{line.Problem} {bus.Problem}");
        // station to station
        var j = c.Transit.Planner.Plan(new(350, 1080), new(1750, 1080), c.Clock.Seconds);
        Assert.NotNull(j, "a train journey is found");
        Assert.True(j.Rides == 1 && j.Legs.Any(l => l.Ride && l.Line == line.Id), "one ride, by train");
        Assert.True(j.Duration < 25 * 60, $"quick, even with a wait of up to a quarter of an hour ({j.Duration / 60:F0} min)");
        // bus then train
        var j2 = c.Transit.Planner.Plan(new(1250, 1880), new(350, 1080), c.Clock.Seconds);
        Assert.NotNull(j2, "a bus and train journey is found");
        var rides = j2.Legs.Where(l => l.Ride).ToList();
        Assert.True(rides.Count == 2 && rides[0].Line == bus.Id && rides[1].Line == line.Id, "bus first, then the train");
    }

    [Test]
    public static void MainLineBringsVisitorsAndCommuters()
    {
        var (c, line, st) = ThreeStationLine(toEdge: true, trains: 3);
        At(c, 6.5);
        c.Tick();
        Assert.True(line.Ok, $"line runs: {line.Problem}");
        var rail = c.Rail;
        Assert.True(rail.MainLineOk, "the town is on the main line");
        double fares0 = c.Council.Current.Fares;
        rail.BookInbound(GameClock.At(0, 7.2), 300, 1.5f);      // day trippers who stay an hour and a half
        rail.BookInbound(GameClock.At(0, 7.4), 250, 0);         // residents coming home
        rail.BookOutbound(GameClock.At(0, 7.0), st[2].Stop, 120); // residents off to work elsewhere
        Run(c, 5 * 3600);
        Assert.Equal(550, rail.InToday, "everyone booked came in by train");
        Assert.True(rail.OutToday >= 120 + 250, $"commuters and most day trippers left again by train ({rail.OutToday})");
        Assert.True(c.Council.Current.Fares - fares0 > 800 * line.Fare * Railway.OutsideFareFactor, "they paid long-distance fares");
        Assert.True(c.Rail.Sim.Trains.Any(t => t.Alive), "trains are out");
        Assert.Equal(0L, c.Rail.Sim.BlockClashes, "no block clashes");
        Assert.True(line.Punctuality > 0.8f, $"on time ({line.Punctuality:P0})");
    }

    // ---------------------------------------------------------------- saving

    [Test]
    public static void RailwaySurvivesSavingAndOldSavesLoad()
    {
        var (c, line, st) = ThreeStationLine(toEdge: true);
        c.BuildRoad(new(1500, 800), null, new(1500, 1200), RoadType.Street);
        c.SetCars(line, 6);
        At(c, 9);
        Run(c, 1800);
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var c2 = SaveGame.Load(ms);
        var n1 = c.Rail.Net; var n2 = c2.Rail.Net;
        Assert.Equal(n1.Tracks.Count(t => t.Alive), n2.Tracks.Count(t => t.Alive), "tracks");
        Assert.True(MathF.Abs(n1.TotalLength() - n2.TotalLength()) < 0.5f, "same length of track");
        Assert.Equal(3, n2.Stations.Count(s => s.Alive), "stations");
        Assert.Equal(1, n2.Depots.Count(d => d.Alive), "depot");
        Assert.Equal(st[0].Name, n2.Stations[st[0].Id].Name, "station names");
        Assert.True(n2.Tracks.Sum(t => t.Crossings.Count) == n1.Tracks.Sum(t => t.Crossings.Count) && n2.Tracks.Sum(t => t.Crossings.Count) >= 1, "level crossings");
        var l2 = c2.Transit.Lines[line.Id];
        Assert.True(l2.Mode == TransitMode.Train && l2.Cars == 6 && l2.Stops.SequenceEqual(line.Stops), "the train line");
        Assert.True(c2.Transit.Stops.Any(s => s.Alive && s.Portal >= 0), "main line stop");
        Run(c2, 2 * 3600);
        Assert.True(l2.Ok && l2.RunsToday > 0, $"trains run again after loading ({l2.Problem})");

        // a version 7 save (no railway) still loads
        var old = Helpers.FlatCity();
        old.BuildRoad(new(50, 250), null, new(450, 250), RoadType.Street);
        ms = new MemoryStream();
        SaveGame.Save(old, ms, 7);
        ms.Position = 0;
        var loaded = SaveGame.Load(ms);
        Assert.Equal(0, loaded.Rail.Net.Tracks.Count, "no railway in an old save");
        Assert.True(loaded.BuildTrack(new(60, 300), null, new(440, 300)), "and one can be built");
    }
}

public static class Phase7Tests
{
    /// <summary>
    /// Phase 7 gate: the 50,000 city with a main line across the map, a branch, stations, a depot
    /// and level crossings. Three working days driven in full (with a save and load on the way), then a
    /// year in fast-forward. Trains keep to their blocks and timetable, residents and outsiders ride
    /// them, traffic copes with the level crossings, and the council's books survive.
    /// </summary>
    [Test(Slow = true)]
    public static void Phase7_TheRailwayCarriesTheCity()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c, new DemoTown.Options { Leisure = true, City = true });
        var r = DemoRail.Build(c);
        Assert.True(r.Problem == null, $"the railway was built: {r.Problem}");
        c.Settings.FastGrowth = false;
        c.StartDay();
        var net = c.Rail.Net;
        Console.WriteLine($"      {c.Pop.Count:N0} people; main line {r.MainMetres:N0} m, branch {r.BranchMetres:N0} m, {r.MainStations.Count + r.BranchStations.Count} stations, {r.Crossings} level crossings, {net.Nodes.Count(n => n.Alive && n.Portal)} links to the main line");
        Assert.True(r.MainStations.Count >= 3 && r.BranchStations.Count >= 1 && r.Crossings >= 2, "stations on the main line and the branch, and level crossings");
        Assert.True(net.Nodes.Count(n => n.Alive && n.Tracks.Count == 3) >= 1, "a junction");
        Assert.True(r.MainLine != null && r.MainLine.Ok, $"main line service: {r.MainLine?.Problem}");
        Assert.True(r.Local != null && r.Local.Ok, $"branch service: {r.Local?.Problem}");
        Assert.True(c.Rail.MainLineOk, "the city is on the main line");
        int mainId = r.MainLine.Id, localId = r.Local.Id;

        float worstWait = 0; int maxOut = 0, nightTrains = -1;
        var trainTrips = new List<int>(); var inByDay = new List<int>(); var outByDay = new List<int>();
        int crossingStops0 = 0;
        for (int day = 0; day < 4; day++)
        {
            double end = c.Clock.Seconds + 86400;
            int k = 0;
            while (c.Clock.Seconds < end)
            {
                c.Tick();
                if (++k % 20 != 0) continue;
                var sim = c.Rail.Sim;
                var bad = sim.Verify();
                Assert.True(bad == null, $"{bad} at {c.Clock.Date:ddd HH:mm:ss}");
                foreach (var t in sim.Trains) if (t.Alive) worstWait = MathF.Max(worstWait, t.Waited);
                maxOut = Math.Max(maxOut, sim.OnMap);
                if (c.Clock.HourOfDay == 3 && c.Clock.Minute % 60 == 0) nightTrains = sim.Trains.Count(t => t.Alive);
                if (c.Clock.HourOfDay == 23 && c.Clock.Minute % 60 == 50 && trainTrips.Count == day)
                {
                    trainTrips.Add(c.Pop.Today.TrainTrips); inByDay.Add(c.Rail.InToday); outByDay.Add(c.Rail.OutToday);
                }
            }
            var main = c.Transit.Lines[mainId]; var local = c.Transit.Lines[localId];
            Console.WriteLine($"      day {day + 1}: residents' train trips {trainTrips[^1]:N0}, from outside in {inByDay[^1]:N0} out {outByDay[^1]:N0}; main line {main.BoardingsYesterday:N0} boardings, {main.Punctuality:P0} on time; branch {local.BoardingsYesterday:N0}, {local.Punctuality:P0}; " +
                              $"level-crossing stops {c.Traffic.LevelCrossingStops - crossingStops0:N0}; signal stops {c.Rail.Sim.SignalStops}; bus trips {c.Pop.History[^1].BusTrips:N0}; avg late {main.LateSum / Math.Max(1, main.LateCount):F0}s {local.LateSum / Math.Max(1, local.LateCount):F0}s; {sw.Elapsed.TotalSeconds:F0}s");
            crossingStops0 = c.Traffic.LevelCrossingStops;
            if (day == 0)
            {
                // save and load at midnight: the railway and its services carry on
                var ms = new MemoryStream(); SaveGame.Save(c, ms); ms.Position = 0;
                c = SaveGame.Load(ms);
            }
        }
        var m2 = c.Transit.Lines[mainId]; var l2 = c.Transit.Lines[localId];
        Assert.Equal(0L, c.Rail.Sim.BlockClashes, "no two trains ever shared a block");
        Assert.True(maxOut >= 4, $"trains from both lines were out together ({maxOut})");
        Assert.Equal(0, nightTrains, "trains are back in the depot overnight");
        Assert.True(worstWait < 15 * 60, $"no train was stuck at a signal (longest wait {worstWait / 60:F1} min)");
        Assert.True(m2.Punctuality > 0.85f && l2.Punctuality > 0.85f, $"trains run to time (main line {m2.Punctuality:P0}, branch {l2.Punctuality:P0})");
        Assert.True(trainTrips.Skip(1).All(n => n >= 25) && trainTrips.Skip(1).Average() >= 100, $"residents use the trains every day ({string.Join(", ", trainTrips)})");
        Assert.True(inByDay.Skip(1).All(n => n >= 50) && outByDay.Skip(1).All(n => n >= 50), $"visitors come and go by train ({string.Join(", ", inByDay)} in; {string.Join(", ", outByDay)} out)");
        var hist = c.Pop.History.Where(h => h.WorkExpected > 1000).ToList();
        double work = hist.Sum(h => h.WorkArrived) / (double)Math.Max(1, hist.Sum(h => h.WorkExpected));
        Console.WriteLine($"      work attendance {work:P1}; traffic arrived {c.Traffic.Arrived:N0}, failed {c.Traffic.Failed:N0}; fares this month £{m2.FaresMonth + l2.FaresMonth:N0}, train costs £{m2.CostMonth + l2.CostMonth:N0}");
        Assert.True(work > 0.95, "95% of workers still reach work with level crossings in town");
        Assert.True(c.Traffic.Failed < c.Traffic.Arrived * 0.02 && c.Traffic.LevelCrossingStops > 100, "traffic waits at the level crossings and still gets through");

        // a year in fast-forward: trains aren't driven, but fares, running costs and upkeep are still counted
        c.Settings.FastForward = true;
        double funds0 = c.Council.Funds; long in0 = c.Rail.InTotal;
        double low = funds0;
        for (int d = 0; d < 365; d++)
        {
            double end = c.Clock.Seconds + 86400;
            while (c.Clock.Seconds < end) c.Tick();
            low = Math.Min(low, c.Council.Funds);
        }
        Console.WriteLine($"      after a year: funds £{funds0 / 1e6:F1}m → £{c.Council.Funds / 1e6:F1}m (lowest £{low / 1e6:F1}m), {c.Rail.InTotal - in0:N0} arrivals by train, railway upkeep £{c.Rail.UpkeepMonth:N0} a month, {sw.Elapsed.TotalSeconds:F0}s real");
        Assert.True(c.Rail.InTotal - in0 > 20_000, "people keep arriving by train");
        Assert.True(low > 0, "the council stays solvent with a railway to run");
    }
}
