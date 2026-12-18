using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Transport;

public enum CabState : byte { OffDuty, Idle, ToPickup, Loading, Hired, ToRank }

public sealed class Cab
{
    public int Id;
    public int Firm;            // taxi office building
    public byte Kind;           // black cab or minicab
    public CabState State;
    public int Traffic = -1;
    public int Rank = -1;       // stop id of the rank it's waiting at, -1 = at the office
    public int Seg; public float S; public Vector2 Pos;   // where it's parked while idle
    public int Trip = -1;       // passenger's trip
    public int PickupSeg, DestSeg; public float PickupS, DestS;
    public double HiredAt, RequestedAt;
    public float Metres;
    public double Takings;
}

/// <summary>
/// Taxis: firms the council licenses, each with black cabs and minicabs driven by sims on shifts.
/// A central dispatcher sends the nearest free cab; empty cabs head for the nearest rank with space.
/// </summary>
public sealed class TaxiSystem
{
    readonly City _c;
    public readonly List<Cab> Cabs = new();
    readonly Dictionary<int, int> _byTraffic = new();
    public const int TripBase = 1_500_000_000;    // traffic trip ids: -(TripBase + cab)
    double _nextCheck;

    public event Action<int> PickedUp;               // trip id
    public event Action<int, double> Dropped;        // trip id, fare
    public event Action<int> Failed;                 // trip id: cab couldn't make it

    public int JobsToday, NoCabToday;
    public double TakingsToday;

    public TaxiSystem(City c) { _c = c; }

    public int Licensed => Cabs.Count(x => x.State != CabState.OffDuty);
    public int FreeCabs => Cabs.Count(x => x.State is CabState.Idle or CabState.ToRank);

    /// <summary>Matches each firm's fleet to its licences and the drivers it has on staff.</summary>
    public void Refresh()
    {
        int licences = _c.Council.TaxiLicences;
        var firms = _c.Services.Built(ServiceType.TaxiOffice).ToList();
        var want = new Dictionary<int, int>();
        foreach (var f in firms)
        {
            int n = (int)(ServiceInfo.Get(ServiceType.TaxiOffice).Units * Math.Min(1, _c.Services.Staffing(f) * 1.2f));
            n = Math.Min(n, licences);
            licences -= n;
            want[f.Id] = n;
        }
        foreach (var f in firms)
        {
            int have = Cabs.Count(x => x.Firm == f.Id && x.State != CabState.OffDuty);
            // bring off-duty cabs back first
            foreach (var cab in Cabs.Where(x => x.Firm == f.Id && x.State == CabState.OffDuty))
            {
                if (have >= want[f.Id]) break;
                ParkAtOffice(cab, f); have++;
            }
            while (have < want[f.Id])
            {
                var cab = new Cab { Id = Cabs.Count, Firm = f.Id, Kind = Cabs.Count % 2 == 0 ? VehicleKind.BlackCab : VehicleKind.Minicab };
                Cabs.Add(cab);
                ParkAtOffice(cab, f);
                have++;
            }
            foreach (var cab in Cabs.Where(x => x.Firm == f.Id && x.State == CabState.Idle).Skip(want[f.Id]).ToList()) StandDown(cab);
        }
        foreach (var cab in Cabs.Where(x => x.State == CabState.Idle && !firms.Any(f => f.Id == x.Firm)).ToList()) StandDown(cab);
    }

    void StandDown(Cab cab)
    {
        if (cab.Rank >= 0) _c.Transit.Stops[cab.Rank].Cabs.Remove(cab.Id);
        cab.Rank = -1;
        cab.State = CabState.OffDuty;
    }

    void ParkAtOffice(Cab cab, Building office)
    {
        cab.State = CabState.Idle; cab.Rank = -1;
        cab.Seg = office.Seg; cab.S = office.CentreS; cab.Pos = office.Centre;
    }

    void ParkAtRank(Cab cab, Stop rank)
    {
        cab.State = CabState.Idle; cab.Rank = rank.Id;
        cab.Seg = rank.Seg; cab.S = rank.S; cab.Pos = rank.Pos;
        rank.Cabs.Add(cab.Id);
    }

    /// <summary>Fare for a journey (start charge, per mile, per minute; night rate 22:00–06:00).</summary>
    public double Fare(float metres, double seconds, double now)
    {
        double h = (now % 86400) / 3600;
        double night = h >= 22 || h < 6 ? 1.5 : 1.0;
        return (3.60 + metres / 1609.34 * 2.60 + seconds / 60 * 0.25) * night * _c.Council.TaxiFareCap;
    }

