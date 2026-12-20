using Millbrook.Core;
using Millbrook.Transport;

namespace Millbrook.Rail;

/// <summary>A party of people from outside the town on a train: how many, and how long they stay (hours; 0 = they live here and are coming home).</summary>
public record struct Party(int Count, float Stay);

/// <summary>
/// The town's railway and its link to the rest of the country. Once a line runs between a station
/// and the edge of the map, tourists and commuters come in by train (and residents who work away
/// go out by train): they are counted, pay fares and fill seats, but are not followed as individuals.
/// </summary>
public sealed class Railway
{
    readonly City _c;
    public readonly RailNetwork Net;
    public readonly RailSim Sim;
    public readonly Rng Rng;

    public const float TrackCostPerMetre = 3_200, BridgeExtraPerMetre = 9_000, StationCost = 2_500_000, DepotCost = 6_000_000;
    public const float TrackUpkeepPerMetre = 1.2f, StationUpkeep = 12_000, DepotUpkeep = 30_000;
    public const float LeasePerCar = 4_000, RunPerCarMinute = 0.3f;
    /// <summary>People from outside pay a long-distance fare: this many times the line's local fare.</summary>
    public const float OutsideFareFactor = 2.5f;
    public const float TouristShare = 0.45f, CommuterShare = 0.4f, OutCommuterShare = 0.3f, TourismBoost = 1.25f;

    // people due to travel
    readonly List<(double time, Party party)> _inbound = new();
    readonly List<(double time, int stop, int count)> _outbound = new();
    public int InToday, OutToday, InYesterday, OutYesterday, LeftBehindToday;
    public long InTotal, OutTotal;
    public double UpkeepMonth;

    public Railway(City c)
    {
        _c = c;
        Net = new RailNetwork(c);
        Sim = new RailSim(c, Net);
        Rng = new Rng(c.Settings.Seed ^ 0x7a11ul);
    }

    /// <summary>Train lines that run to the edge of the map and call at a station in town.</summary>
    public IEnumerable<Line> MainLines => _c.Transit.Lines.Where(l => l.Alive && l.Ok && l.Mode == TransitMode.Train &&
        l.Stops.Any(s => _c.Transit.Stops[s].Portal >= 0) && l.Stops.Any(s => _c.Transit.Stops[s].Portal < 0));

    public bool MainLineOk => Net.Tracks.Count > 0 && MainLines.Any();

    List<int> MainStations()
    {
        var list = new List<int>();
        foreach (var l in MainLines) foreach (var s in l.Stops) if (_c.Transit.Stops[s].Portal < 0 && !list.Contains(s)) list.Add(s);
        return list;
    }

    /// <summary>A party due to arrive from outside at about this time.</summary>
    public void BookInbound(double time, int count, float stayHours)
    {
        if (count > 0) _inbound.Add((time, new Party(count, stayHours)));
    }

    public void BookOutbound(double time, int stop, int count)
    {
        if (count > 0) _outbound.Add((time, stop, count));
    }

    /// <summary>People waiting beyond the map for the next train in, up to the room on it.</summary>
    public List<Party> TakeInbound(double now, int room)
    {
        var got = new List<Party>();
        for (int i = 0; i < _inbound.Count && room > 0; i++)
        {
            var (time, party) = _inbound[i];
            if (time > now) continue;
            int n = Math.Min(room, party.Count);
            got.Add(new Party(n, party.Stay));
            room -= n; InToday += n; InTotal += n;
            if (n == party.Count) _inbound.RemoveAt(i--); else _inbound[i] = (time, new Party(party.Count - n, party.Stay));
        }
        return got;
    }

    /// <summary>People waiting at a station for a train out of town.</summary>
    public int TakeOutbound(int stop, double now, int room)
    {
        int got = 0;
        for (int i = 0; i < _outbound.Count && room > 0; i++)
        {
            var (time, st, count) = _outbound[i];
            if (st != stop || time > now) continue;
            int n = Math.Min(room, count);
            got += n; room -= n;
            if (n == count) _outbound.RemoveAt(i--); else _outbound[i] = (time, st, count - n);
        }
        OutToday += got; OutTotal += got;
        return got;
    }

    public int WaitingOutside(double now) => _inbound.Where(x => x.time <= now).Sum(x => x.party.Count);
    public int WaitingAt(int stop, double now) => _outbound.Where(x => x.stop == stop && x.time <= now).Sum(x => x.count);

    /// <summary>Visitors got off in town: they go home again from the same station later.</summary>
    public void Arrived(int stop, Party party, double now)
    {
        if (party.Stay > 0) BookOutbound(now + party.Stay * 3600 * (0.85 + Rng.NextDouble() * 0.3), stop, party.Count);
    }

