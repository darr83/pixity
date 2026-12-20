using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;

namespace Millbrook.Tests;

/// <summary>How roads join for drawing: junction outlines with kerb corners, tapers and UK hatch markings.</summary>
public static class RoadJoinTests
{
    static int NodeAt(City c, Vector2 p) => c.Roads.Nodes.First(n => n.Alive && Vector2.Distance(n.Pos, p) < 2).Id;
    static int SegAt(City c, Vector2 p) => c.Roads.NearestSegment(p, 5, out _);

    static float TriArea(JunctionShape j)
    {
        float a = 0;
        for (int t = 0; t + 2 < j.Tris.Length; t += 3)
            a += MathF.Abs(Geo.Cross(j.Outline[j.Tris[t + 1]] - j.Outline[j.Tris[t]], j.Outline[j.Tris[t + 2]] - j.Outline[j.Tris[t]])) * 0.5f;
        return a;
    }

    /// <summary>A junction outline is one clean polygon round the node, fully filled, reaching each road's cut.</summary>
    static void Sound(City c, RoadJoins j, int node, string what)
    {
        Assert.True(j.Junctions.TryGetValue(node, out var shape), $"{what}: has an outline");
        var n = c.Roads.Nodes[node];
        Assert.False(Geo.PolygonSelfIntersects(shape.Outline), $"{what}: outline does not cross itself");
        Assert.True(Geo.PointInPolygon(n.Pos, shape.Outline), $"{what}: outline covers the middle of the junction");
        float area = MathF.Abs(Geo.SignedArea(shape.Outline)), tri = TriArea(shape);
        Assert.True(MathF.Abs(area - tri) < area * 0.01f + 0.5f, $"{what}: triangles fill the outline ({tri:F1} of {area:F1} m²)");
        foreach (var sid in n.Segs)
        {
            var s = c.Roads.Segments[sid]; int e = s.EndAt(node);
            var es = j.End(sid, e);
            float trafficBase = (e == 0 ? s.TrimA : s.TrimB) - (s.Cross[e] != Crossing.None ? RoadNetwork.CrossDepth : 0);
            Assert.True(es.Cut >= trafficBase - 0.01f, $"{what}: road {sid} is covered as far as its junction box ({es.Cut:F1} ≥ {trafficBase:F1})");
            // both kerb points at the cut are corners of the outline
            float sa = e == 0 ? es.Cut : s.Length - es.Cut;
            var p = s.Center.PointAt(sa);
            float best = shape.Outline.Min(q => Vector2.Distance(q, p + Geo.Left(s.Center.DirAt(Math.Clamp(sa, 0.01f, s.Length - 0.01f))) * s.HalfWidth));
            Assert.True(best < 0.3f, $"{what}: road {sid}'s kerb meets the outline ({best:F2} m)");
        }
        foreach (var k in shape.Corners)
            Assert.Equal(k.Kerb.Length, k.Back.Length, $"{what}: corner kerb and pavement line up");
    }

    [Test]
    public static void JunctionsGetOneCleanOutlineWithRoundedCorners()
    {
        var c = Helpers.FlatCity(256);
        c.BuildRoad(new(50, 250), null, new(450, 250), RoadType.ARoad);
        c.BuildRoad(new(150, 250), null, new(150, 400), RoadType.Street);           // T
        c.BuildRoad(new(300, 100), null, new(300, 400), RoadType.Street);           // crossroads
        c.BuildRoad(new(400, 250), null, new(470, 200), RoadType.Street);           // fork at ~36°
        c.BuildRoad(new(50, 500), null, new(200, 500), RoadType.Street);
        c.BuildRoad(new(200, 500), null, new(200, 600), RoadType.Close);            // a bend
        var j = new RoadJoins(c.Roads);
        Sound(c, j, NodeAt(c, new(150, 250)), "T junction");
        Sound(c, j, NodeAt(c, new(300, 250)), "crossroads");
        Sound(c, j, NodeAt(c, new(400, 250)), "fork");
        Sound(c, j, NodeAt(c, new(200, 500)), "bend");
        // the square corners of a crossroads are rounded: each has a curved kerb behind the corner point
        var x = j.Junctions[NodeAt(c, new(300, 250))];
        Assert.Equal(4, x.Corners.Count, "crossroads: four kerbed corners");
        Assert.True(x.Corners.All(k => k.Kerb.Length >= 5), "crossroads: corners are curves");
        // a sharp fork gets a hatched gore and a kerbed nose instead of a spike
        var f = j.Junctions[NodeAt(c, new(400, 250))];
        Assert.Equal(1, f.Gores.Count, "fork: one hatched gore");
        var g = f.Gores[0];
        float nose = Vector2.Distance(g.Left, g.Right), len = Vector2.Distance(g.Apex, (g.Left + g.Right) / 2);
        Assert.True(nose > 3f && nose < 5f && len > 4f, $"fork: gore {len:F1} m long, nose {nose:F1} m wide");
        Assert.Equal(HatchKind.Diagonal, g.Kind, "fork of two-way roads: diagonal hatching (traffic either side goes opposite ways)");
        // country lanes and straight joins of the same road get no outline
        Assert.False(j.Junctions.ContainsKey(NodeAt(c, new(50, 250))), "dead end: no outline");
    }

