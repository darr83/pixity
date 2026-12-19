using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;

namespace Millbrook.Transport;

/// <summary>A footpath the player drew: through a park, between estates, to a station.</summary>
public sealed class Footpath
{
    public int Id;
    public bool Alive = true;
    public CubicBezier Curve;
    public Polyline Line;
}

/// <summary>A walked route as a line on the ground.</summary>
public sealed class WalkPath
{
    public Vector2[] Pts;
    public float[] Cum;
    public float Length => Cum[^1];

    public WalkPath(List<Vector2> pts)
    {
        // drop repeated points
        var clean = new List<Vector2>(pts.Count);
        foreach (var p in pts) if (clean.Count == 0 || Vector2.DistanceSquared(clean[^1], p) > 0.04f) clean.Add(p);
        if (clean.Count == 1) clean.Add(clean[0] + new Vector2(0.1f, 0));
        Pts = clean.ToArray();
        Cum = new float[Pts.Length];
        for (int i = 1; i < Pts.Length; i++) Cum[i] = Cum[i - 1] + Vector2.Distance(Pts[i - 1], Pts[i]);
    }

    public Vector2 At(float s, out Vector2 dir)
    {
        if (s <= 0) { dir = Geo.Norm(Pts[1] - Pts[0]); return Pts[0]; }
        if (s >= Length) { dir = Geo.Norm(Pts[^1] - Pts[^2]); return Pts[^1]; }
        int lo = 0, hi = Cum.Length - 1;
        while (hi - lo > 1) { int m = (lo + hi) >> 1; if (Cum[m] <= s) lo = m; else hi = m; }
        float f = (s - Cum[lo]) / Math.Max(1e-5f, Cum[lo + 1] - Cum[lo]);
        dir = Geo.Norm(Pts[lo + 1] - Pts[lo]);
        return Vector2.Lerp(Pts[lo], Pts[lo + 1], f);
    }
}

/// <summary>Where a walk starts or ends: a point beside a road (a front door, a stop, a car park).</summary>
public readonly record struct Spot(Vector2 Pos, int Seg, float S);

/// <summary>
/// The walking graph: pavements along every road (crossing at junctions) plus the footpaths the
/// player draws. Built lazily whenever roads or footpaths change; routes are shortest by distance.
/// </summary>
public sealed class WalkNetwork
{
    readonly City _c;
    public readonly List<Footpath> Paths = new();
    public int Version;
    int _builtRoads = -1, _builtPaths = -1;

    struct Edge { public int To; public float Len; public int Seg; public float S0, S1; public int Path; public bool Rev; public bool Bike, CycleOnly; }
    readonly List<Vector2> _pos = new();
    readonly List<List<Edge>> _adj = new();
    int _roadNodes;
    public const float Speed = 1.35f; // m/s, an average adult pace

    public WalkNetwork(City c) { _c = c; }

    public Footpath AddPath(Vector2 a, Vector2? ctrl, Vector2 b, out string error)
    {
        error = null;
        var curve = ctrl.HasValue ? CubicBezier.Quadratic(a, ctrl.Value, b) : CubicBezier.Line(a, b);
        if (curve.ApproxLength() < 8) { error = "Too short"; return null; }
        if (_c.Terrain.IsWater(b) || _c.Terrain.IsWater(a)) { error = "Can't end in water"; return null; }
        var f = new Footpath { Id = Paths.Count, Curve = curve, Line = Polyline.FromCurve(curve, 2f) };
        Paths.Add(f);
        Version++;
        return f;
    }

    public void RemovePath(int id) { if (id >= 0 && id < Paths.Count && Paths[id].Alive) { Paths[id].Alive = false; Version++; } }

    public int NearestPath(Vector2 p, float maxDist)
    {
        int best = -1; float bd = maxDist;
        foreach (var f in Paths)
        {
            if (!f.Alive) continue;
            f.Line.Closest(p, out float s);
            float d = Vector2.Distance(f.Line.PointAt(s), p);
            if (d < bd) { bd = d; best = f.Id; }
        }
        return best;
    }

