namespace Millbrook.Services;

public enum ServiceCategory : byte { Education, Health, Emergency, DeathCare, Utilities, Transport, Welfare, Justice, Leisure, Tourism }

public enum ServiceType : byte
{
    PrimarySchool, SecondarySchool, College,
    GpSurgery, Hospital, CareHome,
    FireStation, PoliceStation, AmbulanceStation,
    FuneralDirector, Cemetery, Crematorium,
    GasPowerStation, WindTurbine, Substation, WaterPumping, WaterTower, SewageWorks, WasteDepot,
    BusDepot, TramDepot, TaxiOffice, CarPark, MultiStoreyCarPark,
    JobCentre, Hostel, FoodBank, MagistratesCourt, CrownCourt, Prison, ProbationOffice, CctvCamera,
    // Phase 6: leisure, sport and tourism
    Park, PlayingFields, LeisureCentre, Stadium, MarketSquare, Museum, Hotel, VisitorCentre,
    // small-town versions and more ways to make power (after version 1)
    CommunitySchool, GridConnection, SolarFarm, SmallSewage,
    None = 255,
}

/// <summary>Service buildings are data: one row per type.</summary>
public sealed class ServiceInfo
{
    public ServiceType Type;
    public string Name;
    public ServiceCategory Category;
    public float Width, Depth;      // lot size, metres (width along the road)
    public int Floors;
    public float FloorHeight = 3.4f;
    public int Jobs;
    public int MinEdu;
    public int Capacity;            // pupils, patients, beds, plots, kW, m³/day…
    public int Units;               // vehicles: engines, cars, ambulances, hearses, lorries
    public float Cost;              // £ to build
    public float Upkeep;            // £ per month at 100% budget
    public float Radius;            // coverage for substations / water towers
    public bool NearWater;          // must be built by a river or lake
    public bool AllDay;             // staffed around the clock (shift work)
    public string Blurb;
    public bool Outdoor;            // events here depend on the weather
    public bool Unique;             // only one may be built

