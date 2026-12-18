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
if (args.Length > 0 && args[0] == "services-report")
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var city = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(city);
    city.Settings.FastGrowth = false;
    city.StartDay();
    int days = args.Length > 1 ? int.Parse(args[1]) : 30;
    Console.WriteLine($"built in {sw.Elapsed.TotalSeconds:F1}s; pop {city.Pop.Count}");
    for (int d = 1; d <= days; d++)
    {
        city.RunFor(Millbrook.Core.GameClock.At(city.Clock.Day + 1, 0.01) - city.Clock.Seconds);
        Console.WriteLine(Report.Line(city));
    }
    Console.WriteLine(Report.Full(city));
    Console.WriteLine($"{sw.Elapsed.TotalSeconds:F1}s total");
    return 0;
}
if (args.Length > 0 && args[0] == "autotest-sim")
{
    var c = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(c);
    c.Settings.FastGrowth = false;
    c.StartDay();
    for (double h = 6.5; h <= 8.4; h += 0.25)
    {
        c.RunFor(Millbrook.Core.GameClock.At(0, h) - c.Clock.Seconds);
        Console.WriteLine($"{c.Clock.Format()} cars {c.Traffic.Active} work {c.Pop.Today.WorkArrived} school {c.Pop.Today.SchoolArrived} car trips {c.Pop.Today.CarTrips}");
    }
    var homes = c.Zones.Buildings.Where(b => b.Alive && b.Homes > 0 && b.State == Millbrook.Zoning.BuildState.Built)
                                 .OrderBy(b => System.Numerics.Vector2.Distance(b.Centre, new System.Numerics.Vector2(1460, 1090))).ToList();
    c.Emergency.Raise(Millbrook.Services.IncidentType.Fire, homes[0].Id);
    c.Emergency.Raise(Millbrook.Services.IncidentType.Crime, homes[8].Id);
    c.Emergency.Raise(Millbrook.Services.IncidentType.Medical, homes[15].Id);
    for (int i = 0; i < 40; i++)
    {
        c.RunFor(30);
        Console.WriteLine($"{c.Clock.Format()} blue {c.Traffic.Vehicles.Count(v => v.Alive && v.Blue)} special {c.Traffic.Vehicles.Count(v => v.Alive && v.Kind > 0)} | " + string.Join("; ", c.Emergency.Active.Select(x => $"{x.Type} {x.Outcome}")));
    }
    c.RunFor(Millbrook.Core.GameClock.At(1, 7.3) - c.Clock.Seconds);
    Console.WriteLine("ok " + c.Clock.Format());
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
