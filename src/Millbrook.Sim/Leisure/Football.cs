using Millbrook.Core;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Leisure;

public sealed class Team
{
    public string Name;
    public float Strength;
    public bool Us;
    public int P, W, D, L, GF, GA;
    public int Pts => W * 3 + D;
    public int GD => GF - GA;
    public void Reset() { P = W = D = L = GF = GA = 0; }
}

public sealed class Fixture
{
    public int Round, Day;
    public float Hour;
    public int Home, Away;              // team indexes
    public int HG = -1, AG = -1;
    public int Attendance;
    public string Scorers = "";
    public bool Played => HG >= 0;
}

/// <summary>
/// Millbrook Town FC. Once the town has a football ground the club enters the bottom division of a
/// 24-team league and plays a full season of 46 games: Saturdays at 3pm with some Tuesday nights.
/// Home games are real events: fans travel to the ground through the town, away fans arrive by coach,
/// pubs nearby fill up, and the result changes the mood of the town. Results come from squad strength,
/// which grows with crowds, sponsorship from local firms and promotion. The ground must be big enough
/// for the division: add stands (council money) to grow it.
/// </summary>
public sealed class Football
{
    readonly City _c;
    public readonly Rng Rng;
    public const int TeamCount = 24;
    public const string ClubName = "Millbrook Town FC";

    public static readonly string[] Divisions =
    {
        "Pennine County League", "North West Alliance", "Northern Premier Division", "National League North",
        "National Conference", "Football League Division Three", "Football League Division Two", "Football League Division One", "Premier Division",
    };
    /// <summary>Ground size each division asks for before a club may be promoted into it.</summary>
    public static readonly int[] GroundNeeded = { 0, 1500, 2500, 4000, 5500, 8000, 12000, 20000, 30000 };
    public static readonly int[] StandCapacity = { 2500, 6000, 12000, 22000, 34000 };
    public static readonly double[] StandCost = { 0, 5_500_000, 12_000_000, 24_000_000, 45_000_000 };
    public static readonly string[] StandNames = { "Main stand", "Mill Lane end", "Canal stand", "Pennine end", "Upper tiers" };

    public int Stadium = -1;            // building
    public int Division;
    public int SeasonNo;                // seasons played
    public int StandLevel;              // stands added (0..4)
    public bool InSeason;
    public int NextSeasonDay = -1;
    public readonly List<Team> Table = new();
    public readonly List<Fixture> Fixtures = new();
    public int NextRound;
    public float Squad = 44;            // our strength
    public double ClubCash = 150_000;
    public double Ticket = 12;
    public double GateMonth, SponsorMonth;
    public float Mood;                  // -8..10, felt across the town
    public string Form = "";            // last five results, newest last: W D L
    public readonly List<string> Honours = new();
    public readonly List<(int season, int division, int position)> History = new();
    public string LastReport = "";
    public int LastReportDay = -1;
    public int HighestCrowd;

    public Football(City c) { _c = c; Rng = new Rng(c.Settings.Seed ^ 0xF00Bu); }

    public bool Active => Stadium >= 0;
    public int Us => Table.FindIndex(t => t.Us);
    public Building Ground => Stadium >= 0 && _c.Zones.Buildings[Stadium].Alive ? _c.Zones.Buildings[Stadium] : null;
    public int Capacity => StandCapacity[Math.Clamp(StandLevel, 0, StandCapacity.Length - 1)];
    public string DivisionName => Divisions[Math.Clamp(Division, 0, Divisions.Length - 1)];

    public IEnumerable<Team> Standings => Table.OrderByDescending(t => t.Pts).ThenByDescending(t => t.GD).ThenByDescending(t => t.GF).ThenBy(t => t.Name);
    public int Position => Standings.ToList().FindIndex(t => t.Us) + 1;

    public Fixture NextOurs => Fixtures.Where(f => !f.Played && (f.Home == Us || f.Away == Us)).OrderBy(f => f.Day).FirstOrDefault();
    public Fixture LastOurs => Fixtures.Where(f => f.Played && (f.Home == Us || f.Away == Us)).OrderBy(f => f.Day).LastOrDefault();

    // ---------------------------------------------------------------- the ground

