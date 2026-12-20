using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Transport;

public enum StopKind : byte { Bus, Tram, TaxiRank, Station }
public enum TransitMode : byte { Bus, Tram, Train }

/// <summary>A bus stop, tram stop or taxi rank beside a road. Serves both directions.</summary>
public sealed class Stop
{
    public int Id;
    public bool Alive = true;
    public StopKind Kind;
    public int Seg;
    public float S;
    public Vector2 Pos;        // on the kerb, where people wait
    public string Name;
    public readonly List<int> Waiting = new();   // trip ids
    public int BoardedToday, BoardedTotal;
    public readonly List<int> Cabs = new();      // ranks: idle cabs, first in line first
    public int RankSpaces = 4;
    public int Station = -1;   // railway station this stop is the way in to
    public int Portal = -1;    // or the railway node at the edge of the map: the rest of the country
}

/// <summary>A bus or tram line: stops in order, a timetable by time of day, vehicles and a fare.</summary>
public sealed class Line
{
    public int Id;
    public bool Alive = true;
    public string Name;
    public TransitMode Mode;
    public int Color;
    public readonly List<int> Stops = new();
    public bool Circular;
    public float[] Headway = { 10, 15, 20, 30 };   // minutes: peak, off-peak, evening, Sunday
    public int Vehicles = 4;
    public float Fare = 2.0f;
    public bool DoubleDeckers;
    public int Cars = 4;       // trains: 3 to 8 carriages

    // derived from the network and live running
    public int[][] Pattern = Array.Empty<int[]>();       // stop ids, per direction
    public float[][] LegTime = Array.Empty<float[]>();   // seconds from stop i to i+1 (live estimate)
    public float[][] Offset = Array.Empty<float[]>();    // seconds after the run starts that it leaves stop i
    public List<double>[] Starts = Array.Empty<List<double>>();
    public int[] NextStart = Array.Empty<int>();
    public float CycleSeconds;
    public int Allocated;      // vehicles actually given to the line (depot space and drivers)
    public bool Ok;
    public string Problem;
    public bool[] Mask;        // trams: roads with rails

    // statistics
    public int BoardingsToday, BoardingsYesterday, RunsToday;
    public double FaresToday, FaresMonth, CostMonth;
    public double LateSum; public int LateCount, OnTime, Early;
    public double LoadSum; public int LoadSamples;
    public int Capacity => Mode == TransitMode.Train ? Cars * TransitSystem.SeatsPerCar : Mode == TransitMode.Tram ? 200 : DoubleDeckers ? 80 : 45;
    public float Punctuality => LateCount == 0 ? 1 : OnTime / (float)LateCount;
    public float AvgLoad => LoadSamples == 0 ? 0 : (float)(LoadSum / LoadSamples);
    public int SuggestedVehicles => CycleSeconds <= 0 ? 1 : (int)MathF.Ceiling(CycleSeconds / (Math.Min(Headway[0], Headway[1]) * 60));
}

public enum VehState : byte { Depot, Deadhead, Layover, Service, ToDepot }

public sealed class TransitVehicle
{
    public int Id;
    public int Line;
    public int Depot;              // building
    public VehState State;
    public int Pattern, Index;     // heading for stop Pattern[Index]
    public int Traffic = -1;       // vehicle in the traffic sim while on the road
    public readonly List<int> Riders = new();
    public double RunStart;        // timetabled start of this run
    public double LegStart;        // when it left the previous stop
    public int AtStop = -1;        // terminus while laid over
    public bool Retired;           // line lost a vehicle: goes back to the depot
    public Rail.Train Train;       // trains run on the railway, not in traffic
    public readonly List<Rail.Party> In = new();   // people from outside the town on board
    public int Out;                // people on board who are leaving the town
    public bool Via;               // on its way from the depot by way of another station (to change ends)
    public int Extra => Out + In.Sum(g => g.Count);
}

/// <summary>Someone waiting for, or riding, a particular line between two stops.</summary>
public sealed class Rider
{
    public int Trip, Person;
    public int Line, Pattern, BoardStop, AlightStop;
    public double WaitSince;
    public int Vehicle = -1;
    public float Patience;
}

/// <summary>
/// Buses and trams: timetables built from the lines, vehicles that run them through real traffic
/// (trams only on roads with rails), stops where riders board in queue order, fares and costs.
/// </summary>
public sealed partial class TransitSystem
{
    readonly City _c;
    public readonly List<Stop> Stops = new();
    public readonly List<Line> Lines = new();
    public readonly List<TransitVehicle> Vehicles = new();
    public readonly Dictionary<int, Rider> Riders = new();   // by trip id
    readonly Dictionary<int, int> _byTraffic = new();          // traffic vehicle id -> transit vehicle
    public int Version;            // stops/lines changed (planner caches)
    int _builtFor = -1, _builtDay = -1;
    double _nextCheck;
    public const int TripBase = 1_000_000_000;     // traffic trip ids: -(TripBase + vehicle)
    public Raptor Planner;

