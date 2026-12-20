using System.Numerics;
using Millbrook.Core;
using Millbrook.Nav;
using Millbrook.Roads;

namespace Millbrook.Traffic;

public sealed class Vehicle
{
    public int Id;
    public bool Alive;
    public int Lane;
    public float Pos, Speed, Accel;
    public float Length = 4.4f;
    public float SpeedFactor = 1f;
    public int[] Route;
    public int RouteIdx;
    public int DestSeg;
    public float DestCentreS;
    public int Granted = -1;
    public int DesiredLane = -1;
    public float Wait;      // seconds stopped at the front of a queue without permission
    public float Age;
    public int TripId;
    public byte Kind;      // see VehicleKind
    public bool Persistent; // buses, trams, taxis: stay on the road at their destination and get a new one
    public float Dwell;     // seconds left standing at a stop
    public bool AtDest;     // persistent vehicle waiting at its destination for new orders
    public bool[] Mask;     // roads this vehicle may use (trams); null = any
    public bool Blue;      // blue lights: may pass red lights and needn't give way
    public int Color;
    public float Stuck;    // seconds not moving at all
    public byte Deny;      // why the last junction request was refused (debug)
}

public static class VehicleKind
{
    public const byte Car = 0, FireEngine = 1, Police = 2, Ambulance = 3, Hearse = 4, BinLorry = 5,
                      Bus = 6, DoubleDecker = 7, Tram = 8, BlackCab = 9, Minicab = 10, Van = 11, Lorry = 12, Coach = 13;
    public const int Count = 14;
    public static float LengthOf(byte k) => k switch
    {
        FireEngine or BinLorry => 8.5f, Hearse => 5.4f, Ambulance => 6f, Bus or DoubleDecker => 11.5f, Coach => 12.4f, Tram => 30f, BlackCab => 4.6f, Van => 6.2f, Lorry => 13.5f, _ => 4.4f,
    };
}

/// <summary>
/// Microscopic traffic. Cars follow lanes with the Intelligent Driver Model and pass junctions
/// through reserved connectors: a car may enter a junction only if no crossing path is reserved,
/// there is room on the far side, the lights are green and it is not giving way to a major road.
/// </summary>
public sealed class TrafficSim
{
    public readonly List<Vehicle> Vehicles = new();
    readonly Stack<int> _free = new();
    List<int>[] _occ = Array.Empty<List<int>>();
    List<int>[] _res = Array.Empty<List<int>>();
    List<int>[] _feeders = Array.Empty<List<int>>();
    readonly Dictionary<int, List<HashSet<int>>> _phases = new();
    readonly List<int> _activeLanes = new();
    int[] _laneRb = Array.Empty<int>();
    int[] _rbOcc = Array.Empty<int>();
    float[] _rbCap = Array.Empty<float>();
    public long Detours;
    readonly HashSet<int> _touched = new();

    /// <summary>The town clock (seconds). Pedestrian signals run on it, so walkers can plan their wait.</summary>
    public double Now;
    /// <summary>Asked whether a pedestrian crossing (RoadSegment.CrossKey) is in use at a time.</summary>
    public Func<int, double, bool> CrossingBusy;
    public const float DefaultGreen = 20f, ClearTime = 4f, PedGreen = 9f;
    public long CrossingStops; // times a driver was held at a pedestrian crossing

    LaneGraph _lg;
    RoadNetwork _net;
    Router _router;
    public double Time;
    double _nextStats;

    // statistics
    public int Active;
    public long Spawned, Arrived, Failed, ForcedMerges;
    public double TotalTripSeconds;
    public float AvgSpeed;

    public event Action<int, bool> TripEnded; // tripId, success
    /// <summary>A persistent vehicle (bus, tram, taxi) has reached its destination and is waiting for orders.</summary>
    public event Action<Vehicle> Reached;

    const float IdmA = 1.4f, IdmB = 2.2f, IdmT = 1.2f, IdmS0 = 2.0f;
    public const float StuckLimit = 300f;
    /// <summary>Set from the weather each hour: drivers slow down in snow, rain and fog.</summary>
    public float WeatherFactor = 1f;

    public void Attach(RoadNetwork net, LaneGraph lg, Router router)
    {
        _net = net; _lg = lg; _router = router;
        int n = lg.Lanes.Count;
        var oldPlacement = CapturePlacement();
        _occ = new List<int>[n];
        _res = new List<int>[n];
        _feeders = new List<int>[n];
        for (int i = 0; i < n; i++) { _occ[i] = new List<int>(); _res[i] = new List<int>(); _feeders[i] = new List<int>(); }
        foreach (var l in lg.Lanes) if (l.IsConnector) _feeders[l.To].Add(l.Id);
        _phases.Clear();
        // which roundabout (if any) each lane belongs to, and how many cars each ring can hold
        _laneRb = new int[n];
        _rbOcc = new int[net.Roundabouts.Count];
        _rbCap = new float[net.Roundabouts.Count];
        foreach (var l in lg.Lanes)
        {
            _laneRb[l.Id] = -1;
            if (!l.IsConnector && RoadType.IsRing(net.Segments[l.Seg].Type))
            {
                _laneRb[l.Id] = net.Nodes[net.Segments[l.Seg].A].RoundaboutId;
                if (_laneRb[l.Id] >= 0) _rbCap[_laneRb[l.Id]] += l.Length / 7f;
            }
            else if (l.IsConnector && net.Nodes[l.Node].RoundaboutId >= 0) _laneRb[l.Id] = net.Nodes[l.Node].RoundaboutId;
        }
        RestorePlacement(oldPlacement);
    }

