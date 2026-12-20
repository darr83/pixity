using System.Numerics;
using Millbrook.Rail;

namespace Millbrook.Transport;

/// <summary>
/// Train lines. They share lines, timetables, fares, riders and the journey planner with buses and
/// trams, but the trains themselves run on the railway under block signalling instead of in traffic.
/// </summary>
public sealed partial class TransitSystem
{
    public const int SeatsPerCar = 100;
    int _railTopology = -1;

    int BuiltKey => _c.Roads.Version ^ (Version << 16) ^ (_c.Rail.Net.Version * 7919);

    static readonly string[] StationNames = { "Central", "Victoria", "Exchange", "North", "Riverside", "Parkway", "Moor Road", "Junction", "High Level", "Brookside", "Millgate", "Canal Street" };

    /// <summary>Every station has a stop people can walk to, and every main-line portal has one for the rest of the country.</summary>
    void SyncRailStops()
    {
        var rail = _c.Rail.Net;
        var roads = _c.Roads;
        foreach (var st in rail.Stations)
        {
            if (!st.Alive) { if (st.Stop >= 0 && Stops[st.Stop].Alive) RemoveStop(st.Stop); continue; }
            Stop stop;
            if (st.Stop < 0 || st.Stop >= Stops.Count || Stops[st.Stop].Station != st.Id)
            {
                stop = new Stop { Id = Stops.Count, Kind = StopKind.Station, Station = st.Id, Seg = -1 };
                Stops.Add(stop);
                st.Stop = stop.Id;
                if (string.IsNullOrEmpty(st.Name))
                {
                    var used = rail.Stations.Where(o => o.Alive && o.Id != st.Id).Select(o => o.Name).ToHashSet();
                    const string town = "Millbrook";
                    st.Name = StationNames.Select(n => $"{town} {n}").FirstOrDefault(n => !used.Contains(n)) ?? $"{town} Halt {st.Id + 1}";
                }
                Version++;
            }
            stop = Stops[st.Stop];
            stop.Name = st.Name; stop.Pos = st.Entrance;
            // the way in is from the nearest road
            if (stop.Seg < 0 || stop.Seg >= roads.Segments.Count || !roads.Segments[stop.Seg].Alive)
            {
                stop.Seg = roads.NearestSegment(st.Entrance, 220, out float s);
                stop.S = stop.Seg >= 0 ? s : 0;
            }
        }
        foreach (var n in rail.Nodes)
        {
            var have = Stops.FirstOrDefault(s => s.Alive && s.Portal == n.Id);
            if (n.Portal && have == null)
            {
                float size = _c.Terrain.Size;
                string dir = n.Pos.Y < RailNetwork.PortalMargin ? "north" : n.Pos.Y > size - RailNetwork.PortalMargin ? "south" : n.Pos.X < RailNetwork.PortalMargin ? "west" : "east";
                Stops.Add(new Stop { Id = Stops.Count, Kind = StopKind.Station, Portal = n.Id, Seg = -1, Pos = n.Pos, Name = $"Main line ({dir})" });
                Version++;
            }
            else if (!n.Portal && have != null) RemoveStop(have.Id);
        }
        if (_railTopology != rail.Topology)
        {
            _railTopology = rail.Topology;
            RecallTrains();
        }
    }

    /// <summary>The track was changed: trains come off and start again from the depot.</summary>
    void RecallTrains()
    {
        foreach (var v in Vehicles)
        {
            if (Lines[v.Line].Mode != TransitMode.Train) continue;
            foreach (var t in v.Riders.ToList()) { DropRider(t, false); GaveUp?.Invoke(t); }
            v.Riders.Clear(); v.In.Clear(); v.Out = 0;
            if (v.Train != null) { _c.Rail.Sim.Remove(v.Train); v.Train = null; }
            v.State = VehState.Depot; v.AtStop = -1;
        }
    }

    internal void OnTrainsRecalled()
    {
        foreach (var v in Vehicles) if (v.Train != null && !v.Train.Alive) v.Train = null;
        RecallTrains();
    }

    (int track, float s, int node) RailSpot(Stop st)
    {
        if (st.Portal >= 0) return (-1, 0, st.Portal);
        var x = _c.Rail.Net.Stations[st.Station];
        return (x.Track, x.S, -1);
    }

