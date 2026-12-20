namespace Millbrook.Roads;

/// <summary>What is painted or built along the kerb of a road (both sides).</summary>
public enum Kerbside : byte
{
    Unmarked,      // no markings: residents park outside their homes, as before
    Bays,          // marked parking bays (free), 2 m wide on each side
    PayAndDisplay, // marked bays that charge the council's parking tariff
    SingleYellow,  // no parking 8:00–18:30
    DoubleYellow,  // no parking at any time
}

/// <summary>Space for cycling along a road (both sides).</summary>
public enum BikeLane : byte
{
    None,
    Painted,       // a 1.5 m lane marked on the road beside the traffic
    Track,         // a 2 m kerbed cycle track between the road and the pavement
}

/// <summary>Road types are data. Add a row to add a road type (append only: saves store the id).</summary>
public sealed class RoadType
{
    public int Id;
    public string Name;
    public string Blurb = "";
    public int LanesFwd, LanesBack;
    public float LaneWidth;
    public float SpeedMph;
    public float Pavement;     // each side, metres
    public float Median;       // central reservation, metres
    public int Priority;       // higher = major road at junctions
    public float CostPerMetre; // £
    public bool OneWay;
    public bool CentreLine;
    public bool Markings = true;
    public bool Verge;         // grass verge instead of a paved footway (country lanes)
    public bool Lit = true;    // street lights
    public bool Trams = true;  // tram rails may be laid
    public bool Buildable = true;
    public Kerbside DefaultKerb = Kerbside.Unmarked;
    public BikeLane DefaultBike = BikeLane.None;

    public float Speed => SpeedMph * 0.44704f;
    public int Lanes => LanesFwd + LanesBack;
    /// <summary>Half the width of the traffic lanes and central reservation (no bays or bike lanes).</summary>
    public float HalfWidth => Lanes * LaneWidth * 0.5f + Median * 0.5f;
    public float HalfWidthWithPavement => HalfWidth + Pavement;

    public const int Close = 0, Street = 1, HighStreet = 2, ARoad = 3, DualCarriageway = 4, RoundaboutRing = 5,
        CountryLane = 6, OneWayStreet = 7, Avenue = 8, IndustrialRoad = 9, RoundaboutRing2 = 10;

    /// <summary>True for the ring of a roundabout (one lane or two).</summary>
    public static bool IsRing(int type) => type is RoundaboutRing or RoundaboutRing2;

    public static readonly RoadType[] All =
    {
        new() { Id = 0, Name = "Close",            LanesFwd = 1, LanesBack = 1, LaneWidth = 3.0f,  SpeedMph = 20, Pavement = 1.6f, Priority = 0, CostPerMetre = 220, CentreLine = false,
                Blurb = "Quiet cul-de-sacs and estate roads" },
        new() { Id = 1, Name = "Street",           LanesFwd = 1, LanesBack = 1, LaneWidth = 3.25f, SpeedMph = 30, Pavement = 2.0f, Priority = 1, CostPerMetre = 300, CentreLine = true,
                Blurb = "Ordinary town street" },
        new() { Id = 2, Name = "High street",      LanesFwd = 1, LanesBack = 1, LaneWidth = 3.5f,  SpeedMph = 20, Pavement = 3.5f, Priority = 1, CostPerMetre = 420, CentreLine = true,
                DefaultKerb = Kerbside.DoubleYellow, Blurb = "Wide pavements for shoppers" },
        new() { Id = 3, Name = "A-road",           LanesFwd = 1, LanesBack = 1, LaneWidth = 3.65f, SpeedMph = 40, Pavement = 1.8f, Priority = 2, CostPerMetre = 480, CentreLine = true,
                Blurb = "Main road between districts" },
        new() { Id = 4, Name = "Dual carriageway", LanesFwd = 2, LanesBack = 2, LaneWidth = 3.65f, SpeedMph = 50, Pavement = 1.5f, Priority = 3, CostPerMetre = 900, CentreLine = true,
                Trams = false, Blurb = "Two lanes each way, no pavements to walk on" },
        new() { Id = 5, Name = "Roundabout",       LanesFwd = 1, LanesBack = 0, LaneWidth = 5.0f,  SpeedMph = 20, Pavement = 1.5f, Priority = 9, CostPerMetre = 520, OneWay = true, CentreLine = false,
                Buildable = false },
        new() { Id = 6, Name = "Country lane",     LanesFwd = 1, LanesBack = 1, LaneWidth = 2.75f, SpeedMph = 40, Pavement = 1.2f, Priority = 0, CostPerMetre = 150, CentreLine = false,
                Verge = true, Lit = false, Blurb = "Narrow and cheap, grass verges, no lights" },
        new() { Id = 7, Name = "One-way street",   LanesFwd = 2, LanesBack = 0, LaneWidth = 3.0f,  SpeedMph = 30, Pavement = 2.0f, Priority = 1, CostPerMetre = 300, OneWay = true, CentreLine = false,
                Trams = false, Blurb = "Two lanes, traffic flows the way you draw it" },
        new() { Id = 8, Name = "Avenue",           LanesFwd = 2, LanesBack = 2, LaneWidth = 3.25f, SpeedMph = 30, Pavement = 3.0f, Median = 3.0f, Priority = 2, CostPerMetre = 820, CentreLine = false,
                Blurb = "Two lanes each way, tree-lined central reservation" },
        new() { Id = 9, Name = "Industrial road",  LanesFwd = 1, LanesBack = 1, LaneWidth = 4.0f,  SpeedMph = 30, Pavement = 1.5f, Priority = 1, CostPerMetre = 380, CentreLine = true,
                DefaultKerb = Kerbside.DoubleYellow, Blurb = "Wide lanes for lorries" },
        new() { Id = 10, Name = "Roundabout (two lanes)", LanesFwd = 2, LanesBack = 0, LaneWidth = 4.0f, SpeedMph = 20, Pavement = 1.5f, Priority = 9, CostPerMetre = 760, OneWay = true, CentreLine = false,
                Buildable = false },
    };

