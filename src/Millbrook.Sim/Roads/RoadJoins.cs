using System.Numerics;
using Millbrook.Core;

namespace Millbrook.Roads;

/// <summary>The two kinds of UK hatch marking: diagonal stripes (TSRGD diagram 1040) where the traffic
/// either side goes opposite ways, and chevrons (diagram 1040.4) where it goes the same way.</summary>
public enum HatchKind : byte { Diagonal, Chevron }

/// <summary>How one end of a road is drawn where it meets its node.</summary>
public sealed class EndShape
{
    /// <summary>Plain road (pavement, kerb, asphalt) is drawn from here, in metres from the node. The junction outline covers the rest.</summary>
    public float Cut;
    /// <summary>Over the first TaperLen metres the road narrows to NearHalf / NearHalfPave at the node (0 = no taper).</summary>
    public float TaperLen, NearHalf, NearHalfPave;
    /// <summary>Lane lines, edge markings and the central island stop this far from the node.</summary>
    public float MarkFrom;
    /// <summary>A hatched area down the middle of the road: (distance from the node, width) points, null if none.</summary>
    public (float x, float w)[] Hatch;
    public HatchKind Kind;
    /// <summary>For chevrons: +1 if the traffic beside the hatching runs away from the node, -1 towards it.</summary>
    public int Flow;
}

/// <summary>A hatched triangle in the fork between two roads that leave a junction at a sharp angle (a "gore").</summary>
public sealed class GoreHatch
{
    public Vector2 Apex, Left, Right;   // apex near the junction; Left/Right at the kerbed nose
    public float Height;
    public HatchKind Kind;
    public int Flow;                    // chevrons: +1 traffic runs from the apex to the nose, -1 the other way
}

/// <summary>One kerbed corner of a junction: the kerb line and the back of the pavement behind it (same number of points).</summary>
public sealed class JunctionCorner
{
    public Vector2[] Kerb, Back;
    public float[] H;
    public bool Verge;
}

/// <summary>The paved shape of a junction: one outline covering the middle, kerbed corners and any hatched gores.</summary>
public sealed class JunctionShape
{
    public int Node;
    public readonly List<Vector2> Outline = new();
    public readonly List<float> OutlineH = new();
    public readonly List<JunctionCorner> Corners = new();
    public readonly List<GoreHatch> Gores = new();
    /// <summary>Paved noses between roads that fork at a sharp angle.</summary>
    public readonly List<Vector2[]> Noses = new();
    public readonly List<float> NoseH = new();
    /// <summary>Triangles of the outline (indices into Outline).</summary>
    public int[] Tris = Array.Empty<int>();
}

/// <summary>
/// Works out how roads join, for drawing only: the traffic and its trims are untouched, so nothing in
/// the simulation changes. Junctions get one paved outline with rounded kerb corners instead of
/// overlapping road ends; where a road changes width end to end it tapers, and the lanes it loses are
/// closed with hatching; sharp forks get a hatched gore and a kerbed nose; A-road T junctions get a
/// hatched ghost island and roundabout arms a hatched splitter, the way UK roads are marked.
/// </summary>
public sealed class RoadJoins
{
    public const float AcuteAngle = 0.96f;   // ~55°: sharper forks get a hatched gore
    public const float NoseGap = 4f;         // kerb-to-kerb width of a gore's nose

    readonly RoadNetwork _net;
    public readonly Dictionary<int, JunctionShape> Junctions = new();
    readonly Dictionary<int, EndShape> _ends = new();

    public RoadJoins(RoadNetwork net) { _net = net; Build(); }

    /// <summary>How end e (0 = A, 1 = B) of segment s is drawn. Never null.</summary>
    public EndShape End(int seg, int e) => _ends.TryGetValue(seg * 2 + e, out var x) ? x : Plain;
    static readonly EndShape Plain = new();

    EndShape Make(RoadSegment s, int e)
    {
        if (!_ends.TryGetValue(s.Id * 2 + e, out var x)) _ends[s.Id * 2 + e] = x = new EndShape { MarkFrom = TrafficTrim(s, e) + 2 };
        return x;
    }