    /// <summary>The town has built its ground: the club signs up for the next season.</summary>
    public void OnStadiumBuilt(Building b)
    {
        if (Stadium >= 0 && _c.Zones.Buildings[Stadium].Alive) return;
        Stadium = b.Id;
        if (Table.Count == 0)
        {
            NextSeasonDay = NextAugust(_c.Clock.Day);
            _c.News($"{ClubName} will play at {_c.Describe(b)}: they start in the {DivisionName} on {GameClock.Epoch.AddDays(NextSeasonDay):d MMMM yyyy}");
        }
    }

    public string UpgradeStand()
    {
        if (Ground == null) return "Build the football ground first";
        if (StandLevel >= StandCost.Length - 1) return "The ground is as big as it gets";
        double cost = StandCost[StandLevel + 1];
        if (!_c.Settings.FreeBuilding && !_c.Council.CanAfford(cost)) return $"Not enough money (£{cost:N0})";
        if (!_c.Settings.FreeBuilding) _c.Council.SpendOnService(cost);
        StandLevel++;
        _c.Zones.Version++;
        _c.News($"New {StandNames[StandLevel].ToLower()} opens at {_c.Describe(Ground)}: room for {Capacity:N0} fans");
        return null;
    }

    static int NextAugust(int day)
    {
        var d = GameClock.Epoch.AddDays(day + 21);
        if (d.Month is 8 or 9) return day + 21 + (6 - (int)d.DayOfWeek + 7) % 7; // a late finish: a short break, then go again
        var aug = new DateTime(d.Month <= 8 && !(d.Month == 8 && d.Day > 10) ? d.Year : d.Year + 1, 8, 8);
        while (aug.DayOfWeek != DayOfWeek.Saturday) aug = aug.AddDays(1);
        return (int)(aug - GameClock.Epoch).TotalDays;
    }

    // ---------------------------------------------------------------- the season

    static readonly string[] Pre = { "Ash", "Thorn", "Holl", "Brad", "Kel", "Stan", "Whit", "Marl", "Bram", "Clay", "Dun", "Fern", "Gris", "Hal", "Ing", "Lang", "Mel", "Ned", "Ord", "Pen", "Ribb", "Sal", "Tod", "Wex", "Cal", "Hebb", "Oak", "Ross", "Sker", "Yar" };
    static readonly string[] Mid = { "by", "ley", "field", "worth", "ton", "ham", "bridge", "stead", "wick", "dale", "cliffe", "thwaite" };
    static readonly string[] Suf = { " Town", " United", " Athletic", " Rovers", " Borough", " City", " Wanderers", " Albion", " Victoria", "" };

    string NewName(HashSet<string> used)
    {
        for (int i = 0; i < 50; i++)
        {
            var n = Pre[Rng.Next(Pre.Length)] + Mid[Rng.Next(Mid.Length)] + Suf[Rng.Next(Suf.Length)];
            if (used.Add(n)) return n;
        }
        return $"Team {used.Count}";
    }

    static float DivisionStrength(int div) => 42 + div * 6.5f;

    /// <summary>Starts a season on (or just after) 'firstDay': a 24-team league, home and away.</summary>
    public void StartSeason(int firstDay)
    {
        var used = new HashSet<string>(Table.Select(t => t.Name)) { "Millbrook Town" };
        if (Table.Count == 0)
        {
            Table.Add(new Team { Name = "Millbrook Town", Us = true, Strength = Squad });
            while (Table.Count < TeamCount) Table.Add(new Team { Name = NewName(used), Strength = DivisionStrength(Division) + Rng.Gaussian(0, 5) });
        }
        foreach (var t in Table) t.Reset();
        Table[Us].Strength = Squad;
        Fixtures.Clear();
        NextRound = 0;
        // circle method: 23 rounds, then the same again with home and away swapped
        int n = TeamCount;
        var idx = Enumerable.Range(0, n).OrderBy(_ => Rng.Next(10000)).ToArray();
        var rounds = new List<List<(int, int)>>();
        for (int r = 0; r < n - 1; r++)
        {
            var games = new List<(int, int)>();
            for (int i = 0; i < n / 2; i++)
            {
                int a = idx[i], b = idx[n - 1 - i];
                games.Add(r % 2 == 0 ? (a, b) : (b, a));
            }
            rounds.Add(games);
            var last = idx[n - 1];
            Array.Copy(idx, 1, idx, 2, n - 2);
            idx[1] = last;
        }
        foreach (var r in rounds.ToList()) rounds.Add(r.Select(g => (g.Item2, g.Item1)).ToList());
        // dates: Saturdays, with Tuesday nights added when the season would otherwise run past mid-May
        var d = GameClock.Epoch.AddDays(firstDay);
        while (d.DayOfWeek != DayOfWeek.Saturday) d = d.AddDays(1);
        var end = new DateTime(d.Month >= 7 ? d.Year + 1 : d.Year, 5, 16);
        int saturdays = Math.Max(1, (int)((end - d).TotalDays / 7) + 1);
        int tuesdays = Math.Max(0, rounds.Count - saturdays);
        int every = tuesdays > 0 ? Math.Max(1, saturdays / tuesdays) : int.MaxValue;
        int round = 0, week = 0;
        while (round < rounds.Count)
        {
            AddRound(rounds[round], round, (int)(d - GameClock.Epoch).TotalDays, 15f); round++;
            if (tuesdays > 0 && week % every == every - 1 && round < rounds.Count && week > 0)
            {
                AddRound(rounds[round], round, (int)(d.AddDays(3) - GameClock.Epoch).TotalDays, 19.75f); round++; tuesdays--;
            }
            d = d.AddDays(7); week++;
        }
        InSeason = true;
        NextSeasonDay = -1;
        SeasonNo++;
        var first = Fixtures.First(f => f.Home == Us || f.Away == Us);
        _c.News($"{ClubName} start season {SeasonNo} in the {DivisionName}: first game {Describe(first)} on {GameClock.Epoch.AddDays(first.Day):ddd d MMM}");
    }