    public event Action<int> Alighted;        // trip id: rider got off at their stop
    public event Action<int> GaveUp;          // trip id: waited too long

    // statistics
    public int BoardingsToday, GaveUpToday;

    public TransitSystem(City c) { _c = c; Planner = new Raptor(this, c); }

    // ---------------------------------------------------------------- building

    public static readonly string[] StopNames = { "Market Place", "Town Hall", "Bus Station", "Infirmary", "Canal Basin", "Mill Brow", "Church Lane", "Victoria Park", "Station Approach", "The Crescent", "Brook Bridge", "Moorside", "Weavers Green", "Albert Square", "Fold Road", "Hollins Cross", "Clough Head", "Spinners Arms", "Peel Park", "Library", "Cotton Exchange", "Rope Walk", "Chapel Fold", "Highfield" };

    public Stop AddStop(Vector2 p, StopKind kind, out string error)
    {
        error = null;
        var net = _c.Roads;
        int seg = net.NearestSegment(p, 25, out float s);
        if (seg < 0) { error = "Put stops beside a road"; return null; }
        var rs = net.Segments[seg];
        if (rs.Type == RoadType.RoundaboutRing) { error = "Not on a roundabout"; return null; }
        if (kind == StopKind.Tram && !rs.Tram) { error = "Tram stops need tram rails — lay track first"; return null; }
        float margin = Math.Min(14, rs.Length * 0.3f);
        s = Math.Clamp(s, margin, rs.Length - margin);
        foreach (var o in Stops)
            if (o.Alive && o.Kind == kind && Vector2.Distance(o.Pos, rs.Center.PointAt(s)) < 60) { error = "Too close to another stop"; return null; }
        int side = Geo.Cross(rs.Center.DirAt(s), p - rs.Center.PointAt(s)) < 0 ? 1 : -1;
        var st = new Stop { Id = Stops.Count, Kind = kind, Seg = seg, S = s, Pos = _c.Walk.Kerb(seg, s, side).Pos };
        st.Name = kind == StopKind.TaxiRank ? $"Taxi rank, {_c.StreetName(seg)}" : UniqueName(st);
        Stops.Add(st);
        Version++;
        return st;
    }

    string UniqueName(Stop st)
    {
        var used = Stops.Where(o => o.Alive && o.Id != st.Id).Select(o => o.Name).ToHashSet();
        foreach (var n in StopNames.OrderBy(n => Rng.Hash(st.Id, n[0] * 31 + n[^1] * 7 + n.Length))) if (!used.Contains(n)) return n;
        return _c.StreetName(st.Seg);
    }

    public void RemoveStop(int id)
    {
        var st = Stops[id];
        if (!st.Alive) return;
        st.Alive = false;
        foreach (var l in Lines) if (l.Alive && l.Stops.Remove(id)) MarkDirty(l);
        foreach (var t in st.Waiting.ToList()) DropRider(t, true);
        Version++;
    }

    public Line AddLine(TransitMode mode, IEnumerable<int> stops, bool circular = false)
    {
        var l = new Line { Id = Lines.Count, Mode = mode, Circular = circular, Color = Lines.Count % 8 };
        l.Stops.AddRange(stops);
        l.Name = mode == TransitMode.Tram ? $"T{Lines.Count(x => x.Alive && x.Mode == TransitMode.Tram) + 1}" : $"{Lines.Count(x => x.Alive && x.Mode == TransitMode.Bus) + 1}";
        if (mode == TransitMode.Tram) { l.Headway = new float[] { 8, 12, 15, 20 }; l.Fare = 2.5f; l.Vehicles = 3; }
        if (mode == TransitMode.Train) { l.Name = $"R{Lines.Count(x => x.Alive && x.Mode == TransitMode.Train) + 1}"; l.Headway = new float[] { 15, 20, 30, 30 }; l.Fare = 3.0f; l.Vehicles = 2; }
        Lines.Add(l);
        MarkDirty(l);
        return l;
    }

    public void RemoveLine(int id)
    {
        var l = Lines[id];
        if (!l.Alive) return;
        l.Alive = false;
        foreach (var r in Riders.Values.Where(r => r.Line == id).ToList()) DropRider(r.Trip, true);
        foreach (var v in Vehicles.Where(v => v.Line == id)) v.Retired = true;
        Version++;
    }

    public void MarkDirty(Line l) { _builtFor = -1; Version++; }
    /// <summary>Rebuilds lines and timetables at once (fast-forward never ticks the transport system).</summary>
    public void RebuildNow() => Rebuild();

    /// <summary>Keeps stops on the right piece of road when a road is split by a new junction.</summary>
    public void OnSegmentSplit(int oldSeg, int s1, int s2, float tSplit)
    {
        var net = _c.Roads;
        var old = net.Segments[oldSeg];
        foreach (var st in Stops)
        {
            if (!st.Alive || st.Seg != oldSeg) continue;
            float t = old.Center.TAt(st.S);
            if (t <= tSplit) { st.Seg = s1; st.S = net.Segments[s1].Center.SAtT(t / tSplit); }
            else { st.Seg = s2; st.S = net.Segments[s2].Center.SAtT((t - tSplit) / (1 - tSplit)); }
        }
    }

