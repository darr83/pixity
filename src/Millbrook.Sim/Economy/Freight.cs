using System.Numerics;
using Millbrook.Roads;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>A delivery: crates from a factory, warehouse or the edge of the map to a buyer (or out of town).</summary>
public sealed class Shipment
{
    public int Id;
    public int From = -1, To = -1;       // buildings; -1 = the map edge (import / export)
    public int Edge = -1;                // which edge link
    public float Qty;
    public float Price;                  // £ per crate the buyer pays
    public byte Kind;                    // VehicleKind.Van or Lorry
    public int Vehicle = -1;
    public double Start;
    public bool Done;
    public string What => From < 0 ? "Import" : To < 0 ? "Export" : "Delivery";
}

/// <summary>A road out of the map (motorway or A-road end) where imports arrive and exports leave.</summary>
public readonly record struct EdgeLink(int Seg, float S, Vector2 Pos);

/// <summary>
/// Moves goods by road. Every shipment is a real van or lorry in traffic, from its depot to the buyer;
/// imports come in from the edge of the map and exports drive out to it.
/// </summary>
public sealed class Freight
{
    readonly City _c;
    public const int TripBase = 500_000_000;   // traffic trip ids: -(TripBase + shipment)
    public const int MaxOnRoad = 70;
    public readonly Dictionary<int, Shipment> Active = new();
    public readonly List<Shipment> Recent = new();
    readonly Queue<Shipment> _waiting = new();
    readonly PriorityQueue<int, double> _abstract = new();
    int _next = 1;
    public int OnRoad;
    public int DeliveriesToday, ImportsToday, ExportsToday;
    public int DeliveriesYesterday, ImportsYesterday, ExportsYesterday;
    public float CratesToday;
    public event Action<Shipment> Delivered;

    List<EdgeLink> _edges = new();
    int _edgeVersion = -1;

    public Freight(City c) { _c = c; }

    /// <summary>Dead-end main roads near the map boundary: the city's links to the outside world.</summary>
    public List<EdgeLink> Edges
    {
        get
        {
            if (_edgeVersion == _c.Roads.Version) return _edges;
            _edgeVersion = _c.Roads.Version;
            _edges = new List<EdgeLink>();
            var net = _c.Roads;
            float size = _c.Terrain.Size;
            var cand = new List<(float d, EdgeLink e)>();
            for (int i = 0; i < net.Nodes.Count; i++)
            {
                var n = net.Nodes[i];
                if (!n.Alive || n.Segs.Count != 1) continue;
                var sg = net.Segments[n.Segs[0]];
                if (!sg.Alive || sg.Type == RoadType.Close) continue;
                float d = MathF.Min(MathF.Min(n.Pos.X, n.Pos.Y), MathF.Min(size - n.Pos.X, size - n.Pos.Y));
                float s = sg.A == i ? sg.TrimA + 3 : sg.Length - sg.TrimB - 3;
                bool main = sg.Type is RoadType.ARoad or RoadType.DualCarriageway or RoadType.Avenue;
                cand.Add((d - (main ? 200 : 0), new EdgeLink(sg.Id, s, n.Pos)));
            }
            _edges = cand.Where(c => c.d < 260).OrderBy(c => c.d).Select(c => c.e).ToList();
            if (_edges.Count == 0 && cand.Count > 0) _edges.Add(cand.OrderBy(c => c.d).First().e);
            return _edges;
        }
    }

    public EdgeLink? NearestEdge(Vector2 p)
    {
        var es = Edges;
        if (es.Count == 0) return null;
        return es.OrderBy(e => Vector2.DistanceSquared(e.Pos, p)).First();
    }

    /// <summary>Books a shipment; it leaves as soon as a vehicle can get onto the road.</summary>
    public Shipment Send(int from, int to, float qty, float price, byte kind)
    {
        var s = new Shipment { Id = _next++, From = from, To = to, Qty = qty, Price = price, Kind = kind, Start = _c.Clock.Seconds };
        Vector2 at = from >= 0 ? _c.Zones.Buildings[from].Centre : _c.Zones.Buildings[to].Centre;
        if (from < 0 || to < 0)
        {
            var e = NearestEdge(at);
            if (e == null) { Finish(s, true); return s; }  // no road out: handled abstractly at once
            s.Edge = Edges.IndexOf(e.Value);
        }
        Active[s.Id] = s;
        if (from < 0) ImportsToday++; else if (to < 0) ExportsToday++;
        _waiting.Enqueue(s);
        return s;
    }

