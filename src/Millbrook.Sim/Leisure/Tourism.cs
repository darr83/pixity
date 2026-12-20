using System.Numerics;
using Millbrook.Core;
using Millbrook.Economy;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Leisure;

/// <summary>
/// Visitors from outside the town. Each day some come for the day and some stay the night in hotels.
/// How many depends on the town's attraction score (its museum, visitor centre, football club, parks,
/// scenery, shops and pubs, events and reviews, less its crime), the season, the weather and the
/// weekend. They spend in the cafés, pubs and shops near what they came to see; hotels pay rates on
/// rooms let and, with the tourist tax policy, the council takes a little per night. Tour coaches and
/// cars of day trippers drive in on the real roads. Visitors rate their day, and the reviews feed
/// back into the score.
/// </summary>
public sealed class Tourism
{
    readonly City _c;
    public readonly Rng Rng;
    public float Score;                          // 0..100
    public float Rating = 3.9f;                  // average review, 0..5
    public readonly Dictionary<string, float> Parts = new();
    public int ArrivalsToday, DayTrippersToday, NewStayersToday, EventVisitorsToday;
    public float GuestsTonight;                  // people staying in hotels
    public int RoomsTotal;
    public int VisitorsMonth, NightsMonth;
    public double SpendMonth, TaxMonth;
    public int VisitorsLastMonth, NightsLastMonth;
    public double SpendLastMonth;
    public readonly List<(int month, int visitors, int nights)> History = new();
    float _scenery = -1;
    public const float DaySpend = 32, StaySpend = 70, RoomRate = 85, TouristTaxPerNight = 2;

    public Tourism(City c) { _c = c; Rng = new Rng(c.Settings.Seed ^ 0x70031ul); }

    public static bool IsAttraction(ServiceType t) => t is ServiceType.Museum or ServiceType.VisitorCentre or ServiceType.Stadium or ServiceType.Park or ServiceType.MarketSquare or ServiceType.LeisureCentre;

    // ---------------------------------------------------------------- the score

    /// <summary>Hills and water close to the town: computed once from the terrain, 0..15.</summary>
    float Scenery()
    {
        if (_scenery >= 0) return _scenery;
        var t = _c.Terrain;
        int water = 0, n = 0; float lo = float.MaxValue, hi = float.MinValue;
        var centre = new Vector2(t.Size / 2, t.Size / 2);
        for (float x = centre.X - 900; x <= centre.X + 900; x += 30)
            for (float y = centre.Y - 900; y <= centre.Y + 900; y += 30)
            {
                var p = new Vector2(x, y);
                if (!t.InBounds(p)) continue;
                n++;
                float h = t.HeightAt(p);
                if (h < t.WaterLevel) water++;
                lo = MathF.Min(lo, h); hi = MathF.Max(hi, h);
            }
        float w = n > 0 ? water / (float)n : 0;
        _scenery = Math.Clamp(w * 60, 0, 7) + Math.Clamp((hi - lo) / 12f, 0, 8);
        return _scenery;
    }

    public void Recalculate()
    {
        var sv = _c.Services;
        int Count(ServiceType t) => sv.Built(t).Count();
        Parts.Clear();
        int museums = Count(ServiceType.Museum);
        float landmarks = (museums > 0 ? 22 : 0) + (museums > 1 ? 12 : 0) + Math.Min(1, Count(ServiceType.VisitorCentre)) * 9
                          + (_c.Football.Active ? 6 + 3 * _c.Football.Division : 0) + Math.Min(1, Count(ServiceType.LeisureCentre)) * 3
                          + Math.Min(8, Count(ServiceType.Park) * 2.5f) + Math.Min(1, Count(ServiceType.MarketSquare)) * 4;
        Parts["Landmarks"] = landmarks;
        Parts["Scenery"] = Scenery();
        int terraces = _c.Zones.Buildings.Count(b => b.Alive && b.Style == Style.Terrace && b.State == BuildState.Built);
        Parts["Heritage"] = Math.Min(6, terraces / 60f);
        int shops = 0, nights = 0;
        foreach (var x in _c.Market.All)
        {
            if (!x.Open) continue;
            if (x.Sector == Sector.Shop) shops++;
            else if (x.Sector == Sector.Hospitality) nights++;
        }
        Parts["Shops and cafés"] = Math.Min(10, shops / 6f);
        Parts["Nightlife"] = Math.Min(6, nights / 5f);
        int day = _c.Clock.Day;
        int big = _c.Events.Calendar.Count(e => Math.Abs(e.Day - day) <= 30 && e.State != EventState.Cancelled && !e.Auto || e.Type is EventType.SummerFair or EventType.BonfireNight or EventType.ChristmasLights && Math.Abs(e.Day - day) <= 30);
        Parts["Events"] = Math.Min(8, big * 2.5f);
        Parts["Reviews"] = Math.Clamp((Rating - 3.6f) * 8, -12, 12);
        Parts["Crime"] = -(float)Math.Min(12, _c.Justice.CrimeRate / 5);
        if (_c.Utilities.RiverPolluted) Parts["Pollution"] = -5;
        float raw = Parts.Values.Sum();
        Score = Math.Clamp(raw, 0, 100);
    }