    /// <summary>The route along the track from one stop to the next, starting either way round at a station.</summary>
    int[] RailPath(Stop a, Stop b, out float length)
    {
        var net = _c.Rail.Net;
        var (tt, ts, tn) = RailSpot(b);
        length = 0;
        if (a.Portal >= 0)
        {
            var node = net.Nodes[a.Portal];
            if (!node.Alive || node.Tracks.Count != 1) return null;
            var tr = net.Tracks[node.Tracks[0]];
            return net.FindPath(RailNetwork.Dt(tr.Id, tr.A == node.Id ? 1 : -1), 0, tt, ts, tn, out length);
        }
        var sa = net.Stations[a.Station];
        int[] best = null; length = float.PositiveInfinity;
        foreach (int dir in new[] { 1, -1 })
        {
            int dt = RailNetwork.Dt(sa.Track, dir);
            var p = net.FindPath(dt, net.UOf(dt, sa.S), tt, ts, tn, out float len);
            if (p != null && len < length) { best = p; length = len; }
        }
        return best;
    }

    float EstimateRailLeg(Stop a, Stop b)
    {
        if ((a.Station < 0 && a.Portal < 0) || (b.Station < 0 && b.Portal < 0)) return -1;
        var path = RailPath(a, b, out float len);
        if (path == null) return -1;
        var net = _c.Rail.Net;
        // from a stand to a stand: speed up, run at the line speed, brake
        float v = MathF.Min(RailSim.MaxSpeed, path.Min(d => net.Tracks[d >> 1].MaxSpeed));
        float acc = RailSim.Accel, brk = RailSim.Brake;
        float ramps = v * v / (2 * acc) + v * v / (2 * brk);
        float run = len >= ramps ? len / v + v / (2 * acc) + v / (2 * brk) : MathF.Sqrt(2 * len * (1 / acc + 1 / brk));
        return run * 1.04f + 8;
    }

    string RailProblem(Line l)
    {
        var net = _c.Rail.Net;
        if (!net.Depots.Any(d => d.Alive)) return "Needs a train depot";
        int depot = NearestRailDepot(l);
        var first = Stops[l.Pattern[0][0]];
        var d = net.Depots[depot];
        var (tt, ts, tn) = RailSpot(first);
        foreach (int dir in new[] { 1, -1 })
        {
            int dt = RailNetwork.Dt(d.Track, dir);
            if (net.FindPath(dt, net.UOf(dt, d.S), tt, ts, tn, out _) != null) return null;
        }
        if (DepotVia(l, d, first) != null) return null;
        return $"No track from the depot to {first.Name}";
    }

    /// <summary>A station on the line the depot can reach, where a train can change ends to get to the start of the line.</summary>
    Stop DepotVia(Line l, RailDepot d, Stop term)
    {
        var net = _c.Rail.Net;
        foreach (int sid in l.Pattern[0])
        {
            var st = Stops[sid];
            if (st.Station < 0 || st.Id == term.Id || RailPath(st, term, out _) == null) continue;
            var x = net.Stations[st.Station];
            foreach (int dir in new[] { 1, -1 })
            {
                int dt = RailNetwork.Dt(d.Track, dir);
                if (net.FindPath(dt, net.UOf(dt, d.S), x.Track, x.S, -1, out _) != null) return st;
            }
        }
        return null;
    }

    int NearestRailDepot(Line l)
    {
        var first = l.Stops.Count > 0 ? Stops[l.Stops[0]].Pos : Vector2.Zero;
        return _c.Rail.Net.Depots.Where(d => d.Alive).OrderBy(d => Vector2.Distance(d.Pos, first)).Select(d => d.Id).DefaultIfEmpty(-1).First();
    }

    bool RailRoute(TransitVehicle v, Stop to, double departAt)
    {
        var (tt, ts, tn) = RailSpot(to);
        return _c.Rail.Sim.SetRoute(v.Train, tt, ts, tn, departAt, v.Train.Length / 2);
    }