    /// <summary>Stops whose road was rebuilt find the new road under them, or are removed.</summary>
    void Reattach()
    {
        var net = _c.Roads;
        foreach (var st in Stops)
        {
            if (!st.Alive || st.Kind == StopKind.Station || (st.Seg < net.Segments.Count && net.Segments[st.Seg].Alive)) continue;
            int seg = net.NearestSegment(st.Pos, 25, out float s);
            if (seg < 0 || (st.Kind == StopKind.Tram && !net.Segments[seg].Tram)) { RemoveStop(st.Id); continue; }
            st.Seg = seg; st.S = s;
        }
    }

    /// <summary>Recomputes every line's directions, running times and today's timetable.</summary>
    void Rebuild()
    {
        var net = _c.Roads;
        Reattach();
        SyncRailStops();
        _builtFor = BuiltKey;
        _builtDay = _c.Clock.Day;
        AllocateVehicles();
        foreach (var l in Lines)
        {
            if (!l.Alive) continue;
            l.Ok = false; l.Problem = null;
            var stops = l.Stops.Where(s => Stops[s].Alive).ToList();
            if (stops.Count < 2) { l.Problem = "Needs at least two stops"; l.Pattern = Array.Empty<int[]>(); continue; }
            if (l.Mode == TransitMode.Train && l.Circular) { l.Circular = false; }
            if (l.Mode == TransitMode.Tram)
            {
                l.Mask = new bool[net.Segments.Count];
                foreach (var s in net.Segments) if (s.Alive && s.Tram) l.Mask[s.Id] = true;
            }
            else l.Mask = null;
            var pats = new List<int[]>();
            if (l.Circular) { var c = new List<int>(stops) { stops[0] }; pats.Add(c.ToArray()); }
            else { pats.Add(stops.ToArray()); var back = new List<int>(stops); back.Reverse(); pats.Add(back.ToArray()); }
            var oldLeg = l.LegTime;
            l.Pattern = pats.ToArray();
            l.LegTime = new float[pats.Count][];
            l.Offset = new float[pats.Count][];
            bool ok = true;
            for (int p = 0; p < pats.Count && ok; p++)
            {
                var ps = pats[p];
                l.LegTime[p] = new float[ps.Length - 1];
                for (int i = 0; i < ps.Length - 1; i++)
                {
                    float t = EstimateLeg(l, Stops[ps[i]], Stops[ps[i + 1]]);
                    if (t < 0) { ok = false; l.Problem = l.Mode == TransitMode.Train ? $"No track from {Stops[ps[i]].Name} to {Stops[ps[i + 1]].Name}" : $"Can't drive from {Stops[ps[i]].Name} to {Stops[ps[i + 1]].Name}" + (l.Mode == TransitMode.Tram ? " on rails" : ""); break; }
                    // keep what running has taught us if the leg is unchanged
                    if (oldLeg.Length > p && oldLeg[p].Length == ps.Length - 1 && oldLeg[p][i] > 0) t = oldLeg[p][i];
                    l.LegTime[p][i] = t;
                }
            }
            if (!ok) { l.Pattern = Array.Empty<int[]>(); continue; }
            if (l.Mode == TransitMode.Train) l.Problem = RailProblem(l);
            else if (!_c.Services.Built(l.Mode == TransitMode.Tram ? ServiceType.TramDepot : ServiceType.BusDepot).Any())
            { l.Problem = l.Mode == TransitMode.Tram ? "Needs a tram depot" : "Needs a bus depot"; }
            if (l.Problem == null && l.Allocated == 0) l.Problem = l.Mode == TransitMode.Train ? "No trains available (each depot holds six)" : "No vehicles available (depot full or short of drivers)";
            RecomputeOffsets(l);
            BuildTimetable(l);
            l.Ok = l.Problem == null;
        }
        // vehicles whose line changed shape go back to the start
        foreach (var v in Vehicles)
        {
            var l = Lines[v.Line];
            if (!l.Alive || !l.Ok) { v.Retired = true; continue; }
            if (v.Pattern >= l.Pattern.Length || v.Index >= l.Pattern[v.Pattern].Length) { v.Pattern = 0; v.Index = Math.Min(1, l.Pattern[0].Length - 1); }
        }
        Planner.Invalidate();
    }