    // ---------------------------------------------------------------- arrivals

    public float SeasonFactor(DateTime d)
    {
        float f = d.Month switch { 1 or 2 => 0.55f, 3 => 0.75f, 4 or 5 => 1.1f, 6 => 1.35f, 7 => 1.6f, 8 => 1.8f, 9 => 1.15f, 10 => 0.9f, 11 => 0.7f, _ => 1.0f };
        if (d.Month == 12 && d.Day < 24) f = 1.15f; // Christmas shopping and the market
        return f;
    }

    public void Daily(int day)
    {
        if (day % 7 == 0 || Score == 0) Recalculate();
        RoomsTotal = 0;
        foreach (var h in _c.Services.Built(ServiceType.Hotel))
            RoomsTotal += (int)(ServiceInfo.Get(ServiceType.Hotel).Capacity * Math.Max(0.3f, _c.Services.Staffing(h)));
        var date = GameClock.Epoch.AddDays(day);
        bool weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        bool linked = _c.Freight.Edges.Count > 0;
        double arrivals = linked ? Math.Pow(Score, 1.35) * 1.1 : 0;
        arrivals *= SeasonFactor(date) * (weekend ? 1.6 : 0.85);
        arrivals *= _c.Weather.Today switch { Sky.Sunny => 1.2, Sky.Heatwave => 1.1, Sky.Rain => 0.65, Sky.Snow => 0.4, Sky.Fog => 0.8, _ => 1.0 };
        if (_c.Transit.Lines.Any(l => l.Alive && l.Ok)) arrivals *= 1.1;
        if (_c.Rail.MainLineOk) arrivals *= Rail.Railway.TourismBoost;   // on the main line: easy to get to
        arrivals *= 0.85 + Rng.NextDouble() * 0.3;
        bool tax = _c.Policies.On(PolicyId.TouristTax);

        // the night: guests from earlier days stay on (about 2.6 nights on average); new ones fill free rooms
        float staying = GuestsTonight * (1 - 1 / 2.6f);
        float capacity = RoomsTotal * 1.9f;
        float wantStay = (float)arrivals * 0.38f * (tax ? 0.92f : 1f);
        NewStayersToday = (int)Math.Max(0, Math.Min(wantStay, capacity - staying));
        GuestsTonight = staying + NewStayersToday;
        DayTrippersToday = (int)(arrivals - NewStayersToday * 0.6f); // some who'd have stayed come for the day instead
        ArrivalsToday = DayTrippersToday + NewStayersToday + EventVisitorsToday;
        EventVisitorsToday = 0;
        int nights = (int)GuestsTonight;
        VisitorsMonth += DayTrippersToday + NewStayersToday;
        NightsMonth += nights;

        // money: spending in town, hotel rates and the tourist tax
        float spend = DayTrippersToday * DaySpend + GuestsTonight * StaySpend;
        SpendMonth += spend;
        double rooms = Math.Min(RoomsTotal, GuestsTonight / 1.9f);
        double council = rooms * RoomRate * 0.08 + (tax ? nights * TouristTaxPerNight : 0);
        TaxMonth += council;
        _c.Council.TakeTourism(council);

        var spots = Attractions();
        if (spots.Count > 0 && spend > 0)
        {
            float total = spots.Sum(s => s.w);
            foreach (var (b, w) in spots)
            {
                float share = w / total;
                _c.Market.VisitorSpend(b.Centre, spend * share, 900, false);
                if (b.IsService) _c.Services.State(b).Served += (int)((DayTrippersToday + GuestsTonight) * share);
            }
            // the visible part: tour coaches and cars of day trippers
            double now = _c.Clock.Seconds;
            int coaches = Math.Min(6, ArrivalsToday / 160);
            for (int i = 0; i < coaches; i++)
            {
                var (b, _) = spots[Rng.Next(spots.Count)];
                double t = GameClock.At(day, Rng.Range(9.5f, 12f));
                _c.Visitors.Book(b.Id, t, t + Rng.Range(2.5f, 5f) * 3600, VehicleKind.Coach, "Tour coach");
            }
            for (int i = 0; i < Math.Min(12, ArrivalsToday / 70); i++)
            {
                var (b, _) = spots[Rng.Next(spots.Count)];
                double t = GameClock.At(day, Rng.Range(9.5f, 14f));
                _c.Visitors.Book(b.Id, t, t + Rng.Range(2f, 5f) * 3600, VehicleKind.Car, "Day trippers");
            }
        }
        Review(spots);
    }