    void RailSendToStart(TransitVehicle v, Line l, int pattern)
    {
        var net = _c.Rail.Net; var sim = _c.Rail.Sim;
        var term = Stops[l.Pattern[pattern][0]];
        v.Pattern = pattern; v.Index = 0;
        if (v.Train == null || !v.Train.Alive)
        {
            v.Train = null;
            if (v.Depot < 0 || v.Depot >= net.Depots.Count || !net.Depots[v.Depot].Alive) { v.Depot = NearestRailDepot(l); if (v.Depot < 0) return; }
            var d = net.Depots[v.Depot];
            var (tt, ts, tn) = RailSpot(term);
            float len = l.Cars * Train.CarLength;
            int bestDt = -1; float best = float.PositiveInfinity;
            foreach (int dir in new[] { 1, -1 })
            {
                int dt = RailNetwork.Dt(d.Track, dir);
                if (net.FindPath(dt, net.UOf(dt, d.S) + len / 2, tt, ts, tn, out float pl) != null && pl < best) { best = pl; bestDt = dt; }
            }
            Stop via = null;
            if (bestDt < 0)
            {
                // the depot faces the wrong way: run to a station on the line first and change ends there
                via = DepotVia(l, d, term);
                if (via == null) return;
                (tt, ts, tn) = RailSpot(via);
                foreach (int dir in new[] { 1, -1 })
                {
                    int dt = RailNetwork.Dt(d.Track, dir);
                    if (net.FindPath(dt, net.UOf(dt, d.S) + len / 2, tt, ts, tn, out float pl) != null && pl < best) { best = pl; bestDt = dt; }
                }
                if (bestDt < 0) return;
            }
            // out of the sidings on to the main line, when there is room
            v.Train = sim.Place(bestDt, net.UOf(bestDt, d.S) + len / 2, l.Cars, v.Id, l.Id, l.Color);
            if (v.Train == null) return;
            if (via != null)
            {
                if (!RailRoute(v, via, _c.Clock.Seconds)) { sim.Remove(v.Train); v.Train = null; return; }
                v.Via = true; v.State = VehState.Deadhead;
                return;
            }
        }
        v.Via = false;
        if (!RailRoute(v, term, _c.Clock.Seconds)) { sim.Remove(v.Train); v.Train = null; return; }
        v.State = VehState.Deadhead;
    }

    void RailSendToDepot(TransitVehicle v)
    {
        var net = _c.Rail.Net; var sim = _c.Rail.Sim;
        v.In.Clear(); v.Out = 0;
        if (v.Train == null || !v.Train.Alive) { v.Train = null; v.State = VehState.Depot; v.AtStop = -1; return; }
        var d = v.Depot >= 0 && v.Depot < net.Depots.Count && net.Depots[v.Depot].Alive ? net.Depots[v.Depot] : null;
        if (d == null || !sim.SetRoute(v.Train, d.Track, d.S, -1, _c.Clock.Seconds, v.Train.Length / 2))
        {
            sim.Remove(v.Train); v.Train = null; v.State = VehState.Depot; v.AtStop = -1;
            return;
        }
        v.State = VehState.ToDepot;
    }

    /// <summary>Waits at the end of the line. It changes ends straight away so the arrival platform is free for the next train.</summary>
    void RailLayover(TransitVehicle v, Line l, int stop, int pattern)
    {
        v.State = VehState.Layover; v.AtStop = stop; v.Pattern = pattern; v.Index = 0;
        if (v.Train != null && l.Pattern.Length > pattern && l.Pattern[pattern].Length > 1)
            RailRoute(v, Stops[l.Pattern[pattern][1]], double.PositiveInfinity);
    }

    bool RailStartRun(TransitVehicle v, Line l, int p, double start, double now)
    {
        if (v.Train == null || !v.Train.Alive) { v.Train = null; v.State = VehState.Depot; return false; }
        var first = Stops[l.Pattern[p][0]];
        var next = Stops[l.Pattern[p][1]];
        v.Pattern = p; v.Index = 1; v.RunStart = start;
        v.State = VehState.Service;
        float dwell = Serve(v, l, first, 0, now);
        if (!RailRoute(v, next, now + dwell)) { RailLayover(v, l, first.Id, p); return false; }
        v.LegStart = now + dwell;
        return true;
    }

