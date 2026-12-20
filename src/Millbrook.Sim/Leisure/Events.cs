using System.Numerics;
using Millbrook.Core;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Leisure;

public enum EventType : byte
{
    WeeklyMarket, ParkRun, SummerFair, BonfireNight, ChristmasLights, Remembrance, NewYearsEve,
    MusicFestival, Carnival, Town10k, Concert,
}

public enum EventState : byte { Planned, On, Done, Cancelled }

public sealed class EventInfo
{
    public EventType Type;
    public string Name;
    public bool Outdoor = true;
    public bool Automatic;              // the town holds it every year (or week) by itself
    public ServiceType[] Venues;        // where it can be held; TownCentre events can also use the high street
    public bool TownCentre;
    public float Interest;              // share of residents who'd like to go
    public float StartHour, Hours;
    public float Ticket;                // £ per head to the council
    public float SpendPerHead;          // £ per head in nearby shops, cafés and pubs
    public float SetupCost;             // £
    public bool Rowdy;                  // needs police once it's big (drink, fireworks, late nights)
    public string Blurb;

    public static readonly EventInfo[] All =
    {
        new() { Type = EventType.WeeklyMarket, Name = "Weekly market", Automatic = true, TownCentre = true, Venues = new[] { ServiceType.MarketSquare }, Interest = 0.035f, StartHour = 9, Hours = 6, SpendPerHead = 9, SetupCost = 600, Blurb = "Stalls every Thursday. Stall fees come to the council; December brings the Christmas market." },
        new() { Type = EventType.ParkRun, Name = "Park run", Automatic = true, Venues = new[] { ServiceType.Park }, Interest = 0.012f, StartHour = 9, Hours = 1.5f, SpendPerHead = 3, SetupCost = 150, Blurb = "Free 5k every Saturday morning, run by volunteers." },
        new() { Type = EventType.SummerFair, Name = "Summer fair", Automatic = true, Venues = new[] { ServiceType.Park, ServiceType.PlayingFields }, Interest = 0.16f, StartHour = 11, Hours = 6, Ticket = 2, SpendPerHead = 12, SetupCost = 14_000, Blurb = "Second Saturday in July: rides, stalls, a dog show and a brass band." },
        new() { Type = EventType.BonfireNight, Name = "Bonfire night", Automatic = true, Venues = new[] { ServiceType.Park, ServiceType.PlayingFields }, Interest = 0.14f, StartHour = 18.5f, Hours = 3, Ticket = 4, SpendPerHead = 7, SetupCost = 22_000, Rowdy = true, Blurb = "5 November: a big bonfire and fireworks." },
        new() { Type = EventType.ChristmasLights, Name = "Christmas lights switch-on", Automatic = true, TownCentre = true, Venues = new[] { ServiceType.MarketSquare }, Interest = 0.11f, StartHour = 17, Hours = 2.5f, SpendPerHead = 10, SetupCost = 18_000, Blurb = "Last Saturday in November: a local celebrity flicks the switch." },
        new() { Type = EventType.Remembrance, Name = "Remembrance Sunday", Automatic = true, TownCentre = true, Venues = new[] { ServiceType.MarketSquare, ServiceType.Park }, Interest = 0.05f, StartHour = 10.75f, Hours = 1.5f, SpendPerHead = 4, SetupCost = 2_000, Blurb = "Second Sunday in November: a parade and two minutes' silence." },
        new() { Type = EventType.NewYearsEve, Name = "New Year's Eve", Automatic = true, TownCentre = true, Venues = new[] { ServiceType.MarketSquare }, Interest = 0.07f, StartHour = 21, Hours = 3.5f, SpendPerHead = 16, SetupCost = 15_000, Rowdy = true, Blurb = "31 December: a stage, a countdown and fireworks at midnight." },
        new() { Type = EventType.MusicFestival, Name = "Music festival", Venues = new[] { ServiceType.Park, ServiceType.PlayingFields, ServiceType.Stadium }, Interest = 0.09f, StartHour = 12, Hours = 10, Ticket = 38, SpendPerHead = 18, SetupCost = 120_000, Rowdy = true, Blurb = "A day of bands. Big ticket income, draws visitors from far away, loud for the neighbours." },
        new() { Type = EventType.Carnival, Name = "Carnival parade", TownCentre = true, Venues = new[] { ServiceType.MarketSquare }, Interest = 0.13f, StartHour = 12, Hours = 4, SpendPerHead = 11, SetupCost = 35_000, Rowdy = true, Blurb = "Floats, bands and costumes through the town centre." },
        new() { Type = EventType.Town10k, Name = "Town 10k", Venues = new[] { ServiceType.Park, ServiceType.PlayingFields }, Interest = 0.04f, StartHour = 9.5f, Hours = 3, Ticket = 20, SpendPerHead = 6, SetupCost = 25_000, Blurb = "A road race for runners from all over the region." },
        new() { Type = EventType.Concert, Name = "Concert", Outdoor = false, Venues = new[] { ServiceType.Stadium, ServiceType.LeisureCentre }, Interest = 0.06f, StartHour = 19.5f, Hours = 3, Ticket = 30, SpendPerHead = 14, SetupCost = 40_000, Rowdy = true, Blurb = "A big name plays the football ground (or the sports hall)." },
    };
    public static EventInfo Get(EventType t) => All[(int)t];
}

