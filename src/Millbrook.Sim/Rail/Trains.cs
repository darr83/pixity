using System.Numerics;

namespace Millbrook.Rail;

/// <summary>A train on the railway. It knows the tracks under it and ahead of it, and which signal blocks it holds.</summary>
public sealed class Train
{
    public int Id;
    public bool Alive = true;
    public int Vehicle = -1;        // the public transport vehicle this is
    public int Line = -1;
    public int Cars = 4;
    public int Color;
    public const float CarLength = 20f;
    public float Length => Cars * CarLength;

    /// <summary>Directed tracks from the one under the tail to the end of the current route, and the distance at which each begins.</summary>
    public readonly List<int> Trail = new();
    public readonly List<float> Cum = new();
    public float Head;              // distance of the front of the train along the trail
    public float PathEnd;           // where the front stops
    public float Authority;         // how far the signals let it go
    public float Speed;
    public readonly List<(int block, float end)> Held = new();
    public bool Arrived = true;     // standing at the end of its route
    public double DepartAt;         // it may not move before this
    public bool Outside;            // beyond the edge of the map
    public int PortalNode = -1;     // where it left (or will come in)
    public bool LeavesMap;          // the current route runs off the edge of the map
    public int[] SwapRoute;         // a route in the other direction, waiting for the other line to be clear
    public float SwapLength;
    public float Waited;            // seconds held at signals on this route
    public float WaitedTotal;
}

/// <summary>
/// Runs the trains. Every line of every track is divided into signal blocks, and so is every
/// junction: a train may only enter a block that no other train holds, and it brakes in good time
/// for the end of the last block it has been given. Level crossings close ahead of a moving train.
/// </summary>
public sealed class RailSim
{
    readonly City _c;
    readonly RailNetwork _net;
    public readonly List<Train> Trains = new();
    int[] _owner = Array.Empty<int>();
    int _topology = -1;
    readonly Dictionary<int, double> _closed = new();   // road node -> closed until
    public double Now;
    public const float Accel = 0.45f, Brake = 0.7f, MaxSpeed = 36f;
    public event Action<Train> Reached;
    /// <summary>Raised when the track layout changed and every train had to be taken off.</summary>
    public event Action Recalled;
    public int SignalStops;         // times a train was brought to a stand by a signal
    public long BlockChecks, BlockClashes;   // self-check: clashes must stay 0

    public RailSim(City c, RailNetwork net) { _c = c; _net = net; }

    public int OnMap => Trains.Count(t => t.Alive && !t.Outside);

    void Sync()
    {
        if (_topology == _net.Topology && _owner.Length == _net.BlockTotal) return;
        bool had = Trains.Any(t => t.Alive);
        _topology = _net.Topology;
        _owner = new int[_net.BlockTotal];
        Array.Fill(_owner, -1);
        foreach (var t in Trains) t.Alive = false;
        Trains.Clear();
        if (had) Recalled?.Invoke();
    }

    public void Clear()
    {
        foreach (var t in Trains) t.Alive = false;
        Trains.Clear();
        Array.Fill(_owner, -1);
        _closed.Clear();
    }

    public int OwnerOf(int block) => block >= 0 && block < _owner.Length ? _owner[block] : -1;
    public bool CrossingClosed(int roadNode) => _closed.TryGetValue(roadNode, out double until) && until > Now;

    // ---------------------------------------------------------------- placing

    bool BodyFree(int dt, float headU, float length, int self, List<(int block, float endU)> blocks)
    {
        blocks?.Clear();
        float u = MathF.Max(0, headU - length);
        while (true)
        {
            int b = _net.BlockAt(dt, u, out float endU);
            if (_owner[b] >= 0 && _owner[b] != self) return false;
            blocks?.Add((b, endU));
            if (endU >= headU || endU >= _net.LengthOf(dt)) break;
            u = endU + 0.05f;
        }
        return true;
    }

    /// <summary>Puts a train on a line with its front u metres along it, if the blocks under it are free.</summary>
    public Train Place(int dt, float headU, int cars, int vehicle, int line, int color)
    {
        Sync();
        var blocks = new List<(int, float)>();
        if (!BodyFree(dt, headU, cars * Train.CarLength, -1, blocks)) return null;
        var t = NewTrain(cars, vehicle, line, color);
        Stand(t, dt, headU, blocks);
        return t;
    }