    float EstimateLeg(Line l, Stop a, Stop b)
    {
        if (l.Mode == TransitMode.Train) return EstimateRailLeg(a, b);
        var router = _c.Router;
        double best = double.PositiveInfinity;
        foreach (int dir in new[] { 1, -1 })
        {
            int sd = LaneGraph.SegDir(a.Seg, dir);
            if (!router.Valid(sd)) continue;
            var r = router.RouteOnward(sd, a.S, b.Seg, b.S, l.Mask, out double t);
            if (r == null) continue;
            // add the rest of the first road
            var rs = _c.Roads.Segments[a.Seg];
            if (r.Length > 1) t += (dir > 0 ? rs.Length - a.S : a.S) / rs.RT.Speed;
            else t = Math.Abs(b.S - a.S) / rs.RT.Speed;
            if (t < best) best = t;
        }
        if (double.IsInfinity(best)) return -1;
        return (float)(best * 1.1 + 6); // pulling in and out, junction waits
    }

    static float DwellEstimate(Line l) => l.Mode == TransitMode.Train ? 45 : l.Mode == TransitMode.Tram ? 20 : 25;

    void RecomputeOffsets(Line l)
    {
        float cycle = 0;
        for (int p = 0; p < l.Pattern.Length; p++)
        {
            var off = new float[l.Pattern[p].Length];
            float t = 0;
            for (int i = 0; i < off.Length; i++)
            {
                off[i] = t;
                if (i < off.Length - 1) t += DwellEstimate(l) + l.LegTime[p][i];
            }
            l.Offset[p] = off;
            cycle += t + 300; // five-minute layover at each end
        }
        l.CycleSeconds = cycle;
    }

    /// <summary>The headway (minutes) at a time of day, or 0 when nothing runs.</summary>
    public static float HeadwayAt(Line l, double daySeconds, DayOfWeek dow)
    {
        double h = daySeconds / 3600;
        if (dow == DayOfWeek.Sunday) return h >= 8 && h < 22.5 ? l.Headway[3] : 0;
        if (h < 6 || h >= 23.5) return 0;
        bool sat = dow == DayOfWeek.Saturday;
        if (!sat && ((h >= 7 && h < 9.5) || (h >= 16 && h < 18.5))) return l.Headway[0];
        if (h >= 18.5) return l.Headway[2];
        return l.Headway[1];
    }

    void BuildTimetable(Line l)
    {
        int day = _c.Clock.Day;
        double dayStart = GameClock.At(day, 0);
        var dow = GameClock.Epoch.AddDays(day).DayOfWeek;
        l.Starts = new List<double>[l.Pattern.Length];
        l.NextStart = new int[l.Pattern.Length];
        int vehicles = Math.Max(1, l.Allocated);
        // a line can't run more often than its vehicles can go round
        float minHeadway = l.CycleSeconds / vehicles / 60f;
        for (int p = 0; p < l.Pattern.Length; p++)
        {
            var list = new List<double>();
            double t = 6 * 3600 + p * 120;
            while (t < 24 * 3600)
            {
                float h = HeadwayAt(l, t, dow);
                if (h <= 0) { t += 300; continue; }
                list.Add(dayStart + t);
                t += Math.Max(h, minHeadway) * 60;
            }
            l.Starts[p] = list;
            double now = _c.Clock.Seconds;
            int k = 0;
            while (k < list.Count && list[k] < now - 60) k++;
            l.NextStart[p] = k;
        }
    }

    /// <summary>Splits the depots' vehicles (limited by space and drivers on staff) between lines.</summary>
    void AllocateVehicles()
    {
        foreach (var mode in new[] { TransitMode.Bus, TransitMode.Tram })
        {
            var type = mode == TransitMode.Tram ? ServiceType.TramDepot : ServiceType.BusDepot;
            int pool = 0;
            foreach (var d in _c.Services.Built(type)) pool += (int)(ServiceInfo.Get(type).Units * Math.Min(1, _c.Services.Staffing(d) * 1.15f));
            foreach (var l in Lines.Where(x => x.Alive && x.Mode == mode).OrderBy(x => x.Id))
            {
                l.Allocated = Math.Min(l.Vehicles, pool);
                pool -= l.Allocated;
            }
        }
        int trains = _c.Rail.Net.Depots.Count(d => d.Alive) * Rail.RailNetwork.DepotTrains;
        foreach (var l in Lines.Where(x => x.Alive && x.Mode == TransitMode.Train).OrderBy(x => x.Id))
        {
            l.Allocated = Math.Min(l.Vehicles, trains);
            trains -= l.Allocated;
        }
        // add or retire vehicles to match
        foreach (var l in Lines)
        {
            int have = Vehicles.Count(v => v.Line == l.Id && !v.Retired);
            int want = l.Alive ? l.Allocated : 0;
            for (; have < want; have++)
            {
                int depotId = l.Mode == TransitMode.Train ? NearestRailDepot(l) : NearestDepot(l)?.Id ?? -1;
                if (depotId < 0) break;
                Vehicles.Add(new TransitVehicle { Id = Vehicles.Count, Line = l.Id, Depot = depotId, State = VehState.Depot });
            }
            foreach (var v in Vehicles.Where(v => v.Line == l.Id && !v.Retired).Skip(want)) v.Retired = true;
        }
    }

