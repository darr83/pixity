using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;

namespace Millbrook.Zoning;

public enum ZoneType : byte { Residential, Commercial, Industrial }
public enum Tenure : byte { Private, Social }
public enum Style : byte { Terrace, Semi, Detached, Flats, Shops, Offices, Factory, Warehouse, Service, Tower, OfficeTower }
public enum BuildState : byte { Planned, Building, Built }

public sealed class StyleInfo
{
    public Style Style;
    public string Name;
    public ZoneType Zone;
    public float LotWidth, LotDepth;
    public float Setback, HouseDepth;
    public int Floors;
    public float FloorHeight;
    public bool Gable;
    public float SalePrice;     // one-off, private lots
    public float CouncilTax;    // monthly per occupied home
    public int MinEdu;          // for jobs
    public bool Hidden;         // not offered in the zoning tool

    public static readonly StyleInfo[] All =
    {
        new() { Style = Style.Terrace,   Name = "Victorian terraces", Zone = ZoneType.Residential, LotWidth = 4.6f, LotDepth = 17, Setback = 2.0f, HouseDepth = 8,  Floors = 2, FloorHeight = 2.8f, Gable = true,  SalePrice = 6000,   CouncilTax = 115 },
        new() { Style = Style.Semi,      Name = "Semis",              Zone = ZoneType.Residential, LotWidth = 8.5f, LotDepth = 21, Setback = 4.5f, HouseDepth = 8,  Floors = 2, FloorHeight = 2.8f, Gable = true,  SalePrice = 11000,  CouncilTax = 145 },
        new() { Style = Style.Detached,  Name = "Detached",           Zone = ZoneType.Residential, LotWidth = 12f,  LotDepth = 25, Setback = 6f,   HouseDepth = 9,  Floors = 2, FloorHeight = 2.9f, Gable = true,  SalePrice = 16000,  CouncilTax = 190 },
        new() { Style = Style.Flats,     Name = "Flats",              Zone = ZoneType.Residential, LotWidth = 24f,  LotDepth = 26, Setback = 4f,   HouseDepth = 14, Floors = 5, FloorHeight = 3.0f, Gable = false, SalePrice = 45000,  CouncilTax = 100 },
        new() { Style = Style.Shops,     Name = "High street shops",  Zone = ZoneType.Commercial,  LotWidth = 7.5f, LotDepth = 18, Setback = 0.3f, HouseDepth = 12, Floors = 2, FloorHeight = 3.2f, Gable = true,  SalePrice = 12000,  MinEdu = 0 },
        new() { Style = Style.Offices,   Name = "Offices",            Zone = ZoneType.Commercial,  LotWidth = 24f,  LotDepth = 28, Setback = 4f,   HouseDepth = 16, Floors = 5, FloorHeight = 3.4f, Gable = false, SalePrice = 50000,  MinEdu = 2 },
        new() { Style = Style.Factory,   Name = "Factories",          Zone = ZoneType.Industrial,  LotWidth = 32f,  LotDepth = 40, Setback = 8f,   HouseDepth = 24, Floors = 1, FloorHeight = 8f,   Gable = true,  SalePrice = 30000,  MinEdu = 0 },
        new() { Style = Style.Service,   Name = "Public service",     Zone = ZoneType.Commercial,  LotWidth = 30f,  LotDepth = 30, Setback = 2f,   HouseDepth = 20, Floors = 1, FloorHeight = 3.4f, Gable = false, SalePrice = 0, Hidden = true },
        new() { Style = Style.Tower,     Name = "Tower blocks",       Zone = ZoneType.Residential, LotWidth = 34f,  LotDepth = 31, Setback = 5f,   HouseDepth = 18, Floors = 15, FloorHeight = 2.9f, Gable = false, SalePrice = 120000, CouncilTax = 100 },
        new() { Style = Style.OfficeTower, Name = "Office towers",    Zone = ZoneType.Commercial,  LotWidth = 34f,  LotDepth = 31, Setback = 5f,   HouseDepth = 20, Floors = 12, FloorHeight = 3.6f, Gable = false, SalePrice = 140000, MinEdu = 1 },
        new() { Style = Style.Warehouse, Name = "Warehouses",         Zone = ZoneType.Industrial,  LotWidth = 40f,  LotDepth = 46, Setback = 10f,  HouseDepth = 28, Floors = 1, FloorHeight = 9f,   Gable = false, SalePrice = 35000,  MinEdu = 0 },
    };

