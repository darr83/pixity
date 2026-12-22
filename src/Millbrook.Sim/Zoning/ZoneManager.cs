using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.World;

namespace Millbrook.Zoning;

/// <summary>Result of planning a zone: what roads and lots it would create. Used for previews and for real.</summary>
public sealed class ZonePlan
{
    public string Error;
    public readonly List<(Vector2 a, Vector2? ctrl, Vector2 b)> NewRoads = new();
    public readonly List<Vector2[]> Lots = new();
    public float RoadCost;
    public float SaleIncome;
    public int Homes, Jobs;
    /// <summary>Lots already there that would be bought up and cleared to make room (redevelopment).</summary>
    public readonly HashSet<int> Cleared = new();
    public float ClearCost;
}

/// <summary>
/// Zones are polygons drawn point to point. The generator adds access roads if the shape is deep,
/// splits every road frontage inside the shape into lots facing the kerb, and fits a building to each.
/// </summary>
public sealed partial class ZoneManager
{
    public readonly List<Zone> Zones = new();
    public readonly List<Lot> Lots = new();
    public readonly List<Building> Buildings = new();
    public int Version;

    readonly RoadNetwork _net;
    readonly Terrain _terrain;
    const float Cell = 32f;
    readonly Dictionary<long, List<int>> _lotGrid = new();

    /// <summary>Other things lots must keep clear of (the railway).</summary>
    public Func<Vector2, bool> Blocked;

    /// <summary>Does any part of this four-cornered lot lie on blocked ground? (Sampled every few metres.)</summary>
    bool HitsBlocked(Vector2[] q)
    {
        if (Blocked == null || _noRail()) return false;
        int nu = Math.Max(2, (int)(Vector2.Distance(q[0], q[1]) / 5) + 1), nv = Math.Max(2, (int)(Vector2.Distance(q[1], q[2]) / 5) + 1);
        for (int i = 0; i <= nu; i++)
        for (int j = 0; j <= nv; j++)
        {
            float u = i / (float)nu, v = j / (float)nv;
            var a = Vector2.Lerp(q[0], q[1], u); var b = Vector2.Lerp(q[3], q[2], u);
            if (Blocked(Vector2.Lerp(a, b, v))) return true;
        }
        return false;
    }

    /// <summary>Quick way out for the usual case of nothing to keep clear of.</summary>
    public Func<bool> NothingBlocked;
    bool _noRail() => NothingBlocked != null && NothingBlocked();

    public ZoneManager(RoadNetwork net, Terrain terrain)
    {
        _net = net; _terrain = terrain;
        _net.SegmentSplit += OnSegmentSplit;
        _net.SegmentsMerged += OnSegmentsMerged;
    }

    // ---------------------------------------------------------------- planning