    static float TrafficTrim(RoadSegment s, int e) => e == 0 ? s.TrimA : s.TrimB;
    static float BaseTrim(RoadSegment s, int e) => TrafficTrim(s, e) - (s.Cross[e] != Crossing.None ? RoadNetwork.CrossDepth : 0);
    /// <summary>Sideways room behind the kerb: pavement and any cycle track.</summary>
    static float Behind(RoadSegment s) => s.HalfWidthWithPavement - s.HalfWidth;
    static float Turn(RoadNetwork net, RoadSegment a, RoadSegment b, int node) =>
        MathF.Abs(Geo.TurnAngle(net.EndDir(a, node, true), -net.EndDir(b, node, true)));

    /// <summary>Whether a node gets a paved junction outline (rather than plain road ends).</summary>
    public static bool HasOutline(RoadNetwork net, RoadNode n)
    {
        if (!n.Alive || n.RoundaboutId >= 0 || n.RailCrossing || n.Segs.Count < 2) return false;
        if (n.Segs.Count >= 3) return true;
        return Turn(net, net.Segments[n.Segs[0]], net.Segments[n.Segs[1]], n.Id) > 0.35f;
    }

    void Build()
    {
        foreach (var n in _net.Nodes)
        {
            if (!n.Alive) continue;
            if (HasOutline(_net, n)) Junction(n);
            else if (n.Segs.Count == 2 && n.RoundaboutId < 0 && !n.RailCrossing) Taper(n);
            else if (n.RoundaboutId >= 0) Splitters(n);
        }
        foreach (var n in _net.Nodes)
            if (n.Alive && n.Segs.Count == 3 && n.RoundaboutId < 0 && !n.Signalled) GhostIsland(n);
    }

    // ---------------------------------------------------------------- junction outlines

    struct Arm
    {
        public RoadSegment S; public int E; public Vector2 D; public float Ang, Hw, Back, Cut, H;
        public Vector2 C, T, Prev, Next, PrevBack, NextBack;
    }

    /// <summary>Distance along a segment of a point x metres from end e.</summary>
    static float SAt(RoadSegment s, int e, float x) => e == 0 ? x : s.Length - x;

    void Junction(RoadNode n)
    {
        var arms = new List<Arm>();
        foreach (var sid in n.Segs)
        {
            var s = _net.Segments[sid]; int e = s.EndAt(n.Id);
            if (s.A == s.B) return;   // a loop back to itself: leave as plain ends
            var d = _net.EndDir(s, n.Id, false);
            arms.Add(new Arm { S = s, E = e, D = d, Ang = Geo.Angle(d), Hw = s.HalfWidth, Back = Behind(s), Cut = MathF.Max(0.5f, BaseTrim(s, e)) });
        }
        arms.Sort((a, b) => a.Ang.CompareTo(b.Ang));
        int k = arms.Count;
        var cap = new float[k];
        for (int i = 0; i < k; i++)
        {
            var s = arms[i].S;
            int other = 1 - arms[i].E;
            float otherCut = HasOutline(_net, _net.Nodes[s.NodeAt(other)]) ? 0.45f : 0.1f;
            cap[i] = MathF.Max(arms[i].Cut, s.Length * (1 - otherCut) - 1f);
            cap[i] = MathF.Min(cap[i], s.Length * 0.45f);
            cap[i] = MathF.Max(cap[i], MathF.Min(arms[i].Cut, s.Length * 0.45f));
        }
        // push the cuts out far enough for a proper kerb radius (or a gore's nose) between neighbours
        for (int i = 0; i < k; i++)
        {
            int j = (i + 1) % k;
            float th = Sweep(arms[i].Ang, arms[j].Ang, k);
            if (th >= 2.88f) continue;   // ~165° or more: nearly straight on, nothing to round
            if (!KerbMeet(n.Pos, arms[i], arms[j], out float a, out float b)) continue;
            float need;
            if (th < AcuteAngle) need = NoseGap / (2 * MathF.Sin(th / 2)) + 1.5f;
            else
            {
                float r = Math.Clamp(MathF.Min(arms[i].Hw, arms[j].Hw) * 0.9f, 3f, 6f);
                need = MathF.Min(r / MathF.Tan(th / 2), 14f);
            }
            var ai = arms[i]; ai.Cut = MathF.Max(ai.Cut, MathF.Min(a + need, cap[i])); arms[i] = ai;
            var aj = arms[j]; aj.Cut = MathF.Max(aj.Cut, MathF.Min(b + need, cap[j])); arms[j] = aj;
        }
        // where each arm's plain road starts
        for (int i = 0; i < k; i++)
        {
            var a = arms[i]; var s = a.S;
            float sAt = SAt(s, a.E, a.Cut);
            a.C = s.Center.PointAt(sAt);
            a.T = s.Center.DirAt(Math.Clamp(sAt, 0.01f, s.Length - 0.01f)) * (a.E == 0 ? 1 : -1);
            a.H = s.HeightAtS(sAt);
            var l = Geo.Left(a.T);
            a.Prev = a.C + l * a.Hw; a.Next = a.C - l * a.Hw;
            a.PrevBack = a.C + l * (a.Hw + a.Back); a.NextBack = a.C - l * (a.Hw + a.Back);
            arms[i] = a;
            var es = Make(s, a.E);
            es.Cut = a.Cut;
            es.MarkFrom = MathF.Max(es.MarkFrom, a.Cut + 1);
        }
        var shape = new JunctionShape { Node = n.Id };
        for (int i = 0; i < k; i++)
        {
            int j = (i + 1) % k;
            var A = arms[i]; var B = arms[j];
            shape.Outline.Add(A.Prev); shape.OutlineH.Add(A.H);
            shape.Outline.Add(A.Next); shape.OutlineH.Add(A.H);
            float th = Sweep(A.Ang, B.Ang, k);
            Corner(n, shape, A, B, th);
        }
        Clean(shape);
        shape.Tris = Triangulate(shape.Outline);
        Junctions[n.Id] = shape;
    }

