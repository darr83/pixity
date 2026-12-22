using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Tests;

/// <summary>
/// Plays a new game the way a sensible player would: starts on the empty map with the starting money,
/// lays streets, zones what is in demand, adds services when the town can afford them, and prints a line
/// a month. Used to check the pace and the money of the first years ("new-town 24").
/// </summary>
public static class NewTownReport
{
    public sealed class Player
    {
        public readonly City C;
        readonly Vector2 _o = StartingMap.ValleyEnd;
        int _row, _homes;
        public readonly List<string> Log = new();
        public Player(City c) { C = c; }

        void Note(string s) => Log.Add($"{C.Clock.Format()} {s}");

        public Building Service(ServiceType t, Vector2 near)
        {
            if (!C.Council.CanAfford(ServiceInfo.Get(t).Cost)) return null;
            for (int r = 0; r < 16; r++)
                for (int a = 0; a < 12; a++)
                {
                    var b = C.PlaceService(t, near + r * 35 * new Vector2(MathF.Cos(a * MathF.PI / 6), MathF.Sin(a * MathF.PI / 6)), true);
                    if (b != null) { Note($"built {t}"); return b; }
                }
            Note($"NO ROOM for {t}: {C.LastMessage}");
            return null;
        }

        bool Zone(Vector2 a, Vector2 b, ZoneType t, Style s, Tenure ten = Tenure.Private)
        {
            var q = new[] { a, new Vector2(b.X, a.Y), b, new Vector2(a.X, b.Y) };
            var z = C.CreateZone(q, t, s, ten);
            Note(z == null ? $"ZONE FAILED {s}: {C.LastMessage}" : $"zoned {z.Lots.Count} {s}");
            return z != null;
        }

        public void Start()
        {
            C.BuildRoad(_o, null, _o + new Vector2(0, -420), RoadType.Street); Note(C.LastMessage);
            Row();
            Service(ServiceType.WindTurbine, _o + new Vector2(30, 200));
            Service(ServiceType.Substation, _o + new Vector2(30, 60));
            Vector2 river = default; float best = float.MaxValue;
            for (int i = 0; i < 3600; i++)
            {
                var p = _o + new Vector2(i % 60 - 30, i / 60 - 30) * 25;
                if (!C.Terrain.InBounds(p) || C.Terrain.IsWater(p) || !C.Services.NearWater(p, 50)) continue;
                float d = Vector2.Distance(p, _o); if (d < best) { best = d; river = p; }
            }
            var from = _o + new Vector2(-240, 0);
            C.BuildRoad(from, null, river + Vector2.Normalize(from - river) * 10, RoadType.CountryLane); Note(C.LastMessage);
            Service(ServiceType.WaterPumping, river);
            Service(ServiceType.WaterTower, _o + new Vector2(-30, 80));
        }

        /// <summary>One more cross street with homes on one side of the spine and work on the other.</summary>
        void Row()
        {
            float y = _o.Y - _row * 90; _row++;
            if (_row > 5) return;
            C.BuildRoad(new Vector2(_o.X, y), null, new Vector2(_o.X - 240, y), RoadType.Street); Note(C.LastMessage);
            C.BuildRoad(new Vector2(_o.X, y), null, new Vector2(_o.X + 240, y), RoadType.Street); Note(C.LastMessage);
            Zone(new Vector2(_o.X - 238, y - 40), new Vector2(_o.X - 12, y + 40), ZoneType.Residential, _homes++ % 3 == 0 ? Style.Terrace : Style.Semi);
            switch (_row)
            {
                case 1: Zone(new Vector2(_o.X + 12, y - 40), new Vector2(_o.X + 130, y + 40), ZoneType.Commercial, Style.Shops); break;
                case 2: Zone(new Vector2(_o.X + 12, y - 44), new Vector2(_o.X + 200, y + 44), ZoneType.Commercial, Style.Offices); break;
                case 3: Zone(new Vector2(_o.X + 12, y - 40), new Vector2(_o.X + 238, y + 40), ZoneType.Residential, Style.Flats); break;
                default: Zone(new Vector2(_o.X + 12, y - 40), new Vector2(_o.X + 238, y + 40), ZoneType.Residential, Style.Semi, Tenure.Social); break;
            }
        }

