using Millbrook.Roads;

namespace Millbrook.Nav;

/// <summary>
/// Car route planner over "segment-directions" (one node per direction of each road).
/// A* with landmarks (ALT): distances to and from a few landmarks give a strong lower bound.
/// Live congestion multiplies edge costs; it never makes them cheaper, so the bound stays valid.
/// </summary>
public sealed class Router
{
    struct Edge { public int To; public float Turn; }

    LaneGraph _lg;
    RoadNetwork _net;
    int _n;                       // number of segdir slots
    List<Edge>[] _out, _in;
    float[] _free;                // free-flow traversal time per segdir
    public float[] Congestion;    // >= 1, updated by traffic
    bool[] _valid;
    int[] _landmarks = Array.Empty<int>();
    float[][] _fromL, _toL;
    public int Version = -1;
    public long Searches, Expanded;

    readonly Dictionary<(int, int), (int[] route, double time)> _cache = new();

    public void Build(RoadNetwork net, LaneGraph lg)
    {
        _net = net; _lg = lg;
        _n = net.Segments.Count * 2;
        _out = new List<Edge>[_n]; _in = new List<Edge>[_n];
        _free = new float[_n];
        _valid = new bool[_n];
        var oldCong = Congestion;
        Congestion = new float[_n];
        for (int i = 0; i < _n; i++)
        {
            _out[i] = new(); _in[i] = new();
            Congestion[i] = oldCong != null && i < oldCong.Length ? oldCong[i] : 1f;
        }
        foreach (var (sd, lanes) in lg.BySegDir)
        {
            _valid[sd] = true;
            var s = net.Segments[LaneGraph.SegOf(sd)];
            _free[sd] = s.Length / s.RT.Speed;
        }
        foreach (var l in lg.Lanes)
        {
            if (!l.IsConnector) continue;
            int a = l.FromSegDir, b = l.ToSegDir;
            if (_out[a].Any(e => e.To == b)) continue;
            float turn = l.Turn switch { Turn.Left => 2f, Turn.Straight => 1f, Turn.Right => 5f, _ => 25f };
            var node = net.Nodes[l.Node];
            if (node.Control == JunctionControl.Lights) turn += 10f;
            else if (node.Control == JunctionControl.Priority && l.ApproachRank < 2) turn += 3f;
            _out[a].Add(new Edge { To = b, Turn = turn });
            _in[b].Add(new Edge { To = a, Turn = turn });
        }
        BuildLandmarks();
        _cache.Clear();
        Version = net.Version;
    }

    void BuildLandmarks()
    {
        var valid = Enumerable.Range(0, _n).Where(i => _valid[i]).ToList();
        int count = Math.Min(12, valid.Count / 8);
        var lms = new List<int>();
        if (count > 0)
        {
            // farthest-point selection by plan distance from the map centre
            var cen = _net.Segments.Where(s => s.Alive).Select(s => s.Center.PointAt(s.Length / 2)).Aggregate(System.Numerics.Vector2.Zero, (a, b) => a + b) / Math.Max(1, _net.Segments.Count(s => s.Alive));
            System.Numerics.Vector2 Pos(int sd) { var s = _net.Segments[LaneGraph.SegOf(sd)]; return s.Center.PointAt(s.Length / 2); }
            int first = valid.OrderByDescending(sd => System.Numerics.Vector2.Distance(Pos(sd), cen)).First();
            lms.Add(first);
            while (lms.Count < count)
            {
                int best = -1; float bd = -1;
                foreach (var sd in valid)
                {
                    float d = lms.Min(l => System.Numerics.Vector2.Distance(Pos(l), Pos(sd)));
                    if (d > bd) { bd = d; best = sd; }
                }
                lms.Add(best);
            }
        }
        _landmarks = lms.ToArray();
        _fromL = new float[_landmarks.Length][];
        _toL = new float[_landmarks.Length][];
        for (int i = 0; i < _landmarks.Length; i++)
        {
            _fromL[i] = Dijkstra(_landmarks[i], forward: true);
            _toL[i] = Dijkstra(_landmarks[i], forward: false);
        }
    }

    /// <summary>Free-flow cost-to-end-of-segdir from/to a source.</summary>
    float[] Dijkstra(int src, bool forward)
    {
        var dist = new float[_n];
        Array.Fill(dist, float.PositiveInfinity);
        var pq = new PriorityQueue<int, float>();
        dist[src] = forward ? _free[src] : 0;
        pq.Enqueue(src, dist[src]);
        while (pq.TryDequeue(out int u, out float du))
        {
            if (du > dist[u]) continue;
            var edges = forward ? _out[u] : _in[u];
            foreach (var e in edges)
            {
                float nd = forward ? du + e.Turn + _free[e.To] : du + e.Turn + _free[u];
                if (nd < dist[e.To]) { dist[e.To] = nd; pq.Enqueue(e.To, nd); }
            }
        }
        return dist;
    }