    void AddRound(List<(int h, int a)> games, int round, int day, float hour)
    {
        foreach (var (h, a) in games) Fixtures.Add(new Fixture { Round = round, Day = day, Hour = hour, Home = h, Away = a });
    }

    public string Describe(Fixture f) => f.Home == Us ? $"at home to {Table[f.Away].Name}" : $"away at {Table[f.Home].Name}";

    // ---------------------------------------------------------------- match days

    /// <summary>Morning: a season starts, or the town gets ready for a home game.</summary>
    public void Daily(int day)
    {
        if (Stadium >= 0 && !_c.Zones.Buildings[Stadium].Alive) { Stadium = -1; InSeason = false; }
        if (Ground != null && Ground.State != BuildState.Built) return;
        if (!InSeason && NextSeasonDay >= 0 && day >= NextSeasonDay && Ground != null) StartSeason(day);
        if (!InSeason) return;
        var ours = Fixtures.FirstOrDefault(f => f.Day == day && f.Home == Us && !f.Played);
        if (ours != null && Ground != null) PrepareHomeGame(ours);
    }

    /// <summary>Home fans plan their trip to the ground; away fans book coaches.</summary>
    void PrepareHomeGame(Fixture f)
    {
        var g = Ground;
        int crowd = ExpectedCrowd(f);
        f.Attendance = crowd;
        int away = (int)Math.Min(crowd * 0.3, 60 * Math.Pow(Division + 1, 1.6));
        int home = crowd - away;
        double ko = GameClock.At(f.Day, f.Hour);
        // real fans walk, drive or ride to the ground; a big crowd is mostly counted rather than driven
        int drive = _c.Settings.FastForward ? 0 : Math.Min(home, 2200);
        int sent = 0;
        var pop = _c.Pop;
        var start = Rng.Next(Math.Max(1, pop.Persons.Count));
        for (int k = 0; k < pop.Persons.Count && sent < drive; k++)
        {
            var p = pop.Persons[(start + k) % pop.Persons.Count];
            if (!p.Alive || !p.Available || !p.Fan || p.Age < 9 || p.Age > 85) continue;
            var hh = pop.Households[p.Household];
            if (hh.Home < 0) continue;
            if (p.Job >= 0 && WorksAt(p, ko)) continue;
            pop.GoTo(p.Id, g.Id, Purpose.Leisure, ko - Rng.Range(20f, 75f) * 60);
            double after = ko + (f.Hour > 18 ? 110 : 115) * 60 + Rng.Range(0f, 25f) * 60;
            var pub = p.Age >= 18 && Rng.Chance(0.25) ? _c.Market.PickShop(g.Centre, true) : null;
            if (pub != null) { pop.GoTo(p.Id, pub.Id, Purpose.Leisure, after); pop.GoTo(p.Id, hh.Home, Purpose.Home, after + Rng.Range(3600f, 7200f)); }
            else pop.GoTo(p.Id, hh.Home, Purpose.Home, after);
            p.LastOuting = f.Day;
            sent++;
        }
        int coaches = Math.Min(6, away / 50);
        for (int i = 0; i < coaches; i++) _c.Visitors.Book(g.Id, ko - Rng.Range(40f, 70f) * 60, ko + 120 * 60, VehicleKind.Coach, $"{Table[f.Away].Name} supporters' coach");
        for (int i = 0; i < Math.Min(10, away / 40); i++) _c.Visitors.Book(g.Id, ko - Rng.Range(30f, 80f) * 60, ko + 125 * 60, VehicleKind.Car, $"{Table[f.Away].Name} fans");
        _c.Rail.BookVisitors(ko - 50 * 60, away / 4, 3.3f);   // some away fans come by train
        // pubs and takeaways near the ground do well before and after
        _c.Market.VisitorSpend(g.Centre, crowd * 6f, 900, evening: true);
        HighestCrowd = Math.Max(HighestCrowd, crowd);
    }