    public ZonePlan Plan(IReadOnlyList<Vector2> poly, ZoneType type, Style style, Tenure tenure, ZoneLayout layout = ZoneLayout.Classic, bool replace = false)
    {
        var plan = new ZonePlan();
        var info = StyleInfo.Get(style);
        if (info.Zone != type) { plan.Error = "That style doesn't fit this zone type"; return plan; }
        if (poly.Count < 3) { plan.Error = "Add at least 3 points"; return plan; }
        if (Geo.PolygonSelfIntersects(poly)) { plan.Error = "The outline crosses itself"; return plan; }
        float area = MathF.Abs(Geo.SignedArea(poly));
        if (area < 300) { plan.Error = "Zone is too small"; return plan; }
        if (area > 400_000) { plan.Error = "Zone is too big (max 40 ha)"; return plan; }

        // existing roads touching the zone
        var frontage = FrontageSegments(poly);
        if (frontage.Count == 0) { plan.Error = "Zone must touch a road"; return plan; }

        // access roads if the shape is deep
        if (layout == ZoneLayout.Classic) PlanInternalRoads(poly, info, type, plan, frontage);
        else PlanLayout(poly, info, type, plan, frontage, layout, replace);

        // lots along existing roads, then along planned ones
        var taken = new List<Vector2[]>();
        var planned = layout == ZoneLayout.Classic || plan.NewRoads.Count == 0 ? null : plan.NewRoads;
        foreach (var segId in frontage)
        {
            var s = _net.Segments[segId];
            PlaceAlong(s.Center, s.HalfWidthWithPavement, poly, info, taken, s.TrimA + 4, s.Length - s.TrimB - 4, planned, replace ? plan.Cleared : null);
        }
        int roadType = InternalType(type);
        float hw = RoadType.Get(roadType).HalfWidthWithPavement;
        foreach (var (a, c, b) in plan.NewRoads)
            plan.RoadCost += (c.HasValue ? CubicBezier.Quadratic(a, c.Value, b) : CubicBezier.Line(a, b)).ApproxLength() * RoadType.Get(roadType).CostPerMetre;
        if (layout == ZoneLayout.Classic)
            foreach (var (a, c, b) in plan.NewRoads)
            {
                var pl = (c.HasValue ? CubicBezier.Quadratic(a, c.Value, b) : CubicBezier.Line(a, b)).Flatten(2f);
                PlaceAlong(pl, hw, poly, info, taken, 14, pl.Length - 6, plan.NewRoads, null);
            }
        else
            foreach (var (line, ta, tb) in PlannedPieces(plan, hw))
                PlaceAlong(line, hw, poly, info, taken, ta, line.Length - tb, plan.NewRoads, replace ? plan.Cleared : null);
        Total(plan, taken, info, type, tenure);
        return plan;
    }

    void Total(ZonePlan plan, List<Vector2[]> taken, StyleInfo info, ZoneType type, Tenure tenure)
    {
        plan.Lots.AddRange(taken);
        int homesPer = HomesPerLot(info), jobsPer = JobsPerLot(info);
        plan.Homes = taken.Count * homesPer;
        plan.Jobs = taken.Count * jobsPer;
        plan.SaleIncome = tenure == Tenure.Private || type != ZoneType.Residential ? taken.Count * info.SalePrice : 0;
        if (taken.Count == 0 && plan.Error == null) plan.Error = "No room for any lots here";
    }

    // ---------------------------------------------------------------- lots straight along a road

    /// <summary>Lots down one or both sides of existing roads, with nothing to draw. sides: 1 left, 2 right, 3 both.</summary>
    public ZonePlan PlanAlong(IReadOnlyList<int> segs, int sides, Style style, Tenure tenure, bool replace = false)
    {
        var plan = new ZonePlan();
        var info = StyleInfo.Get(style);
        var taken = new List<Vector2[]>();
        foreach (var id in segs)
        {
            var s = _net.Segments[id];
            if (!s.Alive || RoadType.IsRing(s.Type)) continue;
            PlaceAlong(s.Center, s.HalfWidthWithPavement, null, info, taken, s.TrimA + 4, s.Length - s.TrimB - 4, null, replace ? plan.Cleared : null, sides);
        }
        Total(plan, taken, info, info.Zone, tenure);
        return plan;
    }

    public Zone CreateAlong(IReadOnlyList<int> segs, int sides, Style style, Tenure tenure, int day)
    {
        var info = StyleInfo.Get(style);
        var zone = NewZone(info.Zone, style, tenure, Array.Empty<Vector2>(), day);
        LayLots(zone, info, null, segs, sides);
        var pts = zone.Lots.SelectMany(l => Lots[l].Corners).ToList();
        zone.Polygon = pts.Count == 0 ? Array.Empty<Vector2>() : new[] { new Vector2(pts.Min(p => p.X), pts.Min(p => p.Y)), new(pts.Max(p => p.X), pts.Min(p => p.Y)), new(pts.Max(p => p.X), pts.Max(p => p.Y)), new(pts.Min(p => p.X), pts.Max(p => p.Y)) };
        return zone;
    }

