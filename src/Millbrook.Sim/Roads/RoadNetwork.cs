using System.Numerics;
using Millbrook.Core;
using Millbrook.World;

namespace Millbrook.Roads;

public enum JunctionControl : byte { None, Priority, Lights, Roundabout }

/// <summary>The sign facing traffic that arrives at a junction along one road.</summary>
public enum ApproachSign : byte
{
    Auto,      // bigger roads have priority over smaller ones, as before
    Priority,  // this road has priority: the others give way to it
    GiveWay,   // give way to every other road
    Stop,      // come to a stop, then give way
}

/// <summary>A pedestrian crossing over the end of a road (at a junction, or part-way along where the road has been cut).</summary>
public enum Crossing : byte
{
    None,
    Zebra,     // stripes and beacons: drivers stop for anyone crossing
    Signal,    // push-button lights: walkers wait for the green man, drivers for their green
}

/// <summary>Which ways a lane may go at the junction ahead (lane control).</summary>
public static class TurnBits
{
    public const byte Left = 1, Straight = 2, Right = 4, All = 7;
    public static byte Of(Turn t) => t switch { Turn.Left => Left, Turn.Straight => Straight, _ => Right };
}

public sealed class RoadNode
{
    public int Id;
    public Vector2 Pos;
    public float Height;
    public readonly List<int> Segs = new();
    public bool Alive = true;
    public JunctionControl Control;
    public bool ControlLocked;   // set by the player; not recalculated
    public byte GreenSeconds;    // length of each green at traffic lights (0 = the usual 20 s)
    public int RoundaboutId = -1;
    /// <summary>A railway crosses the road here on the level: traffic is held while the barriers are down.</summary>
    public bool RailCrossing;
    /// <summary>Traffic lights run this junction: lights at an ordinary junction, or a roundabout the player has signalled
    /// (on a roundabout's nodes ControlLocked means "signalled", so older saves need no new data).</summary>
    public bool Signalled => Control == JunctionControl.Lights || (RoundaboutId >= 0 && ControlLocked);
}

public sealed class RoadSegment
{
    public int Id;
    public int A, B;
    public CubicBezier Curve;
    public int Type;
    public bool Alive = true;
    public Polyline Center;
    public float[] Heights;     // per Center point
    public bool[] Bridge;       // per Center point
    public float TrimA, TrimB;  // metres cut back at each end for the junction box
    public bool Tram;           // tram rails laid in this road
    public Kerbside Kerb;       // parking bays or yellow lines
    public BikeLane Bike;       // cycle lanes
    public bool Flip;           // one-way roads: traffic runs B to A
    public float PavementCut;   // metres taken off each pavement to fit a wider road between existing buildings
    // junction control, per end of the road: [0] at node A, [1] at node B
    public readonly ApproachSign[] Sign = new ApproachSign[2];
    public readonly Crossing[] Cross = new Crossing[2];
    /// <summary>Lane control for traffic arriving at that end: allowed turns (TurnBits) per lane, lane 0 nearest the centre. Null = automatic.</summary>
    public readonly byte[][] LaneTurns = new byte[2][];

    /// <summary>0 if the node is this road's A end, 1 if it is the B end.</summary>
    public int EndAt(int node) => node == B ? 1 : 0;
    public int NodeAt(int end) => end == 0 ? A : B;
    /// <summary>Lanes carrying traffic towards that end.</summary>
    public int LanesInto(int end) => RT.OneWay ? ((OneWayDir > 0) == (end == 1) ? RT.LanesFwd : 0) : end == 1 ? RT.LanesFwd : RT.LanesBack;
    /// <summary>How far from the node the middle of a crossing at that end lies, along the road.</summary>
    public float CrossingS(int end) { float d = MathF.Max(0.2f, (end == 0 ? TrimA : TrimB) - RoadNetwork.CrossDepth * 0.5f); return end == 0 ? d : Length - d; }
    public static int CrossKey(int seg, int end) => seg * 2 + end;

