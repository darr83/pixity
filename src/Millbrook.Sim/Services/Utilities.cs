using System.Numerics;
using Millbrook.Zoning;

namespace Millbrook.Services;

/// <summary>
/// Power, water, sewage and bins. Buildings need to be within reach of a substation (power) and a
/// water tower or pumping station (water), and supply must cover demand or rolling cuts start.
/// Bin lorries drive real rounds from the depot on each street's bin day.
/// </summary>
public sealed class Utilities
{
    readonly City _c;
    public double PowerSupplyKw, PowerDemandKw, WaterSupply, WaterDemand, SewageCapacity;
    public int Unpowered, Unwatered;
    public bool RiverPolluted;
    public int BagsCollected, BinRounds;
    public float Wind = 0.6f;
    /// <summary>How much of a solar farm's power the sky allows this hour (0–1).</summary>
    public float Sun;
    readonly Queue<(int cell, int[] buildings)> _rounds = new();
    public const int TimerRound = 30;

    public Utilities(City c)
    {
        _c = c;
        c.Services.TripArrived += OnTrip;
        c.Services.Timer += OnTimer;
    }

    public static float DemandKw(Building b)
    {
        if (b.IsService)
            return b.Service switch
            {
                ServiceType.Hospital => 600, ServiceType.SecondarySchool => 120, ServiceType.CommunitySchool => 60, ServiceType.SmallSewage => 30, ServiceType.College => 90, ServiceType.PrimarySchool => 45,
                ServiceType.GasPowerStation or ServiceType.WindTurbine or ServiceType.Substation or ServiceType.WaterTower or ServiceType.GridConnection or ServiceType.SolarFarm => 0,
                ServiceType.WaterPumping or ServiceType.SewageWorks => 250, _ => 40,
            };
        return b.Style switch
        {
            Style.Shops => 12 + b.Households.Count * 1.2f, Style.Offices => 80, Style.Factory => 160, Style.Warehouse => 50,
            _ => b.Households.Count * 1.2f,
        };
    }

    /// <summary>Hourly: supply against demand and who is connected.</summary>
    int _covKey = -1;
    bool[] _onGrid = Array.Empty<bool>(), _wet = Array.Empty<bool>();
    int[] _people = Array.Empty<int>();

