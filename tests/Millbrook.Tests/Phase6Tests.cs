using System.Numerics;
using Millbrook.Core;
using Millbrook.Leisure;
using Millbrook.People;
using Millbrook.Save;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Tests;

public static class Phase6Tests
{
    /// <summary>The demo town with its leisure quarter (fast-forward unless 'real').</summary>
    public static City Town(bool real = false, bool leisure = true, bool city = false)
    {
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c, new DemoTown.Options { Leisure = leisure, City = city });
        c.Settings.FastGrowth = false;
        c.Settings.FastForward = !real;
        c.StartDay();
        return c;
    }

    static Building Place(City c, ServiceType t, Vector2 near)
    {
        bool fg = c.Settings.FastGrowth, fb = c.Settings.FreeBuilding;
        c.Settings.FastGrowth = true; c.Settings.FreeBuilding = true;
        Building b = null;
        for (int r = 0; r < 14 && b == null; r++)
            for (int a = 0; a < 12 && b == null; a++)
                b = c.PlaceService(t, near + r * 40 * new Vector2(MathF.Cos(a * MathF.PI / 6), MathF.Sin(a * MathF.PI / 6)));
        c.Settings.FastGrowth = fg; c.Settings.FreeBuilding = fb;
        return b;
    }

    static void ToDay(City c, int day, double hour = 0.05) => c.RunFor(GameClock.At(day, hour) - c.Clock.Seconds);

    [Test]
    public static void WeatherFollowsTheSeasons()
    {
        var c = new City(new CitySettings(), generateTerrain: false);
        c.Init(new World.Terrain(64, 4));
        var w = c.Weather;
        var bySeason = new int[4, 7];
        float maxSnow = 0; bool melted = false;
        for (int d = 0; d < 365 * 3; d++)
        {
            w.Daily(d);
            var s = Weather.SeasonOf(GameClock.Epoch.AddDays(d));
            bySeason[(int)s, (int)w.Today]++;
            if (w.Today == Sky.Snow) Assert.True(s == Season.Winter, $"snow only in winter (day {d}, {s})");
            if (w.Today == Sky.Heatwave) Assert.True(s == Season.Summer, $"heatwaves only in summer (day {d}, {s})");
            if (w.Today == Sky.Snow) Assert.True(w.TempC < 2, "it's cold when it snows");
            maxSnow = Math.Max(maxSnow, w.SnowCover);
            if (maxSnow > 0.5f && w.SnowCover == 0) melted = true;
        }
        string Row(Season s) => string.Join(" ", Enumerable.Range(0, 7).Select(i => $"{Weather.Name((Sky)i)} {bySeason[(int)s, i]}"));
        foreach (Season s in Enum.GetValues<Season>()) Console.WriteLine($"      {s,-7} {Row(s)}");
        int Wet(Season s) => bySeason[(int)s, (int)Sky.Rain] + bySeason[(int)s, (int)Sky.Showers];
        Assert.True(bySeason[(int)Season.Winter, (int)Sky.Snow] > 5, "it snows some winters");
        Assert.True(bySeason[(int)Season.Summer, (int)Sky.Heatwave] > 5, "there are summer heatwaves");
        Assert.True(Wet(Season.Autumn) > Wet(Season.Summer), "autumn is wetter than summer");
        Assert.True(melted, "lying snow melts in the thaw");
        Assert.True(w.WalkFactor >= 1 && new[] { Sky.Rain, Sky.Snow }.All(k => { w.Force = k; w.Daily(2000); return w.WalkFactor > 1.5 && w.TrafficFactor < 1; }), "rain and snow put people off walking and slow traffic");
    }

    [Test]
    public static void RainKeepsPeopleOffThePavements()
    {
        double Share(Sky sky)
        {
            var c = Town(real: true, leisure: false);
            c.Weather.Force = sky; c.Weather.Daily(c.Clock.Day);
            c.Traffic.WeatherFactor = c.Weather.TrafficFactor;
            c.RunFor(GameClock.At(c.Clock.Day, 10) - c.Clock.Seconds);
            var t = c.Pop.Today;
            int trips = t.WalkTrips + t.CarTrips + t.BusTrips + t.TramTrips + t.CycleTrips + t.TaxiTrips + t.LiftTrips;
            Console.WriteLine($"      {sky}: {trips} trips, walk {t.WalkTrips}, cycle {t.CycleTrips}, car {t.CarTrips}, bus {t.BusTrips}, tram {t.TramTrips}, taxi {t.TaxiTrips}");
            return (t.WalkTrips + t.CycleTrips) / (double)Math.Max(1, trips);
        }
        double sun = Share(Sky.Sunny), rain = Share(Sky.Rain);
        Console.WriteLine($"      walking and cycling: {sun * 100:F0}% in the sun, {rain * 100:F0}% in the rain");
        Assert.True(rain < sun - 0.03, "fewer people walk or cycle in the rain");
    }

    [Test]
    public static void SportFacilitiesGetUsedAndClubsForm()
    {
        var c = Town();
        c.RunFor(28 * 86400);
        var sport = c.Sport;
        int fit = 0, unfit = 0; double hFit = 0, hUnfit = 0;
        foreach (var p in c.Pop.Persons)
        {
            if (!p.Alive || p.Age < 20 || p.Age > 60) continue;
            if (c.Clock.Day - p.LastSport <= 14) { fit++; hFit += p.Health; } else { unfit++; hUnfit += p.Health; }
        }
        Console.WriteLine($"      {sport.VisitsTotal:N0} sessions in 4 weeks; {sport.Clubs.Count} clubs: {string.Join(", ", sport.Clubs.Select(k => $"{k.Name} ({k.Members.Count})"))}");
        Console.WriteLine($"      health of 20–60s who exercise {hFit / Math.Max(1, fit):F1} ({fit}), who don't {hUnfit / Math.Max(1, unfit):F1} ({unfit}); council fees £{c.Council.History.Sum(m => m.LeisureIncome) + c.Council.Current.LeisureIncome:N0}");
        Assert.True(sport.VisitsTotal > 3000, "people use the park, pitches and pool");
        Assert.True(sport.Clubs.Count >= 2, "regulars form clubs");
        Assert.True(sport.Clubs.Any(k => k.Kind == ClubKind.Football), "a Sunday league side forms");
        Assert.True(hFit / Math.Max(1, fit) > hUnfit / Math.Max(1, unfit), "people who exercise are healthier");
        Assert.True(c.Council.History.Sum(m => m.LeisureIncome) + c.Council.Current.LeisureIncome > 1000, "the leisure centre takes fees");
    }

    [Test]
    public static void FootballSeasonPlaysOut()
    {
        var c = Town();
        var f = c.Football;
        Assert.True(f.Active && f.InSeason, "the demo town's club starts a season");
        Assert.Equal(46 * 12, f.Fixtures.Count, "24 teams play each other home and away");
        int guard = 0;
        while (f.InSeason && guard++ < 400) c.RunFor(86400);
        Assert.False(f.InSeason, "the season finishes");
        Assert.Equal(1, f.History.Count, "the season is recorded");
        var (_, div, pos) = f.History[0];
        Console.WriteLine($"      season 1: {Football.Divisions[div]}, finished {pos}; now {f.DivisionName}; squad {f.Squad:F0}; mood {f.Mood:F1}; biggest crowd {f.HighestCrowd:N0}; club cash £{f.ClubCash:N0}");
        Console.WriteLine($"      {f.LastReport}");
        var home = new List<Fixture>();
        // the finished league (before the new season's table replaced it) is in the fixtures
        Assert.True(f.Fixtures.All(x => x.Played), "every game was played");
        int goalsFor = f.Fixtures.Sum(x => x.HG + x.AG);
        Assert.True(goalsFor > 46 * 12 * 1.5 && goalsFor < 46 * 12 * 4.5, $"a sensible number of goals ({goalsFor})");
        foreach (var x in f.Fixtures) if (x.Home == 0 || x.Away == 0) { }
        var ours = f.Fixtures.Where(x => x.Attendance > 0).ToList();
        Assert.True(ours.Count >= 20, $"home games drew crowds ({ours.Count})");
        Assert.True(ours.All(x => x.Attendance <= Football.StandCapacity[0]), "crowds fit in the ground");
        Assert.True(f.NextSeasonDay > c.Clock.Day, "the next season is booked");
        if (pos <= 2) Assert.True(f.Division == 1 || f.LastReport.Contains("refused"), "promotion follows a top-two finish");
        if (pos > 21) Assert.Equal(0, f.Division, "can't drop below the bottom division");
        // the next season starts with a new table
        guard = 0;
        while (!f.InSeason && guard++ < 200) c.RunFor(86400);
        Assert.True(f.InSeason && f.Table.All(t => t.P <= 2), "a new season begins");
        Assert.Equal(24, f.Table.Count, "still 24 teams");
    }

    [Test]
    public static void MatchDayBringsFansThroughTheTown()
    {
        var c = Town();
        var f = c.Football;
        var home = f.Fixtures.Where(x => x.Home == f.Us && x.Hour < 18).OrderBy(x => x.Day).First();
        ToDay(c, home.Day - 1, 23);
        c.Settings.FastForward = false;
        c.RunFor(GameClock.At(home.Day, 14.9) - c.Clock.Seconds);
        var g = f.Ground;
        int inGround = c.Pop.Persons.Count(p => p.Alive && p.Location == g.Id);
        int coaches = c.Visitors.CoachesToday, visitorsIn = c.Visitors.InToday;
        Console.WriteLine($"      {home.Attendance:N0} expected; {inGround:N0} residents in the ground at 2:54pm; {visitorsIn} visitor vehicles in ({coaches} coaches); pubs and takeaways near the ground took £{c.Market.VisitorMonth:N0} from visitors this month");
        Assert.True(home.Attendance > 300, "a crowd is expected");
        Assert.True(inGround > 150, "fans travelled to the ground");
        Assert.True(visitorsIn > 0, "away fans drove in");
        c.RunFor(GameClock.At(home.Day, 17.5) - c.Clock.Seconds);
        Assert.True(home.Played, "the match was played");
        Console.WriteLine($"      {f.LastReport}");
        c.RunFor(GameClock.At(home.Day, 20) - c.Clock.Seconds);
        int still = c.Pop.Persons.Count(p => p.Alive && p.Location == g.Id);
        Assert.True(still < inGround / 4, $"fans went home afterwards ({still} still there)");
    }

    [Test]
    public static void EventsDrawCrowdsAndTheWeatherMatters()
    {
        var c = Town();
        var park = c.Services.Built(ServiceType.Park).First();
        int d1 = c.Clock.Day + 3, d2 = c.Clock.Day + 6;
        var a = c.Events.Schedule(EventType.SummerFair, park.Id, d1, 1);
        Assert.NotNull(a, c.Events.LastError);
        ToDay(c, d1 - 1, 20); c.Weather.Force = Sky.Sunny;
        ToDay(c, d1 + 1);
        c.Weather.Force = Sky.Rain;
        var b = c.Events.Schedule(EventType.SummerFair, park.Id, d2, 1);
        ToDay(c, d2 + 1);
        Console.WriteLine($"      sunny fair: {a.Attended:N0} came ({a.Visitors} visitors), rated {a.Rating:F0} ({a.Note}), cost £{a.Cost:N0}, took £{a.Income:N0}");
        Console.WriteLine($"      wet fair:   {b.Attended:N0} came, rated {b.Rating:F0} ({b.Note})");
        Assert.True(a.State == EventState.Done && a.Attended > 300, "a crowd came to the fair");
        Assert.True(b.Attended < a.Attended * 0.8, "rain keeps people away from outdoor events");
        Assert.True(a.Rating > b.Rating, "a sunny fair is rated higher");
        Assert.True(c.Council.History.Append(c.Council.Current).Sum(m => m.EventCosts) > 0, "events cost the council");
        // the town's regular events book themselves
        Assert.True(c.Events.Calendar.Any(e => e.Auto && e.Type == EventType.WeeklyMarket), "market day is on the calendar");
        Assert.True(c.Events.Calendar.Any(e => e.Auto && e.Type == EventType.ParkRun && e.State == EventState.Done), "the park run happened");
        // a big rowdy event with no police goes badly
        var stadium = c.Football.Ground;
        int d3 = Enumerable.Range(c.Clock.Day + 1, 20).First(d => !c.Football.Fixtures.Any(x => x.Day == d && x.Home == c.Football.Us));
        var gig = c.Events.Schedule(EventType.Concert, stadium.Id, d3, 2, stewards: false, police: false);
        Assert.NotNull(gig, c.Events.LastError);
        Assert.True(c.Advisers.Current.Count >= 0, "");
        c.RunFor(86400);
        Assert.True(c.Advisers.Current.Any(x => x.Key == $"ev{gig.Id}"), "the advisers warn about an unstaffed event");
        ToDay(c, d3 + 1);
        Console.WriteLine($"      concert with no stewards or police: {gig.Attended:N0} came, rated {gig.Rating:F0} ({gig.Note})");
        Assert.True(gig.Rating < a.Rating, "a badly run event is rated lower");
    }

    [Test]
    public static void TourismGrowsWithAttractions()
    {
        var c = Town(leisure: false);
        c.RunFor(14 * 86400);
        float before = c.Tourism.Score; int beforeDay = c.Tourism.ArrivalsToday;
        double perDayBefore = c.Tourism.VisitorsMonth / (double)Math.Max(1, c.Clock.Day % 30 + 1);
        var centre = new Vector2(1800, 760);
        c.BuildRoad(new Vector2(1640, 999), null, new Vector2(1642, 690), Roads.RoadType.Street);
        c.BuildRoad(new Vector2(1330, 742), new Vector2(1640, 738), new Vector2(1958, 735), Roads.RoadType.Street);
        Assert.NotNull(Place(c, ServiceType.Museum, new Vector2(1700, 700)), "museum built");
        Assert.NotNull(Place(c, ServiceType.VisitorCentre, new Vector2(1600, 700)), "visitor centre built");
        Assert.NotNull(Place(c, ServiceType.Hotel, new Vector2(1500, 700)), "hotel built");
        Assert.NotNull(Place(c, ServiceType.Hotel, new Vector2(1800, 690)), "second hotel built");
        c.Settings.FastGrowth = true; c.GrowNow(); c.Settings.FastGrowth = false;
        c.Policies.Active[(int)Economy.PolicyId.TouristTax] = true;
        int v0 = c.Tourism.VisitorsMonth + c.Tourism.VisitorsLastMonth;
        int days = 0, visitors = 0; float guests = 0;
        for (int i = 0; i < 21; i++) { c.RunFor(86400); days++; visitors += c.Tourism.ArrivalsToday; guests += c.Tourism.GuestsTonight; }
        Console.WriteLine($"      score {before:F0} → {c.Tourism.Score:F0} ({string.Join(", ", c.Tourism.Parts.Select(kv => $"{kv.Key} {kv.Value:F0}"))})");
        Console.WriteLine($"      visitors a day {perDayBefore:F0} → {visitors / (double)days:F0}; guests a night {guests / days:F0} in {c.Tourism.RoomsTotal} rooms; reviews {c.Tourism.Rating:F2}; council tourism income £{c.Council.History.Append(c.Council.Current).Sum(m => m.TourismIncome):N0}; visitor spending in shops £{c.Market.VisitorMonth + c.Market.VisitorLastMonth:N0}");
        Assert.True(c.Tourism.Score > before + 15, "a museum, visitor centre and hotels raise the town's appeal");
        Assert.True(visitors / (double)days > perDayBefore * 1.5, "more visitors come");
        Assert.True(guests / days > 20, "visitors stay the night in the hotels");
        Assert.True(c.Council.History.Append(c.Council.Current).Sum(m => m.TourismIncome) > 0, "hotel rates and the tourist tax bring money in");
        Assert.True(c.Market.VisitorMonth + c.Market.VisitorLastMonth > 0, "visitors spend in local businesses");
    }

    [Test]
    public static void AdvisersPointAtProblems()
    {
        var c = Town(leisure: false);
        c.RunFor(86400);
        int before = c.Advisers.Current.Count(a => a.Severity >= 2);
        foreach (var b in c.Services.Built(ServiceType.WaterPumping).ToList()) c.DemolishLot(b.Lot);
        foreach (var b in c.Services.Built(ServiceType.PrimarySchool).Take(2).ToList()) c.DemolishLot(b.Lot);
        c.RunFor(2 * 86400);
        foreach (var a in c.Advisers.Current) Console.WriteLine($"      [{Advisers.Name(a.Kind)} {a.Severity}] {a.Text} — {a.Fix}{(a.At.HasValue ? $" @ {a.At.Value.X:F0},{a.At.Value.Y:F0}" : "")}");
        var water = c.Advisers.Current.FirstOrDefault(a => a.Key == "water");
        var school = c.Advisers.Current.FirstOrDefault(a => a.Key.StartsWith("school"));
        Assert.NotNull(water, "the utilities adviser notices the taps are dry");
        Assert.True(water.Severity == 3 && water.At.HasValue, "it's urgent and points at the map");
        Assert.NotNull(school, "the education adviser notices children without a school place");
        Assert.True(school.Text.Contains("near"), "and says where");
        Assert.True(c.Advisers.Current.Any(a => a.Key == "leisure"), "and residents want somewhere to play");
    }

    [Test]
    public static void GazetteWritesTheWeek()
    {
        var c = Town();
        c.RunFor(15 * 86400);
        var ed = c.Gazette.Latest;
        Assert.NotNull(ed, "a Monday edition is printed");
        Assert.True(c.Gazette.Editions.Count >= 2, "every week");
        foreach (var s in ed.Stories) Console.WriteLine($"      [{s.Section}] {s.Head}: {s.Body}");
        Assert.True(ed.Headline.Length > 5, "it has a headline");
        Assert.True(ed.Stories.Any(s => s.Section == "Figures" && s.Body.Contains("Population")), "the week in numbers");
        Assert.True(ed.Stories.Any(s => s.Section == "Weather"), "the weather");
        Assert.True(c.Gazette.Editions.Any(e => e.Stories.Any(s => s.Section == "Sport" && s.Body.Contains("Millbrook Town"))), "the football");
        Assert.True(ed.Stories.Any(s => s.Section == "What's on"), "what's on");
    }

    [Test]
    public static void TutorialFromAnEmptyValley()
    {
        var c = StartingMap.Create(new CitySettings { FastForward = true });
        var t = c.Tutorial;
        double steps = new[] { ServiceType.WindTurbine, ServiceType.Substation, ServiceType.WaterPumping, ServiceType.WaterTower, ServiceType.PrimarySchool, ServiceType.Park }.Sum(x => ServiceInfo.Get(x).Cost);
        Assert.True(c.Council.Funds > steps + 2_000_000, $"a new town can afford the tutorial (£{c.Council.Funds:N0} for £{steps:N0} of buildings plus roads)");
        t.Start(c);
        Assert.Equal(0, t.Step, "starts at the welcome");
        t.Next();
        Assert.False(t.Check(c), "waits for a road");
        var end = StartingMap.ValleyEnd;
        Assert.True(c.BuildRoad(end, end + new Vector2(-120, -100), end + new Vector2(-260, -60), Roads.RoadType.Street), c.LastMessage);
        Assert.True(c.BuildRoad(end, end + new Vector2(60, -170), end + new Vector2(20, -320), Roads.RoadType.Street), c.LastMessage);
        Assert.True(t.Check(c), "a road completes step 2");
        var homes = new[] { end + new Vector2(-260, -160), end + new Vector2(-10, -160), end + new Vector2(-10, -20), end + new Vector2(-260, -20) };
        Assert.NotNull(c.CreateZone(homes, ZoneType.Residential, Style.Semi, Tenure.Private), c.LastMessage);
        Assert.True(t.Check(c), "homes complete step 3");
        var shops = new[] { end + new Vector2(30, -320), end + new Vector2(90, -320), end + new Vector2(90, -40), end + new Vector2(30, -40) };
        Assert.NotNull(c.CreateZone(shops, ZoneType.Commercial, Style.Shops, Tenure.Private), c.LastMessage);
        Assert.True(t.Check(c), "jobs complete step 4");
        Assert.NotNull(Place(c, ServiceType.WindTurbine, end + new Vector2(150, -200)), "wind turbine");
        Assert.NotNull(Place(c, ServiceType.Substation, end + new Vector2(-100, -40)), "substation");
        Assert.True(t.Check(c), "power completes step 5");
        var river = Enumerable.Range(0, 60 * 60).Select(i => end + new Vector2(i % 60 - 30, i / 60 - 30) * 25)
            .Where(p => c.Services.NearWater(p, 50) && !c.Terrain.IsWater(p)).OrderBy(p => Vector2.Distance(p, end)).First();
        var start = end + new Vector2(-260, -60);
        var toRiver = river + Vector2.Normalize(start - river) * 10;
        Assert.True(c.BuildRoad(start, (start + toRiver) / 2, toRiver, Roads.RoadType.Street), c.LastMessage);
        Assert.NotNull(Place(c, ServiceType.WaterPumping, toRiver), $"pumping station by the river at {river}");
        Assert.NotNull(Place(c, ServiceType.WaterTower, end + new Vector2(-150, -40)), "water tower");
        Assert.True(t.Check(c), "water completes step 6");
        int guard = 0;
        while (c.Pop.Count < 100 && guard++ < 60) c.RunFor(86400);
        Assert.True(t.Check(c), $"people move in ({c.Pop.Count})");
        Assert.NotNull(Place(c, ServiceType.PrimarySchool, end + new Vector2(-60, -20)), "school");
        Assert.True(t.Check(c), "the school completes step 8");
        t.CouncilOpened = true;
        Assert.True(t.Check(c), "opening the council completes step 9");
        Assert.NotNull(Place(c, ServiceType.Park, end + new Vector2(-300, -100)), "park");
        Assert.True(t.Check(c), "a park completes step 10");
        t.Next();
        Assert.False(t.Active, "the tutorial is finished");
        Console.WriteLine($"      tutorial done on {c.Clock.Format()} with {c.Pop.Count} people");
    }

    [Test]
    public static void SaveKeepsPhase6()
    {
        var c = Town();
        var park = c.Services.Built(ServiceType.Park).First();
        c.Events.Schedule(EventType.MusicFestival, park.Id, c.Clock.Day + 20, 2, true, true);
        c.RunFor(12 * 86400);
        c.Tutorial.Start(c); c.Tutorial.Next();
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        string Table(City x) => string.Join(";", x.Football.Standings.Select(t => $"{t.Name}:{t.Pts}:{t.GD}"));
        Assert.Equal(Table(c), Table(d), "the league table");
        Assert.Equal(c.Football.Fixtures.Count(f => f.Played), d.Football.Fixtures.Count(f => f.Played), "results");
        Assert.Equal(c.Football.Squad, d.Football.Squad, "the squad");
        Assert.Equal(c.Events.Calendar.Count, d.Events.Calendar.Count, "the events calendar");
        Assert.Equal(c.Weather.Today, d.Weather.Today, "today's weather");
        Assert.Equal(c.Tourism.Score, d.Tourism.Score, "the attraction score");
        Assert.Equal(c.Gazette.Editions.Count, d.Gazette.Editions.Count, "the Gazette");
        Assert.Equal(c.Sport.Clubs.Count, d.Sport.Clubs.Count, "clubs");
        Assert.Equal(c.Tutorial.Step, d.Tutorial.Step, "the tutorial");
        Assert.Equal(c.Council.Budget.Length, d.Council.Budget.Length, "leisure and tourism budgets");
        Assert.True(c.Pop.Persons.Where(p => p.Alive).Take(2000).All(p => d.Pop.Persons[p.Id].LastSport == p.LastSport), "people's last game");
        d.RunFor(3 * 86400);
        Assert.True(d.Football.Fixtures.Count(f => f.Played) >= c.Football.Fixtures.Count(f => f.Played), "the season carries on after loading");
    }

    /// <summary>
    /// The Phase 6 gate (version 1 release candidate): the city with its leisure quarter, football club,
    /// events and visitors runs 20 game years. Everything Phase 5 checked still holds, the council's
    /// money stays in check (no runaway surplus or debt), the club plays every season, events and
    /// tourism keep going, and a save in the middle loads and carries on.
    /// </summary>
    [Test(Slow = true)]
    public static void Phase6_TwentyYearsOfLifeStaysBalanced()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var c = Town(real: false, leisure: true, city: true);
        c.Council.AutoBalance = true;   // the finance officer nudges council tax, as a player would
        int startPop = c.Pop.Count;
        Console.WriteLine($"      built the city in {sw.Elapsed.TotalSeconds:F1}s: {startPop:N0} people; running 20 years fast-forward");
        Console.WriteLine("      year  people  unemp  funds    net/res  tax  happy  approval  tourism  vis/month events  league                       pos  crowd");
        var problems = new List<string>();
        int seasons = 0, eventsHeld = 0;
        double minFunds = double.MaxValue, maxFunds = double.MinValue;
        for (int year = 1; year <= 20; year++)
        {
            int evBefore = c.Events.HeldTotal;
            for (int m = 0; m < 12; m++)
            {
                c.RunFor(GameClock.At((c.Clock.Day / 30 + 1) * 30, 0.6) - c.Clock.Seconds);
                var mo = c.Council.History[^1];
                double net = (mo.Income - mo.Spending) / Math.Max(1, c.Pop.Count);
                minFunds = Math.Min(minFunds, c.Council.Funds); maxFunds = Math.Max(maxFunds, c.Council.Funds);
                if (c.Council.Funds < -5e6) problems.Add($"y{year}m{m}: funds £{c.Council.Funds:N0}");
                if (year > 2 && (net < -60 || net > 60)) problems.Add($"y{year}m{m}: net per resident £{net:F0}");
            }
            eventsHeld += c.Events.HeldTotal - evBefore;
            if (year == 10) c = Phase5Gate.Reload(c);
            var last = c.Council.History[^1];
            double netRes = (last.Income - last.Spending) / Math.Max(1, c.Pop.Count);
            var f = c.Football;
            seasons = f.SeasonNo;
            Console.WriteLine($"      {year,4}  {c.Pop.Count,6:N0}  {c.UnemploymentRate * 100,4:F1}%  £{c.Council.Funds / 1e6,5:F1}m  £{netRes,5:F0}  {c.Council.TaxRate,4:F2} {c.Life.AvgHappiness,5:F0}  {c.Council.Approval,8:F0}  {c.Tourism.Score,7:F0}  {c.Tourism.VisitorsLastMonth,8}  {c.Events.HeldTotal - evBefore,6}  {f.DivisionName,-28} {f.Position,3}  {f.HighestCrowd,5}");
            if (c.Pop.Count < startPop * 0.8 || c.Pop.Count > startPop * 1.5) problems.Add($"y{year}: population {c.Pop.Count}");
            if (c.Life.AvgHappiness < 45 || c.Life.AvgHappiness > 85) problems.Add($"y{year}: happiness {c.Life.AvgHappiness:F0}");
            if (c.Council.Funds > 150e6) problems.Add($"y{year}: funds piling up £{c.Council.Funds / 1e6:F0}m");
            if (c.Tourism.Score < 20) problems.Add($"y{year}: tourism score {c.Tourism.Score:F0}");
        }
        Console.WriteLine($"      20 years in {sw.Elapsed.TotalMinutes:F1} min; funds ranged £{minFunds / 1e6:F1}m to £{maxFunds / 1e6:F1}m; {seasons} football seasons, {eventsHeld} events held");
        foreach (var p in problems.Take(12)) Console.WriteLine("      problem: " + p);
        Assert.True(problems.Count == 0, $"{problems.Count} out-of-range readings (first: {problems.FirstOrDefault()})");
        Assert.True(seasons >= 19, $"the club played every season ({seasons})");
        Assert.True(eventsHeld >= 20 * 20, $"events kept happening ({eventsHeld})");
    }
}
