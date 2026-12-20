using System.Numerics;

namespace Millbrook.Transport;

/// <summary>One part of a public transport journey: a walk, or a ride between two stops.</summary>
public struct JourneyLeg
{
    public bool Ride;
    public int FromStop, ToStop;   // -1 = the origin or destination door
    public int Line, Pattern;
    public double Depart, Arrive;  // planned
}

public sealed class Journey
{
    public readonly List<JourneyLeg> Legs = new();
    public double Depart, Arrive;
    public double Fare;
    public int Rides;
    public float WalkMetres;
    public double WaitSeconds;
    public double Duration => Arrive - Depart;
}

/// <summary>
/// RAPTOR (Round-bAsed Public Transit Optimized Router): finds the earliest arrival with up to
/// three rides, scanning each line pattern once per round, against the real timetable.
/// </summary>
public sealed class Raptor
{
    readonly TransitSystem _t;
    readonly City _c;
    int _builtVersion = -1;

    // index
    struct Pat { public int Line, P; public int[] Stops; }
    Pat[] _pats = Array.Empty<Pat>();
    List<(int pat, int idx)>[] _stopPats = Array.Empty<List<(int, int)>>();
    List<(int to, float metres)>[] _transfers = Array.Empty<List<(int, float)>>();
    int[] _stopIds = Array.Empty<int>();  // stops that some running line serves

    public const int Rounds = 3;
    public const float MaxAccess = 800, MaxTransfer = 300, WalkSpeed = 1.3f;
    public long Plans;

    public Raptor(TransitSystem t, City c) { _t = t; _c = c; }

    public void Invalidate() => _builtVersion = -1;

    void Build()
    {
        _builtVersion = _t.Version;
        var pats = new List<Pat>();
        foreach (var l in _t.Lines)
        {
            if (!l.Alive || !l.Ok) continue;
            for (int p = 0; p < l.Pattern.Length; p++) pats.Add(new Pat { Line = l.Id, P = p, Stops = l.Pattern[p] });
        }
        _pats = pats.ToArray();
        int n = _t.Stops.Count;
        _stopPats = new List<(int, int)>[n];
        _transfers = new List<(int, float)>[n];
        for (int i = 0; i < n; i++) { _stopPats[i] = new(); _transfers[i] = new(); }
        for (int k = 0; k < _pats.Length; k++)
            for (int i = 0; i < _pats[k].Stops.Length - 1; i++) // you can't board at the last stop
                _stopPats[_pats[k].Stops[i]].Add((k, i));
        var served = new HashSet<int>();
        foreach (var p in _pats) foreach (var s in p.Stops) served.Add(s);
        // the stop at the edge of the map is somewhere trains go, not somewhere to walk to
        _stopIds = served.Where(x => _t.Stops[x].Portal < 0).ToArray();
        foreach (var a in _stopIds)
            foreach (var b in _stopIds)
            {
                if (a == b) continue;
                float d = Vector2.Distance(_t.Stops[a].Pos, _t.Stops[b].Pos) * 1.25f;
                if (d <= MaxTransfer) _transfers[a].Add((b, d));
            }
    }

    public bool HasService
    {
        get { if (_builtVersion != _t.Version) Build(); return _pats.Length > 0; }
    }

    /// <summary>Earliest start of a run on this pattern that is at stop index i at or after time t (or NaN).</summary>
    double NextRun(Line l, int p, int i, double t)
    {
        var starts = l.Starts.Length > p ? l.Starts[p] : null;
        if (starts == null || starts.Count == 0) return double.NaN;
        double off = l.Offset[p][i];
        int lo = 0, hi = starts.Count;
        while (lo < hi) { int m = (lo + hi) >> 1; if (starts[m] + off >= t) hi = m; else lo = m + 1; }
        return lo < starts.Count ? starts[lo] : double.NaN;
    }

