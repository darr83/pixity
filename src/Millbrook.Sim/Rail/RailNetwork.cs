using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;

namespace Millbrook.Rail;

public sealed class RailNode
{
    public int Id;
    public Vector2 Pos;
    public float Height;
    public bool Alive = true;
    public readonly List<int> Tracks = new();
    /// <summary>A dead end at the edge of the map: the main line to the rest of the country.</summary>
    public bool Portal;
}

/// <summary>A stretch of double track between two nodes. Trains keep to the left-hand line.</summary>
public sealed class RailTrack
{
    public int Id, A, B;
    public bool Alive = true;
    public CubicBezier Curve;
    public Polyline Center;
    public float[] Heights;
    public bool[] Bridge;
    public float MaxSpeed;      // m/s, from the tightest curve
    public float Length => Center.Length;
    /// <summary>Level crossings: where roads cross, and the road junction that stands for the crossing.</summary>
    public readonly List<(float s, int roadNode)> Crossings = new();
    public int Other(int node) => node == A ? B : A;

    public float HeightAtS(float s)
    {
        if (Heights == null) return 0;
        var cum = Center.Cum;
        if (s <= 0) return Heights[0];
        if (s >= Center.Length) return Heights[^1];
        int lo = 0, hi = cum.Length - 1;
        while (hi - lo > 1) { int m = (lo + hi) >> 1; if (cum[m] <= s) lo = m; else hi = m; }
        float f = (s - cum[lo]) / Math.Max(1e-6f, cum[lo + 1] - cum[lo]);
        return Heights[lo] + (Heights[lo + 1] - Heights[lo]) * f;
    }
}

public sealed class Station
{
    public int Id;
    public bool Alive = true;
    public int Track;
    public float S;
    public int Side = 1;        // which side of the track (left of A→B = +1) the station building and way in are on
    public string Name;
    public int Stop = -1;       // the public transport stop people use
    public Vector2 Pos;         // middle of the platforms
    public Vector2 Entrance;    // the station building
}

public sealed class RailDepot
{
    public int Id;
    public bool Alive = true;
    public int Track;
    public float S;
    public int Side = 1;
    public Vector2 Pos;
}

public readonly record struct RailSnap(Vector2 Pos, int Node, int Track, float S);

/// <summary>
/// The railway: double track drawn like roads but with gentle curves, junctions where tracks join
/// smoothly, stations, depots with sidings, level crossings where roads cross, and signal blocks.
/// </summary>
public sealed class RailNetwork
{
    readonly City _c;
    public readonly List<RailNode> Nodes = new();
    public readonly List<RailTrack> Tracks = new();
    public readonly List<Station> Stations = new();
    public readonly List<RailDepot> Depots = new();
    public int Version;
    /// <summary>Changes when track is laid or lifted (trains then start again from the depot).</summary>
    public int Topology;

    public const float MinRadius = 140f;        // gentle curves only
    public const float HalfWidth = 4.3f;        // two lines and their ballast
    public const float LineOffset = 1.75f;      // each running line from the middle
    public const float PlatformLength = 170f;   // an eight-car train
    public const float StationBuilding = 44f;   // length of the station building and forecourt along the platform
    public const float EndMargin = 95f;         // stations and depots keep this far from the ends of their track
    public const float BlockLength = 320f;
    public const float MaxGrade = 0.025f;
    public const float JoinAngle = 0.28f;       // ~16°: how far off the straight a joining track may be
    public const float ThroughAngle = 0.52f;    // ~30°: which pairs of tracks a train can run between at a junction
    public const float PortalMargin = 45f;
    public const int DepotTrains = 6;
    public const float SnapReach = 10f;

    public RailNetwork(City c) { _c = c; }

    // ---------------------------------------------------------------- directed track helpers

    public static int Dt(int track, int dir) => track * 2 + (dir > 0 ? 0 : 1);
    public static int TrackOf(int dt) => dt >> 1;
    public static int DirOf(int dt) => (dt & 1) == 0 ? 1 : -1;
    public int EndNode(int dt) { var t = Tracks[dt >> 1]; return (dt & 1) == 0 ? t.B : t.A; }
    public int StartNode(int dt) { var t = Tracks[dt >> 1]; return (dt & 1) == 0 ? t.A : t.B; }
    public float LengthOf(int dt) => Tracks[dt >> 1].Length;
    public float UOf(int dt, float s) => (dt & 1) == 0 ? s : Tracks[dt >> 1].Length - s;
    public float SOf(int dt, float u) => (dt & 1) == 0 ? u : Tracks[dt >> 1].Length - u;