    float Heuristic(int v, List<(int sd, float c)> goals)
    {
        float best = float.PositiveInfinity;
        foreach (var (t, _) in goals)
        {
            float h = 0;
            for (int i = 0; i < _landmarks.Length; i++)
            {
                float a = _fromL[i][t] - _fromL[i][v];
                float b = _toL[i][v] - _toL[i][t];
                if (!float.IsInfinity(a) && a > h) h = a;
                if (!float.IsInfinity(b) && b > h) h = b;
            }
            h -= _free[t]; // the last segdir is only partly travelled
            best = MathF.Min(best, MathF.Max(0, h));
        }
        return float.IsInfinity(best) ? 0 : best;
    }

    /// <summary>
    /// Plans a route from a point on one road to a point on another.
    /// sOrigin/sDest are distances along each segment's centre from node A.
    /// Returns the list of segdirs to drive, and the estimated time.
    /// </summary>
    public int[] Route(int segO, float sOrigin, int segD, float sDest, out double time)
    {
        time = 0;
        if (Version != _net.Version) return null;
        var key = (segO, segD);
        if (_cache.TryGetValue(key, out var hit) && hit.route != null)
        {
            // cached route still valid if it starts and ends in a usable direction
            time = hit.time;
            return hit.route;
        }
        Searches++;
        var so = _net.Segments[segO]; var sdSeg = _net.Segments[segD];
        var starts = new List<(int sd, float c)>();
        foreach (int dir in new[] { 1, -1 })
        {
            int sd = LaneGraph.SegDir(segO, dir);
            if (!_valid[sd]) continue;
            float remaining = dir > 0 ? so.Length - sOrigin : sOrigin;
            starts.Add((sd, remaining / so.RT.Speed * Congestion[sd]));
        }
        var goals = new List<(int sd, float c)>();
        foreach (int dir in new[] { 1, -1 })
        {
            int sd = LaneGraph.SegDir(segD, dir);
            if (!_valid[sd]) continue;
            float part = dir > 0 ? sDest : sdSeg.Length - sDest;
            goals.Add((sd, part / sdSeg.RT.Speed * Congestion[sd]));
        }
        if (starts.Count == 0 || goals.Count == 0) return null;
        return Search(starts, goals, segO, segD, sOrigin, sDest, key, out time);
    }

    /// <summary>Route that must start by driving the whole of startSegDir (used for detours).</summary>
    public int[] RouteFromSegDir(int startSegDir, int segD, float sDest, out double time)
    {
        time = 0;
        if (Version != _net.Version || !_valid[startSegDir]) return null;
        var sdSeg = _net.Segments[segD];
        var starts = new List<(int sd, float c)> { (startSegDir, _free[startSegDir] * Congestion[startSegDir]) };
        var goals = new List<(int sd, float c)>();
        foreach (int dir in new[] { 1, -1 })
        {
            int sd = LaneGraph.SegDir(segD, dir);
            if (!_valid[sd]) continue;
            float part = dir > 0 ? sDest : sdSeg.Length - sDest;
            goals.Add((sd, part / sdSeg.RT.Speed * Congestion[sd]));
        }
        if (goals.Count == 0) return null;
        if (LaneGraph.SegOf(startSegDir) == segD)
        {
            int dir = LaneGraph.DirOf(startSegDir);
            return new[] { startSegDir };
        }
        return Search(starts, goals, -1, segD, 0, sDest, (-1, -1), out time);
    }

