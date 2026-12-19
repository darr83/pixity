using System.Numerics;
using Millbrook.Core;

namespace Millbrook.Roads;

public enum SnapKind : byte { Free, End, Junction, Road, Guide }

/// <summary>Where the road tool's cursor snaps to, and why (for the preview).</summary>
public struct DrawSnap
{
    public Vector2 Pos;
    public SnapKind Kind;
    public int Node, Seg;
    public string Label;
    /// <summary>The direction a road drawn from here would naturally take (a dead end's tangent), if any.</summary>
    public Vector2? Tangent;
    /// <summary>The road this point sits on (for perpendicular guides), if any.</summary>
    public Vector2? RoadDir;
    public Vector2 GuideFrom;
    public bool Snapped => Kind != SnapKind.Free;

    public static DrawSnap Free(Vector2 p) => new() { Pos = p, Kind = SnapKind.Free, Node = -1, Seg = -1 };
}

/// <summary>
/// Drawing helpers for the road tool: snapping to road ends, junctions and roads, guide lines
/// (straight on, square and 45° off a road), checks for junctions that are too sharp, and road
/// upgrades (type, parking, bike lanes, one-way direction).
/// </summary>
public sealed partial class RoadNetwork
{
    public const float MinJunctionAngleDeg = 20f;

    public bool IsDeadEnd(int node) => node >= 0 && Nodes[node].Alive && Nodes[node].Segs.Count == 1 && Nodes[node].RoundaboutId < 0;

    /// <summary>The way a road drawn from a dead end continues (the existing road's direction into the end).</summary>
    public Vector2 OutDir(int node) => EndDir(Segments[Nodes[node].Segs[0]], node, true);