        static readonly (int pop, ServiceType t)[] Wants =
        {
            (150, ServiceType.PrimarySchool), (250, ServiceType.GpSurgery), (400, ServiceType.WasteDepot), (500, ServiceType.Park),
            (700, ServiceType.FuneralDirector), (900, ServiceType.FireStation), (1100, ServiceType.PoliceStation), (1200, ServiceType.SewageWorks), (1500, ServiceType.AmbulanceStation), (1600, ServiceType.SecondarySchool),
        };
        int _want;
        public void Month()
        {
            int vacant = C.Zones.Buildings.Where(b => b.Alive && !b.IsService).Sum(b => b.State == BuildState.Built ? b.VacantHomes : b.Homes);
            if (vacant < 25 && _row < 5 && C.Council.Funds > 700_000) Row();
            while (_want < Wants.Length && C.Pop.Count >= Wants[_want].pop && C.Council.Funds > ServiceInfo.Get(Wants[_want].t).Cost + 300_000)
                Service(Wants[_want++].t, _o + new Vector2(-60, -150));
        }
    }

    public static string Line(City c)
    {
        var bs = c.Zones.Buildings.Where(b => b.Alive && !b.IsService).ToList();
        var m = c.Council.History.Count > 0 ? c.Council.History[^1] : c.Council.Current;
        double run = m.Income - m.Spending - m.LotSales - m.LoanIn - m.GrowthGrants + m.RoadBuilding + m.ServiceBuilding;
        return $"{c.Clock.Format()} pop {c.Pop.Count,5} homes {bs.Sum(b => b.Households.Count)}/{bs.Sum(b => b.Homes)} built {bs.Count(b => b.State == BuildState.Built)}/{bs.Count} jobs {bs.Sum(b => b.Workers.Count)}/{bs.Where(b => b.State == BuildState.Built).Sum(b => b.JobTarget)} unemp {c.Pop.Unemployed} demand {c.Demand:F2} happy {c.Life.AvgHappiness:F0} funds £{c.Council.Funds / 1e6:F2}m running {run / 1000:+0;-0}k/month firms {c.Market.All.Count(f => f.Open)} outside {bs.Sum(b => b.Outside)} wants H{c.Wants.Homes:F1} S{c.Wants.Shops:F1} O{c.Wants.Offices:F1}({c.Wants.OfficeRoom:F0}) I{c.Wants.Industry:F1}";
    }

    public static int Run(string[] args)
    {
        int months = args.Length > 1 ? int.Parse(args[1]) : 24;
        var c = StartingMap.Create(new CitySettings { FastForward = !args.Contains("real") });
        var p = new Player(c);
        p.Start();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (args.Contains("days")) for (int d = 0; d < 30; d++) { c.RunFor(86400); Console.WriteLine(Line(c)); }
        for (int m = 0; m < months; m++)
        {
            p.Month();
            c.RunFor(GameClock.At((c.Clock.Day / 30 + 1) * 30, 0.5) - c.Clock.Seconds);
            foreach (var l in p.Log) Console.WriteLine("     " + l); p.Log.Clear();
            Console.WriteLine(Line(c));
            foreach (var a in c.Advisers.Current.Take(5)) Console.WriteLine("        ! " + a.Text);
        }
        var mo = c.Council.History[^1];
        foreach (var f in typeof(Millbrook.Economy.Council.Month).GetFields())
            if (f.FieldType == typeof(double) && (double)f.GetValue(mo) != 0) Console.Write($"{f.Name} {(double)f.GetValue(mo) / 1000:F1}k  ");
        Console.WriteLine("services " + string.Join(" ", mo.ServiceUpkeep.Select(x => $"{x / 1000:F0}")));
        Console.WriteLine($"{sw.Elapsed.TotalSeconds:F1}s");
        return 0;
    }
}