    /// <summary>Where a train is, u metres along a directed track: on the left-hand line, facing its way.</summary>
    public Vector2 PointOn(int dt, float u, out Vector2 dir, out float height)
    {
        var t = Tracks[dt >> 1];
        float s = Math.Clamp(SOf(dt, u), 0, t.Length);
        dir = t.Center.DirAt(s) * DirOf(dt);
        height = t.HeightAtS(s);
        var p = t.Center.PointAt(s) + Geo.Left(dir) * LineOffset;
        // beyond the end of the track (trains leaving the map): carry on in a straight line
        float over = u > t.Length ? u - t.Length : u < 0 ? u : 0;
        return p + dir * over;
    }

    /// <summary>Direction leaving a node along one of its tracks.</summary>
    public Vector2 OutDir(int track, int node)
    {
        var t = Tracks[track];
        return node == t.A ? Geo.Norm(t.Curve.Deriv(0.001f)) : -Geo.Norm(t.Curve.Deriv(0.999f));
    }

    /// <summary>Can a train run from one track to another through this node? Only if they line up.</summary>
    public bool Allowed(int node, int from, int to) =>
        from != to && MathF.Abs(Geo.TurnAngle(-OutDir(from, node), OutDir(to, node))) <= ThroughAngle;

    // ---------------------------------------------------------------- snapping and planning

    public RailSnap Snap(Vector2 p, float reach = SnapReach)
    {
        int best = -1; float bd = reach;
        foreach (var n in Nodes)
        {
            if (!n.Alive) continue;
            float d = Vector2.Distance(n.Pos, p);
            if (d < bd) { bd = d; best = n.Id; }
        }
        if (best >= 0) return new RailSnap(Nodes[best].Pos, best, -1, 0);
        int tr = NearestTrack(p, reach, out float s);
        if (tr < 0) return new RailSnap(p, -1, -1, 0);
        var t = Tracks[tr];
        if (s < 25) return new RailSnap(Nodes[t.A].Pos, t.A, -1, 0);
        if (s > t.Length - 25) return new RailSnap(Nodes[t.B].Pos, t.B, -1, 0);
        return new RailSnap(t.Center.PointAt(s), -1, tr, s);
    }

    public int NearestTrack(Vector2 p, float maxDist, out float s)
    {
        int best = -1; float bd = maxDist; s = 0;
        foreach (var t in Tracks)
        {
            if (!t.Alive) continue;
            float d = t.Center.Closest(p, out float at);
            if (d < bd) { bd = d; best = t.Id; s = at; }
        }
        return best;
    }

    /// <summary>The way a new track should leave a snapped point so that it joins smoothly, or null if it is free.</summary>
    Vector2? LeaveDir(RailSnap sn, Vector2 towards)
    {
        if (sn.Node >= 0)
        {
            Vector2? best = null; float bd = -2;
            var n = Nodes[sn.Node];
            foreach (var id in n.Tracks)
            {
                var cont = -OutDir(id, n.Id);
                float d = Vector2.Dot(cont, Geo.Norm(towards - n.Pos));
                if (d > bd) { bd = d; best = cont; }
            }
            return best;
        }
        if (sn.Track >= 0)
        {
            var t = Tracks[sn.Track].Center.DirAt(sn.S);
            return Vector2.Dot(t, towards - sn.Pos) >= 0 ? t : -t;
        }
        return null;
    }

    /// <summary>
    /// Works out the curve for a new track from a to b. Where an end joins existing track the curve
    /// leaves along that track's line, so junctions are always smooth. ctrl bends a free-standing track.
    /// </summary>
    public CubicBezier PlanTrack(Vector2 a, Vector2? ctrl, Vector2 b)
    {
        var sa = Snap(a); var sb = Snap(b);
        var pa = sa.Pos; var pb = sb.Pos;
        float d = Vector2.Distance(pa, pb);
        var ta = LeaveDir(sa, ctrl ?? pb); var tb = LeaveDir(sb, ctrl ?? pa);
        if (ta.HasValue && tb.HasValue) return new CubicBezier(pa, pa + ta.Value * d * 0.38f, pb + tb.Value * d * 0.38f, pb);
        if (ta.HasValue) return ctrl.HasValue ? new CubicBezier(pa, pa + ta.Value * d * 0.35f, ctrl.Value + (pb - ctrl.Value) * 0.3f, pb)
                                              : CubicBezier.Quadratic(pa, pa + ta.Value * d * 0.5f, pb);
        if (tb.HasValue) return ctrl.HasValue ? new CubicBezier(pa, ctrl.Value + (pa - ctrl.Value) * 0.3f, pb + tb.Value * d * 0.35f, pb)
                                              : CubicBezier.Quadratic(pa, pb + tb.Value * d * 0.5f, pb);
        return ctrl.HasValue ? CubicBezier.Quadratic(pa, ctrl.Value, pb) : CubicBezier.Line(pa, pb);
    }