    Building NearestDepot(Line l)
    {
        var type = l.Mode == TransitMode.Tram ? ServiceType.TramDepot : ServiceType.BusDepot;
        var first = l.Stops.Count > 0 ? Stops[l.Stops[0]].Pos : Vector2.Zero;
        return _c.Services.Built(type).OrderBy(b => Vector2.Distance(b.Centre, first)).FirstOrDefault();
    }

    // ---------------------------------------------------------------- running

    public void Tick(double now)
    {
        if (_builtFor != BuiltKey || _builtDay != _c.Clock.Day) Rebuild();
        if (now < _nextCheck) return;
        _nextCheck = now + 5;
        var dow = GameClock.Epoch.AddDays(_c.Clock.Day).DayOfWeek;
        double daySec = now - GameClock.At(_c.Clock.Day, 0);
        foreach (var l in Lines)
        {
            if (!l.Alive || !l.Ok) continue;
            bool done = Enumerable.Range(0, l.Pattern.Length).All(p => l.NextStart[p] >= l.Starts[p].Count);
            bool serviceSoon = !done && (HeadwayAt(l, daySec + 1200, dow) > 0 || HeadwayAt(l, daySec, dow) > 0);
            // morning: vehicles leave the depot for the ends of the line
            if (serviceSoon)
            {
                int k = 0;
                foreach (var v in Vehicles)
                {
                    if (v.Line != l.Id || v.Retired) continue;
                    if (v.State == VehState.Depot) SendToStart(v, l, k % l.Pattern.Length);
                    k++;
                }
            }
            for (int p = 0; p < l.Pattern.Length; p++) Dispatch(l, p, now, dow);
        }
        foreach (var v in Vehicles)
        {
            var l = Lines[v.Line];
            bool finished = !l.Alive || !l.Ok || v.Retired || (l.NextStart.Length > 0 && l.NextStart.All(i => i >= 0) &&
                            Enumerable.Range(0, l.Pattern.Length).All(p => l.NextStart[p] >= l.Starts[p].Count));
            if (v.State == VehState.Layover && finished) SendToDepot(v);
        }
        // riders who have waited too long give up
        foreach (var r in Riders.Values.Where(r => r.Vehicle < 0 && now - r.WaitSince > r.Patience).ToList())
        {
            GaveUpToday++;
            DropRider(r.Trip, false);
            GaveUp?.Invoke(r.Trip);
        }
    }

    void Dispatch(Line l, int p, double now, DayOfWeek dow)
    {
        var starts = l.Starts[p];
        int k = l.NextStart[p];
        // skip runs that are hopelessly late
        while (k < starts.Count && now - starts[k] > Math.Max(600, HeadwayAt(l, starts[k] - GameClock.At(_c.Clock.Day, 0), dow) * 60)) k++;
        l.NextStart[p] = k;
        if (k >= starts.Count || now < starts[k]) return;
        int term = l.Pattern[p][0];
        var v = Vehicles.FirstOrDefault(x => x.Line == l.Id && !x.Retired && x.State == VehState.Layover && x.AtStop == term && x.Pattern == p);
        if (v == null) return;
        if (!StartRun(v, l, p, starts[k], now)) return;
        l.NextStart[p] = k + 1;
        l.RunsToday++;
    }

    byte KindOf(Line l) => l.Mode == TransitMode.Tram ? VehicleKind.Tram : l.DoubleDeckers ? VehicleKind.DoubleDecker : VehicleKind.Bus;

    int[] BestRouteFrom(int seg, float s, Stop to, bool[] mask)
    {
        int[] best = null; double bt = double.PositiveInfinity;
        foreach (int dir in new[] { 1, -1 })
        {
            int sd = LaneGraph.SegDir(seg, dir);
            if (!_c.Router.Valid(sd)) continue;
            var r = _c.Router.RouteOnward(sd, s, to.Seg, to.S, mask, out double t);
            if (r == null) continue;
            var rs = _c.Roads.Segments[seg];
            t += r.Length > 1 ? (dir > 0 ? rs.Length - s : s) / rs.RT.Speed : 0;
            if (t < bt) { bt = t; best = r; }
        }
        return best;
    }

    int SpawnAt(TransitVehicle v, Line l, int seg, float s, Stop to)
    {
        var route = BestRouteFrom(seg, s, to, l.Mask);
        if (route == null) return -1;
        int id = _c.Traffic.Spawn(route, s, to.Seg, to.S, -(TripBase + v.Id), l.Color, KindOf(l));
        if (id < 0) return -1;
        var tv = _c.Traffic.Vehicles[id];
        tv.Persistent = true; tv.Mask = l.Mask;
        _byTraffic[id] = v.Id;
        v.Traffic = id;
        return id;
    }