    void EnsureBuilt()
    {
        var net = _c.Roads;
        if (_builtRoads == net.Version && _builtPaths == Version) return;
        _builtRoads = net.Version; _builtPaths = Version;
        _pos.Clear(); _adj.Clear();
        foreach (var n in net.Nodes) { _pos.Add(n.Pos); _adj.Add(new List<Edge>()); }
        _roadNodes = net.Nodes.Count;
        foreach (var s in net.Segments)
        {
            if (!s.Alive) continue;
            // no pavements beside dual carriageways, but a cycle track there can be ridden
            bool cycleOnly = s.Type == RoadType.DualCarriageway;
            if (cycleOnly && s.Bike != BikeLane.Track) continue;
            bool bike = s.Bike != BikeLane.None;
            float L = s.Length;
            _adj[s.A].Add(new Edge { To = s.B, Len = L, Seg = s.Id, S0 = 0, S1 = L, Path = -1, Bike = bike, CycleOnly = cycleOnly });
            _adj[s.B].Add(new Edge { To = s.A, Len = L, Seg = s.Id, S0 = L, S1 = 0, Path = -1, Bike = bike, CycleOnly = cycleOnly });
        }
        // footpaths: each end joins a nearby junction, the end of another path, or the pavement of the nearest road
        var ends = new List<(Vector2 p, int node)>();
        foreach (var f in Paths)
        {
            if (!f.Alive) continue;
            int a = Attach(f.Line.P[0], ends), b = Attach(f.Line.P[^1], ends);
            float L = f.Line.Length;
            _adj[a].Add(new Edge { To = b, Len = L, Seg = -1, Path = f.Id, Rev = false });
            _adj[b].Add(new Edge { To = a, Len = L, Seg = -1, Path = f.Id, Rev = true });
        }
    }

    int NewNode(Vector2 p) { _pos.Add(p); _adj.Add(new List<Edge>()); return _pos.Count - 1; }

    int Attach(Vector2 p, List<(Vector2 p, int node)> ends)
    {
        foreach (var (q, node) in ends) if (Vector2.Distance(p, q) < 8) return node;
        var net = _c.Roads;
        foreach (var n in net.Nodes) if (n.Alive && Vector2.Distance(n.Pos, p) < 10) { ends.Add((p, n.Id)); return n.Id; }
        int id = NewNode(p);
        ends.Add((p, id));
        int seg = net.NearestSegment(p, 40, out float s);
        if (seg >= 0 && net.Segments[seg].Type != RoadType.DualCarriageway)
        {
            var rs = net.Segments[seg];
            var at = rs.Center.PointAt(s);
            float link = Vector2.Distance(at, p);
            _adj[id].Add(new Edge { To = rs.A, Len = link + s, Seg = seg, S0 = s, S1 = 0, Path = -1 });
            _adj[rs.A].Add(new Edge { To = id, Len = link + s, Seg = seg, S0 = 0, S1 = s, Path = -1 });
            _adj[id].Add(new Edge { To = rs.B, Len = link + rs.Length - s, Seg = seg, S0 = s, S1 = rs.Length, Path = -1 });
            _adj[rs.B].Add(new Edge { To = id, Len = link + rs.Length - s, Seg = seg, S0 = rs.Length, S1 = s, Path = -1 });
        }
        return id;
    }

    /// <summary>Shortest walk between two spots by pavement and footpath. Returns null if there is no way.</summary>
    public WalkPath Route(Spot from, Spot to, out float length) => Route(from, to, out length, false, out _);