    /// <summary>
    /// Snaps a cursor point for drawing. Road ends pull from further away than junctions; a point on
    /// a road too close to a junction joins the junction instead; when drawing from 'start', points
    /// near the foot of the perpendicular onto a road snap there (a square T-junction), and free
    /// points snap onto guide lines (straight on from a dead end, 90° and 45° off a road).
    /// With angleSnap (Shift) every angle snaps to 15° and lengths to whole metres.
    /// </summary>
    public DrawSnap SnapDraw(Vector2 p, float reach, DrawSnap? start = null, bool angleSnap = false)
    {
        reach = MathF.Max(reach, 3f);
        int fromNode = start?.Node ?? -1;

        // 1. road ends and junctions
        int bestNode = -1; float bestScore = 1;
        foreach (var segId in QueryPoint(p, reach * 2 + 30))
        {
            var s = Segments[segId];
            foreach (int nid in new[] { s.A, s.B })
            {
                if (nid == fromNode) continue;
                var n = Nodes[nid];
                bool end = IsDeadEnd(nid);
                float radius = end ? reach * 1.6f + s.HalfWidth + 3f : reach + s.HalfWidth * 0.6f + 1f;
                float score = Vector2.Distance(n.Pos, p) / radius;
                if (score < bestScore) { bestScore = score; bestNode = nid; }
            }
        }
        if (bestNode >= 0) return NodeSnap(bestNode);

        // 2. onto a road (not a roundabout ring)
        int seg = -1; float sd = 0, bd = float.MaxValue;
        foreach (var id in QueryPoint(p, reach + 20))
        {
            var s = Segments[id];
            if (s.Type == RoadType.RoundaboutRing) continue;
            float d = s.Center.Closest(p, out float along);
            if (d <= reach + s.HalfWidth && d < bd) { bd = d; seg = id; sd = along; }
        }
        if (seg >= 0 && seg != start?.Seg)
        {
            var s = Segments[seg];
            string label = null;
            if (start.HasValue)
            {
                // the foot of the perpendicular from the start: a square junction
                s.Center.Closest(start.Value.Pos, out float sf);
                if (MathF.Abs(sf - sd) < reach * 1.5f + 3f && sf > 0 && sf < s.Length) { sd = sf; label = "90°"; }
            }
            // too close to a junction or road end: join that instead of making a sliver of road
            float keep = 6f + s.HalfWidth;
            if (sd < keep) return NodeSnap(s.A);
            if (s.Length - sd < keep) return NodeSnap(s.B);
            float t = s.Center.TAt(sd);
            return new DrawSnap
            {
                Pos = s.Curve.Eval(t), Kind = SnapKind.Road, Node = -1, Seg = seg, Label = label,
                RoadDir = Geo.Norm(s.Curve.Deriv(t)),
            };
        }

        // 3. guide lines from the start point
        if (start.HasValue)
        {
            var st = start.Value;
            var from = st.Pos;
            var d = p - from;
            float len = d.Length();
            if (len > 1f)
            {
                if (angleSnap)
                {
                    var baseDir = st.Tangent ?? st.RoadDir ?? new Vector2(1, 0);
                    float rel = Geo.TurnAngle(baseDir, d / len);
                    float step = MathF.PI / 12;
                    float a = Geo.Angle(baseDir) + MathF.Round(rel / step) * step;
                    var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    float deg = MathF.Round(MathF.Abs(rel) * 180 / MathF.PI / 15) * 15;
                    return new DrawSnap { Pos = from + dir * MathF.Round(len), Kind = SnapKind.Guide, Node = -1, Seg = -1, GuideFrom = from, Label = $"{deg:F0}°" };
                }
                var rays = new List<(Vector2 dir, string label)>();
                if (st.Tangent is Vector2 tan)
                {
                    rays.Add((tan, "straight on"));
                    rays.Add((Geo.Left(tan), "90°")); rays.Add((-Geo.Left(tan), "90°"));
                    rays.Add((Geo.Norm(tan + Geo.Left(tan)), "45°")); rays.Add((Geo.Norm(tan - Geo.Left(tan)), "45°"));
                }
                else if (st.RoadDir is Vector2 rd)
                {
                    rays.Add((Geo.Left(rd), "90°")); rays.Add((-Geo.Left(rd), "90°"));
                    foreach (var k in new[] { 1f, -1f }) { rays.Add((Geo.Norm(rd * k + Geo.Left(rd)), "45°")); rays.Add((Geo.Norm(rd * k - Geo.Left(rd)), "45°")); }
                }
                float bestAng = 0.06f; // about 3.5°
                DrawSnap? guide = null;
                foreach (var (dir, label) in rays)
                {
                    float along = Vector2.Dot(d, dir);
                    if (along < 6f) continue;
                    float off = MathF.Abs(Geo.Cross(dir, d));
                    float ang = MathF.Atan2(off, along);
                    if (ang < bestAng || off < reach * 0.4f && ang < 0.2f)
                    {
                        bestAng = MathF.Min(ang, bestAng);
                        guide = new DrawSnap { Pos = from + dir * along, Kind = SnapKind.Guide, Node = -1, Seg = -1, GuideFrom = from, Label = label };
                    }
                }
                if (guide.HasValue) return guide.Value;
            }
        }
        return DrawSnap.Free(p);
    }

    DrawSnap NodeSnap(int nid)
    {
        var n = Nodes[nid];
        bool end = IsDeadEnd(nid);
        return new DrawSnap
        {
            Pos = n.Pos, Kind = end ? SnapKind.End : SnapKind.Junction, Node = nid, Seg = -1,
            Tangent = end ? OutDir(nid) : null,
            Label = end ? "road end" : n.RoundaboutId >= 0 ? "roundabout" : "junction",
        };
    }

    /// <summary>
    /// The bend point that joins two road ends smoothly (where their tangent lines meet), or null if
    /// the lines don't meet ahead of both ends.
    /// </summary>
    public Vector2? SmoothJoin(Vector2 a, Vector2 tanA, Vector2 b, Vector2 tanB)
    {
        // the second road leaves b along -tanB... a road arriving at b must come in along -tanB
        var dB = -tanB;
        float den = Geo.Cross(tanA, dB);
        if (MathF.Abs(den) < 0.05f) return null;
        var ab = b - a;
        float t = Geo.Cross(ab, dB) / den;
        float u = Geo.Cross(ab, tanA) / den;
        if (t < 2f || u > -2f) return null;
        var q = a + tanA * t;
        if (t > Vector2.Distance(a, b) * 3f) return null;
        return q;
    }