    public RoadType RT => RoadType.Get(Type);
    public RoadSpec Spec => new(Type, Kerb, Bike);
    /// <summary>Kerb-to-kerb half width, including parking bays and painted bike lanes.</summary>
    public float HalfWidth => Spec.HalfWidth;
    /// <summary>Half width to the back of the pavement (includes a cycle track).</summary>
    public float HalfWidthWithPavement => Spec.HalfWidthWithPavement - PavementCut;
    public float PavementWidth => RT.Pavement - PavementCut;
    public bool HasBays => Kerb is Kerbside.Bays or Kerbside.PayAndDisplay;
    /// <summary>Distance from the centre line to the middle of the bike lane or track (0 if none).</summary>
    public float BikeOffset => Bike switch
    {
        BikeLane.Painted => RT.HalfWidth + RoadType.PaintedBikeWidth * 0.5f,
        BikeLane.Track => HalfWidth + 0.25f + RoadType.TrackWidth * 0.5f,
        _ => 0,
    };
    /// <summary>Distance from the centre line to where people walk on the pavement.</summary>
    public float PavementOffset => HalfWidth + (Bike == BikeLane.Track ? 0.25f + RoadType.TrackWidth : 0) + PavementWidth * 0.55f;
    /// <summary>Distance from the centre line to the middle of the parking bays (0 if none).</summary>
    public float BayOffset => HasBays ? HalfWidth - RoadType.BayWidth * 0.5f : 0;
    /// <summary>Parking bays along both kerbs, kept clear of the junctions.</summary>
    public int BayCount => HasBays ? 2 * Math.Max(0, (int)((Length - TrimA - TrimB - 12f) / RoadType.BayLength)) : 0;
    /// <summary>The one-way direction of travel (+1 A to B, -1 B to A).</summary>
    public int OneWayDir => Flip ? -1 : 1;
    public float Length => Center.Length;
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

public sealed class Roundabout
{
    public int Id;
    public Vector2 Centre;
    public float Radius;
    public bool Alive = true;
    public readonly List<int> Nodes = new();
}

/// <summary>
/// Free-form road network: nodes joined by cubic Bézier segments. Crossing roads
/// are split into junctions automatically. Lanes are derived separately (LaneGraph).
/// </summary>
public sealed partial class RoadNetwork
{
    public readonly List<RoadNode> Nodes = new();
    public readonly List<RoadSegment> Segments = new();
    public readonly List<Roundabout> Roundabouts = new();
    public int Version;
    public Terrain Terrain;

    /// <summary>Raised when a segment is split: (old, firstPart, secondPart, tSplit).</summary>
    public event Action<int, int, int, float> SegmentSplit;
    public event Action<int> SegmentRemoved;
    /// <summary>Raised when two pieces of road are joined back into one: (first, second, merged).</summary>
    public event Action<int, int, int> SegmentsMerged;

    /// <summary>Road length taken up by a pedestrian crossing (between the stop line and the junction).</summary>
    public const float CrossDepth = 3.4f;
    const float SnapNode = 6f;
    const float SpatialCell = 64f;
    readonly Dictionary<long, List<int>> _grid = new();
    bool _gridDirty = true;

    public RoadNetwork(Terrain terrain) { Terrain = terrain; }

    public IEnumerable<RoadSegment> AliveSegments => Segments.Where(s => s.Alive);
    public IEnumerable<RoadNode> AliveNodes => Nodes.Where(n => n.Alive);

    // ---------------------------------------------------------------- creation

    public RoadNode NewNode(Vector2 p, float? height = null)
    {
        var n = new RoadNode { Id = Nodes.Count, Pos = p };
        n.Height = height ?? NaturalHeight(p);
        Nodes.Add(n);
        return n;
    }

    float NaturalHeight(Vector2 p)
    {
        float h = Terrain.HeightAt(p);
        return h < Terrain.WaterLevel + 0.4f ? Terrain.WaterLevel + 3f : h;
    }

    RoadSegment NewSegment(int a, int b, CubicBezier c, RoadSpec spec, bool flip = false)
    {
        var s = new RoadSegment { Id = Segments.Count, A = a, B = b, Curve = c, Type = spec.Type, Kerb = spec.Kerb, Bike = spec.Bike, Flip = flip };
        s.Center = c.Flatten(2f);
        Segments.Add(s);
        Nodes[a].Segs.Add(s.Id);
        Nodes[b].Segs.Add(s.Id);
        ComputeProfile(s);
        _gridDirty = true;
        return s;
    }

    /// <summary>
    /// Draws a road from a to b. ctrl is the optional single curve control point.
    /// Returns the ids of the new segments, or an empty list with an error.
    /// </summary>
    public List<int> AddRoad(Vector2 a, Vector2? ctrl, Vector2 b, int type, out string error)
        => AddRoad(a, ctrl, b, RoadSpec.Default(type), out error);

