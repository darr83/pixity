using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Traffic;
using Millbrook.Transport;

namespace Millbrook.Tests;

/// <summary>Controllable junctions: lights on and off, signs, lane control and pedestrian crossings.</summary>
public static class JunctionTests
{
    /// <summary>A crossroads at (250, 250): west–east and north–south roads, 200 m arms.</summary>
    static City Crossroads(int main = RoadType.Street, int side = RoadType.Street)
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 250), null, new(450, 250), main);
        c.BuildRoad(new(250, 50), null, new(250, 450), side);
        return c;
    }

    static int NodeAt(City c, Vector2 p) => c.Roads.Nodes.First(n => n.Alive && Vector2.Distance(n.Pos, p) < 2).Id;
    static int SegAt(City c, Vector2 p) => c.Roads.NearestSegment(p, 5, out _);

    static int Drive(City c, Vector2 from, Vector2 to, int id = 1)
    {
        int a = c.Roads.NearestSegment(from, 5, out float sa), b = c.Roads.NearestSegment(to, 5, out float sb);
        var route = c.Router.Route(a, sa, b, sb, out _);
        return route == null ? -1 : c.Traffic.Spawn(route, sa, b, sb, id, 0);
    }

    // ---------------------------------------------------------------- lights

    [Test]
    public static void PlayerCanAddAndRemoveTrafficLights()
    {
        var c = Crossroads();
        int n = NodeAt(c, new(250, 250));
        Assert.Equal(JunctionControl.Priority, c.Roads.Nodes[n].Control, "two streets crossing: give way by default");
        Assert.True(c.SetJunctionControl(n, JunctionControl.Lights), c.LastMessage);
        Assert.Equal(JunctionControl.Lights, c.Roads.Nodes[n].Control, "lights installed");
        c.BuildRoad(new(60, 60), null, new(200, 60), RoadType.Street); // any later road work keeps the choice
        Assert.Equal(JunctionControl.Lights, c.Roads.Nodes[n].Control, "the player's choice sticks");

        // the lights alternate: west and north are never green together, and each gets a turn
        int west = SegAt(c, new(100, 250)), north = SegAt(c, new(250, 100));
        int wIn = LaneGraph.SegDir(west, c.Roads.Segments[west].B == n ? 1 : -1), nIn = LaneGraph.SegDir(north, c.Roads.Segments[north].B == n ? 1 : -1);
        int wGreen = 0, nGreen = 0, both = 0;
        for (int i = 0; i < 1000; i++)
        {
            c.Tick();
            bool w = c.Traffic.IsGreenPublic(n, wIn), no = c.Traffic.IsGreenPublic(n, nIn);
            if (w) wGreen++; if (no) nGreen++; if (w && no) both++;
        }
        Assert.True(wGreen > 200 && nGreen > 200 && both == 0, $"greens alternate (west {wGreen}, north {nGreen}, together {both})");

        // a longer green
        Assert.True(c.SetGreenTime(n, 40), c.LastMessage);
        wGreen = 0;
        for (int i = 0; i < 880; i++) { c.Tick(); // 440 s: five cycles
            if (c.Traffic.IsGreenPublic(n, wIn)) wGreen++; }
        Assert.True(wGreen is > 380 and < 420, $"40 s of green in an 88 s cycle ({wGreen / 2f:F0} s)");

        Assert.True(c.SetJunctionControl(n, JunctionControl.Priority), c.LastMessage);
        Assert.Equal(JunctionControl.Priority, c.Roads.Nodes[n].Control, "lights removed");
        for (int i = 0; i < 300; i++) { c.Tick(); Assert.True(c.Traffic.IsGreenPublic(n, wIn), "no lights: never red"); }

        // lights where the game would not have put any, and back to automatic
        var big = Crossroads(RoadType.ARoad, RoadType.ARoad);
        int bn = NodeAt(big, new(250, 250));
        Assert.Equal(JunctionControl.Lights, big.Roads.Nodes[bn].Control, "two A-roads crossing get lights by default");
        big.SetJunctionControl(bn, JunctionControl.Priority);
        Assert.Equal(JunctionControl.Priority, big.Roads.Nodes[bn].Control, "the player took them out");
        big.ResetJunction(bn);
        Assert.Equal(JunctionControl.Lights, big.Roads.Nodes[bn].Control, "automatic again");
    }

    // ---------------------------------------------------------------- signs

    /// <summary>Seconds for a lone car from the south to get across while a stream runs west to east.</summary>
    static float CrossingTime(City c)
    {
        int id = 100;
        int car = -1; double start = 0;
        for (int i = 0; i < 2400; i++)
        {
            if (i % 4 == 0) Drive(c, new(60, 248), new(440, 248), id++);
            if (i == 60) { car = Drive(c, new(252, 440), new(252, 60), 1); start = c.Clock.Seconds; Assert.True(car >= 0, "the test car set off"); }
            c.Tick();
            if (Environment.GetEnvironmentVariable("DBG") != null && car >= 0) { var v = c.Traffic.Vehicles[car]; Console.WriteLine($"t={c.Clock.Seconds - start:F1} pos={v.Pos:F1} sp={v.Speed:F1} deny={v.Deny} wait={v.Wait:F1} ridx={v.RouteIdx} active={c.Traffic.Active}"); }
            if (car >= 0 && !c.Traffic.Vehicles[car].Alive) return (float)(c.Clock.Seconds - start);
        }
        return float.PositiveInfinity;
    }

    [Test]
    public static void GiveWayAndPrioritySignsDecideWhoGoesFirst()
    {
        // two equal streets: by default nobody has priority
        var giveWay = Crossroads();
        int n = NodeAt(giveWay, new(250, 250));
        int south = SegAt(giveWay, new(250, 400)), north = SegAt(giveWay, new(250, 100));
        Assert.True(giveWay.SetSign(south, n, ApproachSign.GiveWay), giveWay.LastMessage);
        Assert.True(giveWay.SetSign(north, n, ApproachSign.GiveWay), giveWay.LastMessage);
        var ranks = giveWay.Lanes.ConnectorsByNode[n].Select(id => giveWay.Lanes.Lanes[id]).ToList();
        int sIn = LaneGraph.SegDir(south, giveWay.Roads.Segments[south].B == n ? 1 : -1);
        Assert.True(ranks.Where(l => l.FromSegDir == sIn).All(l => l.ApproachRank < ranks.Where(o => o.FromSegDir != sIn && LaneGraph.SegOf(o.FromSegDir) != north).Min(o => o.ApproachRank)),
            "the road with the give way sign ranks below the main road");
        float waited = CrossingTime(giveWay);

        // the other way round: north–south is the priority road
        var priority = Crossroads();
        n = NodeAt(priority, new(250, 250));
        priority.SetSign(SegAt(priority, new(250, 400)), n, ApproachSign.Priority);
        priority.SetSign(SegAt(priority, new(250, 100)), n, ApproachSign.Priority);
        float straightThrough = CrossingTime(priority);
        Console.WriteLine($"      crossing a busy street: {waited:F0} s behind a give way sign, {straightThrough:F0} s with priority");
        Assert.True(straightThrough < 60, "with priority the car gets across");
        Assert.True(waited > straightThrough + 3, "giving way to a stream of traffic takes longer than having priority");
        Assert.True(!float.IsInfinity(waited), "but it does get across");
    }

    /// <summary>The slowest a lone car from the south gets in the last 12 m before the junction.</summary>
    static float SlowestAtTheLine(City c)
    {
        int car = Drive(c, new(252, 440), new(252, 60));
        Assert.True(car >= 0, "spawned");
        var v = c.Traffic.Vehicles[car];
        float slowest = 99; bool seen = false;
        for (int i = 0; i < 1200 && v.Alive; i++)
        {
            c.Tick();
            var lane = c.Lanes.Lanes[v.Lane];
            if (v.Alive && !lane.IsConnector && v.RouteIdx == 0 && lane.Length - v.Pos < 12) { slowest = MathF.Min(slowest, v.Speed); seen = true; }
        }
        Assert.True(seen && !v.Alive, "the car reached the junction and drove on to the end");
        return slowest;
    }

    [Test]
    public static void StopSignMakesCarsStopEvenWhenTheRoadIsClear()
    {
        var c = Crossroads();
        int n = NodeAt(c, new(250, 250));
        int south = SegAt(c, new(250, 400));
        c.SetSign(south, n, ApproachSign.GiveWay);
        float rolling = SlowestAtTheLine(c);
        Assert.True(c.SetSign(south, n, ApproachSign.Stop), c.LastMessage);
        float stopped = SlowestAtTheLine(c);
        Console.WriteLine($"      slowest speed at the line: give way {rolling * 2.237f:F0} mph, stop {stopped * 2.237f:F0} mph");
        Assert.True(rolling > 2f, "give way on an empty road: the car keeps rolling");
        Assert.True(stopped < 0.3f, "stop sign: the car comes to rest");
    }

    // ---------------------------------------------------------------- lane control

    [Test]
    public static void LaneControlSetsWhichLanesTurn()
    {
        var c = Crossroads(RoadType.DualCarriageway, RoadType.Street);
        int n = NodeAt(c, new(250, 250));
        c.SetJunctionControl(n, JunctionControl.Priority);
        int west = SegAt(c, new(100, 250));
        var ws = c.Roads.Segments[west];
        int wIn = LaneGraph.SegDir(west, ws.B == n ? 1 : -1);
        Assert.Equal(2, ws.LanesInto(ws.EndAt(n)), "two lanes into the junction");
        Assert.Equal((int)TurnBits.All, (int)LaneGraph.TurnsAvailable(c.Roads, ws, n), "left, straight on and right are all possible");

        List<(int lane, Turn turn)> Movements() => c.Lanes.ConnectorsByNode[n].Select(id => c.Lanes.Lanes[id]).Where(l => l.FromSegDir == wIn)
            .Select(l => (c.Lanes.Lanes[l.From].Index, l.Turn)).OrderBy(x => x).ToList();

        // automatic: centre lane straight + right, kerbside lane straight + left
        var auto = Movements();
        Assert.True(auto.Contains((0, Turn.Right)) && auto.Contains((0, Turn.Straight)) && auto.Contains((1, Turn.Straight)) && auto.Contains((1, Turn.Left)) && auto.Count == 4, "automatic lanes");

        // a right-turn-only lane
        Assert.True(c.SetLaneTurns(west, n, new[] { TurnBits.Right, (byte)(TurnBits.Straight | TurnBits.Left) }), c.LastMessage);
        ws = c.Roads.Segments[west];
        var set = Movements();
        Assert.True(set.SequenceEqual(new[] { (0, Turn.Right), (1, Turn.Left), (1, Turn.Straight) }), "centre lane right only: " + string.Join(" ", set));
        // cars still get where they are going: straight on from the centre lane side means changing lane
        for (int i = 0; i < 6; i++) { Drive(c, new(60, 247), new(440, 247), i + 1); for (int k = 0; k < 40; k++) c.Tick(); }
        Drive(c, new(60, 247), new(248, 440), 50); // and a right turn (driving on the left: west to south is a right turn)
        for (int i = 0; i < 1500 && c.Traffic.Active > 0; i++) c.Tick();
        Assert.Equal(7L, c.Traffic.Arrived, "everyone arrived");
        Assert.Equal(0L, c.Traffic.Failed, "nobody got stuck");

        // no right turn at all: the router stops using it
        Assert.True(c.SetLaneTurns(west, n, new[] { TurnBits.Straight, (byte)(TurnBits.Straight | TurnBits.Left) }), c.LastMessage);
        Assert.True(Movements().All(m => m.turn != Turn.Right), "right turn banned");
        int a = c.Roads.NearestSegment(new(60, 247), 5, out float sa), b = c.Roads.NearestSegment(new(248, 440), 5, out float sb);
        var route = c.Router.Route(a, sa, b, sb, out _);
        Assert.True(route == null || !route.Zip(route.Skip(1)).Any(p => p.First == wIn && LaneGraph.SegOf(p.Second) == SegAt(c, new(250, 400))), "no route turns right there");

        // nonsense is refused, and automatic comes back
        Assert.False(c.SetLaneTurns(west, n, new byte[] { 0, 0 }), "lanes that lead nowhere are refused");
        Assert.False(c.SetLaneTurns(west, n, new byte[] { TurnBits.All }), "wrong number of lanes is refused");
        Assert.True(c.SetLaneTurns(west, n, null), c.LastMessage);
        Assert.True(Movements().SequenceEqual(auto), "automatic again");
    }

    // ---------------------------------------------------------------- crossings

    [Test]
    public static void WalkersGoRoundJunctionsAndUseCrossings()
    {
        var c = Crossroads();
        int n = NodeAt(c, new(250, 250));
        int west = SegAt(c, new(100, 250)), east = SegAt(c, new(400, 250)), north = SegAt(c, new(250, 100));
        float kerb = c.Roads.Segments[west].HalfWidth;
        // along the north pavement, west to east: only the north road is crossed, never the main road
        var a = new Spot(new(100, 250 - kerb - 1), west, c.Roads.Segments[west].Center.Closest(new(100, 250), out float s1) * 0 + s1);
        var b = new Spot(new(400, 250 - kerb - 1), east, c.Roads.Segments[east].Center.Closest(new(400, 250), out float s2) * 0 + s2);
        var path = c.Walk.Route(a, b, out float len);
        Assert.True(path.Pts.All(p => p.Y < 250 - kerb + 0.01f), "stays on the north side, off the carriageway of the main road");
        Assert.True(len < 300 * 1.1f, $"no long way round ({len:F0} m)");
        Assert.Equal(0, path.Marks.Length, "no marked crossings yet");

        Assert.True(c.SetCrossing(north, n, Crossing.Zebra), c.LastMessage);
        path = c.Walk.Route(a, b, out _);
        Assert.Equal(1, path.Marks.Length, "uses the zebra over the north road");
        Assert.Equal(RoadSegment.CrossKey(north, c.Roads.Segments[north].EndAt(n)), path.Marks[0].Key, "that zebra");

        // from the south pavement to the north pavement: the main road has to be crossed somewhere;
        // with a zebra on the east arm, walkers cross there
        Assert.True(c.SetCrossing(east, n, Crossing.Zebra), c.LastMessage);
        var south = new Spot(new(100, 250 + kerb + 1), west, s1);
        path = c.Walk.Route(south, b, out _);
        int eastKey = RoadSegment.CrossKey(east, c.Roads.Segments[east].EndAt(n));
        Assert.True(path.Marks.Any(m => m.Key == eastKey), "crosses the main road on the zebra");
        var mark = path.Marks.First(m => m.Key == eastKey);
        Assert.True(mark.D1 - mark.D0 > kerb * 2 - 0.5f, "kerb to kerb");
    }

    [Test]
    public static void DriversStopForPeopleOnAZebra()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 250), null, new(450, 250), RoadType.Street);
        Assert.True(c.BuildCrossing(new(250, 251), Crossing.Zebra), c.LastMessage);
        Assert.Equal(2, c.Roads.Segments.Count(s => s.Alive), "the road is cut at the crossing");
        Assert.Equal(1, c.AllCrossings().Count(), "one crossing");
        var (key, _, pos, _, half) = c.AllCrossings().First();
        Assert.True(Vector2.Distance(pos, new(250, 250)) < 4, "where it was clicked");

        // someone walks from the south pavement west of the crossing to the north pavement east of it
        int west = SegAt(c, new(150, 250)), east = SegAt(c, new(350, 250));
        c.Roads.Segments[west].Center.Closest(new(215, 250), out float sw);
        c.Roads.Segments[east].Center.Closest(new(275, 250), out float se);
        var path = c.Walk.Route(new Spot(new(215, 250 + half + 1.5f), west, sw), new Spot(new(275, 250 - half - 1.5f), east, se), out _);
        Assert.Equal(1, path.Marks.Length, "the walk uses the zebra");
        double start = c.Clock.Seconds;
        int walker = c.Travel.Peds.Add(path, start, 1.3f, -1, 0);
        var w = c.Travel.Peds.All[walker];
        Assert.Equal(0f, w.Extra, "nobody waits at a zebra");
        double on = start + path.Marks[0].D0 / 1.3, off = start + path.Marks[0].D1 / 1.3;

        // a car that would reach the crossing just as the walker steps out
        for (int i = 0; i < 22; i++) c.Tick();
        int car = Drive(c, new(110, 248), new(440, 248));
        var v = c.Traffic.Vehicles[car];
        bool hit = false, held = false; double passed = -1;
        for (int i = 0; i < 900 && v.Alive; i++)
        {
            c.Tick();
            if (!v.Alive) break;
            var lane = c.Lanes.Lanes[v.Lane];
            bool onCrossing = lane.IsConnector || (LaneGraph.SegOf(v.Route[v.RouteIdx]) == east && v.Pos < 4);
            double t = c.Clock.Seconds;
            if (onCrossing && passed < 0) passed = t;
            if (onCrossing && t > on && t < off) hit = true;
            if (v.Deny == 6 && v.Speed < 0.2f) held = true;
            if (Environment.GetEnvironmentVariable("DBG") != null && i % 2 == 0) Console.WriteLine($"t={t - start:F0} lane={v.Lane} conn={lane.IsConnector} pos={v.Pos:F1}/{lane.Length:F1} sp={v.Speed:F1} deny={v.Deny} wait={v.Wait:F1} granted={v.Granted} ridx={v.RouteIdx}");
        }
        Console.WriteLine($"      walker on the zebra {on - start:F0}–{off - start:F0} s; car held: {held}, drove over at {passed - start:F0} s");
        Assert.True(held, "the car stopped at the zebra");
        Assert.False(hit, "and did not drive over it while someone was crossing");
        Assert.True(passed >= off, "it went once they were across");
        Assert.True(!v.Alive && c.Traffic.Arrived == 1, "then carried on to the end of the road");
        Assert.True(c.Traffic.CrossingStops >= 1, "counted");
    }

    [Test]
    public static void PushButtonCrossingsMakeWalkersAndDriversTakeTurns()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 250), null, new(450, 250), RoadType.ARoad);
        Assert.True(c.BuildCrossing(new(250, 250), Crossing.Signal), c.LastMessage);
        var (key, kind, _, _, half) = c.AllCrossings().First();
        Assert.Equal(Crossing.Signal, kind, "push-button crossing");
        int west = SegAt(c, new(150, 250)), east = SegAt(c, new(350, 250));
        c.Roads.Segments[west].Center.Closest(new(225, 250), out float sw);
        c.Roads.Segments[east].Center.Closest(new(275, 250), out float se);
        var from = new Spot(new(225, 250 + half + 2f), west, sw); var to = new Spot(new(275, 250 - half - 2f), east, se);
        var path = c.Walk.Route(from, to, out _);
        Assert.Equal(1, path.Marks.Length, "the walk uses the crossing");

        double now = c.Clock.Seconds;
        var peds = c.Travel.Peds;
        var first = peds.All[peds.Add(path, now, 1.3f, -1, 0)];
        Assert.True(MathF.Abs(first.Extra - CrossingControl.ButtonDelay) < 0.01f, $"press the button and wait a moment ({first.Extra:F1} s)");
        var second = peds.All[peds.Add(path, now + 2, 1.3f, -1, 1)];
        Assert.True(second.Extra < first.Extra, "someone just behind crosses on the same green man");
        var late = peds.All[peds.Add(path, now + 20, 1.3f, -1, 2)];
        Assert.True(late.Extra > 10, $"someone who just missed it waits while the traffic has its turn ({late.Extra:F0} s)");

        // the walker stands at the kerb while waiting
        double reach = now + path.Marks[0].D0 / 1.3;
        var p0 = peds.Where(first, reach + 0.5, out _); var p1 = peds.Where(first, reach + 2.5, out _);
        Assert.True(Vector2.Distance(p0, p1) < 0.01f, "waiting at the kerb");
        var done = peds.Where(first, now + path.Length / 1.3 + first.Extra + 1, out _);
        Assert.True(Vector2.Distance(done, to.Pos) < 0.5f, "and still gets there");

        // cars are held while the green man shows, and go between
        double green = reach + first.Extra;
        Assert.False(c.Crossings.Busy(key, green - 5), "traffic flows before the button is pressed");
        Assert.True(c.Crossings.Busy(key, green + 1), "red for traffic on the green man");
        Assert.True(c.Crossings.GreenMan(key, green + 1), "green man showing");
        Assert.False(c.Crossings.Busy(key, green + TrafficSim.PedGreen + CrossingControl.AfterGreen + 2), "then traffic goes again");

        // at traffic lights a signalled crossing becomes a stage of the lights
        var x = Crossroads(RoadType.ARoad, RoadType.ARoad);
        int n = NodeAt(x, new(250, 250));
        int north = SegAt(x, new(250, 100));
        Assert.True(x.SetCrossing(north, n, Crossing.Signal), x.LastMessage);
        var ins = x.Roads.Nodes[n].Segs.Select(sid => LaneGraph.SegDir(sid, x.Roads.Segments[sid].B == n ? 1 : -1)).ToList();
        int man = 0, clash = 0;
        for (int i = 0; i < 1200; i++)
        {
            x.Tick();
            if (!x.Traffic.PedGreenAt(n, x.Clock.Seconds)) continue;
            man++;
            if (ins.Any(sd => x.Traffic.IsGreenPublic(n, sd))) clash++;
        }
        Assert.True(man > 50, $"the green man gets a turn ({man / 2f:F0} s in ten minutes)");
        Assert.Equal(0, clash, "all traffic is held while people cross");
        float wait = x.Traffic.PedWait(n, x.Clock.Seconds);
        Assert.True(wait >= 0 && wait < 70, "walkers know how long until the green man");
    }

    // ---------------------------------------------------------------- saving

    [Test]
    public static void JunctionControlIsSavedAndOldSavesStillLoad()
    {
        var c = Crossroads(RoadType.DualCarriageway, RoadType.Street);
        int n = NodeAt(c, new(250, 250));
        int west = SegAt(c, new(100, 250)), south = SegAt(c, new(250, 400)), north = SegAt(c, new(250, 100));
        c.SetJunctionControl(n, JunctionControl.Lights);
        c.SetGreenTime(n, 30);
        c.SetSign(south, n, ApproachSign.Stop);
        c.SetLaneTurns(west, n, new[] { TurnBits.Right, (byte)(TurnBits.Straight | TurnBits.Left) });
        c.SetCrossing(north, n, Crossing.Zebra);
        c.SetCrossing(south, n, Crossing.Signal);

        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        var dn = d.Roads.Nodes[n];
        Assert.True(dn.Control == JunctionControl.Lights && dn.ControlLocked && dn.GreenSeconds == 30, "lights and their timing");
        var ds = d.Roads.Segments[south]; var dw = d.Roads.Segments[west]; var dno = d.Roads.Segments[north];
        Assert.Equal(ApproachSign.Stop, ds.Sign[ds.EndAt(n)], "stop sign");
        Assert.Equal(Crossing.Signal, ds.Cross[ds.EndAt(n)], "push-button crossing");
        Assert.Equal(Crossing.Zebra, dno.Cross[dno.EndAt(n)], "zebra");
        Assert.True(dw.LaneTurns[dw.EndAt(n)].SequenceEqual(new[] { TurnBits.Right, (byte)(TurnBits.Straight | TurnBits.Left) }), "lane control");
        Assert.True(MathF.Abs(dno.TrimA - c.Roads.Segments[north].TrimA) < 0.001f && MathF.Abs(dno.TrimB - c.Roads.Segments[north].TrimB) < 0.001f, "stop lines in the same place");
        Assert.Equal(c.Lanes.Lanes.Count, d.Lanes.Lanes.Count, "same lanes through the junction");

        // a save from before this update (version 6): no signs, crossings or lane control, junctions as they were
        var plain = Crossroads(RoadType.ARoad, RoadType.Street);
        var old = new MemoryStream();
        SaveGame.Save(plain, old, 6);
        old.Position = 0;
        var e = SaveGame.Load(old);
        Assert.Equal(plain.Roads.Segments.Count, e.Roads.Segments.Count, "the old save loads");
        Assert.True(e.Roads.Segments.All(s => s.Sign[0] == ApproachSign.Auto && s.Sign[1] == ApproachSign.Auto && s.Cross[0] == Crossing.None && s.Cross[1] == Crossing.None && s.LaneTurns[0] == null && s.LaneTurns[1] == null), "nothing new set");
        Assert.Equal(plain.Roads.Nodes[NodeAt(plain, new(250, 250))].Control, e.Roads.Nodes[NodeAt(e, new(250, 250))].Control, "same junction control as before");
        Assert.True(!e.AllCrossings().Any(), "no crossings");
    }
}
