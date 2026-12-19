using System.Numerics;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Zoning;

namespace Millbrook.Tests;

/// <summary>New games start on an empty map with one road in from the outside world.</summary>
public static class StartingMapTests
{
    [Test]
    public static void NewGameIsEmptyApartFromTheRoadIn()
    {
        var c = StartingMap.Create();
        var roads = c.Roads.Segments.Where(s => s.Alive).ToList();
        Assert.True(roads.Count >= 1 && roads.All(s => s.Type == RoadType.ARoad), $"only the A-road in ({roads.Count} segments)");
        Assert.Equal(0, c.Zones.Buildings.Count(b => b.Alive), "no buildings");
        Assert.Equal(0, c.Zones.Lots.Count(l => l.Alive), "no lots");
        Assert.Equal(0, c.Pop.Count, "nobody lives here yet");
        Assert.True(Math.Abs(c.Council.Funds - new Economy.Council().Funds) < 0.01, "the road in cost the council nothing");
        float size = c.Terrain.Size;
        var ends = c.Roads.Nodes.Where(n => n.Alive && n.Segs.Count == 1).Select(n => n.Pos).ToList();
        Assert.True(ends.Any(p => size - p.Y < 20), "the road reaches the map edge");
        Assert.True(!ends.Any(p => c.Terrain.IsWater(p)), "no end in water");
        var edge = c.Freight.Edges;
        Assert.Equal(1, edge.Count, "one link to the outside world");
        Assert.True(size - edge[0].Pos.Y < 20, "the outside link is the map-edge end");
    }

    [Test]
    public static void ATownGrowsFromTheRoadIn()
    {
        var c = StartingMap.Create(new CitySettings { FastGrowth = true });
        var p = StartingMap.ValleyEnd;
        // a street across the end of the road in, with houses either side
        Assert.True(c.BuildRoad(p + new Vector2(-220, 0), null, p + new Vector2(220, 0), RoadType.Street), c.LastMessage);
        var z = c.CreateZone(new[] { p + new Vector2(-210, -70), p + new Vector2(210, -70), p + new Vector2(210, -8), p + new Vector2(-210, -8) },
            ZoneType.Residential, Style.Terrace, Tenure.Private);
        Assert.True(z != null && z.Lots.Count > 10, $"lots made: {z?.Lots.Count} ({c.LastMessage})");
        c.Settle();
        c.StartDay();
        c.RunFor(3600);
        Assert.True(c.Pop.Count > 0, $"people moved in ({c.Pop.Count})");
        Assert.Equal(1, c.Freight.Edges.Count, "still one link to the outside");
    }

    [Test]
    public static void EmptyMapSavesAndLoads()
    {
        var c = StartingMap.Create();
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        Assert.Equal(c.Roads.Segments.Count(s => s.Alive), d.Roads.Segments.Count(s => s.Alive), "segments");
        Assert.Equal(1, d.Freight.Edges.Count, "outside link after loading");
        d.RunFor(600);
    }
}