    public void Hourly(int hour)
    {
        var sv = _c.Services;
        var zm = _c.Zones;
        // wind changes slowly through the day
        Wind = Math.Clamp(Wind + _c.Rng.Range(-0.15f, 0.15f), 0.1f, 1f);
        PowerSupplyKw = 0;
        foreach (var b in sv.Built(ServiceType.GasPowerStation)) PowerSupplyKw += ServiceInfo.Get(b.Service).Capacity * Math.Min(1, sv.Quality(b) * 1.1);
        foreach (var b in sv.Built(ServiceType.WindTurbine)) PowerSupplyKw += ServiceInfo.Get(b.Service).Capacity * Wind;
        foreach (var b in sv.Built(ServiceType.GridConnection)) PowerSupplyKw += ServiceInfo.Get(b.Service).Capacity;
        Sun = Math.Clamp(MathF.Sin((hour - 5.5f) / 14f * MathF.PI), 0, 1) * (1 - 0.75f * Math.Clamp(_c.Weather?.CloudCover ?? 0, 0, 1));
        if (hour < 6 || hour > 19) Sun = 0;
        foreach (var b in sv.Built(ServiceType.SolarFarm)) PowerSupplyKw += ServiceInfo.Get(b.Service).Capacity * Sun;
        var feeders = sv.Built(ServiceType.Substation).Concat(sv.Built(ServiceType.GasPowerStation)).Concat(sv.Built(ServiceType.GridConnection)).Select(b => (b.Centre, ServiceInfo.Get(b.Service).Radius)).ToList();
        var water = sv.Built(ServiceType.WaterTower).Concat(sv.Built(ServiceType.WaterPumping)).Select(b => (b.Centre, ServiceInfo.Get(b.Service).Radius)).ToList();
        WaterSupply = sv.Built(ServiceType.WaterPumping).Sum(b => ServiceInfo.Get(b.Service).Capacity * Math.Min(1, sv.Quality(b) * 1.1));
        SewageCapacity = sv.Built(ServiceType.SewageWorks).Sum(b => ServiceInfo.Get(b.Service).Capacity * Math.Min(1, sv.Quality(b) * 1.1));

        SewageCapacity += sv.Built(ServiceType.SmallSewage).Sum(b => ServiceInfo.Get(b.Service).Capacity * Math.Min(1, sv.Quality(b) * 1.1));

        PowerDemandKw = 0; WaterDemand = 0;
        var connected = new List<Building>();
        // which buildings each substation and water tower reaches only changes when something is built
        int key = zm.Version * 31 + feeders.Count * 7 + water.Count;
        bool fresh = key != _covKey || _onGrid.Length < zm.Buildings.Count || hour == 0;
        if (fresh) { _covKey = key; _onGrid = new bool[zm.Buildings.Count]; _wet = new bool[zm.Buildings.Count]; _people = new int[zm.Buildings.Count]; }
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built) continue;
            if (fresh)
            {
                _onGrid[b.Id] = feeders.Any(f => Vector2.Distance(f.Centre, b.Centre) <= f.Radius);
                _wet[b.Id] = water.Any(f => Vector2.Distance(f.Centre, b.Centre) <= f.Radius);
                int n = 0; foreach (var h in b.Households) n += _c.Pop.Households[h].Members.Count;
                _people[b.Id] = n;
            }
            bool onGrid = _onGrid[b.Id];
            b.Watered = _wet[b.Id];
            if (onGrid) { connected.Add(b); PowerDemandKw += DemandKw(b); }
            else b.Powered = false;
            WaterDemand += _people[b.Id] * 0.15 + b.Jobs * 0.05;
        }
        // rolling power cuts when demand beats supply
        double cut = PowerDemandKw > 0 ? Math.Clamp(1 - PowerSupplyKw / PowerDemandKw, 0, 1) : 0;
        foreach (var b in connected)
        {
            bool off = cut > 0 && Core.Rng.Hash(b.Id, _c.Clock.Day * 24 + hour) % 1000 < cut * 1000 && b.Service != ServiceType.Hospital;
            b.Powered = !off;
        }
        // water shortage: furthest-from-supply homes lose pressure first
        if (WaterSupply < WaterDemand && WaterDemand > 0)
        {
            double share = 1 - WaterSupply / WaterDemand;
            foreach (var b in zm.Buildings)
                if (b.Alive && b.Watered && Core.Rng.Hash(b.Id, 5) % 1000 < share * 1000) b.Watered = false;
        }
        RiverPolluted = WaterDemand * 0.9 > SewageCapacity && _c.Pop.Count > 200;
        Unpowered = zm.Buildings.Count(b => b.Alive && b.State == BuildState.Built && !b.Powered && DemandKw(b) > 0);
        Unwatered = zm.Buildings.Count(b => b.Alive && b.State == BuildState.Built && !b.Watered && (b.Homes > 0 || b.Jobs > 0));
    }

    // ---------------------------------------------------------------- bins

    public static int BinDay(Building b) => (int)(b.Seed % 5) + 1; // Monday..Friday

    public void Daily(int day)
    {
        var zm = _c.Zones;
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built) continue;
            b.Waste += b.Households.Count * 1.0f + b.Workers.Count * 0.06f;
        }
        foreach (var s in _c.Services.States.Values) if (s.Type == ServiceType.Crematorium) s.UsedToday = 0;

        var dow = (int)Core.GameClock.Epoch.AddDays(day).DayOfWeek;
        if (dow is 0 or 6) return;
        // today's streets, grouped into 300 m rounds
        var groups = zm.Buildings.Where(b => b.Alive && b.State == BuildState.Built && BinDay(b) == dow && b.Waste > 0.5f)
            .GroupBy(b => ((int)(b.Centre.X / 300)) * 1000 + (int)(b.Centre.Y / 300));
        _rounds.Clear();
        foreach (var g in groups) _rounds.Enqueue((g.Key, g.Select(b => b.Id).ToArray()));
        // lorries leave at 07:00
        _c.Services.At(day * 86400.0 + 7 * 3600, TimerRound, 0);
    }

    void OnTimer(int kind, int a, int b)
    {
        if (kind == TimerRound) StartRounds();
    }

    void StartRounds()
    {
        foreach (var depot in _c.Services.Built(ServiceType.WasteDepot))
        {
            while (_rounds.Count > 0 && _c.Services.UnitsAvailable(depot) > 0)
            {
                var (cell, ids) = _rounds.Dequeue();
                var cen = ids.Select(i => _c.Zones.Buildings[i].Centre).Aggregate(Vector2.Zero, (x, y) => x + y) / ids.Length;
                var target = ids.Select(i => _c.Zones.Buildings[i]).OrderBy(x => Vector2.DistanceSquared(x.Centre, cen)).First();
                _c.Services.State(depot).UnitsOut++;
                _c.Services.Send(depot, target, 5, false, t => { t.Round = cell; t.Stage = 0; _roundIds[t.Id] = ids; });
            }
        }
    }

    readonly Dictionary<int, int[]> _roundIds = new();

    void OnTrip(ServiceTrip t, bool ok)
    {
        if (t.Round < 0) return;
        var depot = _c.Zones.Buildings[t.Base];
        if (t.Stage == 0)
        {
            // collect everything on this round, then head back
            if (_roundIds.Remove(t.Id, out var ids))
                foreach (var id in ids)
                {
                    var b = _c.Zones.Buildings[id];
                    BagsCollected += (int)b.Waste;
                    b.Waste = 0;
                }
            BinRounds++;
            _c.Services.State(depot).Served++;
            t.Stage = 1;
            _c.Services.Continue(t, _c.Zones.Buildings[t.To], depot, false);
        }
        else
        {
            _c.Services.State(depot).UnitsOut = Math.Max(0, _c.Services.State(depot).UnitsOut - 1);
            if (_rounds.Count > 0) StartRounds();
        }
    }

    public void AfterLoad() { _rounds.Clear(); _roundIds.Clear(); }
}