    List<int> FrontageSegments(IReadOnlyList<Vector2> poly)
    {
        var result = new List<int>();
        var bbMin = new Vector2(poly.Min(p => p.X), poly.Min(p => p.Y)) - new Vector2(20);
        var bbMax = new Vector2(poly.Max(p => p.X), poly.Max(p => p.Y)) + new Vector2(20);
        var centre = (bbMin + bbMax) * 0.5f;
        float r = Vector2.Distance(bbMin, bbMax) * 0.5f;
        foreach (var id in _net.QueryPoint(centre, r))
        {
            var s = _net.Segments[id];
            if (RoadType.IsRing(s.Type)) continue;
            bool touches = false;
            foreach (var p in s.Center.P)
                if (Geo.PointInPolygon(p, poly) || Geo.DistToPolygonEdge(p, poly) < s.HalfWidthWithPavement + 6) { touches = true; break; }
            if (touches) result.Add(id);
        }
        return result;
    }

    void PlanInternalRoads(IReadOnlyList<Vector2> poly, StyleInfo info, ZoneType type, ZonePlan plan, List<int> frontage)
    {
        float reach = info.LotDepth * 2 + 14;
        // sample the interior: how far is the farthest spot from a road?
        var c = Geo.Centroid(poly);
        float far = 0;
        var bbMin = new Vector2(poly.Min(p => p.X), poly.Min(p => p.Y));
        var bbMax = new Vector2(poly.Max(p => p.X), poly.Max(p => p.Y));
        for (float y = bbMin.Y; y <= bbMax.Y; y += 8)
        for (float x = bbMin.X; x <= bbMax.X; x += 8)
        {
            var p = new Vector2(x, y);
            if (!Geo.PointInPolygon(p, poly)) continue;
            float d = DistToRoads(p, frontage);
            far = MathF.Max(far, d);
        }
        if (far <= reach) return;

        // spine: from the nearest road point toward the centre, across the zone
        int bestSeg = -1; float bestD = float.MaxValue; Vector2 start = default;
        foreach (var id in frontage)
        {
            var s = _net.Segments[id];
            float d = s.Center.Closest(c, out float sAlong);
            float lo = s.TrimA + 12, hi = s.Length - s.TrimB - 12;
            if (hi <= lo) continue;
            sAlong = Math.Clamp(sAlong, lo, hi);
            if (d < bestD) { bestD = d; bestSeg = id; start = s.Center.PointAt(sAlong); }
        }
        if (bestSeg < 0) return;
        var dir = Geo.Norm(c - start);
        float exit = RayExit(start + dir * 2, dir, poly);
        if (float.IsInfinity(exit)) return;
        float len = exit - info.LotDepth - 4;
        if (len < 30) return;
        var end = start + dir * (2 + len);
        plan.NewRoads.Add((start, null, end));

        // branches if the zone is wide across the spine
        var side = Geo.Left(dir);
        float spineLen = len;
        int branches = spineLen > reach * 1.6f ? 2 : 1;
        for (int k = 1; k <= branches; k++)
        {
            var at = start + dir * (2 + spineLen * k / (branches + 1));
            foreach (var sgn in new[] { 1f, -1f })
            {
                var bd = side * sgn;
                float ex = RayExit(at + bd * 2, bd, poly);
                if (float.IsInfinity(ex)) continue;
                float bl = ex - info.LotDepth - 4;
                if (bl < reach * 0.8f) continue;
                plan.NewRoads.Add((at, null, at + bd * (2 + bl)));
            }
        }
    }

    float DistToRoads(Vector2 p, List<int> segs)
    {
        float best = float.MaxValue;
        foreach (var id in segs) best = MathF.Min(best, _net.Segments[id].Center.Closest(p, out _));
        return best;
    }

    /// <summary>Distance along a ray to where it finally leaves the polygon (the far side).</summary>
    static float RayExit(Vector2 o, Vector2 d, IReadOnlyList<Vector2> poly)
    {
        float best = float.NegativeInfinity;
        var far = o + d * 5000;
        for (int i = 0; i < poly.Count; i++)
            if (Geo.SegmentIntersect(o, far, poly[i], poly[(i + 1) % poly.Count], out float t, out _))
                best = MathF.Max(best, t * 5000);
        return float.IsNegativeInfinity(best) ? float.PositiveInfinity : best;
    }