    // ---------------------------------------------------------------- spawning

    /// <summary>Puts a car on the road. Returns its id, or -1 if the start is blocked.</summary>
    public int Spawn(int[] route, float startCentreS, int destSeg, float destCentreS, int tripId, int color, byte kind = 0, bool blue = false)
    {
        if (route == null || route.Length == 0) return -1;
        var lanes = _lg.LanesOf(route[0]);
        if (lanes.Length == 0) return -1;
        int laneId = lanes[^1]; // kerbside
        var lane = _lg.Lanes[laneId];
        float pos = lane.CentreToLane(startCentreS);
        float used = 0;
        foreach (var o in _occ[laneId])
        {
            var w = Vehicles[o];
            if (w.Pos > pos - 15 && w.Pos - w.Length < pos + 12 + VehicleKind.LengthOf(kind)) return -1;
            used += w.Length + 2.5f;
        }
        if (used > lane.Length * 0.6f) return -1; // don't feed a queue
        int id;
        Vehicle v;
        if (_free.Count > 0) { id = _free.Pop(); v = Vehicles[id]; }
        else { id = Vehicles.Count; v = new Vehicle { Id = id }; Vehicles.Add(v); }
        v.Alive = true; v.Lane = laneId; v.Pos = pos; v.Speed = 0; v.Accel = 0;
        v.Route = route; v.RouteIdx = 0; v.DestSeg = destSeg; v.DestCentreS = destCentreS;
        v.Granted = -1; v.DesiredLane = -1; v.Wait = 0; v.Age = 0; v.Stuck = 0;
        v.TripId = tripId; v.Color = color; v.SpeedFactor = 0.9f + (Rng.Hash(id, tripId) % 1000) / 4000f;
        v.Kind = kind; v.Blue = blue;
        v.Persistent = false; v.Dwell = 0; v.AtDest = false; v.Mask = null;
        v.Length = VehicleKind.LengthOf(kind);
        if (blue) v.SpeedFactor = 1.3f;
        InsertSorted(laneId, id);
        Spawned++; Active++;
        return id;
    }

    /// <summary>Gives a persistent vehicle (standing at its destination) somewhere new to go.</summary>
    public bool Redirect(int vid, int[] route, int destSeg, float destCentreS, float dwell)
    {
        var v = Vehicles[vid];
        if (!v.Alive || route == null || route.Length == 0) return false;
        var lane = _lg.Lanes[v.Lane];
        if (lane.IsConnector || LaneGraph.SegDir(lane.Seg, lane.Dir) != route[0]) return false;
        v.Route = route; v.RouteIdx = 0; v.DestSeg = destSeg; v.DestCentreS = destCentreS;
        v.AtDest = false; v.Dwell = dwell; v.Wait = 0; v.Stuck = 0; v.DesiredLane = -1;
        if (v.Granted >= 0) { _res[v.Granted].Remove(v.Id); v.Granted = -1; }
        return true;
    }

    /// <summary>Takes a vehicle off the road without reporting a trip result (bus back in the depot, cab parked).</summary>
    public void Park(int vid)
    {
        var v = Vehicles[vid];
        if (!v.Alive) return;
        _occ[v.Lane].Remove(v.Id);
        if (v.Granted >= 0) _res[v.Granted].Remove(v.Id);
        if (_lg.Lanes[v.Lane].IsConnector) _res[v.Lane].Remove(v.Id);
        v.Alive = false;
        _free.Push(v.Id);
        Active--;
    }

    /// <summary>The road direction a vehicle is on now (-1 inside a junction) and how far along the road centre it is.</summary>
    public int SegDirOf(Vehicle v, out float centreS)
    {
        var lane = _lg.Lanes[v.Lane];
        centreS = 0;
        if (lane.IsConnector) return -1;
        centreS = lane.LaneToCentre(v.Pos);
        return LaneGraph.SegDir(lane.Seg, lane.Dir);
    }

    void InsertSorted(int laneId, int vid)
    {
        var list = _occ[laneId];
        float p = Vehicles[vid].Pos;
        int i = 0;
        while (i < list.Count && Vehicles[list[i]].Pos > p) i++;
        list.Insert(i, vid);
    }