    [Test]
    public static void OneWayForkGetsChevronsPointingTheWayTheTrafficGoes()
    {
        var c = Helpers.FlatCity(256);
        c.BuildRoad(new(100, 300), null, new(250, 300), RoadSpec.Default(RoadType.OneWayStreet));
        c.BuildRoad(new(250, 300), null, new(400, 250), RoadSpec.Default(RoadType.OneWayStreet));
        c.BuildRoad(new(250, 300), null, new(400, 350), RoadSpec.Default(RoadType.OneWayStreet));
        var j = new RoadJoins(c.Roads);
        var shape = j.Junctions[NodeAt(c, new(250, 300))];
        Assert.Equal(1, shape.Gores.Count, "one gore between the two branches");
        Assert.Equal(HatchKind.Chevron, shape.Gores[0].Kind, "both sides run the same way: chevrons (diagram 1040.4)");
        Assert.Equal(1, shape.Gores[0].Flow, "traffic leaves the junction past the gore");

        // turned round, the same fork is a merge and the chevrons point back into the junction
        foreach (var s in c.Roads.AliveSegments) s.Flip = true;
        var m = new RoadJoins(c.Roads).Junctions[NodeAt(c, new(250, 300))];
        Assert.Equal(-1, m.Gores[0].Flow, "a merge: chevrons point towards the junction");
    }

    [Test]
    public static void RoadsThatChangeWidthTaperWithHatching()
    {
        var c = Helpers.FlatCity(256);
        c.BuildRoad(new(50, 200), null, new(200, 200), RoadType.Avenue);
        c.BuildRoad(new(200, 200), null, new(350, 200), RoadType.ARoad);
        c.BuildRoad(new(350, 200), null, new(500, 200), RoadType.Street);
        c.BuildRoad(new(50, 400), null, new(200, 400), RoadType.DualCarriageway);
        c.BuildRoad(new(200, 400), null, new(350, 400), RoadType.ARoad);
        var j = new RoadJoins(c.Roads);

        var avenue = c.Roads.Segments[SegAt(c, new(100, 200))];
        var ae = j.End(avenue.Id, avenue.EndAt(NodeAt(c, new(200, 200))));
        Assert.True(ae.TaperLen > 10, $"avenue narrows to the A-road over {ae.TaperLen:F0} m");
        Assert.True(ae.Hatch != null && ae.Kind == HatchKind.Diagonal, "the lanes it loses and the central island end in diagonal hatching");
        Assert.True(MathF.Abs(RoadJoins.HatchWidth(ae, ae.Hatch[^1].x) - avenue.RT.Median) < 0.01f, "hatching starts as wide as the island");
        float sNode = avenue.EndAt(NodeAt(c, new(200, 200))) == 1 ? avenue.Length : 0;
        var aroad = c.Roads.Segments[SegAt(c, new(275, 200))];
        Assert.True(MathF.Abs(j.WidthAt(avenue, sNode).hw - aroad.HalfWidth) < 0.01f, "at the join the avenue is exactly as wide as the A-road");
        Assert.True(ae.MarkFrom >= ae.TaperLen + ae.Hatch[^1].x - ae.TaperLen, "lane lines stop before the hatching");

        var dual = c.Roads.Segments[SegAt(c, new(100, 400))];
        var de = j.End(dual.Id, dual.EndAt(NodeAt(c, new(200, 400))));
        Assert.True(de.Hatch != null && de.TaperLen > 10, "dual carriageway to A-road: the outer lanes are hatched off, then the road narrows");

        // A-road to street: a little narrower, same lanes: a short taper and no hatching
        var ar = j.End(aroad.Id, aroad.EndAt(NodeAt(c, new(350, 200))));
        Assert.True(ar.TaperLen > 0 && ar.Hatch == null, "A-road to street: short taper, no hatching");
    }

