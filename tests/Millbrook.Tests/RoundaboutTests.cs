using System.Numerics;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Traffic;

namespace Millbrook.Tests;

/// <summary>Roundabouts with lane control, two lanes round the ring, crossings on the arms and traffic lights.</summary>
public static class RoundaboutTests
{
    static readonly Vector2 Mid = new(250, 250);

    /// <summary>Two roads crossing at (250, 250) with a roundabout on the crossing.</summary>
    static City Roundabout(int type = RoadType.DualCarriageway, float radius = 28)
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(30, 250), null, new(470, 250), type);
        c.BuildRoad(new(250, 30), null, new(250, 470), type);
        Assert.True(c.BuildRoundabout(Mid, radius), c.LastMessage);
        return c;
    }

    static int Rb(City c) => c.RoundaboutAt(Mid);
    static int SegAt(City c, Vector2 p) => c.Roads.NearestSegment(p, 5, out _);
    /// <summary>The ring node a road meets, coming from p.</summary>
    static int EntryOf(City c, int seg) { var s = c.Roads.Segments[seg]; return c.Roads.Nodes[s.A].RoundaboutId >= 0 ? s.A : s.B; }

    static bool InnerRingLane(City c, int laneId)
    {
        var l = c.Lanes.Lanes[laneId];
        if (l.IsConnector || !RoadType.IsRing(c.Roads.Segments[l.Seg].Type)) return false;
        var lanes = c.Lanes.LanesOf(LaneGraph.SegDir(l.Seg, l.Dir));
        if (lanes.Length < 2) return false;
        float Dist(int id) => Vector2.Distance(c.Lanes.Lanes[id].Path.PointAt(c.Lanes.Lanes[id].Length * 0.5f), Mid);
        return Dist(laneId) < lanes.Where(x => x != laneId).Min(Dist);
    }

    /// <summary>Drives one car from a to b and reports which lanes it used: (got there, used the inner lane of the ring, lane index on the road in at the ring).</summary>
    static (bool arrived, bool inner, int approachLane) Trip(City c, Vector2 a, Vector2 b)
    {
        int sa = c.Roads.NearestSegment(a, 5, out float pa), sb = c.Roads.NearestSegment(b, 5, out float pb);
        var route = c.Router.Route(sa, pa, sb, pb, out _);
        Assert.True(route != null, "route");
        long before = c.Traffic.Arrived;
        int vid = c.Traffic.Spawn(route, pa, sb, pb, 1, 0);
        Assert.True(vid >= 0, "car spawned");
        var v = c.Traffic.Vehicles[vid];
        bool inner = false; int approach = -1;
        for (int i = 0; i < 600 && v.Alive; i++)
        {
            int prev = v.Lane;
            c.Tick();
            if (!v.Alive) break;
            if (InnerRingLane(c, v.Lane)) inner = true;
            var pl = c.Lanes.Lanes[prev];
            if (c.Lanes.Lanes[v.Lane].IsConnector && !pl.IsConnector && pl.Seg == sa) approach = pl.Index;
        }
        return (c.Traffic.Arrived > before, inner, approach);
    }

    // ---------------------------------------------------------------- lanes

    [Test]
    public static void RingCanHaveTwoLanes()
    {
        var c = Roundabout();
        int rb = Rb(c);
        Assert.True(rb >= 0, "found the roundabout");
        Assert.Equal(1, c.Roads.RingLanes(rb), "one lane round by default");
        var ring = c.Roads.RingSegments(rb).First();
        Assert.Equal(1, c.Lanes.LanesOf(LaneGraph.SegDir(ring.Id, ring.OneWayDir)).Length, "one lane");
        Assert.True(c.SetRoundaboutLanes(rb, 2), c.LastMessage);
        Assert.Equal(2, c.Roads.RingLanes(rb), "two lanes round");
        Assert.True(c.Roads.RingSegments(rb).All(s => s.Type == RoadType.RoundaboutRing2), "every arc repainted");
        Assert.Equal(2, c.Lanes.LanesOf(LaneGraph.SegDir(ring.Id, ring.OneWayDir)).Length, "two lanes");
        // both lanes of a dual carriageway now feed the ring
        int west = SegAt(c, new(100, 250)), n = EntryOf(c, west);
        var ws = c.Roads.Segments[west];
        int inSd = LaneGraph.SegDir(west, ws.B == n ? 1 : -1);
        Assert.Equal(2, c.Lanes.ConnectorsByNode[n].Count(id => c.Lanes.Lanes[id].FromSegDir == inSd), "both lanes in join the ring");
        Assert.True(c.SetRoundaboutLanes(rb, 1), c.LastMessage);
        Assert.Equal(1, c.Roads.RingLanes(rb), "and back to one");
        Assert.False(c.SetRoundaboutLanes(rb, 1), "no change");

        var small = Roundabout(RoadType.Street, 10);
        Assert.False(small.SetRoundaboutLanes(Rb(small), 2), "a small roundabout has no room for two lanes");
    }

    [Test]
    public static void UntouchedRoundaboutsWorkAsBefore()
    {
        // no lane arrows and one lane round: only the kerbside lane of a dual carriageway enters, as it always has
        var c = Roundabout();
        int west = SegAt(c, new(100, 250)), n = EntryOf(c, west);
        var ws = c.Roads.Segments[west];
        int inSd = LaneGraph.SegDir(west, ws.B == n ? 1 : -1);
        Assert.Equal(1, c.Lanes.ConnectorsByNode[n].Count(id => c.Lanes.Lanes[id].FromSegDir == inSd), "one entry lane");
        Assert.True(c.Lanes.Lanes.All(l => l.RbTurns == 0), "no lane arrows");
        Assert.False(c.RoundaboutSignalled(Rb(c)), "no lights");
    }

    [Test]
    public static void DriversPickTheLaneForTheirExit()
    {
        var c = Roundabout();
        int rb = Rb(c);
        c.SetRoundaboutLanes(rb, 2);
        int west = SegAt(c, new(100, 250)), n = EntryOf(c, west);
        Assert.Equal(TurnBits.All, LaneGraph.TurnsAvailable(c.Roads, c.Roads.Segments[west], n), "from the west: left, ahead and right");
        // from the west (heading east; y points south): north is left, east is ahead, south is right
        var left = Trip(c, new(60, 250), new(250, 60));
        var ahead = Trip(c, new(60, 250), new(440, 250));
        var right = Trip(c, new(60, 250), new(250, 440));
        Assert.True(left.arrived && ahead.arrived && right.arrived, $"all got there ({left.arrived} {ahead.arrived} {right.arrived})");
        Assert.True(!left.inner, "turning left: outer lane");
        Assert.True(right.inner, "turning right: inner lane");
        Assert.Equal(1, left.approachLane, "turning left: kerbside lane in");
        Assert.Equal(0, right.approachLane, "turning right: offside lane in");
    }

    [Test]
    public static void LaneArrowsAtARoundabout()
    {
        var c = Roundabout();
        int rb = Rb(c);
        int west = SegAt(c, new(100, 250)), n = EntryOf(c, west);
        // arrows that leave an exit with no lane are refused
        Assert.False(c.SetLaneTurns(west, n, new[] { TurnBits.Right, TurnBits.Straight }), "nothing marked left");
        Assert.True(c.LastMessage.Contains("left"), c.LastMessage);
        // kerbside lane for left only, offside lane for ahead and right
        Assert.True(c.SetLaneTurns(west, n, new[] { (byte)(TurnBits.Straight | TurnBits.Right), TurnBits.Left }), c.LastMessage);
        var ahead = Trip(c, new(60, 250), new(440, 250));
        var left = Trip(c, new(60, 250), new(250, 60));
        Assert.True(ahead.arrived && left.arrived, "both got there");
        Assert.Equal(0, ahead.approachLane, "going ahead: offside lane (the kerbside lane is left only)");
        Assert.Equal(1, left.approachLane, "turning left: kerbside lane");
        Assert.False(c.SetSign(west, n, ApproachSign.Stop), "no stop signs on a roundabout");
        Assert.False(c.SetLaneTurns(c.Roads.RingSegments(rb).First().Id, c.Roads.RingSegments(rb).First().A, new[] { TurnBits.All }), "no arrows on the ring itself");
        Assert.True(c.ResetRoundabout(rb), c.LastMessage);
        var ws = c.Roads.Segments[west];
        Assert.True(ws.LaneTurns[ws.EndAt(n)] == null, "arrows cleared");
    }

    // ---------------------------------------------------------------- crossings

    [Test]
    public static void CrossingsOnTheArms()
    {
        var c = Roundabout(RoadType.ARoad);
        int west = SegAt(c, new(100, 250)), n = EntryOf(c, west);
        float trim = c.Roads.Segments[west].EndAt(n) == 0 ? c.Roads.Segments[west].TrimA : c.Roads.Segments[west].TrimB;
        Assert.True(c.SetCrossing(west, n, Crossing.Zebra), c.LastMessage);
        var ws = c.Roads.Segments[west];
        float trim2 = ws.EndAt(n) == 0 ? ws.TrimA : ws.TrimB;
        Assert.True(MathF.Abs(trim2 - trim - RoadNetwork.CrossDepth) < 0.01f, "the give-way line moves back to make room");
        int key = RoadSegment.CrossKey(west, ws.EndAt(n));
        var conns = c.Lanes.ConnectorsByNode[n].Select(id => c.Lanes.Lanes[id]).ToList();
        Assert.True(conns.Any(l => l.CrossIn == key), "cars going in drive over the zebra");
        Assert.True(conns.Any(l => l.CrossOut == key), "and so do cars coming out");
        // a brush click near the roundabout puts it on the arm
        int east = SegAt(c, new(400, 250));
        var es = c.Roads.Segments[east]; int en = EntryOf(c, east);
        var near = es.Center.PointAt(es.EndAt(en) == 0 ? es.TrimA + 4 : es.Length - es.TrimB - 4);
        Assert.True(c.BuildCrossing(near, Crossing.Signal), c.LastMessage);
        es = c.Roads.Segments[east];
        Assert.Equal(Crossing.Signal, es.Cross[es.EndAt(en)], "push-button crossing on the east arm");
        Assert.False(c.SetCrossing(c.Roads.RingSegments(Rb(c)).First().Id, n, Crossing.Zebra), "not on the ring itself");
    }

    // ---------------------------------------------------------------- lights

    [Test]
    public static void SignalledRoundabout()
    {
        var c = Roundabout(RoadType.ARoad);
        int rb = Rb(c);
        Assert.True(c.SetRoundaboutSignals(rb, true), c.LastMessage);
        Assert.True(c.RoundaboutSignalled(rb), "signalled");
        int west = SegAt(c, new(100, 250)), n = EntryOf(c, west);
        var ws = c.Roads.Segments[west];
        int armIn = LaneGraph.SegDir(west, ws.B == n ? 1 : -1);
        var ringIn = c.Roads.Segments[c.Roads.Nodes[n].Segs.First(sid => RoadType.IsRing(c.Roads.Segments[sid].Type) && c.Roads.Segments[sid].B == n)];
        int ringSd = LaneGraph.SegDir(ringIn.Id, 1);
        int armGreen = 0, ringGreen = 0, both = 0;
        for (int i = 0; i < 400; i++)
        {
            c.Tick();
            bool a = c.Traffic.IsGreenPublic(n, armIn), r = c.Traffic.IsGreenPublic(n, ringSd);
            if (a) armGreen++; if (r) ringGreen++; if (a && r) both++;
        }
        Assert.True(armGreen > 100 && ringGreen > 100 && both == 0, $"entry and ring take turns (entry {armGreen}, ring {ringGreen}, together {both})");

        // traffic still gets round, every way
        foreach (var (a, b) in new[] { (new Vector2(60, 250), new Vector2(250, 440)), (new(60, 250), new(440, 250)), (new(60, 250), new(250, 60)), (new(250, 440), new(60, 250)) })
            Assert.True(Trip(c, a, b).arrived, $"{a} to {b} through the lights");

        // a push-button crossing on an arm becomes a stage of the lights
        Assert.True(c.SetCrossing(west, n, Crossing.Signal), c.LastMessage);
        int man = 0, clash = 0;
        for (int i = 0; i < 600; i++)
        {
            c.Tick();
            if (!c.Traffic.PedGreenAt(n, c.Clock.Seconds)) continue;
            man++;
            if (c.Traffic.IsGreenPublic(n, armIn) || c.Traffic.IsGreenPublic(n, ringSd)) clash++;
        }
        Assert.True(man > 20 && clash == 0, $"green man with all traffic held ({man} ticks, {clash} clashes)");

        Assert.True(c.SetGreenTime(n, 12), c.LastMessage);
        Assert.True(c.Roads.RingNodes(rb).All(x => x.GreenSeconds == 12), "the timing applies at every entry");
        Assert.True(c.SetRoundaboutSignals(rb, false), c.LastMessage);
        for (int i = 0; i < 100; i++) { c.Tick(); Assert.True(c.Traffic.IsGreenPublic(n, armIn) && c.Traffic.IsGreenPublic(n, ringSd), "no lights: never red"); }
    }

    [Test]
    public static void BusyRoundaboutKeepsMoving()
    {
        // a steady stream from every arm, two lanes and lights: nothing gets stuck for good
        foreach (bool lights in new[] { false, true })
        {
            var c = Roundabout();
            int rb = Rb(c);
            c.SetRoundaboutLanes(rb, 2);
            if (lights) c.SetRoundaboutSignals(rb, true);
            var ends = new[] { new Vector2(40, 250), new(460, 250), new(250, 40), new(250, 460) };
            int spawned = 0;
            for (int t = 0; t < 2400; t++)
            {
                if (t % 6 == 0 && t < 1800)
                {
                    var a = ends[(t / 6) % 4]; var b = ends[(t / 6 + 1 + (t / 24) % 3) % 4];
                    int sa = c.Roads.NearestSegment(a, 5, out float pa), sb = c.Roads.NearestSegment(b, 5, out float pb);
                    var route = c.Router.Route(sa, pa, sb, pb, out _);
                    if (route != null && c.Traffic.Spawn(route, pa, sb, pb, t, 0) >= 0) spawned++;
                }
                c.Tick();
            }
            Assert.True(spawned > 150, $"plenty of traffic ({spawned})");
            Console.WriteLine($"  {(lights ? "lights" : "give way")}: {spawned} spawned, {c.Traffic.Arrived} arrived, {c.Traffic.Failed} failed, {c.Traffic.Detours} detours, avg trip {c.Traffic.TotalTripSeconds / Math.Max(1, c.Traffic.Arrived):F0} s");
            Assert.True(c.Traffic.Arrived >= spawned * 0.95, $"{(lights ? "lights" : "give way")}: {c.Traffic.Arrived} of {spawned} got through, {c.Traffic.Failed} gave up, {c.Traffic.Active} still driving");
        }
    }

    // ---------------------------------------------------------------- saving

    [Test]
    public static void RoundaboutControlIsSaved()
    {
        var c = Roundabout();
        int rb = Rb(c);
        int west = SegAt(c, new(100, 250)), n = EntryOf(c, west);
        c.SetRoundaboutLanes(rb, 2);
        c.SetRoundaboutSignals(rb, true);
        c.SetGreenTime(n, 15);
        c.SetLaneTurns(west, n, new[] { (byte)(TurnBits.Straight | TurnBits.Right), TurnBits.Left });
        c.SetCrossing(west, n, Crossing.Zebra);
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        Assert.Equal(2, d.Roads.RingLanes(rb), "two lanes round");
        Assert.True(d.RoundaboutSignalled(rb), "lights");
        Assert.True(d.Roads.Nodes[n].GreenSeconds == 15, "timing");
        var dw = d.Roads.Segments[west];
        Assert.True(dw.LaneTurns[dw.EndAt(n)].SequenceEqual(new[] { (byte)(TurnBits.Straight | TurnBits.Right), TurnBits.Left }), "lane arrows");
        Assert.Equal(Crossing.Zebra, dw.Cross[dw.EndAt(n)], "zebra");
        Assert.Equal(c.Lanes.Lanes.Count, d.Lanes.Lanes.Count, "same lanes");
        Assert.True(d.Lanes.Lanes.Count(l => l.RbTurns != 0) == c.Lanes.Lanes.Count(l => l.RbTurns != 0), "same lane arrows in the lane graph");

        // a version 6 save of a roundabout still loads as a plain roundabout
        var plain = Roundabout();
        var old = new MemoryStream();
        SaveGame.Save(plain, old, 6);
        old.Position = 0;
        var e = SaveGame.Load(old);
        Assert.Equal(1, e.Roads.RingLanes(Rb(e)), "one lane");
        Assert.False(e.RoundaboutSignalled(Rb(e)), "no lights");
    }
}
