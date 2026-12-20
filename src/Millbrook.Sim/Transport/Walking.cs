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
    /// <summary>Marked pedestrian crossings on the way, in order.</summary>
    public CrossMark[] Marks = Array.Empty<CrossMark>();

    /// <param name="marks">Crossings used: the points where the walker steps off and back onto the kerb, and the crossing's key.</param>
    public WalkPath(List<Vector2> pts, List<(int i0, int i1, int key)> marks = null)
    {
        // drop repeated points
        var clean = new List<Vector2>(pts.Count);
        var map = marks != null && marks.Count > 0 ? new int[pts.Count] : null;
        for (int i = 0; i < pts.Count; i++)
        {
            if (clean.Count == 0 || Vector2.DistanceSquared(clean[^1], pts[i]) > 0.04f) clean.Add(pts[i]);
            if (map != null) map[i] = clean.Count - 1;
        }
        if (clean.Count == 1) clean.Add(clean[0] + new Vector2(0.1f, 0));
        Pts = clean.ToArray();
        Cum = new float[Pts.Length];
        for (int i = 1; i < Pts.Length; i++) Cum[i] = Cum[i - 1] + Vector2.Distance(Pts[i - 1], Pts[i]);
        if (map != null)
        {
            var list = new List<CrossMark>();
            foreach (var (i0, i1, key) in marks)
            {
                float d0 = Cum[map[i0]], d1 = Cum[map[i1]];
                if (d1 > d0 + 0.5f) list.Add(new CrossMark(d0, d1, key));
            }
            Marks = list.ToArray();
        }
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

/// <summary>A marked crossing on a walk: from D0 to D1 metres along the path, over the crossing with this key (RoadSegment.CrossKey).</summary>
public readonly record struct CrossMark(float D0, float D1, int Key);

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
        _pos.Clear(); _adj.Clear(); _rings.Clear();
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
        if (!cycle) { var walked = WalkChain(from, to, chain, prevEdge); length = walked.Length; return walked; }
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

    // ---------------------------------------------------------------- walking round junctions

    /// <summary>The kerb corners round a junction: two per road (either side of where people cross it), in order round the junction.</summary>
    sealed class Ring
    {
        public int[] Seg, End;
        public Vector2[] K;      // 2 per arm: [2i] and [2i+1] are the two kerbs of arm i; [2i+1] and [2i+2] share a corner
        public float[] Cost;     // per arm: what crossing it is worth, in metres walked
        public int[] Key;        // per arm: the marked crossing's key, or -1
    }
    readonly Dictionary<int, Ring> _rings = new();

    Ring RingAt(int node)
    {
        if (_rings.TryGetValue(node, out var ring)) return ring;
        var net = _c.Roads;
        var arms = new List<(float ang, int seg, int end, Vector2 k0, Vector2 k1, float cost, int key)>();
        foreach (var sid in net.Nodes[node].Segs)
        {
            var s = net.Segments[sid];
            int end = s.EndAt(node);
            float at = s.CrossingS(end);
            var c = s.Center.PointAt(at);
            var outward = s.Center.DirAt(at) * (end == 0 ? 1 : -1);
            bool dual = s.Type == RoadType.DualCarriageway;
            float off = dual ? s.HalfWidth + 1f : s.PavementOffset;
            var left = Geo.Left(outward) * off;
            float width = s.HalfWidth * 2;
            var kind = s.Cross[end];
            float cost = kind switch
            {
                Crossing.Zebra => width * 0.6f,
                Crossing.Signal => width + 3f,
                _ => width + 8f + 6f * Math.Max(0, s.RT.Priority) + (dual ? 40f : 0f),
            };
            arms.Add((MathF.Atan2(outward.Y, outward.X), sid, end, c + left, c - left, cost, kind != Crossing.None ? RoadSegment.CrossKey(sid, end) : -1));
        }
        arms.Sort((a, b) => a.ang.CompareTo(b.ang));
        int n = arms.Count;
        ring = new Ring { Seg = new int[n], End = new int[n], K = new Vector2[2 * n], Cost = new float[n], Key = new int[n] };
        for (int i = 0; i < n; i++)
        {
            ring.Seg[i] = arms[i].seg; ring.End[i] = arms[i].end; ring.Cost[i] = arms[i].cost; ring.Key[i] = arms[i].key;
            ring.K[2 * i] = arms[i].k0; ring.K[2 * i + 1] = arms[i].k1;
        }
        _rings[node] = ring;
        return ring;
    }

    /// <summary>The ring corner for a road's kerb at a junction. side: +1 left of A→B, -1 right.</summary>
    static int RingIndex(Ring r, int seg, int side)
    {
        int i = Array.IndexOf(r.Seg, seg);
        if (i < 0) return -1;
        bool leftOfOutward = (side > 0) == (r.End[i] == 0);
        return 2 * i + (leftOfOutward ? 0 : 1);
    }

    /// <summary>The cheaper way round a junction from one kerb corner to another. Optionally writes the points and the crossings used.</summary>
    static float RingWalk(Ring r, int from, int to, List<Vector2> pts = null, List<(int, int, int)> marks = null)
    {
        int m = r.K.Length;
        if (from < 0 || to < 0) return 0;
        if (from == to) { pts?.Add(r.K[from]); return 0; }
        float Cost(int dir)
        {
            float c = 0;
            for (int i = from; i != to; i = (i + dir + m) % m)
            {
                int j = (i + dir + m) % m;
                bool cross = dir > 0 ? (i & 1) == 0 : (i & 1) == 1;
                c += cross ? r.Cost[(dir > 0 ? i : j) / 2] : Vector2.Distance(r.K[i], r.K[j]);
            }
            return c;
        }
        float up = Cost(1), down = Cost(-1);
        int d = up <= down ? 1 : -1;
        if (pts != null)
        {
            pts.Add(r.K[from]);
            for (int i = from; i != to; i = (i + d + m) % m)
            {
                int j = (i + d + m) % m;
                bool cross = d > 0 ? (i & 1) == 0 : (i & 1) == 1;
                pts.Add(r.K[j]);
                int arm = (d > 0 ? i : j) / 2;
                if (cross && r.Key[arm] >= 0) marks?.Add((pts.Count - 2, pts.Count - 1, r.Key[arm]));
            }
        }
        return MathF.Min(up, down);
    }

    struct Stretch
    {
        public int Seg, Path;     // a road (Seg) or a footpath (Path)
        public float S0, S1;
        public int NodeIn, NodeOut; // road junctions this stretch starts and ends at (-1: it starts or ends part-way along)
        public bool Rev;
        public int Fixed;         // side the walker must be on (+1 left of A→B, -1 right, 0 either)
    }

    /// <summary>The outside of a roundabout: nobody walks round the island.</summary>
    int OuterSide(RoadSegment s)
    {
        var node = _c.Roads.Nodes[s.A];
        if (node.RoundaboutId < 0) return 0;
        float mid = s.Length * 0.5f;
        return Vector2.Dot(Geo.Left(s.Center.DirAt(mid)), s.Center.PointAt(mid) - _c.Roads.Roundabouts[node.RoundaboutId].Centre) > 0 ? 1 : -1;
    }

    /// <summary>
    /// Turns a chain of junctions into a walked line: along one pavement of each road, round the
    /// corners of each junction, crossing roads at the junctions. Sides are chosen so the walk
    /// crosses as little as it can and uses zebras and push-button crossings where they exist.
    /// </summary>
    WalkPath WalkChain(Spot from, Spot to, List<int> chain, Edge[] prevEdge)
    {
        var net = _c.Roads;
        var fs = net.Segments[from.Seg]; var ts = net.Segments[to.Seg];
        var st = new List<Stretch>();
        int first = chain[0], last = chain[^1];
        st.Add(new Stretch { Seg = fs.Id, Path = -1, S0 = from.S, S1 = first == fs.A ? 0 : fs.Length, NodeIn = -1, NodeOut = first, Fixed = SideOf(fs, from) });
        for (int i = 1; i < chain.Count; i++)
        {
            var e = prevEdge[chain[i]];
            if (e.Path >= 0) st.Add(new Stretch { Seg = -1, Path = e.Path, Rev = e.Rev, NodeIn = -1, NodeOut = -1 });
            else if (e.Seg >= 0)
            {
                var s = net.Segments[e.Seg];
                st.Add(new Stretch
                {
                    Seg = e.Seg, Path = -1, S0 = e.S0, S1 = e.S1,
                    NodeIn = chain[i - 1] < _roadNodes ? chain[i - 1] : -1, NodeOut = chain[i] < _roadNodes ? chain[i] : -1,
                    Fixed = s.Type == RoadType.RoundaboutRing ? OuterSide(s) : 0,
                });
            }
        }
        st.Add(new Stretch { Seg = ts.Id, Path = -1, S0 = last == ts.A ? 0 : ts.Length, S1 = to.S, NodeIn = last, NodeOut = -1, Fixed = SideOf(ts, to) });

        // choose a side for every stretch: least crossing overall
        int n = st.Count;
        var cost = new float[n, 2];
        var back = new int[n, 2];
        float Allowed(int i, int w) => st[i].Fixed == 0 || (st[i].Fixed > 0) == (w == 0) ? 0 : 1e6f;
        float TurnCost(int i, int wa, int wb)
        {
            var a = st[i]; var b = st[i + 1];
            if (a.Seg < 0 || b.Seg < 0 || a.NodeOut < 0 || a.NodeOut != b.NodeIn) return 0;
            var r = RingAt(a.NodeOut);
            return RingWalk(r, RingIndex(r, a.Seg, wa == 0 ? 1 : -1), RingIndex(r, b.Seg, wb == 0 ? 1 : -1));
        }
        cost[0, 0] = Allowed(0, 0); cost[0, 1] = Allowed(0, 1);
        for (int i = 1; i < n; i++)
            for (int w = 0; w < 2; w++)
            {
                float c0 = cost[i - 1, 0] + TurnCost(i - 1, 0, w), c1 = cost[i - 1, 1] + TurnCost(i - 1, 1, w);
                back[i, w] = c0 <= c1 ? 0 : 1;
                cost[i, w] = MathF.Min(c0, c1) + Allowed(i, w);
            }
        var side = new int[n];
        side[n - 1] = cost[n - 1, 0] <= cost[n - 1, 1] ? 0 : 1;
        for (int i = n - 1; i > 0; i--) side[i - 1] = back[i, side[i]];

        // the line on the ground
        var pts = new List<Vector2> { from.Pos };
        var marks = new List<(int, int, int)>();
        for (int i = 0; i < n; i++)
        {
            var a = st[i];
            if (a.Seg < 0)
            {
                var line = Paths[a.Path].Line;
                if (!a.Rev) pts.AddRange(line.P); else for (int k = line.P.Length - 1; k >= 0; k--) pts.Add(line.P[k]);
                continue;
            }
            var s = net.Segments[a.Seg];
            int sd = side[i] == 0 ? 1 : -1;
            // pavements run between the places people cross, not into the middle of the junction
            float s0 = a.NodeIn >= 0 ? s.CrossingS(s.EndAt(a.NodeIn)) : a.S0;
            float s1 = a.NodeOut >= 0 ? s.CrossingS(s.EndAt(a.NodeOut)) : a.S1;
            if (s.A == s.B) { s0 = a.S0; s1 = a.S1; }
            AddPavement(pts, s, s0, s1, sd, sd);
            if (i + 1 < n && st[i + 1].Seg >= 0 && a.NodeOut >= 0 && a.NodeOut == st[i + 1].NodeIn)
            {
                var r = RingAt(a.NodeOut);
                RingWalk(r, RingIndex(r, a.Seg, sd), RingIndex(r, st[i + 1].Seg, side[i + 1] == 0 ? 1 : -1), pts, marks);
            }
        }
        pts.Add(to.Pos);
        return new WalkPath(pts, marks);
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
        /// <summary>Waits at push-button crossings: how far along the path, and for how long.</summary>
        public (float At, float Wait)[] Pauses;
        public float Extra;   // total seconds spent waiting
    }

    /// <summary>Set by the city: walkers book the crossings on their way when they set off.</summary>
    public CrossingControl Crossings;

    public readonly List<Walker> All = new();
    readonly Stack<int> _free = new();
    public int Active;

    public int Add(WalkPath path, double start, float speed, int person, byte look)
    {
        int id;
        if (_free.Count > 0) id = _free.Pop(); else { id = All.Count; All.Add(new Walker { Id = id }); }
        var w = All[id];
        w.Alive = true; w.Path = path; w.Start = start; w.Speed = speed; w.Person = person; w.Look = look;
        w.Pauses = null; w.Extra = 0;
        if (path.Marks.Length > 0 && Crossings != null && look != 255 && speed > 0.01f)
        {
            List<(float, float)> pauses = null;
            foreach (var m in path.Marks)
            {
                float wait = Crossings.Request(m.Key, start + m.D0 / speed + w.Extra, (m.D1 - m.D0) / speed);
                if (wait <= 0) continue;
                (pauses ??= new()).Add((m.D0, wait));
                w.Extra += wait;
            }
            w.Pauses = pauses?.ToArray();
        }
        Active++;
        return id;
    }

    public void Remove(int id)
    {
        if (id < 0 || id >= All.Count || !All[id].Alive) return;
        All[id].Alive = false; All[id].Path = null;
        _free.Push(id); Active--;
    }

    /// <summary>Is this walker on a marked crossing right now? Returns its key, or -1.</summary>
    public int OnCrossing(Walker w, double now)
    {
        if (w.Path == null || w.Path.Marks.Length == 0) return -1;
        var p = Where(w, now, out _);
        foreach (var m in w.Path.Marks)
        {
            var a = w.Path.At(m.D0, out _); var b = w.Path.At(m.D1, out _);
            float len = Vector2.Distance(a, b);
            if (len < 0.1f) continue;
            float t = Vector2.Dot(p - a, b - a) / (len * len);
            if (t > 0.02f && t < 0.98f && Vector2.Distance(p, a + (b - a) * t) < 0.3f) return m.Key;
        }
        return -1;
    }

    public Vector2 Where(Walker w, double now, out Vector2 dir)
    {
        double el = now - w.Start;
        if (w.Pauses != null)
        {
            float waited = 0;
            foreach (var (at, wait) in w.Pauses)
            {
                double reach = at / w.Speed + waited;
                if (el <= reach) break;
                if (el < reach + wait) return w.Path.At(at, out dir); // standing at the kerb
                waited += wait;
            }
            el -= waited;
        }
        return w.Path.At((float)(el * w.Speed), out dir);
    }

    public void Clear() { All.Clear(); _free.Clear(); Active = 0; }
}
