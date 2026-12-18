using System.Numerics;

namespace Millbrook.Core;

/// <summary>
/// Plan-view geometry helpers. The sim works in metres on the ground plane:
/// X points east, Y points south (Godot's +Z). Heights are kept separately.
/// Because Y points south, "left" of a heading d is (d.Y, -d.X).
/// </summary>
public static class Geo
{
    public static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>Unit vector to the left of heading d (drivers keep left in the UK).</summary>
    public static Vector2 Left(Vector2 d) => new(d.Y, -d.X);

    public static Vector2 Norm(Vector2 v)
    {
        float l = v.Length();
        return l > 1e-6f ? v / l : new Vector2(1, 0);
    }

    public static float Angle(Vector2 d) => MathF.Atan2(d.Y, d.X);

    /// <summary>Signed turn from heading a to heading b in radians. Positive = clockwise on the map = a right turn.</summary>
    public static float TurnAngle(Vector2 a, Vector2 b) => MathF.Atan2(Cross(a, b), Vector2.Dot(a, b));

    public static float DistPointSegment(Vector2 p, Vector2 a, Vector2 b, out float t)
    {
        Vector2 ab = b - a;
        float l2 = ab.LengthSquared();
        t = l2 > 1e-9f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>Proper intersection of segments p1-p2 and q1-q2. Returns parameters along each.</summary>
    public static bool SegmentIntersect(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2, out float t, out float u)
    {
        Vector2 r = p2 - p1, s = q2 - q1;
        float den = Cross(r, s);
        t = u = 0;
        if (MathF.Abs(den) < 1e-9f) return false;
        Vector2 qp = q1 - p1;
        t = Cross(qp, s) / den;
        u = Cross(qp, r) / den;
        return t >= 0 && t <= 1 && u >= 0 && u <= 1;
    }

    public static bool PointInPolygon(Vector2 p, IReadOnlyList<Vector2> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            Vector2 a = poly[i], b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y))
            {
                float x = a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                if (p.X < x) inside = !inside;
            }
        }
        return inside;
    }

    public static float SignedArea(IReadOnlyList<Vector2> poly)
    {
        float s = 0;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            s += Cross(poly[j], poly[i]);
        return s * 0.5f;
    }

    public static Vector2 Centroid(IReadOnlyList<Vector2> poly)
    {
        Vector2 c = Vector2.Zero;
        foreach (var p in poly) c += p;
        return c / Math.Max(1, poly.Count);
    }

    public static bool PolygonSelfIntersects(IReadOnlyList<Vector2> poly)
    {
        int n = poly.Count;
        for (int i = 0; i < n; i++)
        for (int j = i + 1; j < n; j++)
        {
            if (j == i + 1 || (i == 0 && j == n - 1)) continue;
            if (SegmentIntersect(poly[i], poly[(i + 1) % n], poly[j], poly[(j + 1) % n], out _, out _)) return true;
        }
        return false;
    }

    /// <summary>True if two convex quads (or any simple polygons) overlap, using edge tests and containment.</summary>
    public static bool PolygonsOverlap(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b)
    {
        for (int i = 0; i < a.Count; i++)
        for (int j = 0; j < b.Count; j++)
            if (SegmentIntersect(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count], out _, out _)) return true;
        return PointInPolygon(a[0], b) || PointInPolygon(b[0], a);
    }

    public static float DistToPolygonEdge(Vector2 p, IReadOnlyList<Vector2> poly)
    {
        float best = float.MaxValue;
        for (int i = 0; i < poly.Count; i++)
            best = MathF.Min(best, DistPointSegment(p, poly[i], poly[(i + 1) % poly.Count], out _));
        return best;
    }
}

/// <summary>Cubic Bézier in the ground plane.</summary>
public struct CubicBezier
{
    public Vector2 P0, P1, P2, P3;

    public CubicBezier(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3) { P0 = p0; P1 = p1; P2 = p2; P3 = p3; }

    public static CubicBezier Line(Vector2 a, Vector2 b) => new(a, Vector2.Lerp(a, b, 1f / 3f), Vector2.Lerp(a, b, 2f / 3f), b);

    /// <summary>One control point (as drawn with the curve tool) converted to an exact cubic.</summary>
    public static CubicBezier Quadratic(Vector2 a, Vector2 q, Vector2 b) =>
        new(a, a + (q - a) * (2f / 3f), b + (q - b) * (2f / 3f), b);

    /// <summary>Circular arc from angle a0 to a1 (radians, increasing = clockwise on the map).</summary>
    public static CubicBezier Arc(Vector2 c, float r, float a0, float a1)
    {
        float k = 4f / 3f * MathF.Tan((a1 - a0) / 4f) * r;
        Vector2 p0 = c + r * new Vector2(MathF.Cos(a0), MathF.Sin(a0));
        Vector2 p3 = c + r * new Vector2(MathF.Cos(a1), MathF.Sin(a1));
        Vector2 t0 = new(-MathF.Sin(a0), MathF.Cos(a0));
        Vector2 t1 = new(-MathF.Sin(a1), MathF.Cos(a1));
        return new CubicBezier(p0, p0 + t0 * k, p3 - t1 * k, p3);
    }

    public readonly Vector2 Eval(float t)
    {
        float u = 1 - t;
        return u * u * u * P0 + 3 * u * u * t * P1 + 3 * u * t * t * P2 + t * t * t * P3;
    }

    public readonly Vector2 Deriv(float t)
    {
        float u = 1 - t;
        return 3 * u * u * (P1 - P0) + 6 * u * t * (P2 - P1) + 3 * t * t * (P3 - P2);
    }