    /// <summary>Angle swept from arm a to the next arm b, counter-clockwise (by atan2), in (0, 2π].</summary>
    static float Sweep(float a, float b, int count)
    {
        float th = b - a;
        while (th <= 1e-4f) th += MathF.Tau;
        return count == 1 ? MathF.Tau : th;
    }

    /// <summary>Where the kerb of arm a facing b meets the kerb of b facing a, as distances out along each arm (lines through the node).</summary>
    static bool KerbMeet(Vector2 node, Arm a, Arm b, out float ta, out float tb)
    {
        var pa = node - Geo.Left(a.D) * a.Hw;   // a's "next" side
        var pb = node + Geo.Left(b.D) * b.Hw;   // b's "prev" side
        return LineMeet(pa, a.D, pb, b.D, out ta, out tb);
    }

    static bool LineMeet(Vector2 p, Vector2 dp, Vector2 q, Vector2 dq, out float tp, out float tq)
    {
        float den = Geo.Cross(dp, dq);
        tp = tq = 0;
        if (MathF.Abs(den) < 0.05f) return false;
        var w = q - p;
        tp = Geo.Cross(w, dq) / den;
        tq = Geo.Cross(w, dp) / den;
        return true;
    }

    void Corner(RoadNode n, JunctionShape shape, Arm A, Arm B, float th)
    {
        bool verge = A.S.RT.Verge && B.S.RT.Verge;
        const int Steps = 8;
        // the kerb lines, running back from each cut towards the node
        bool meet = LineMeet(A.Next, -A.T, B.Prev, -B.T, out float ta, out float tb);
        if (th < AcuteAngle && meet && ta > 0 && tb > 0)
        {
            // a sharp fork: lane edges meet at X, hatched gore out to a kerbed nose, then the paved nose between the roads
            var X = A.Next - A.T * ta;
            float t = NoseGap / (2 * MathF.Sin(th / 2));
            float tn = MathF.Min(t, MathF.Min(ta, tb));
            var Na = X + Geo.Norm(A.Next - X) * tn; var Nb = X + Geo.Norm(B.Prev - X) * tn;
            float hx = (A.H + B.H) / 2;
            shape.Outline.Add(Na); shape.OutlineH.Add((A.H + hx) / 2);
            shape.Outline.Add(Nb); shape.OutlineH.Add((B.H + hx) / 2);
            var (kind, flow) = GoreKind(A, B);
            shape.Gores.Add(new GoreHatch { Apex = X, Left = Na, Right = Nb, Height = hx, Kind = kind, Flow = flow });
            shape.Noses.Add(new[] { Na, A.Next, B.Prev, Nb });
            shape.NoseH.Add(hx);
            return;
        }
        Vector2[] kerb, back; float[] h = new float[Steps + 1];
        for (int i = 0; i <= Steps; i++) h[i] = A.H + (B.H - A.H) * i / Steps;
        if (th < 2.88f && meet && ta >= 0 && tb >= 0)
        {
            // a rounded kerb: quadratic curve with its control point where the kerb lines meet
            var X = A.Next - A.T * ta;
            LineMeet(A.NextBack, -A.T, B.PrevBack, -B.T, out float ua, out float ub);
            var Xo = ua > 0 && ub > 0 ? A.NextBack - A.T * ua : X;
            kerb = Quad(A.Next, X, B.Prev, Steps);
            back = Quad(A.NextBack, Xo, B.PrevBack, Steps);
        }
        else if (th > MathF.PI + 0.05f)
        {
            // the outside of a bend or of a junction: kerb runs back to the node and round it
            float r0 = A.Hw, r1 = B.Hw;
            float a0 = Geo.Angle(-Geo.Left(A.D)), a1 = Geo.Angle(Geo.Left(B.D));
            while (a1 < a0) a1 += MathF.Tau;
            kerb = new Vector2[Steps + 1]; back = new Vector2[Steps + 1];
            for (int i = 0; i <= Steps; i++)
            {
                float f = (float)i / Steps, an = a0 + (a1 - a0) * f;
                var dir = new Vector2(MathF.Cos(an), MathF.Sin(an));
                kerb[i] = n.Pos + dir * (r0 + (r1 - r0) * f);
                back[i] = n.Pos + dir * (r0 + A.Back + (r1 + B.Back - r0 - A.Back) * f);
                h[i] = n.Height;
            }
            // start and finish exactly at the arms' cuts
            kerb = Prepend(A.Next, kerb, B.Prev); back = Prepend(A.NextBack, back, B.PrevBack);
            h = Prepend(A.H, h, B.H);
        }
        else
        {
            kerb = new[] { A.Next, B.Prev }; back = new[] { A.NextBack, B.PrevBack }; h = new[] { A.H, B.H };
        }
        for (int i = 1; i < kerb.Length - 1; i++) { shape.Outline.Add(kerb[i]); shape.OutlineH.Add(h[i]); }
        shape.Corners.Add(new JunctionCorner { Kerb = kerb, Back = back, H = h, Verge = verge });
    }