public sealed class CityEvent
{
    public int Id;
    public EventType Type;
    public int Day;
    public int Venue;                   // building
    public byte Size = 1;               // 0 small, 1 medium, 2 large
    public bool Stewards = true, Police;
    public bool Auto;
    public EventState State;
    public int Expected, Attended, Visitors;
    public double Income, Cost;
    public float Rating = -1;           // 0..100 once it's over
    public string Note = "";
    public EventInfo Info => EventInfo.Get(Type);
    public string Name => Type == EventType.WeeklyMarket && GameClock.Epoch.AddDays(Day).Month == 12 ? "Christmas market" : Info.Name;
}

/// <summary>
/// The events calendar. Some events happen by themselves every year or week (market day, the park run,
/// the summer fair, bonfire night, the Christmas lights, Remembrance Sunday, New Year's Eve) once there's
/// somewhere to hold them; others the council books (festivals, carnivals, road races, concerts).
/// On the day, residents who'd like to go travel there for real, visitors come in from outside, nearby
/// shops and pubs do well, and the crowd's happiness rises. Too few stewards or police, too big a crowd
/// for the venue, or bad weather for an outdoor event makes for a badly run day and complaints.
/// </summary>
public sealed class Events
{
    readonly City _c;
    public readonly Rng Rng;
    public readonly List<CityEvent> Calendar = new();
    int _next = 1;
    public int HeldTotal;
    public string LastError;
    public readonly List<(int venue, int day)> Loud = new();

    public Events(City c) { _c = c; Rng = new Rng(c.Settings.Seed ^ 0xE7E47ul); }

    public IEnumerable<CityEvent> Upcoming => Calendar.Where(e => e.State is EventState.Planned or EventState.On).OrderBy(e => e.Day).ThenBy(e => e.Info.StartHour);
    public IEnumerable<CityEvent> Past => Calendar.Where(e => e.State is EventState.Done or EventState.Cancelled).OrderByDescending(e => e.Day);

    // ---------------------------------------------------------------- venues

    public static float SizeFactor(byte size) => size switch { 0 => 0.5f, 2 => 1.8f, _ => 1f };

    public int VenueCapacity(Building b, EventType t)
    {
        if (b == null || !b.Alive) return 0;
        if (!b.IsService) return 5000; // the high street
        return b.Service switch
        {
            ServiceType.Park => 6000, ServiceType.PlayingFields => 5000, ServiceType.MarketSquare => 3500,
            ServiceType.Stadium => (int)(_c.Football.Capacity * (t == EventType.Concert ? 1.5f : 1.3f)),
            ServiceType.LeisureCentre => 900,
            _ => 1000,
        };
    }

