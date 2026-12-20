using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;

namespace Millbrook;

public enum PlotSnapKind : byte { Free, Close, Junction, Corner, Road, Path, Guide }

/// <summary>Where the cursor snaps to while drawing a zone outline or a footpath, and why (for the preview).</summary>
public struct PlotSnap
{
    public Vector2 Pos;
    public PlotSnapKind Kind;
    public string Label;
    public Vector2 GuideFrom;
    public bool Snapped => Kind != PlotSnapKind.Free;
}

/// <summary>
/// Snapping for everything that is drawn point to point other than roads: zone outlines snap to
/// their own first point (to close the plot), junctions and road ends, the corners of zones and
/// lots already there, the middle of a road, and guide lines square to or in line with the last
/// edge or the road it started from. Footpaths snap to path ends and pavements.
/// </summary>
public sealed partial class City
{
    /// <param name="points">The outline so far.</param>
    /// <param name="angleSnap">Shift: every edge at a multiple of 15° to the one before, whole metres long.</param>
    public PlotSnap SnapPlot(Vector2 p, float reach, IReadOnlyList<Vector2> points = null, bool angleSnap = false)
    {
        reach = MathF.Max(reach, 2f);
        int count = points?.Count ?? 0;

        // 1. back to the first point: closes the plot
        if (count >= 3 && Vector2.Distance(points[0], p) < reach * 1.6f)
            return new PlotSnap { Pos = points[0], Kind = PlotSnapKind.Close, Label = "close the plot" };

        // 2. junctions and road ends
        int bestNode = -1; float bd = reach * 1.4f;
        foreach (var segId in Roads.QueryPoint(p, reach * 2 + 30))
        {
            var s = Roads.Segments[segId];
            foreach (int nid in new[] { s.A, s.B })
            {
                float d = Vector2.Distance(Roads.Nodes[nid].Pos, p);
                if (d < bd) { bd = d; bestNode = nid; }
            }
        }
        if (bestNode >= 0)
            return new PlotSnap { Pos = Roads.Nodes[bestNode].Pos, Kind = PlotSnapKind.Junction, Label = Roads.Nodes[bestNode].Segs.Count == 1 ? "road end" : "junction" };

        // 3. corners of zones and lots already there (plots that share a corner leave no gap)
        Vector2? corner = null; float cd = reach * 1.2f; string what = null;
        foreach (var z in Zones.Zones)
        {
            if (z.Polygon == null) continue;
            foreach (var q in z.Polygon) { float d = Vector2.Distance(q, p); if (d < cd) { cd = d; corner = q; what = "zone corner"; } }
        }
        foreach (var id in Zones.LotsNear(p, reach * 2 + 20))
        {
            var lot = Zones.Lots[id];
            if (!lot.Alive) continue;
            foreach (var q in lot.Corners) { float d = Vector2.Distance(q, p); if (d < cd) { cd = d; corner = q; what = "lot corner"; } }
        }
        if (corner.HasValue) return new PlotSnap { Pos = corner.Value, Kind = PlotSnapKind.Corner, Label = what };

        // 4. the middle of a road: the plot then takes in that side of the road exactly
        int seg = -1; float along = 0, rd = float.MaxValue;
        foreach (var id in Roads.QueryPoint(p, reach + 20))
        {
            var s = Roads.Segments[id];
            float d = s.Center.Closest(p, out float sd);
            if (d <= reach + s.HalfWidthWithPavement && d < rd) { rd = d; seg = id; along = sd; }
        }
        Vector2? roadDir = null;
        if (seg >= 0)
        {
            var s = Roads.Segments[seg];
            var pos = s.Center.PointAt(along);
            roadDir = s.Center.DirAt(along);
            string label = "road";
            if (count > 0)
            {
                // square off the last point where that is close by
                s.Center.Closest(points[^1], out float sf);
                if (MathF.Abs(sf - along) < reach * 1.5f + 2f && sf > 0.5f && sf < s.Length - 0.5f && Vector2.Distance(s.Center.PointAt(sf), points[^1]) > 4f)
                { pos = s.Center.PointAt(sf); label = "road · 90°"; }
            }
            return new PlotSnap { Pos = pos, Kind = PlotSnapKind.Road, Label = label };
        }

        // 5. guide lines from the last point
        if (count > 0)
        {
            var from = points[^1];
            var d = p - from;
            float len = d.Length();
            if (len > 1f)
            {
                // measure angles from the edge before, or from the road the last point sits on
                Vector2 baseDir = new(1, 0); bool hasBase = false;
                if (count >= 2) { baseDir = Geo.Norm(from - points[^2]); hasBase = true; }
                else
                {
                    int rs = Roads.NearestSegment(from, 1.5f, out float sAt);
                    if (rs >= 0) { baseDir = Roads.Segments[rs].Center.DirAt(sAt); hasBase = true; }
                }
                if (angleSnap)
                {
                    float rel = Geo.TurnAngle(baseDir, d / len);
                    float step = MathF.PI / 12;
                    float a = Geo.Angle(baseDir) + MathF.Round(rel / step) * step;
                    float deg = MathF.Round(MathF.Abs(rel) * 180 / MathF.PI / 15) * 15;
                    return new PlotSnap { Pos = from + new Vector2(MathF.Cos(a), MathF.Sin(a)) * MathF.Round(len), Kind = PlotSnapKind.Guide, GuideFrom = from, Label = $"{deg:F0}°" };
                }
                var rays = new List<(Vector2 dir, string label)>();
                if (hasBase)
                {
                    rays.Add((Geo.Left(baseDir), "90°")); rays.Add((-Geo.Left(baseDir), "90°"));
                    rays.Add((baseDir, "straight on"));
                }
                // square with the first point: the last corner of a rectangle
                PlotSnap? best = null; float bestOff = reach * 0.6f;
                foreach (var (dir, label) in rays)
                {
                    float al = Vector2.Dot(d, dir);
                    if (al < 4f) continue;
                    float off = MathF.Abs(Geo.Cross(dir, d));
                    if (off < bestOff && MathF.Atan2(off, al) < 0.12f)
                    {
                        bestOff = off;
                        var pos = from + dir * al;
                        string lab = label;
                        if (count >= 3)
                        {
                            // and level with the first point, so the plot closes square
                            float toFirst = Vector2.Dot(points[0] - from, dir);
                            if (MathF.Abs(toFirst - al) < reach) { pos = from + dir * toFirst; lab = label + " · level with the start"; }
                        }
                        best = new PlotSnap { Pos = pos, Kind = PlotSnapKind.Guide, GuideFrom = from, Label = lab };
                    }
                }
                if (best.HasValue) return best.Value;
            }
        }
        return new PlotSnap { Pos = p, Kind = PlotSnapKind.Free };
    }