    /// <summary>
    /// Shortest walk, or for cyclists (cycle = true) the best ride: bike lanes and tracks count as
    /// shorter than they are, so riders go a little out of their way to use them, and ride in them.
    /// bikeMetres is how much of the route is on bike lanes.
    /// </summary>
    public WalkPath Route(Spot from, Spot to, out float length, bool cycle, out float bikeMetres)
    {
        length = 0; bikeMetres = 0;
        EnsureBuilt();
        var net = _c.Roads;
        if (from.Seg < 0 || to.Seg < 0 || !net.Segments[from.Seg].Alive || !net.Segments[to.Seg].Alive)
            return Straight(from.Pos, to.Pos, out length);
        var fs = net.Segments[from.Seg]; var ts = net.Segments[to.Seg];
        // same road: just walk along it
        if (from.Seg == to.Seg)
        {
            var pts = new List<Vector2> { from.Pos };
            AddPavement(pts, fs, from.S, to.S, SideOf(fs, from), SideOf(fs, to), cycle);
            pts.Add(to.Pos);
            var wp = new WalkPath(pts);
            length = wp.Length;
            if (fs.Bike != BikeLane.None) bikeMetres = MathF.Abs(to.S - from.S);
            return wp;
        }

        int n = _pos.Count;
        var dist = new float[n]; Array.Fill(dist, float.PositiveInfinity);
        var prev = new int[n]; Array.Fill(prev, -2);
        var prevEdge = new Edge[n];
        var pq = new PriorityQueue<int, float>();
        dist[fs.A] = from.S; prev[fs.A] = -1; pq.Enqueue(fs.A, from.S);
        float dB = fs.Length - from.S;
        if (dB < dist[fs.B]) { dist[fs.B] = dB; prev[fs.B] = -1; pq.Enqueue(fs.B, dB); }
        float goalA = to.S, goalB = ts.Length - to.S;
        float best = float.PositiveInfinity; int bestEnd = -1;
        while (pq.TryDequeue(out int u, out float d))
        {
            if (d > dist[u]) continue;
            if (d >= best) break;
            if (u == ts.A && d + goalA < best) { best = d + goalA; bestEnd = u; }
            if (u == ts.B && d + goalB < best) { best = d + goalB; bestEnd = u; }
            foreach (var e in _adj[u])
            {
                if (e.CycleOnly && !cycle) continue;
                float nd = d + (cycle && e.Bike ? e.Len * 0.75f : e.Len);
                if (nd < dist[e.To]) { dist[e.To] = nd; prev[e.To] = u; prevEdge[e.To] = e; pq.Enqueue(e.To, nd); }
            }
        }
        if (bestEnd < 0) return Straight(from.Pos, to.Pos, out length);

        // rebuild the node chain, then the line on the ground
        var chain = new List<int>();
        for (int v = bestEnd; v >= 0; v = prev[v]) { chain.Add(v); if (prev[v] == -1) break; }
        chain.Reverse();
        var outPts = new List<Vector2> { from.Pos };
        int first = chain[0];
        AddPavement(outPts, fs, from.S, first == fs.A ? 0 : fs.Length, SideOf(fs, from), 0, cycle);
        if (fs.Bike != BikeLane.None) bikeMetres += first == fs.A ? from.S : fs.Length - from.S;
        for (int i = 1; i < chain.Count; i++)
        {
            var e = prevEdge[chain[i]];
            if (e.Path >= 0)
            {
                var line = Paths[e.Path].Line;
                if (!e.Rev) outPts.AddRange(line.P); else for (int k = line.P.Length - 1; k >= 0; k--) outPts.Add(line.P[k]);
            }
            else if (e.Seg >= 0)
            {
                AddPavement(outPts, net.Segments[e.Seg], e.S0, e.S1, 0, 0, cycle);
                if (e.Bike) bikeMetres += MathF.Abs(e.S1 - e.S0);
            }
            else outPts.Add(_pos[chain[i]]);
        }
        AddPavement(outPts, ts, bestEnd == ts.A ? 0 : ts.Length, to.S, 0, SideOf(ts, to), cycle);
        if (ts.Bike != BikeLane.None) bikeMetres += bestEnd == ts.A ? to.S : ts.Length - to.S;
        outPts.Add(to.Pos);
        var path = new WalkPath(outPts);
        length = path.Length;
        return path;
    }

    static WalkPath Straight(Vector2 a, Vector2 b, out float length)
    {
        var p = new WalkPath(new List<Vector2> { a, b });
        length = p.Length * 1.3f; // no connected route: assume a winding way round
        return p;
    }