    static T[] Prepend<T>(T first, T[] mid, T last)
    {
        var r = new T[mid.Length + 2];
        r[0] = first; Array.Copy(mid, 0, r, 1, mid.Length); r[^1] = last;
        return r;
    }

    static Vector2[] Quad(Vector2 a, Vector2 c, Vector2 b, int steps)
    {
        var r = new Vector2[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps, u = 1 - t;
            r[i] = u * u * a + 2 * u * t * c + t * t * b;
        }
        return r;
    }

    /// <summary>Which way the traffic runs either side of a gore: the "next" side of arm A and the "prev" side of arm B.
    /// On a two-way road traffic drives on the left, so the "next" side comes in and the "prev" side goes out.</summary>
    static (HatchKind, int) GoreKind(Arm A, Arm B)
    {
        // +1 = away from the node (out along the arm), -1 = towards it
        int fa = A.S.RT.OneWay ? (A.S.LanesInto(A.E) > 0 ? -1 : 1) : -1;
        int fb = B.S.RT.OneWay ? (B.S.LanesInto(B.E) > 0 ? -1 : 1) : 1;
        return fa == fb ? (HatchKind.Chevron, fa) : (HatchKind.Diagonal, 0);
    }

    /// <summary>Drops repeated points so the outline is a clean simple polygon.</summary>
    static void Clean(JunctionShape s)
    {
        for (int i = s.Outline.Count - 1; i >= 0 && s.Outline.Count > 3; i--)
        {
            int j = (i + 1) % s.Outline.Count;
            if (Vector2.DistanceSquared(s.Outline[i], s.Outline[j]) < 0.0025f) { s.Outline.RemoveAt(j); s.OutlineH.RemoveAt(j); }
        }
    }

