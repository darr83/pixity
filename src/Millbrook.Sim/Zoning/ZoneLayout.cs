using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;

namespace Millbrook.Zoning;

/// <summary>How a zone lays out the roads inside it.</summary>
public enum ZoneLayout : byte
{
    Classic,   // one spine and a branch or two (generated towns use this, so they never change)
    Streets,   // rows of back-to-back lots on parallel streets, joined to the roads around them
    Closes,    // cul-de-sacs off the main road
    None,      // no new roads: lots only where the land already fronts one
}

/// <summary>
/// The street planner for zones. Works in the frame of the road the zone fronts: u runs along it, v runs into the land.
/// </summary>
public sealed partial class ZoneManager
{
    sealed class Frame
    {
        public Vector2 O, U, V;
        public float RoadHalf;
        public int Seg;
        public Vector2 At(float x, float y) => O + U * x + V * y;
    }

    static int InternalType(ZoneType type) => type == ZoneType.Industrial ? RoadType.Street : RoadType.Close;

    /// <summary>The road the zone fronts most, as a frame with v pointing at the given side (or at the zone's middle).</summary>
    Frame FrameOf(IReadOnlyList<Vector2> poly, List<int> frontage)
    {
        int best = -1; float bestLen = 0, s0 = 0, s1 = 0;
        foreach (var id in frontage)
        {
            var s = _net.Segments[id];
            float len = 0, lo = float.MaxValue, hi = 0;
            for (float d = 0; d <= s.Length; d += 3)
            {
                var p = s.Center.PointAt(d);
                if (!Geo.PointInPolygon(p, poly) && Geo.DistToPolygonEdge(p, poly) > s.HalfWidthWithPavement + 6) continue;
                len += 3; lo = MathF.Min(lo, d); hi = MathF.Max(hi, d);
            }
            if (len > bestLen) { bestLen = len; best = id; s0 = lo; s1 = hi; }
        }
        if (best < 0 || s1 - s0 < 6) return null;
        var seg = _net.Segments[best];
        var a = seg.Center.PointAt(s0); var b = seg.Center.PointAt(s1);
        var u = Geo.Norm(b - a); var v = Geo.Left(u);
        var o = seg.Center.PointAt((s0 + s1) * 0.5f);
        if (Vector2.Dot(Geo.Centroid(poly) - o, v) < 0) v = -v;
        return new Frame { O = o, U = u, V = v, RoadHalf = seg.HalfWidthWithPavement, Seg = best };
    }

