using Millbrook.Core;

namespace Millbrook.Leisure;

public sealed class Story
{
    public string Head;
    public string Body;
    public string Section;              // News, Sport, What's on, Visitors, Weather, Letters, Figures
}

public sealed class Edition
{
    public int No, Day;
    public string Headline = "";
    public readonly List<Story> Stories = new();
}

/// <summary>
/// The Millbrook Gazette: every Monday morning a new edition is written from what really happened in
/// the town that week: the news ticker (fires, court cases, elections, new clubs, events), the football,
/// what's on, visitors, the weather, the town's figures, and a letter from a grumbling resident about
/// whatever the advisers think is the worst problem.
/// </summary>
public sealed class Gazette
{
    readonly City _c;
    public readonly List<Edition> Editions = new();
    int _lastDay = -1, _lastPop = -1;
    double _lastFunds;
    float _lastUn = -1;

    public Gazette(City c) { _c = c; }

    public Edition Latest => Editions.Count > 0 ? Editions[^1] : null;

    static int Weight(string t)
    {
        string s = t.ToLowerInvariant();
        if (s.Contains("champions") || s.Contains("promoted")) return 10;
        if (s.Contains("local elections")) return 10;
        if (s.Contains("relegated") || s.Contains("refused promotion")) return 9;
        if (s.Contains("destroyed") || s.Contains("fire")) return 8;
        if (s.Contains("complaints")) return 7;
        if (s.Contains("prison") || s.Contains("sentenced") || s.Contains("court")) return 6;
        if (s.Contains("came") || s.Contains("booked")) return 5;
        if (s.Contains("policy")) return 5;
        if (s.Contains("millbrook town")) return 4;
        if (s.Contains("new club") || s.Contains("opens")) return 3;
        return 2;
    }

    /// <summary>Mondays: the new edition.</summary>
    public void Daily(int day)
    {
        if (GameClock.Epoch.AddDays(day).DayOfWeek != DayOfWeek.Monday) return;
        Write(day);
    }