    void Remove(Vehicle v, bool success)
    {
        _occ[v.Lane].Remove(v.Id);
        if (v.Granted >= 0) _res[v.Granted].Remove(v.Id);
        if (_lg.Lanes[v.Lane].IsConnector) _res[v.Lane].Remove(v.Id);
        v.Alive = false;
        _free.Push(v.Id);
        Active--;
        if (success) { Arrived++; TotalTripSeconds += v.Age; } else Failed++;
        TripEnded?.Invoke(v.TripId, success);
    }

    // ---------------------------------------------------------------- main step

    public void Step(float dt)
    {
        Time += dt;
        _activeLanes.Clear();
        for (int i = 0; i < _occ.Length; i++) if (_occ[i].Count > 0) _activeLanes.Add(i);

        Array.Clear(_rbOcc);
        foreach (int laneId in _activeLanes) if (_laneRb[laneId] >= 0) _rbOcc[_laneRb[laneId]] += _occ[laneId].Count;

        LaneChanges(dt);
        Permissions(dt);

        // accelerations (parallel, read-only)
        var lanesArr = _activeLanes.ToArray();
        Parallel.For(0, lanesArr.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, li =>
        {
            int laneId = lanesArr[li];
            var occ = _occ[laneId];
            for (int k = 0; k < occ.Count; k++) ComputeAccel(Vehicles[occ[k]], laneId, k);
        });

        // integrate
        _touched.Clear();
        foreach (int laneId in lanesArr)
        {
            var occ = _occ[laneId];
            for (int k = 0; k < occ.Count; k++)
            {
                var v = Vehicles[occ[k]];
                if (v.Lane != laneId) continue;
                float a = v.Accel;
                float dx = MathF.Max(0, v.Speed * dt + 0.5f * a * dt * dt);
                v.Speed = MathF.Max(0, v.Speed + a * dt);
                v.Pos += dx;
                v.Age += dt;
                if (v.Dwell > 0) { v.Dwell -= dt; v.Stuck = 0; }
                else if (v.AtDest) v.Stuck = 0;
                else v.Stuck = v.Speed < 0.3f ? v.Stuck + dt : 0;
            }
        }
        // transitions and arrivals (front-first per lane)
        var moving = new List<int>();
        foreach (int laneId in lanesArr) moving.AddRange(_occ[laneId]);
        foreach (int vid in moving)
        {
            var v = Vehicles[vid];
            if (!v.Alive) continue;
            Advance(v);
        }
        foreach (int laneId in _touched) _occ[laneId].Sort((x, y) => Vehicles[y].Pos.CompareTo(Vehicles[x].Pos));
        // safety: no overlaps within a lane
        foreach (int laneId in lanesArr)
        {
            var occ = _occ[laneId];
            for (int k = 1; k < occ.Count; k++)
            {
                var lead = Vehicles[occ[k - 1]]; var v = Vehicles[occ[k]];
                float maxPos = lead.Pos - lead.Length - 0.3f;
                if (v.Pos > maxPos) { v.Pos = MathF.Max(0, maxPos); v.Speed = MathF.Min(v.Speed, lead.Speed); }
            }
        }
        // stuck cars give up (trip fails, car is removed)
        foreach (int vid in moving)
        {
            var v = Vehicles[vid];
            if (v.Alive && v.Stuck > StuckLimit) Remove(v, false);
        }

        if (Time >= _nextStats) { _nextStats = Time + 60; UpdateCongestion(); }
    }

    void Advance(Vehicle v)
    {
        for (int guard = 0; guard < 4; guard++)
        {
            var lane = _lg.Lanes[v.Lane];
            if (!lane.IsConnector && v.RouteIdx == v.Route.Length - 1)
            {
                float dest = lane.CentreToLane(v.DestCentreS);
                if (v.Pos >= dest - 2f || v.Pos >= lane.Length - 0.05f)
                {
                    if (!v.Persistent) { Remove(v, true); return; }
                    if (!v.AtDest) { v.AtDest = true; v.Speed = 0; Reached?.Invoke(v); }
                    return;
                }
                return;
            }
            if (v.Pos < lane.Length) return;
            float over = v.Pos - lane.Length;
            if (!lane.IsConnector)
            {
                if (v.Granted < 0) { v.Pos = lane.Length - 0.01f; v.Speed = 0; return; }
                int c = v.Granted;
                _occ[v.Lane].Remove(v.Id);
                v.Lane = c; v.Pos = over; v.Granted = -1;
                _occ[c].Add(v.Id); _touched.Add(c);
            }
            else
            {
                _occ[v.Lane].Remove(v.Id);
                _res[v.Lane].Remove(v.Id);
                int to = lane.To;
                v.Lane = to; v.Pos = over; v.RouteIdx++; v.Wait = 0; v.DesiredLane = -1;
                _occ[to].Add(v.Id); _touched.Add(to);
            }
        }
    }

    // ---------------------------------------------------------------- car following

