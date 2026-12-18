namespace Millbrook.Roads;

/// <summary>Road types are data. Add a row to add a road type.</summary>
public sealed class RoadType
{
    public int Id;
    public string Name;
    public int LanesFwd, LanesBack;
    public float LaneWidth;
    public float SpeedMph;
    public float Pavement;     // each side, metres
    public int Priority;       // higher = major road at junctions
    public float CostPerMetre; // £
    public bool OneWay;
    public bool CentreLine;
    public bool Markings = true;

    public float Speed => SpeedMph * 0.44704f;
    public int Lanes => LanesFwd + LanesBack;
    public float HalfWidth => Lanes * LaneWidth * 0.5f;
    public float HalfWidthWithPavement => HalfWidth + Pavement;

    public const int Close = 0, Street = 1, HighStreet = 2, ARoad = 3, DualCarriageway = 4, RoundaboutRing = 5;

    public static readonly RoadType[] All =
    {
        new() { Id = 0, Name = "Close",            LanesFwd = 1, LanesBack = 1, LaneWidth = 3.0f,  SpeedMph = 20, Pavement = 1.6f, Priority = 0, CostPerMetre = 220, CentreLine = false },
        new() { Id = 1, Name = "Street",           LanesFwd = 1, LanesBack = 1, LaneWidth = 3.25f, SpeedMph = 30, Pavement = 2.0f, Priority = 1, CostPerMetre = 300, CentreLine = true },
        new() { Id = 2, Name = "High street",      LanesFwd = 1, LanesBack = 1, LaneWidth = 3.5f,  SpeedMph = 20, Pavement = 3.5f, Priority = 1, CostPerMetre = 420, CentreLine = true },
        new() { Id = 3, Name = "A-road",           LanesFwd = 1, LanesBack = 1, LaneWidth = 3.65f, SpeedMph = 40, Pavement = 1.8f, Priority = 2, CostPerMetre = 480, CentreLine = true },
        new() { Id = 4, Name = "Dual carriageway", LanesFwd = 2, LanesBack = 2, LaneWidth = 3.65f, SpeedMph = 50, Pavement = 1.5f, Priority = 3, CostPerMetre = 900, CentreLine = true },
        new() { Id = 5, Name = "Roundabout",       LanesFwd = 1, LanesBack = 0, LaneWidth = 5.0f,  SpeedMph = 20, Pavement = 1.5f, Priority = 9, CostPerMetre = 520, OneWay = true, CentreLine = false },
    };

    public static RoadType Get(int id) => All[id];
}