    public static readonly ServiceInfo[] All =
    {
        new() { Type = ServiceType.PrimarySchool,    Name = "Primary school",     Category = ServiceCategory.Education, Width = 70, Depth = 60,  Floors = 1, Jobs = 28,  MinEdu = 4, Capacity = 420,  Cost = 2_400_000, Upkeep = 42_000,  Blurb = "Ages 4–10. 420 places." },
        new() { Type = ServiceType.SecondarySchool,  Name = "Secondary school",   Category = ServiceCategory.Education, Width = 110, Depth = 90, Floors = 2, Jobs = 80,  MinEdu = 4, Capacity = 1100, Cost = 6_500_000, Upkeep = 110_000, Blurb = "Ages 11–15. GCSEs at 16." },
        new() { Type = ServiceType.College,          Name = "Sixth form college", Category = ServiceCategory.Education, Width = 70, Depth = 60,  Floors = 3, Jobs = 50,  MinEdu = 4, Capacity = 700,  Cost = 4_000_000, Upkeep = 70_000,  Blurb = "Ages 16–17. A-levels at 18." },
        new() { Type = ServiceType.GpSurgery,        Name = "GP surgery",         Category = ServiceCategory.Health,    Width = 34, Depth = 30,  Floors = 1, Jobs = 12,  MinEdu = 3, Capacity = 6000, Cost = 900_000,   Upkeep = 26_000,  Blurb = "Registers 6,000 patients; about 90 appointments a day." },
        new() { Type = ServiceType.Hospital,         Name = "Hospital",           Category = ServiceCategory.Health,    Width = 120, Depth = 100, Floors = 4, Jobs = 260, MinEdu = 3, Capacity = 140,  Cost = 28_000_000, Upkeep = 320_000, AllDay = true, Blurb = "A&E, wards (140 beds) and maternity." },
        new() { Type = ServiceType.CareHome,         Name = "Care home",          Category = ServiceCategory.Health,    Width = 40, Depth = 34,  Floors = 2, Jobs = 30,  MinEdu = 1, Capacity = 48,   Cost = 2_200_000, Upkeep = 38_000,  AllDay = true, Blurb = "48 beds for older people who need daily care." },
        new() { Type = ServiceType.FireStation,      Name = "Fire station",       Category = ServiceCategory.Emergency, Width = 40, Depth = 36,  Floors = 2, Jobs = 36,  MinEdu = 1, Units = 3,       Cost = 3_000_000, Upkeep = 45_000,  AllDay = true, Blurb = "3 fire engines." },
        new() { Type = ServiceType.PoliceStation,    Name = "Police station",     Category = ServiceCategory.Emergency, Width = 40, Depth = 34,  Floors = 2, Jobs = 44,  MinEdu = 2, Units = 4,       Cost = 3_200_000, Upkeep = 60_000,  AllDay = true, Blurb = "4 patrol cars; deters and solves crime." },
        new() { Type = ServiceType.AmbulanceStation, Name = "Ambulance station",  Category = ServiceCategory.Emergency, Width = 34, Depth = 30,  Floors = 1, Jobs = 30,  MinEdu = 3, Units = 4,       Cost = 1_800_000, Upkeep = 36_000,  AllDay = true, Blurb = "4 ambulances; patients go to A&E." },
        new() { Type = ServiceType.FuneralDirector,  Name = "Funeral director",   Category = ServiceCategory.DeathCare, Width = 22, Depth = 26,  Floors = 2, Jobs = 6,   MinEdu = 1, Units = 2,       Cost = 450_000,   Upkeep = 8_000,   Blurb = "2 private ambulances and hearses; arranges funerals." },
        new() { Type = ServiceType.Cemetery,         Name = "Cemetery",           Category = ServiceCategory.DeathCare, Width = 90, Depth = 80,  Floors = 1, Jobs = 4,   MinEdu = 0, Capacity = 600,  Cost = 700_000,   Upkeep = 5_000,   Blurb = "600 burial plots; fills up over time." },
        new() { Type = ServiceType.Crematorium,      Name = "Crematorium",        Category = ServiceCategory.DeathCare, Width = 46, Depth = 40,  Floors = 1, Jobs = 8,   MinEdu = 1, Capacity = 6,    Cost = 2_000_000, Upkeep = 14_000,  Blurb = "Chapel and cremations, 6 a day." },
        new() { Type = ServiceType.GasPowerStation,  Name = "Gas power station",  Category = ServiceCategory.Utilities, Width = 110, Depth = 90, Floors = 3, Jobs = 40,  MinEdu = 2, Capacity = 60_000, Cost = 18_000_000, Upkeep = 90_000, AllDay = true, Radius = 650, Blurb = "60 MW." },
        new() { Type = ServiceType.WindTurbine,      Name = "Wind turbine",       Category = ServiceCategory.Utilities, Width = 24, Depth = 24,  Floors = 1, Jobs = 0,   MinEdu = 0, Capacity = 3_000, Cost = 2_500_000, Upkeep = 4_000,   Blurb = "3 MW when the wind blows." },
        new() { Type = ServiceType.Substation,       Name = "Substation",         Category = ServiceCategory.Utilities, Width = 24, Depth = 22,  Floors = 1, Jobs = 0,   MinEdu = 0, Cost = 250_000,  Upkeep = 1_500,   Radius = 650, Blurb = "Connects buildings within 650 m to the grid." },
        new() { Type = ServiceType.WaterPumping,     Name = "Water pumping station", Category = ServiceCategory.Utilities, Width = 34, Depth = 30, Floors = 1, Jobs = 8, MinEdu = 1, Capacity = 9_000, Cost = 2_000_000, Upkeep = 18_000, Radius = 600, NearWater = true, Blurb = "Treats 9,000 m³ a day. Build by the river or lake." },
        new() { Type = ServiceType.WaterTower,       Name = "Water tower",        Category = ServiceCategory.Utilities, Width = 20, Depth = 20,  Floors = 1, Jobs = 0,   MinEdu = 0, Cost = 400_000,  Upkeep = 2_000,   Radius = 900, Blurb = "Supplies water pressure within 900 m." },
        new() { Type = ServiceType.SewageWorks,      Name = "Sewage works",       Category = ServiceCategory.Utilities, Width = 80, Depth = 70,  Floors = 1, Jobs = 12,  MinEdu = 1, Capacity = 9_000, Cost = 3_500_000, Upkeep = 22_000, Blurb = "Treats 9,000 m³ a day; overloads pollute the river." },
        new() { Type = ServiceType.WasteDepot,       Name = "Waste depot",        Category = ServiceCategory.Utilities, Width = 60, Depth = 50,  Floors = 1, Jobs = 24,  MinEdu = 0, Units = 4,       Cost = 1_500_000, Upkeep = 30_000, Blurb = "4 bin lorries collect each street on its bin day." },
        new() { Type = ServiceType.BusDepot,         Name = "Bus depot",          Category = ServiceCategory.Transport, Width = 90, Depth = 70,  Floors = 1, Jobs = 90,  MinEdu = 0, Units = 40,      Cost = 4_000_000, Upkeep = 40_000, AllDay = true, Blurb = "Garage, drivers and fitters for up to 40 buses. Bus lines need one." },
        new() { Type = ServiceType.TramDepot,        Name = "Tram depot",         Category = ServiceCategory.Transport, Width = 100, Depth = 70, Floors = 1, Jobs = 60,  MinEdu = 1, Units = 16,      Cost = 9_000_000, Upkeep = 55_000, AllDay = true, Blurb = "Sheds and crews for up to 16 trams. Tram lines need one." },
        new() { Type = ServiceType.TaxiOffice,       Name = "Taxi firm",          Category = ServiceCategory.Transport, Width = 24, Depth = 26,  Floors = 2, Jobs = 34,  MinEdu = 0, Units = 14,      Cost = 150_000,   Upkeep = 0,      AllDay = true, Blurb = "Licenses a private firm: black cabs and minicabs, drivers on shifts. Pays the council a licence fee per cab." },
        new() { Type = ServiceType.CarPark,          Name = "Car park",           Category = ServiceCategory.Transport, Width = 50, Depth = 46,  Floors = 1, Jobs = 0,   MinEdu = 0, Capacity = 110,  Cost = 350_000,   Upkeep = 1_500,  Blurb = "110 pay-and-display spaces for drivers visiting nearby." },
        new() { Type = ServiceType.MultiStoreyCarPark, Name = "Multi-storey car park", Category = ServiceCategory.Transport, Width = 48, Depth = 44, Floors = 5, FloorHeight = 3.0f, Jobs = 4, MinEdu = 0, Capacity = 420, Cost = 3_600_000, Upkeep = 9_000, AllDay = true, Blurb = "420 spaces on five decks." },
        new() { Type = ServiceType.JobCentre,        Name = "Job Centre",         Category = ServiceCategory.Welfare,   Width = 34, Depth = 28,  Floors = 2, Jobs = 40,  MinEdu = 2, Capacity = 1500, Cost = 1_200_000, Upkeep = 32_000, Blurb = "Caseload of 1,500. Job seekers are matched faster, claim their benefits and can be sent on retraining." },
        new() { Type = ServiceType.Hostel,           Name = "Hostel",             Category = ServiceCategory.Welfare,   Width = 30, Depth = 26,  Floors = 3, Jobs = 12,  MinEdu = 1, Capacity = 40,   Cost = 1_400_000, Upkeep = 26_000, AllDay = true, Blurb = "Emergency housing for 40 homeless households while they wait for a home." },
        new() { Type = ServiceType.FoodBank,         Name = "Food bank",          Category = ServiceCategory.Welfare,   Width = 20, Depth = 22,  Floors = 1, Jobs = 4,   MinEdu = 0, Capacity = 300,  Cost = 120_000,   Upkeep = 0,      Radius = 2000, Blurb = "Run by a charity. Opens only while the council pays food bank grants (a policy). Helps 300 households in debt." },
        new() { Type = ServiceType.MagistratesCourt, Name = "Magistrates' court", Category = ServiceCategory.Justice,   Width = 40, Depth = 32,  Floors = 2, Jobs = 40,  MinEdu = 3, Capacity = 10,   Cost = 3_500_000, Upkeep = 40_000, Blurb = "Hears 10 minor cases a day: theft, vandalism, minor assaults." },
        new() { Type = ServiceType.CrownCourt,       Name = "Crown court",        Category = ServiceCategory.Justice,   Width = 60, Depth = 46,  Floors = 3, Jobs = 80,  MinEdu = 4, Capacity = 3,    Cost = 9_000_000, Upkeep = 80_000, Blurb = "Hears 3 serious cases a day: burglary and serious assault." },
        new() { Type = ServiceType.Prison,           Name = "Prison",             Category = ServiceCategory.Justice,   Width = 150, Depth = 120, Floors = 3, Jobs = 220, MinEdu = 1, Capacity = 400, Cost = 30_000_000, Upkeep = 260_000, AllDay = true, Blurb = "400 places. Without one, sentences are served out of town." },
        new() { Type = ServiceType.ProbationOffice,  Name = "Probation office",   Category = ServiceCategory.Justice,   Width = 26, Depth = 24,  Floors = 2, Jobs = 24,  MinEdu = 3, Capacity = 300,  Cost = 800_000,   Upkeep = 22_000, Blurb = "Supervises 300 offenders on probation or after release; cuts reoffending." },
        new() { Type = ServiceType.CctvCamera,       Name = "CCTV camera",        Category = ServiceCategory.Justice,   Width = 6,  Depth = 6,   Floors = 1, Jobs = 0,   MinEdu = 0, Cost = 25_000,    Upkeep = 300,    Radius = 160, Blurb = "Covers 160 m. Deters crime and helps detectives solve cases." },
        // Phase 6: leisure, sport and tourism
        new() { Type = ServiceType.Park,             Name = "Park",               Category = ServiceCategory.Leisure,   Width = 80, Depth = 70,  Floors = 1, Jobs = 3,   MinEdu = 0, Capacity = 400,  Cost = 450_000,   Upkeep = 4_000,  Outdoor = true, Blurb = "Lawns, paths, a play area and a bandstand. Joggers, dog walkers and the Saturday park run; hosts fairs and bonfire night." },
        new() { Type = ServiceType.PlayingFields,    Name = "Playing fields",     Category = ServiceCategory.Leisure,   Width = 110, Depth = 80, Floors = 1, Jobs = 3,   MinEdu = 0, Capacity = 160,  Cost = 650_000,   Upkeep = 6_000,  Outdoor = true, Blurb = "Football and cricket pitches with changing rooms. Sunday league and cricket clubs form here." },
        new() { Type = ServiceType.LeisureCentre,    Name = "Leisure centre",     Category = ServiceCategory.Leisure,   Width = 64, Depth = 52,  Floors = 2, Jobs = 32,  MinEdu = 1, Capacity = 700,  Cost = 6_000_000, Upkeep = 48_000, Blurb = "Pool, gym and sports hall. 700 visits a day at £4.50 each; keeps people healthy." },
        new() { Type = ServiceType.Stadium,          Name = "Football ground",    Category = ServiceCategory.Leisure,   Width = 140, Depth = 115, Floors = 1, Jobs = 24, MinEdu = 0, Capacity = 2500, Cost = 7_500_000, Upkeep = 22_000, Unique = true, Outdoor = true, Blurb = "Home of Millbrook Town FC. Starts with 2,500 places; add stands to grow it. Also hosts concerts." },
        new() { Type = ServiceType.MarketSquare,     Name = "Market square",      Category = ServiceCategory.Leisure,   Width = 56, Depth = 44,  Floors = 1, Jobs = 2,   MinEdu = 0, Capacity = 1500, Cost = 900_000,   Upkeep = 5_000,  Outdoor = true, Blurb = "Paved square with a clock and stalls. Weekly market, Christmas lights and New Year's Eve." },
        new() { Type = ServiceType.Museum,           Name = "Museum",             Category = ServiceCategory.Tourism,   Width = 56, Depth = 44,  Floors = 2, FloorHeight = 4.4f, Jobs = 18, MinEdu = 3, Capacity = 900, Cost = 5_000_000, Upkeep = 28_000, Blurb = "Mill heritage museum. A big draw for visitors; residents like it too." },
        new() { Type = ServiceType.Hotel,            Name = "Hotel",              Category = ServiceCategory.Tourism,   Width = 40, Depth = 34,  Floors = 5, FloorHeight = 3.2f, Jobs = 38, MinEdu = 0, Capacity = 120, Cost = 300_000, Upkeep = 0, Blurb = "A private hotel on a council site: 120 rooms so visitors stay the night. Pays business rates on rooms let." },
        new() { Type = ServiceType.VisitorCentre,    Name = "Visitor centre",     Category = ServiceCategory.Tourism,   Width = 28, Depth = 24,  Floors = 1, Jobs = 6,   MinEdu = 2, Capacity = 400,  Cost = 600_000,   Upkeep = 7_000,  Blurb = "Maps, tours and souvenirs. Raises the town's appeal and runs a tour coach on busy days." },
        new() { Type = ServiceType.CommunitySchool,  Name = "Community high school", Category = ServiceCategory.Education, Width = 74, Depth = 70, Floors = 2, Jobs = 26, MinEdu = 4, Capacity = 320, Cost = 1_900_000, Upkeep = 34_000, Blurb = "A small secondary school, ages 11–15, for a town that can't fill a big one yet. 320 places." },
        new() { Type = ServiceType.GridConnection,   Name = "National Grid link", Category = ServiceCategory.Utilities, Width = 40, Depth = 34,  Floors = 1, Jobs = 0,   MinEdu = 0, Capacity = 6_000, Cost = 900_000,  Upkeep = 21_000, Radius = 650, Blurb = "Buys 6 MW from the grid day and night, whatever the wind. Dear to run. Also connects buildings within 650 m." },
        new() { Type = ServiceType.SolarFarm,        Name = "Solar farm",         Category = ServiceCategory.Utilities, Width = 90, Depth = 70,  Floors = 1, Jobs = 0,   MinEdu = 0, Capacity = 2_500, Cost = 1_300_000, Upkeep = 2_500, Blurb = "Up to 2.5 MW in the middle of a sunny day; much less under cloud and nothing at night." },
        new() { Type = ServiceType.SmallSewage,      Name = "Reed-bed sewage works", Category = ServiceCategory.Utilities, Width = 50, Depth = 44, Floors = 1, Jobs = 3, MinEdu = 1, Capacity = 700,  Cost = 550_000,   Upkeep = 4_500, Blurb = "Cleans 700 m³ a day, enough for about 4,000 people." },
    };

    public static ServiceInfo Get(ServiceType t) => All[(int)t];
    static ServiceInfo() { for (int i = 0; i < All.Length; i++) if ((int)All[i].Type != i) throw new InvalidOperationException($"ServiceInfo row {i} is {All[i].Type}"); }
    public static IEnumerable<ServiceInfo> In(ServiceCategory c) => All.Where(a => a.Category == c);
}