    void ComputeAccel(Vehicle v, int laneId, int idx)
    {
        var lane = _lg.Lanes[laneId];
        float v0 = lane.Speed * v.SpeedFactor * WeatherFactor;
        float gap = float.PositiveInfinity, vl = 0;
        var occ = _occ[laneId];
        float remaining = lane.Length - v.Pos;

        if (idx > 0)
        {
            var lead = Vehicles[occ[idx - 1]];
            gap = lead.Pos - lead.Length - v.Pos; vl = lead.Speed;
        }
        if (!lane.IsConnector)
        {
            if (v.RouteIdx == v.Route.Length - 1)
            {
                float stop = lane.CentreToLane(v.DestCentreS) - v.Pos;
                if (stop < gap) { gap = MathF.Max(0.1f, stop + 1.5f); vl = 0; }
            }
            else if (v.Granted < 0 || (v.DesiredLane >= 0 && v.DesiredLane != laneId))
            {
                if (remaining - 0.5f < gap) { gap = MathF.Max(0.1f, remaining - 0.5f); vl = 0; }
            }
            else if (idx == 0)
            {
                var c = _lg.Lanes[v.Granted];
                v0 = MathF.Min(v0, MathF.Sqrt(c.Speed * c.Speed + 2 * 1.6f * MathF.Max(0, remaining)));
                FindAhead(c, remaining, ref gap, ref vl);
            }
        }
        else if (idx == 0)
        {
            var to = _lg.Lanes[lane.To];
            var toOcc = _occ[lane.To];
            if (toOcc.Count > 0)
            {
                var back = Vehicles[toOcc[^1]];
                float g = remaining + back.Pos - back.Length;
                if (g < gap) { gap = g; vl = back.Speed; }
            }
            v0 = MathF.Min(v0, MathF.Max(lane.Speed, MathF.Sqrt(lane.Speed * lane.Speed + 2 * 1.6f * remaining)));
            v0 = MathF.Min(v0, to.Speed * v.SpeedFactor + 2);
        }

        if (v.Dwell > 0 || v.AtDest) { v.Accel = -9f; return; }
        float vv = v.Speed;
        float free = 1 - MathF.Pow(vv / MathF.Max(0.1f, v0), 4);
        float acc;
        if (float.IsPositiveInfinity(gap)) acc = IdmA * free;
        else
        {
            float dv = vv - vl;
            float sStar = IdmS0 + MathF.Max(0, vv * IdmT + vv * dv / (2 * MathF.Sqrt(IdmA * IdmB)));
            float inter = sStar / MathF.Max(gap, 0.1f);
            acc = IdmA * (free - inter * inter);
        }
        v.Accel = Math.Clamp(acc, -9f, IdmA);
    }

    void FindAhead(Lane c, float distToC, ref float gap, ref float vl)
    {
        var cOcc = _occ[c.Id];
        if (cOcc.Count > 0)
        {
            var back = Vehicles[cOcc[^1]];
            float g = distToC + back.Pos - back.Length;
            if (g < gap) { gap = g; vl = back.Speed; }
            return;
        }
        var toOcc = _occ[c.To];
        if (toOcc.Count > 0)
        {
            var back = Vehicles[toOcc[^1]];
            float g = distToC + c.Length + back.Pos - back.Length;
            if (g < gap) { gap = g; vl = back.Speed; }
        }
    }

    // ---------------------------------------------------------------- lane changes

    void LaneChanges(float dt)
    {
        foreach (int laneId in _activeLanes)
        {
            var lane = _lg.Lanes[laneId];
            if (lane.IsConnector) continue;
            int sd = LaneGraph.SegDir(lane.Seg, lane.Dir);
            if (_lg.LanesOf(sd).Length < 2) continue;
            var occ = _occ[laneId];
            for (int k = occ.Count - 1; k >= 0; k--)
            {
                var v = Vehicles[occ[k]];
                if (v.RouteIdx >= v.Route.Length - 1) continue;
                int next = v.Route[v.RouteIdx + 1];
                int want;
                if (_lg.ConnectorFrom(laneId, next) >= 0)
                {
                    // into a roundabout with lane arrows: get in the lane for the exit
                    byte bit = lane.RbTurns is 0 or TurnBits.All ? (byte)0 : RoundaboutExit(v, lane);
                    if (bit == 0 || (lane.RbTurns & bit) != 0) { v.DesiredLane = -1; continue; }
                    want = LaneFor(sd, bit, lane.Index);
                    if (want < 0) { v.DesiredLane = -1; continue; }
                }
                else want = _lg.LaneTowards(sd, next, lane.Index);
                v.DesiredLane = want;
                if (want < 0 || v.Granted >= 0) continue;
                var target = _lg.Lanes[want];
                // move one lane at a time
                int step = Math.Sign(target.Index - lane.Index);
                int adj = _lg.LanesOf(sd)[lane.Index + step];
                float tPos = _lg.Lanes[adj].Length * (v.Pos / Math.Max(0.1f, lane.Length));
                bool force = v.Wait > 15f;
                if (GapOk(adj, tPos, v, force ? 0.5f : 1f))
                {
                    occ.RemoveAt(k);
                    v.Lane = adj; v.Pos = tPos; v.Wait = 0;
                    InsertSorted(adj, v.Id);
                    if (force) ForcedMerges++;
                }
            }
        }
    }