    /// <summary>A train waiting beyond the edge of the map at a main-line portal.</summary>
    public Train PlaceOutside(int portalNode, int cars, int vehicle, int line, int color)
    {
        Sync();
        var t = NewTrain(cars, vehicle, line, color);
        t.Outside = true; t.PortalNode = portalNode;
        return t;
    }

    Train NewTrain(int cars, int vehicle, int line, int color)
    {
        int slot = Trains.FindIndex(x => !x.Alive);
        var t = new Train { Id = slot < 0 ? Trains.Count : slot, Cars = cars, Vehicle = vehicle, Line = line, Color = color };
        if (slot < 0) Trains.Add(t); else Trains[slot] = t;
        return t;
    }

    void Stand(Train t, int dt, float headU, List<(int block, float endU)> blocks)
    {
        Release(t);
        t.Trail.Clear(); t.Cum.Clear();
        t.Trail.Add(dt); t.Cum.Add(0);
        t.Head = headU; t.PathEnd = headU; t.Speed = 0; t.Arrived = true; t.Outside = false; t.LeavesMap = false;
        foreach (var (b, endU) in blocks) { _owner[b] = t.Id; t.Held.Add((b, endU)); }
        t.Authority = blocks.Count > 0 ? blocks[^1].endU : headU;
    }

    void Release(Train t)
    {
        foreach (var (b, _) in t.Held) if (b < _owner.Length && _owner[b] == t.Id) _owner[b] = -1;
        t.Held.Clear();
    }

    public void Remove(Train t)
    {
        if (t == null || !t.Alive) return;
        Release(t);
        t.Alive = false;
    }

    // ---------------------------------------------------------------- routes

    int IndexAt(Train t, float d)
    {
        for (int i = t.Trail.Count - 1; i >= 0; i--)
            if (d >= t.Cum[i]) return d <= t.Cum[i] + _net.LengthOf(t.Trail[i]) ? i : -1;
        return 0;
    }

    /// <summary>Where the front of the train is: directed track and metres along it.</summary>
    public (int dt, float u) HeadSpot(Train t)
    {
        int i = Math.Max(0, IndexAt(t, t.Head));
        return (t.Trail[i], t.Head - t.Cum[i]);
    }

    /// <summary>
    /// Sends a standing train to a point on a track (toTrack, toS) or off the map through a portal
    /// (toNode). It goes forwards if it can, and otherwise changes ends and crosses to the other line
    /// first. extra is how far past the point the front should stop (half a train, to centre it on a platform).
    /// </summary>
    public bool SetRoute(Train t, int toTrack, float toS, int toNode, double departAt, float extra)
    {
        Sync();
        if (!t.Alive) return false;
        t.SwapRoute = null; t.Waited = 0;
        if (t.Outside)
        {
            var node = _net.Nodes[t.PortalNode];
            if (!node.Alive || node.Tracks.Count != 1) return false;
            var tr = _net.Tracks[node.Tracks[0]];
            int start = RailNetwork.Dt(tr.Id, tr.A == node.Id ? 1 : -1);
            var path = _net.FindPath(start, 0, toTrack, toS, toNode, out float len);
            if (path == null) return false;
            t.Trail.Clear(); t.Cum.Clear();
            Append(t, path, 0);
            t.Head = 0; t.Authority = 0; t.Speed = 0;
            Finish(t, len, toNode, departAt, extra);
            return true;
        }
        var (dt, u) = HeadSpot(t);
        var fwd = _net.FindPath(dt, u, toTrack, toS, toNode, out float fl);
        int odt = dt ^ 1;
        float ou = _net.LengthOf(dt) - u + t.Length;
        float rl = float.PositiveInfinity;
        int[] rev = ou <= _net.LengthOf(dt) && u - t.Length >= 0 ? _net.FindPath(odt, ou, toTrack, toS, toNode, out rl) : null;
        if (fwd == null && rev == null) return false;
        if (fwd != null && (rev == null || fl <= rl + 600))
        {
            int hi = Math.Max(0, IndexAt(t, t.Head));
            t.Trail.RemoveRange(hi + 1, t.Trail.Count - hi - 1); t.Cum.RemoveRange(hi + 1, t.Cum.Count - hi - 1);
            Append(t, path: fwd, skip: 1);
            Finish(t, fl, toNode, departAt, extra);
            return true;
        }
        t.SwapRoute = rev; t.SwapLength = rl;
        t.Arrived = false; t.DepartAt = departAt; t.LeavesMap = toNode >= 0;
        _swapExtra[t.Id] = extra;
        TrySwap(t);
        return true;
    }

    readonly Dictionary<int, float> _swapExtra = new();

