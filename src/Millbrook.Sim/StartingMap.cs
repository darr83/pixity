using System.Numerics;
using Millbrook.Roads;

namespace Millbrook;

/// <summary>
/// A new game: the empty valley with one A-road coming in from the south edge of the map.
/// That road is the city's link to the outside world (freight, commuters and imports use
/// dead-end main roads at the map edge), so everything else is up to the player.
/// </summary>
public static class StartingMap
{
    /// <summary>Where the outside road meets the map edge, and where it stops in the valley.</summary>
    public static readonly Vector2 EdgeEnd = new(1275, 2040), ValleyEnd = new(1290, 1480);
    static readonly Vector2 Bend = new(1300, 1760);

    /// <summary>Where the camera should look when the game starts.</summary>
    public static Vector2 Focus => new(1285, 1600);

    public const double StartFunds = 12_000_000;

    public static City Create(CitySettings settings = null)
    {
        var city = new City(settings ?? new CitySettings());
        Build(city);
        return city;
    }

    public static void Build(City city)
    {
        bool free = city.Settings.FreeBuilding;
        city.Settings.FreeBuilding = true;   // the starting road is free; the player's money is untouched
        if (!city.BuildRoad(EdgeEnd, Bend, ValleyEnd, RoadType.ARoad))
            throw new InvalidOperationException($"Couldn't lay the road in from outside: {city.LastMessage}");
        city.Settings.FreeBuilding = free;
        // enough to lay the first streets and build power, water and a school (the tutorial's steps cost about £8.5m)
        city.Council.Funds = StartFunds;
        city.Milestones.Active = city.Council.NewTownSupport = true;
        city.LastMessage = "";
        city.StartDay();
    }
}