    /// <summary>The lane of segDir marked for that roundabout exit, nearest to preferIndex.</summary>
    int LaneFor(int segDir, byte bit, int preferIndex)
    {
        int best = -1, bd = int.MaxValue;
        foreach (var l in _lg.LanesOf(segDir))
            if ((_lg.Lanes[l].RbTurns & bit) != 0)
            {
                int d = Math.Abs(_lg.Lanes[l].Index - preferIndex);
                if (d < bd) { bd = d; best = l; }
            }
        return best;
    }

    /// <summary>Which way (TurnBits) a car about to enter a roundabout from this lane will leave it; 0 if it is not leaving it.</summary>
    public byte RoundaboutExit(Vehicle v, Lane lane)
    {
        if (lane.IsConnector) return 0;
        var inSeg = _net.Segments[lane.Seg];
        int entry = lane.Dir > 0 ? inSeg.B : inSeg.A;
        for (int i = v.RouteIdx + 1; i < v.Route.Length; i++)
        {
            int sd = v.Route[i];
            var s = _net.Segments[LaneGraph.SegOf(sd)];
            if (RoadType.IsRing(s.Type)) continue;
            if (i == v.RouteIdx + 1) return 0;
            int exit = LaneGraph.DirOf(sd) > 0 ? s.A : s.B;
            return LaneGraph.RoundaboutTurn(_net, inSeg, entry, s, exit);
        }
        return 0;
    }

    bool GapOk(int laneId, float pos, Vehicle v, float k)
    {
        foreach (var o in _occ[laneId])
        {
            var w = Vehicles[o];
            if (w.Pos >= pos)
            {
                if (w.Pos - w.Length - pos < (2.5f + v.Speed * 0.4f) * k) return false;
            }
            else
            {
                if (pos - v.Length - w.Pos < (2.5f + w.Speed * 0.9f) * k) return false;
            }
        }
        return true;
    }

    // ---------------------------------------------------------------- junction permission

    void Permissions(float dt)
    {
        foreach (int laneId in _activeLanes)
        {
            var lane = _lg.Lanes[laneId];
            if (lane.IsConnector) continue;
            var occ = _occ[laneId];
            if (occ.Count == 0) continue;
            // only the car at the front may hold a junction reservation
            // (a car can end up behind another after a lane change or a new car joining)
            for (int k = 1; k < occ.Count; k++)
            {
                var b = Vehicles[occ[k]];
                if (b.Granted >= 0) { _res[b.Granted].Remove(b.Id); b.Granted = -1; }
            }
            var v = Vehicles[occ[0]];
            if (v.RouteIdx >= v.Route.Length - 1 || v.Granted >= 0) continue;
            float remaining = lane.Length - v.Pos;
            float look = MathF.Max(30f, v.Speed * v.Speed / (2 * IdmB) + 14f);
            if (remaining > look) continue;
            int next = v.Route[v.RouteIdx + 1];
            int c = _lg.ConnectorFrom(laneId, next);
            if (c < 0)
            {
                if (_lg.LaneTowards(LaneGraph.SegDir(lane.Seg, lane.Dir), next, lane.Index) < 0) { Remove(v, false); continue; }
                if (v.Speed < 0.5f) v.Wait += dt;
                continue;
            }
            // waiting to get into the right lane for a roundabout exit (after a long wait, go from this lane anyway)
            if (v.DesiredLane >= 0 && v.DesiredLane != laneId && v.Wait < 20f)
            {
                if (v.Speed < 0.5f) v.Wait += dt;
                continue;
            }
            if (CanEnter(v, _lg.Lanes[c], remaining))
            {
                v.Granted = c;
                _res[c].Add(v.Id);
            }
            else
            {
                if (v.Speed < 0.5f) v.Wait += dt;
                // the way ahead is full: drive round again / take another turning and re-plan
                bool onRing = _laneRb[laneId] >= 0;
                if (v.Deny == 1 && v.Wait > (onRing ? 3f : 25f) && remaining < 6f) TryDetour(v, lane, c);
            }
        }
    }

    void TryDetour(Vehicle v, Lane lane, int blocked)
    {
        if (v.Mask != null || v.Persistent) return; // trams keep to their rails; buses keep to their route
        foreach (int alt in lane.Next)
        {
            if (alt == blocked) continue;
            var cl = _lg.Lanes[alt];
            if (cl.Turn == Turn.UTurn) continue;
            if (!CanEnter(v, cl, 0)) continue;
            var rest = _router.RouteFromSegDir(cl.ToSegDir, v.DestSeg, v.DestCentreS, out _);
            if (rest == null || rest[0] != cl.ToSegDir) continue;
            var nr = new int[v.RouteIdx + 1 + rest.Length];
            Array.Copy(v.Route, nr, v.RouteIdx + 1);
            Array.Copy(rest, 0, nr, v.RouteIdx + 1, rest.Length);
            v.Route = nr;
            v.Granted = alt;
            _res[alt].Add(v.Id);
            v.Wait = 0;
            Detours++;
            return;
        }
    }