    static float Radius(Vector2 a, Vector2 b, Vector2 c)
    {
        float area2 = MathF.Abs(Geo.Cross(b - a, c - a));
        if (area2 < 1e-4f) return float.PositiveInfinity;
        return Vector2.Distance(a, b) * Vector2.Distance(b, c) * Vector2.Distance(c, a) / (2 * area2);
    }

    public static float MinRadiusOf(Polyline pl)
    {
        float min = float.PositiveInfinity;
        int step = Math.Max(1, (int)(12 / Math.Max(0.5f, pl.Length / Math.Max(1, pl.P.Length - 1))));
        for (int i = step; i + step < pl.P.Length; i++) min = MathF.Min(min, Radius(pl.P[i - step], pl.P[i], pl.P[i + step]));
        return min;
    }

    /// <summary>Why this track can't be built, or null if it can.</summary>
    public string CheckTrack(CubicBezier curve)
    {
        var terrain = _c.Terrain;
        var pl = Polyline.FromCurve(curve, 3f);
        if (pl.Length < 30) return "Too short";
        foreach (var p in pl.P) if (!terrain.InBounds(p, 1)) return "Off the edge of the map";
        if (MinRadiusOf(pl) < MinRadius) return $"Curve is too tight for trains (at least {MinRadius:F0} m radius)";
        var sa = Snap(curve.P0, 2f); var sb = Snap(curve.P3, 2f);
        if (sa.Node >= 0 && sa.Node == sb.Node) return "Start and end are the same place";
        foreach (var (sn, outDir) in new[] { (sa, Geo.Norm(curve.Deriv(0.001f))), (sb, -Geo.Norm(curve.Deriv(0.999f))) })
        {
            if (sn.Node >= 0)
            {
                var n = Nodes[sn.Node];
                if (n.Tracks.Count >= 3) return "That junction already has three tracks";
                if (n.Tracks.Count > 0 && !n.Tracks.Any(id => MathF.Abs(Geo.TurnAngle(-OutDir(id, n.Id), outDir)) <= JoinAngle))
                    return "Tracks must join in a smooth line (no sharp turns at junctions)";
            }
            else if (sn.Track >= 0)
            {
                var t = Tracks[sn.Track];
                var tan = t.Center.DirAt(sn.S);
                float ang = MathF.Abs(Geo.TurnAngle(tan, outDir));
                if (ang > JoinAngle && ang < MathF.PI - JoinAngle) return "Branch off at a shallow angle, along the line of the track";
                foreach (var st in Stations) if (st.Alive && st.Track == t.Id && MathF.Abs(st.S - sn.S) < EndMargin + 10) return "Too close to a station for a junction";
                foreach (var dp in Depots) if (dp.Alive && dp.Track == t.Id && MathF.Abs(dp.S - sn.S) < EndMargin + 10) return "Too close to a depot for a junction";
            }
        }
        // other tracks: no crossing on the flat
        foreach (var t in Tracks)
        {
            if (!t.Alive) continue;
            for (int i = 0; i < pl.P.Length - 1; i++)
            for (int j = 0; j < t.Center.P.Length - 1; j++)
            {
                if (!Geo.SegmentIntersect(pl.P[i], pl.P[i + 1], t.Center.P[j], t.Center.P[j + 1], out float u, out _)) continue;
                var at = Vector2.Lerp(pl.P[i], pl.P[i + 1], u);
                if (Vector2.Distance(at, curve.P0) < 30 || Vector2.Distance(at, curve.P3) < 30) continue;
                return "Tracks can't cross each other: join them at a junction instead";
            }
        }
        // buildings
        var zones = _c.Zones;
        for (float s = 0; s <= pl.Length; s += 6)
        {
            var c = pl.PointAt(s); var left = Geo.Left(pl.DirAt(s));
            foreach (float off in new[] { 0f, HalfWidth + 1, -HalfWidth - 1 })
            {
                var p = c + left * off;
                foreach (var id in zones.LotsNear(p, 112))   // lots are indexed by their centre, and the biggest are 150 m across
                    if (Geo.PointInPolygon(p, zones.Lots[id].Corners)) return "Buildings are in the way";
            }
        }
        // roads: level crossings only on plain road, square-ish, away from junctions
        var net = _c.Roads;
        var crossings = new List<Vector2>();
        foreach (var segId in net.QuerySegments(pl).Distinct().ToList())
        {
            var rs = net.Segments[segId];
            if (!rs.Alive) continue;
            for (int i = 0; i < pl.P.Length - 1; i++)
            for (int j = 0; j < rs.Center.P.Length - 1; j++)
            {
                if (!Geo.SegmentIntersect(pl.P[i], pl.P[i + 1], rs.Center.P[j], rs.Center.P[j + 1], out float u, out float w)) continue;
                var at = Vector2.Lerp(pl.P[i], pl.P[i + 1], u);
                if (RoadType.IsRing(rs.Type)) return "Can't cross a roundabout";
                if ((rs.Bridge != null && (rs.Bridge[j] || rs.Bridge[j + 1])) || _c.Terrain.HeightAt(at) < _c.Terrain.WaterLevel + 0.4f) return "Can't cross a road on its bridge";
                for (int k = 0; rs.Bridge != null && k < rs.Center.P.Length; k++)
                    if (rs.Bridge[k] && Vector2.Distance(rs.Center.P[k], at) < 30) return "Too close to a road bridge for a level crossing";
                float ang = MathF.Abs(Geo.TurnAngle(pl.P[i + 1] - pl.P[i], rs.Center.P[j + 1] - rs.Center.P[j]));
                if (ang < 0.6f || ang > MathF.PI - 0.6f) return "Crosses a road at too shallow an angle for a level crossing";
                foreach (int nid in new[] { rs.A, rs.B })
                {
                    var rn = net.Nodes[nid];
                    if (Vector2.Distance(rn.Pos, at) < 18 && !(rn.RailCrossing && Vector2.Distance(rn.Pos, at) < 4)) return "Too close to a road junction: cross roads away from junctions";
                }
                crossings.Add(at);
            }
        }
        for (float s = 0; s <= pl.Length; s += 6)
        {
            var c = pl.PointAt(s);
            if (!net.NearRoad(c, HalfWidth - 1)) continue;
            if (!crossings.Any(x => Vector2.Distance(x, c) < 30)) return "Too close to a road";
        }
        return null;
    }

