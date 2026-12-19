using System.Numerics;
using Millbrook.Core;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Zoning;

namespace Millbrook.Tests;

/// <summary>The road building update: snapping, new road types, parking, bike lanes and upgrades.</summary>
public static class RoadBuildingTests
{
    // ---------------------------------------------------------------- snapping

    [Test]
    public static void SnapsToRoadEndsFromFurtherThanJunctions()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(300, 200), RoadType.Street);
        var end = c.Roads.Nodes.First(n => n.Alive && Vector2.Distance(n.Pos, new(300, 200)) < 1);
        // 12 m beyond the end, off to the side: still grabs the road end
        var s = c.Roads.SnapDraw(new(310, 207), 4f);
        Assert.Equal(SnapKind.End, s.Kind, "snapped to the road end");
        Assert.Equal(end.Id, s.Node, "the right end");
        Assert.True(s.Tangent.HasValue && Vector2.Dot(s.Tangent.Value, new(1, 0)) > 0.99f, "a road end knows which way the road carries on");
        // the old snap (6 m) would have missed it
        Assert.True(c.Roads.Snap(new(310, 207)).Node < 0, "old snap radius was too small");
    }

    [Test]
    public static void SnapsOntoRoadsAndJoinsNearbyJunctionsInstead()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(400, 200), RoadType.Street);
        c.BuildRoad(new(250, 200), null, new(250, 350), RoadType.Street); // T-junction at (250, 200)
        var onRoad = c.Roads.SnapDraw(new(180, 204), 4f);
        Assert.Equal(SnapKind.Road, onRoad.Kind, "snaps onto the road");
        Assert.True(MathF.Abs(onRoad.Pos.Y - 200) < 0.1f, "onto the centre line");
        var nearJunction = c.Roads.SnapDraw(new(258, 203), 4f);
        Assert.Equal(SnapKind.Junction, nearJunction.Kind, "8 m from a junction joins the junction, not a sliver of road");
    }

    [Test]
    public static void SnapsToASquareJunctionAndGuideLines()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(400, 200), RoadType.Street);
        // drawing from (230, 320) towards the road, slightly off square: snaps to the foot of the perpendicular
        var start = DrawSnap.Free(new(230, 320));
        var s = c.Roads.SnapDraw(new(236, 203), 4f, start);
        Assert.Equal(SnapKind.Road, s.Kind, "onto the road");
        Assert.True(MathF.Abs(s.Pos.X - 230) < 0.2f, $"square on: x = {s.Pos.X}");

        // from the road end, a point nearly straight on snaps onto the straight-on guide
        var end = c.Roads.SnapDraw(new(400, 200), 4f);
        var g = c.Roads.SnapDraw(new(470, 203), 4f, end);
        Assert.Equal(SnapKind.Guide, g.Kind, "guide line");
        Assert.True(MathF.Abs(g.Pos.Y - 200) < 0.01f, "straight on");
        // Shift: 15° steps relative to the road
        var a = c.Roads.SnapDraw(new(470, 230), 4f, end, angleSnap: true);
        float ang = MathF.Atan2(a.Pos.Y - 200, a.Pos.X - 400) * 180 / MathF.PI;
        Assert.True(MathF.Abs(ang - MathF.Round(ang / 15) * 15) < 0.01f, $"angle snapped to 15°: {ang}");
    }

    [Test]
    public static void BuildingFromARoadEndContinuesTheSameRoad()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(300, 200), RoadType.Street);
        var end = c.Roads.SnapDraw(new(305, 203), 4f);
        Assert.True(c.BuildRoad(end.Pos, null, new(450, 260), RoadSpec.Default(RoadType.Street), true), c.LastMessage);
        var n = c.Roads.Nodes[end.Node];
        Assert.Equal(2, n.Segs.Count, "the new road joined the old one's end");
        Assert.Equal(2, c.Roads.Nodes.Count(x => x.Alive && x.Segs.Count == 1), "two dead ends left, no stubs");
    }

    [Test]
    public static void SmoothJoinLinksTwoRoadEndsWithoutAKink()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(200, 200), RoadType.Street);  // heads east
        c.BuildRoad(new(300, 400), null, new(300, 300), RoadType.Street);  // heads north (y decreasing)
        var a = c.Roads.SnapDraw(new(200, 200), 3f); var b = c.Roads.SnapDraw(new(300, 300), 3f);
        var q = c.Roads.SmoothJoin(a.Pos, a.Tangent.Value, b.Pos, b.Tangent.Value);
        Assert.True(q.HasValue, "the two ends can be joined smoothly");
        Assert.True(Vector2.Distance(q.Value, new(300, 200)) < 0.5f, $"bend point where the lines meet: {q}");
        Assert.True(c.BuildRoad(a.Pos, q, b.Pos, RoadSpec.Default(RoadType.Street), true), c.LastMessage);
        Assert.Equal(1, c.Roads.Segments.Count(s => s.Alive && s.Curve.P0 == a.Pos && s.Curve.P3 == b.Pos), "one curved road");
        Assert.True(c.Roads.Nodes[a.Node].Segs.Count == 2 && c.Roads.Nodes[b.Node].Segs.Count == 2, "both ends joined");
    }

    [Test]
    public static void RefusesJunctionsSharperThan20Degrees()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(400, 200), RoadType.Street);
        Assert.True(!c.BuildRoad(new(250, 200), null, new(400, 215), RoadSpec.Default(RoadType.Street), true), "6° junction refused");
        Assert.True(c.LastMessage.Contains("sharp"), c.LastMessage);
        Assert.True(!c.BuildRoad(new(100, 190), null, new(400, 215), RoadSpec.Default(RoadType.Street), true), "shallow crossing refused");
        Assert.True(c.BuildRoad(new(250, 200), null, new(330, 320), RoadSpec.Default(RoadType.Street), true), "56° is fine: " + c.LastMessage);
    }

    // ---------------------------------------------------------------- road types

    [Test]
    public static void OneWayStreetsRunTheWayTheyAreDrawnAndCanBeReversed()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(400, 200), RoadSpec.Default(RoadType.OneWayStreet));
        var s = c.Roads.Segments.Single(x => x.Alive);
        Assert.Equal(2, c.Lanes.LanesOf(LaneGraph.SegDir(s.Id, 1)).Length, "two lanes eastbound");
        Assert.Equal(0, c.Lanes.LanesOf(LaneGraph.SegDir(s.Id, -1)).Length, "none westbound");
        Assert.True(c.Router.Route(s.Id, 20, s.Id, 250, out _) != null, "can drive along it");
        Assert.True(c.ReverseRoads(new[] { s.Id }), c.LastMessage);
        Assert.Equal(0, c.Lanes.LanesOf(LaneGraph.SegDir(s.Id, 1)).Length, "reversed: none eastbound");
        Assert.Equal(2, c.Lanes.LanesOf(LaneGraph.SegDir(s.Id, -1)).Length, "reversed: two westbound");
        // splitting a reversed one-way street keeps its direction
        c.BuildRoad(new(250, 100), null, new(250, 300), RoadType.Street);
        Assert.True(c.Roads.Segments.Where(x => x.Alive && x.Type == RoadType.OneWayStreet).All(x => x.Flip), "both halves still run west");
        Assert.True(!c.BuildRoad(new(100, 300), null, new(400, 300), RoadSpec.Default(RoadType.RoundaboutRing)), "can't draw a roundabout ring as a road");
    }

    [Test]
    public static void AvenueLanesClearTheCentralReservation()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(400, 200), RoadType.Avenue);
        var s = c.Roads.Segments.Single(x => x.Alive);
        var inner = c.Lanes.Lanes[c.Lanes.LanesOf(LaneGraph.SegDir(s.Id, 1))[0]].Path.PointAt(100);
        Assert.True(MathF.Abs(inner.Y - 200) > 1.5f + 1.6f - 0.01f, $"inside lane clear of the 3 m reservation: {inner.Y}");
        Assert.True(MathF.Abs(s.HalfWidth - (1.5f + 2 * 3.25f)) < 0.01f, "half width = reservation + two lanes");
    }

    [Test]
    public static void NewRoadTypesCarryTraffic()
    {
        foreach (int type in new[] { RoadType.CountryLane, RoadType.OneWayStreet, RoadType.Avenue, RoadType.IndustrialRoad })
        {
            var c = Helpers.FlatCity();
            c.BuildRoad(new(60, 200), null, new(440, 200), type);
            c.BuildRoad(new(250, 60), null, new(250, 440), type);
            int a = c.Roads.NearestSegment(new(100, 200), 5, out float sa);
            int b = c.Roads.NearestSegment(new(250, 400), 5, out float sb);
            var route = c.Router.Route(a, sa, b, sb, out _);
            Assert.True(route != null, $"{RoadType.Get(type).Name}: route found");
            int v = c.Traffic.Spawn(route, sa, b, sb, 1, 0);
            Assert.True(v >= 0, "spawned");
            for (int i = 0; i < 900 && c.Traffic.Arrived == 0; i++) c.Tick();
            Assert.Equal(1L, c.Traffic.Arrived, $"{RoadType.Get(type).Name}: car arrived");
        }
    }

    // ---------------------------------------------------------------- kerbside and upgrades

    [Test]
    public static void UpgradingABuiltUpStreetNarrowsThePavementInsteadOfClearingHomes()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), RoadType.HighStreet);
        var z = c.CreateZone(new Vector2[] { new(60, 150), new(440, 150), new(440, 250), new(60, 250) }, ZoneType.Commercial, Style.Shops, Tenure.Private);
        int lots = c.Zones.Lots.Count(l => l.Alive);
        Assert.True(lots > 20, $"shops built: {lots}");
        var high = c.Roads.Segments.Where(s => s.Alive && s.Type == RoadType.HighStreet).Select(s => s.Id).ToList();
        var seg = high[0];
        var spec = new RoadSpec(RoadType.HighStreet, Kerbside.PayAndDisplay, BikeLane.None);
        Assert.Equal(0, c.LotsHitByUpgrade(high, spec).Count, "preview: nothing to clear");
        Assert.True(c.UpgradeRoads(high, spec), c.LastMessage);
        var s = c.Roads.Segments[seg];
        int bays = high.Sum(id => c.Roads.Segments[id].BayCount);
        Assert.True(s.HasBays && bays > 50, $"bays: {bays}");
        Assert.True(MathF.Abs(s.PavementWidth - 1.5f) < 0.01f, $"pavement narrowed from 3.5 m to {s.PavementWidth} m");
        Assert.Equal(lots, c.Zones.Lots.Count(l => l.Alive), "no shops lost");
        // a dual carriageway is too wide to fit: the preview warns, and building it clears the frontage
        var dual = RoadSpec.Default(RoadType.DualCarriageway);
        int hit = c.LotsHitByUpgrade(new[] { seg }, dual).Count;
        Assert.True(hit > 10, $"preview shows lots to clear: {hit}");
        Assert.True(c.UpgradeRoads(new[] { seg }, dual), c.LastMessage);
        Assert.True(c.Zones.Lots.Count(l => l.Alive) <= lots - hit, "those lots were cleared");
    }

    [Test]
    public static void ShoppersUseStreetBaysWhenTheCarParkIsFull()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), new RoadSpec(RoadType.HighStreet, Kerbside.PayAndDisplay, BikeLane.None));
        c.CreateZone(new Vector2[] { new(60, 150), new(440, 150), new(440, 250), new(60, 250) }, ZoneType.Commercial, Style.Offices, Tenure.Private);
        var shop = c.Zones.Buildings.First(b => b.Alive && b.Style == Style.Offices);
        for (int i = 0; i < c.Parking.Spaces(shop); i++) c.Parking.Take(shop.Id);
        Assert.Equal(0, c.Parking.Free(shop), "shop's own spaces full");
        var (secs, money) = c.Parking.Expect(shop);
        Assert.True(secs < 200, $"expects a bay nearby, not circling: {secs:F0} s");
        Assert.True(money > 0, "pay and display costs money");
        int park = c.Parking.Choose(shop, out bool onStreet, out double fee, out int bay);
        Assert.True(onStreet && bay == shop.Seg && fee > 0, $"took a pay-and-display bay outside (bay {bay}, fee {fee})");
        Assert.Equal(1, c.Parking.BaysUsed(bay), "bay counted");

        // with yellow lines instead there are no bays: circle for a space
        c.UpgradeRoads(new[] { shop.Seg }, new RoadSpec(RoadType.HighStreet, Kerbside.DoubleYellow, BikeLane.None));
        c.Parking.Clear();
        for (int i = 0; i < c.Parking.Spaces(shop); i++) c.Parking.Take(shop.Id);
        Assert.True(c.Parking.Expect(shop).seconds >= 300, "no bays: circling");
    }

    [Test]
    public static void YellowLinesStopTerracesParkingOutside()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), RoadType.Street);
        c.CreateZone(new Vector2[] { new(60, 150), new(440, 150), new(440, 250), new(60, 250) }, ZoneType.Residential, Style.Terrace, Tenure.Private);
        var home = c.Zones.Buildings.First(b => b.Alive && b.Style == Style.Terrace);
        Assert.Equal(int.MaxValue, c.Parking.Spaces(home), "unmarked street: park outside");
        c.UpgradeRoads(new[] { home.Seg }, new RoadSpec(RoadType.Street, Kerbside.SingleYellow, BikeLane.None));
        c.Clock.Seconds = GameClock.At(c.Clock.Day, 12);
        Assert.Equal(0, c.Parking.Spaces(home), "single yellow: not at midday");
        c.Clock.Seconds = GameClock.At(c.Clock.Day, 21);
        Assert.Equal(int.MaxValue, c.Parking.Spaces(home), "single yellow: fine in the evening");
        c.UpgradeRoads(new[] { home.Seg }, new RoadSpec(RoadType.Street, Kerbside.DoubleYellow, BikeLane.None));
        Assert.Equal(0, c.Parking.Spaces(home), "double yellow: never");
    }

    // ---------------------------------------------------------------- cycling

    [Test]
    public static void CyclistsRideInBikeLanesAndGoFaster()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), new RoadSpec(RoadType.Street, Kerbside.Unmarked, BikeLane.Painted));
        var s = c.Roads.Segments.Single(x => x.Alive);
        var from = new Transport.Spot(s.Center.PointAt(30) + new Vector2(0, -8), s.Id, 30);
        var to = new Transport.Spot(s.Center.PointAt(330) + new Vector2(0, -8), s.Id, 330);
        var ride = c.Walk.Route(from, to, out float len, true, out float bikeM);
        Assert.True(bikeM > 290, $"rode {bikeM:F0} m in the bike lane");
        var mid = ride.At(ride.Length * 0.5f, out _);
        float off = MathF.Abs(mid.Y - 200);
        Assert.True(MathF.Abs(off - s.BikeOffset) < 0.3f, $"in the lane ({off:F2} m from the centre, lane at {s.BikeOffset:F2})");
        var walk = c.Walk.Route(from, to, out _, false, out _);
        float woff = MathF.Abs(walk.At(walk.Length * 0.5f, out _).Y - 200);
        Assert.True(woff > s.HalfWidth, $"walkers stay on the pavement ({woff:F2} m)");
        Assert.True(MathF.Abs(c.Roads.BikeCover(new(250, 200)) - 1) < 0.01f, "all roads here have bike lanes");
    }

    [Test]
    public static void BikeLanesWinOverCautiousCyclists()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), RoadType.Street);
        c.CreateZone(new Vector2[] { new(60, 150), new(440, 150), new(440, 250), new(60, 250) }, ZoneType.Residential, Style.Semi, Tenure.Private);
        var homes = c.Zones.Buildings.Where(b => b.Alive && b.Homes > 0).ToList();
        var a = homes.First(); var b = homes.Last();
        var keen = new Person { Age = 30, Traits = 1 };
        var cautious = new Person { Age = 30, Traits = 3 };
        var never = new Person { Age = 30, Traits = 9 };
        double k0 = c.Travel.CycleDiscomfort(keen, a, b) ?? -1;
        Assert.True(Math.Abs(k0 - 0.8) < 1e-6, "keen cyclists ride anyway");
        Assert.True(c.Travel.CycleDiscomfort(cautious, a, b) == null, "no bike lanes: the cautious don't cycle");
        int lots = c.Zones.Lots.Count(l => l.Alive);
        Assert.True(c.UpgradeRoads(c.Roads.Segments.Where(s => s.Alive && s.Type == RoadType.Street).Select(s => s.Id).ToList(), new RoadSpec(RoadType.Street, Kerbside.Unmarked, BikeLane.Track)), c.LastMessage);
        Assert.Equal(lots, c.Zones.Lots.Count(l => l.Alive), "semis keep their homes; front gardens get shorter: " + c.LastMessage);
        foreach (var l in c.Zones.Lots.Where(l => l.Alive && c.Roads.Segments[l.Seg].Type == RoadType.Street))
            Assert.True(c.Roads.Segments[l.Seg].Center.Closest(l.FrontMid, out _) >= c.Roads.Segments[l.Seg].HalfWidthWithPavement + 0.35f, "lot fronts behind the new pavement");
        Assert.True(c.Travel.CycleDiscomfort(cautious, a, b) != null, "with a cycle track they will");
        Assert.True(c.Travel.CycleDiscomfort(keen, a, b) < k0, "and keen cyclists like it more");
        Assert.True(c.Travel.CycleDiscomfort(never, a, b) == null, "some people never cycle");
    }

    [Test]
    public static void CycleTracksBesideDualCarriagewaysAreForBikesOnly()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), new RoadSpec(RoadType.DualCarriageway, Kerbside.Unmarked, BikeLane.Track));
        var s = c.Roads.Segments.Single(x => x.Alive);
        // two spots on side roads at each end, joined only by the dual carriageway
        c.BuildRoad(new(50, 200), null, new(50, 380), RoadType.Street);
        c.BuildRoad(new(450, 200), null, new(450, 380), RoadType.Street);
        int sa = c.Roads.NearestSegment(new(50, 350), 5, out float da), sb = c.Roads.NearestSegment(new(450, 350), 5, out float db);
        var from = c.Walk.Kerb(sa, da); var to = c.Walk.Kerb(sb, db);
        var walk = c.Walk.Route(from, to, out _, false, out _);
        var ride = c.Walk.Route(from, to, out float rideLen, true, out float bikeM);
        Assert.True(bikeM > 350, $"cyclists use the track ({bikeM:F0} m)");
        Assert.True(ride.Pts.Length > 10 && rideLen > 650, $"along the roads ({rideLen:F0} m)");
        Assert.Equal(2, walk.Pts.Length, "walkers have no way along it (straight-line guess only)");
    }

    // ---------------------------------------------------------------- saves

    [Test]
    public static void RoadOptionsSurviveSaveAndLoad()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(50, 200), null, new(450, 200), new RoadSpec(RoadType.Avenue, Kerbside.Bays, BikeLane.Track));
        c.BuildRoad(new(100, 300), null, new(400, 300), RoadSpec.Default(RoadType.OneWayStreet));
        c.ReverseRoads(new[] { c.Roads.Segments.Last(s => s.Alive).Id });
        c.BuildRoad(new(50, 400), null, new(450, 400), RoadType.HighStreet);
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        foreach (var s in c.Roads.Segments.Where(s => s.Alive))
        {
            var t = d.Roads.Segments[s.Id];
            Assert.Equal(s.Spec, t.Spec, "type, kerbside and bike lanes");
            Assert.Equal(s.Flip, t.Flip, "one-way direction");
            Assert.Equal(s.PavementCut, t.PavementCut, "pavement width");
        }
        Assert.Equal(Kerbside.DoubleYellow, d.Roads.Segments.Last(s => s.Alive).Kerb, "high streets get double yellow lines by default");
    }
}