    static StyleInfo[] _byStyle;
    public static StyleInfo Get(Style s)
    {
        if (_byStyle == null) { _byStyle = new StyleInfo[All.Length]; foreach (var a in All) _byStyle[(int)a.Style] = a; }
        return _byStyle[(int)s];
    }
    public static IEnumerable<StyleInfo> For(ZoneType z) => All.Where(a => a.Zone == z && !a.Hidden);
}

public sealed class Zone
{
    public int Id;
    public bool Alive = true;
    public ZoneType Type;
    public Tenure Tenure;
    public Style Style;
    public Vector2[] Polygon;
    public readonly List<int> Lots = new();
    public float SaleIncome;
    public int CreatedDay;
}

public sealed class Lot
{
    public int Id;
    public bool Alive = true;
    public int Zone;
    public Vector2[] Corners;   // front-left, front-right, back-right, back-left
    public int Seg;             // road it faces
    public float CentreS;       // where its driveway meets the road (from node A)
    public int Building = -1;
    public float Ground;        // flattened ground height
    public int Index;           // position in its row (semi pairing)

    public Vector2 Centre => (Corners[0] + Corners[1] + Corners[2] + Corners[3]) * 0.25f;
    public Vector2 FrontMid => (Corners[0] + Corners[1]) * 0.5f;

    /// <summary>Point inside the lot: u across the frontage (0..1), v from front to back (0..1).</summary>
    public Vector2 At(float u, float v)
    {
        var f = Vector2.Lerp(Corners[0], Corners[1], u);
        var b = Vector2.Lerp(Corners[3], Corners[2], u);
        return Vector2.Lerp(f, b, v);
    }
    public float Depth => Vector2.Distance(FrontMid, (Corners[2] + Corners[3]) * 0.5f);
}

public sealed class Building
{
    public int Id;
    public bool Alive = true;
    public int Lot;
    public int Zone;
    public Style Style;
    public Tenure Tenure;
    public BuildState State;
    public float Progress;      // 0..1 while building
    public Vector2[] Footprint; // 4 corners
    public float Ground;
    public int Floors;
    public int Homes;
    public int Jobs;
    public int MinEdu;
    public readonly List<int> Households = new();
    public readonly List<int> Workers = new();
    public uint Seed;
    public int Seg;             // access road
    public float CentreS;
    public Services.ServiceType Service = Services.ServiceType.None;
    public float Waste;         // uncollected rubbish (bags)
    public float Damage;        // 0..1 fire damage
    public bool Powered = true, Watered = true;
    // Phase 5
    public float LandValue = 1;  // 1 = city average
    public int Business = -1;    // the firm or shop that trades here
    public int Posts = -1;       // jobs the employer wants filled (-1 = all of them)
    public int Outside;          // posts filled by commuters from outside the city
    public int JobTarget => Posts < 0 ? Jobs : Posts;
    public bool IsService => Service != Services.ServiceType.None;

    public Vector2 Centre => (Footprint[0] + Footprint[1] + Footprint[2] + Footprint[3]) * 0.25f;
    public bool IsHome => Homes > 0;
    public bool IsWorkplace => Jobs > 0;
    public int VacantHomes => State == BuildState.Built && !IsService ? Math.Max(0, Homes - Households.Count) : 0;
    public int VacantJobs => State == BuildState.Built ? Math.Max(0, JobTarget - Workers.Count - Outside) : 0;
}
