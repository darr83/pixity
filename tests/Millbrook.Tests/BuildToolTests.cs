using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Tests;

/// <summary>Zone street layouts, zoning along a road, redevelopment, demolition costs and undo.</summary>
public static class BuildToolTests
{
    static readonly Vector2 O = new(1290, 1480);

    public static City Open()
    {
        var c = StartingMap.Create();
        c.BuildRoad(O, null, O + new Vector2(-420, 0), RoadType.Street);
        c.BuildRoad(O, null, O + new Vector2(420, 0), RoadType.Street);
        return c;
    }

    static Vector2[] Rect(float x0, float y0, float x1, float y1) => new[] { O + new Vector2(x0, y0), O + new Vector2(x1, y0), O + new Vector2(x1, y1), O + new Vector2(x0, y1) };

    /// <summary>Draws every layout from above (the "layouts" command).</summary>
    public static void Draw(string dir)
    {
        foreach (var style in new[] { Style.Terrace, Style.Semi, Style.Factory })
            foreach (var layout in new[] { ZoneLayout.Closes, ZoneLayout.Streets })
            {
                var c = Open();
                c.CreateZone(Rect(-380, -260, -30, 0), StyleInfo.Get(style).Zone, style, Tenure.Private, layout);
                c.CreateZone(new[] { O + new Vector2(60, -190), O + new Vector2(230, -300), O + new Vector2(400, -120), O + new Vector2(400, 180), O + new Vector2(60, 90) }, StyleInfo.Get(style).Zone, style, Tenure.Private, layout);
                DebugDraw.Write(c, $"{dir}/{style}-{layout}.ppm", O + new Vector2(-430, -320), O + new Vector2(430, 200), 1200);
                foreach (var s in c.Roads.AliveSegments) Console.WriteLine($"{style} {layout} seg {s.Id} type {s.Type} {s.A}->{s.B} len {s.Length:F0} {s.Center.PointAt(0) - O} {s.Center.PointAt(s.Length) - O}");
            }
    }

    /// <summary>Every lot is clear of roads and other lots, and every road can be driven to from the way in.</summary>
    static void CheckSound(City c, string what)
    {
        var lots = c.Zones.Lots.Where(l => l.Alive).ToList();
        foreach (var l in lots)
        {
            Assert.True(c.Roads.Segments[l.Seg].Alive, $"{what}: lot {l.Id} faces a real road");
            foreach (var id in c.Zones.LotsNear(l.Centre, 50))
                if (id > l.Id) Assert.True(!Geo.PolygonsOverlap(l.Corners, c.Zones.Lots[id].Corners), $"{what}: lots {l.Id} and {id} don't overlap");
            Assert.True(!c.Roads.NearRoad(l.Centre, 0), $"{what}: lot {l.Id} isn't on a road");
        }
        int gate = c.Roads.NearestSegment(StartingMap.EdgeEnd, 30, out float gs);
        foreach (var s in c.Roads.AliveSegments)
            Assert.True(c.Router.Route(gate, gs, s.Id, s.Length / 2, out _) != null, $"{what}: road {s.Id} can be reached");
    }

    [Test]
    public static void StreetLayoutsFillTheLand()
    {
        foreach (var style in new[] { Style.Terrace, Style.Semi, Style.Detached, Style.Flats, Style.Factory })
        {
            var info = StyleInfo.Get(style);
            var count = new Dictionary<ZoneLayout, int>();
            foreach (var layout in new[] { ZoneLayout.None, ZoneLayout.Closes, ZoneLayout.Streets })
            {
                var c = Open();
                var poly = Rect(-380, -260, -30, 0);
                var plan = c.PreviewZone(poly, info.Zone, style, Tenure.Private, layout);
                Assert.True(plan.Error == null, $"{style} {layout}: {plan.Error}");
                var z = c.CreateZone(poly, info.Zone, style, Tenure.Private, layout);
                Assert.True(z != null, c.LastMessage);
                count[layout] = z.Lots.Count;
                Console.WriteLine($"      {style,-9} {layout,-8} {z.Lots.Count} lots (preview {plan.Lots.Count}), {plan.NewRoads.Count} new roads, {plan.RoadCost:N0}");
                Assert.True(MathF.Abs(z.Lots.Count - plan.Lots.Count) <= Math.Max(2, plan.Lots.Count * 0.08f), $"{style} {layout}: the preview showed {plan.Lots.Count} lots and {z.Lots.Count} were made");
                CheckSound(c, $"{style} {layout}");
            }
            Assert.True(count[ZoneLayout.Streets] > count[ZoneLayout.None] * 2, $"{style}: streets fit far more homes than the road front alone");
        }
    }

    [Test]
    public static void ZoneAcrossARoadDoesNotShredIt()
    {
        var c = Open();
        int before = c.Roads.AliveSegments.Count();
        var z = c.CreateZone(Rect(-300, -45, -40, 45), ZoneType.Commercial, Style.Shops, Tenure.Private, ZoneLayout.None);
        Assert.True(z != null && z.Lots.Count > 40, "shops line both sides");
        Assert.True(c.Roads.AliveSegments.Count() == before, "the road stays in one piece");
        c = Open();
        z = c.CreateZone(Rect(-380, -200, -40, 200), ZoneType.Residential, Style.Semi, Tenure.Private, ZoneLayout.Streets);
        Assert.True(z != null && z.Lots.Count > 100, $"streets on both sides ({z?.Lots.Count})");
        CheckSound(c, "zone across a road");
    }