    /// <summary>
    /// Draws a road from a to b with kerbside and cycling options. One-way roads run from a to b.
    /// </summary>
    public List<int> AddRoad(Vector2 a, Vector2? ctrl, Vector2 b, RoadSpec spec, out string error)
    {
        error = null;
        var made = new List<int>();
        int type = spec.Type;
        var rt = RoadType.Get(type);
        var sa = Snap(a, rt.HalfWidth + 2);
        var sb = Snap(b, rt.HalfWidth + 2);
        if (Vector2.Distance(sa.Pos, sb.Pos) < 8f) { error = "Road is too short"; return made; }
        if (!Terrain.InBounds(sa.Pos, 4) || !Terrain.InBounds(sb.Pos, 4)) { error = "Road leaves the map"; return made; }
        if (sa.Node >= 0 && sa.Node == sb.Node) { error = "Road loops back on itself"; return made; }
        if (sa.Node >= 0 && sb.Node >= 0 && Nodes[sa.Node].Segs.Any(id => Segments[id].Other(sa.Node) == sb.Node) && ctrl == null)
        { error = "These points are already joined"; return made; }

        var curve = ctrl.HasValue ? CubicBezier.Quadratic(sa.Pos, ctrl.Value, sb.Pos) : CubicBezier.Line(sa.Pos, sb.Pos);
        var poly = curve.Flatten(2f);

        // Find crossings with existing roads before changing anything.
        var hits = new List<(float tNew, int seg, float tSeg, Vector2 p)>();
        foreach (var segId in QuerySegments(poly))
        {
            var s = Segments[segId];
            if (!s.Alive) continue;
            for (int i = 0; i < poly.P.Length - 1; i++)
            for (int j = 0; j < s.Center.P.Length - 1; j++)
            {
                if (!Geo.SegmentIntersect(poly.P[i], poly.P[i + 1], s.Center.P[j], s.Center.P[j + 1], out float t, out float u)) continue;
                Vector2 p = Vector2.Lerp(poly.P[i], poly.P[i + 1], t);
                if (Vector2.Distance(p, sa.Pos) < SnapNode || Vector2.Distance(p, sb.Pos) < SnapNode) continue;
                float tNew = poly.T[i] + (poly.T[i + 1] - poly.T[i]) * t;
                float tSeg = s.Center.T[j] + (s.Center.T[j + 1] - s.Center.T[j]) * u;
                hits.Add((tNew, segId, tSeg, p));
            }
        }

        if (!RoadType.IsRing(type) && hits.Any(h => RoadType.IsRing(Segments[h.seg].Type)))
        { error = "Use the roundabout's existing entries"; return made; }

        // Resolve endpoints (may split existing segments).
        int na = ResolveSnap(sa);
        int nb = ResolveSnap(sb);

        // Resolve crossings: split existing segments, largest t first so earlier t stay valid.
        var nodesAlong = new List<(float t, int node)> { (0, na), (1, nb) };
        foreach (var grp in hits.GroupBy(h => h.seg))
        {
            int segId = grp.Key;
            foreach (var h in grp.OrderByDescending(h => h.tSeg))
            {
                // segment may already have been split by an endpoint resolve; find the live piece containing p
                int live = FindLivePieceNear(h.p, segId);
                if (live < 0) continue;
                int node = SplitAtPoint(live, h.p);
                nodesAlong.Add((h.tNew, node));
            }
        }
        nodesAlong.Sort((x, y) => x.t.CompareTo(y.t));
        // merge points too close together along the new road
        var merged = new List<(float t, int node)>();
        foreach (var e in nodesAlong)
        {
            if (merged.Count > 0 && (merged[^1].node == e.node || curve.Eval(e.t) is var p && Vector2.Distance(curve.Eval(merged[^1].t), p) < 3f && e.t < 1f))
                continue;
            merged.Add(e);
        }
        if (merged[^1].node != nb) merged.Add((1, nb));

        for (int i = 0; i < merged.Count - 1; i++)
        {
            float t0 = merged[i].t, t1 = merged[i + 1].t;
            if (t1 - t0 < 1e-4f) continue;
            curve.Split(t1, out var left, out _);
            left.Split(t0 / t1, out _, out var piece);
            piece.P0 = Nodes[merged[i].node].Pos;
            piece.P3 = Nodes[merged[i + 1].node].Pos;
            if (merged[i].node == merged[i + 1].node) continue;
            if (Vector2.Distance(piece.P0, piece.P3) < 1f) continue;
            var seg = NewSegment(merged[i].node, merged[i + 1].node, piece, spec);
            made.Add(seg.Id);
        }
        Finish();
        return made;
    }

