using System.Numerics;
using Millbrook.Core;
using Millbrook.Rail;
using Millbrook.Transport;

namespace Millbrook;

/// <summary>
/// Adds a railway to a built town with the same commands the player uses: a main line right across
/// the map (edge to edge, so it joins the rest of the country), a branch off it, stations where the
/// most people live and work, a depot, and two train lines. The route is found by trying gentle
/// curves between the buildings and keeping the one that passes closest to the most people.
/// </summary>
public static class DemoRail
{
    public sealed class Result
    {
        public Line MainLine, Local;
        public readonly List<Station> MainStations = new(), BranchStations = new();
        public RailDepot Depot;
        public float MainMetres, BranchMetres;
        public int Crossings;
        public string Problem;
    }

    static CubicBezier S(Vector2 a, Vector2 b, bool horiz)
    {
        var d = horiz ? new Vector2((b.X - a.X) / 3, 0) : new Vector2(0, (b.Y - a.Y) / 3);
        return new CubicBezier(a, a + d, b - d, b);
    }

    public static Result Build(City city)
    {
        var res = new Result();
        bool free = city.Settings.FreeBuilding;
        city.Settings.FreeBuilding = true;
        try { Lay(city, res); }
        finally { city.Settings.FreeBuilding = free; }
        return res;
    }