    /// <summary>Stretches of a straight line that lie inside the polygon, as distances along it.</summary>
    static List<(float a, float b)> Inside(Vector2 o, Vector2 dir, IReadOnlyList<Vector2> poly)
    {
        var cuts = new List<float>();
        var p = o - dir * 4000; var q = o + dir * 4000;
        for (int i = 0; i < poly.Count; i++)
            if (Geo.SegmentIntersect(p, q, poly[i], poly[(i + 1) % poly.Count], out float t, out _)) cuts.Add(t * 8000 - 4000);
        cuts.Sort();
        var r = new List<(float, float)>();
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            if (cuts[i + 1] - cuts[i] < 0.5f || !Geo.PointInPolygon(o + dir * ((cuts[i] + cuts[i + 1]) * 0.5f), poly)) continue;
            if (r.Count > 0 && cuts[i] - r[^1].Item2 < 0.5f) r[^1] = (r[^1].Item1, cuts[i + 1]); else r.Add((cuts[i], cuts[i + 1]));
        }
        return r;
    }

    /// <summary>Can a new road's centre line pass here? (Not on water, the railway or somebody's lot.)</summary>
    bool RoadCanPass(Vector2 p, bool replace)
    {
        if (!_terrain.InBounds(p, 6) || _terrain.IsWater(p)) return false;
        if (Blocked != null && !_noRail() && Blocked(p)) return false;
        foreach (var id in LotsNear(p, 60))
        {
            var b = Lots[id].Building;
            if (replace && (b < 0 || !Buildings[b].IsService)) continue;
            if (Geo.PointInPolygon(p, Lots[id].Corners) || Geo.DistToPolygonEdge(p, Lots[id].Corners) < 4.5f) return false;
        }
        return true;
    }

    /// <summary>The nearest road ahead of a point, if a straight extension would meet it squarely enough.</summary>
    bool RoadAhead(Vector2 from, Vector2 dir, float reach, out Vector2 hit, out int hitSeg)
    {
        hit = default; hitSeg = -1; float best = reach;
        var to = from + dir * reach; var back = from - dir * 2;
        foreach (var id in _net.QueryPoint((from + to) * 0.5f, reach * 0.5f + 20))
        {
            var s = _net.Segments[id];
            if (RoadType.IsRing(s.Type)) continue;
            for (int j = 0; j < s.Center.P.Length - 1; j++)
            {
                if (!Geo.SegmentIntersect(back, to, s.Center.P[j], s.Center.P[j + 1], out float t, out _)) continue;
                float d = t * (reach + 2) - 2;
                if (d >= best) continue;
                if (MathF.Abs(Vector2.Dot(Geo.Norm(s.Center.P[j + 1] - s.Center.P[j]), dir)) > 0.8f) continue;   // too shallow a junction
                best = d; hit = Vector2.Lerp(back, to, t); hitSeg = id;
            }
        }
        return hitSeg >= 0;
    }

    /// <summary>Moves a junction along the frontage road so it isn't right beside another one.</summary>
    float ClearOfJunctions(Frame f, float x, float lo, float hi)
    {
        bool Good(float at)
        {
            if (at < lo || at > hi) return false;
            var p = f.At(at, 0);
            foreach (var id in _net.QueryPoint(p, 40))
            {
                var s = _net.Segments[id];
                foreach (var n in new[] { s.A, s.B })
                    if (_net.Nodes[n].Segs.Count != 2 && Vector2.Distance(_net.Nodes[n].Pos, p) < 24) return false;
            }
            return true;
        }
        for (float k = 0; k < 60; k += 4) { if (Good(x + k)) return x + k; if (Good(x - k)) return x - k; }
        return float.NaN;
    }

    void PlanLayout(IReadOnlyList<Vector2> poly, StyleInfo info, ZoneType type, ZonePlan plan, List<int> frontage, ZoneLayout layout, bool replace)
    {
        var f = FrameOf(poly, frontage);
        if (f == null || layout == ZoneLayout.None) return;
        float hw = RoadType.Get(InternalType(type)).HalfWidthWithPavement, depth = info.LotDepth + 0.5f;
        PlanSide(poly, plan, f, hw, depth, layout, replace, info.LotWidth);
        // a zone drawn across the road gets streets on the other side as well
        var other = new Frame { O = f.O, U = f.U, V = -f.V, RoadHalf = f.RoadHalf, Seg = f.Seg };
        PlanSide(poly, plan, other, hw, depth, layout, replace, info.LotWidth);
    }

    void PlanSide(IReadOnlyList<Vector2> poly, ZonePlan plan, Frame f, float hw, float depth, ZoneLayout layout, bool replace, float lotWidth)
    {
        float xLo = float.MaxValue, xHi = float.MinValue, yHi = 0;
        foreach (var p in poly)
        {
            var d = p - f.O;
            float x = Vector2.Dot(d, f.U), y = Vector2.Dot(d, f.V);
            yHi = MathF.Max(yHi, y);
            if (y > -2) { xLo = MathF.Min(xLo, x); xHi = MathF.Max(xHi, x); }
        }
        float first = f.RoadHalf + depth * 2 + hw + 0.5f;     // the first new street sits behind the lots on the main road
        float pitch = 2 * (depth + hw) + 0.5f;
        var road = _net.Segments[f.Seg].Center;

        if (layout == ZoneLayout.Closes)
        {
            if (yHi < f.RoadHalf + 14 + lotWidth * 2) return;
            float from = xLo + depth + hw, to = xHi - depth - hw;
            if (to < from) { if (xHi - xLo < 2 * hw + depth) return; from = to = (xLo + xHi) * 0.5f; }
            int n = 1 + (int)((to - from) / pitch);
            float step = n > 1 ? (to - from) / (n - 1) : 0; if (step > pitch * 1.35f) step = pitch;
            float start = n > 1 ? (from + to) * 0.5f - step * (n - 1) * 0.5f : (from + to) * 0.5f;
            for (int i = 0; i < n; i++)
            {
                float x = ClearOfJunctions(f, start + step * i, xLo + hw, xHi - hw);
                if (float.IsNaN(x)) continue;
                AddSpine(poly, plan, f, road, x, hw, replace, 4000, Math.Max(24, lotWidth * 2 + 16), depth);
            }
            return;
        }

        // parallel streets
        var rows = new List<(Vector2 a, Vector2 b, bool joined, float y, float xa, float xb)>();
        for (float y = first; y + hw + 1 <= yHi; y += pitch)
        {
            foreach (var (a0, b0) in Inside(f.At(0, y), f.U, poly))
            {
                float a = a0 + 2, b = b0 - 2;
                if (b - a < MathF.Max(26, lotWidth * 2 + 16)) continue;
                // keep the longest clear stretch
                float runA = float.NaN, bestA = 0, bestB = -1;
                for (float x = a; ; x += 3)
                {
                    bool end = x > b, ok = !end && RoadCanPass(f.At(x, y), replace) && !NearParallelRoad(f.At(x, y), f.U, hw);
                    if (ok && float.IsNaN(runA)) runA = x;
                    if (!ok && !float.IsNaN(runA)) { if (x - 3 - runA > bestB - bestA) { bestA = runA; bestB = x - 3; } runA = float.NaN; }
                    if (end) break;
                }
                if (bestB - bestA < MathF.Max(26, lotWidth * 2 + 16)) continue;
                var pa = f.At(bestA, y); var pb = f.At(bestB, y);
                bool joined = false;
                if (RoadAhead(pa, -f.U, depth + 30, out var ha, out _) && ClearTo(pa, ha, replace)) { pa = ha; joined = true; }
                if (RoadAhead(pb, f.U, depth + 30, out var hb, out _) && ClearTo(pb, hb, replace)) { pb = hb; joined = true; }
                rows.Add((pa, pb, joined, y, bestA, bestB));
            }
        }
        if (rows.Count == 0) return;

        // the streets that join them to the main road: one about every 230 m, more if a row would be left cut off
        float rLo = rows.Min(r => r.xa), rHi = rows.Max(r => r.xb);
        var spines = new List<float>();
        int want = Math.Max(1, (int)MathF.Round((rHi - rLo) / 230f));
        bool allJoined = rows.All(r => r.joined) && rHi - rLo < 260;
        if (!allJoined)
            for (int i = 0; i < want; i++)
            {
                float x = ClearOfJunctions(f, rLo + (rHi - rLo) * (i + 0.5f) / want, rLo + 8, rHi - 8);
                if (!float.IsNaN(x) && AddSpine(poly, plan, f, road, x, hw, replace, rows.Max(r => r.y), 20, depth)) spines.Add(x);
            }
        foreach (var r in rows)
        {
            bool crossed = spines.Any(x => x > r.xa + 3 && x < r.xb - 3 && SpineReaches(plan, f, x, r.y));
            if (!crossed && !r.joined) continue;
            // a joining street that stops at this row meets it end-on: build the row in pieces that share that point
            var from = r.a;
            foreach (var end in plan.NewRoads.Select(n => n.b).Where(b => Geo.DistPointSegment(b, r.a, r.b, out _) < 0.5f)
                         .OrderBy(b => Vector2.Distance(b, r.a)).ToList())
            {
                if (Vector2.Distance(from, end) < 8 || Vector2.Distance(end, r.b) < 8) continue;
                plan.NewRoads.Add((from, null, end)); from = end;
            }
            plan.NewRoads.Add((from, null, r.b));
        }
    }

    static bool SpineReaches(ZonePlan plan, Frame f, float x, float y) =>
        plan.NewRoads.Any(r => MathF.Abs(Vector2.Dot(r.b - f.O, f.U) - x) < 1 && Vector2.Dot(r.b - f.O, f.V) >= y - 1);

    bool NearParallelRoad(Vector2 p, Vector2 u, float hw)
    {
        foreach (var id in _net.QueryPoint(p, 40))
        {
            var s = _net.Segments[id];
            if (s.Center.Closest(p, out float at) < s.HalfWidthWithPavement + hw + 3 && MathF.Abs(Vector2.Dot(s.Center.DirAt(at), u)) > 0.5f) return true;
        }
        return false;
    }

    bool ClearTo(Vector2 a, Vector2 b, bool replace)
    {
        float len = Vector2.Distance(a, b);
        for (float d = 3; d < len - 8; d += 3) if (!RoadCanPass(Vector2.Lerp(a, b, d / len), replace)) return false;
        return true;
    }

    /// <summary>A street from the main road straight into the land at x, as far as 'reach' (or the far side of the zone).</summary>
    bool AddSpine(IReadOnlyList<Vector2> poly, ZonePlan plan, Frame f, Polyline road, float x, float hw, bool replace, float reach, float minLength, float depth)
    {
        // start on the road's centre line, which may curve away from the frame's axis
        var probe = f.At(x, 0);
        road.Closest(probe, out float s);
        var start = road.PointAt(s);
        if (Vector2.Distance(start, probe) > 25) return false;
        float y0 = Vector2.Dot(start - f.O, f.V);
        float y = y0 + f.RoadHalf, last = y0;
        for (; y <= reach + 0.01f; y += 3)
        {
            var p = f.At(x, y);
            if (!Geo.PointInPolygon(p, poly) || !RoadCanPass(p, replace)) break;
            last = y;
        }
        if (reach < 3000 && last > reach - 4) last = reach;
        else last -= 3;
        if (last - y0 < minLength) return false;
        var b = f.At(x, last);
        // carry on to meet a road on the far side of the zone
        if (RoadAhead(b, f.V, depth + 20, out var hit, out int seg) && seg != f.Seg && ClearTo(b, hit, replace)) b = hit;
        plan.NewRoads.Add((start, null, b));
        return true;
    }

    /// <summary>The planned roads cut where they cross each other, with how much of each end a junction takes.</summary>
    List<(Polyline line, float trimA, float trimB)> PlannedPieces(ZonePlan plan, float hw)
    {
        var res = new List<(Polyline, float, float)>();
        var roads = plan.NewRoads;
        for (int i = 0; i < roads.Count; i++)
        {
            var (a, _, b) = roads[i];
            float len = Vector2.Distance(a, b);
            var cuts = new List<float>();
            for (int j = 0; j < roads.Count; j++)
            {
                if (j == i) continue;
                var d = Geo.Norm(roads[j].b - roads[j].a);
                if (Geo.SegmentIntersect(a, b, roads[j].a - d, roads[j].b + d, out float t, out _) && t * len > 6 && t * len < len - 6) cuts.Add(t * len);
            }
            cuts.Sort(); cuts.Insert(0, 0); cuts.Add(len);
            float End(Vector2 p)
            {
                float half = 0;
                int seg = _net.NearestSegment(p, 1.5f, out _);
                if (seg >= 0) half = _net.Segments[seg].HalfWidth;
                foreach (var (ra, _, rb) in roads) if ((ra != a || rb != b) && Geo.DistPointSegment(p, ra, rb, out _) < 1.5f) half = MathF.Max(half, hw);
                return half > 0 ? half + 6.5f : 4;
            }
            for (int k = 0; k + 1 < cuts.Count; k++)
            {
                var p = Vector2.Lerp(a, b, cuts[k] / len); var q = Vector2.Lerp(a, b, cuts[k + 1] / len);
                res.Add((CubicBezier.Line(p, q).Flatten(2f), k == 0 ? End(a) : hw + 6.5f, k + 2 == cuts.Count ? End(b) : hw + 6.5f));
            }
        }
        return res;
    }
}