    void SendToStart(TransitVehicle v, Line l, int pattern)
    {
        if (l.Mode == TransitMode.Train) { RailSendToStart(v, l, pattern); return; }
        var depot = _c.Zones.Buildings[v.Depot];
        var term = Stops[l.Pattern[pattern][0]];
        v.Pattern = pattern; v.Index = 0;
        // trams leave the depot on rails: use the nearest tracked road to the depot
        int seg = depot.Seg; float s = depot.CentreS;
        if (l.Mask != null && !l.Mask[seg]) { seg = term.Seg; s = term.S; }
        if (seg == term.Seg && Math.Abs(s - term.S) < 1) { Layover(v, term.Id, pattern); return; }
        if (SpawnAt(v, l, seg, s, term) < 0) return;
        v.State = VehState.Deadhead;
    }

    void SendToDepot(TransitVehicle v)
    {
        if (Lines[v.Line].Mode == TransitMode.Train) { RailSendToDepot(v); return; }
        var depot = _c.Zones.Buildings[v.Depot];
        var l = Lines[v.Line];
        var at = v.AtStop >= 0 ? Stops[v.AtStop] : null;
        if (at == null || (l.Mask != null && !l.Mask[depot.Seg])) { v.State = VehState.Depot; v.AtStop = -1; return; }
        var target = new Stop { Seg = depot.Seg, S = depot.CentreS };
        if (SpawnAt(v, l, at.Seg, at.S, target) < 0) return;
        v.State = VehState.ToDepot;
    }

    void Layover(TransitVehicle v, int stop, int pattern)
    {
        if (v.Traffic >= 0) { _c.Traffic.Park(v.Traffic); _byTraffic.Remove(v.Traffic); v.Traffic = -1; }
        v.State = VehState.Layover; v.AtStop = stop; v.Pattern = pattern; v.Index = 0;
    }

    bool StartRun(TransitVehicle v, Line l, int p, double start, double now)
    {
        if (l.Mode == TransitMode.Train) return RailStartRun(v, l, p, start, now);
        var first = Stops[l.Pattern[p][0]];
        var next = Stops[l.Pattern[p][1]];
        v.Pattern = p; v.Index = 1; v.RunStart = start;
        if (SpawnAt(v, l, first.Seg, first.S, next) < 0) return false;
        v.State = VehState.Service;
        // serve the first stop as it leaves
        float dwell = Serve(v, l, first, 0, now);
        _c.Traffic.Vehicles[v.Traffic].Dwell = dwell;
        v.LegStart = now + dwell;
        return true;
    }

    /// <summary>Traffic says one of our vehicles reached where it was going.</summary>
    public void OnReached(Vehicle tv)
    {
        if (!_byTraffic.TryGetValue(tv.Id, out int vid)) return;
        var v = Vehicles[vid];
        var l = Lines[v.Line];
        double now = _c.Clock.Seconds;
        switch (v.State)
        {
            case VehState.Deadhead:
                Layover(v, l.Pattern[v.Pattern][0], v.Pattern);
                break;
            case VehState.ToDepot:
                _c.Traffic.Park(tv.Id); _byTraffic.Remove(tv.Id); v.Traffic = -1;
                v.State = VehState.Depot; v.AtStop = -1;
                break;
            case VehState.Service:
            {
                var pat = l.Pattern[v.Pattern];
                var stop = Stops[pat[v.Index]];
                // learn the running time of this leg (feeds the timetable and the planner)
                double leg = now - v.LegStart;
                if (leg > 5 && leg < 3600)
                {
                    ref float lt = ref l.LegTime[v.Pattern][v.Index - 1];
                    lt = lt * 0.85f + (float)leg * 0.15f;
                }
                // punctuality against the timetable (arriving up to 1 min early or 5 min late is "on time")
                double late = now - (v.RunStart + l.Offset[v.Pattern][v.Index]);
                l.LateSum += late; l.LateCount++;
                if (late > -60 && late < 300) l.OnTime++;
                float dwell = Serve(v, l, stop, v.Index, now);
                // timing points: early vehicles wait so they don't bunch
                if (v.Index % 4 == 0 && late < -30) dwell += (float)-late;
                if (v.Index == pat.Length - 1)
                {
                    int nextP = l.Circular ? 0 : 1 - v.Pattern;
                    if (v.Retired) { v.AtStop = stop.Id; SendToDepotFromRoad(v, tv); }
                    else Layover(v, l.Pattern[nextP][0], nextP);
                    break;
                }
                v.Index++;
                var to = Stops[pat[v.Index]];
                var route = OnwardRoute(tv, to, l.Mask);
                while (route == null && v.Index < pat.Length - 1)
                {
                    // can't get to this stop any more: skip it
                    v.Index++; to = Stops[pat[v.Index]];
                    route = OnwardRoute(tv, to, l.Mask);
                }
                if (route == null || !_c.Traffic.Redirect(tv.Id, route, to.Seg, to.S, dwell))
                {
                    int nextP = l.Circular ? 0 : 1 - v.Pattern;
                    Layover(v, l.Pattern[nextP][0], nextP);
                    break;
                }
                v.LegStart = now + dwell;
                break;
            }
        }
    }