    /// <summary>
    /// Route for a vehicle already on startSegDir at centre distance sNow, to (segD, sDest).
    /// If the destination is further along the same road it stays on it; otherwise it leaves at the
    /// end of this road (so a stop just behind means going round the block). An optional segment
    /// mask limits the route to some roads (trams on tracked streets). Not cached.
    /// </summary>
    public int[] RouteOnward(int startSegDir, float sNow, int segD, float sDest, bool[] mask, out double time)
    {
        time = 0;
        if (Version != _net.Version || !_valid[startSegDir]) return null;
        int seg = LaneGraph.SegOf(startSegDir), dir = LaneGraph.DirOf(startSegDir);
        if (seg == segD && ((dir > 0 && sDest > sNow + 1) || (dir < 0 && sDest < sNow - 1))) return new[] { startSegDir };
        var sdSeg = _net.Segments[segD];
        var goals = new List<(int sd, float c)>();
        foreach (int d in new[] { 1, -1 })
        {
            int sd = LaneGraph.SegDir(segD, d);
            if (!_valid[sd] || (mask != null && !mask[segD])) continue;
            float part = d > 0 ? sDest : sdSeg.Length - sDest;
            goals.Add((sd, part / sdSeg.RT.Speed * Congestion[sd]));
        }
        if (goals.Count == 0) return null;
        // search from the roads we can turn into at the end of this one
        var g = new Dictionary<int, float>();
        var parent = new Dictionary<int, int>();
        var pq = new PriorityQueue<int, float>();
        var goalCost = goals.ToDictionary(x => x.sd, x => x.c);
        float bestGoal = float.PositiveInfinity; int bestGoalSd = -1, bestParent = -1;
        foreach (var e in _out[startSegDir])
        {
            if (mask != null && !mask[LaneGraph.SegOf(e.To)]) continue;
            if (goalCost.TryGetValue(e.To, out float part0) && e.Turn + part0 < bestGoal) { bestGoal = e.Turn + part0; bestGoalSd = e.To; bestParent = -1; }
            float c0 = e.Turn + _free[e.To] * Congestion[e.To];
            if (c0 < g.GetValueOrDefault(e.To, float.PositiveInfinity)) { g[e.To] = c0; parent[e.To] = -1; pq.Enqueue(e.To, c0 + Heuristic(e.To, goals)); }
        }
        while (pq.TryDequeue(out int u, out float f))
        {
            if (f >= bestGoal) break;
            float gu = g[u];
            Expanded++;
            foreach (var e in _out[u])
            {
                int v = e.To;
                if (mask != null && !mask[LaneGraph.SegOf(v)]) continue;
                if (goalCost.TryGetValue(v, out float part))
                {
                    float total = gu + e.Turn + part;
                    if (total < bestGoal) { bestGoal = total; bestGoalSd = v; bestParent = u; }
                }
                float nv = gu + e.Turn + _free[v] * Congestion[v];
                if (nv < g.GetValueOrDefault(v, float.PositiveInfinity)) { g[v] = nv; parent[v] = u; pq.Enqueue(v, nv + Heuristic(v, goals)); }
            }
        }
        if (bestGoalSd < 0) return null;
        var list = new List<int> { bestGoalSd };
        int cur = bestParent;
        while (cur >= 0) { list.Add(cur); cur = parent[cur]; }
        list.Add(startSegDir);
        list.Reverse();
        time = bestGoal;
        return list.ToArray();
    }

    int[] Search(List<(int sd, float c)> starts, List<(int sd, float c)> goals, int segO, int segD, float sOrigin, float sDest, (int, int) key, out double time)
    {
        time = 0;
        var so = segO >= 0 ? _net.Segments[segO] : null;
        // same road, already pointing the right way
        if (segO >= 0 && segO == segD)
        {
            foreach (var (sd, _) in starts)
            {
                int dir = LaneGraph.DirOf(sd);
                if ((dir > 0 && sDest >= sOrigin) || (dir < 0 && sDest <= sOrigin))
                {
                    time = MathF.Abs(sDest - sOrigin) / so.RT.Speed;
                    return new[] { sd };
                }
            }
        }

        var g = new Dictionary<int, float>();
        var parent = new Dictionary<int, int>();
        var pq = new PriorityQueue<int, float>();
        foreach (var (sd, c) in starts) { g[sd] = c; parent[sd] = -1; pq.Enqueue(sd, c + Heuristic(sd, goals)); }
        float bestGoal = float.PositiveInfinity; int bestGoalSd = -1;
        var goalCost = goals.ToDictionary(x => x.sd, x => x.c);

        while (pq.TryDequeue(out int u, out float f))
        {
            if (f >= bestGoal) break;
            float gu = g[u];
            Expanded++;
            foreach (var e in _out[u])
            {
                int v = e.To;
                if (goalCost.TryGetValue(v, out float part))
                {
                    float total = gu + e.Turn + part;
                    if (total < bestGoal) { bestGoal = total; bestGoalSd = v; _goalParent = u; }
                }
                float nv = gu + e.Turn + _free[v] * Congestion[v];
                if (nv < g.GetValueOrDefault(v, float.PositiveInfinity))
                {
                    g[v] = nv; parent[v] = u;
                    pq.Enqueue(v, nv + Heuristic(v, goals));
                }
            }
        }
        if (bestGoalSd < 0) { if (key.Item1 >= 0) _cache[key] = (null, 0); return null; }

        var list = new List<int> { bestGoalSd };
        int cur = _goalParent;
        while (cur >= 0) { list.Add(cur); cur = parent[cur]; }
        list.Reverse();
        time = bestGoal;
        var arr = list.ToArray();
        if (key.Item1 >= 0) _cache[key] = (arr, time);
        return arr;
    }

    int _goalParent = -1;

    public void ClearCache() => _cache.Clear();

    public float FreeTime(int sd) => _free[sd];
    public bool Valid(int sd) => sd >= 0 && sd < _n && _valid[sd];
}