    /// <summary>The railway says a train has stopped where it was sent.</summary>
    public void OnTrainReached(Train t)
    {
        if (t.Vehicle < 0 || t.Vehicle >= Vehicles.Count) return;
        var v = Vehicles[t.Vehicle];
        if (v.Train != t) return;
        var l = Lines[v.Line];
        double now = _c.Clock.Seconds;
        switch (v.State)
        {
            case VehState.Deadhead:
                if (v.Via && l.Alive && l.Ok && v.Pattern < l.Pattern.Length)
                {
                    // changed ends on the way from the depot: now on to the start of the line
                    v.Via = false;
                    if (!RailRoute(v, Stops[l.Pattern[v.Pattern][0]], now + 60)) RailSendToDepot(v);
                }
                else if (l.Alive && l.Ok && v.Pattern < l.Pattern.Length) RailLayover(v, l, l.Pattern[v.Pattern][0], v.Pattern);
                else RailSendToDepot(v);
                break;
            case VehState.ToDepot:
                _c.Rail.Sim.Remove(t); v.Train = null;
                v.State = VehState.Depot; v.AtStop = -1;
                break;
            case VehState.Service:
            {
                if (!l.Alive || !l.Ok || v.Pattern >= l.Pattern.Length || v.Index >= l.Pattern[v.Pattern].Length) { RailSendToDepot(v); break; }
                var pat = l.Pattern[v.Pattern];
                var stop = Stops[pat[v.Index]];
                double leg = now - v.LegStart;
                if (leg > 5 && leg < 7200)
                {
                    ref float lt = ref l.LegTime[v.Pattern][v.Index - 1];
                    lt = lt * 0.85f + (float)leg * 0.15f;
                }
                double late = now - (v.RunStart + l.Offset[v.Pattern][v.Index]);
                l.LateSum += late; l.LateCount++;
                // an early train waits for time at the platform, so only late ones count against it
                if (late < 300) l.OnTime++;
                if (late <= -60) l.Early++;
                float dwell = Serve(v, l, stop, v.Index, now);
                if (late < -30) dwell += (float)Math.Min(-late, 240);   // early: wait for time
                if (v.Index == pat.Length - 1)
                {
                    int nextP = l.Pattern.Length > 1 ? 1 - v.Pattern : 0;
                    if (v.Retired) { v.AtStop = stop.Id; v.State = VehState.Layover; RailSendToDepot(v); }
                    else RailLayover(v, l, l.Pattern[nextP][0], nextP);
                    break;
                }
                v.Index++;
                bool ok = RailRoute(v, Stops[pat[v.Index]], now + dwell);
                while (!ok && v.Index < pat.Length - 1) { v.Index++; ok = RailRoute(v, Stops[pat[v.Index]], now + dwell); }
                if (!ok)
                {
                    int nextP = l.Pattern.Length > 1 ? 1 - v.Pattern : 0;
                    RailLayover(v, l, l.Pattern[nextP][0], nextP);
                    break;
                }
                v.LegStart = now + dwell;
                break;
            }
        }
    }

    /// <summary>People from outside the town: visitors and commuters get off, people going home or to work elsewhere get on.</summary>
    void ServeOutside(TransitVehicle v, Line l, Stop stop, int index, double now, ref int on, ref int off)
    {
        var rail = _c.Rail;
        var pat = l.Pattern[v.Pattern];
        if (stop.Portal >= 0)
        {
            // the rest of the country: everyone still on board has left town
            off += v.Extra;
            v.Out = 0; v.In.Clear();
            if (index == 0)
            {
                var parties = rail.TakeInbound(now, l.Capacity - v.Riders.Count);
                int n = parties.Sum(p => p.Count);
                v.In.AddRange(parties);
                on += n;
                OutsideFares(l, n);
            }
            return;
        }
        if (v.In.Count > 0)
        {
            int townStopsLeft = 0;
            for (int i = index; i < pat.Length; i++) if (Stops[pat[i]].Portal < 0) townStopsLeft++;
            for (int i = v.In.Count - 1; i >= 0; i--)
            {
                var g = v.In[i];
                int n = townStopsLeft <= 1 ? g.Count : (int)MathF.Ceiling(g.Count * 0.6f);
                if (n <= 0) continue;
                rail.Arrived(stop.Id, new Party(n, g.Stay), now);
                off += n;
                if (n >= g.Count) v.In.RemoveAt(i); else v.In[i] = new Party(g.Count - n, g.Stay);
            }
        }
        bool reachesPortal = false;
        for (int i = index + 1; i < pat.Length; i++) if (Stops[pat[i]].Portal >= 0) reachesPortal = true;
        if (reachesPortal)
        {
            int n = rail.TakeOutbound(stop.Id, now, l.Capacity - v.Riders.Count - v.Extra);
            v.Out += n; on += n;
            OutsideFares(l, n);
        }
    }

    void OutsideFares(Line l, int n)
    {
        if (n <= 0) return;
        double fare = n * (double)l.Fare * Railway.OutsideFareFactor;
        _c.Council.TakeFare(fare);
        l.FaresToday += fare; l.FaresMonth += fare;
    }

    void RailRoutePoints(Line l, int pattern, List<Vector2> pts)
    {
        var net = _c.Rail.Net;
        var pat = l.Pattern[pattern];
        for (int i = 0; i < pat.Length - 1; i++)
        {
            var a = Stops[pat[i]]; var b = Stops[pat[i + 1]];
            var path = RailPath(a, b, out float len);
            if (path == null) { pts.Add(a.Pos); pts.Add(b.Pos); continue; }
            float u0 = a.Portal >= 0 ? 0 : net.UOf(path[0], net.Stations[a.Station].S);
            float left = len;
            for (int k = 0; k < path.Length && left > 0; k++)
            {
                float from = k == 0 ? u0 : 0, to = MathF.Min(net.LengthOf(path[k]), from + left);
                for (float u = from; u < to; u += 12) pts.Add(net.PointOn(path[k], u, out _, out _));
                pts.Add(net.PointOn(path[k], to, out _, out _));
                left -= to - from;
            }
        }
    }
}