    void SendToDepotFromRoad(TransitVehicle v, Vehicle tv)
    {
        _c.Traffic.Park(tv.Id); _byTraffic.Remove(tv.Id); v.Traffic = -1;
        v.State = VehState.Layover;
        SendToDepot(v);
    }

    int[] OnwardRoute(Vehicle tv, Stop to, bool[] mask)
    {
        int sd = _c.Traffic.SegDirOf(tv, out float s);
        if (sd < 0) return null;
        return _c.Router.RouteOnward(sd, s, to.Seg, to.S, mask, out _);
    }

    /// <summary>Lets riders off and on. Returns the dwell time in seconds.</summary>
    float Serve(TransitVehicle v, Line l, Stop stop, int index, double now)
    {
        int off = 0, on = 0;
        for (int i = v.Riders.Count - 1; i >= 0; i--)
        {
            if (!Riders.TryGetValue(v.Riders[i], out var r)) { v.Riders.RemoveAt(i); continue; }
            if (r.AlightStop != stop.Id) continue;
            v.Riders.RemoveAt(i);
            Riders.Remove(r.Trip);
            off++;
            Alighted?.Invoke(r.Trip);
        }
        var pat = l.Pattern[v.Pattern];
        if (l.Mode == TransitMode.Train) ServeOutside(v, l, stop, index, now, ref on, ref off);
        for (int i = 0; i < stop.Waiting.Count && v.Riders.Count + v.Extra < l.Capacity; i++)
        {
            if (!Riders.TryGetValue(stop.Waiting[i], out var r)) { stop.Waiting.RemoveAt(i--); continue; }
            if (r.Line != l.Id || r.Pattern != v.Pattern) continue;
            // only if this vehicle still goes on to their stop
            int at = Array.IndexOf(pat, r.AlightStop, index + 1);
            if (at < 0) continue;
            stop.Waiting.RemoveAt(i--);
            r.Vehicle = v.Id;
            v.Riders.Add(r.Trip);
            on++;
            PayFare(l, _c.Pop.Persons[r.Person]);
        }
        stop.BoardedToday += on; stop.BoardedTotal += on;
        l.BoardingsToday += on; BoardingsToday += on;
        l.LoadSum += (v.Riders.Count + v.Extra) / (float)l.Capacity; l.LoadSamples++;
        if (l.Mode == TransitMode.Train) return 30 + MathF.Min(60, (on + off) * 0.15f);
        float perOn = l.Mode == TransitMode.Tram ? 0.8f : 2.4f;
        return (on + off == 0 && index > 0 ? 4 : 10) + on * perOn + off * 1.2f;
    }

    void PayFare(Line l, People.Person p)
    {
        var co = _c.Council;
        if (p.Age >= 66) { co.PayConcession(co.ConcessionRate); l.CostMonth += co.ConcessionRate; return; }
        double fare = p.Age < 16 ? l.Fare * 0.5 : l.Fare;
        co.TakeFare(fare);
        l.FaresToday += fare; l.FaresMonth += fare;
    }

    /// <summary>Running costs, charged every game minute for each vehicle on the road.</summary>
    public void Minute()
    {
        foreach (var v in Vehicles)
        {
            if (v.Traffic < 0 && v.Train == null && v.State != VehState.Layover) continue;
            var l = Lines[v.Line];
            double c = l.Mode == TransitMode.Train ? l.Cars * Rail.Railway.RunPerCarMinute : l.Mode == TransitMode.Tram ? 1.1 : 0.5; // energy, maintenance
            _c.Council.PayFleet(c);
            l.CostMonth += c;
        }
    }

    /// <summary>Monthly vehicle leases.</summary>
    public void Month()
    {
        foreach (var l in Lines)
        {
            if (!l.Alive) continue;
            double lease = l.Allocated * (l.Mode == TransitMode.Train ? l.Cars * Rail.Railway.LeasePerCar : l.Mode == TransitMode.Tram ? 11_000 : l.DoubleDeckers ? 4_500 : 3_500);
            _c.Council.PayFleet(lease);
            l.CostMonth += lease;
        }
    }

    public void NewDay()
    {
        foreach (var l in Lines) { l.BoardingsYesterday = l.BoardingsToday; l.BoardingsToday = 0; l.FaresToday = 0; l.RunsToday = 0; }
        foreach (var s in Stops) s.BoardedToday = 0;
        BoardingsToday = 0; GaveUpToday = 0;
    }

    public void MonthReset() { foreach (var l in Lines) { l.FaresMonth = 0; l.CostMonth = 0; l.LateSum = 0; l.LateCount = 0; l.OnTime = 0; l.Early = 0; l.LoadSum = 0; l.LoadSamples = 0; } }