    /// <summary>Where a town-centre event goes without a market square: the busiest stretch of high street.</summary>
    public Building TownCentre()
    {
        var sq = _c.Services.Built(ServiceType.MarketSquare).FirstOrDefault();
        if (sq != null) return sq;
        var shops = _c.Zones.Buildings.Where(b => b.Alive && !b.IsService && b.State == BuildState.Built && b.Style == Style.Shops).ToList();
        if (shops.Count < 6) return null;
        Building best = null; int bestN = 0;
        foreach (var s in shops)
        {
            int n = shops.Count(o => Vector2.DistanceSquared(o.Centre, s.Centre) < 160 * 160);
            if (n > bestN) { bestN = n; best = s; }
        }
        return bestN >= 6 ? best : null;
    }

    public List<Building> VenuesFor(EventType t)
    {
        var info = EventInfo.Get(t);
        var list = _c.Zones.Buildings.Where(b => b.Alive && b.IsService && b.State == BuildState.Built && info.Venues.Contains(b.Service)).ToList();
        if (info.TownCentre && TownCentre() is { } tc && !list.Contains(tc)) list.Add(tc);
        return list;
    }

    public string VenueName(int building)
    {
        var b = building >= 0 ? _c.Zones.Buildings[building] : null;
        if (b == null) return "?";
        return b.IsService ? _c.Describe(b) : $"{_c.StreetName(b.Seg)} (town centre)";
    }

    // ---------------------------------------------------------------- booking

    /// <summary>Costs before the day: setup, stewards and police for the expected crowd.</summary>
    public (double cost, int crowd) Estimate(EventType t, Building venue, byte size, bool stewards, bool police)
    {
        var info = EventInfo.Get(t);
        int crowd = (int)Math.Min(VenueCapacity(venue, t) * 1.15, _c.Pop.Count * info.Interest * SizeFactor(size) + TouristDraw(t, size));
        double cost = info.SetupCost * SizeFactor(size);
        if (stewards) cost += crowd / 100.0 * 18 * info.Hours;
        if (police) cost += crowd / 100.0 * 55 * info.Hours;
        return (cost, crowd);
    }

    float TouristDraw(EventType t, byte size) => t switch
    {
        EventType.MusicFestival => 2500, EventType.Town10k => 600, EventType.Concert => 1500, EventType.Carnival => 800, EventType.SummerFair => 300, _ => 0,
    } * SizeFactor(size) * (0.5f + _c.Tourism.Score / 100f);

    public CityEvent Schedule(EventType t, int venue, int day, byte size = 1, bool stewards = true, bool police = false, bool auto = false)
    {
        LastError = null;
        var info = EventInfo.Get(t);
        var b = venue >= 0 && venue < _c.Zones.Buildings.Count ? _c.Zones.Buildings[venue] : null;
        if (b == null || !b.Alive || b.State != BuildState.Built) { LastError = "Pick a venue"; return null; }
        if (!VenuesFor(t).Contains(b)) { LastError = $"A {info.Name.ToLower()} can't be held there"; return null; }
        if (day <= _c.Clock.Day && !auto) { LastError = "Pick a day from tomorrow on"; return null; }
        if (Calendar.Any(e => e.Venue == venue && e.Day == day && e.State == EventState.Planned)) { LastError = "Something's already on there that day"; return null; }
        if (b.Service == ServiceType.Stadium && _c.Football.Fixtures.Any(f => f.Day == day && f.Home == _c.Football.Us)) { LastError = "Millbrook Town are at home that day"; return null; }
        var e = new CityEvent { Id = _next++, Type = t, Day = day, Venue = venue, Size = size, Stewards = stewards, Police = police, Auto = auto };
        Calendar.Add(e);
        if (!auto) _c.News($"Booked: {e.Name} at {VenueName(venue)} on {GameClock.Epoch.AddDays(day):ddd d MMMM}");
        return e;
    }

    public void Cancel(int id)
    {
        var e = Calendar.FirstOrDefault(x => x.Id == id);
        if (e == null || e.State != EventState.Planned) return;
        e.State = EventState.Cancelled; e.Note = "Cancelled by the council";
    }

    // ---------------------------------------------------------------- the calendar fills itself