    static void Lay(City city, Result res)
    {
        var net = city.Rail.Net;
        float size = city.Terrain.Size;
        var weights = new List<(Vector2 p, float w)>();
        foreach (var b in city.Zones.Buildings) if (b.Alive) weights.Add((b.Centre, b.Households.Count * 2.3f + b.Jobs));
        float Near(Vector2 p, float r) { float t = 0; foreach (var (q, w) in weights) if (Vector2.DistanceSquared(p, q) < r * r) t += w; return t; }
        var covered = new bool[weights.Count];
        float Score(IEnumerable<CubicBezier> curves, bool mark = false)
        {
            var pl = new List<Vector2>();
            foreach (var c in curves) for (float t = 0; t <= 1.001f; t += 0.1f) pl.Add(c.Eval(t));
            float total = 0;
            for (int i = 0; i < weights.Count; i++)
            {
                if (covered[i]) continue;
                var (p, w) = weights[i];
                foreach (var q in pl) if (Vector2.DistanceSquared(p, q) < 450 * 450) { total += w; if (mark) covered[i] = true; break; }
            }
            return total;
        }

        // ---- the main line: west edge to east edge through four gentle S-curves, the best-serving route
        // (tried west to east first, then north to south, and with finer steps if the town is in the way)
        float[] cols = { 4, size * 0.25f, size * 0.5f, size * 0.75f, size - 4 };
        bool vert = false;
        Vector2 T(Vector2 v) => vert ? new Vector2(v.Y, v.X) : v;
        CubicBezier MainLeg(int k, int y0, int y1) => S(T(new(cols[k], y0)), T(new(cols[k + 1], y1)), !vert);
        (float score, int[] ys)? Search(int startStep, int reach, int step)
        {
            var layer = new Dictionary<int, (float score, int[] ys)>();
            for (int y0 = 120; y0 <= size - 120; y0 += startStep) layer[y0] = (0, new[] { y0 });
            for (int k = 0; k < 4; k++)
            {
                var next = new Dictionary<int, (float score, int[] ys)>();
                foreach (var (y0, (score, ys)) in layer)
                    for (int dy = -reach; dy <= reach; dy += step)
                    {
                        int ny = y0 + dy;
                        if (ny < 120 || ny > size - 120) continue;
                        var leg = MainLeg(k, y0, ny);
                        if (net.CheckTrack(leg) != null) continue;
                        float sc = score + Score(new[] { leg });
                        if (!next.TryGetValue(ny, out var cur) || sc > cur.score) next[ny] = (sc, ys.Append(ny).ToArray());
                    }
                layer = next;
            }
            if (layer.Count == 0) return null;
            return layer.Values.OrderByDescending(v => v.score).First();
        }
        (float score, int[] ys)? found = null; bool foundVert = false;
        foreach (var (startStep, reach, step) in new[] { (20, 200, 40), (10, 260, 20) })
        {
            foreach (bool v in new[] { false, true })
            {
                vert = v;
                var r = Search(startStep, reach, step);
                if (r != null && (found == null || r.Value.score > found.Value.score * (v ? 1.15f : 1f))) { found = r; foundVert = v; }
            }
            if (found != null) break;
        }
        if (found == null) { res.Problem = "No clear route for a main line"; return; }
        vert = foundVert;
        var best = found.Value.ys;
        var mainTracks = new List<int>();
        for (int i = 0; i < 4; i++)
        {
            var leg = MainLeg(i, best[i], best[i + 1]);
            var t = city.BuildTrackCurve(leg);
            if (t == null) { res.Problem = $"Main line: {city.LastMessage}"; return; }
            Score(new[] { leg }, mark: true);
            mainTracks.Add(t.Id); res.MainMetres += t.Length;
        }

        // ---- a branch: leaves the main line at one of its junction points, turns north or south, and runs to a terminus.
        // Heading west out of the junction it carries on from the track to the east (so its trains run to the east), and the other way round.
        var branchTracks = new List<int>();
        float bScore = 0; CubicBezier[] bBest = null; Vector2 J = default; int bHeading = 0;
        foreach (int j in new[] { 1, 2, 3 })
        foreach (int heading in new[] { -1, 1 })
        foreach (int sign in new[] { 1, -1 })
        for (float dx = 150; dx <= 250; dx += 50)
        for (float dy = 150; dy <= 270; dy += 40)
        {
            var from = new Vector2(cols[j], best[j]);
            var end = new Vector2(from.X + dx * heading, from.Y + dy * sign);
            var turn = new CubicBezier(T(from), T(from + new Vector2(dx * 0.55f * heading, 0)), T(end - new Vector2(0, dy * 0.55f * sign)), T(end));
            if (end.Y < 150 || end.Y > size - 150 || net.CheckTrack(turn) != null) continue;
            for (int x1 = -200; x1 <= 200; x1 += 40)
            {
                var mid = new Vector2(end.X + x1, end.Y + 480 * sign);
                if (mid.Y < 100 || mid.Y > size - 100 || mid.X < 100 || mid.X > size - 100) continue;
                var leg1 = S(T(end), T(mid), vert);
                if (net.CheckTrack(leg1) != null) continue;
                float sc1 = Score(new[] { turn, leg1 });
                if (sc1 > bScore) { bScore = sc1; bBest = new[] { turn, leg1 }; J = T(from); bHeading = heading; }
                for (int x2 = -200; x2 <= 200; x2 += 40)
                {
                    var far = new Vector2(mid.X + x2, Math.Clamp(mid.Y + 420 * sign, 90, size - 90));
                    if (MathF.Abs(far.Y - mid.Y) < 250 || far.X < 100 || far.X > size - 100) continue;
                    var leg2 = S(T(mid), T(far), vert);
                    if (net.CheckTrack(leg2) != null) continue;
                    float sc2 = Score(new[] { turn, leg1, leg2 });
                    if (sc2 > bScore) { bScore = sc2; bBest = new[] { turn, leg1, leg2 }; J = T(from); bHeading = heading; }
                }
            }
        }
        if (bBest != null)
            foreach (var curve in bBest)
            {
                var t = city.BuildTrackCurve(curve);
                if (t == null) break;
                branchTracks.Add(t.Id); res.BranchMetres += t.Length;
            }

        // ---- stations where the most people are within a short walk
        List<Station> Stations(List<int> tracks, int want, List<Station> others)
        {
            var cands = new List<(float score, Vector2 click)>();
            foreach (int id in tracks)
            {
                var t = net.Tracks[id];
                for (float s = RailNetwork.EndMargin; s <= t.Length - RailNetwork.EndMargin; s += 20)
                {
                    var p = t.Center.PointAt(s);
                    int seg = city.Roads.NearestSegment(p, 170, out float rs);
                    if (seg < 0) continue;
                    var road = city.Roads.Segments[seg].Center.PointAt(rs);
                    var toRoad = Geo.Norm(road - p);
                    cands.Add((Near(p, 420), p + toRoad * 12));
                    cands.Add((Near(p, 420) * 0.98f, p - toRoad * 12));
                }
            }
            var made = new List<Station>();
            foreach (var (score, click) in cands.OrderByDescending(c => c.score))
            {
                if (made.Count >= want || score <= 0) break;
                if (made.Concat(others).Any(o => Vector2.Distance(o.Pos, click) < 380)) continue;
                var st = city.BuildStation(click);
                if (st != null) made.Add(st);
            }
            return made;
        }
        res.MainStations.AddRange(Stations(mainTracks, 5, new()));
        res.BranchStations.AddRange(Stations(branchTracks, 3, res.MainStations));

        // ---- the depot: on the main line, out of the way
        // (the branch is the fallback: its trains reach the main line by changing ends at a station)
        foreach (var tracks in new[] { mainTracks, branchTracks })
        {
            var spots = new List<(float score, Vector2 click)>();
            foreach (int id in tracks)
            {
                var t = net.Tracks[id];
                for (float s = RailNetwork.EndMargin; s <= t.Length - RailNetwork.EndMargin; s += 20)
                {
                    var p = t.Center.PointAt(s);
                    if (res.MainStations.Concat(res.BranchStations).Any(o => Vector2.Distance(o.Pos, p) < 240)) continue;
                    var left = Geo.Left(t.Center.DirAt(s));
                    foreach (var click in new[] { p + left * 20, p - left * 20 })
                        if (net.NearestTrack(click, 50, out _) == id) spots.Add((Near(p, 300), click));
                }
            }
            foreach (var (_, click) in spots.OrderBy(c => c.score))
            {
                res.Depot = city.BuildTrainDepot(click);
                if (res.Depot != null) break;
            }
            if (res.Depot != null) break;
        }
        res.Crossings = net.Tracks.Where(t => t.Alive).Sum(t => t.Crossings.Count);
        if (res.MainStations.Count == 0) { res.Problem = "No room for a station on the main line"; return; }
        if (res.Depot == null) { res.Problem = "No room for a depot"; return; }

        // ---- train lines: the main line from edge to edge, and a local service off the branch
        city.Transit.RebuildNow();
        var west = city.PortalStopNear(T(new Vector2(cols[0], best[0])));
        var east = city.PortalStopNear(T(new Vector2(cols[4], best[4])));
        var inOrder = res.MainStations.OrderBy(s => T(s.Pos).X).ToList();
        var stops = inOrder.Select(s => s.Stop).ToList();
        if (west >= 0) stops.Insert(0, west);
        if (east >= 0) stops.Add(east);
        if (stops.Count >= 2)
        {
            res.MainLine = city.CreateLine(TransitMode.Train, stops);
            if (res.MainLine != null) { res.MainLine.Name = "Main line"; res.MainLine.Vehicles = 4; res.MainLine.Headway = new float[] { 12, 15, 20, 30 }; city.Transit.MarkDirty(res.MainLine); }
        }
        if (res.BranchStations.Count > 0)
        {
            // from the end of the branch, through the junction, and on along the main line the way the junction faces
            var branch = res.BranchStations.OrderByDescending(s => Vector2.Distance(s.Pos, J)).Select(s => s.Stop).ToList();
            branch.AddRange(inOrder.Where(s => (T(s.Pos).X - T(J).X) * -bHeading > 60).OrderBy(s => MathF.Abs(T(s.Pos).X - T(J).X)).Select(s => s.Stop));
            // and off the map that way too, so its trains don't stand at a main-line platform while they change ends
            int beyond = bHeading < 0 ? east : west;
            if (beyond >= 0) branch.Add(beyond);
            if (branch.Count >= 2)
            {
                res.Local = city.CreateLine(TransitMode.Train, branch);
                if (res.Local != null) { res.Local.Name = "Branch"; res.Local.Vehicles = 3; res.Local.Cars = 3; res.Local.Fare = 2.4f; res.Local.Headway = new float[] { 10, 15, 20, 30 }; city.Transit.MarkDirty(res.Local); }
            }
        }
        city.Transit.RebuildNow();
    }
}