    /// <summary>A transit vehicle left the road unexpectedly (stuck or the road changed): put it back at its next stop.</summary>
    public void OnVehicleLost(int vid)
    {
        if (vid < 0 || vid >= Vehicles.Count) return;
        var v = Vehicles[vid];
        if (v.Traffic >= 0) { _byTraffic.Remove(v.Traffic); v.Traffic = -1; }
        var l = Lines[v.Line];
        // riders on board are set down (they carry on another way)
        foreach (var t in v.Riders.ToList()) { DropRider(t, false); GaveUp?.Invoke(t); }
        v.Riders.Clear();
        if (!l.Alive || !l.Ok || v.Retired) { v.State = VehState.Depot; v.AtStop = -1; return; }
        if (v.State is VehState.Service or VehState.Deadhead)
        {
            int nextP = l.Circular ? 0 : (v.State == VehState.Service ? 1 - v.Pattern : v.Pattern);
            if (nextP >= l.Pattern.Length) nextP = 0;
            Layover(v, l.Pattern[nextP][0], nextP);
        }
        else { v.State = VehState.Depot; v.AtStop = -1; }
    }

    // ---------------------------------------------------------------- riders

    public void Wait(int trip, int person, int line, int pattern, int boardStop, int alightStop, double now, float patience)
    {
        var r = new Rider { Trip = trip, Person = person, Line = line, Pattern = pattern, BoardStop = boardStop, AlightStop = alightStop, WaitSince = now, Patience = patience };
        Riders[trip] = r;
        Stops[boardStop].Waiting.Add(trip);
    }

    public void DropRider(int trip, bool notify)
    {
        if (!Riders.Remove(trip, out var r)) return;
        if (r.Vehicle < 0) Stops[r.BoardStop].Waiting.Remove(trip);
        else Vehicles[r.Vehicle].Riders.Remove(trip);
        if (notify) GaveUp?.Invoke(trip);
    }

    public bool IsWaiting(int trip) => Riders.TryGetValue(trip, out var r) && r.Vehicle < 0;
    public TransitVehicle VehicleOf(int trafficId) => _byTraffic.TryGetValue(trafficId, out int v) ? Vehicles[v] : null;

    /// <summary>After loading: vehicles start the day again from their depots.</summary>
    public void AfterLoad()
    {
        _byTraffic.Clear();
        Riders.Clear();
        foreach (var s in Stops) { s.Waiting.Clear(); s.Cabs.Clear(); }
        foreach (var v in Vehicles) { v.Traffic = -1; v.State = VehState.Depot; v.AtStop = -1; v.Riders.Clear(); v.Train = null; v.In.Clear(); v.Out = 0; }
        _c.Rail.AfterLoad();
        _builtFor = -1;
    }

    readonly Dictionary<(int line, int pattern), (int ver, List<Vector2> pts)> _routeCache = new();

    /// <summary>The line's route on the ground (for drawing), stop to stop along the roads it uses.</summary>
    public List<Vector2> RoutePoints(Line l, int pattern)
    {
        int ver = Version * 7919 + _c.Roads.Version + _c.Rail.Net.Version * 104729;
        if (_routeCache.TryGetValue((l.Id, pattern), out var hit) && hit.ver == ver) return hit.pts;
        var pts = new List<Vector2>();
        if (l.Mode == TransitMode.Train) { if (l.Pattern.Length > pattern) RailRoutePoints(l, pattern, pts); }
        else if (l.Pattern.Length > pattern)
        {
            var pat = l.Pattern[pattern];
            var net = _c.Roads;
            for (int i = 0; i < pat.Length - 1; i++)
            {
                var a = Stops[pat[i]]; var b = Stops[pat[i + 1]];
                var route = BestRouteFrom(a.Seg, a.S, b, l.Mode == TransitMode.Tram ? TramMask() : null);
                if (route == null) { pts.Add(a.Pos); pts.Add(b.Pos); continue; }
                for (int k = 0; k < route.Length; k++)
                {
                    var seg = net.Segments[LaneGraph.SegOf(route[k])];
                    int dir = LaneGraph.DirOf(route[k]);
                    float s0 = dir > 0 ? 0 : seg.Length, s1 = dir > 0 ? seg.Length : 0;
                    if (k == 0) s0 = a.S;
                    if (k == route.Length - 1) s1 = b.S;
                    var part = seg.Center.Slice(Math.Min(s0, s1), Math.Max(s0, s1), s1 < s0);
                    pts.AddRange(part.P);
                }
            }
        }
        _routeCache[(l.Id, pattern)] = (ver, pts);
        return pts;
    }

    bool[] TramMask()
    {
        var net = _c.Roads;
        var m = new bool[net.Segments.Count];
        foreach (var s in net.Segments) if (s.Alive && s.Tram) m[s.Id] = true;
        return m;
    }

    /// <summary>Which stops a home can walk to in about 5 minutes (400 m), for coverage.</summary>
    public bool Covered(Vector2 p, float radius = 400)
    {
        foreach (var s in Stops)
            if (s.Alive && s.Kind != StopKind.TaxiRank && Vector2.Distance(s.Pos, p) <= radius && Lines.Any(l => l.Alive && l.Ok && l.Stops.Contains(s.Id))) return true;
        return false;
    }
}