    [Test]
    public static void ZoningAlongARoad()
    {
        var c = Open();
        int seg = c.Roads.NearestSegment(O + new Vector2(-200, 0), 10, out _);
        var both = c.PreviewAlong(new[] { seg }, 3, Style.Terrace, Tenure.Private);
        var left = c.PreviewAlong(new[] { seg }, 1, Style.Terrace, Tenure.Private);
        Assert.True(both.Lots.Count == left.Lots.Count * 2, $"one side is half ({left.Lots.Count} of {both.Lots.Count})");
        var z = c.CreateAlong(new[] { seg }, 1, Style.Terrace, Tenure.Private);
        Assert.True(z.Lots.Count == left.Lots.Count, "as previewed");
        CheckSound(c, "along a road");
    }

    [Test]
    public static void RedevelopmentBuysOutWhatIsThere()
    {
        var c = Open();
        c.Settings.FastGrowth = true;
        var poly = Rect(-380, -60, -30, 0);
        c.CreateZone(poly, ZoneType.Residential, Style.Terrace, Tenure.Private, ZoneLayout.None);
        c.Settings.FastGrowth = false;
        int people = c.Pop.Count;
        Assert.True(c.PreviewZone(poly, ZoneType.Residential, Style.Flats, Tenure.Private, ZoneLayout.None).Error != null, "no room without clearing");
        var plan = c.PreviewZone(poly, ZoneType.Residential, Style.Flats, Tenure.Private, ZoneLayout.None, replace: true);
        Assert.True(plan.Error == null && plan.Cleared.Count > 20 && plan.ClearCost > 100_000, $"clears {plan.Cleared.Count} for {plan.ClearCost}");
        double funds = c.Council.Funds;
        var z = c.CreateZone(poly, ZoneType.Residential, Style.Flats, Tenure.Private, ZoneLayout.None, replace: true);
        Assert.True(z.Lots.Count == plan.Lots.Count, "as previewed");
        Assert.True(Math.Abs(c.Council.Funds - (funds - plan.ClearCost + z.SaleIncome)) < 1, "paid for");
        Assert.True(c.Pop.Count < people, "the old households moved out");
        CheckSound(c, "redevelopment");
    }

    [Test]
    public static void UndoGivesTheMoneyBack()
    {
        var c = Open();
        double funds = c.Council.Funds; int segs = c.Roads.AliveSegments.Count(); float len = c.Roads.TotalLength();
        c.BuildRoad(O + new Vector2(-200, 0), null, O + new Vector2(-200, -200), RoadType.Street);
        Assert.True(c.Roads.AliveSegments.Count() == segs + 2, "a side road cuts the main road");
        var z = c.CreateZone(Rect(-380, -260, -210, 0), ZoneType.Residential, Style.Semi, Tenure.Private, ZoneLayout.Closes);
        Assert.True(z != null, c.LastMessage);
        Assert.True(c.PlaceService(ServiceType.Substation, O + new Vector2(200, 30)) != null, c.LastMessage);
        for (int i = 0; i < 3; i++) Assert.True(c.Undo(), c.LastMessage);
        Assert.True(Math.Abs(c.Council.Funds - funds) < 1, $"all the money is back ({c.Council.Funds:N0} of {funds:N0})");
        Assert.True(c.Roads.AliveSegments.Count() == segs, $"the main road is whole again ({c.Roads.AliveSegments.Count()} pieces, was {segs})");
        Assert.True(MathF.Abs(c.Roads.TotalLength() - len) < 1, "and as long as it was");
        Assert.True(!c.Zones.Buildings.Any(b => b.Alive), "nothing left standing");
    }

    [Test]
    public static void DemolishingCostsWhatItShould()
    {
        var c = Open();
        c.CreateZone(Rect(-380, -60, -30, 0), ZoneType.Residential, Style.Semi, Tenure.Private, ZoneLayout.None);
        var lot = c.Zones.Lots.First(l => l.Alive);
        Assert.True(c.DemolitionCost(lot.Id) == StyleInfo.Get(Style.Semi).SalePrice, "an empty plot is bought back at its price");
        double f = c.Council.Funds;
        Assert.True(c.Bulldoze(lot.Id) && c.Council.Funds < f, "and paid for");
        // curved roads heal too
        int n = c.Roads.AliveSegments.Count();
        c.BuildRoad(O + new Vector2(420, 0), O + new Vector2(560, 0), O + new Vector2(560, -160), RoadType.Street);
        c.BuildRoad(O + new Vector2(528, -40), null, O + new Vector2(660, -40), RoadType.Street);
        int seg = c.Roads.NearestSegment(O + new Vector2(640, -40), 5, out _);
        c.RemoveRoad(seg);
        Assert.True(c.Roads.AliveSegments.Count() == n + 1, $"the bend is one road again ({c.Roads.AliveSegments.Count() - n})");
        c.RunFor(3600);
    }
}