    // ---------------------------------------------------------------- building

    RailNode NewNode(Vector2 p, float? height = null)
    {
        var n = new RailNode { Id = Nodes.Count, Pos = p, Height = height ?? MathF.Max(_c.Terrain.HeightAt(p), _c.Terrain.WaterLevel + 3f * (_c.Terrain.IsWater(p) ? 1 : 0)) };
        Nodes.Add(n);
        return n;
    }

    RailTrack NewTrack(int a, int b, CubicBezier curve, float[] heights = null)
    {
        var t = new RailTrack { Id = Tracks.Count, A = a, B = b, Curve = curve, Center = Polyline.FromCurve(curve, 3f) };
        Tracks.Add(t);
        Nodes[a].Tracks.Add(t.Id); Nodes[b].Tracks.Add(t.Id);
        float r = MinRadiusOf(t.Center);
        t.MaxSpeed = Math.Clamp(MathF.Sqrt(0.75f * r), 13f, 36f);
        ComputeProfile(t, heights);
        return t;
    }

    void ComputeProfile(RailTrack t, float[] given)
    {
        var terrain = _c.Terrain;
        var P = t.Center.P;
        int n = P.Length;
        var bridge = new bool[n];
        var raw = new float[n];
        for (int i = 0; i < n; i++) { raw[i] = terrain.HeightAt(P[i]); bridge[i] = raw[i] < terrain.WaterLevel + 0.4f; }
        t.Bridge = bridge;
        if (given != null && given.Length == n) t.Heights = given;
        else
        {
            var sm = new float[n];
            for (int i = 0; i < n; i++)
            {
                float acc = 0; int cnt = 0;
                for (int k = -10; k <= 10; k++) { acc += raw[Math.Clamp(i + k, 0, n - 1)]; cnt++; }
                sm[i] = acc / cnt;
            }
            float hA = Nodes[t.A].Height, hB = Nodes[t.B].Height, L = t.Length;
            var h = new float[n];
            for (int i = 0; i < n; i++)
            {
                float f = L > 0 ? t.Center.Cum[i] / L : 0;
                float w = MathF.Sin(MathF.PI * f);
                h[i] = hA + (hB - hA) * f + (sm[i] - (sm[0] + (sm[n - 1] - sm[0]) * f)) * w;
                if (bridge[i]) h[i] = MathF.Max(h[i], terrain.WaterLevel + 3f);
            }
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 1; i < n; i++) { float ds = t.Center.Cum[i] - t.Center.Cum[i - 1]; h[i] = MathF.Max(h[i], h[i - 1] - MaxGrade * ds); }
                for (int i = n - 2; i >= 0; i--) { float ds = t.Center.Cum[i + 1] - t.Center.Cum[i]; h[i] = MathF.Max(h[i], h[i + 1] - MaxGrade * ds); }
            }
            t.Heights = h;
            // the ends may have been lifted by the grade limit: the junctions follow
            Nodes[t.A].Height = MathF.Max(Nodes[t.A].Height, h[0]); Nodes[t.B].Height = MathF.Max(Nodes[t.B].Height, h[n - 1]);
        }
        terrain.FlattenAlong(t.Center, t.HeightAtS, HalfWidth + 0.5f, 7f);
    }

    /// <summary>Lays a track along a planned curve (see PlanTrack and CheckTrack). Joins and splits existing track at its ends.</summary>
    public RailTrack AddTrack(CubicBezier curve)
    {
        int a = EndNodeFor(curve.P0);
        int b = EndNodeFor(curve.P3);
        if (a == b) return null;
        var t = NewTrack(a, b, curve);
        Changed();
        return t;
    }

    int EndNodeFor(Vector2 p)
    {
        var sn = Snap(p, 2f);
        if (sn.Node >= 0) return sn.Node;
        if (sn.Track >= 0) return Split(sn.Track, sn.S);
        return NewNode(p).Id;
    }

    /// <summary>Cuts a track in two at s and puts a junction there.</summary>
    public int Split(int trackId, float s)
    {
        var t = Tracks[trackId];
        float tt = t.Center.TAt(s);
        t.Curve.Split(tt, out var c1, out var c2);
        var node = NewNode(c1.P3, t.HeightAtS(s));
        Kill(t, false);
        var t1 = NewTrack(t.A, node.Id, c1);
        var t2 = NewTrack(node.Id, t.B, c2);
        foreach (var st in Stations) if (st.Alive && st.Track == trackId) Move(ref st.Track, ref st.S);
        foreach (var d in Depots) if (d.Alive && d.Track == trackId) Move(ref d.Track, ref d.S);
        return node.Id;

        void Move(ref int track, ref float at)
        {
            float q = t.Center.TAt(at);
            if (q <= tt) { track = t1.Id; at = t1.Center.SAtT(q / tt); }
            else { track = t2.Id; at = t2.Center.SAtT((q - tt) / (1 - tt)); }
        }
    }

    void Kill(RailTrack t, bool withFeatures)
    {
        t.Alive = false;
        Nodes[t.A].Tracks.Remove(t.Id); Nodes[t.B].Tracks.Remove(t.Id);
        if (withFeatures)
        {
            foreach (var st in Stations) if (st.Alive && st.Track == t.Id) st.Alive = false;
            foreach (var d in Depots) if (d.Alive && d.Track == t.Id) d.Alive = false;
        }
    }

    public void RemoveTrack(int id)
    {
        if (id < 0 || id >= Tracks.Count || !Tracks[id].Alive) return;
        Kill(Tracks[id], true);
        Changed();
    }

    void Changed()
    {
        float size = _c.Terrain.Size;
        foreach (var n in Nodes)
        {
            if (n.Alive && n.Tracks.Count == 0) n.Alive = false;
            float edge = MathF.Min(MathF.Min(n.Pos.X, n.Pos.Y), MathF.Min(size - n.Pos.X, size - n.Pos.Y));
            n.Portal = n.Alive && n.Tracks.Count == 1 && edge < PortalMargin;
        }
        _blocksFor = -1;
        Version++; Topology++;
    }

    bool SpotClear(RailTrack t, float s, int side, float depth, float building, out string error)
    {
        error = null;
        if (t.Length < EndMargin * 2 + 10) { error = "That stretch of track is too short (it needs about 200 m)"; return false; }
        foreach (var st in Stations) if (st.Alive && st.Track == t.Id && MathF.Abs(st.S - s) < 220) { error = "Too close to a station"; return false; }
        foreach (var d in Depots) if (d.Alive && d.Track == t.Id && MathF.Abs(d.S - s) < 220) { error = "Too close to a depot"; return false; }
        var zones = _c.Zones;
        for (float q = s - PlatformLength / 2; q <= s + PlatformLength / 2; q += 8)
        {
            var c = t.Center.PointAt(q); var left = Geo.Left(t.Center.DirAt(q));
            if (_c.Terrain.IsWater(c)) { error = "Not on a bridge"; return false; }
            // platforms the whole length on both sides; the building (or the sidings) only in the middle on its own side
            float reach = MathF.Abs(q - s) <= building / 2 ? depth : HalfWidth + 5;
            for (float off = -HalfWidth - 5; off <= reach; off += 5)
            {
                var p = c + left * off * side;
                if (off > HalfWidth + 6 && _c.Roads.NearRoad(p, 0.5f)) { error = "A road is in the way"; return false; }
                foreach (var id in zones.LotsNear(p, 112))   // lots are indexed by their centre, and the biggest are 150 m across
                    if (Geo.PointInPolygon(p, zones.Lots[id].Corners)) { error = "Buildings are in the way"; return false; }
            }
        }
        foreach (var (cs, _) in t.Crossings) if (MathF.Abs(cs - s) < PlatformLength / 2 + 12) { error = "Too close to a level crossing"; return false; }
        return true;
    }

    /// <summary>Platforms on both lines, with the station building on the side that was clicked.</summary>
    public Station AddStation(Vector2 p, out string error)
    {
        int tr = NearestTrack(p, 40, out float s);
        if (tr < 0) { error = "Put stations on railway track"; return null; }
        var t = Tracks[tr];
        s = Math.Clamp(s, EndMargin, Math.Max(EndMargin, t.Length - EndMargin));
        int side = Geo.Cross(t.Center.DirAt(s), p - t.Center.PointAt(s)) < 0 ? 1 : -1;
        if (!SpotClear(t, s, side, HalfWidth + 18, StationBuilding + 8, out error)) return null;
        var st = new Station { Id = Stations.Count, Track = tr, S = s, Side = side };
        Place(st);
        Stations.Add(st);
        _c.Terrain.FlattenAlong(t.Center.Slice(s - PlatformLength / 2, s + PlatformLength / 2), q => t.HeightAtS(s - PlatformLength / 2 + q), HalfWidth + 6, 6f);
        _c.Terrain.FlattenAlong(t.Center.Slice(s - StationBuilding / 2, s + StationBuilding / 2), q => t.HeightAtS(s - StationBuilding / 2 + q), HalfWidth + 18, 5f);
        Version++;
        return st;
    }

    void Place(Station st)
    {
        var t = Tracks[st.Track];
        st.Pos = t.Center.PointAt(st.S);
        st.Entrance = st.Pos + Geo.Left(t.Center.DirAt(st.S)) * (HalfWidth + 11) * st.Side;
    }

    /// <summary>Sidings and a shed beside the main line, where trains are kept and cleaned.</summary>
    public RailDepot AddDepot(Vector2 p, out string error)
    {
        int tr = NearestTrack(p, 50, out float s);
        if (tr < 0) { error = "Put the depot beside railway track"; return null; }
        var t = Tracks[tr];
        s = Math.Clamp(s, EndMargin, Math.Max(EndMargin, t.Length - EndMargin));
        int side = Geo.Cross(t.Center.DirAt(s), p - t.Center.PointAt(s)) < 0 ? 1 : -1;
        if (!SpotClear(t, s, side, HalfWidth + 30, PlatformLength, out error)) return null;
        var d = new RailDepot { Id = Depots.Count, Track = tr, S = s, Side = side, Pos = t.Center.PointAt(s) };
        Depots.Add(d);
        _c.Terrain.FlattenAlong(t.Center.Slice(s - PlatformLength / 2, s + PlatformLength / 2), q => t.HeightAtS(s - PlatformLength / 2 + q), HalfWidth + 30, 6f);
        Version++;
        return d;
    }

    public void RemoveStation(int id) { if (id >= 0 && id < Stations.Count && Stations[id].Alive) { Stations[id].Alive = false; Version++; } }
    public void RemoveDepot(int id) { if (id >= 0 && id < Depots.Count && Depots[id].Alive) { Depots[id].Alive = false; Version++; } }

    /// <summary>Is this point on railway land: the track bed, a station or a depot?</summary>
    public bool Occupied(Vector2 p, float extra)
    {
        foreach (var t in Tracks)
        {
            if (!t.Alive) continue;
            var a = Nodes[t.A].Pos; var b = Nodes[t.B].Pos;
            float reach = t.Length * 0.6f + 60;
            if (Vector2.DistanceSquared(p, (a + b) * 0.5f) > reach * reach) continue;
            float d = t.Center.Closest(p, out float s);
            if (d < HalfWidth + extra) return true;
            if (d > HalfWidth + 34 + extra) continue;
            int side = Geo.Cross(t.Center.DirAt(s), p - t.Center.PointAt(s)) < 0 ? 1 : -1;
            foreach (var st in Stations)
                if (st.Alive && st.Track == t.Id && MathF.Abs(st.S - s) < PlatformLength / 2 + 4 && d < (side == st.Side && MathF.Abs(st.S - s) < StationBuilding / 2 + 4 ? HalfWidth + 18 : HalfWidth + 6) + extra) return true;
            foreach (var dp in Depots)
                if (dp.Alive && dp.Track == t.Id && MathF.Abs(dp.S - s) < PlatformLength / 2 + 4 && d < (side == dp.Side ? HalfWidth + 32 : HalfWidth + 2) + extra) return true;
        }
        return false;
    }

    public float TotalLength() => Tracks.Where(t => t.Alive).Sum(t => t.Length);
    public float BridgeLength(Polyline pl) { float m = 0; for (float s = 0; s < pl.Length; s += 4) if (_c.Terrain.HeightAt(pl.PointAt(s)) < _c.Terrain.WaterLevel + 0.4f) m += 4; return m; }

    // ---------------------------------------------------------------- loading

    internal void LoadNode(Vector2 p, float height, bool alive) => Nodes.Add(new RailNode { Id = Nodes.Count, Pos = p, Height = height, Alive = alive });

    internal void LoadTrack(bool alive, int a, int b, CubicBezier curve, float[] heights)
    {
        if (alive) { NewTrack(a, b, curve, heights); return; }
        Tracks.Add(new RailTrack { Id = Tracks.Count, A = a, B = b, Curve = curve, Center = Polyline.FromCurve(curve, 3f), Alive = false });
    }

    internal void LoadStation(Station st) { if (st.Alive) Place(st); Stations.Add(st); }
    internal void LoadDepot(RailDepot d) { if (d.Alive) d.Pos = Tracks[d.Track].Center.PointAt(d.S); Depots.Add(d); }
    internal void LoadDone() => Changed();

    // ---------------------------------------------------------------- level crossings

    /// <summary>
    /// Finds where roads cross the railway. Each crossing needs a junction on the road (so traffic can
    /// be held there): roads are cut where needed. Returns true if any road was changed.
    /// </summary>
    public bool SyncCrossings()
    {
        var net = _c.Roads;
        bool changed = false;
        var mark = new HashSet<int>();
        foreach (var t in Tracks) t.Crossings.Clear();
        for (int guard = 0; guard < 4; guard++)
        {
            var cuts = new List<(int seg, float s)>();
            foreach (var t in Tracks)
            {
                if (!t.Alive) continue;
                t.Crossings.Clear();
                foreach (var segId in net.QuerySegments(t.Center).Distinct().ToList())
                {
                    var rs = net.Segments[segId];
                    if (!rs.Alive || RoadType.IsRing(rs.Type)) continue;
                    for (int i = 0; i < t.Center.P.Length - 1; i++)
                    for (int j = 0; j < rs.Center.P.Length - 1; j++)
                    {
                        if (!Geo.SegmentIntersect(t.Center.P[i], t.Center.P[i + 1], rs.Center.P[j], rs.Center.P[j + 1], out float u, out float w)) continue;
                        float st = t.Center.Cum[i] + (t.Center.Cum[i + 1] - t.Center.Cum[i]) * u;
                        float sr = rs.Center.Cum[j] + (rs.Center.Cum[j + 1] - rs.Center.Cum[j]) * w;
                        int node = sr < 5 ? rs.A : sr > rs.Length - 5 ? rs.B : -1;
                        if (node < 0) { cuts.Add((segId, sr)); continue; }
                        if (!t.Crossings.Any(c => c.roadNode == node)) t.Crossings.Add((st, node));
                        mark.Add(node);
                    }
                }
            }
            if (cuts.Count == 0) break;
            // one cut per road per pass (cutting renumbers the road)
            foreach (var g in cuts.GroupBy(c => c.seg))
            {
                var rs = net.Segments[g.Key];
                net.SplitSegment(g.Key, rs.Center.TAt(g.First().s));
                changed = true;
            }
            net.Finish();
        }
        foreach (var n in net.Nodes)
        {
            bool want = n.Alive && mark.Contains(n.Id);
            if (n.RailCrossing != want) { n.RailCrossing = want; changed = true; }
        }
        foreach (var t in Tracks) t.Crossings.Sort((x, y) => x.s.CompareTo(y.s));
        changed |= LevelCrossings();
        if (changed) net.Finish();
        return changed;
    }

    /// <summary>
    /// Brings each road to the height of the track it crosses. Shaping the ground for the road can bury the
    /// track either side of it, so the ground is shaped for the track again last.
    /// </summary>
    bool LevelCrossings()
    {
        bool moved = false;
        foreach (var t in Tracks)
            foreach (var (s, node) in t.Crossings)
            {
                float h = t.HeightAtS(s);
                if (MathF.Abs(_c.Roads.Nodes[node].Height - h) < 0.05f) continue;
                _c.Roads.SetNodeHeight(node, h);
                moved = true;
            }
        if (!moved) return false;
        foreach (var t in Tracks)
            foreach (var (s, _) in t.Crossings)
            {
                float from = MathF.Max(0, s - 40), to = MathF.Min(t.Length, s + 40);
                _c.Terrain.FlattenAlong(t.Center.Slice(from, to), q => t.HeightAtS(from + q), HalfWidth + 0.5f, 7f);
            }
        return true;
    }

    // ---------------------------------------------------------------- signal blocks

    int _blocksFor = -1;
    int[] _blockBase = Array.Empty<int>(), _blockCount = Array.Empty<int>();
    int _nodeBase;
    int _blockTotal;
    public int BlockTotal { get { EnsureBlocks(); return _blockTotal; } }

    void EnsureBlocks()
    {
        if (_blocksFor == Version) return;
        _blocksFor = Version;
        _blockBase = new int[Tracks.Count * 2]; _blockCount = new int[Tracks.Count * 2];
        int next = 0;
        foreach (var t in Tracks)
        {
            int n = t.Alive ? Math.Max(1, (int)MathF.Round(t.Length / BlockLength)) : 0;
            for (int d = 0; d < 2; d++) { _blockBase[t.Id * 2 + d] = next; _blockCount[t.Id * 2 + d] = n; next += n; }
        }
        _nodeBase = next;
        _blockTotal = next + Nodes.Count;
    }

    public int BlocksOn(int dt) { EnsureBlocks(); return _blockCount[dt]; }
    public float BlockSpan(int dt) { EnsureBlocks(); return LengthOf(dt) / Math.Max(1, _blockCount[dt]); }
    /// <summary>The block a point u metres along a directed track is in, and where that block ends.</summary>
    public int BlockAt(int dt, float u, out float endU)
    {
        EnsureBlocks();
        int n = _blockCount[dt];
        float span = LengthOf(dt) / Math.Max(1, n);
        int k = Math.Clamp((int)(u / span), 0, n - 1);
        endU = k == n - 1 ? LengthOf(dt) : (k + 1) * span;
        return _blockBase[dt] + k;
    }
    public int NodeBlock(int node) { EnsureBlocks(); return _nodeBase + node; }

    // ---------------------------------------------------------------- routes

    /// <summary>
    /// The shortest way along the lines from a point on a directed track to a point on another track
    /// (toTrack, toS) or to a node (toNode, when toTrack is -1). Trains can't turn round on the way.
    /// Returns the directed tracks in order, or null.
    /// </summary>
    public int[] FindPath(int startDt, float startU, int toTrack, float toS, int toNode, out float length)
    {
        length = 0;
        int n = Tracks.Count * 2;
        var cost = new float[n]; Array.Fill(cost, float.PositiveInfinity);
        var prev = new int[n]; Array.Fill(prev, -1);
        var pq = new PriorityQueue<int, float>();
        float best = float.PositiveInfinity; int bestDt = -1;
        if (toTrack >= 0 && TrackOf(startDt) == toTrack)
        {
            float ut = UOf(startDt, toS);
            if (ut >= startU - 0.5f) { length = Math.Max(0, ut - startU); return new[] { startDt }; }
        }
        cost[startDt] = LengthOf(startDt) - startU;
        pq.Enqueue(startDt, cost[startDt]);
        while (pq.TryDequeue(out int dt, out float c))
        {
            if (c > cost[dt]) continue;
            if (c >= best) break;
            int node = EndNode(dt);
            if (toTrack < 0 && node == toNode) { best = c; bestDt = dt; break; }
            foreach (var tid in Nodes[node].Tracks)
            {
                if (!Allowed(node, TrackOf(dt), tid)) continue;
                var t = Tracks[tid];
                int nd = Dt(tid, t.A == node ? 1 : -1);
                if (nd == startDt) continue;
                if (tid == toTrack)
                {
                    float total = c + UOf(nd, toS);
                    if (total < best) { best = total; bestDt = nd; prev[nd] = dt; }
                    continue;
                }
                float nc = c + t.Length;
                if (nc < cost[nd]) { cost[nd] = nc; prev[nd] = dt; pq.Enqueue(nd, nc); }
            }
        }
        if (bestDt < 0) return null;
        var list = new List<int>();
        for (int d = bestDt; d >= 0; d = prev[d]) { list.Add(d); if (d == startDt) break; if (list.Count > n) return null; }
        list.Reverse();
        if (list[0] != startDt) return null;
        length = best;
        return list.ToArray();
    }
}