    void PlaceAlong(Polyline road, float halfWidth, IReadOnlyList<Vector2> poly, StyleInfo info, List<Vector2[]> taken,
                    float sStart, float sEnd, List<(Vector2, Vector2?, Vector2)> plannedRoads, HashSet<int> cleared = null, int sides = 3)
    {
        float w = info.LotWidth, depth = info.LotDepth;
        foreach (int side in new[] { 1, -1 })
        {
            if ((sides & (side > 0 ? 1 : 2)) == 0) continue;
            float s = MathF.Max(sStart, 2);
            while (s + w <= sEnd)
            {
                var a0 = road.PointAt(s); var a1 = road.PointAt(s + w);
                var n0 = Geo.Left(road.DirAt(s)) * side;
                var n1 = Geo.Left(road.DirAt(s + w)) * side;
                float off = halfWidth + 0.4f;
                Vector2 fl = a0 + n0 * off, fr = a1 + n1 * off, br = fr + n1 * depth, bl = fl + n0 * depth;
                // keep corners in consistent order: front-left, front-right as seen from the road
                var quad = side > 0 ? new[] { fr, fl, bl, br } : new[] { fl, fr, br, bl };
                if (LotFits(quad, poly, taken, plannedRoads, road, cleared))
                {
                    taken.Add(quad);
                    s += w;
                }
                else s += 1.5f;
            }
        }
    }

    bool LotFits(Vector2[] q, IReadOnlyList<Vector2> poly, List<Vector2[]> taken, List<(Vector2, Vector2?, Vector2)> plannedRoads, Polyline ownRoad, HashSet<int> cleared = null)
    {
        var centre = (q[0] + q[1] + q[2] + q[3]) * 0.25f;
        foreach (var p in q) if (poly != null && !Geo.PointInPolygon(p, poly) || !_terrain.InBounds(p, 2)) return false;
        if (poly != null && !Geo.PointInPolygon(centre, poly)) return false;
        var backMid = (q[2] + q[3]) * 0.5f;
        foreach (var p in new[] { centre, backMid, q[2], q[3] })
        {
            if (_terrain.IsWater(p)) return false;
            if (_net.NearRoad(p, 0.3f)) return false;
        }
        if (_terrain.Slope(centre) > 0.2f) return false;
        if (HitsBlocked(q)) return false;
        if (plannedRoads != null)
            foreach (var (a, c, b) in plannedRoads)
            {
                var pl = (c.HasValue ? CubicBezier.Quadratic(a, c.Value, b) : CubicBezier.Line(a, b)).Flatten(3f);
                if (ReferenceEquals(pl, ownRoad)) continue;
                foreach (var p in ownRoad.T == null ? new[] { centre, backMid, q[2], q[3] } : new[] { centre, backMid, q[2], q[3], (q[0] + q[3]) * 0.5f, (q[1] + q[2]) * 0.5f })
                    if (pl.Closest(p, out _) < RoadType.Get(RoadType.Close).HalfWidthWithPavement + 0.5f) return false;
            }
        foreach (var t in taken) if (Geo.PolygonsOverlap(q, t)) return false;
        List<int> gone = null;
        foreach (var id in LotsNear(centre, 40))
        {
            if (cleared != null && cleared.Contains(id) || !Geo.PolygonsOverlap(q, Lots[id].Corners)) continue;
            int b = Lots[id].Building;
            if (cleared == null || b >= 0 && Buildings[b].IsService) return false;
            (gone ??= new List<int>()).Add(id);
        }
        if (gone != null) foreach (var id in gone) cleared.Add(id);
        return true;
    }

    // ---------------------------------------------------------------- creating

    public static int HomesPerLot(StyleInfo i) => i.Style switch
    {
        Style.Flats or Style.Tower => (int)(i.LotWidth * i.HouseDepth * i.Floors / 75f),
        Style.Shops => 1,
        _ when i.Zone == ZoneType.Residential => 1,
        _ => 0,
    };

