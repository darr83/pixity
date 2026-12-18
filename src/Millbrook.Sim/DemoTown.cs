using System.Numerics;
using Millbrook.Roads;
using Millbrook.Zoning;

namespace Millbrook;

/// <summary>
/// Builds the "Millbrook" demo town with the same commands the player uses:
/// A-roads with two roundabouts and two river bridges, terraced and semi estates,
/// council flats, a high street, an office quarter and an industrial estate.
/// </summary>
public static class DemoTown
{
    static Vector2 V(float x, float y) => new(x, y);

    public sealed class Options
    {
        public bool Zones = true;
        public float Scale = 1f; // 1 = full town (~10k people)
    }

    public static void Build(City city, Options opt = null)
    {
        opt ??= new Options();
        bool free = city.Settings.FreeBuilding;
        double funds = city.Council.Funds;
        city.Settings.FreeBuilding = true;
        var R1 = V(1300, 1300);
        var R2 = V(1660, 1310);

        // --- main roads (built through the roundabout sites, which then cut them)
        Road(city, V(140, 1360), V(700, 1300), V(1300, 1300), RoadType.ARoad);          // west, bridges the river
        Road(city, V(1300, 1300), null, V(1660, 1310), RoadType.ARoad);
        Road(city, V(1660, 1310), V(1830, 1300), V(2010, 1270), RoadType.ARoad);        // east
        Road(city, V(1300, 1300), V(1310, 1000), V(1330, 760), RoadType.ARoad);         // north
        Road(city, V(1330, 760), V(1360, 520), V(1240, 260), RoadType.ARoad);           // over the river into the hills
        Road(city, V(1300, 1300), null, V(1300, 1640), RoadType.HighStreet);            // high street
        Road(city, V(1300, 1640), V(1310, 1840), V(1280, 2030), RoadType.ARoad);        // south
        Road(city, V(1660, 1310), null, V(1665, 1740), RoadType.Street);              // industrial estate access
        city.BuildRoundabout(R1, 24);
        city.BuildRoundabout(R2, 20);

        // --- residential streets north of the A-road
        float[] north = { 1080, 1150, 1220 };
        foreach (var y in north)
        {
            Road(city, V(620, y + 6), V(1000, y - 10), V(1300 + 1, y), RoadType.Street);
            Road(city, V(1306 + (1220 - y) * 0.06f, y), V(1480, y + 8), V(1640, y), RoadType.Street);
        }
        Road(city, V(900, 1040), V(905, 1170), V(910, 1300), RoadType.Street);       // west link to the A-road
        Road(city, V(640, 1040), V(632, 1170), V(640, 1320), RoadType.Street);       // far-west link
        Road(city, V(1640, 1040), V(1650, 1160), V(1660, 1290), RoadType.Street);    // east link to roundabout 2 approach

        // --- residential streets south-west of the high street
        float[] south = { 1380, 1450, 1520, 1590, 1660, 1730 };
        foreach (var y in south)
            Road(city, V(620, y), V(960, y + 9), V(1300, y), RoadType.Street);
        Road(city, V(900, 1300), V(895, 1520), V(905, 1760), RoadType.Street);
        Road(city, V(640, 1320), V(625, 1530), V(640, 1760), RoadType.Street);

        // --- eastern estate beyond roundabout 2
        foreach (var y in north)
            Road(city, V(1655 - (1220 - y) * 0.02f, y), V(1800, y - 6), V(1960, y), RoadType.Street);
        Road(city, V(1960, 1040), V(1965, 1160), V(1990, 1275), RoadType.Street);

        // --- industrial estate south of roundabout 2
        foreach (var y in new float[] { 1430, 1560, 1690 })
            Road(city, V(1400, y), null, V(1920, y), RoadType.Street);

        city.RefreshNetwork();
        if (!opt.Zones) { city.Settings.FreeBuilding = free; return; }

        // --- zones (polygons cover whole streets; lots face every road inside)
        Zone(city, Rect(880, 1045, 1270, 1115), ZoneType.Residential, Style.Terrace, Tenure.Social);
        Zone(city, Rect(880, 1115, 1270, 1185), ZoneType.Residential, Style.Terrace, Tenure.Private);
        Zone(city, Rect(880, 1185, 1270, 1262), ZoneType.Residential, Style.Flats, Tenure.Social);
        Zone(city, Rect(1335, 1045, 1620, 1115), ZoneType.Residential, Style.Semi, Tenure.Private);
        Zone(city, Rect(1335, 1115, 1620, 1185), ZoneType.Residential, Style.Detached, Tenure.Private);
        Zone(city, Rect(1335, 1185, 1620, 1255), ZoneType.Residential, Style.Flats, Tenure.Private);

        Zone(city, Rect(600, 1045, 880, 1262), ZoneType.Residential, Style.Flats, Tenure.Social);
        Zone(city, Rect(1680, 1045, 1980, 1115), ZoneType.Residential, Style.Flats, Tenure.Private);
        Zone(city, Rect(1680, 1115, 1980, 1262), ZoneType.Residential, Style.Semi, Tenure.Private);

        Zone(city, Rect(600, 1345, 1270, 1415), ZoneType.Residential, Style.Flats, Tenure.Social);
        Zone(city, Rect(600, 1415, 1270, 1485), ZoneType.Residential, Style.Terrace, Tenure.Social);
        Zone(city, Rect(600, 1485, 1270, 1555), ZoneType.Residential, Style.Terrace, Tenure.Private);
        Zone(city, Rect(600, 1555, 1270, 1625), ZoneType.Residential, Style.Semi, Tenure.Private);
        Zone(city, Rect(600, 1625, 1270, 1695), ZoneType.Residential, Style.Flats, Tenure.Private);
        Zone(city, Rect(600, 1695, 1270, 1770), ZoneType.Residential, Style.Detached, Tenure.Private);

        Zone(city, Rect(1265, 1335, 1340, 1630), ZoneType.Commercial, Style.Shops, Tenure.Private);   // high street
        Zone(city, Rect(1340, 1250, 1630, 1345), ZoneType.Commercial, Style.Offices, Tenure.Private); // office quarter
        Zone(city, Rect(1390, 1360, 1940, 1760), ZoneType.Industrial, Style.Factory, Tenure.Private);

        city.Settings.FreeBuilding = free;
        // the demo town is a gift: start its council with sensible money rather than every lot sale
        city.Council.Funds = funds + 500_000;
        city.Council.Current = new Economy.Council.Month();
    }

    static void Road(City c, Vector2 a, Vector2? ctrl, Vector2 b, int type)
    {
        if (!c.BuildRoad(a, ctrl, b, type)) Console.Error.WriteLine($"DemoTown road failed: {a}->{b}: {c.LastMessage}");
    }

    static void Zone(City c, Vector2[] poly, ZoneType t, Style s, Tenure tenure)
    {
        var z = c.CreateZone(poly, t, s, tenure);
        if (z == null) Console.Error.WriteLine($"DemoTown zone failed: {s} {c.LastMessage}");
    }

    static Vector2[] Rect(float x0, float y0, float x1, float y1) => new[] { V(x0, y0), V(x1, y0), V(x1, y1), V(x0, y1) };
}
