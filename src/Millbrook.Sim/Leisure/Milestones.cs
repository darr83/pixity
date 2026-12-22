namespace Millbrook.Leisure;

/// <summary>A size the town reaches, with the government's growth grant for getting there.</summary>
public sealed record Milestone(int People, string Title, double Grant, string Text);

/// <summary>
/// Town milestones for games that start from the empty valley: as the town passes each size it gets a new
/// title and a one-off growth grant, enough for the next big service it will need. Nothing is locked.
/// Towns that are generated ready-made (the demo town and city) don't take part.
/// </summary>
public sealed class Milestones
{
    readonly City _c;
    public bool Active;
    public int Reached;                 // how many have been passed
    /// <summary>Set when one is reached, for the game to show; the game clears it.</summary>
    public Milestone JustReached;

    public static readonly Milestone[] All =
    {
        new(100,    "Hamlet",       500_000,    "The first hundred people have made their home here."),
        new(400,    "Village",      1_500_000,  "Enough families for a school and a GP surgery."),
        new(1_000,  "Large village", 2_500_000, "Time for a waste depot, a fire station and somewhere for the older children to learn."),
        new(2_000,  "Small town",   4_000_000,  "A police station, an ambulance station and a bus or two would go down well."),
        new(4_000,  "Market town",  8_000_000,  "The town needs its own hospital before long."),
        new(8_000,  "Town",         14_000_000, "Big enough for a college, a courthouse and a football ground."),
        new(15_000, "Large town",   18_000_000, "Trams and the railway start to make sense at this size."),
        new(30_000, "Borough",      25_000_000, "A proper centre of its own, with tower blocks and an office quarter."),
        new(50_000, "City",         40_000_000, "Letters patent have arrived: Millbrook is officially a city."),
    };

    public Milestones(City c) { _c = c; }

    public Milestone Next => Reached < All.Length ? All[Reached] : null;
    public string Title => Reached == 0 ? "New settlement" : All[Reached - 1].Title;

    /// <summary>Every town has a title from its size, even when it isn't playing for grants.</summary>
    public string TitleFor(int people)
    {
        if (Active) return Title;
        string t = "New settlement";
        foreach (var m in All) if (people >= m.People) t = m.Title;
        return t;
    }

    public void Daily()
    {
        if (!Active) return;
        while (Next is { } m && _c.Pop.Count >= m.People)
        {
            Reached++;
            _c.Council.TakeGrowthGrant(m.Grant);
            JustReached = m;
            _c.News($"Millbrook is now a {m.Title.ToLower()}: {m.People:N0} people, and a growth grant of £{m.Grant / 1e6:0.#}m");
        }
    }
}
