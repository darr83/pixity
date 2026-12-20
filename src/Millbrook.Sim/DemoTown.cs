using System.Numerics;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Transport;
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
        public bool Services = true;
        public bool Transport = true;
        /// <summary>The 50,000-person city: tower-block estates and an office quarter added to the town.</summary>
        public bool City;
        /// <summary>Phase 5: Job Centre, hostel, food bank, courts, probation, CCTV and a distribution park.</summary>
        public bool Society = true;
        /// <summary>Phase 6: a leisure quarter north-east of the town (football ground, park, playing fields,
        /// leisure centre, museum, hotel, visitor centre) and a market square by the high street.</summary>
        public bool Leisure;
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

        // --- civic road along the top of the estates, and works lane past the industrial estate
        if (opt.Services)
        {
            Road(city, V(620, 1000), V(1300, 985), V(1980, 1000), RoadType.Street);
            foreach (var x in new float[] { 640, 900, 1640, 1960 })
                Road(city, V(x, 1040), null, V(x + (x == 900 ? 2 : 0), 999), RoadType.Street);
            Road(city, V(1665, 1740), null, V(1670, 1900), RoadType.Street);
            Road(city, V(1670, 1900), V(1800, 1905), V(1960, 1890), RoadType.Street);
        }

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

        city.Pop._settling = true;
        if (opt.Society) Zone(city, Rect(1672, 1745, 1760, 1845), ZoneType.Industrial, Style.Warehouse, Tenure.Private);
        if (opt.Services) PlaceServices(city);
        if (opt.Transport) PlaceTransport(city);
        if (opt.City) PlaceCity(city, opt.Transport);
        if (opt.Services && opt.Society) PlaceSociety(city, opt.City);
        if (opt.Services && opt.Leisure) PlaceLeisure(city, opt.City);
        city.Pop._settling = false;
        city.Settle();

        city.Settings.FreeBuilding = free;
        // the demo town is a gift: start its council with sensible money rather than every lot sale
        city.Council.Funds = funds + 500_000;
        city.Council.Current = new Economy.Council.Month();
    }

    static void PlaceServices(City c)
    {
        // civic road: schools, GP, police, college, care home
        Svc(c, ServiceType.PrimarySchool, 800, 950);
        Svc(c, ServiceType.SecondarySchool, 1080, 930);
        Svc(c, ServiceType.GpSurgery, 1225, 965);
        Svc(c, ServiceType.PoliceStation, 1395, 965);
        Svc(c, ServiceType.College, 1530, 950);
        Svc(c, ServiceType.PrimarySchool, 1710, 950);
        Svc(c, ServiceType.CareHome, 1870, 965);
                        Svc(c, ServiceType.PrimarySchool, 1220, 1820);
        Svc(c, ServiceType.FuneralDirector, 700, 1018);
        Svc(c, ServiceType.Substation, 1000, 1018);
        Svc(c, ServiceType.WaterTower, 1450, 1018);
        Svc(c, ServiceType.Substation, 1850, 1018);
        Svc(c, ServiceType.GpSurgery, 1120, 1018);
        // up the north road: hospital, ambulance and fire stations
        Svc(c, ServiceType.Hospital, 1420, 860);
        Svc(c, ServiceType.AmbulanceStation, 1265, 905);
        Svc(c, ServiceType.FireStation, 1260, 830);
        // by the river: water and the cemetery
        Svc(c, ServiceType.WaterPumping, 440, 1285);
        Svc(c, ServiceType.Cemetery, 520, 1405);
        Svc(c, ServiceType.Substation, 780, 1330);
        // works lane: power, sewage, waste, crematorium
        Svc(c, ServiceType.GasPowerStation, 1880, 1955);
        Svc(c, ServiceType.SewageWorks, 1720, 1955);
        Svc(c, ServiceType.WasteDepot, 1780, 1860);
        Svc(c, ServiceType.Crematorium, 1890, 1860);
        Svc(c, ServiceType.Substation, 1620, 1820);
        Svc(c, ServiceType.WaterTower, 1625, 1870);
        // wind on the hills
        Svc(c, ServiceType.WindTurbine, 1290, 560);
        Svc(c, ServiceType.WindTurbine, 1300, 430);
    }

    /// <summary>A tram up the high street, three bus lines, a taxi firm with ranks, car parks and footpaths.</summary>
    static void PlaceTransport(City c)
    {
        // depots and car parks
        Svc(c, ServiceType.BusDepot, 1365, 1880);
        Svc(c, ServiceType.TramDepot, 1250, 1950);
        Svc(c, ServiceType.TaxiOffice, 1360, 1020);
        Svc(c, ServiceType.MultiStoreyCarPark, 1355, 1665);
        Svc(c, ServiceType.CarPark, 1540, 1015);

        // tram rails: hospital, down the north road, round the roundabout, along the high street and south
        c.LayTramTrack(V(1331, 860), V(1300, 1600));
        c.LayTramTrack(V(1300, 1600), V(1290, 1890));
        var tram = new List<int>();
        foreach (var (x, y) in new[] { (1331f, 880f), (1313f, 1030f), (1305f, 1180f), (1300f, 1420f), (1300f, 1560f), (1296f, 1760f), (1290f, 1880f) })
            if (c.BuildStop(V(x, y), StopKind.Tram) is { } st) tram.Add(st.Id); else Console.Error.WriteLine($"DemoTown tram stop failed at {x},{y}: {c.LastMessage}");
        var t1 = c.CreateLine(TransitMode.Tram, tram);
        if (t1 != null) { t1.Vehicles = 4; t1.Name = "T1"; }

        int[] Stops(params (float x, float y)[] pts)
        {
            var ids = new List<int>();
            foreach (var (x, y) in pts)
            {
                var st = c.BuildStop(V(x, y), StopKind.Bus);
                if (st != null) ids.Add(st.Id); else Console.Error.WriteLine($"DemoTown bus stop failed at {x},{y}: {c.LastMessage}");
            }
            return ids.ToArray();
        }
        var l1 = c.CreateLine(TransitMode.Bus, Stops((700, 1383), (902, 1520), (1100, 1596), (1270, 1385), (1450, 1226), (1800, 1146), (1960, 1110)));
        if (l1 != null) { l1.Vehicles = 6; l1.DoubleDeckers = true; }
        var l2 = c.CreateLine(TransitMode.Bus, Stops((641, 1120), (800, 1222), (1100, 1218), (1480, 1155), (1641, 1110), (1960, 1180)));
        if (l2 != null) l2.Vehicles = 5;
        var l3 = c.CreateLine(TransitMode.Bus, Stops((1325, 920), (1500, 994), (1641, 1180), (1661, 1420), (1560, 1560), (1800, 1690), (1665, 1820)));
        if (l3 != null) l3.Vehicles = 4;

        // taxi ranks: town centre and the hospital
        c.BuildStop(V(1300, 1490), StopKind.TaxiRank);
        c.BuildStop(V(1328, 960), StopKind.TaxiRank);

        // footpaths along the river bank and up to the schools
        c.BuildFootpath(V(560, 1330), V(575, 1520), V(560, 1740));
        c.BuildFootpath(V(1000, 990), null, V(1010, 860));
        c.BuildFootpath(V(1200, 1770), V(1000, 1800), V(700, 1772));
    }

    /// <summary>
    /// Grows the town into a city of about 50,000: tower-block estates on the north bank and to the
    /// south, an office quarter across the river, a new bridge, more services and transport.
    /// </summary>
    static void PlaceCity(City c, bool transport)
    {
        // roads: north bank grid, a second bridge, the office boulevard and the southern estate
        Road(c, V(1240, 260), null, V(1760, 260), RoadType.ARoad);                       // office boulevard
        Road(c, V(1250, 180), null, V(1760, 180), RoadType.Street);
        foreach (var x in new float[] { 1500, 1760 }) Road(c, V(x, 180), null, V(x, 260), RoadType.Street);
        Road(c, V(1250, 180), null, V(1240, 260), RoadType.Street);
        Road(c, V(1760, 260), null, V(1960, 260), RoadType.Street);
        Road(c, V(620, 40), null, V(620, 560), RoadType.Street);                         // school lane
        Road(c, V(620, 40), null, V(700, 50), RoadType.Street);
        Road(c, V(620, 560), null, V(700, 560), RoadType.Street);
        Road(c, V(700, 222), V(1000, 215), V(1240, 258), RoadType.Street);
        Road(c, V(700, 130), null, V(1250, 130), RoadType.Street);
        Road(c, V(700, 50), null, V(1250, 50), RoadType.Street);
        Road(c, V(700, 50), null, V(700, 200), RoadType.Street);
        Road(c, V(1000, 50), null, V(1000, 200), RoadType.Street);
        Road(c, V(1250, 50), null, V(1250, 180), RoadType.Street);
        Road(c, V(700, 300), null, V(1258, 300), RoadType.Street);
        Road(c, V(700, 380), null, V(1288, 380), RoadType.Street);
        Road(c, V(700, 460), null, V(1311, 460), RoadType.Street);
        Road(c, V(700, 540), null, V(1000, 540), RoadType.Street);
        Road(c, V(700, 200), null, V(700, 560), RoadType.Street);
        Road(c, V(1000, 200), null, V(1000, 540), RoadType.Street);
        Road(c, V(1000, 540), V(1005, 760), V(1000, 990), RoadType.Street);              // the new bridge into town
        Road(c, V(640, 1760), null, V(640, 1880), RoadType.Street);
        Road(c, V(902, 1760), null, V(902, 1880), RoadType.Street);
        Road(c, V(640, 1880), null, V(1180, 1880), RoadType.Street);
        // Riverside business park: factories and warehouses east of the north road
        Road(c, V(1336, 680), null, V(1950, 664), RoadType.Street);
        Road(c, V(1333, 760), null, V(1950, 752), RoadType.Street);
        Road(c, V(1950, 664), null, V(1950, 752), RoadType.Street);
        Road(c, V(1640, 672), null, V(1640, 756), RoadType.Street);
        Road(c, V(1490, 874), null, V(1950, 870), RoadType.Street);
        Road(c, V(1640, 756), null, V(1640, 872), RoadType.Street);
        Road(c, V(1950, 752), null, V(1950, 870), RoadType.Street);
        Road(c, V(620, 560), null, V(622, 780), RoadType.Street);                        // prison lane
        c.RefreshNetwork();

        // tower-block estates and office towers
        foreach (var (y0, y1, x1) in new[] { (182f, 260f, 1225f), (262f, 340f, 1245f), (342f, 420f, 1275f), (422f, 500f, 1295f) })
        {
            Zone(c, Rect(715, y0, 990, y1), ZoneType.Residential, Style.Tower, Tenure.Social);
            Zone(c, Rect(1010, y0, x1, y1), ZoneType.Residential, Style.Tower, Tenure.Private);
        }
        Zone(c, Rect(715, 502, 990, 580), ZoneType.Residential, Style.Tower, Tenure.Private);
        foreach (var (y0, y1) in new[] { (12f, 90f), (92f, 170f) })
        {
            Zone(c, Rect(715, y0, 990, y1), ZoneType.Residential, Style.Tower, Tenure.Private);
            Zone(c, Rect(1010, y0, 1235, y1), ZoneType.Residential, Style.Tower, Tenure.Social);
        }
        Zone(c, Rect(660, 1840, 1170, 1922), ZoneType.Residential, Style.Tower, Tenure.Social);
        Zone(c, Rect(1348, 600, 1940, 674), ZoneType.Industrial, Style.Warehouse, Tenure.Private);
        Zone(c, Rect(1348, 682, 1940, 754), ZoneType.Industrial, Style.Factory, Tenure.Private);
        Zone(c, Rect(1500, 762, 1940, 866), ZoneType.Industrial, Style.Factory, Tenure.Private);
        Zone(c, Rect(1262, 140, 1745, 218), ZoneType.Commercial, Style.OfficeTower, Tenure.Private);
        Zone(c, Rect(1262, 222, 1745, 305), ZoneType.Commercial, Style.OfficeTower, Tenure.Private);

        // services for the new districts
        Svc(c, ServiceType.PrimarySchool, 655, 290);
        Svc(c, ServiceType.PrimarySchool, 662, 470);
        Svc(c, ServiceType.PrimarySchool, 662, 140);
        Svc(c, ServiceType.PrimarySchool, 1080, 590);
        Svc(c, ServiceType.PrimarySchool, 600, 1820);
        Svc(c, ServiceType.SecondarySchool, 1070, 660);
        Svc(c, ServiceType.SecondarySchool, 575, 190);
        Svc(c, ServiceType.GpSurgery, 655, 380);
        Svc(c, ServiceType.GpSurgery, 655, 200);
        Svc(c, ServiceType.GpSurgery, 1800, 220);
        Svc(c, ServiceType.FireStation, 655, 540);
        Svc(c, ServiceType.PoliceStation, 1300, 30);
        Svc(c, ServiceType.AmbulanceStation, 950, 800);
        Svc(c, ServiceType.Substation, 655, 30);
        Svc(c, ServiceType.Substation, 1800, 140);
        Svc(c, ServiceType.WaterTower, 655, 400);
        Svc(c, ServiceType.WaterTower, 1800, 300);
        Svc(c, ServiceType.WaterPumping, 1080, 720);
        Svc(c, ServiceType.GasPowerStation, 1885, 205);
        Svc(c, ServiceType.WasteDepot, 1060, 860);
        Svc(c, ServiceType.CareHome, 1300, 200);
        if (!transport) return;
        Svc(c, ServiceType.TaxiOffice, 940, 650);

        // the tram goes over the river to the office quarter
        c.LayTramTrack(V(1331, 860), V(1700, 260));
        var t1 = c.Transit.Lines.FirstOrDefault(l => l.Mode == TransitMode.Tram);
        var north = new List<int>();
        foreach (var (x, y) in new[] { (1690f, 262f), (1520f, 262f), (1350f, 262f), (1290f, 400f), (1331f, 650f) })
            if (c.BuildStop(V(x, y), StopKind.Tram) is { } st) north.Add(st.Id); else Console.Error.WriteLine($"City tram stop failed at {x},{y}: {c.LastMessage}");
        if (t1 != null) { t1.Stops.InsertRange(0, north); t1.Vehicles = 9; c.Transit.MarkDirty(t1); }

        int[] Stops(params (float x, float y)[] pts)
        {
            var ids = new List<int>();
            foreach (var (x, y) in pts)
            {
                var st = c.BuildStop(V(x, y), StopKind.Bus);
                if (st != null) ids.Add(st.Id); else Console.Error.WriteLine($"City bus stop failed at {x},{y}: {c.LastMessage}");
            }
            return ids.ToArray();
        }
        var l4 = c.CreateLine(TransitMode.Bus, Stops((760, 222), (760, 380), (900, 460), (1001, 420), (1001, 300), (1150, 300), (1250, 180), (1600, 180)));
        if (l4 != null) { l4.Vehicles = 6; l4.DoubleDeckers = true; }
        var l5 = c.CreateLine(TransitMode.Bus, Stops((1150, 380), (1150, 460), (900, 540), (1002, 700), (1001, 900), (1100, 1150), (1300, 1500)));
        if (l5 != null) { l5.Vehicles = 6; l5.DoubleDeckers = true; }
        var l6 = c.CreateLine(TransitMode.Bus, Stops((700, 1880), (900, 1880), (1100, 1880), (903, 1700), (902, 1600), (1100, 1527)));
        if (l6 != null) l6.Vehicles = 4;
        c.BuildStop(V(1500, 262), StopKind.TaxiRank);
    }

    /// <summary>Phase 5: welfare and justice.</summary>
    static void PlaceSociety(City c, bool city)
    {
        Svc(c, ServiceType.JobCentre, 1225, 1018);
        Svc(c, ServiceType.Hostel, 1560, 1185);
        Svc(c, ServiceType.FoodBank, 1800, 1018);
        Svc(c, ServiceType.MagistratesCourt, 1590, 965);
        Svc(c, ServiceType.ProbationOffice, 1760, 1018);
        foreach (var (x, y) in new[] { (1300f, 1650f), (1250f, 1325f), (1350f, 1322f), (1150f, 1012f), (1690f, 1290f) }) Svc(c, ServiceType.CctvCamera, x, y);
        if (!city) return;
        Svc(c, ServiceType.JobCentre, 655, 110);
        Svc(c, ServiceType.JobCentre, 1300, 1720);
        Svc(c, ServiceType.Hostel, 1080, 560);
        Svc(c, ServiceType.FoodBank, 900, 230);
        Svc(c, ServiceType.CrownCourt, 1290, 720);
        Svc(c, ServiceType.MagistratesCourt, 1292, 790);
        Svc(c, ServiceType.Prison, 540, 690);
        Svc(c, ServiceType.ProbationOffice, 1880, 300);
        foreach (var (x, y) in new[] { (1350f, 262f), (1600f, 262f), (900f, 300f), (900f, 460f) }) Svc(c, ServiceType.CctvCamera, x, y + 8);
    }

    static void PlaceLeisure(City c, bool city)
    {
        if (city)
        {
            // the city fills the town's north side, so its leisure quarter sits west of it, between the town and the river
            Road(c, V(470, 1332), null, V(475, 1990), RoadType.Street);
            c.RefreshNetwork();
            Svc(c, ServiceType.Stadium, 380, 1700);
            Svc(c, ServiceType.Park, 400, 1470);
            Svc(c, ServiceType.PlayingFields, 390, 1880);
            Svc(c, ServiceType.LeisureCentre, 535, 1560);
            Svc(c, ServiceType.Hotel, 535, 1420);
            Svc(c, ServiceType.VisitorCentre, 535, 1480);
            Svc(c, ServiceType.Museum, 535, 1660);
            Svc(c, ServiceType.MarketSquare, 535, 1760);
        }
        else
        {
            Road(c, V(1640, 999), null, V(1642, 690), RoadType.Street);
            Road(c, V(1960, 999), null, V(1958, 690), RoadType.Street);
            Road(c, V(1330, 742), V(1640, 738), V(1958, 735), RoadType.Street);
            c.RefreshNetwork();
            Svc(c, ServiceType.Stadium, 1800, 815);
            Svc(c, ServiceType.LeisureCentre, 1570, 785);
            Svc(c, ServiceType.PlayingFields, 1470, 690);
            Svc(c, ServiceType.Hotel, 1600, 705);
            Svc(c, ServiceType.VisitorCentre, 1680, 712);
            Svc(c, ServiceType.Park, 1765, 695);
            Svc(c, ServiceType.Museum, 1880, 702);
            Svc(c, ServiceType.MarketSquare, 1200, 1325);
        }
        // the demo's club starts a season straight away (a new town's club waits for August)
        c.GrowNow();
        if (c.Football.Active) c.Football.StartSeason(c.Clock.Day);
    }

    static void Svc(City c, ServiceType t, float x, float y)
    {
        var why = new List<string>();
        foreach (var (dx, dy) in new[] { (0f, 0f), (30f, 0f), (-30f, 0f), (0f, -25f), (60f, 0f), (-60f, 0f), (0f, 25f), (90f, 0f), (-90f, 0f) })
        {
            if (c.PlaceService(t, V(x + dx, y + dy)) != null) return;
            why.Add(c.LastMessage);
        }
        Console.Error.WriteLine($"DemoTown service failed: {t} at {x},{y}: {string.Join(" / ", why.Distinct())}");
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