    /// <summary>How long until a free cab could reach this point, or -1 if none is free.</summary>
    public double EstimateWait(Vector2 p)
    {
        double best = double.PositiveInfinity;
        foreach (var cab in Cabs)
        {
            if (cab.State != CabState.Idle) continue;
            best = Math.Min(best, Vector2.Distance(cab.Pos, p) * 1.4 / 9.0);
        }
        return double.IsInfinity(best) ? -1 : best + 60;
    }

    /// <summary>Books the nearest free cab. Returns false if none can come.</summary>
    public bool Request(int trip, Spot pickup, Spot dest, double now)
    {
        Cab best = null; float bd = 5000;
        foreach (var cab in Cabs)
        {
            if (cab.State != CabState.Idle) continue;
            float d = Vector2.Distance(cab.Pos, pickup.Pos);
            if (d < bd) { bd = d; best = cab; }
        }
        if (best == null) { NoCabToday++; return false; }
        best.Trip = trip; best.RequestedAt = now;
        best.PickupSeg = pickup.Seg; best.PickupS = pickup.S; best.DestSeg = dest.Seg; best.DestS = dest.S;
        if (best.Rank >= 0) { _c.Transit.Stops[best.Rank].Cabs.Remove(best.Id); best.Rank = -1; }
        // already at the door?
        if (best.Seg == pickup.Seg && Math.Abs(best.S - pickup.S) < 15)
        {
            if (!SpawnCab(best, pickup.Seg, pickup.S, dest.Seg, dest.S)) { best.State = CabState.Idle; NoCabToday++; return false; }
            best.State = CabState.Hired; best.HiredAt = now; best.Metres = 0;
            _c.Traffic.Vehicles[best.Traffic].Dwell = 20;
            PickedUp?.Invoke(trip);
            return true;
        }
        if (!SpawnCab(best, best.Seg, best.S, pickup.Seg, pickup.S)) { best.Trip = -1; NoCabToday++; return false; }
        best.State = CabState.ToPickup;
        return true;
    }

    bool SpawnCab(Cab cab, int seg, float s, int destSeg, float destS)
    {
        var route = Route(seg, s, destSeg, destS);
        if (route == null) return false;
        int id = _c.Traffic.Spawn(route, s, destSeg, destS, -(TripBase + cab.Id), cab.Kind == VehicleKind.BlackCab ? 6 : cab.Id % 8, cab.Kind);
        if (id < 0) return false;
        _c.Traffic.Vehicles[id].Persistent = true;
        _byTraffic[id] = cab.Id;
        cab.Traffic = id;
        return true;
    }

    int[] Route(int seg, float s, int destSeg, float destS)
    {
        int[] best = null; double bt = double.PositiveInfinity;
        foreach (int dir in new[] { 1, -1 })
        {
            int sd = LaneGraph.SegDir(seg, dir);
            if (!_c.Router.Valid(sd)) continue;
            var r = _c.Router.RouteOnward(sd, s, destSeg, destS, null, out double t);
            if (r == null) continue;
            var rs = _c.Roads.Segments[seg];
            t += r.Length > 1 ? (dir > 0 ? rs.Length - s : s) / rs.RT.Speed : 0;
            if (t < bt) { bt = t; best = r; }
        }
        return best;
    }

    int[] Onward(Vehicle tv, int destSeg, float destS)
    {
        int sd = _c.Traffic.SegDirOf(tv, out float s);
        return sd < 0 ? null : _c.Router.RouteOnward(sd, s, destSeg, destS, null, out _);
    }