    /// <summary>Ear-clipping triangulation of a simple polygon (either winding). Returns index triples.</summary>
    public static int[] Triangulate(IReadOnlyList<Vector2> poly)
    {
        int n = poly.Count;
        if (n < 3) return Array.Empty<int>();
        var idx = Enumerable.Range(0, n).ToList();
        if (Geo.SignedArea(poly) < 0) idx.Reverse();
        var tris = new List<int>();
        int guard = 0;
        while (idx.Count > 3 && guard++ < n * n)
        {
            bool cut = false;
            for (int i = 0; i < idx.Count; i++)
            {
                int ia = idx[(i + idx.Count - 1) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                var a = poly[ia]; var b = poly[ib]; var c = poly[ic];
                if (Geo.Cross(b - a, c - b) <= 1e-6f) continue;   // reflex (or flat) corner
                bool inside = false;
                foreach (int m in idx)
                {
                    if (m == ia || m == ib || m == ic) continue;
                    if (InTri(poly[m], a, b, c)) { inside = true; break; }
                }
                if (inside) continue;
                tris.Add(ia); tris.Add(ib); tris.Add(ic);
                idx.RemoveAt(i);
                cut = true;
                break;
            }
            if (!cut)
            {
                // not simple after all (rare, very tight geometry): fall back to a fan so nothing is left open
                for (int i = 1; i < idx.Count - 1; i++) { tris.Add(idx[0]); tris.Add(idx[i]); tris.Add(idx[i + 1]); }
                return tris.ToArray();
            }
        }
        if (idx.Count == 3) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
        return tris.ToArray();
    }

    static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = Geo.Cross(b - a, p - a), d2 = Geo.Cross(c - b, p - b), d3 = Geo.Cross(a - c, p - c);
        return d1 >= 0 && d2 >= 0 && d3 >= 0;
    }

    // ---------------------------------------------------------------- tapers where a road changes width

    void Taper(RoadNode n)
    {
        var s0 = _net.Segments[n.Segs[0]]; var s1 = _net.Segments[n.Segs[1]];
        if (s0.A == s0.B || s1.A == s1.B) return;
        var (w, o) = s0.HalfWidth > s1.HalfWidth + 0.01f || (MathF.Abs(s0.HalfWidth - s1.HalfWidth) <= 0.01f && Behind(s0) + s0.HalfWidth > Behind(s1) + s1.HalfWidth) ? (s0, s1) : (s1, s0);
        float dHw = w.HalfWidth - o.HalfWidth, dHwp = w.HalfWidthWithPavement - o.HalfWidthWithPavement;
        float mW = w.RT.Median, mN = o.RT.Median;
        bool laneDrop = !w.RT.OneWay && !o.RT.OneWay && (w.RT.LanesFwd > o.RT.LanesFwd || w.RT.LanesBack > o.RT.LanesBack);
        bool hatch = !w.RT.OneWay && !o.RT.OneWay && (laneDrop || mW > mN + 0.1f);
        if (dHw < 0.05f && dHwp < 0.05f && !hatch) return;
        int e = w.EndAt(n.Id);
        float taper = Math.Clamp(6f * dHw, 6f, 30f);
        float hatchLen = hatch ? 24f : 0f;
        float room = w.Length * 0.45f;
        if (taper + hatchLen > room) { float f = room / (taper + hatchLen); taper *= f; hatchLen *= f; }
        var es = Make(w, e);
        es.TaperLen = taper; es.NearHalf = o.HalfWidth; es.NearHalfPave = o.HalfWidthWithPavement;
        es.MarkFrom = MathF.Max(es.MarkFrom, taper + hatchLen + (hatch ? 1 : 0));
        if (hatch)
        {
            // the lanes that end are closed off by hatching in the middle, which then narrows with the road
            // (diagram 1040: traffic either side runs opposite ways)
            float wMax = MathF.Max(2 * dHw + mN, 0.3f);
            es.Hatch = new[] { (0f, mN), (taper, wMax), (taper + hatchLen, mW) };
            es.Kind = HatchKind.Diagonal;
        }
        // the narrower road's markings carry on up to the node
        var en = Make(o, o.EndAt(n.Id));
        en.MarkFrom = MathF.Min(en.MarkFrom, 1f);
    }

    // ---------------------------------------------------------------- ghost islands and splitters