    /// <summary>Which pavement a spot is on: +1 left of A→B, -1 right.</summary>
    static int SideOf(RoadSegment s, Spot p)
    {
        var c = s.Center.PointAt(p.S);
        return Geo.Cross(s.Center.DirAt(p.S), p.Pos - c) < 0 ? 1 : -1; // Left(d) = (d.Y, -d.X): cross < 0 means left
    }

    /// <summary>Adds a stretch of pavement from s0 to s1. Side 0 means "keep left of the way we walk".
    /// Cyclists on a road with a bike lane or track ride in it, on the left.</summary>
    static void AddPavement(List<Vector2> pts, RoadSegment s, float s0, float s1, int side0, int side1, bool cycle = false)
    {
        bool lane = cycle && s.Bike != BikeLane.None;
        float off = lane ? s.BikeOffset : s.PavementOffset;
        bool forward = s1 >= s0;
        int walkSide = forward ? 1 : -1; // left of travel
        int sideStart = side0 != 0 ? side0 : walkSide, sideEnd = side1 != 0 ? side1 : walkSide;
        if (lane) sideStart = sideEnd = walkSide;
        float lo = Math.Min(s0, s1), hi = Math.Max(s0, s1);
        if (hi - lo < 0.5f)
        {
            var c = s.Center.PointAt(s0);
            pts.Add(c + Geo.Left(s.Center.DirAt(s0)) * off * sideStart);
            if (sideEnd != sideStart) pts.Add(c + Geo.Left(s.Center.DirAt(s0)) * off * sideEnd);
            return;
        }
        // walk on one side; cross mid-road only when the far end needs the other side
        int side = sideStart;
        var part = s.Center.Slice(lo, hi, !forward);
        for (int i = 0; i < part.P.Length; i++)
        {
            var d = i < part.P.Length - 1 ? part.P[i + 1] - part.P[i] : part.P[i] - part.P[i - 1];
            // Left of the travel direction; convert so +1 is always the left of A→B
            var left = Geo.Left(Geo.Norm(d)) * (forward ? 1 : -1);
            if (i == part.P.Length - 1 && sideEnd != side) { pts.Add(part.P[i] + left * off * side); side = sideEnd; }
            pts.Add(part.P[i] + left * off * side);
        }
    }

    /// <summary>A building's front door as a walk spot.</summary>
    public Spot Door(Zoning.Building b)
    {
        var lot = _c.Zones.Lots[b.Lot];
        return new Spot(lot.FrontMid, b.Seg, b.CentreS);
    }

    /// <summary>A spot on the pavement beside a road point (stops, ranks).</summary>
    public Spot Kerb(int seg, float s, int side = 1)
    {
        var rs = _c.Roads.Segments[seg];
        var c = rs.Center.PointAt(s);
        return new Spot(c + Geo.Left(rs.Center.DirAt(s)) * rs.PavementOffset * side, seg, s);
    }
}

/// <summary>Everyone walking right now, with where they are on their path (for drawing).</summary>
public sealed class Pedestrians
{
    public sealed class Walker
    {
        public int Id;
        public bool Alive;
        public WalkPath Path;
        public double Start;
        public float Speed;
        public int Person;
        public byte Look;     // clothing colour
    }

    public readonly List<Walker> All = new();
    readonly Stack<int> _free = new();
    public int Active;

    public int Add(WalkPath path, double start, float speed, int person, byte look)
    {
        int id;
        if (_free.Count > 0) id = _free.Pop(); else { id = All.Count; All.Add(new Walker { Id = id }); }
        var w = All[id];
        w.Alive = true; w.Path = path; w.Start = start; w.Speed = speed; w.Person = person; w.Look = look;
        Active++;
        return id;
    }

    public void Remove(int id)
    {
        if (id < 0 || id >= All.Count || !All[id].Alive) return;
        All[id].Alive = false; All[id].Path = null;
        _free.Push(id); Active--;
    }

    public Vector2 Where(Walker w, double now, out Vector2 dir) => w.Path.At((float)((now - w.Start) * w.Speed), out dir);

    public void Clear() { All.Clear(); _free.Clear(); Active = 0; }
}