    /// <summary>The best journey from one point to another leaving at 'now', or null if transit doesn't help.</summary>
    public Journey Plan(Vector2 from, Vector2 to, double now)
    {
        if (_builtVersion != _t.Version) Build();
        if (_pats.Length == 0) return null;
        Plans++;
        int n = _t.Stops.Count;
        var arr = new double[Rounds + 1, n];
        for (int k = 0; k <= Rounds; k++) for (int s = 0; s < n; s++) arr[k, s] = double.PositiveInfinity;
        var best = new double[n]; Array.Fill(best, double.PositiveInfinity);
        // labels: how we got to a stop in round k (ride: pattern, board index, board time; or walk from a stop)
        var lblPat = new int[Rounds + 1, n]; var lblBoard = new int[Rounds + 1, n]; var lblRun = new double[Rounds + 1, n];
        var lblWalkFrom = new int[Rounds + 1, n];
        for (int k = 0; k <= Rounds; k++) for (int s = 0; s < n; s++) { lblPat[k, s] = -1; lblWalkFrom[k, s] = -1; }

        var marked = new HashSet<int>();
        foreach (var s in _stopIds)
        {
            float d = Vector2.Distance(from, _t.Stops[s].Pos) * 1.3f;
            if (d > MaxAccess) continue;
            arr[0, s] = now + d / WalkSpeed;
            best[s] = arr[0, s];
            marked.Add(s);
        }
        if (marked.Count == 0) return null;
        var egress = new Dictionary<int, double>();
        foreach (var s in _stopIds)
        {
            float d = Vector2.Distance(to, _t.Stops[s].Pos) * 1.3f;
            if (d <= MaxAccess) egress[s] = d / WalkSpeed;
        }
        if (egress.Count == 0) return null;
        double bestTarget = double.PositiveInfinity;

        for (int k = 1; k <= Rounds && marked.Count > 0; k++)
        {
            // which patterns to scan, from the earliest marked stop on each
            var queue = new Dictionary<int, int>();
            foreach (var s in marked)
                foreach (var (pat, idx) in _stopPats[s])
                    if (!queue.TryGetValue(pat, out int cur) || idx < cur) queue[pat] = idx;
            marked.Clear();
            foreach (var (pat, startIdx) in queue)
            {
                var P = _pats[pat];
                var l = _t.Lines[P.Line];
                double run = double.NaN; int boardIdx = -1;
                for (int i = startIdx; i < P.Stops.Length; i++)
                {
                    int s = P.Stops[i];
                    if (!double.IsNaN(run))
                    {
                        // arrival at this stop: the run's departure time here less the dwell
                        double a = run + l.Offset[P.P][i] - 10;
                        if (a < Math.Min(best[s], bestTarget))
                        {
                            arr[k, s] = a; best[s] = a;
                            lblPat[k, s] = pat; lblBoard[k, s] = boardIdx; lblRun[k, s] = run;
                            marked.Add(s);
                            if (egress.TryGetValue(s, out double e)) bestTarget = Math.Min(bestTarget, a + e);
                        }
                    }
                    if (i == P.Stops.Length - 1) break;
                    // can we catch an earlier run here?
                    double ready = arr[k - 1, s] + (k > 1 ? 45 : 0);
                    if (double.IsInfinity(ready)) continue;
                    if (!double.IsNaN(run) && ready > run + l.Offset[P.P][i]) continue;
                    double r = NextRun(l, P.P, i, ready);
                    if (!double.IsNaN(r) && (double.IsNaN(run) || r < run)) { run = r; boardIdx = i; }
                }
            }
            // short walks between nearby stops
            foreach (var s in marked.ToList())
                foreach (var (t, metres) in _transfers[s])
                {
                    double a = arr[k, s] + metres / WalkSpeed;
                    if (a < Math.Min(best[t], bestTarget) && a < arr[k, t])
                    {
                        arr[k, t] = a; best[t] = a;
                        lblPat[k, t] = -1; lblWalkFrom[k, t] = s;
                        marked.Add(t);
                        if (egress.TryGetValue(t, out double e)) bestTarget = Math.Min(bestTarget, a + e);
                    }
                }
        }

        // pick the best ending: arrival time plus a penalty for each change
        double bestCost = double.PositiveInfinity; int endStop = -1, endRound = -1;
        foreach (var (s, e) in egress)
            for (int k = 1; k <= Rounds; k++)
            {
                double a = arr[k, s];
                if (double.IsInfinity(a)) continue;
                double cost = a + e + (k - 1) * 300;
                if (cost < bestCost) { bestCost = cost; endStop = s; endRound = k; }
            }
        if (endStop < 0) return null;

        // walk back through the labels
        var legs = new List<JourneyLeg>();
        int stop = endStop, round = endRound;
        legs.Add(new JourneyLeg { Ride = false, FromStop = endStop, ToStop = -1, Depart = arr[endRound, endStop], Arrive = arr[endRound, endStop] + egress[endStop] });
        int guard = 0;
        while (round > 0 && guard++ < 20)
        {
            if (lblWalkFrom[round, stop] >= 0)
            {
                int from2 = lblWalkFrom[round, stop];
                legs.Add(new JourneyLeg { Ride = false, FromStop = from2, ToStop = stop, Depart = arr[round, from2], Arrive = arr[round, stop] });
                stop = from2;
                continue;
            }
            int pat = lblPat[round, stop];
            if (pat < 0) break;
            var P = _pats[pat];
            var l = _t.Lines[P.Line];
            int bi = lblBoard[round, stop];
            int boardStop = P.Stops[bi];
            double run = lblRun[round, stop];
            legs.Add(new JourneyLeg { Ride = true, FromStop = boardStop, ToStop = stop, Line = P.Line, Pattern = P.P, Depart = run + l.Offset[P.P][bi], Arrive = arr[round, stop] });
            stop = boardStop;
            round--;
        }
        if (round != 0) return null;
        legs.Add(new JourneyLeg { Ride = false, FromStop = -1, ToStop = stop, Depart = now, Arrive = arr[0, stop] });
        legs.Reverse();

        var j = new Journey { Depart = now, Arrive = legs[^1].Arrive };
        double prevArr = now;
        foreach (var lg in legs)
        {
            if (lg.Ride)
            {
                j.Rides++;
                j.Fare += _t.Lines[lg.Line].Fare;
                j.WaitSeconds += Math.Max(0, lg.Depart - prevArr);
            }
            else j.WalkMetres += (float)((lg.Arrive - lg.Depart) * WalkSpeed);
            prevArr = lg.Arrive;
            j.Legs.Add(lg);
        }
        if (j.Rides == 0) return null;
        return j;
    }
}
