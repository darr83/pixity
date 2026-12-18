using System.Numerics;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Transport;

/// <summary>
/// Parking: homes have their own (driveways and the street outside). Workplaces, shops and services
/// have a limited number of spaces; when they are full, drivers use the nearest car park and walk,
/// or circle for a space on the street.
/// </summary>
public sealed class Parking
{
    readonly City _c;
    readonly Dictionary<int, int> _used = new();
    public int OnStreetToday, CarParkToday;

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
        if (b.Homes > 0) return int.MaxValue;
        if (b.IsService)
            return b.Service switch
            {
                ServiceType.CarPark or ServiceType.MultiStoreyCarPark => ServiceInfo.Get(b.Service).Capacity,
                ServiceType.Hospital => 220,
                ServiceType.College => 60,
                ServiceType.PrimarySchool or ServiceType.SecondarySchool => 30,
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
    public int Choose(Building dest, out bool onStreet, out double fee)
    {
        onStreet = false; fee = 0;
        if (Free(dest) > 0) return dest.Id;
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
    public (double seconds, double money) Expect(Building dest)
    {
        if (Free(dest) > 0) return (40, 0);
        foreach (var cp in CarParks)
            if (Free(cp) > 0 && Vector2.Distance(cp.Centre, dest.Centre) < 500)
                return (60 + Vector2.Distance(cp.Centre, dest.Centre) * 1.3 / WalkNetwork.Speed, _c.Council.ParkingCharge);
        return (300, 0); // circling for a space
    }

    public void Clear() => _used.Clear();
    public int TotalUsedInCarParks => _used.Where(kv => IsCarPark(_c.Zones.Buildings[kv.Key])).Sum(kv => kv.Value);
}