    public static int JobsPerLot(StyleInfo i) => i.Style switch
    {
        Style.Shops => 6,
        Style.Offices or Style.OfficeTower => (int)(i.LotWidth * i.HouseDepth * i.Floors / 16f),
        Style.Factory => (int)(i.LotWidth * i.HouseDepth / 14f),
        Style.Warehouse => (int)(i.LotWidth * i.HouseDepth / 24f),
        _ => 0,
    };

    /// <summary>Creates lots and planned buildings along the given (already built) roads.</summary>
    public Zone Create(IReadOnlyList<Vector2> poly, ZoneType type, Style style, Tenure tenure, int day)
    {
        var info = StyleInfo.Get(style);
        var zone = NewZone(type, style, tenure, poly.ToArray(), day);
        LayLots(zone, info, poly, FrontageSegments(poly), 3);
        return zone;
    }

    Zone NewZone(ZoneType type, Style style, Tenure tenure, Vector2[] poly, int day)
    {
        var zone = new Zone { Id = Zones.Count, Type = type, Style = style, Tenure = type == ZoneType.Residential ? tenure : Tenure.Private, Polygon = poly, CreatedDay = day };
        Zones.Add(zone);
        return zone;
    }

    void LayLots(Zone zone, StyleInfo info, IReadOnlyList<Vector2> poly, IReadOnlyList<int> frontage, int sides)
    {
        var taken = new List<Vector2[]>();
        foreach (var segId in frontage)
        {
            var s = _net.Segments[segId];
            int before = taken.Count;
            PlaceAlong(s.Center, s.HalfWidthWithPavement, poly, info, taken, s.TrimA + 4, s.Length - s.TrimB - 4, null, null, sides);
            for (int i = before; i < taken.Count; i++) AddLot(zone, taken[i], segId, i - before, info);
        }
        zone.SaleIncome = zone.Tenure == Tenure.Private ? zone.Lots.Count * info.SalePrice : 0;
        Version++;
    }

    void AddLot(Zone zone, Vector2[] q, int segId, int index, StyleInfo info)
    {
        var s = _net.Segments[segId];
        var front = (q[0] + q[1]) * 0.5f;
        s.Center.Closest(front, out float cs);
        float ground = s.HeightAtS(cs) + 0.05f;
        var lot = new Lot { Id = Lots.Count, Zone = zone.Id, Corners = q, Seg = segId, CentreS = cs, Ground = ground, Index = index };
        Lots.Add(lot);
        zone.Lots.Add(lot.Id);
        IndexLot(lot);
        _terrain.FlattenPolygon(q, ground - 0.05f, 3f);

        // fit the building
        float u0 = 0, u1 = 1;
        switch (info.Style)
        {
            case Style.Semi: if (index % 2 == 0) { u0 = 0.3f; u1 = 1f; } else { u0 = 0f; u1 = 0.7f; } break;
            case Style.Detached: u0 = 0.08f; u1 = 0.66f; break;
            case Style.Flats or Style.Offices or Style.Tower or Style.OfficeTower: u0 = 0.1f; u1 = 0.9f; break;
            case Style.Factory or Style.Warehouse: u0 = 0.08f; u1 = 0.92f; break;
        }
        float d = lot.Depth;
        float v0 = info.Setback / d, v1 = MathF.Min(0.95f, (info.Setback + info.HouseDepth) / d);
        var fp = new[] { lot.At(u0, v0), lot.At(u1, v0), lot.At(u1, v1), lot.At(u0, v1) };
        var b = new Building
        {
            Id = Buildings.Count, Lot = lot.Id, Zone = zone.Id, Style = info.Style, Tenure = zone.Tenure,
            State = BuildState.Planned, Footprint = fp, Ground = ground, Floors = info.Floors,
            Homes = HomesPerLot(info), Jobs = JobsPerLot(info), MinEdu = info.MinEdu,
            Seed = Rng.Hash(lot.Id, 77), Seg = segId, CentreS = cs,
        };
        Buildings.Add(b);
        lot.Building = b.Id;
    }