    static DateTime NthWeekday(int year, int month, DayOfWeek dow, int n)
    {
        var d = new DateTime(year, month, 1);
        while (d.DayOfWeek != dow) d = d.AddDays(1);
        return d.AddDays(7 * (n - 1));
    }

    static DateTime LastWeekday(int year, int month, DayOfWeek dow)
    {
        var d = new DateTime(year, month, DateTime.DaysInMonth(year, month));
        while (d.DayOfWeek != dow) d = d.AddDays(-1);
        return d;
    }

    /// <summary>Adds the town's regular events for the next four weeks.</summary>
    void PlanAhead(int today)
    {
        for (int day = today; day <= today + 28; day++)
        {
            var d = GameClock.Epoch.AddDays(day);
            if (d.DayOfWeek == DayOfWeek.Thursday) Auto(EventType.WeeklyMarket, day, 1);
            if (d.DayOfWeek == DayOfWeek.Saturday) Auto(EventType.ParkRun, day, 1);
            if (d == NthWeekday(d.Year, 7, DayOfWeek.Saturday, 2)) Auto(EventType.SummerFair, day, 1);
            if (d.Month == 11 && d.Day == 5) Auto(EventType.BonfireNight, day, 1);
            if (d == LastWeekday(d.Year, 11, DayOfWeek.Saturday)) Auto(EventType.ChristmasLights, day, 1);
            if (d == NthWeekday(d.Year, 11, DayOfWeek.Sunday, 2)) Auto(EventType.Remembrance, day, 1);
            if (d.Month == 12 && d.Day == 31) Auto(EventType.NewYearsEve, day, 1);
        }
    }

    void Auto(EventType t, int day, byte size)
    {
        if (Calendar.Any(e => e.Type == t && e.Day == day)) return;
        var venues = VenuesFor(t);
        if (venues.Count == 0) return;
        // the biggest suitable venue, but the market goes to the square or high street
        var v = venues.OrderByDescending(b => VenueCapacity(b, t)).ThenBy(b => b.Id).First();
        if (t is EventType.WeeklyMarket or EventType.ChristmasLights or EventType.NewYearsEve && TownCentre() is { } tc) v = tc;
        var info = EventInfo.Get(t);
        int crowd = Estimate(t, v, size, true, false).crowd;
        Schedule(t, v.Id, day, size, stewards: crowd > 300, police: info.Rowdy && crowd > 1500, auto: true);
    }

    // ---------------------------------------------------------------- on the day

    public void Daily(int day)
    {
        PlanAhead(day);
        foreach (var e in Calendar.Where(e => e.Day == day && e.State == EventState.Planned).ToList()) Prepare(e);
        // forget old events, keeping a season's worth of history
        Calendar.RemoveAll(e => e.State is EventState.Done or EventState.Cancelled && day - e.Day > 120);
        Loud.RemoveAll(l => day - l.day > 7);
    }