    /// <summary>de Casteljau split at t.</summary>
    public readonly void Split(float t, out CubicBezier a, out CubicBezier b)
    {
        Vector2 p01 = Vector2.Lerp(P0, P1, t), p12 = Vector2.Lerp(P1, P2, t), p23 = Vector2.Lerp(P2, P3, t);
        Vector2 p012 = Vector2.Lerp(p01, p12, t), p123 = Vector2.Lerp(p12, p23, t);
        Vector2 m = Vector2.Lerp(p012, p123, t);
        a = new CubicBezier(P0, p01, p012, m);
        b = new CubicBezier(m, p123, p23, P3);
    }

    public readonly float ApproxLength(int n = 24)
    {
        float len = 0; Vector2 prev = P0;
        for (int i = 1; i <= n; i++) { Vector2 p = Eval(i / (float)n); len += Vector2.Distance(prev, p); prev = p; }
        return len;
    }

    /// <summary>Samples the curve at uniform t, about every 'spacing' metres. Returns points and their t values.</summary>
    public readonly Polyline Flatten(float spacing = 2f)
    {
        int n = Math.Clamp((int)MathF.Ceiling(ApproxLength() / spacing), 2, 400);
        var pts = new Vector2[n + 1];
        var ts = new float[n + 1];
        for (int i = 0; i <= n; i++) { ts[i] = i / (float)n; pts[i] = Eval(ts[i]); }
        return new Polyline(pts, ts);
    }
}

/// <summary>A sampled path with cumulative lengths, used for road centres, lanes and connectors.</summary>
public sealed class Polyline
{
    public readonly Vector2[] P;
    public readonly float[] Cum;
    public readonly float[] T; // optional source curve parameter per point
    public float Length => Cum[^1];

    public Polyline(Vector2[] pts, float[] ts = null)
    {
        P = pts;
        T = ts;
        Cum = new float[pts.Length];
        for (int i = 1; i < pts.Length; i++) Cum[i] = Cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
    }

    int Index(float s)
    {
        if (s <= 0) return 0;
        if (s >= Length) return P.Length - 2;
        int lo = 0, hi = P.Length - 1;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (Cum[mid] <= s) lo = mid; else hi = mid; }
        return Math.Min(lo, P.Length - 2);
    }

    public Vector2 PointAt(float s)
    {
        int i = Index(s);
        float seg = Cum[i + 1] - Cum[i];
        float f = seg > 1e-6f ? Math.Clamp((s - Cum[i]) / seg, 0, 1) : 0;
        return Vector2.Lerp(P[i], P[i + 1], f);
    }

    public Vector2 DirAt(float s)
    {
        int i = Index(s);
        return Geo.Norm(P[i + 1] - P[i]);
    }

    public float TAt(float s)
    {
        if (T == null) return Length > 0 ? s / Length : 0;
        int i = Index(s);
        float seg = Cum[i + 1] - Cum[i];
        float f = seg > 1e-6f ? Math.Clamp((s - Cum[i]) / seg, 0, 1) : 0;
        return T[i] + (T[i + 1] - T[i]) * f;
    }

    public float SAtT(float t)
    {
        if (T == null) return t * Length;
        for (int i = 0; i < T.Length - 1; i++)
            if (t <= T[i + 1]) { float f = (t - T[i]) / Math.Max(1e-9f, T[i + 1] - T[i]); return Cum[i] + f * (Cum[i + 1] - Cum[i]); }
        return Length;
    }

    public float Closest(Vector2 p, out float s)
    {
        float best = float.MaxValue; s = 0;
        for (int i = 0; i < P.Length - 1; i++)
        {
            float d = Geo.DistPointSegment(p, P[i], P[i + 1], out float t);
            if (d < best) { best = d; s = Cum[i] + t * (Cum[i + 1] - Cum[i]); }
        }
        return best;
    }

    /// <summary>A copy offset sideways by 'off' metres (positive = left of travel direction).</summary>
    public Polyline Offset(float off)
    {
        var pts = new Vector2[P.Length];
        for (int i = 0; i < P.Length; i++)
        {
            Vector2 d = i == 0 ? P[1] - P[0] : i == P.Length - 1 ? P[i] - P[i - 1] : P[i + 1] - P[i - 1];
            pts[i] = P[i] + Geo.Left(Geo.Norm(d)) * off;
        }
        return new Polyline(pts, T);
    }

    /// <summary>Sub-path between distances s0 and s1 (s0 &lt; s1), resampled.</summary>
    public Polyline Slice(float s0, float s1, bool reverse = false)
    {
        s0 = Math.Clamp(s0, 0, Length); s1 = Math.Clamp(s1, s0, Length);
        var list = new List<Vector2> { PointAt(s0) };
        for (int i = 0; i < P.Length; i++) if (Cum[i] > s0 + 0.05f && Cum[i] < s1 - 0.05f) list.Add(P[i]);
        list.Add(PointAt(s1));
        if (list.Count < 2) list.Add(list[0] + new Vector2(0.01f, 0));
        if (reverse) list.Reverse();
        return new Polyline(list.ToArray());
    }

    public static Polyline FromCurve(CubicBezier c, float spacing = 1.5f)
    {
        int n = Math.Clamp((int)MathF.Ceiling(c.ApproxLength() / spacing), 2, 200);
        var pts = new Vector2[n + 1];
        for (int i = 0; i <= n; i++) pts[i] = c.Eval(i / (float)n);
        return new Polyline(pts);
    }
}
