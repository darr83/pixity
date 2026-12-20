using Millbrook.Roads;
using Millbrook.Traffic;

namespace Millbrook.Transport;

/// <summary>
/// Pedestrian crossings in use. Walkers book their crossing when they set off (they know when
/// they will get there), so drivers can be held without simulating every footstep:
/// a zebra is busy while anyone is on it; a push-button crossing runs a green man when someone
/// has asked for one (never sooner than 15 seconds after the last), and at traffic lights the
/// green man is a stage of the lights.
/// </summary>
public sealed class CrossingControl
{
    readonly City _c;
    sealed class State
    {
        public readonly List<(double a, double b)> Busy = new(); // people on a zebra
        public readonly List<double> Windows = new();            // green-man starts (push button)
        public long Used;
    }
    readonly Dictionary<int, State> _s = new();
    int _roadsVersion = -1;

    /// <summary>Drivers stop for someone this many seconds from stepping onto a zebra.</summary>
    public const float StepOutLead = 4f;
    public const float ButtonDelay = 3f, MinTrafficGreen = 15f, AfterGreen = 5f;
    /// <summary>People who have crossed at a marked crossing, and who had to wait for a green man.</summary>
    public long Crossed, Waited;
    public double WaitSeconds;

    public CrossingControl(City c) { _c = c; }

    State Get(int key)
    {
        if (_roadsVersion != _c.Roads.Version) { _s.Clear(); _roadsVersion = _c.Roads.Version; }
        if (!_s.TryGetValue(key, out var st)) _s[key] = st = new State();
        return st;
    }

    public Crossing KindOf(int key)
    {
        int seg = key >> 1;
        if (seg < 0 || seg >= _c.Roads.Segments.Count) return Crossing.None;
        var s = _c.Roads.Segments[seg];
        return s.Alive ? s.Cross[key & 1] : Crossing.None;
    }

    /// <summary>A walker will reach the crossing at time t and take crossSecs to get over. Returns how long they wait at the kerb first.</summary>
    public float Request(int key, double t, float crossSecs)
    {
        var kind = KindOf(key);
        if (kind == Crossing.None) return 0;
        var st = Get(key);
        st.Used++; Crossed++;
        double now = _c.Clock.Seconds;
        float wait = 0;
        if (kind == Crossing.Signal)
        {
            var seg = _c.Roads.Segments[key >> 1];
            float atLights = _c.Traffic.PedWait(seg.NodeAt(key & 1), t);
            if (atLights >= 0) wait = atLights;
            else
            {
                st.Windows.RemoveAll(w => w + 120 < now);
                // join a green man already asked for, or press the button
                double start = -1;
                foreach (var w in st.Windows) if (w + TrafficSim.PedGreen - 3 >= t && (start < 0 || w < start)) start = w;
                if (start < 0)
                {
                    start = t + ButtonDelay;
                    foreach (var w in st.Windows) start = Math.Max(start, w + TrafficSim.PedGreen + AfterGreen + MinTrafficGreen);
                    st.Windows.Add(start);
                }
                wait = (float)Math.Max(0, start - t);
            }
            if (wait > 0.5f) { Waited++; WaitSeconds += wait; }
        }
        else
        {
            if (st.Busy.Count > 64) st.Busy.RemoveAll(i => i.b < now);
            st.Busy.Add((t - StepOutLead, t + crossSecs));
        }
        return wait;
    }

    /// <summary>Must drivers wait at this crossing now?</summary>
    public bool Busy(int key, double now)
    {
        if (_roadsVersion != _c.Roads.Version || !_s.TryGetValue(key, out var st)) return false;
        if (st.Busy.Count > 0)
        {
            bool busy = false;
            for (int i = st.Busy.Count - 1; i >= 0; i--)
            {
                var (a, b) = st.Busy[i];
                if (b < now) st.Busy.RemoveAt(i);
                else if (a <= now) busy = true;
            }
            if (busy) return true;
        }
        foreach (var w in st.Windows)
            if (now >= w - 2 && now <= w + TrafficSim.PedGreen + AfterGreen) return true;
        return false;
    }

    /// <summary>For drawing a push-button crossing's lights: is the green man showing?</summary>
    public bool GreenMan(int key, double now)
    {
        var kind = KindOf(key);
        if (kind != Crossing.Signal) return false;
        var seg = _c.Roads.Segments[key >> 1];
        int node = seg.NodeAt(key & 1);
        if (_c.Roads.Nodes[node].Control == JunctionControl.Lights && _c.Traffic.PedWait(node, now) >= 0) return _c.Traffic.PedGreenAt(node, now);
        if (_roadsVersion != _c.Roads.Version || !_s.TryGetValue(key, out var st)) return false;
        foreach (var w in st.Windows) if (now >= w && now <= w + TrafficSim.PedGreen) return true;
        return false;
    }

    /// <summary>How many people have used a crossing since the roads last changed.</summary>
    public long UsedAt(int key) => _roadsVersion == _c.Roads.Version && _s.TryGetValue(key, out var st) ? st.Used : 0;
}
