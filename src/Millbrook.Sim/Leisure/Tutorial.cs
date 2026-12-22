using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Leisure;

public sealed class TutorialStep
{
    public string Title, Text;
    public string Tool;                         // which tool to suggest ("Roads", "Zoning", "Services"…)
    public Func<City, Tutorial, bool> Done;     // null: the player presses Next
}

/// <summary>
/// The first-game tutorial: a short list of steps from the empty valley to a working little town.
/// Each step checks the real town (a road built, a zone drawn, power on…) and moves on by itself.
/// </summary>
public sealed class Tutorial
{
    public bool Active;
    public int Step;
    public float StartRoads;
    public bool CouncilOpened;                  // set by the game when the Council screen is opened

    static bool Has(City c, ServiceType t) => c.Zones.Buildings.Any(b => b.Alive && b.IsService && b.Service == t);

    public static readonly TutorialStep[] Steps =
    {
        new() { Title = "Welcome to Millbrook", Text = "This valley is yours to build. One road comes in from the outside world at the bottom of the map: everything else is up to you. Pan with WASD or by dragging the middle mouse button, zoom with the wheel, and turn the view with Q and E. Ctrl+Z takes back your last piece of building." },
        new() { Title = "Build a road", Tool = "Roads", Text = "Pick Roads (R). Click on the end of the A-road to start, click to bend, and click again to finish. Build at least 200 m of street off it.", Done = (c, t) => c.Roads.TotalLength() >= t.StartRoads + 200 },
        new() { Title = "Zone some homes", Tool = "Zoning", Text = "Pick Zoning (Z) and choose Residential. Click points around the land beside your new street and close the shape: side streets, houses, gardens and driveways are laid out for you, and you can change the layout before you confirm. Or pick Along a road and click a street to line it with homes. Private lots sell for money now; social homes earn rent.", Done = (c, t) => c.Zones.Zones.Any(z => z.Type == ZoneType.Residential) },
        new() { Title = "Zone some jobs", Tool = "Zoning", Text = "People need work. Zone some shops beside a busy road, or industry a little further away from the homes. The three demand bars show what the town wants; hover over them to see why.", Done = (c, t) => c.Zones.Zones.Any(z => z.Type != ZoneType.Residential) },
        new() { Title = "Switch the power on", Tool = "Services", Text = "Open Services (V) and go to Utilities. The quick way is a National Grid link close to your homes, which connects every building within 650 m. A wind turbine and a substation cost more to build but far less to run.", Done = (c, t) => Has(c, ServiceType.GridConnection) || Has(c, ServiceType.Substation) && (Has(c, ServiceType.WindTurbine) || Has(c, ServiceType.GasPowerStation) || Has(c, ServiceType.SolarFarm)) },
        new() { Title = "Turn the taps on", Tool = "Services", Text = "Build a water pumping station on the river bank, and a water tower near the homes.", Done = (c, t) => Has(c, ServiceType.WaterPumping) && Has(c, ServiceType.WaterTower) },
        new() { Title = "Let them move in", Text = "Speed time up (press 3 or 4), or press . to skip ahead by days or weeks, and watch the first families arrive. Click a house or a person to see who lives there.", Done = (c, t) => c.Pop.Count >= 100 },
        new() { Title = "Open a school", Tool = "Services", Text = "Families have children. In Services, Education, build a primary school close to the homes.", Done = (c, t) => Has(c, ServiceType.PrimarySchool) },
        new() { Title = "Check the books", Text = "Press M (or Council in the top bar) to see the budget: council tax, service budgets, and what came in and went out last month.", Done = (c, t) => t.CouncilOpened },
        new() { Title = "Somewhere to play", Tool = "Services", Text = "In Services, Leisure, build a park or playing fields. People who exercise are healthier and happier, and parks host the summer fair and bonfire night.", Done = (c, t) => Has(c, ServiceType.Park) || Has(c, ServiceType.PlayingFields) },
        new() { Title = "Over to you", Text = "That's the basics. The town earns a growth grant each time it reaches a new size, from hamlet to city. The advisers (top bar) will point out problems as it grows, and the Gazette prints the week's news every Monday. Good luck!" },
    };

    public TutorialStep Current => Active && Step < Steps.Length ? Steps[Step] : null;

    public void Start(City c)
    {
        Active = true; Step = 0; CouncilOpened = false;
        StartRoads = (float)c.Roads.TotalLength();
    }

    public void Next() { if (Active) { Step++; if (Step >= Steps.Length) Active = false; } }
    public void Skip() => Active = false;

    /// <summary>Called a few times a second by the game (and by tests): moves on once a step is done.</summary>
    public bool Check(City c)
    {
        var s = Current;
        if (s?.Done == null || !s.Done(c, this)) return false;
        Next();
        return true;
    }

    internal void Write(BinaryWriter w) { w.Write(Active); w.Write(Step); w.Write(StartRoads); w.Write(CouncilOpened); }
    internal void Read(BinaryReader r) { Active = r.ReadBoolean(); Step = r.ReadInt32(); StartRoads = r.ReadSingle(); CouncilOpened = r.ReadBoolean(); }
}
