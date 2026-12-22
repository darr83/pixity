using System.Numerics;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Transport;

/// <summary>
/// Parking: homes have their own (driveways and the street outside). Workplaces, shops and services
/// have a limited number of spaces; when they are full, drivers use the nearest car park and walk,
/// or circle for a space on the street.
/// Kerbside markings matter: marked bays (free or pay and display) give everyone nearby somewhere
/// to park; yellow lines stop terraced households parking outside their own front door
/// (single yellow lines only in the daytime).
/// </summary>
public sealed class Parking
{
    readonly City _c;
    readonly Dictionary<int, int> _used = new();
    readonly Dictionary<int, int> _bays = new();  // segment → bays in use
    public int OnStreetToday, CarParkToday, BaysToday;
    public const float BayWalk = 220f;            // furthest people will walk from a street bay

    public Parking(City c) { _c = c; }

    List<Building> _carParks = new();
    int _carParksVersion = -1;
    /// <summary>Built car parks (cached; rebuilt when buildings change).</summary>
    public List<Building> CarParks
    {
        get
        {
            if (_carParksVersion != _c.Zones.Version)
            {
                _carParksVersion = _c.Zones.Version;
                _carParks = _c.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built && IsCarPark(b)).ToList();
            }
            return _carParks;
        }
    }

    public static bool IsCarPark(Building b) => b.IsService && b.Service is ServiceType.CarPark or ServiceType.MultiStoreyCarPark;

    public int Spaces(Building b)
    {
        if (b.Homes > 0) return HomeParking(b) ? int.MaxValue : 0;
        if (b.IsService)
            return b.Service switch
            {
                ServiceType.CarPark or ServiceType.MultiStoreyCarPark => ServiceInfo.Get(b.Service).Capacity,
                ServiceType.Hospital => 220,
                ServiceType.College => 60,
                ServiceType.PrimarySchool or ServiceType.SecondarySchool or ServiceType.CommunitySchool => 30,
                ServiceType.GpSurgery or ServiceType.CareHome => 16,
                ServiceType.BusDepot or ServiceType.TramDepot => 50,
                _ => 20,
            };
        return b.Style switch
        {
            Style.Shops => 3,                                  // a few bays on the street
            Style.Offices => Math.Max(4, (int)(b.Jobs * 0.3f)),
            Style.OfficeTower => (int)(b.Jobs * 0.25f),  // underground parking
            Style.Factory or Style.Warehouse => Math.Max(6, (int)(b.Jobs * 0.8f)),
            _ => 6,
        };
    }

    /// <summary>Can residents park at home? Terraces park on the street outside, so not on yellow lines.</summary>
    bool HomeParking(Building b)
    {
        if (b.Style != Style.Terrace || b.Seg < 0) return true;
        var k = _c.Roads.Segments[b.Seg].Kerb;
        return k switch
        {
            Kerbside.DoubleYellow => false,
            Kerbside.SingleYellow => !Daytime,
            _ => true,
        };
    }

    bool Daytime { get { double h = _c.Clock.Seconds % 86400 / 3600; return h >= 8 && h < 18.5; } }

    // ---------------------------------------------------------------- street bays

    public int BaysUsed(int seg) => _bays.TryGetValue(seg, out int n) ? n : 0;
    public int BaysFree(int seg) { var s = _c.Roads.Segments[seg]; return s.Alive ? Math.Max(0, s.BayCount - BaysUsed(seg)) : 0; }
    public void TakeBay(int seg) => _bays[seg] = BaysUsed(seg) + 1;
    public void ReleaseBay(int seg)
    {
        if (seg < 0 || !_bays.TryGetValue(seg, out int n)) return;
        if (n <= 1) _bays.Remove(seg); else _bays[seg] = n - 1;
    }
    public int BaysTotal => _c.Roads.Segments.Where(s => s.Alive).Sum(s => s.BayCount);
    public int BaysInUse => _bays.Values.Sum();

    int _anyBaysVersion = -1; bool _anyBays;
    bool AnyBays
    {
        get
        {
            if (_anyBaysVersion != _c.Roads.Version) { _anyBaysVersion = _c.Roads.Version; _anyBays = _c.Roads.Segments.Any(s => s.Alive && s.HasBays); }
            return _anyBays;
        }
    }

    /// <summary>The nearest road with a free bay within walking distance of a building, or -1.</summary>
    public int NearestBay(Building dest, out float dist)
    {
        dist = 0;
        if (!AnyBays) return -1;
        int best = -1; float bd = BayWalk;
        foreach (var id in _c.Roads.QueryPoint(dest.Centre, BayWalk))
        {
            var s = _c.Roads.Segments[id];
            if (!s.HasBays || BaysFree(id) <= 0) continue;
            float d = s.Center.Closest(dest.Centre, out _);
            if (id == dest.Seg) d *= 0.5f; // right outside
            if (d < bd) { bd = d; best = id; }
        }
        dist = bd;
        return best;
    }

    double BayFee(int seg) => _c.Roads.Segments[seg].Kerb == Kerbside.PayAndDisplay ? _c.Council.ParkingCharge * 0.6 : 0;

    /// <summary>Counts the bays in use again from where every car is (once a day, so nothing leaks).</summary>
    public void RecountBays()
    {
        _bays.Clear();
        foreach (var hh in _c.Pop.Households)
            if (hh.Alive && hh.HasCar && hh.CarBay >= 0)
            {
                if (hh.CarAt < 0 || !_c.Roads.Segments[hh.CarBay].Alive || !_c.Roads.Segments[hh.CarBay].HasBays) hh.CarBay = -1;
                else TakeBay(hh.CarBay);
            }
    }

    public int Used(Building b) => _used.TryGetValue(b.Id, out int n) ? n : 0;
    public int Free(Building b) => Spaces(b) == int.MaxValue ? int.MaxValue : Math.Max(0, Spaces(b) - Used(b));

    public void Take(int building) { if (building >= 0 && _c.Zones.Buildings[building].Homes == 0) _used[building] = Used(_c.Zones.Buildings[building]) + 1; }
    public void Release(int building)
    {
        if (building < 0 || !_used.TryGetValue(building, out int n)) return;
        if (n <= 1) _used.Remove(building); else _used[building] = n - 1;
    }

    /// <summary>
    /// Where to leave the car for a visit to 'dest'. Returns the building to park at (dest itself, or
    /// a car park within 500 m); onStreet means circling for a space on the road nearby.
    /// </summary>
    public int Choose(Building dest, out bool onStreet, out double fee) => Choose(dest, out onStreet, out fee, out _);

    /// <summary>Shoppers park in marked bays near the shops when there are any (not the flats' spaces behind).</summary>
    bool PrefersBay(Building dest, int household, out int bay)
    {
        bay = -1;
        if (dest.Style != Style.Shops || household >= 0 && dest.Households.Contains(household)) return false;
        bay = NearestBay(dest, out float d);
        if (d > ShopBayWalk) bay = -1;
        return bay >= 0;
    }
    public const float ShopBayWalk = 120f;

    /// <summary>As above; baySeg is the road whose marked bay the car takes (the car is then on the
    /// street, but found a space straight away), or -1. household is the driver's (for shoppers).</summary>
    public int Choose(Building dest, out bool onStreet, out double fee, out int baySeg, int household = -1)
    {
        onStreet = false; fee = 0; baySeg = -1;
        bool shopper = PrefersBay(dest, household, out int bay);
        if (!shopper)
        {
            if (Free(dest) > 0) return dest.Id;
            bay = NearestBay(dest, out _);
        }
        if (bay >= 0)
        {
            TakeBay(bay); BaysToday++;
            onStreet = true; baySeg = bay; fee = BayFee(bay);
            return dest.Id;
        }
        Building best = null; float bd = 500;
        foreach (var cp in CarParks)
        {
            if (Free(cp) <= 0) continue;
            float d = Vector2.Distance(cp.Centre, dest.Centre);
            if (d < bd) { bd = d; best = cp; }
        }
        if (best != null) { fee = _c.Council.ParkingCharge; CarParkToday++; return best.Id; }
        onStreet = true; OnStreetToday++;
        return dest.Id;
    }

    /// <summary>The extra minutes and money parking is likely to cost (for choosing how to travel).</summary>
    public (double seconds, double money) Expect(Building dest, int household = -1)
    {
        if (PrefersBay(dest, household, out int sb)) return (50 + _c.Roads.Segments[sb].Center.Closest(dest.Centre, out _) * 1.3 / WalkNetwork.Speed, BayFee(sb));
        if (Free(dest) > 0) return (40, 0);
        int bay = NearestBay(dest, out float bayDist);
        if (bay >= 0) return (50 + bayDist * 1.3 / WalkNetwork.Speed, BayFee(bay));
        foreach (var cp in CarParks)
            if (Free(cp) > 0 && Vector2.Distance(cp.Centre, dest.Centre) < 500)
                return (60 + Vector2.Distance(cp.Centre, dest.Centre) * 1.3 / WalkNetwork.Speed, _c.Council.ParkingCharge);
        return (300, 0); // circling for a space
    }

    public void Clear() { _used.Clear(); _bays.Clear(); }
    public int TotalUsedInCarParks => _used.Where(kv => IsCarPark(_c.Zones.Buildings[kv.Key])).Sum(kv => kv.Value);
}