    /// <summary>A hatched central area each side of a T junction on an A-road or bigger (a "ghost island"),
    /// shielding traffic waiting to turn right into the side road.</summary>
    void GhostIsland(RoadNode n)
    {
        var segs = n.Segs.Select(id => _net.Segments[id]).ToList();
        for (int i = 0; i < 3; i++)
        for (int j = i + 1; j < 3; j++)
        {
            var a = segs[i]; var b = segs[j]; var side = segs[3 - i - j];
            if (a.A == a.B || b.A == b.B) continue;
            if (!Major(a) || !Major(b) || side.RT.Priority >= Math.Min(a.RT.Priority, b.RT.Priority)) continue;
            if (Turn(_net, a, b, n.Id) > 0.3f) continue;
            foreach (var s in new[] { a, b })
            {
                int e = s.EndAt(n.Id);
                var es = Make(s, e);
                float start = MathF.Max(es.Cut, TrafficTrim(s, e)) + 2f;
                float otherEnd = End(s.Id, 1 - e) is { } oe ? MathF.Max(oe.MarkFrom, oe.Hatch != null ? oe.Hatch.Max(p => p.x) : 0) : 0;
                if (s.Length - otherEnd - start < 46f) continue;
                float wide = s.RT.LanesFwd > 1 ? 2.2f : 1.4f;
                es.Hatch = new[] { (start, wide * 0.75f), (start + 3f, wide), (start + 16f, wide), (start + 40f, 0f) };
                es.Kind = HatchKind.Diagonal;
                es.MarkFrom = MathF.Max(es.MarkFrom, start + 40f);
            }
            return;
        }

        static bool Major(RoadSegment s) => !s.RT.OneWay && s.RT.Median == 0 && s.RT.Priority >= 2 && !RoadType.IsRing(s.Type);
    }

    /// <summary>A hatched splitter where a two-way road meets a roundabout, between the traffic going in and coming out.</summary>
    void Splitters(RoadNode n)
    {
        foreach (var sid in n.Segs)
        {
            var s = _net.Segments[sid];
            if (RoadType.IsRing(s.Type) || s.RT.OneWay || s.RT.Median > 0 || s.A == s.B) continue;
            int e = s.EndAt(n.Id);
            float start = TrafficTrim(s, e) + 1.6f;
            float other = TrafficTrim(s, 1 - e) + 4f;
            float len = MathF.Min(18f, s.Length - start - other);
            if (len < 8f) continue;
            float wide = s.RT.LanesFwd > 1 ? 2.4f : 1.8f;
            var es = Make(s, e);
            es.Hatch = new[] { (start, wide), (start + len, 0f) };
            es.Kind = HatchKind.Diagonal;
            es.MarkFrom = MathF.Max(es.MarkFrom, start + len);
        }
    }

    // ---------------------------------------------------------------- helpers for drawing

    /// <summary>Half width of the carriageway (and to the back of the pavement) at distance s along a segment, with any tapers.</summary>
    public (float hw, float hwp) WidthAt(RoadSegment s, float sAlong)
    {
        float hw = s.HalfWidth, hwp = s.HalfWidthWithPavement;
        for (int e = 0; e < 2; e++)
        {
            var es = End(s.Id, e);
            if (es.TaperLen <= 0) continue;
            float x = e == 0 ? sAlong : s.Length - sAlong;
            if (x >= es.TaperLen) continue;
            float f = Smooth(Math.Clamp(x / es.TaperLen, 0, 1));
            hw = es.NearHalf + (s.HalfWidth - es.NearHalf) * f;
            hwp = es.NearHalfPave + (s.HalfWidthWithPavement - es.NearHalfPave) * f;
        }
        return (hw, hwp);
    }

    static float Smooth(float t) => t * t * (3 - 2 * t);

    /// <summary>Width of an end's hatching x metres from the node (0 outside it).</summary>
    public static float HatchWidth(EndShape es, float x)
    {
        var h = es.Hatch;
        if (h == null || x < h[0].x || x > h[^1].x) return 0;
        for (int i = 0; i < h.Length - 1; i++)
            if (x <= h[i + 1].x)
            {
                float span = h[i + 1].x - h[i].x;
                float f = span > 1e-4f ? (x - h[i].x) / span : 1;
                return h[i].w + (h[i + 1].w - h[i].w) * f;
            }
        return h[^1].w;
    }
}
