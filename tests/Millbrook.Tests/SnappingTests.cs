using System.Numerics;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Tests;

/// <summary>Building polish: snapping for zone outlines, footpaths and service buildings.</summary>
public static class SnappingTests
{
    [Test]
    public static void ZoneOutlinesSnapToRoadsJunctionsAndCorners()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(400, 200), RoadType.Street);
        c.BuildRoad(new(250, 200), null, new(250, 400), RoadType.Street);

        var j = c.SnapPlot(new(253, 204), 4f);
        Assert.Equal(PlotSnapKind.Junction, j.Kind, "junction");
        Assert.True(Vector2.Distance(j.Pos, new(250, 200)) < 0.1f, "exactly on the junction");
        Assert.Equal("road end", c.SnapPlot(new(397, 203), 4f).Label, "road ends too");

        var r = c.SnapPlot(new(160, 207), 4f);
        Assert.Equal(PlotSnapKind.Road, r.Kind, "onto the road");
        Assert.True(MathF.Abs(r.Pos.Y - 200) < 0.05f && MathF.Abs(r.Pos.X - 160) < 0.5f, "the middle of the road, where the cursor is");

        // an outline drawn with snapping takes in one side of the road and makes lots
        var pts = new List<Vector2>();
        pts.Add(c.SnapPlot(new(120, 203), 4f, pts).Pos);                 // on the road
        var second = c.SnapPlot(new(121, 262), 4f, pts);                 // nearly square off the road
        Assert.Equal(PlotSnapKind.Guide, second.Kind, "square to the road it started on");
        Assert.True(MathF.Abs(second.Pos.X - pts[0].X) < 0.05f, "90° to the road");
        pts.Add(second.Pos);
        var third = c.SnapPlot(new(231, 263), 4f, pts);
        Assert.True(third.Kind == PlotSnapKind.Guide && MathF.Abs(third.Pos.Y - pts[1].Y) < 0.05f, "square to the last edge");
        pts.Add(third.Pos);
        var fourth = c.SnapPlot(new(230, 204), 4f, pts);                 // back onto the road, square off the last point
        Assert.Equal(PlotSnapKind.Road, fourth.Kind, "back onto the road");
        Assert.True(MathF.Abs(fourth.Pos.X - pts[2].X) < 0.2f, $"squared off: x = {fourth.Pos.X:F1}");
        pts.Add(fourth.Pos);
        Assert.Equal(PlotSnapKind.Close, c.SnapPlot(pts[0] + new Vector2(3, 2), 4f, pts).Kind, "clicking the first point closes the plot");
        var z = c.CreateZone(pts, ZoneType.Residential, Style.Semi, Tenure.Private);
        Assert.True(z != null && z.Lots.Count >= 4, $"the snapped plot has lots ({z?.Lots.Count})");

        // the next plot shares its corners: no gap between them
        var corner = c.SnapPlot(pts[2] + new Vector2(2, -2), 4f);
        Assert.Equal(PlotSnapKind.Corner, corner.Kind, "corner of the zone next door");
        Assert.True(Vector2.Distance(corner.Pos, pts[2]) < 0.01f || c.Zones.Lots.Any(l => l.Alive && l.Corners.Any(q => Vector2.Distance(q, corner.Pos) < 0.01f)), "exactly on a corner");

        // Shift: 15° steps and whole metres
        var free = new List<Vector2> { new(300, 300), new(340, 300) };
        var a = c.SnapPlot(new(372, 327), 4f, free, angleSnap: true);
        float ang = MathF.Atan2(a.Pos.Y - 300, a.Pos.X - 340) * 180 / MathF.PI;
        Assert.True(MathF.Abs(ang - 45) < 0.5f, $"15° steps ({ang:F1}°)");
        Assert.Equal(PlotSnapKind.Free, c.SnapPlot(new(320, 345), 4f).Kind, "open ground: no snap");
    }

    [Test]
    public static void FootpathsSnapToPavementsAndPathEnds()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(400, 200), RoadType.Street);
        var s = c.Roads.Segments.First(x => x.Alive);
        var p = c.SnapPath(new(200, 203), 4f);
        Assert.Equal("pavement", p.Label, "pavement");
        Assert.True(MathF.Abs(MathF.Abs(p.Pos.Y - 200) - s.PavementOffset) < 0.05f, "on the pavement on the cursor's side of the road");
        Assert.True(p.Pos.Y > 200, "the cursor's side");
        Assert.True(c.BuildFootpath(p.Pos, null, new(200, 300)) != null, c.LastMessage);
        var e = c.SnapPath(new(203, 297), 4f);
        Assert.Equal("path end", e.Label, "path end");
        Assert.True(Vector2.Distance(e.Pos, new(200, 300)) < 0.01f, "exactly on the end");
    }

    [Test]
    public static void ServiceBuildingsSlideAlongToFit()
    {
        var c = Helpers.FlatCity();
        c.BuildRoad(new(100, 200), null, new(450, 200), RoadType.Street);
        var first = c.PlaceService(ServiceType.PrimarySchool, new(250, 230));
        Assert.True(first != null, c.LastMessage);
        // a second one clicked half on top of the first: refused as it stands, but the tool slides it along
        Assert.True(c.Services.Preview(ServiceType.GpSurgery, new(262, 230), out var err) == null || err != null, "overlaps where it was clicked");
        var q = c.Services.Preview(ServiceType.GpSurgery, new(262, 230), out err, nudge: true);
        Assert.True(q != null && err == null, "fits after sliding along the road: " + err);
        var second = c.PlaceService(ServiceType.GpSurgery, new(262, 230), nudge: true);
        Assert.True(second != null, c.LastMessage);
        var a = c.Zones.Lots[first.Lot].Corners; var b = c.Zones.Lots[second.Lot].Corners;
        Assert.False(Core.Geo.PolygonsOverlap(a, b), "side by side, not overlapping");
        float gap = b.Min(p => a.Min(q2 => Vector2.Distance(p, q2)));
        Assert.True(gap < 4f, $"right next door ({gap:F1} m apart)");
        // without the tool's nudge, placement is exactly as before (generated towns are unchanged)
        Assert.True(c.PlaceService(ServiceType.GpSurgery, new(262, 230)) == null, "plain placement still refuses");
    }
}