    public struct SnapResult { public Vector2 Pos; public int Node; public int Seg; public float T; }

    /// <summary>Snaps a point to a nearby node or road. Used by tools for previews too.</summary>
    public SnapResult Snap(Vector2 p, float segRadius = 6f)
    {
        var r = new SnapResult { Pos = p, Node = -1, Seg = -1 };
        int bestNode = -1; float bestD = SnapNode;
        foreach (var segId in QueryPoint(p, SnapNode + 40))
        {
            var s = Segments[segId];
            foreach (int nid in new[] { s.A, s.B })
            {
                float d = Vector2.Distance(Nodes[nid].Pos, p);
                if (d < bestD) { bestD = d; bestNode = nid; }
            }
        }
        if (bestNode >= 0) { r.Node = bestNode; r.Pos = Nodes[bestNode].Pos; return r; }
        int seg = NearestSegment(p, segRadius, out float sDist);
        if (seg >= 0)
        {
            var s = Segments[seg];
            if (RoadType.IsRing(s.Type)) return r;
            r.Seg = seg; r.T = s.Center.TAt(sDist); r.Pos = s.Curve.Eval(r.T);
        }
        return r;
    }

    int ResolveSnap(SnapResult s)
    {
        if (s.Node >= 0) return s.Node;
        if (s.Seg >= 0 && Segments[s.Seg].Alive) return SplitAtPoint(s.Seg, s.Pos);
        return NewNode(s.Pos).Id;
    }

    int FindLivePieceNear(Vector2 p, int originalSeg)
    {
        if (Segments[originalSeg].Alive) return originalSeg;
        int best = -1; float bd = 1.5f;
        foreach (var id in QueryPoint(p, 10))
        {
            var s = Segments[id];
            if (!s.Alive) continue;
            float d = s.Center.Closest(p, out _);
            if (d < bd) { bd = d; best = id; }
        }
        return best;
    }

    /// <summary>Splits a segment at the point nearest p. Reuses an end node if very close.</summary>
    public int SplitAtPoint(int segId, Vector2 p)
    {
        var s = Segments[segId];
        s.Center.Closest(p, out float sd);
        float t = s.Center.TAt(sd);
        if (Vector2.Distance(Nodes[s.A].Pos, p) < SnapNode || t < 0.02f) return s.A;
        if (Vector2.Distance(Nodes[s.B].Pos, p) < SnapNode || t > 0.98f) return s.B;
        return SplitSegment(segId, t);
    }

    public int SplitSegment(int segId, float t)
    {
        var s = Segments[segId];
        s.Curve.Split(t, out var c1, out var c2);
        float h = s.HeightAtS(s.Center.SAtT(t));
        var node = NewNode(c1.P3, h);
        KillSegment(s, false);
        var s1 = NewSegment(s.A, node.Id, c1, s.Spec, s.Flip);
        var s2 = NewSegment(node.Id, s.B, c2, s.Spec, s.Flip);
        s1.Tram = s2.Tram = s.Tram;
        s1.PavementCut = s2.PavementCut = s.PavementCut;
        // junction control stays with the end it belongs to
        s1.Sign[0] = s.Sign[0]; s1.Cross[0] = s.Cross[0]; s1.LaneTurns[0] = s.LaneTurns[0];
        s2.Sign[1] = s.Sign[1]; s2.Cross[1] = s.Cross[1]; s2.LaneTurns[1] = s.LaneTurns[1];
        SegmentSplit?.Invoke(segId, s1.Id, s2.Id, t);
        return node.Id;
    }

    void KillSegment(RoadSegment s, bool notify)
    {
        if (!s.Alive) return;
        s.Alive = false;
        Nodes[s.A].Segs.Remove(s.Id);
        Nodes[s.B].Segs.Remove(s.Id);
        _gridDirty = true;
        if (notify) SegmentRemoved?.Invoke(s.Id);
    }

    public void RemoveSegment(int segId)
    {
        var s = Segments[segId];
        if (!s.Alive) return;
        KillSegment(s, true);
        foreach (var nid in new[] { s.A, s.B })
            if (Nodes[nid].Segs.Count == 0) Nodes[nid].Alive = false;
        Finish();
    }