    void Prepare(CityEvent e)
    {
        var b = _c.Zones.Buildings[e.Venue];
        if (!b.Alive || b.State != BuildState.Built) { e.State = EventState.Cancelled; e.Note = "The venue has gone"; return; }
        var info = e.Info;
        float weather = info.Outdoor ? _c.Weather.OutdoorTurnout : 1f;
        if (info.Outdoor && _c.Weather.Today == Sky.Snow && e.Type is EventType.SummerFair or EventType.MusicFestival or EventType.Town10k)
        { e.State = EventState.Cancelled; e.Note = "Called off: snow"; _c.News($"{e.Name} called off because of the snow"); return; }
        int cap = VenueCapacity(b, e.Type);
        double residents = _c.Pop.Count * info.Interest * SizeFactor(e.Size) * weather;
        if (GameClock.Epoch.AddDays(e.Day).Month == 12 && e.Type == EventType.WeeklyMarket) residents *= 2.2;
        double visitors = TouristDraw(e.Type, e.Size) * weather;
        e.Expected = (int)(residents + visitors);
        e.Attended = (int)Math.Min(cap * 1.15, e.Expected);   // a venue can be crammed a little beyond its size
        e.Visitors = (int)(e.Attended * visitors / Math.Max(1, residents + visitors));
        e.State = EventState.On;

        double start = GameClock.At(e.Day, info.StartHour), end = start + info.Hours * 3600;
        // residents who go travel there for real (a big crowd is mostly counted rather than driven)
        int drive = Math.Min(e.Attended - e.Visitors, _c.Settings.FastForward ? 300 : 1200);
        var pop = _c.Pop; int sent = 0;
        int startIdx = Rng.Next(Math.Max(1, pop.Persons.Count));
        bool kidsToo = e.Type is not (EventType.MusicFestival or EventType.Concert or EventType.NewYearsEve);
        for (int k = 0; k < pop.Persons.Count && sent < drive; k++)
        {
            var p = pop.Persons[(startIdx + k) % pop.Persons.Count];
            if (!p.Alive || !p.Available || p.Age < (kidsToo ? 6 : 16) || p.Age > 85) continue;
            if (e.Type is EventType.ParkRun or EventType.Town10k && !p.Sporty) continue;
            var hh = pop.Households[p.Household];
            if (hh.Home < 0 || Vector2.Distance(_c.Zones.Buildings[hh.Home].Centre, b.Centre) > 5000) continue;
            if (!Rng.Chance(0.5)) continue;
            double arrive = start + Rng.Range(-0.3f, Math.Min(1.5f, info.Hours * 0.5f)) * 3600;
            if (arrive < _c.Clock.Seconds) continue;
            pop.GoTo(p.Id, b.Id, Purpose.Leisure, arrive);
            pop.GoTo(p.Id, hh.Home, Purpose.Home, Math.Min(end + 600, arrive + Rng.Range(1f, Math.Max(1.2f, info.Hours)) * 3600));
            p.LastOuting = e.Day;
            sent++;
        }
        // people from outside: coaches and cars
        int coaches = Math.Min(8, e.Visitors / 120);
        for (int i = 0; i < coaches; i++) _c.Visitors.Book(b.Id, start - Rng.Range(10f, 60f) * 60, end, VehicleKind.Coach, $"Coach to the {e.Name.ToLower()}");
        for (int i = 0; i < Math.Min(14, e.Visitors / 60); i++) _c.Visitors.Book(b.Id, start + Rng.Range(-30f, 60f) * 60, end + Rng.Range(0f, 30f) * 60, VehicleKind.Car, $"Visitors to the {e.Name.ToLower()}");
        _c.Rail.BookVisitors(start, e.Visitors / 5, MathF.Max(2f, (float)((end - start) / 3600) + 0.5f));
        _c.Tourism.EventVisitors(e.Visitors, b.Centre);

        // the money: setup, stewards and police are paid; tickets and stall fees come in
        e.Cost = info.SetupCost * SizeFactor(e.Size) + (e.Stewards ? e.Attended / 100.0 * 18 * info.Hours : 0) + (e.Police ? e.Attended / 100.0 * 55 * info.Hours : 0);
        e.Income = e.Attended * info.Ticket + (e.Type == EventType.WeeklyMarket ? e.Attended / 30.0 * 35 : 0);
        _c.Council.PayEvent(e.Cost);
        _c.Council.TakeEvent(e.Income);
        _c.Market.VisitorSpend(b.Centre, e.Attended * info.SpendPerHead, 800, info.StartHour >= 17);
    }

    public void Hourly(int hour)
    {
        double now = _c.Clock.Seconds;
        foreach (var e in Calendar)
            if (e.State == EventState.On && now >= GameClock.At(e.Day, e.Info.StartHour + e.Info.Hours)) Finish(e);
    }