    /// <summary>Hourly: start waiting shipments while there's room on the roads.</summary>
    public void Dispatch()
    {
        int n = _waiting.Count;
        // spread the day's deliveries over the working day rather than sending them all at six
        int hoursLeft = Math.Max(1, 19 - _c.Clock.HourOfDay);
        int budget = _c.Settings.FastForward ? n : Math.Max(10, (int)Math.Ceiling(n / (double)hoursLeft));
        while (n-- > 0 && _waiting.Count > 0 && budget-- > 0)
        {
            if (OnRoad >= MaxOnRoad && !_c.Settings.FastForward) break;
            var s = _waiting.Dequeue();
            if (!Launch(s)) { _waiting.Enqueue(s); budget++; }
        }
    }

    (int seg, float s) Ends(int building, int edge)
    {
        if (building >= 0) { var b = _c.Zones.Buildings[building]; return (b.Seg, b.CentreS); }
        var e = Edges[Math.Clamp(edge, 0, Edges.Count - 1)];
        return (e.Seg, e.S);
    }

    Vector2 PosOf(int building, int edge) => building >= 0 ? _c.Zones.Buildings[building].Centre : Edges[Math.Clamp(edge, 0, Edges.Count - 1)].Pos;

    bool Launch(Shipment s)
    {
        if (s.Done) return true;
        if (Edges.Count == 0 && (s.From < 0 || s.To < 0)) { Finish(s, true); return true; }
        double dist = Vector2.Distance(PosOf(s.From, s.Edge), PosOf(s.To, s.Edge));
        if (!_c.Settings.FastForward)
        {
            var (a, sa) = Ends(s.From, s.Edge);
            var (b, sb) = Ends(s.To, s.Edge);
            if (a >= 0 && b >= 0 && _c.Roads.Segments[a].Alive && _c.Roads.Segments[b].Alive)
            {
                var route = _c.Router.Route(a, sa, b, sb, out _);
                if (route != null)
                {
                    int vid = _c.Traffic.Spawn(route, sa, b, sb, -(TripBase + s.Id), (int)(s.Id % 8), s.Kind);
                    if (vid < 0) return false; // the depot exit is blocked: try next hour
                    s.Vehicle = vid; OnRoad++;
                    return true;
                }
            }
        }
        // no route (or a headless run): the goods arrive after the time the drive would take
        _abstract.Enqueue(s.Id, _c.Clock.Seconds + dist * 1.35 / 9 + 120);
        return true;
    }

    public void Process(double now)
    {
        while (_abstract.TryPeek(out int id, out double t) && t <= now)
        {
            _abstract.Dequeue();
            if (Active.TryGetValue(id, out var s)) Finish(s, true);
        }
    }

    /// <summary>Traffic reports a van or lorry has arrived (or given up: the goods still get there).</summary>
    public void OnVehicleEnded(int id, bool ok)
    {
        if (!Active.TryGetValue(id, out var s)) return;
        OnRoad = Math.Max(0, OnRoad - 1);
        s.Vehicle = -1;
        Finish(s, ok);
    }

    void Finish(Shipment s, bool ok)
    {
        if (s.Done) return;
        s.Done = true;
        Active.Remove(s.Id);
        DeliveriesToday++;
        CratesToday += s.Qty;
        Recent.Add(s);
        if (Recent.Count > 200) Recent.RemoveRange(0, Recent.Count - 200);
        Delivered?.Invoke(s);
    }

    public Shipment OfVehicle(int vehicleTrip) => Active.TryGetValue(-vehicleTrip - TripBase, out var s) ? s : null;

    public void NewDay() { DeliveriesYesterday = DeliveriesToday; ImportsYesterday = ImportsToday; ExportsYesterday = ExportsToday; DeliveriesToday = ImportsToday = ExportsToday = 0; CratesToday = 0; }

    /// <summary>After loading: goods on the road arrive at once.</summary>
    public void AfterLoad()
    {
        foreach (var s in Active.Values.ToList()) Finish(s, true);
        _waiting.Clear(); _abstract.Clear(); OnRoad = 0;
    }

    internal int NextId { get => _next; set => _next = value; }
}