    /// <summary>Set by the railway: is the level crossing at this road junction closed to traffic?</summary>
    public Func<int, bool> NodeClosed;
    public int LevelCrossingStops;

    bool CanEnter(Vehicle v, Lane c, float remaining)
    {
        var node = _net.Nodes[c.Node];
        // level crossing: the barriers are down (everyone waits, blue lights too)
        if (node.RailCrossing && NodeClosed != null && NodeClosed(node.Id)) { if (v.Deny != 8) LevelCrossingStops++; v.Deny = 8; return false; }
        // trams have their own signals: priority at roundabouts and give-way junctions
        bool priority = v.Blue || v.Kind == VehicleKind.Tram;
        // keep roundabouts from filling up: entries wait while the ring is busy
        if (!priority && node.RoundaboutId >= 0 && _laneRb[c.From] < 0 && node.RoundaboutId < _rbOcc.Length &&
            _rbOcc[node.RoundaboutId] + 1 > _rbCap[node.RoundaboutId] * 0.5f) { v.Deny = 5; return false; }
        // room on the far side (no blocking the box)
        var toOcc = _occ[c.To];
        float space = toOcc.Count > 0 ? Vehicles[toOcc[^1]].Pos - Vehicles[toOcc[^1]].Length : _lg.Lanes[c.To].Length;
        foreach (var f in _feeders[c.To])
            foreach (var rid in _res[f]) space -= Vehicles[rid].Length + 2.5f;
        // long vehicles (trams, buses) may use a short road if it is clear, or they could never get through
        if (space < MathF.Min(v.Length + 2.5f, _lg.Lanes[c.To].Length * 0.9f)) { v.Deny = 1; return false; }
        // crossing paths already reserved
        foreach (var cc in c.Conflicts) if (_res[cc].Count > 0) { v.Deny = 2; return false; }
        // lights
        if (!v.Blue && node.Signalled && !IsGreen(node, c.FromSegDir)) { v.Deny = 3; return false; }
        // someone on a pedestrian crossing on the way in or out (after a long wait, edge through)
        if (!v.Blue && (c.CrossIn >= 0 || c.CrossOut >= 0) && CrossingBusy != null && v.Wait < 45f &&
            ((c.CrossIn >= 0 && CrossingBusy(c.CrossIn, Now)) || (c.CrossOut >= 0 && CrossingBusy(c.CrossOut, Now))))
        {
            if (v.Deny != 6) CrossingStops++;
            v.Deny = 6; return false;
        }
        // stop sign: come to rest at the line first
        if (!priority && c.StopLine && node.Control == JunctionControl.Priority && (v.Speed > 0.3f || v.Wait < 1f || remaining > 8f)) { v.Deny = 7; return false; }
        // give way
        if (!priority && v.Wait < 20f && node.Control != JunctionControl.None)
        {
            foreach (var otherId in _lg.ConnectorsByNode[node.Id])
            {
                var oc = _lg.Lanes[otherId];
                if (oc.FromSegDir == c.FromSegDir) continue;
                if (!c.Conflicts.Contains(oc.Id)) continue;
                bool theyWin = oc.ApproachRank > c.ApproachRank ||
                               (oc.ApproachRank == c.ApproachRank && c.Turn == Turn.Right && oc.Turn != Turn.Right);
                if (!theyWin) continue;
                if (node.Signalled && !IsGreen(node, oc.FromSegDir)) continue;
                // is a car on that approach about to use that connector?
                var fromOcc = _occ[oc.From];
                if (fromOcc.Count == 0) continue;
                var w = Vehicles[fromOcc[0]];
                if (w.Granted >= 0 && w.Granted != oc.Id) continue;
                if (w.RouteIdx >= w.Route.Length - 1 || w.Route[w.RouteIdx + 1] != oc.ToSegDir) continue;
                float dist = _lg.Lanes[oc.From].Length - w.Pos;
                if (dist > 8f + w.Speed * 3.5f) continue;
                if (w.Speed < 0.3f && w.Wait > 4f) continue; // they are stuck behind something else
                v.Deny = 4;
                return false;
            }
        }
        return true;
    }