    void Append(Train t, int[] path, int skip)
    {
        for (int i = skip; i < path.Length; i++)
        {
            float at = t.Trail.Count == 0 ? 0 : t.Cum[^1] + _net.LengthOf(t.Trail[^1]);
            t.Trail.Add(path[i]); t.Cum.Add(at);
        }
    }

    void Finish(Train t, float len, int toNode, double departAt, float extra)
    {
        t.LeavesMap = toNode >= 0;
        t.PathEnd = t.Head + len + (toNode >= 0 ? t.Length + 8 : extra);
        // never beyond the end of the last track unless it is leaving the map
        if (toNode < 0) t.PathEnd = MathF.Min(t.PathEnd, t.Cum[^1] + _net.LengthOf(t.Trail[^1]) - 4);
        t.Arrived = false; t.DepartAt = departAt;
        Rebase(t);
    }

    /// <summary>Changes ends: the train moves to the other line where it stands, once that line is clear.</summary>
    void TrySwap(Train t)
    {
        var (dt, u) = HeadSpot(t);
        int odt = dt ^ 1;
        float ou = _net.LengthOf(dt) - u + t.Length;
        var blocks = new List<(int, float)>();
        if (!BodyFree(odt, ou, t.Length, t.Id, blocks)) return;
        var route = t.SwapRoute; float len = t.SwapLength;
        double depart = t.DepartAt; bool leaves = t.LeavesMap;
        _swapExtra.Remove(t.Id, out float extra);
        Stand(t, odt, ou, blocks);
        t.SwapRoute = null;
        Append(t, route, 1);
        Finish(t, len, leaves ? 0 : -1, depart, extra);
    }

    void Rebase(Train t)
    {
        // forget tracks wholly behind the tail, and keep distances small
        while (t.Trail.Count > 1 && t.Cum[1] < t.Head - t.Length - 12) { t.Trail.RemoveAt(0); t.Cum.RemoveAt(0); }
        float b = t.Cum[0];
        if (MathF.Abs(b) < 20000) return;
        for (int i = 0; i < t.Cum.Count; i++) t.Cum[i] -= b;
        t.Head -= b; t.PathEnd -= b; t.Authority -= b;
        for (int i = 0; i < t.Held.Count; i++) t.Held[i] = (t.Held[i].block, t.Held[i].end - b);
    }

    // ---------------------------------------------------------------- running

    void Extend(Train t)
    {
        float want = MathF.Min(t.PathEnd, t.Head + t.Speed * t.Speed / (2 * Brake) + 140);
        for (int guard = 0; guard < 6 && t.Authority < want; guard++)
        {
            int i = IndexAt(t, t.Authority + 0.05f);
            if (i < 0 || t.Authority + 0.05f < t.Cum[0]) { t.Authority = t.PathEnd; break; }   // off the end of the map
            int dt = t.Trail[i];
            float u = t.Authority - t.Cum[i];
            int block = _net.BlockAt(dt, u + 0.05f, out float endU);
            BlockChecks++;
            if (_owner[block] >= 0 && _owner[block] != t.Id) break;
            int nodeBlock = -1;
            if (u < 0.1f && i > 0)
            {
                // entering this track through a junction: the junction must be ours too
                int node = _net.StartNode(dt);
                if (_net.Nodes[node].Tracks.Count > 2)
                {
                    nodeBlock = _net.NodeBlock(node);
                    if (_owner[nodeBlock] >= 0 && _owner[nodeBlock] != t.Id) break;
                }
            }
            if (nodeBlock >= 0 && _owner[nodeBlock] != t.Id) { _owner[nodeBlock] = t.Id; t.Held.Add((nodeBlock, t.Cum[i] + 8)); }
            if (_owner[block] != t.Id) { _owner[block] = t.Id; t.Held.Add((block, t.Cum[i] + endU)); }
            t.Authority = t.Cum[i] + endU;
        }
    }

    float SpeedLimit(Train t)
    {
        float v = MaxSpeed;
        for (int i = 0; i < t.Trail.Count; i++)
        {
            float a = t.Cum[i], b = a + _net.LengthOf(t.Trail[i]);
            if (b < t.Head - t.Length || a > t.Head + 220) continue;
            v = MathF.Min(v, _net.Tracks[t.Trail[i] >> 1].MaxSpeed);
        }
        return v;
    }