    bool WorksAt(Person p, double ko)
    {
        var dow = GameClock.Epoch.AddSeconds(ko).DayOfWeek;
        if ((p.DaysOff & (1 << (int)dow)) != 0) return false;
        double start = Math.Floor(ko / 86400) * 86400 + p.ShiftStart * 60.0, end = start + p.ShiftLen * 60.0;
        return ko + 7200 > start && ko - 3600 < end;
    }

    public int ExpectedCrowd(Fixture f)
    {
        float form = 0.85f + 0.08f * Form.Count(ch => ch == 'W') - 0.03f * Form.Count(ch => ch == 'L');
        double fans = _c.Pop.Count * 0.045 * (1 + 0.4 * Division) * form;
        fans *= 1 + Math.Max(0, Mood) * 0.03;
        fans *= Math.Clamp(1.4 - Ticket / (20 + Division * 4), 0.4, 1.25);
        int pos = Standings.ToList().FindIndex(t => t == Table[f.Away]);
        if (pos >= 0 && pos < 4) fans *= 1.15;                   // a top side draws a crowd
        if (f.Hour > 18) fans *= 0.85;                            // Tuesday nights
        fans *= Math.Sqrt(_c.Weather.OutdoorTurnout);
        double away = 60 * Math.Pow(Division + 1, 1.6) * (0.8 + Rng.NextDouble() * 0.4);
        return (int)Math.Min(Capacity, fans + away);
    }

    /// <summary>Hourly: a round of games finishes at about 4:50pm (Saturdays) or 9:35pm (Tuesdays).</summary>
    public void Hourly(int hour)
    {
        if (!InSeason) return;
        int day = _c.Clock.Day;
        var round = Fixtures.Where(f => f.Day == day && !f.Played && hour >= (int)f.Hour + 2).ToList();
        if (round.Count == 0) return;
        foreach (var f in round) Play(f);
        NextRound = round[0].Round + 1;
        if (Fixtures.All(f => f.Played)) EndSeason();
    }

    void Play(Fixture f)
    {
        var h = Table[f.Home]; var a = Table[f.Away];
        double diff = (h.Strength - a.Strength) / 18.0;
        double lh = Math.Clamp(1.45 * Math.Exp(diff) + 0.25, 0.25, 4.5), la = Math.Clamp(1.2 * Math.Exp(-diff), 0.2, 4.0);
        f.HG = Poisson(lh); f.AG = Poisson(la);
        h.P++; a.P++; h.GF += f.HG; h.GA += f.AG; a.GF += f.AG; a.GA += f.HG;
        if (f.HG > f.AG) { h.W++; a.L++; } else if (f.HG < f.AG) { a.W++; h.L++; } else { h.D++; a.D++; }
        if (f.Home != Us && f.Away != Us) return;
        bool home = f.Home == Us;
        int ours = home ? f.HG : f.AG, theirs = home ? f.AG : f.HG;
        char res = ours > theirs ? 'W' : ours < theirs ? 'L' : 'D';
        Form = (Form + res).Length > 5 ? (Form + res)[^5..] : Form + res;
        Mood = Math.Clamp(Mood + (res == 'W' ? 1.2f : res == 'D' ? 0.2f : -0.8f), -8, 10);
        if (ours > 0) f.Scorers = string.Join(", ", Enumerable.Range(0, ours).Select(_ => Player()).GroupBy(n => n).Select(g => g.Count() > 1 ? $"{g.Key} ({g.Count()})" : g.Key));
        if (home)
        {
            double gate = f.Attendance * Ticket;
            ClubCash += gate; GateMonth += gate;
            _c.Council.TakeLeisure(gate * 0.08);          // the ground's rent to the council
            if (Ground != null) _c.Services.State(Ground).Served += f.Attendance;
        }
        var them = home ? a.Name : h.Name;
        string verb = res == 'W' ? (ours - theirs >= 3 ? "thrash" : "beat") : res == 'L' ? (theirs - ours >= 3 ? "are hammered by" : "lose to") : "draw with";
        string score = res == 'L' ? $"{theirs}–{ours}" : $"{ours}–{theirs}";
        LastReport = $"Millbrook Town {verb} {them} {score}{(home ? $" in front of {f.Attendance:N0}" : " away")}" + (f.Scorers.Length > 0 ? $" ({f.Scorers})" : "") + $". {Ordinal(Position)} in the {DivisionName}.";
        LastReportDay = f.Day;
        _c.News(LastReport);
    }