    public Edition Write(int day)
    {
        var ed = new Edition { No = Editions.Count == 0 ? 1 : Editions[^1].No + 1, Day = day };
        double since = (_lastDay < 0 ? day - 7 : _lastDay) * 86400.0;
        var items = _c.NewsLog.Where(n => n.time >= since && !n.text.StartsWith("Gazette no. ")).Select(n => n.text).Distinct().ToList();
        var ranked = items.Select((t, i) => (t, w: Weight(t) * 100 + i)).OrderByDescending(x => x.w).Select(x => x.t).ToList();

        // the front page
        var f = _c.Football;
        if (ranked.Count > 0)
        {
            var top = ranked[0];
            ed.Headline = Headline(top);
            ed.Stories.Add(new Story { Section = "News", Head = ed.Headline, Body = top });
            foreach (var item in ranked.Skip(1).Where(x => !x.StartsWith("Millbrook Town") && !x.Contains(Football.ClubName)).Take(5))
                ed.Stories.Add(new Story { Section = "News", Head = Headline(item), Body = item });
        }
        else
        {
            ed.Headline = _c.Pop.Count > 0 ? "A quiet week in Millbrook" : "Plans drawn up for a new town in the valley";
            ed.Stories.Add(new Story { Section = "News", Head = ed.Headline, Body = _c.Pop.Count > 0 ? $"Nothing much to report: {_c.Pop.Count:N0} people went about their week." : "Surveyors have pegged out the line of a road into the empty valley." });
        }

        // the town's figures
        int pop = _c.Pop.Count;
        float un = (float)_c.UnemploymentRate * 100;
        var figures = new List<string> { $"Population {pop:N0}" + (_lastPop >= 0 ? $" ({(pop >= _lastPop ? "+" : "")}{pop - _lastPop:N0} this week)" : "") };
        if (pop > 0) figures.Add($"unemployment {un:F1}%" + (_lastUn >= 0 && Math.Abs(un - _lastUn) >= 0.2f ? (un > _lastUn ? ", up" : ", down") : ""));
        int births = _c.Pop.History.TakeLast(7).Sum(d => d.Births);
        int deaths = _c.DeathCare.Records.Count(r => day - r.Day <= 7);
        if (births + deaths > 0) figures.Add($"{births} births and {deaths} deaths");
        figures.Add($"council funds £{_c.Council.Funds / 1e6:F1}m" + (_lastDay >= 0 ? $" ({(_c.Council.Funds >= _lastFunds ? "+" : "−")}£{Math.Abs(_c.Council.Funds - _lastFunds) / 1000:N0}k)" : ""));
        ed.Stories.Add(new Story { Section = "Figures", Head = "The week in numbers", Body = string.Join(" · ", figures) });

        // sport
        var sport = new List<string>();
        if (f.Active)
        {
            if (f.LastReportDay >= day - 7 && f.LastReport.Length > 0) sport.Add(f.LastReport);
            if (f.InSeason && f.NextOurs is { } nx) sport.Add($"Next: {f.Describe(nx)}, {GameClock.Epoch.AddDays(nx.Day):ddd d MMM} {(nx.Hour > 18 ? "7.45pm" : "3pm")}.");
            else if (!f.InSeason && f.NextSeasonDay >= 0) sport.Add($"The new season starts on {GameClock.Epoch.AddDays(f.NextSeasonDay):d MMMM}.");
        }
        if (_c.Sport.LastRoundUp.Length > 0) sport.Add(_c.Sport.LastRoundUp);
        if (sport.Count > 0) ed.Stories.Add(new Story { Section = "Sport", Head = f.Active ? $"{(f.Form.Length > 0 && f.Form[^1] == 'W' ? "Town win" : f.Form.Length > 0 && f.Form[^1] == 'L' ? "Town beaten" : "Town")} — {f.DivisionName}" : "Sport", Body = string.Join(" ", sport) });

        // what's on
        var on = _c.Events.Upcoming.Where(e => e.Day >= day && e.Day < day + 14 && e.Type != EventType.ParkRun).Take(4).ToList();
        if (on.Count > 0)
            ed.Stories.Add(new Story { Section = "What's on", Head = "What's on", Body = string.Join(" · ", on.Select(e => $"{e.Name}, {_c.Events.VenueName(e.Venue)}, {GameClock.Epoch.AddDays(e.Day):ddd d MMM}")) });

        // visitors
        var t = _c.Tourism;
        if (t.VisitorsLastMonth + t.VisitorsMonth > 0)
            ed.Stories.Add(new Story { Section = "Visitors", Head = t.Score > 50 ? "Millbrook on the map" : "Visitors", Body = $"Attraction score {t.Score:F0}/100, reviews {t.Rating:F1}★. {t.ArrivalsToday:N0} visitors yesterday, {t.GuestsTonight:N0} staying in town." });

        // the weather
        var w = _c.Weather;
        ed.Stories.Add(new Story { Section = "Weather", Head = "Weather", Body = $"{Weather.Name(w.Season)}. Today: {w.Describe()}." + (w.SnowCover > 0.3f ? " Snow on the ground: take care on the roads." : "") });

        // a letter about the worst problem
        var worst = _c.Advisers.Current.FirstOrDefault(a => a.Severity >= 2);
        if (worst != null)
        {
            string who = _c.Pop.Persons.Count > 0 ? People.Names.First((int)(Rng.HashOf(day) % 60), day % 2 == 0) + " " + People.Names.Last((int)(Rng.HashOf(day + 1) % 80)) : "A reader";
            ed.Stories.Add(new Story { Section = "Letters", Head = "Letters", Body = $"\"{worst.Text}. When is the council going to do something?\" — {who}" });
        }

        Editions.Add(ed);
        if (Editions.Count > 30) Editions.RemoveAt(0);
        _lastDay = day; _lastPop = pop; _lastUn = un; _lastFunds = _c.Council.Funds;
        _c.News($"Gazette no. {ed.No}: {ed.Headline}");
        return ed;
    }

    static string Headline(string t)
    {
        var s = t;
        int cut = s.IndexOfAny(new[] { ':', '(' });
        if (cut > 12) s = s[..cut];
        if (s.Length > 70) s = s[..67].TrimEnd() + "…";
        return s.Trim();
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(_lastDay); w.Write(_lastPop); w.Write(_lastFunds); w.Write(_lastUn);
        w.Write(Editions.Count);
        foreach (var e in Editions)
        {
            w.Write(e.No); w.Write(e.Day); w.Write(e.Headline);
            w.Write(e.Stories.Count); foreach (var s in e.Stories) { w.Write(s.Section); w.Write(s.Head); w.Write(s.Body); }
        }
    }

    internal void Read(BinaryReader r)
    {
        _lastDay = r.ReadInt32(); _lastPop = r.ReadInt32(); _lastFunds = r.ReadDouble(); _lastUn = r.ReadSingle();
        Editions.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var e = new Edition { No = r.ReadInt32(), Day = r.ReadInt32(), Headline = r.ReadString() };
            int k = r.ReadInt32();
            for (int j = 0; j < k; j++) e.Stories.Add(new Story { Section = r.ReadString(), Head = r.ReadString(), Body = r.ReadString() });
            Editions.Add(e);
        }
    }
}