    public void Tick(double now, float dt)
    {
        Now = now;
        Sync();
        for (int k = 0; k < Trains.Count; k++)
        {
            var t = Trains[k];
            if (!t.Alive || t.Arrived) { if (t.Alive && !t.Outside) Guard(t, 0); continue; }
            if (t.SwapRoute != null) { TrySwap(t); if (t.SwapRoute != null) { if (now >= t.DepartAt) { t.Waited += dt; t.WaitedTotal += dt; } Guard(t, 0); continue; } }
            if (now < t.DepartAt) { if (!t.Outside) Guard(t, 0); continue; }
            if (t.Outside)
            {
                // coming in from the main line: wait for the first block
                Extend(t);
                if (t.Authority <= t.Head + 1) { t.Waited += dt; continue; }
                t.Outside = false; t.Speed = MathF.Min(18, SpeedLimit(t));
            }
            Extend(t);
            float limit = MathF.Min(t.Authority - 6, t.PathEnd) - t.Head;
            if (t.Authority >= t.PathEnd) limit = t.PathEnd - t.Head;
            float vmax = SpeedLimit(t);
            float allowed = limit <= 0 ? 0 : MathF.Sqrt(2 * Brake * limit);
            float target = MathF.Min(vmax, allowed);
            bool wasMoving = t.Speed > 0.3f;
            if (t.Speed < target) t.Speed = MathF.Min(target, t.Speed + Accel * dt);
            else t.Speed = MathF.Max(target, t.Speed - 1.1f * dt);
            if (limit > 0.4f && t.Speed < 0.6f) t.Speed = MathF.Min(0.6f, limit / dt);   // creep the last bit
            float step = MathF.Min(t.Speed * dt, MathF.Max(0, limit));
            t.Head += step;
            if (limit <= 0.4f) t.Speed = 0;
            if (t.Speed < 0.1f && t.Head < t.PathEnd - 0.5f) { t.Waited += dt; t.WaitedTotal += dt; if (wasMoving) SignalStops++; }
            // let go of what the tail has cleared
            float tail = t.Head - t.Length - 3;
            for (int i = t.Held.Count - 1; i >= 0; i--)
                if (t.Held[i].end < tail) { int b = t.Held[i].block; if (_owner[b] == t.Id) _owner[b] = -1; t.Held.RemoveAt(i); }
            Guard(t, t.Speed > 0.5f ? MathF.Max(150, t.Speed * 28) : 0);
            if (t.Head >= t.PathEnd - 0.5f)
            {
                t.Speed = 0; t.Arrived = true;
                if (t.LeavesMap)
                {
                    Release(t);
                    t.Outside = true;
                    t.PortalNode = _net.EndNode(t.Trail[^1]);
                }
                else Rebase(t);
                Reached?.Invoke(t);
            }
        }
    }

    /// <summary>Closes the level crossings under the train and those it is about to reach.</summary>
    void Guard(Train t, float look)
    {
        float from = t.Head - t.Length - 5, to = MathF.Min(t.Head + look, MathF.Min(t.Authority, t.PathEnd) + 3);
        for (int i = 0; i < t.Trail.Count; i++)
        {
            int dt = t.Trail[i];
            var tr = _net.Tracks[dt >> 1];
            if (tr.Crossings.Count == 0) continue;
            float a = t.Cum[i];
            if (a > to || a + tr.Length < from) continue;
            foreach (var (s, node) in tr.Crossings)
            {
                float d = a + _net.UOf(dt, s);
                if (d >= from && d <= to) _closed[node] = Now + 3;
            }
        }
    }

    // ---------------------------------------------------------------- drawing and checks

    /// <summary>Where a point d metres along the train's trail is (for drawing each carriage).</summary>
    public Vector2 PointAt(Train t, float d, out Vector2 dir, out float height)
    {
        int i = t.Trail.Count - 1;
        while (i > 0 && d < t.Cum[i]) i--;
        return _net.PointOn(t.Trail[i], d - t.Cum[i], out dir, out height);
    }

    /// <summary>Self-check for tests: every block has at most one train, and each train holds the blocks under it.</summary>
    public string Verify()
    {
        foreach (var t in Trains)
        {
            if (!t.Alive || t.Outside) continue;
            for (float d = MathF.Max(t.Cum[0], t.Head - t.Length); d <= t.Head; d += 10)
            {
                int i = IndexAt(t, d);
                if (i < 0) continue;
                int b = _net.BlockAt(t.Trail[i], d - t.Cum[i], out _);
                if (_owner[b] != t.Id) { BlockClashes++; return $"Train {t.Id} is in a block held by {_owner[b]}"; }
            }
        }
        return null;
    }
}