    public void OnReached(Vehicle tv)
    {
        if (!_byTraffic.TryGetValue(tv.Id, out int cid)) return;
        var cab = Cabs[cid];
        double now = _c.Clock.Seconds;
        switch (cab.State)
        {
            case CabState.ToPickup:
            {
                var r = Onward(tv, cab.DestSeg, cab.DestS);
                if (r == null || !_c.Traffic.Redirect(tv.Id, r, cab.DestSeg, cab.DestS, 25))
                {
                    int t = cab.Trip; GoToRank(cab, tv); Failed?.Invoke(t);
                    return;
                }
                cab.State = CabState.Hired; cab.HiredAt = now + 25; cab.Metres = 0;
                PickedUp?.Invoke(cab.Trip);
                break;
            }
            case CabState.Hired:
            {
                var seg = _c.Roads.Segments[cab.DestSeg];
                double secs = now - cab.HiredAt;
                float metres = (float)(secs * 9); // town driving averages about 20 mph
                double fare = Fare(metres, secs, now);
                cab.Takings += fare; TakingsToday += fare; JobsToday++;
                int trip = cab.Trip; cab.Trip = -1;
                Dropped?.Invoke(trip, fare);
                GoToRank(cab, tv);
                break;
            }
            case CabState.ToRank:
            {
                _c.Traffic.Park(tv.Id); _byTraffic.Remove(tv.Id); cab.Traffic = -1;
                var rank = cab.Rank >= 0 ? _c.Transit.Stops[cab.Rank] : null;
                if (rank != null && rank.Alive && rank.Cabs.Count < rank.RankSpaces) { cab.Rank = -1; ParkAtRank(cab, rank); }
                else
                {
                    var office = _c.Zones.Buildings[cab.Firm];
                    if (office.Alive) ParkAtOffice(cab, office); else StandDown(cab);
                }
                break;
            }
        }
    }

    /// <summary>An empty cab heads for the nearest rank with space (or back to its office) after a 20-second set-down.</summary>
    void GoToRank(Cab cab, Vehicle tv)
    {
        Stop best = null; float bd = 2500;
        int sd = _c.Traffic.SegDirOf(tv, out float s);
        var here = cab.Pos;
        if (tv.Alive) _c.Traffic.Pose(tv, out here, out _, out _);
        foreach (var st in _c.Transit.Stops)
        {
            if (!st.Alive || st.Kind != StopKind.TaxiRank) continue;
            int heading = Cabs.Count(x => x.State == CabState.ToRank && x.Rank == st.Id);
            if (st.Cabs.Count + heading >= st.RankSpaces) continue;
            float d = Vector2.Distance(st.Pos, here);
            if (d < bd) { bd = d; best = st; }
        }
        int destSeg; float destS;
        if (best != null) { destSeg = best.Seg; destS = best.S; cab.Rank = best.Id; }
        else { var o = _c.Zones.Buildings[cab.Firm]; destSeg = o.Seg; destS = o.CentreS; cab.Rank = -1; }
        var r = sd >= 0 ? _c.Router.RouteOnward(sd, s, destSeg, destS, null, out _) : null;
        if (r != null && _c.Traffic.Redirect(tv.Id, r, destSeg, destS, 20)) { cab.State = CabState.ToRank; return; }
        // nowhere to drive: park where it is
        _c.Traffic.Park(tv.Id); _byTraffic.Remove(tv.Id); cab.Traffic = -1;
        cab.State = CabState.Idle; cab.Rank = -1;
        cab.Pos = here; cab.Seg = sd >= 0 ? LaneGraph.SegOf(sd) : cab.Seg; cab.S = s;
    }

    /// <summary>A cab left the road unexpectedly (stuck, or the road changed).</summary>
    public void OnVehicleLost(int cid)
    {
        if (cid < 0 || cid >= Cabs.Count) return;
        var cab = Cabs[cid];
        if (cab.Traffic >= 0) _byTraffic.Remove(cab.Traffic);
        cab.Traffic = -1;
        int trip = cab.Trip; cab.Trip = -1;
        var office = _c.Zones.Buildings[cab.Firm];
        if (office.Alive) ParkAtOffice(cab, office); else StandDown(cab);
        if (trip >= 0) Failed?.Invoke(trip);
    }

    public void Cancel(int trip)
    {
        foreach (var cab in Cabs)
        {
            if (cab.Trip != trip) continue;
            cab.Trip = -1;
            if (cab.Traffic >= 0 && cab.State is CabState.ToPickup) GoToRank(cab, _c.Traffic.Vehicles[cab.Traffic]);
        }
    }

    public Cab CabOf(int trafficId) => _byTraffic.TryGetValue(trafficId, out int c) ? Cabs[c] : null;

    public void NewDay() { JobsToday = 0; NoCabToday = 0; TakingsToday = 0; }

    public void AfterLoad()
    {
        _byTraffic.Clear();
        foreach (var c in Cabs) { c.Traffic = -1; c.Trip = -1; c.Rank = -1; c.State = CabState.OffDuty; }
        Refresh();
    }
}