    // ---------------------------------------------------------------- service buildings

    /// <summary>
    /// Finds room for a service building of the given size facing the nearest road to p.
    /// Returns the lot corners (front-left, front-right, back-right, back-left) or null with a reason.
    /// </summary>
    public Vector2[] FitServiceLot(Vector2 p, float width, float depth, out int segId, out float centreS, out string error)
    {
        error = null; centreS = 0;
        segId = -1;
        int best = -1; float bd = float.MaxValue; float bs = 0;
        foreach (var id in _net.QueryPoint(p, 90))
        {
            var s = _net.Segments[id];
            if (RoadType.IsRing(s.Type)) continue;
            float d = s.Center.Closest(p, out float sd);
            if (d < bd) { bd = d; best = id; bs = sd; }
        }
        if (best < 0 || bd > 90) { error = "Must be next to a road"; return null; }
        segId = best;
        var seg = _net.Segments[best];
        float lo = seg.TrimA + width * 0.5f + 2, hi = seg.Length - seg.TrimB - width * 0.5f - 2;
        if (hi < lo) { error = "This road is too short for it"; return null; }
        bs = Math.Clamp(bs, lo, hi);
        var at = seg.Center.PointAt(bs);
        var dir = seg.Center.DirAt(bs);
        var left = Geo.Left(dir);
        float side = Vector2.Dot(p - at, left) >= 0 ? 1 : -1;
        var n = left * side;
        var front = at + n * (seg.HalfWidthWithPavement + 0.5f);
        Vector2 fl = front - dir * width * 0.5f, fr = front + dir * width * 0.5f;
        var q = side > 0 ? new[] { fr, fl, fl + n * depth, fr + n * depth } : new[] { fl, fr, fr + n * depth, fl + n * depth };
        var centre = (q[0] + q[1] + q[2] + q[3]) * 0.25f;
        foreach (var c in q) if (!_terrain.InBounds(c, 2)) { error = "Too close to the map edge"; return null; }
        foreach (var c in new[] { centre, q[2], q[3], (q[2] + q[3]) * 0.5f })
        {
            if (_terrain.IsWater(c)) { error = "Can't build on water"; return null; }
            if (_net.NearRoad(c, 0.3f)) { error = "A road is in the way"; return null; }
        }
        if (HitsBlocked(q)) { error = "The railway is in the way"; return null; }
        foreach (var id in LotsNear(centre, MathF.Max(width, depth) + 40))
            if (Geo.PolygonsOverlap(q, Lots[id].Corners)) { error = "Something is already built there"; return null; }
        centreS = bs;
        return q;
    }

    public Building AddServiceLot(Vector2[] q, int segId, float centreS, Services.ServiceType type, float floors, int jobs, int minEdu, bool built)
    {
        var s = _net.Segments[segId];
        float ground = s.HeightAtS(centreS) + 0.05f;
        var lot = new Lot { Id = Lots.Count, Zone = -1, Corners = q, Seg = segId, CentreS = centreS, Ground = ground };
        Lots.Add(lot);
        IndexLot(lot);
        _terrain.FlattenPolygon(q, ground - 0.05f, 4f);
        var fp = new[] { lot.At(0.08f, 0.1f), lot.At(0.92f, 0.1f), lot.At(0.92f, 0.9f), lot.At(0.08f, 0.9f) };
        var b = new Building
        {
            Id = Buildings.Count, Lot = lot.Id, Zone = -1, Style = Style.Service, Tenure = Tenure.Social,
            State = built ? BuildState.Built : BuildState.Building, Progress = built ? 1 : 0, Footprint = fp, Ground = ground,
            Floors = (int)floors, Jobs = jobs, MinEdu = minEdu, Seed = Rng.Hash(lot.Id, 91), Seg = segId, CentreS = centreS, Service = type,
        };
        Buildings.Add(b);
        lot.Building = b.Id;
        Version++;
        return b;
    }