    void Finish(CityEvent e)
    {
        var info = e.Info;
        var b = _c.Zones.Buildings[e.Venue];
        int cap = VenueCapacity(b, e.Type);
        float rating = 82;
        var notes = new List<string>();
        float crush = e.Attended / (float)Math.Max(1, cap);
        if (crush > 1) { rating -= (crush - 1) * 120; notes.Add("overcrowded"); }
        if (!e.Stewards && e.Attended > 300) { rating -= Math.Min(25, e.Attended / 100f); notes.Add("not enough stewards"); }
        if (info.Rowdy && !e.Police && e.Attended > 1500) { rating -= 18; notes.Add("trouble with no police about"); }
        if (info.Outdoor && _c.Weather.Wet) { rating -= 10; notes.Add("wet"); }
        if (info.Outdoor && _c.Weather.Today is Sky.Sunny or Sky.Heatwave) rating += 6;
        if (e.Size == 2 && crush < 0.5f) rating -= 6;   // a big show half empty
        rating += Rng.Range(-6f, 6f);
        e.Rating = Math.Clamp(rating, 0, 100);
        e.State = EventState.Done;
        e.Note = notes.Count == 0 ? (e.Rating > 85 ? "a great day" : "went well") : string.Join(", ", notes);
        HeldTotal++;
        if (b.IsService) _c.Services.State(b).Served += e.Attended;
        if (info.Rowdy || info.StartHour >= 17 || e.Type == EventType.MusicFestival) Loud.Add((e.Venue, e.Day));
        if (!e.Auto || e.Attended > 1500 || e.Rating < 50)
            _c.News(e.Rating >= 50
                ? $"{e.Name} at {VenueName(e.Venue)}: {e.Attended:N0} came{(e.Visitors > 50 ? $" ({e.Visitors:N0} from out of town)" : "")}, {e.Note}"
                : $"Complaints after the {e.Name.ToLower()}: {e.Note} ({e.Attended:N0} there)");
        if (e.Rating < 50) _c.Council.Approval = Math.Max(0, _c.Council.Approval - 0.6);
    }

    /// <summary>A good day out lifts the mood; loud events keep the neighbours awake.</summary>
    public float Mood(Person p, Building home, int day)
    {
        float m = day - p.LastOuting <= 14 ? 3f : 0f;
        if (home != null)
            foreach (var (venue, d) in Loud)
                if (day - d <= 7 && Vector2.DistanceSquared(_c.Zones.Buildings[venue].Centre, home.Centre) < 220 * 220) { m -= 2.5f; break; }
        return m;
    }

    // ---------------------------------------------------------------- save

    internal void Write(BinaryWriter w)
    {
        w.Write(Rng.State); w.Write(_next); w.Write(HeldTotal);
        w.Write(Calendar.Count);
        foreach (var e in Calendar)
        {
            w.Write(e.Id); w.Write((byte)e.Type); w.Write(e.Day); w.Write(e.Venue); w.Write(e.Size); w.Write(e.Stewards); w.Write(e.Police); w.Write(e.Auto);
            w.Write((byte)e.State); w.Write(e.Expected); w.Write(e.Attended); w.Write(e.Visitors); w.Write(e.Income); w.Write(e.Cost); w.Write(e.Rating); w.Write(e.Note);
        }
        w.Write(Loud.Count); foreach (var (v, d) in Loud) { w.Write(v); w.Write(d); }
    }

    internal void Read(BinaryReader r)
    {
        Rng.State = r.ReadUInt64(); _next = r.ReadInt32(); HeldTotal = r.ReadInt32();
        Calendar.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var e = new CityEvent { Id = r.ReadInt32(), Type = (EventType)r.ReadByte(), Day = r.ReadInt32(), Venue = r.ReadInt32(), Size = r.ReadByte(), Stewards = r.ReadBoolean(), Police = r.ReadBoolean(), Auto = r.ReadBoolean() };
            e.State = (EventState)r.ReadByte(); e.Expected = r.ReadInt32(); e.Attended = r.ReadInt32(); e.Visitors = r.ReadInt32(); e.Income = r.ReadDouble(); e.Cost = r.ReadDouble(); e.Rating = r.ReadSingle(); e.Note = r.ReadString();
            Calendar.Add(e);
        }
        Loud.Clear(); n = r.ReadInt32(); for (int i = 0; i < n; i++) Loud.Add((r.ReadInt32(), r.ReadInt32()));
        // an event that was running when the game was saved is wrapped up on the next hour
    }
}