    string Player()
    {
        int k = Rng.Next(14);
        return Names.First((int)(Rng.HashOf(SeasonNo * 31 + k + 7) % 60), false).Substring(0, 1) + ". " + Names.Last((int)(Rng.HashOf(SeasonNo * 17 + k) % 80));
    }

    static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    int Poisson(double lambda)
    {
        double l = Math.Exp(-lambda), p = 1; int k = 0;
        do { k++; p *= Rng.NextDouble(); } while (p > l && k < 12);
        return k - 1;
    }

    /// <summary>The final whistle of the season: promotion, relegation, a new league.</summary>
    void EndSeason()
    {
        InSeason = false;
        var order = Standings.ToList();
        int pos = order.FindIndex(t => t.Us) + 1;
        History.Add((SeasonNo, Division, pos));
        string season = $"{GameClock.Epoch.AddDays(Fixtures[0].Day).Year}–{GameClock.Epoch.AddDays(Fixtures[^1].Day):yy}";
        string msg;
        bool up = pos <= 2 && Division < Divisions.Length - 1, down = pos > TeamCount - 3 && Division > 0;
        if (up && Capacity < GroundNeeded[Division + 1])
        {
            msg = $"{ClubName} finish {Ordinal(pos)} but are refused promotion: the {Divisions[Division + 1]} needs a ground for {GroundNeeded[Division + 1]:N0}. Add a stand!";
            up = false;
            Mood = Math.Clamp(Mood - 3, -8, 10);
        }
        else if (up)
        {
            if (pos == 1) Honours.Add($"{DivisionName} champions {season}");
            msg = pos == 1 ? $"CHAMPIONS! {ClubName} win the {DivisionName} and go up to the {Divisions[Division + 1]}" : $"PROMOTED! {ClubName} finish second and go up to the {Divisions[Division + 1]}";
            Mood = Math.Clamp(Mood + 6, -8, 10);
        }
        else if (down)
        {
            msg = $"Relegated: {ClubName} finish {Ordinal(pos)} and drop to the {Divisions[Division - 1]}";
            Mood = Math.Clamp(Mood - 5, -8, 10);
        }
        else msg = $"{ClubName} finish the season {Ordinal(pos)} in the {DivisionName}";
        _c.News(msg);
        LastReport = msg; LastReportDay = _c.Clock.Day;

        // a new league: who stays depends on whether we moved up, down or stayed put
        int newDiv = Division + (up ? 1 : down ? -1 : 0);
        var used = new HashSet<string>(Table.Select(t => t.Name));
        var keep = new List<Team>();
        for (int i = 0; i < order.Count; i++)
        {
            var t = order[i];
            if (t.Us) { keep.Add(t); continue; }
            bool wentUp = i < 2 && Division < Divisions.Length - 1, wentDown = i >= TeamCount - 3 && Division > 0;
            bool stays = up ? wentUp : down ? wentDown : !wentUp && !wentDown;
            if (stays) { t.Strength += (DivisionStrength(newDiv) - t.Strength) * 0.3f + Rng.Gaussian(0, 2); keep.Add(t); }
        }
        while (keep.Count < TeamCount) keep.Add(new Team { Name = NewName(used), Strength = DivisionStrength(newDiv) + Rng.Gaussian(0, 5) });
        Table.Clear(); Table.AddRange(keep.Take(TeamCount));
        Division = newDiv;
        NextSeasonDay = NextAugust(_c.Clock.Day);
    }

