using System.Numerics;
using Millbrook.Traffic;

namespace Millbrook.Leisure;

/// <summary>A coach or car of visitors driving in from the edge of the map (or back out again).</summary>
public sealed class VisitorRun
{
    public int Id;
    public int Building;        // where they're going to (or leaving from)
    public bool Leaving;
    public byte Kind;           // VehicleKind.Coach or Car
    public string Who;          // "Tour coach", "Away fans", "Day trippers"…
    public int Vehicle = -1;
}

/// <summary>
/// Traffic from outside the town: tour coaches, away fans and day trippers drive in along the roads
/// to the map edge, park up, and drive out again later. Tourism, football and events book them.
/// </summary>
public sealed class Visitors
{
    readonly City _c;
    public const int TripBase = 1_200_000_000;   // traffic trip ids: -(TripBase + run)
    public const int MaxOnRoad = 36;
    readonly PriorityQueue<VisitorRun, double> _due = new();
    public readonly Dictionary<int, VisitorRun> Active = new();
    int _next = 1;
    public int OnRoad, InToday, CoachesToday;

    public Visitors(City c) { _c = c; }

    /// <summary>Books a vehicle to arrive at 'building' around 'arrive' and leave around 'leave'.</summary>
    public void Book(int building, double arrive, double leave, byte kind, string who)
    {
        if (_c.Settings.FastForward || building < 0) return;
        var b = _c.Zones.Buildings[building];
        var edge = _c.Freight.NearestEdge(b.Centre);
        if (edge == null) return;
        double drive = Vector2.Distance(edge.Value.Pos, b.Centre) * 1.35 / 11;
        _due.Enqueue(new VisitorRun { Id = _next++, Building = building, Kind = kind, Who = who }, Math.Max(_c.Clock.Seconds, arrive - drive));
        if (leave > arrive) _due.Enqueue(new VisitorRun { Id = _next++, Building = building, Kind = kind, Who = who, Leaving = true }, leave);
    }

    public void Process(double now)
    {
        int guard = 0;
        while (_due.TryPeek(out var run, out double t) && t <= now && guard++ < 8)
        {
            if (OnRoad >= MaxOnRoad) return;
            _due.Dequeue();
            Launch(run);
        }
    }

    void Launch(VisitorRun run)
    {
        var b = _c.Zones.Buildings[run.Building];
        if (!b.Alive) return;
        var e = _c.Freight.NearestEdge(b.Centre);
        if (e == null) return;
        var (a, sa, z, sz) = run.Leaving ? (b.Seg, b.CentreS, e.Value.Seg, e.Value.S) : (e.Value.Seg, e.Value.S, b.Seg, b.CentreS);
        if (a < 0 || z < 0 || !_c.Roads.Segments[a].Alive || !_c.Roads.Segments[z].Alive) return;
        var route = _c.Router.Route(a, sa, z, sz, out _);
        if (route == null) return;
        int vid = _c.Traffic.Spawn(route, sa, z, sz, -(TripBase + run.Id), (int)(run.Id % 8), run.Kind);
        if (vid < 0) return; // the road's busy: they give up and stay at home
        run.Vehicle = vid;
        Active[run.Id] = run;
        OnRoad++;
        if (!run.Leaving) InToday++;
        if (run.Kind == VehicleKind.Coach) CoachesToday++;
    }

    public void OnVehicleEnded(int id)
    {
        if (Active.Remove(id)) OnRoad = Math.Max(0, OnRoad - 1);
    }

    public VisitorRun OfVehicle(int tripId) => Active.TryGetValue(-tripId - TripBase, out var r) ? r : null;

    public void NewDay() { InToday = 0; CoachesToday = 0; }

    public void AfterLoad() { _due.Clear(); Active.Clear(); OnRoad = 0; }
}