    List<(Building b, float w)> Attractions()
    {
        var list = new List<(Building, float)>();
        foreach (var b in _c.Zones.Buildings)
        {
            if (!b.Alive || !b.IsService || b.State != BuildState.Built || !IsAttraction(b.Service)) continue;
            float w = b.Service switch
            {
                ServiceType.Museum => 5, ServiceType.VisitorCentre => 3, ServiceType.Stadium => 1.5f + _c.Football.Division * 0.5f,
                ServiceType.MarketSquare => 2, ServiceType.Park => 1.2f, _ => 0.6f,
            };
            list.Add((b, w));
        }
        if (list.Count == 0 && _c.Events.TownCentre() is { } tc) list.Add((tc, 1));
        return list;
    }

    /// <summary>Visitors rate their day: crowds, crime, litter, somewhere to stay.</summary>
    void Review(List<(Building b, float w)> spots)
    {
        if (ArrivalsToday <= 0) return;
        float today = 4.3f;
        int capacity = spots.Sum(s => s.b.IsService ? ServiceInfo.Get(s.b.Service).Capacity : 1500);
        if (capacity > 0 && ArrivalsToday > capacity) today -= Math.Min(1.2f, (ArrivalsToday - capacity) / (float)capacity);
        if (spots.Count == 0) today -= 1f;
        today -= (float)Math.Min(1.2, _c.Justice.CrimeRate / 60);
        if (RoomsTotal == 0 && ArrivalsToday > 150) today -= 0.3f;
        if (_c.Weather.Wet) today -= 0.2f;
        today += Rng.Range(-0.2f, 0.2f);
        Rating = Math.Clamp(Rating * 0.97f + Math.Clamp(today, 0, 5) * 0.03f, 0, 5);
    }

    /// <summary>People from out of town who came for an event (counted with today's visitors).</summary>
    public void EventVisitors(int n, Vector2 at)
    {
        EventVisitorsToday += n;
        VisitorsMonth += n;
        SpendMonth += n * DaySpend * 0.5f;
    }

    public void Monthly(int month)
    {
        VisitorsLastMonth = VisitorsMonth; NightsLastMonth = NightsMonth; SpendLastMonth = SpendMonth;
        History.Add((month, VisitorsMonth, NightsMonth));
        if (History.Count > 120) History.RemoveAt(0);
        VisitorsMonth = NightsMonth = 0; SpendMonth = TaxMonth = 0;
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(Rng.State); w.Write(Score); w.Write(Rating); w.Write(GuestsTonight); w.Write(VisitorsMonth); w.Write(NightsMonth); w.Write(SpendMonth); w.Write(TaxMonth);
        w.Write(VisitorsLastMonth); w.Write(NightsLastMonth); w.Write(SpendLastMonth);
        w.Write(History.Count); foreach (var (m, v, n) in History) { w.Write(m); w.Write(v); w.Write(n); }
    }

    internal void Read(BinaryReader r)
    {
        Rng.State = r.ReadUInt64(); Score = r.ReadSingle(); Rating = r.ReadSingle(); GuestsTonight = r.ReadSingle(); VisitorsMonth = r.ReadInt32(); NightsMonth = r.ReadInt32(); SpendMonth = r.ReadDouble(); TaxMonth = r.ReadDouble();
        VisitorsLastMonth = r.ReadInt32(); NightsLastMonth = r.ReadInt32(); SpendLastMonth = r.ReadDouble();
        History.Clear(); int n = r.ReadInt32(); for (int i = 0; i < n; i++) History.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
    }
}
