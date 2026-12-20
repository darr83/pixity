using System.Numerics;
using Millbrook.Core;
using Millbrook.Zoning;

namespace Millbrook.Services;

/// <summary>Live state of one service building (school roll, GP list, beds, vehicles, plots…).</summary>
public sealed class ServiceState
{
    public int Building;
    public ServiceType Type;
    public int UnitsOut;                       // vehicles currently away from base
    public readonly List<int> Pupils = new();  // schools
    public readonly HashSet<int> Patients = new(); // GP list or hospital/care-home beds
    public readonly List<int> Queue = new();   // GP appointments waiting / hospital waiting list
    public int Plots;                          // cemetery plots used
    public int UsedToday;                      // cremations, appointments
    public string Rating = "Not inspected";
    public float Score;                        // last quality score
    public int NextInspection;
    // statistics
    public int Served, Births, Deaths, Incidents;
    public double ResponseTotal; public int ResponseCount;
    public double AvgResponseMin => ResponseCount > 0 ? ResponseTotal / ResponseCount / 60 : 0;
}

/// <summary>A trip by a service vehicle (fire engine, police car, ambulance, hearse, bin lorry).</summary>
public sealed class ServiceTrip
{
    public int Id;
    public int Base;            // station building
    public int To;              // target building
    public byte Kind;
    public bool Blue;
    public int Incident = -1;
    public int Death = -1;
    public int Round = -1;
    public int Patient = -1;
    public int Stage;           // meaning depends on the job
    public double Start;
    public int Vehicle = -1;
}

/// <summary>
/// Places service buildings, runs their vehicles through real traffic and keeps their state.
/// The individual services (schools, health, emergencies, death care, utilities) build on this.
/// </summary>
public sealed class ServiceManager
{
    readonly City _c;
    public readonly Dictionary<int, ServiceState> States = new();
    public readonly Dictionary<int, ServiceTrip> Trips = new();
    int _nextTrip = 1;
    readonly PriorityQueue<(int kind, int a, int b), double> _events = new();
    public event Action<ServiceTrip, bool> TripArrived;
    public event Action<int, int, int> Timer; // kind, a, b

    public ServiceManager(City c) { _c = c; }

    public IEnumerable<Building> Built(ServiceType t) =>
        _c.Zones.Buildings.Where(b => b.Alive && b.Service == t && b.State == BuildState.Built);

    public IEnumerable<Building> BuiltIn(ServiceCategory cat) =>
        _c.Zones.Buildings.Where(b => b.Alive && b.IsService && b.State == BuildState.Built && ServiceInfo.Get(b.Service).Category == cat);

    public ServiceState State(Building b)
    {
        if (!States.TryGetValue(b.Id, out var s)) States[b.Id] = s = new ServiceState { Building = b.Id, Type = b.Service };
        return s;
    }

    public double BudgetOf(ServiceType t) => _c.Council.Budget[(int)ServiceInfo.Get(t).Category];

    /// <summary>Share of posts filled (buildings without staff count as fully staffed).</summary>
    public float Staffing(Building b) => b.Jobs == 0 ? 1f : Math.Min(1f, b.Workers.Count / (float)b.Jobs);

    /// <summary>How well a service is running: staff, budget, power and water. About 0.3–1.3.</summary>
    public float Quality(Building b)
    {
        float q = 0.25f + 0.75f * Staffing(b);
        q *= (float)Math.Clamp(0.55 + 0.45 * BudgetOf(b.Service), 0.5, 1.25);
        if (!b.Powered) q *= 0.6f;
        if (!b.Watered) q *= 0.8f;
        return q;
    }

    public int UnitsAvailable(Building b)
    {
        var info = ServiceInfo.Get(b.Service);
        int units = (int)MathF.Round(info.Units * Math.Min(1f, Staffing(b) * 1.15f) * (float)Math.Min(1, BudgetOf(b.Service)));
        if (info.Units > 0 && Staffing(b) > 0.2f) units = Math.Max(1, units);
        return Math.Max(0, units - State(b).UnitsOut);
    }

    // ---------------------------------------------------------------- placing

    /// <summary>
    /// Where the building would really go for a click at p: if a neighbour or a side road is in the
    /// way, it slides along the road to the nearest spot that fits (up to its own width away).
    /// </summary>
    public Vector2 NudgeToFit(ServiceType t, Vector2 p)
    {
        var info = ServiceInfo.Get(t);
        var q = _c.Zones.FitServiceLot(p, info.Width, info.Depth, out int seg, out _, out string error);
        if (error == null || seg < 0 || (error != "Something is already built there" && error != "A road is in the way")) return p;
        var s = _c.Roads.Segments[seg];
        s.Center.Closest(p, out float at);
        var dir = s.Center.DirAt(at);
        for (float k = 2; k <= info.Width + 8; k += 2)
            foreach (float sign in new[] { 1f, -1f })
            {
                var cand = p + dir * (k * sign);
                var q2 = _c.Zones.FitServiceLot(cand, info.Width, info.Depth, out int seg2, out _, out string e2);
                if (q2 != null && e2 == null && seg2 == seg) return cand;
            }
        return p;
    }

    public Vector2[] Preview(ServiceType t, Vector2 p, out string error, bool nudge = false)
    {
        var info = ServiceInfo.Get(t);
        if (nudge) p = NudgeToFit(t, p);
        var q = _c.Zones.FitServiceLot(p, info.Width, info.Depth, out _, out _, out error);
        if (q != null && info.NearWater && !NearWater((q[0] + q[1] + q[2] + q[3]) * 0.25f, 70))
        { error = "Must be built by the river or a lake"; return q; }
        return q;
    }