    /// <summary>Checks a road before it is built: junctions and crossings must meet at 20° or more.</summary>
    public string CheckRoad(Vector2 a, Vector2? ctrl, Vector2 b, int type)
    {
        var curve = ctrl.HasValue ? CubicBezier.Quadratic(a, ctrl.Value, b) : CubicBezier.Line(a, b);
        float hw = RoadType.Get(type).HalfWidth + 2;
        float min = MinJunctionAngleDeg * MathF.PI / 180;
        foreach (var (end, dirOut) in new[] { (a, Geo.Norm(curve.Deriv(0.001f))), (b, -Geo.Norm(curve.Deriv(0.999f))) })
        {
            var sn = Snap(end, hw);
            if (sn.Node >= 0)
            {
                foreach (var sid in Nodes[sn.Node].Segs)
                {
                    var other = EndDir(Segments[sid], sn.Node, false);
                    if (MathF.Abs(Geo.TurnAngle(dirOut, other)) < min) return "Junction is too sharp (under 20°)";
                }
            }
            else if (sn.Seg >= 0)
            {
                var t = Geo.Norm(Segments[sn.Seg].Curve.Deriv(sn.T));
                float ang = MathF.Abs(Geo.TurnAngle(dirOut, t));
                if (ang < min || ang > MathF.PI - min) return "Junction is too sharp (under 20°)";
            }
        }
        var poly = curve.Flatten(2f);
        foreach (var segId in QuerySegments(poly))
        {
            var s = Segments[segId];
            for (int i = 0; i < poly.P.Length - 1; i++)
            for (int j = 0; j < s.Center.P.Length - 1; j++)
            {
                if (!Geo.SegmentIntersect(poly.P[i], poly.P[i + 1], s.Center.P[j], s.Center.P[j + 1], out float t, out _)) continue;
                var at = Vector2.Lerp(poly.P[i], poly.P[i + 1], t);
                if (Vector2.Distance(at, a) < SnapNode + 2 || Vector2.Distance(at, b) < SnapNode + 2) continue;
                float ang = MathF.Abs(Geo.TurnAngle(poly.P[i + 1] - poly.P[i], s.Center.P[j + 1] - s.Center.P[j]));
                if (ang < min || ang > MathF.PI - min) return "Crosses a road at too shallow an angle";
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- upgrades

    public const float MinPavement = 1.2f;

    /// <summary>
    /// Changes a road's type, parking and bike lanes in place. With keepFrontage (buildings along
    /// it), a wider road takes its room from the pavements first, down to 1.2 m, so the back of the
    /// pavement stays where it was. Returns an error or null.
    /// </summary>
    public string Upgrade(int segId, RoadSpec spec, bool keepFrontage = false)
    {
        var s = Segments[segId];
        if (!s.Alive) return "That road is gone";
        if (s.Type == RoadType.RoundaboutRing) return "Roundabouts can't be changed";
        if (!spec.RT.Buildable) return "Can't build that road type";
        if (s.Tram && !spec.RT.Trams) return $"Trams run here: a {spec.RT.Name.ToLower()} can't take rails";
        if (s.Spec == spec) return "No change";
        s.PavementCut = CutFor(s, spec, keepFrontage);
        s.Type = spec.Type; s.Kerb = spec.Kerb; s.Bike = spec.Bike;
        if (!spec.RT.OneWay) s.Flip = false;
        ComputeProfile(s);
        Finish();
        return null;
    }

    static float CutFor(RoadSegment s, RoadSpec spec, bool keepFrontage)
    {
        if (!keepFrontage) return 0;
        float grow = spec.HalfWidthWithPavement - s.HalfWidthWithPavement;
        return Math.Clamp(grow, 0, MathF.Max(0, spec.RT.Pavement - MinPavement));
    }

    /// <summary>Half width to the back of the pavement after an upgrade (for previews).</summary>
    public float OuterAfterUpgrade(int segId, RoadSpec spec, bool keepFrontage)
        => spec.HalfWidthWithPavement - CutFor(Segments[segId], spec, keepFrontage);

    /// <summary>Turns a one-way road round.</summary>
    public bool Reverse(int segId)
    {
        var s = Segments[segId];
        if (!s.Alive || !s.RT.OneWay || s.Type == RoadType.RoundaboutRing) return false;
        s.Flip = !s.Flip;
        Finish();
        return true;
    }

    /// <summary>What an upgrade costs: 60% of building the new road if the type changes, otherwise
    /// the markings and lanes being added.</summary>
    public float UpgradeCost(int segId, RoadSpec spec)
    {
        var s = Segments[segId];
        if (s.Spec == spec) return 0;
        float L = s.Length;
        if (spec.Type != s.Type) return L * spec.CostPerMetre * 0.6f;
        float extra = RoadType.ExtraCost(spec.Kerb, spec.Bike);
        float had = RoadType.ExtraCost(s.Kerb, s.Bike);
        return L * MathF.Max(extra - had * 0.5f, 8f);
    }

    /// <summary>The whole street a segment belongs to: carries on through bends and split points
    /// (two roads meeting nearly straight, same type) but stops at junctions.</summary>
    public List<int> StreetOf(int segId)
    {
        var run = new List<int> { segId };
        var s0 = Segments[segId];
        foreach (int startNode in new[] { s0.A, s0.B })
        {
            int cur = segId, node = startNode;
            for (int guard = 0; guard < 200; guard++)
            {
                var n = Nodes[node];
                if (n.Segs.Count != 2 || n.RoundaboutId >= 0) break;
                int nxt = n.Segs[0] == cur ? n.Segs[1] : n.Segs[0];
                if (run.Contains(nxt)) break;
                var a = Segments[cur]; var b = Segments[nxt];
                if (b.Type != s0.Type) break;
                float turn = MathF.Abs(Geo.TurnAngle(EndDir(a, node, true), EndDir(b, node, false)));
                if (turn > 0.6f) break;
                run.Add(nxt);
                cur = nxt; node = b.Other(node);
            }
        }
        return run;
    }

    // ---------------------------------------------------------------- cycling coverage

    readonly Dictionary<long, (float road, float bike)> _bikeCells = new();
    int _bikeVersion = -1;
    float _bikeMetres;
    /// <summary>Length of road with bike lanes or tracks.</summary>
    public float BikeLaneMetres { get { if (_bikeVersion != Version) RebuildBikeCells(); return _bikeMetres; } }
    const float BikeCell = 64f;

    void RebuildBikeCells()
    {
        _bikeCells.Clear();
        _bikeMetres = 0;
        foreach (var s in Segments)
        {
            if (!s.Alive || s.Type == RoadType.RoundaboutRing) continue;
            bool bike = s.Bike != BikeLane.None;
            if (bike) _bikeMetres += s.Length;
            var P = s.Center.P;
            for (int i = 0; i < P.Length - 1; i++)
            {
                float len = Vector2.Distance(P[i], P[i + 1]);
                long k = Key((int)MathF.Floor(P[i].X / BikeCell), (int)MathF.Floor(P[i].Y / BikeCell));
                var (r, b) = _bikeCells.GetValueOrDefault(k);
                _bikeCells[k] = (r + len, b + (bike ? len : 0));
            }
        }
        _bikeVersion = Version;
    }

    /// <summary>Share (0–1) of the road length within about 200 m of p that has a bike lane or track.</summary>
    public float BikeCover(Vector2 p)
    {
        if (BikeLaneMetres <= 0) return 0;
        int cx = (int)MathF.Floor(p.X / BikeCell), cy = (int)MathF.Floor(p.Y / BikeCell);
        float road = 0, bike = 0;
        for (int y = cy - 3; y <= cy + 3; y++)
        for (int x = cx - 3; x <= cx + 3; x++)
            if (_bikeCells.TryGetValue(Key(x, y), out var c)) { road += c.road; bike += c.bike; }
        return road > 0 ? bike / road : 0;
    }
}