    // ---------------------------------------------------------------- spatial index for lots

    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;

    void IndexLot(Lot lot)
    {
        var c = lot.Centre;
        long k = Key((int)MathF.Floor(c.X / Cell), (int)MathF.Floor(c.Y / Cell));
        if (!_lotGrid.TryGetValue(k, out var l)) _lotGrid[k] = l = new List<int>();
        l.Add(lot.Id);
    }

    public IEnumerable<int> LotsNear(Vector2 p, float r)
    {
        int x0 = (int)MathF.Floor((p.X - r) / Cell), x1 = (int)MathF.Floor((p.X + r) / Cell);
        int y0 = (int)MathF.Floor((p.Y - r) / Cell), y1 = (int)MathF.Floor((p.Y + r) / Cell);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            if (_lotGrid.TryGetValue(Key(x, y), out var l))
                foreach (var id in l) if (Lots[id].Alive) yield return id;
    }

    public int BuildingAt(Vector2 p)
    {
        foreach (var id in LotsNear(p, 50))
        {
            var lot = Lots[id];
            if (lot.Building >= 0 && Geo.PointInPolygon(p, lot.Corners)) return lot.Building;
        }
        return -1;
    }

    public void RebuildIndex()
    {
        _lotGrid.Clear();
        foreach (var l in Lots) if (l.Alive) IndexLot(l);
    }

    // ---------------------------------------------------------------- keeping lots attached to roads

    void OnSegmentSplit(int oldSeg, int s1, int s2, float tSplit)
    {
        var old = _net.Segments[oldSeg];
        var a = _net.Segments[s1]; var b = _net.Segments[s2];
        foreach (var lot in Lots)
        {
            if (!lot.Alive || lot.Seg != oldSeg) continue;
            float t = old.Center.TAt(lot.CentreS);
            if (t <= tSplit) { lot.Seg = s1; lot.CentreS = a.Center.SAtT(t / tSplit); }
            else { lot.Seg = s2; lot.CentreS = b.Center.SAtT((t - tSplit) / (1 - tSplit)); }
            if (lot.Building >= 0) { Buildings[lot.Building].Seg = lot.Seg; Buildings[lot.Building].CentreS = lot.CentreS; }
        }
    }

    /// <summary>Two pieces of road became one again: their lots move over.</summary>
    void OnSegmentsMerged(int s1, int s2, int merged)
    {
        var m = _net.Segments[merged];
        foreach (var lot in Lots)
        {
            if (!lot.Alive || lot.Seg != s1 && lot.Seg != s2) continue;
            m.Center.Closest(lot.FrontMid, out float s);
            lot.Seg = merged; lot.CentreS = s;
            if (lot.Building >= 0) { Buildings[lot.Building].Seg = merged; Buildings[lot.Building].CentreS = s; }
        }
        Version++;
    }

    /// <summary>Lots that a new road runs through, or whose road was removed.</summary>
    public List<int> LotsInConflict()
    {
        var bad = new List<int>();
        foreach (var lot in Lots)
        {
            if (!lot.Alive) continue;
            if (!_net.Segments[lot.Seg].Alive) { bad.Add(lot.Id); continue; }
            var c = lot.Centre;
            if (_net.NearRoad(c, 0) || _net.NearRoad((lot.Corners[2] + lot.Corners[3]) * 0.5f, -0.5f)) bad.Add(lot.Id);
        }
        return bad;
    }

    public void KillLot(int lotId)
    {
        var lot = Lots[lotId];
        if (!lot.Alive) return;
        lot.Alive = false;
        if (lot.Building >= 0) Buildings[lot.Building].Alive = false;
        if (lot.Zone >= 0)
        {
            Zones[lot.Zone].Lots.Remove(lotId);
            if (Zones[lot.Zone].Lots.Count == 0) Zones[lot.Zone].Alive = false;
        }
        RebuildIndex();
        Version++;
    }
}
