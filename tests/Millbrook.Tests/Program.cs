using System.Reflection;
using Millbrook.Tests;

if (args.Length > 0 && args[0] == "dump-map")
{
    var city = new Millbrook.City(new Millbrook.CitySettings());
    var t = city.Terrain;
    using var w = new BinaryWriter(File.Create(args[1]));
    w.Write(t.Cells); foreach (var h in t.H) w.Write(h);
    return 0;
}
if (args.Length > 0 && args[0] == "draw-town")
{
    var city = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(city);
    foreach (var z in city.Zones.Zones) Console.WriteLine($"zone {z.Id} {z.Style} {z.Tenure}: {z.Lots.Count} lots, homes {z.Lots.Sum(l => city.Zones.Buildings[city.Zones.Lots[l].Building].Homes)}");
    DebugDraw.Write(city, args[1], new(150, 650), new(2050, 1850), 1600);
    return 0;
}
if (args.Length > 0 && args[0] == "zone-debug")
{
    var city = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(city);
    var poly = new[] { new System.Numerics.Vector2(660, 1742), new(1250, 1745), new(1240, 1930), new(980, 1960), new(670, 1920) };
    var plan = city.PreviewZone(poly, Millbrook.Zoning.ZoneType.Residential, Millbrook.Zoning.Style.Semi, Millbrook.Zoning.Tenure.Private);
    Console.WriteLine($"err={plan.Error} roads={plan.NewRoads.Count} lots={plan.Lots.Count}");
    foreach (var r in plan.NewRoads) Console.WriteLine($"  road {r.a} -> {r.b}");
    return 0;
}
return TestRunner.Run(args);