    /// <summary>
    /// Joins the two roads at a node back into one when nothing else needs the cut: same kind of road, in line,
    /// no crossing or sign there. Used after a side road is taken away, so old junctions don't leave scars.
    /// </summary>
    public bool Heal(int nodeId)
    {
        var n = Nodes[nodeId];
        if (!n.Alive || n.Segs.Count != 2 || n.RoundaboutId >= 0 || n.RailCrossing) return false;
        var s1 = Segments[n.Segs[0]]; var s2 = Segments[n.Segs[1]];
        if (s1.Id == s2.Id || s1.Spec != s2.Spec || RoadType.IsRing(s1.Type) || s1.Tram != s2.Tram || MathF.Abs(s1.PavementCut - s2.PavementCut) > 0.01f) return false;
        if (s1.Other(nodeId) == s2.Other(nodeId)) return false;
        int e1 = s1.EndAt(nodeId), e2 = s2.EndAt(nodeId);
        if (s1.Cross[e1] != Crossing.None || s2.Cross[e2] != Crossing.None || s1.Sign[e1] != ApproachSign.Auto || s2.Sign[e2] != ApproachSign.Auto) return false;
        // run the first piece into the node and the second out of it
        if (e1 == 0 && e2 == 1) { (s1, s2) = (s2, s1); (e1, e2) = (e2, e1); }
        bool rev1 = e1 == 0, rev2 = e2 == 1;
        if (s1.RT.OneWay && (rev1 != rev2 ? s1.Flip == s2.Flip : s1.Flip != s2.Flip)) return false;
        var c1 = rev1 ? new CubicBezier(s1.Curve.P3, s1.Curve.P2, s1.Curve.P1, s1.Curve.P0) : s1.Curve;
        var c2 = rev2 ? new CubicBezier(s2.Curve.P3, s2.Curve.P2, s2.Curve.P1, s2.Curve.P0) : s2.Curve;
        float a = Vector2.Distance(c1.P2, c1.P3), b = Vector2.Distance(c2.P0, c2.P1);
        if (a < 1e-3f || b < 1e-3f) return false;
        float t = a / (a + b);
        var whole = new CubicBezier(c1.P0, c1.P0 + (c1.P1 - c1.P0) / t, c2.P3 + (c2.P2 - c2.P3) / (1 - t), c2.P3);
        // only if the joined curve really follows the two pieces
        whole.Split(t, out var w1, out var w2);
        for (int i = 1; i <= 8; i++)
            if (Vector2.Distance(w1.Eval(i / 8f), c1.Eval(i / 8f)) > 0.4f || Vector2.Distance(w2.Eval(i / 8f), c2.Eval(i / 8f)) > 0.4f) return false;
        int na = s1.Other(nodeId), nb = s2.Other(nodeId);
        KillSegment(s1, false); KillSegment(s2, false);
        n.Alive = false;
        var m = NewSegment(na, nb, whole, s1.Spec, rev1 ? !s1.Flip : s1.Flip);
        m.Tram = s1.Tram; m.PavementCut = s1.PavementCut;
        int o1 = 1 - e1, o2 = 1 - e2;
        m.Sign[0] = s1.Sign[o1]; m.Cross[0] = s1.Cross[o1]; m.LaneTurns[0] = s1.LaneTurns[o1];
        m.Sign[1] = s2.Sign[o2]; m.Cross[1] = s2.Cross[o2]; m.LaneTurns[1] = s2.LaneTurns[o2];
        SegmentsMerged?.Invoke(s1.Id, s2.Id, m.Id);
        return true;
    }

    // ---------------------------------------------------------------- roundabouts