    public bool NearWater(Vector2 p, float r)
    {
        for (float a = 0; a < MathF.Tau; a += MathF.Tau / 16)
            for (float d = 10; d <= r; d += 10)
                if (_c.Terrain.IsWater(p + d * new Vector2(MathF.Cos(a), MathF.Sin(a)))) return true;
        return false;
    }

    public Building Place(ServiceType t, Vector2 p, out string error, bool nudge = false)
    {
        var info = ServiceInfo.Get(t);
        if (nudge) p = NudgeToFit(t, p);
        var q = Preview(t, p, out error);
        if (q == null || error != null) return null;
        if (!_c.Settings.FreeBuilding && !_c.Council.CanAfford(info.Cost)) { error = "Not enough money"; return null; }
        _c.Zones.FitServiceLot(p, info.Width, info.Depth, out int seg, out float cs, out _);
        bool instant = _c.Settings.FastGrowth;
        var b = _c.Zones.AddServiceLot(q, seg, cs, t, info.Floors, info.Jobs, info.MinEdu, instant);
        if (!_c.Settings.FreeBuilding) _c.Council.SpendOnService(info.Cost);
        State(b).NextInspection = _c.Clock.Day + 90;
        return b;
    }

    public double[] MonthlyUpkeep()
    {
        var u = new double[Economy.Council.Categories];
        foreach (var b in _c.Zones.Buildings)
        {
            if (!b.Alive || !b.IsService || b.State != BuildState.Built) continue;
            var info = ServiceInfo.Get(b.Service);
            u[(int)info.Category] += info.Upkeep * _c.Council.Budget[(int)info.Category];
        }
        return u;
    }

    /// <summary>The nearest built service of a type (by straight distance), optionally with a filter.</summary>
    public Building Nearest(ServiceType t, Vector2 p, Func<Building, bool> ok = null)
    {
        Building best = null; float bd = float.MaxValue;
        foreach (var b in Built(t))
        {
            if (ok != null && !ok(b)) continue;
            float d = Vector2.DistanceSquared(b.Centre, p);
            if (d < bd) { bd = d; best = b; }
        }
        return best;
    }

    // ---------------------------------------------------------------- vehicles

    /// <summary>Sends a service vehicle from one building to another through real traffic.</summary>
    public ServiceTrip Send(Building from, Building to, byte kind, bool blue, Action<ServiceTrip> setup = null, double turnout = 0)
    {
        var t = new ServiceTrip { Id = _nextTrip++, Base = from.Id, To = to.Id, Kind = kind, Blue = blue, Start = _c.Clock.Seconds };
        setup?.Invoke(t);
        Trips[t.Id] = t;
        if (turnout > 0) _events.Enqueue((-1, t.Id, 0), _c.Clock.Seconds + turnout); // crew getting to the vehicle
        else Launch(t, from);
        return t;
    }

    void Launch(ServiceTrip t, Building from)
    {
        var to = _c.Zones.Buildings[t.To];
        var route = _c.Settings.FastForward ? null : _c.Router.Route(from.Seg, from.CentreS, to.Seg, to.CentreS, out double est);
        if (route != null)
        {
            int vid = _c.Traffic.Spawn(route, from.CentreS, to.Seg, to.CentreS, -t.Id, (int)t.Kind, t.Kind, t.Blue);
            if (vid >= 0) { t.Vehicle = vid; return; }
        }
        // no road route (or the start is blocked): travel without a visible vehicle
        double dur = Vector2.Distance(from.Centre, to.Centre) * 1.3 / (t.Blue ? 14 : 10) + 30;
        _events.Enqueue((0, t.Id, 0), _c.Clock.Seconds + dur);
    }

    /// <summary>Sends an existing trip on to a new target (e.g. ambulance from the scene to hospital).</summary>
    public void Continue(ServiceTrip t, Building from, Building to, bool blue)
    {
        t.To = to.Id; t.Blue = blue; t.Vehicle = -1;
        Trips[t.Id] = t;
        Launch(t, from);
    }

    public void OnVehicleEnded(int tripId, bool ok)
    {
        if (!Trips.Remove(tripId, out var t)) return;
        TripArrived?.Invoke(t, ok);
    }

    /// <summary>Runs a callback after a delay (on-scene time, funerals…).</summary>
    public void After(double seconds, int kind, int a, int b = 0) => _events.Enqueue((kind, a, b), _c.Clock.Seconds + seconds);

    public void At(double time, int kind, int a, int b = 0) => _events.Enqueue((kind, a, b), time);

    public void Process(double now)
    {
        while (_events.TryPeek(out var e, out double t) && t <= now)
        {
            _events.Dequeue();
            if (e.kind == -1)
            {
                if (Trips.TryGetValue(e.a, out var trip)) Launch(trip, _c.Zones.Buildings[trip.Base]);
            }
            else if (e.kind == 0)
            {
                if (Trips.Remove(e.a, out var trip)) TripArrived?.Invoke(trip, true);
            }
            else Timer?.Invoke(e.kind, e.a, e.b);
        }
    }

    public void AfterLoad()
    {
        Trips.Clear();
        _events.Clear();
        foreach (var s in States.Values) { s.UnitsOut = 0; s.Queue.Clear(); }
    }

    internal int NextTrip { get => _nextTrip; set => _nextTrip = value; }
}