    [Test]
    public static void ARoadTJunctionsGetGhostIslandsAndRoundaboutsGetSplitters()
    {
        var c = Helpers.FlatCity(256);
        c.BuildRoad(new(50, 200), null, new(450, 200), RoadType.ARoad);
        c.BuildRoad(new(250, 200), null, new(250, 350), RoadType.Street);
        c.BuildRoad(new(50, 450), null, new(450, 450), RoadType.Street);
        c.BuildRoad(new(250, 450), null, new(250, 600), RoadType.Street);
        var j = new RoadJoins(c.Roads);
        int t = NodeAt(c, new(250, 200));
        foreach (var sid in c.Roads.Nodes[t].Segs)
        {
            var s = c.Roads.Segments[sid];
            bool main = s.Type == RoadType.ARoad;
            Assert.Equal(main, j.End(sid, s.EndAt(t)).Hatch != null, main ? "A-road either side of the T: ghost island hatching" : "side road: none");
        }
        int t2 = NodeAt(c, new(250, 450));
        Assert.True(c.Roads.Nodes[t2].Segs.All(sid => j.End(sid, c.Roads.Segments[sid].EndAt(t2)).Hatch == null), "two streets: no ghost island");

        var r = Helpers.FlatCity(256);
        r.BuildRoad(new(100, 300), null, new(500, 300), RoadType.ARoad);
        r.BuildRoad(new(300, 100), null, new(300, 500), RoadType.Street);
        Assert.True(r.BuildRoundabout(new(300, 300), 18), r.LastMessage);
        var rj = new RoadJoins(r.Roads);
        int arms = 0, split = 0;
        foreach (var n in r.Roads.AliveNodes.Where(n => n.RoundaboutId >= 0))
            foreach (var sid in n.Segs)
            {
                var s = r.Roads.Segments[sid];
                if (RoadType.IsRing(s.Type)) continue;
                arms++;
                if (rj.End(sid, s.EndAt(n.Id)).Hatch != null) split++;
            }
        Assert.Equal(4, arms, "four arms on the roundabout");
        Assert.Equal(4, split, "each arm has a hatched splitter");
    }

    /// <summary>Drawing the joins changes nothing in the simulation (trims and road data are left alone), so the phase gates are unaffected.</summary>
    [Test]
    public static void JoinsAreDrawingOnly()
    {
        var c = Helpers.FlatCity(256);
        c.BuildRoad(new(50, 250), null, new(450, 250), RoadType.ARoad);
        c.BuildRoad(new(250, 250), null, new(330, 190), RoadType.Street);
        int v = c.Roads.Version;
        var trims = c.Roads.AliveSegments.Select(s => (s.TrimA, s.TrimB)).ToList();
        _ = new RoadJoins(c.Roads);
        Assert.Equal(v, c.Roads.Version, "road network untouched");
        Assert.True(trims.SequenceEqual(c.Roads.AliveSegments.Select(s => (s.TrimA, s.TrimB))), "traffic trims untouched");
    }

    /// <summary>Lots of random junctions (any number of roads, any angles and types): every outline stays a clean, filled polygon.</summary>
    [Test]
    public static void RandomJunctionsStayClean()
    {
        var rng = new Random(7);
        int[] types = { RoadType.Close, RoadType.Street, RoadType.HighStreet, RoadType.ARoad, RoadType.DualCarriageway, RoadType.CountryLane, RoadType.Avenue, RoadType.IndustrialRoad };
        int checkedCount = 0;
        for (int trial = 0; trial < 60; trial++)
        {
            var c = Helpers.FlatCity(256);
            var centre = new Vector2(400, 400);
            int arms = 2 + rng.Next(4);
            var angles = new List<float>();
            for (int i = 0; i < arms; i++)
            {
                float a;
                int guard = 0;
                do a = (float)(rng.NextDouble() * MathF.Tau); while (guard++ < 50 && angles.Any(b => MathF.Abs(MathF.IEEERemainder(a - b, MathF.Tau)) < 0.45f));
                angles.Add(a);
                var end = centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * (90 + rng.Next(80));
                c.BuildRoad(centre, null, end, types[rng.Next(types.Length)]);
            }
            var node = c.Roads.AliveNodes.OrderBy(n => Vector2.Distance(n.Pos, centre)).First();
            var j = new RoadJoins(c.Roads);
            if (!j.Junctions.ContainsKey(node.Id)) continue;
            Sound(c, j, node.Id, $"random junction {trial} ({node.Segs.Count} roads)");
            checkedCount++;
        }
        Assert.True(checkedCount > 40, $"{checkedCount} random junctions checked");
    }
}