    /// <summary>
    /// Builds a roundabout: cuts every road inside the circle, joins the cut ends to a
    /// one-way ring that flows clockwise (UK).
    /// </summary>
    public int BuildRoundabout(Vector2 c, float radius, out string error)
    {
        error = null;
        if (radius < 10 || radius > 60) { error = "Radius must be 10–60 m"; return -1; }
        if (!Terrain.InBounds(c, radius + 10)) { error = "Too close to the map edge"; return -1; }
        foreach (var ra in Roundabouts.Where(r => r.Alive))
            if (Vector2.Distance(ra.Centre, c) < ra.Radius + radius + 20) { error = "Too close to another roundabout"; return -1; }

        // 1. find crossing points of existing roads with the ring
        var crossPts = new List<(int seg, Vector2 p)>();
        var inside = new List<int>();
        foreach (var s in Segments.Where(s => s.Alive).ToList())
        {
            var P = s.Center.P;
            bool anyIn = false;
            for (int i = 0; i < P.Length - 1; i++)
            {
                float d0 = Vector2.Distance(P[i], c) - radius, d1 = Vector2.Distance(P[i + 1], c) - radius;
                if (d0 < 0 || d1 < 0) anyIn = true;
                if ((d0 < 0) != (d1 < 0))
                {
                    float f = d0 / (d0 - d1);
                    crossPts.Add((s.Id, Vector2.Lerp(P[i], P[i + 1], f)));
                }
            }
            if (anyIn) inside.Add(s.Id);
        }

        // 2. split at crossings
        var ringNodes = new List<int>();
        foreach (var (seg, p) in crossPts)
        {
            int live = FindLivePieceNear(p, seg);
            if (live < 0) continue;
            int n = SplitAtPoint(live, p);
            var np = Nodes[n].Pos;
            // keep ring nodes on the circle
            if (MathF.Abs(Vector2.Distance(np, c) - radius) < 3f) ringNodes.Add(n);
        }

        // 3. remove pieces inside the circle
        foreach (var s in Segments.Where(s => s.Alive).ToList())
        {
            var mid = s.Center.PointAt(s.Length * 0.5f);
            if (Vector2.Distance(mid, c) < radius - 0.5f) KillSegment(s, true);
        }
        foreach (var n in Nodes) if (n.Alive && n.Segs.Count == 0 && !ringNodes.Contains(n.Id)) n.Alive = false;

        // 4. ring nodes sorted by angle; fill gaps so no arc spans more than 95 degrees
        ringNodes = ringNodes.Distinct().Where(id => Nodes[id].Alive).ToList();
        var angles = ringNodes.Select(id => (id, a: Norm2Pi(Geo.Angle(Nodes[id].Pos - c)))).OrderBy(x => x.a).ToList();
        if (angles.Count == 0)
            angles.Add((NewNode(c + new Vector2(radius, 0)).Id, 0));
        var full = new List<(int id, float a)>();
        for (int i = 0; i < angles.Count; i++)
        {
            var cur = angles[i];
            var nxt = angles[(i + 1) % angles.Count];
            float a1 = nxt.a <= cur.a ? nxt.a + MathF.Tau : nxt.a;
            if (angles.Count == 1) a1 = cur.a + MathF.Tau;
            full.Add(cur);
            int extra = (int)MathF.Ceiling((a1 - cur.a) / (MathF.PI * 95 / 180)) - 1;
            for (int k = 1; k <= extra; k++)
            {
                float a = cur.a + (a1 - cur.a) * k / (extra + 1);
                var pos = c + radius * new Vector2(MathF.Cos(a), MathF.Sin(a));
                full.Add((NewNode(pos).Id, Norm2Pi(a)));
            }
        }

        var ra2 = new Roundabout { Id = Roundabouts.Count, Centre = c, Radius = radius };
        Roundabouts.Add(ra2);
        float ringH = full.Average(f => Nodes[f.id].Height);
        foreach (var f in full)
        {
            var n = Nodes[f.id];
            n.Pos = c + radius * new Vector2(MathF.Cos(f.a), MathF.Sin(f.a));
            n.Height = ringH;
            n.RoundaboutId = ra2.Id;
            n.Control = JunctionControl.Roundabout;
            n.Alive = true;
            ra2.Nodes.Add(n.Id);
        }
        // re-fit the cut ends so they finish exactly on the ring
        foreach (var f in full)
            foreach (var sid in Nodes[f.id].Segs.ToList())
                RefitEnd(Segments[sid], f.id);

        for (int i = 0; i < full.Count; i++)
        {
            var cur = full[i];
            var nxt = full[(i + 1) % full.Count];
            float a0 = cur.a, a1 = nxt.a <= a0 ? nxt.a + MathF.Tau : nxt.a;
            NewSegment(cur.id, nxt.id, CubicBezier.Arc(c, radius, a0, a1), RoadSpec.Plain(RoadType.RoundaboutRing));
        }
        Finish();
        return ra2.Id;
    }

    static float Norm2Pi(float a) { while (a < 0) a += MathF.Tau; while (a >= MathF.Tau) a -= MathF.Tau; return a; }