    /// <summary>Snapping for footpath ends: the end of another path, a junction, or the pavement of the nearest road.</summary>
    public PlotSnap SnapPath(Vector2 p, float reach)
    {
        reach = MathF.Max(reach, 2f);
        Vector2? end = null; float bd = reach * 1.6f;
        foreach (var f in Walk.Paths)
        {
            if (!f.Alive) continue;
            foreach (var q in new[] { f.Line.P[0], f.Line.P[^1] }) { float d = Vector2.Distance(q, p); if (d < bd) { bd = d; end = q; } }
        }
        if (end.HasValue) return new PlotSnap { Pos = end.Value, Kind = PlotSnapKind.Path, Label = "path end" };
        int seg = -1; float along = 0, rd = float.MaxValue;
        foreach (var id in Roads.QueryPoint(p, reach + 20))
        {
            var s = Roads.Segments[id];
            if (s.Type is RoadType.DualCarriageway or RoadType.RoundaboutRing or RoadType.RoundaboutRing2) continue;
            float d = s.Center.Closest(p, out float sd);
            if (d <= reach + s.HalfWidthWithPavement && d < rd) { rd = d; seg = id; along = sd; }
        }
        if (seg >= 0)
        {
            var s = Roads.Segments[seg];
            var c = s.Center.PointAt(along);
            var left = Geo.Left(s.Center.DirAt(along));
            float side = Vector2.Dot(p - c, left) >= 0 ? 1 : -1;
            return new PlotSnap { Pos = c + left * side * s.PavementOffset, Kind = PlotSnapKind.Road, Label = "pavement" };
        }
        return new PlotSnap { Pos = p, Kind = PlotSnapKind.Free };
    }
}