    /// <summary>Each morning: who will come and go by train today.</summary>
    public void Daily(int day)
    {
        InYesterday = InToday; OutYesterday = OutToday; InToday = 0; OutToday = 0;
        // anyone still waiting from yesterday went another way
        LeftBehindToday = _inbound.Sum(x => x.party.Count) + _outbound.Sum(x => x.count);
        _inbound.Clear(); _outbound.Clear();
        if (!MainLineOk) return;
        var stations = MainStations();
        if (stations.Count == 0) return;
        var tour = _c.Tourism;
        int tourists = (int)((tour.DayTrippersToday + tour.NewStayersToday) * TouristShare);
        int commuters = (int)(_c.Labour.Commuters * CommuterShare);
        int outCommuters = (int)(_c.Labour.OutCommuters * OutCommuterShare);
        var date = GameClock.Epoch.AddDays(day);
        bool weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        if (weekend) { commuters /= 5; outCommuters /= 5; }
        if (_c.Settings.FastForward)
        {
            // no trains are driven in fast-forward: count the journeys and take the fares
            int trips = (tourists + commuters + outCommuters) * 2;
            InToday = tourists + commuters + outCommuters; OutToday = InToday; InTotal += InToday; OutTotal += OutToday;
            double fare = MainLines.Average(l => (double)l.Fare) * OutsideFareFactor;
            _c.Council.TakeFare(trips * fare);
            foreach (var l in _c.Transit.Lines)
                if (l.Alive && l.Ok && l.Mode == TransitMode.Train) _c.Council.PayFleet(l.Allocated * l.Cars * RunPerCarMinute * 60 * 14);
            return;
        }
        Spread(tourists, 8, k => BookInbound(GameClock.At(day, Rng.Range(9f, 13f)), k, Rng.Range(4f, 7f)));
        Spread(commuters, 6, k => BookInbound(GameClock.At(day, Rng.Range(6.9f, 8.7f)), k, Rng.Range(8.5f, 9.5f)));
        int si = 0;
        Spread(outCommuters, 6, k =>
        {
            BookOutbound(GameClock.At(day, Rng.Range(6.6f, 8.4f)), stations[si++ % stations.Count], k);
            BookInbound(GameClock.At(day, Rng.Range(17f, 18.8f)), k, 0);
        });
    }

    static void Spread(int total, int parts, Action<int> each)
    {
        if (total <= 0) return;
        parts = Math.Min(parts, total);
        int left = total;
        for (int i = 0; i < parts; i++) { int k = i == parts - 1 ? left : total / parts; left -= k; if (k > 0) each(k); }
    }

    /// <summary>Away fans, festival-goers and the like who come by train for something at a set time.</summary>
    public void BookVisitors(double arrive, int count, float stayHours)
    {
        if (!MainLineOk || _c.Settings.FastForward || count <= 0) return;
        Spread(count, 3, k => BookInbound(arrive - Rng.Range(0f, 40f) * 60, k, stayHours));
    }

    /// <summary>Monthly upkeep of track, stations and depots (signallers, station and depot staff, maintenance).</summary>
    public double Monthly()
    {
        double cost = Net.TotalLength() * TrackUpkeepPerMetre + Net.Stations.Count(s => s.Alive) * StationUpkeep + Net.Depots.Count(d => d.Alive) * DepotUpkeep;
        UpkeepMonth = cost;
        if (cost > 0) _c.Council.PayFleet(cost);
        return cost;
    }

    public void AfterLoad() => Sim.Clear();

    internal void Write(BinaryWriter w)
    {
        w.Write(InTotal); w.Write(OutTotal); w.Write(Rng.State); w.Write(InToday); w.Write(OutToday); w.Write(InYesterday); w.Write(OutYesterday);
        w.Write(_inbound.Count); foreach (var (time, party) in _inbound) { w.Write(time); w.Write(party.Count); w.Write(party.Stay); }
        w.Write(_outbound.Count); foreach (var (time, stop, count) in _outbound) { w.Write(time); w.Write(stop); w.Write(count); }
    }

    internal void Read(BinaryReader r)
    {
        InTotal = r.ReadInt64(); OutTotal = r.ReadInt64(); Rng.State = r.ReadUInt64(); InToday = r.ReadInt32(); OutToday = r.ReadInt32(); InYesterday = r.ReadInt32(); OutYesterday = r.ReadInt32();
        _inbound.Clear(); _outbound.Clear();
        int n = r.ReadInt32(); for (int i = 0; i < n; i++) _inbound.Add((r.ReadDouble(), new Party(r.ReadInt32(), r.ReadSingle())));
        n = r.ReadInt32(); for (int i = 0; i < n; i++) _outbound.Add((r.ReadDouble(), r.ReadInt32(), r.ReadInt32()));
    }
}