    void RefitEnd(RoadSegment s, int nodeId)
    {
        var c = s.Curve;
        var p = Nodes[nodeId].Pos;
        if (s.A == nodeId) { var d = p - c.P0; c.P0 = p; c.P1 += d; }
        else { var d = p - c.P3; c.P3 = p; c.P2 += d; }
        s.Curve = c;
        s.Center = c.Flatten(2f);
        ComputeProfile(s);
    }

    // ---------------------------------------------------------------- heights

    /// <summary>Raises or lowers a junction and ramps the roads into it to match (level crossings meet the track this way).</summary>
    public void SetNodeHeight(int nodeId, float height)
    {
        Nodes[nodeId].Height = height;
        foreach (var id in Nodes[nodeId].Segs) ComputeProfile(Segments[id]);
    }

    void ComputeProfile(RoadSegment s)
    {
        var P = s.Center.P;
        int n = P.Length;
        var raw = new float[n];
        var bridge = new bool[n];
        for (int i = 0; i < n; i++)
        {
            float th = Terrain.HeightAt(P[i]);
            bridge[i] = th < Terrain.WaterLevel + 0.4f;
            raw[i] = th;
        }
        // smooth terrain following
        var sm = new float[n];
        for (int i = 0; i < n; i++)
        {
            float acc = 0; int cnt = 0;
            for (int k = -4; k <= 4; k++) { int j = Math.Clamp(i + k, 0, n - 1); acc += raw[j]; cnt++; }
            sm[i] = acc / cnt;
        }
        float hA = Nodes[s.A].Height, hB = Nodes[s.B].Height;
        var h = new float[n];
        float L = s.Center.Length;
        for (int i = 0; i < n; i++)
        {
            float f = L > 0 ? s.Center.Cum[i] / L : 0;
            float baseLine = hA + (hB - hA) * f;
            float smBase = sm[0] + (sm[n - 1] - sm[0]) * f;
            float w = MathF.Sin(MathF.PI * f);
            h[i] = baseLine + (sm[i] - smBase) * w;
            if (bridge[i]) h[i] = MathF.Max(h[i], Terrain.WaterLevel + 3f);
        }
        // limit grade to 8% by relaxing toward neighbours (keeps bridges ramped)
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 1; i < n; i++) { float ds = s.Center.Cum[i] - s.Center.Cum[i - 1]; h[i] = MathF.Max(h[i], h[i - 1] - 0.08f * ds); }
            for (int i = n - 2; i >= 0; i--) { float ds = s.Center.Cum[i + 1] - s.Center.Cum[i]; h[i] = MathF.Max(h[i], h[i + 1] - 0.08f * ds); }
        }
        h[0] = hA; h[n - 1] = hB;
        s.Heights = h;
        s.Bridge = bridge;
        Terrain.FlattenAlong(s.Center, s.HeightAtS, s.HalfWidthWithPavement + 0.5f);
    }

    // ---------------------------------------------------------------- junction data

    /// <summary>Recomputes trims and junction controls after any change.</summary>
    /// <summary>How far back from the middle of a level crossing the stop lines are.</summary>
    public const float RailCrossingTrim = 8.5f;

    public void Finish()
    {
        foreach (var n in Nodes)
        {
            if (!n.Alive) continue;
            if (n.Segs.Count == 0) { n.Alive = false; continue; }
            if (n.RoundaboutId < 0 && !n.ControlLocked)
            {
                int deg = n.Segs.Count;
                int majors = n.Segs.Count(id => Segments[id].RT.Priority >= 2);
                n.Control = deg >= 4 && majors >= 2 ? JunctionControl.Lights : deg >= 3 ? JunctionControl.Priority : JunctionControl.None;
            }
        }
        foreach (var s in Segments)
        {
            if (!s.Alive) continue;
            s.TrimA = TrimFor(s, s.A) + (s.Cross[0] != Crossing.None ? CrossDepth : 0);
            s.TrimB = TrimFor(s, s.B) + (s.Cross[1] != Crossing.None ? CrossDepth : 0);
            float maxTrim = s.Length * 0.45f;
            if (s.TrimA + s.TrimB > maxTrim * 2) { float k = maxTrim * 2 / (s.TrimA + s.TrimB); s.TrimA *= k; s.TrimB *= k; }
        }
        _gridDirty = true;
        Version++;
    }

    float TrimFor(RoadSegment s, int nodeId)
    {
        var n = Nodes[nodeId];
        int deg = n.Segs.Count;
        if (deg <= 1) return 0;
        float otherHalf = 0;
        foreach (var id in n.Segs)
            if (id != s.Id) otherHalf = MathF.Max(otherHalf, Segments[id].HalfWidth);
        if (n.RoundaboutId >= 0)
            return RoadType.IsRing(s.Type) ? (deg > 2 ? s.RT.HalfWidth + 2.5f : 1.5f) : otherHalf + 3.5f;
        if (deg == 2)
        {
            var other = Segments[n.Segs[0] == s.Id ? n.Segs[1] : n.Segs[0]];
            float turn = MathF.Abs(Geo.TurnAngle(EndDir(s, nodeId, true), -EndDir(other, nodeId, true)));
            if (n.RailCrossing) return RailCrossingTrim;
            return turn > 0.35f ? MathF.Min(s.HalfWidth, other.HalfWidth) + 1f : 0.5f;
        }
        return otherHalf + 2.5f;
    }

    /// <summary>Direction of travel arriving at node (into=true) along segment s.</summary>
    public Vector2 EndDir(RoadSegment s, int nodeId, bool into)
    {
        Vector2 d = nodeId == s.B ? s.Curve.Deriv(0.999f) : -s.Curve.Deriv(0.001f);
        d = Geo.Norm(d);
        return into ? d : -d;
    }

    // ---------------------------------------------------------------- queries

    void RebuildGrid()
    {
        _grid.Clear();
        foreach (var s in Segments)
        {
            if (!s.Alive) continue;
            foreach (var key in CellsFor(s.Center.P, s.HalfWidthWithPavement + 2)) Add(key, s.Id);
        }
        _gridDirty = false;

        void Add(long k, int id)
        {
            if (!_grid.TryGetValue(k, out var l)) _grid[k] = l = new List<int>();
            if (l.Count == 0 || l[^1] != id) l.Add(id);
        }
    }

    static long Key(int cx, int cy) => ((long)cx << 32) ^ (uint)cy;

    static IEnumerable<long> CellsFor(Vector2[] pts, float pad)
    {
        var set = new HashSet<long>();
        foreach (var p in pts)
        {
            int x0 = (int)MathF.Floor((p.X - pad) / SpatialCell), x1 = (int)MathF.Floor((p.X + pad) / SpatialCell);
            int y0 = (int)MathF.Floor((p.Y - pad) / SpatialCell), y1 = (int)MathF.Floor((p.Y + pad) / SpatialCell);
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) set.Add(Key(x, y));
        }
        return set;
    }

    public IEnumerable<int> QueryPoint(Vector2 p, float r)
    {
        if (_gridDirty) RebuildGrid();
        var seen = new HashSet<int>();
        int x0 = (int)MathF.Floor((p.X - r) / SpatialCell), x1 = (int)MathF.Floor((p.X + r) / SpatialCell);
        int y0 = (int)MathF.Floor((p.Y - r) / SpatialCell), y1 = (int)MathF.Floor((p.Y + r) / SpatialCell);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            if (_grid.TryGetValue(Key(x, y), out var l))
                foreach (var id in l) if (Segments[id].Alive && seen.Add(id)) yield return id;
    }

    public IEnumerable<int> QuerySegments(Polyline path)
    {
        if (_gridDirty) RebuildGrid();
        var seen = new HashSet<int>();
        foreach (var key in CellsFor(path.P, 2))
            if (_grid.TryGetValue(key, out var l))
                foreach (var id in l) if (Segments[id].Alive && seen.Add(id)) yield return id;
    }

    public int NearestSegment(Vector2 p, float maxDist, out float sAlong)
    {
        int best = -1; float bd = float.MaxValue; sAlong = 0;
        foreach (var id in QueryPoint(p, maxDist + 10))
        {
            var s = Segments[id];
            float d = s.Center.Closest(p, out float sd);
            if (d < bd && d <= maxDist + s.HalfWidth) { bd = d; best = id; sAlong = sd; }
        }
        return best;
    }

    /// <summary>True if a point is on or close to any road surface.</summary>
    public bool NearRoad(Vector2 p, float extra)
    {
        foreach (var id in QueryPoint(p, extra + 12))
        {
            var s = Segments[id];
            if (s.Center.Closest(p, out _) < s.HalfWidthWithPavement + extra) return true;
        }
        return false;
    }

    public float TotalLength() => Segments.Where(s => s.Alive).Sum(s => s.Length);
}