    bool IsGreen(RoadNode node, int segDir)
    {
        if (!_phases.TryGetValue(node.Id, out var phases)) _phases[node.Id] = phases = BuildPhases(node);
        if (phases.Count <= 1) return true;
        float green = node.GreenSeconds > 0 ? node.GreenSeconds : DefaultGreen;
        float step = green + ClearTime;
        if (phases[^1].Count > 0)
        {
            float cycle = phases.Count * step;
            double t = (Time + node.Id * 7.31) % cycle;
            int k = (int)(t / step);
            return t - k * step < green && phases[k].Contains(segDir);
        }
        else
        {
            // the last stage is the green man: every road is held
            int nv = phases.Count - 1;
            double t = (Now + node.Id * 7.31) % (nv * step + PedGreen + ClearTime);
            int k = (int)(t / step);
            return k < nv && t - k * step < green && phases[k].Contains(segDir);
        }
    }

    /// <summary>How long someone reaching a signalled crossing at traffic lights at time t waits for the green man (-1: these lights have no pedestrian stage).</summary>
    public float PedWait(int nodeId, double t)
    {
        var node = _net.Nodes[nodeId];
        if (!node.Signalled) return -1;
        if (!_phases.TryGetValue(node.Id, out var phases)) _phases[node.Id] = phases = BuildPhases(node);
        if (phases.Count < 2 || phases[^1].Count > 0) return -1;
        float step = (node.GreenSeconds > 0 ? node.GreenSeconds : DefaultGreen) + ClearTime;
        double pedStart = (phases.Count - 1) * step, cycle = pedStart + PedGreen + ClearTime;
        double w = (t + node.Id * 7.31) % cycle;
        if (w >= pedStart && w < pedStart + PedGreen - 3) return 0;
        return (float)(w < pedStart ? pedStart - w : cycle - w + pedStart);
    }

    /// <summary>True while the green man shows at a junction's signalled crossings.</summary>
    public bool PedGreenAt(int nodeId, double t) => PedWait(nodeId, t) == 0;

    List<HashSet<int>> BuildPhases(RoadNode node)
    {
        // pair up roughly opposite approaches into the same phase
        var appr = new List<(int sd, Vector2 dir)>();
        foreach (var sid in node.Segs)
        {
            var s = _net.Segments[sid];
            int inDir = s.B == node.Id ? 1 : -1;
            int sd = LaneGraph.SegDir(sid, inDir);
            if (_lg.BySegDir.ContainsKey(sd)) appr.Add((sd, _net.EndDir(s, node.Id, true)));
        }
        var phases = new List<HashSet<int>>();
        var used = new HashSet<int>();
        foreach (var a in appr)
        {
            if (used.Contains(a.sd)) continue;
            var ph = new HashSet<int> { a.sd }; used.Add(a.sd);
            foreach (var b in appr)
                if (!used.Contains(b.sd) && Vector2.Dot(a.dir, b.dir) < -0.75f) { ph.Add(b.sd); used.Add(b.sd); break; }
            phases.Add(ph);
        }
        // signalled crossings on any arm: add a stage when all traffic stops and people cross
        if (phases.Count >= 1 && node.Segs.Any(sid => _net.Segments[sid].Cross[_net.Segments[sid].EndAt(node.Id)] == Crossing.Signal))
            phases.Add(new HashSet<int>());
        return phases;
    }

    public bool IsGreenPublic(int nodeId, int segDir) => !_net.Nodes[nodeId].Signalled || IsGreen(_net.Nodes[nodeId], segDir);

    // ---------------------------------------------------------------- congestion feedback

    void UpdateCongestion()
    {
        if (_router?.Congestion == null) return;
        var sum = new Dictionary<int, (float s, int n)>();
        float total = 0; int cnt = 0;
        foreach (var v in Vehicles)
        {
            if (!v.Alive) continue;
            var l = _lg.Lanes[v.Lane];
            total += v.Speed; cnt++;
            if (l.IsConnector) continue;
            int sd = LaneGraph.SegDir(l.Seg, l.Dir);
            var e = sum.GetValueOrDefault(sd);
            sum[sd] = (e.s + v.Speed, e.n + 1);
        }
        AvgSpeed = cnt > 0 ? total / cnt : 0;
        var cong = _router.Congestion;
        for (int sd = 0; sd < cong.Length; sd++)
        {
            float target = 1f;
            if (sum.TryGetValue(sd, out var e))
            {
                var seg = _net.Segments[LaneGraph.SegOf(sd)];
                float avg = e.s / e.n;
                target = Math.Clamp(seg.RT.Speed / MathF.Max(1.5f, avg), 1f, 6f);
            }
            cong[sd] += (target - cong[sd]) * 0.35f;
        }
        _router.ClearCache();
    }

    // ---------------------------------------------------------------- queries

    /// <summary>Plan position, height and heading of a vehicle for drawing.</summary>
    /// <summary>Where a point 'back' metres behind the front of a vehicle is (for drawing long trams).</summary>
    public void PoseBack(Vehicle v, float back, out Vector2 p, out float h, out Vector2 dir)
    {
        var lane = _lg.Lanes[v.Lane];
        float pos = Math.Max(0, v.Pos - back);
        p = lane.Path.PointAt(pos);
        dir = lane.Path.DirAt(pos);
        h = lane.IsConnector ? _net.Nodes[lane.Node].Height : _net.Segments[lane.Seg].HeightAtS(lane.LaneToCentre(pos));
    }