    /// <summary>The road types the road tool offers, in menu order (keys 1–9).</summary>
    public static readonly int[] Menu = { Close, Street, HighStreet, ARoad, DualCarriageway, CountryLane, OneWayStreet, Avenue, IndustrialRoad };

    public static RoadType Get(int id) => All[id];

    // ---------------------------------------------------------------- kerbside and cycling extras

    public const float BayWidth = 2.0f, PaintedBikeWidth = 1.5f, TrackWidth = 2.0f, BayLength = 6f;

    /// <summary>Extra cost per metre of road (both sides) for kerbside markings and cycle lanes.</summary>
    public static float ExtraCost(Kerbside k, BikeLane b) =>
        (k switch { Kerbside.Bays => 60, Kerbside.PayAndDisplay => 80, Kerbside.SingleYellow => 6, Kerbside.DoubleYellow => 10, _ => 0 })
        + (b switch { BikeLane.Painted => 45, BikeLane.Track => 160, _ => 0 });

    public static string KerbName(Kerbside k) => k switch
    {
        Kerbside.Bays => "Parking bays", Kerbside.PayAndDisplay => "Pay & display", Kerbside.SingleYellow => "Single yellow",
        Kerbside.DoubleYellow => "Double yellow", _ => "Unmarked",
    };

    public static string BikeName(BikeLane b) => b switch { BikeLane.Painted => "Painted lane", BikeLane.Track => "Cycle track", _ => "No bike lane" };
}

/// <summary>What to build: road type plus kerbside and cycling options.</summary>
public readonly record struct RoadSpec(int Type, Kerbside Kerb, BikeLane Bike)
{
    public static RoadSpec Plain(int type) => new(type, Kerbside.Unmarked, BikeLane.None);
    public static RoadSpec Default(int type) => new(type, RoadType.Get(type).DefaultKerb, RoadType.Get(type).DefaultBike);
    public RoadType RT => RoadType.Get(Type);
    public float CostPerMetre => RT.CostPerMetre + RoadType.ExtraCost(Kerb, Bike);
    public bool HasBays => Kerb is Kerbside.Bays or Kerbside.PayAndDisplay;
    /// <summary>Kerb-to-kerb half width: lanes, then a painted bike lane, then parking bays at the kerb.</summary>
    public float HalfWidth => RT.HalfWidth + (Bike == BikeLane.Painted ? RoadType.PaintedBikeWidth : 0) + (HasBays ? RoadType.BayWidth : 0);
    public float HalfWidthWithPavement => HalfWidth + (Bike == BikeLane.Track ? RoadType.TrackWidth : 0) + RT.Pavement;
}
