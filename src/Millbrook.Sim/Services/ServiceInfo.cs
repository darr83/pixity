namespace Millbrook.Services;

public enum ServiceCategory : byte { Education, Health, Emergency, DeathCare, Utilities }

public enum ServiceType : byte
{
    PrimarySchool, SecondarySchool, College,
    GpSurgery, Hospital, CareHome,
    FireStation, PoliceStation, AmbulanceStation,
    FuneralDirector, Cemetery, Crematorium,
    GasPowerStation, WindTurbine, Substation, WaterPumping, WaterTower, SewageWorks, WasteDepot,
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
    };

    public static ServiceInfo Get(ServiceType t) => All[(int)t];
    public static IEnumerable<ServiceInfo> In(ServiceCategory c) => All.Where(a => a.Category == c);
}