    /// <summary>Month end: the club's books. Money buys a better squad (slowly).</summary>
    public void Monthly()
    {
        if (!Active || Table.Count == 0) { GateMonth = SponsorMonth = 0; return; }
        int firms = _c.Market.All.Count(x => x.Open);
        SponsorMonth = firms * 30 * (1 + Division * 0.5) * (InSeason ? 1 : 0.6);
        double prize = 6_000 * Math.Pow(2, Division);
        ClubCash += SponsorMonth + prize;
        double wages = 9_000 * Math.Pow(1.7, (Squad - 40) / 6.5);
        ClubCash -= wages;
        // a club that makes money strengthens its squad; one that loses money sells players
        float target = 40 + 6.5f * (float)Math.Log(Math.Max(1, (GateMonth + SponsorMonth + prize) / 9_000.0), 1.7);
        Squad += Math.Clamp((target - Squad) * 0.15f, -1.5f, 1.5f) + (ClubCash > 400_000 ? 0.4f : ClubCash < -150_000 ? -0.6f : 0);
        Squad = Math.Clamp(Squad, 34, 100);
        if (Us >= 0) Table[Us].Strength = Squad;
        Mood *= 0.85f;
        GateMonth = 0;
    }

    /// <summary>How much the club's fortunes lift (or sink) someone's mood.</summary>
    public float MoodFor(Person p) => !Active ? 0 : p.Fan ? Mood : Mood * 0.3f;

    // ---------------------------------------------------------------- save

    internal void Write(BinaryWriter w)
    {
        w.Write(Rng.State); w.Write(Stadium); w.Write(Division); w.Write(SeasonNo); w.Write(StandLevel); w.Write(InSeason); w.Write(NextSeasonDay);
        w.Write(NextRound); w.Write(Squad); w.Write(ClubCash); w.Write(Ticket); w.Write(Mood); w.Write(Form); w.Write(LastReport); w.Write(LastReportDay); w.Write(HighestCrowd);
        w.Write(Table.Count);
        foreach (var t in Table) { w.Write(t.Name); w.Write(t.Strength); w.Write(t.Us); w.Write(t.P); w.Write(t.W); w.Write(t.D); w.Write(t.L); w.Write(t.GF); w.Write(t.GA); }
        w.Write(Fixtures.Count);
        foreach (var f in Fixtures) { w.Write(f.Round); w.Write(f.Day); w.Write(f.Hour); w.Write(f.Home); w.Write(f.Away); w.Write(f.HG); w.Write(f.AG); w.Write(f.Attendance); w.Write(f.Scorers); }
        w.Write(Honours.Count); foreach (var h in Honours) w.Write(h);
        w.Write(History.Count); foreach (var (s, d, p) in History) { w.Write(s); w.Write(d); w.Write(p); }
    }

    internal void Read(BinaryReader r)
    {
        Rng.State = r.ReadUInt64(); Stadium = r.ReadInt32(); Division = r.ReadInt32(); SeasonNo = r.ReadInt32(); StandLevel = r.ReadInt32(); InSeason = r.ReadBoolean(); NextSeasonDay = r.ReadInt32();
        NextRound = r.ReadInt32(); Squad = r.ReadSingle(); ClubCash = r.ReadDouble(); Ticket = r.ReadDouble(); Mood = r.ReadSingle(); Form = r.ReadString(); LastReport = r.ReadString(); LastReportDay = r.ReadInt32(); HighestCrowd = r.ReadInt32();
        Table.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) Table.Add(new Team { Name = r.ReadString(), Strength = r.ReadSingle(), Us = r.ReadBoolean(), P = r.ReadInt32(), W = r.ReadInt32(), D = r.ReadInt32(), L = r.ReadInt32(), GF = r.ReadInt32(), GA = r.ReadInt32() });
        Fixtures.Clear();
        n = r.ReadInt32();
        for (int i = 0; i < n; i++) Fixtures.Add(new Fixture { Round = r.ReadInt32(), Day = r.ReadInt32(), Hour = r.ReadSingle(), Home = r.ReadInt32(), Away = r.ReadInt32(), HG = r.ReadInt32(), AG = r.ReadInt32(), Attendance = r.ReadInt32(), Scorers = r.ReadString() });
        Honours.Clear(); n = r.ReadInt32(); for (int i = 0; i < n; i++) Honours.Add(r.ReadString());
        History.Clear(); n = r.ReadInt32(); for (int i = 0; i < n; i++) History.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
    }
}
