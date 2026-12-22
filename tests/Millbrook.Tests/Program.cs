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
if (args.Length > 0 && args[0] == "draw-map")
{
    var city = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(city, new Millbrook.DemoTown.Options { City = args.Length > 2 && args[2] == "city" });
    Console.WriteLine($"pop {city.Pop.Count} homes {city.Zones.Buildings.Sum(b => b.Alive ? b.Homes : 0)} jobs {city.Zones.Buildings.Sum(b => b.Alive ? b.Jobs : 0)}");
    DebugDraw.Write(city, args[1], new(0, 0), new(2048, 2048), 1400);
    return 0;
}
if (args.Length > 0 && args[0] == "draw-town")
{
    var city = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(city, new Millbrook.DemoTown.Options { Leisure = args.Contains("leisure"), City = args.Contains("city") });
    foreach (var z in city.Zones.Zones) Console.WriteLine($"zone {z.Id} {z.Style} {z.Tenure}: {z.Lots.Count} lots, homes {z.Lots.Sum(l => city.Zones.Buildings[city.Zones.Lots[l].Building].Homes)}");
    DebugDraw.Write(city, args[1], args.Contains("city") ? new(0, 0) : args.Contains("leisure") ? new(1100, 550) : new(150, 650), args.Contains("city") ? new(2048, 2048) : args.Contains("leisure") ? new(2050, 1450) : new(2050, 1850), 1600);
    return 0;
}
if (args.Length > 0 && args[0] == "budget-report")
{
    var city = Millbrook.Tests.Phase6Tests.Town(false, true, args.Contains("city"));
    int months = args.Length > 1 && int.TryParse(args[1], out var mm) ? mm : 3;
    for (int i = 0; i < months; i++) city.RunFor(Millbrook.Core.GameClock.At((city.Clock.Day / 30 + 1) * 30, 0.6) - city.Clock.Seconds);
    var mo = city.Council.History[^1];
    Console.WriteLine($"pop {city.Pop.Count:N0}  funds £{city.Council.Funds:N0}");
    foreach (var f in typeof(Millbrook.Economy.Council.Month).GetFields())
        if (f.FieldType == typeof(double)) Console.WriteLine($"  {f.Name,-16} {(double)f.GetValue(mo)!,14:N0}  £{(double)f.GetValue(mo)! / city.Pop.Count,7:F1}/res");
    for (int i = 0; i < Millbrook.Economy.Council.Categories; i++) Console.WriteLine($"  upkeep {Millbrook.Economy.Council.CategoryNames[i],-10} {mo.ServiceUpkeep[i],14:N0}  £{mo.ServiceUpkeep[i] / city.Pop.Count,7:F1}/res");
    Console.WriteLine($"  INCOME {mo.Income:N0}  SPENDING {mo.Spending:N0}  net/res £{(mo.Income - mo.Spending) / city.Pop.Count:F1}");
    return 0;
}
if (args.Length > 0 && args[0] == "reload-report")
{
    // does saving and loading change the council's monthly accounts?
    var a = Millbrook.Tests.Phase6Tests.Town(false, true, args.Contains("city"));
    for (int i = 0; i < 2; i++) a.RunFor(Millbrook.Core.GameClock.At((a.Clock.Day / 30 + 1) * 30, 0.6) - a.Clock.Seconds);
    var ms = new MemoryStream(); Millbrook.Save.SaveGame.Save(a, ms); ms.Position = 0;
    var b = Millbrook.Save.SaveGame.Load(ms); b.Settings.FastForward = true;
    for (int i = 0; i < 3; i++)
    {
        foreach (var c in new[] { a, b }) c.RunFor(Millbrook.Core.GameClock.At((c.Clock.Day / 30 + 1) * 30, 0.6) - c.Clock.Seconds);
        var ma = a.Council.History[^1]; var mb = b.Council.History[^1];
        Console.WriteLine($"month {i + 1}: pop {a.Pop.Count}/{b.Pop.Count}");
        foreach (var f in typeof(Millbrook.Economy.Council.Month).GetFields())
            if (f.FieldType == typeof(double)) { double x = (double)f.GetValue(ma)!, y = (double)f.GetValue(mb)!; if (Math.Abs(x - y) > Math.Max(5000, Math.Abs(x) * 0.05)) Console.WriteLine($"  {f.Name,-16} {x,14:N0} {y,14:N0}"); }
        for (int k = 0; k < Millbrook.Economy.Council.Categories; k++) if (Math.Abs(ma.ServiceUpkeep[k] - mb.ServiceUpkeep[k]) > 1000) Console.WriteLine($"  upkeep {k} {ma.ServiceUpkeep[k],14:N0} {mb.ServiceUpkeep[k],14:N0}");
        Console.WriteLine($"  net {(ma.Income - ma.Spending) / a.Pop.Count:F1} vs {(mb.Income - mb.Spending) / b.Pop.Count:F1}");
    }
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
if (args.Length > 0 && args[0] == "transport-report")
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var c = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(c, new Millbrook.DemoTown.Options { City = args.Length > 2 && args[2] == "city" });
    c.Settings.FastGrowth = false;
    c.StartDay();
    Console.WriteLine($"built in {sw.Elapsed.TotalSeconds:F1}s; pop {c.Pop.Count}");
    if (args.Length < 4) foreach (var st in c.Transit.Stops) { var sg = c.Roads.Segments[st.Seg]; Console.WriteLine($"    stop {st.Id} {st.Name} {st.Kind} seg {st.Seg} type {sg.Type} tram {sg.Tram} s {st.S:F0}/{sg.Length:F0} pos {st.Pos} A {sg.A}({c.Roads.Nodes[sg.A].Segs.Count}) B {sg.B}({c.Roads.Nodes[sg.B].Segs.Count}) valid {c.Router.Valid(sg.Id*2)} {c.Router.Valid(sg.Id*2+1)}"); }
    foreach (var l in c.Transit.Lines) Console.WriteLine($"  line {l.Name} {l.Mode} stops {l.Stops.Count} ok {l.Ok} {l.Problem} cycle {l.CycleSeconds/60:F0} min alloc {l.Allocated}/{l.Vehicles} suggested {l.SuggestedVehicles}");
    int days = args.Length > 1 ? int.Parse(args[1]) : 1;
    double end = Millbrook.Core.GameClock.At(c.Clock.Day + days, 0.01);
    while (c.Clock.Seconds < end)
    {
        var t0 = sw.Elapsed.TotalSeconds;
        c.RunFor(3600);
        Console.WriteLine(TransportReport.Line(c) + $" | {(sw.Elapsed.TotalSeconds - t0) * 1000 / 7200:F2} ms/tick");
    }
    Console.WriteLine(TransportReport.Full(c));
    return 0;
}
if (args.Length > 0 && args[0] == "tram-debug")
{
    var c = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(c, new Millbrook.DemoTown.Options { City = args.Length > 1 && args[1] == "city" });
    c.Settings.FastGrowth = false;
    c.StartDay();
    var l = c.Transit.Lines[int.Parse(args.Length > 2 ? args[2] : "0")];
    Console.WriteLine($"{l.Name}: patterns {l.Pattern.Length}: " + string.Join(" | ", Enumerable.Range(0, l.Pattern.Length).Select(p => string.Join(",", l.Pattern[p].Select(s => c.Transit.Stops[s].Name)) + " legs " + string.Join(",", l.LegTime[p].Select(x => x.ToString("F0"))))));
    for (int i = 0; i < 30; i++)
    {
        c.RunFor(300);
        var vs = c.Transit.Vehicles.Where(v => v.Line == l.Id).Select(v => $"{v.State}:p{v.Pattern}i{v.Index}{(v.Traffic >= 0 ? "@" + c.Traffic.Vehicles[v.Traffic].Speed.ToString("F0") + "s" + c.Traffic.Vehicles[v.Traffic].Stuck.ToString("F0") : "")}r{v.Riders.Count}");
        Console.WriteLine($"{c.Clock.Format()} next {string.Join(",", l.NextStart)} runs {l.RunsToday} board {l.BoardingsToday} waiting {string.Join(",", l.Stops.Select(s => c.Transit.Stops[s].Waiting.Count))} | {string.Join(" ", vs)}");
    }
    return 0;
}
if (args.Length > 0 && args[0] == "mode-debug")
{
    var c = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(c, new Millbrook.DemoTown.Options { City = args.Length > 1 && args[1] == "city" });
    c.Settings.FastGrowth = false;
    c.StartDay();
    int n = 0;
    c.Travel.Debug = s => { if (n++ % 300 == 0) Console.WriteLine(s); };
    c.RunFor(Millbrook.Core.GameClock.At(0, 9) - c.Clock.Seconds);
    Console.WriteLine($"households with car {c.Pop.Households.Count(h => h.Alive && h.HasCar)}/{c.Pop.Households.Count(h => h.Alive)}; car at home {c.Pop.Households.Count(h => h.Alive && h.HasCar && h.CarAt == h.Home)}");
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
if (args.Length > 0 && args[0] == "economy-report")
{
    // economy-report <months> [city] [real]  — fast-forward unless 'real'
    var sw = System.Diagnostics.Stopwatch.StartNew();
    bool big = args.Contains("city"), real = args.Contains("real");
    Millbrook.Prof.On = args.Contains("prof");
    var c = new Millbrook.City(new Millbrook.CitySettings { FastGrowth = true });
    Millbrook.DemoTown.Build(c, new Millbrook.DemoTown.Options { City = big });
    c.Settings.FastGrowth = false;
    c.Settings.FastForward = !real;
    c.StartDay();
    Console.WriteLine($"built in {sw.Elapsed.TotalSeconds:F1}s");
    Console.WriteLine(EconomyReport.Line(c));
    int months = args.Length > 1 ? int.Parse(args[1]) : 12;
    for (int m = 0; m < months; m++)
    {
        var t0 = sw.Elapsed.TotalSeconds;
        int target = (c.Clock.Day / 30 + 1) * 30 + 1;
        c.RunFor(Millbrook.Core.GameClock.At(target, 0.5) - c.Clock.Seconds);
        Console.WriteLine(EconomyReport.Line(c) + $" | {sw.Elapsed.TotalSeconds - t0:F1}s");
        if (m % 6 == 5 || m == months - 1) { Console.WriteLine(EconomyReport.Budget(c)); Console.Write(EconomyReport.Detail(c)); }
    }
    Console.WriteLine($"{sw.Elapsed.TotalSeconds:F0}s total");
    if (Millbrook.Prof.On) foreach (var kv in Millbrook.Prof.Ms.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Key,-20} {kv.Value / 1000:F1}s");
    return 0;
}
if (args.Length > 0 && args[0] == "day-traffic")
{
    var c = Millbrook.Tests.EconomyTests.Town(real: true);
    int day = int.Parse(args[1]);
    c.RunFor(Millbrook.Core.GameClock.At(day, 5.5) - c.Clock.Seconds);
    for (double h = 5.5; h <= 9.5; h += 0.5)
    {
        c.RunFor(Millbrook.Core.GameClock.At(day, h) - c.Clock.Seconds);
        var t = c.Pop.Today;
        Console.WriteLine($"{c.Clock.Format()} vehicles {c.Traffic.Active} walkers {c.Travel.Peds.Active} | work expected {t.WorkExpected} arrived {t.WorkArrived} departures {t.Departures} car {t.CarTrips} walk {t.WalkTrips}");
    }
    return 0;
}
if (args.Length > 0 && args[0] == "mem-probe") { Millbrook.Tests.MemProbe.Run(); return 0; }
if (args.Length > 0 && args[0] == "mem-test")
{
    var c = Millbrook.Tests.EconomyTests.Town();
    c.RunFor(400 * 86400);
    long a = GC.GetTotalMemory(true);
    var ms = new MemoryStream(); Millbrook.Save.SaveGame.Save(c, ms); long size = ms.Length; ms.Position = 0;
    var bytes = ms.ToArray(); ms = null; c = null;
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long a2 = GC.GetTotalMemory(true);
    var d = Millbrook.Save.SaveGame.Load(new MemoryStream(bytes));
    long b = GC.GetTotalMemory(true);
    var d2 = Millbrook.Save.SaveGame.Load(new MemoryStream(bytes));
    long b2 = GC.GetTotalMemory(true);
    Console.WriteLine($"after dropping the original {a2 / 1e6:F0} MB; one loaded city {(b - a2) / 1e6:F0} MB; a second {(b2 - b) / 1e6:F0} MB");
    GC.KeepAlive(d2);
    Console.WriteLine($"before {a / 1e6:F0} MB, after load {b / 1e6:F0} MB, save {size / 1e6:F1} MB; life lines {d.Pop.Persons.Sum(p => p.Life?.Count ?? 0):N0}");
    GC.KeepAlive(d);
    return 0;
}
if (args.Length > 1 && args[0] == "layouts") { BuildToolTests.Draw(args[1]); return 0; }
if (args.Length > 0 && args[0] == "new-town") return NewTownReport.Run(args);
return TestRunner.Run(args);