    public void Pose(Vehicle v, out Vector2 p, out float h, out Vector2 dir)
    {
        var lane = _lg.Lanes[v.Lane];
        p = lane.Path.PointAt(v.Pos);
        dir = lane.Path.DirAt(v.Pos);
        if (!lane.IsConnector)
        {
            var seg = _net.Segments[lane.Seg];
            h = seg.HeightAtS(lane.LaneToCentre(v.Pos));
        }
        else h = _net.Nodes[lane.Node].Height;
    }

    public string Diagnose(Vehicle v)
    {
        var lane = _lg.Lanes[v.Lane];
        int idx = _occ[v.Lane].IndexOf(v.Id);
        int next = v.RouteIdx < v.Route.Length - 1 ? v.Route[v.RouteIdx + 1] : -1;
        int c = next >= 0 && !lane.IsConnector ? _lg.ConnectorFrom(v.Lane, next) : -1;
        string extra = "";
        if (c >= 0)
        {
            var cl = _lg.Lanes[c];
            extra = $" conn={c} conflictsReserved={string.Join(",", cl.Conflicts.Where(x => _res[x].Count > 0).Select(x => x + ":" + string.Join("/", _res[x])))} toQueue={_occ[cl.To].Count} toLen={_lg.Lanes[cl.To].Length:F0} toBack={(_occ[cl.To].Count > 0 ? Vehicles[_occ[cl.To][^1]].Pos : -1):F1} myRes={_res[c].Count}";
        }
        return $"veh {v.Id} lane {v.Lane}{(lane.IsConnector ? "C" : "")} idx {idx}/{_occ[v.Lane].Count} pos {v.Pos:F1}/{lane.Length:F1} spd {v.Speed:F1} granted {v.Granted} deny {v.Deny} wait {v.Wait:F0} stuck {v.Stuck:F0} route {v.RouteIdx}/{v.Route.Length} node {(c >= 0 ? _lg.Lanes[c].Node : -1)}{extra}";
    }

    public int QueueOn(int laneId) => _occ.Length > laneId ? _occ[laneId].Count : 0;

    // ---------------------------------------------------------------- surviving network edits

    sealed record Placement(int VehId, Vector2 World, Vector2 Heading);
    List<Placement> _pending;

    /// <summary>Call before the lane graph is rebuilt, so cars can be put back afterwards.</summary>
    public void PrepareForRebuild()
    {
        _pending = new List<Placement>();
        if (_lg == null || _occ.Length == 0) return;
        foreach (var v in Vehicles)
        {
            if (!v.Alive) continue;
            Pose(v, out var p, out _, out var d);
            _pending.Add(new Placement(v.Id, p, d));
        }
    }

    List<Placement> CapturePlacement() => _pending ?? new List<Placement>();

    void RestorePlacement(List<Placement> list)
    {
        _pending = null;
        foreach (var p in list)
        {
            var v = Vehicles[p.VehId];
            if (v.Persistent)
            {
                // buses, trams and cabs are put back by their owners (who know where they were heading)
                v.Alive = false; _free.Push(v.Id); Active--;
                TripEnded?.Invoke(v.TripId, false);
                continue;
            }
            int segId = _net.NearestSegment(p.World, 10, out float centreS);
            var destSeg = v.DestSeg < _net.Segments.Count ? _net.Segments[v.DestSeg] : null;
            int[] route = null;
            if (segId >= 0 && destSeg != null && destSeg.Alive && _router.Version == _net.Version)
            {
                var seg = _net.Segments[segId];
                int dir = Vector2.Dot(seg.Center.DirAt(centreS), p.Heading) >= 0 ? 1 : -1;
                if (_lg.LanesOf(LaneGraph.SegDir(segId, dir)).Length == 0) dir = -dir;
                route = _router.Route(segId, centreS, v.DestSeg, v.DestCentreS, out _);
                if (route != null && LaneGraph.SegOf(route[0]) != segId) route = null;
            }
            if (route == null)
            {
                v.Alive = false; _free.Push(v.Id); Active--; Failed++;
                TripEnded?.Invoke(v.TripId, false);
                continue;
            }
            var startLanes = _lg.LanesOf(route[0]);
            v.Lane = startLanes[^1];
            v.Pos = _lg.Lanes[v.Lane].CentreToLane(centreS);
            v.Route = route; v.RouteIdx = 0; v.Granted = -1; v.DesiredLane = -1; v.Wait = 0;
            InsertSorted(v.Lane, v.Id);
        }
    }

    public void Clear()
    {
        Vehicles.Clear(); _free.Clear(); Active = 0;
        foreach (var l in _occ) l.Clear();
        foreach (var l in _res) l.Clear();
    }
}
