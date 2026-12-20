using System.Numerics;
using Millbrook.Core;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Leisure;

public enum ClubKind : byte { Football, Cricket, Running, Swimming }

/// <summary>A grassroots club that formed because enough people kept turning up.</summary>
public sealed class Club
{
    public int Id;
    public string Name;
    public ClubKind Kind;
    public int Home;                       // building
    public readonly List<int> Members = new();
    public int Played, Won, Drawn, Lost;
    public int Founded;
}

/// <summary>
/// Grassroots sport. Sporty people (and anyone whose health needs it) go for a swim, a game or a run at
/// the nearest park, playing fields or leisure centre; each session lifts their health and mood.
/// Regulars form clubs (Sunday league football, cricket in summer, a running club, a swimming club),
/// and the football clubs play each other on Sunday mornings.
/// </summary>
public sealed class Sport
{
    readonly City _c;
    public readonly Rng Rng;
    public readonly List<Club> Clubs = new();
    readonly Dictionary<int, int> _booked = new();   // building → sessions planned today
    public int VisitsToday, VisitsYesterday;
    public long VisitsTotal;
    public double FeesMonth;
    public const float LeisureFee = 4.5f;
    public string LastRoundUp = "";
    bool[] _near = Array.Empty<bool>();              // home building has a park or sport within reach
    int _nearKey = -1;

    public Sport(City c) { _c = c; Rng = new Rng(c.Settings.Seed ^ 0x5B0A7ul); }

    public static bool IsSport(ServiceType t) => t is ServiceType.Park or ServiceType.PlayingFields or ServiceType.LeisureCentre;

    IEnumerable<Building> Facilities => _c.Zones.Buildings.Where(b => b.Alive && b.IsService && b.State == BuildState.Built && IsSport(b.Service));

    public bool Any { get; private set; }

    public void NewDay(int day)
    {
        VisitsYesterday = VisitsToday; VisitsToday = 0;
        _booked.Clear();
        Any = Facilities.Any();
    }

    /// <summary>From the daily plan: maybe a session today. Returns true if one was booked.</summary>
    public bool Plan(Person p, Household hh, int day, double dayStart, double fromTime, bool weekend, bool works)
    {
        if (!Any || p.Age < 7 || p.Age > 82 || hh.Home < 0) return false;
        bool keen = p.Sporty;
        double chance = keen ? (weekend ? 0.34 : 0.2) : (p.Health < 70 ? 0.06 : 0.025) * (weekend ? 1.8 : 1);
        if (p.Age < 17 && !weekend) chance *= 0.5;
        if ((p.Age < 17 || p.Retired) && _c.Policies.On(Economy.PolicyId.FreeSwimming)) chance *= 1.4;
        var w = _c.Weather;
        if (w.Today is Sky.Rain or Sky.Snow) chance *= 0.55;
        if (!Rng.Chance(chance)) return false;

        // when: weekday evenings for workers and pupils, any time in daylight for others, mornings at weekends
        double hour = weekend ? Rng.Range(8.5f, 12.5f) : works || p.Age < 17 ? Rng.Range(17.6f, 19.6f) : Rng.Range(9.5f, 16f);
        double go = dayStart + hour * 3600;
        if (go < fromTime) return false;
        var home = _c.Zones.Buildings[hh.Home];
        bool dark = hour >= 18.5 && w.Season is Season.Autumn or Season.Winter;
        var b = Pick(home.Centre, p, dark, weekend);
        if (b == null) return false;
        _booked[b.Id] = _booked.GetValueOrDefault(b.Id) + 1;
        _c.Pop.GoTo(p.Id, b.Id, Purpose.Leisure, go);
        _c.Pop.GoTo(p.Id, hh.Home, Purpose.Home, go + Rng.Range(3000f, 6000f) + p.CommuteEst * 0.5);
        return true;
    }

    Building Pick(Vector2 from, Person p, bool dark, bool weekend)
    {
        Building best = null; float bestScore = float.MaxValue;
        foreach (var b in Facilities)
        {
            var info = ServiceInfo.Get(b.Service);
            if (_booked.GetValueOrDefault(b.Id) >= info.Capacity) continue;
            if (b.Service == ServiceType.PlayingFields && (dark || p.Age > 60)) continue;
            float d = Vector2.Distance(from, b.Centre);
            if (d > 3000) continue;
            float pref = b.Service switch
            {
                ServiceType.LeisureCentre => p.Age > 55 ? -300 : -100,
                ServiceType.PlayingFields => p.Age < 40 && weekend ? -250 : 0,
                _ => dark ? 600 : 0,   // a run in the park, by daylight
            };
            float score = d + pref + Rng.Range(0f, 400f);
            if (score < bestScore) { bestScore = score; best = b; }
        }
        return best;
    }

    /// <summary>Someone has arrived somewhere for leisure: if it's a sport facility, they've had a session.</summary>
    public bool OnArrived(Person p, Building b)
    {
        if (!b.IsService || !IsSport(b.Service)) return false;
        int day = _c.Clock.Day;
        VisitsToday++; VisitsTotal++;
        p.LastSport = day;
        if (p.SportVisits < 250) p.SportVisits++;
        p.Health = Math.Min(100, p.Health + 0.5f);
        if (b.Service == ServiceType.LeisureCentre)
        {
            bool concession = p.Age < 17 || p.Retired;
            double fee = concession ? (_c.Policies.On(Economy.PolicyId.FreeSwimming) ? 0 : LeisureFee * 0.5) : LeisureFee;
            _c.Council.TakeLeisure(fee);
            FeesMonth += fee;
        }
        _c.Services.State(b).Served++;
        return true;
    }

    /// <summary>Health target bonus for people who exercise.</summary>
    public float HealthBonus(Person p, int day) => day - p.LastSport <= 14 ? 4f : 0f;

    /// <summary>Mood from sport and green space near home.</summary>
    public float Mood(Person p, Building home, int day)
    {
        float m = day - p.LastSport <= 10 ? 3f : 0f;
        if (home != null && home.Id < _near.Length && _near[home.Id]) m += 2f;
        return m;
    }

    /// <summary>Weekly: which homes have a park, pitch or leisure centre within reach.</summary>
    public void Coverage()
    {
        var zm = _c.Zones;
        var fac = Facilities.ToList();
        int key = zm.Version * 31 + fac.Count;
        if (key == _nearKey && _near.Length == zm.Buildings.Count) return;
        _nearKey = key;
        _near = new bool[zm.Buildings.Count];
        if (fac.Count == 0) return;
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.Homes == 0) continue;
            foreach (var f in fac)
            {
                float reach = f.Service == ServiceType.Park ? 700 : 1100;
                if (Vector2.DistanceSquared(f.Centre, b.Centre) < reach * reach) { _near[b.Id] = true; break; }
            }
        }
    }

    public bool NearHome(Building home) => home != null && home.Id < _near.Length && _near[home.Id];

    // ---------------------------------------------------------------- clubs

    static readonly string[] FootballNames = { "{0} Rovers", "{0} Athletic", "{0} Albion", "{0} United", "{0} Wanderers", "{0} Celtic", "Real {0}", "AFC {0}", "{0} Dynamo", "{0} Corinthians" };
    static readonly string[] Pubs = { "Red Lion", "Black Horse", "Mill Inn", "Weavers Arms", "Rose & Crown", "Navigation" };

    /// <summary>Sundays: regulars form clubs; the Sunday league plays.</summary>
    public void Weekly(int day)
    {
        Coverage();
        var season = Weather.SeasonOf(GameClock.Epoch.AddDays(day));
        foreach (var f in Facilities.ToList())
        {
            var kinds = f.Service switch
            {
                ServiceType.PlayingFields => season == Season.Summer ? new[] { ClubKind.Football, ClubKind.Cricket } : new[] { ClubKind.Football },
                ServiceType.Park => new[] { ClubKind.Running },
                _ => new[] { ClubKind.Swimming },
            };
            foreach (var kind in kinds) GrowClub(f, kind, day);
        }
        foreach (var cl in Clubs) cl.Members.RemoveAll(m => !_c.Pop.Persons[m].Alive);
        Clubs.RemoveAll(cl => cl.Members.Count < 6 || !_c.Zones.Buildings[cl.Home].Alive);
        PlaySundayLeague(day, season);
    }

    void GrowClub(Building f, ClubKind kind, int day)
    {
        int cap = kind switch { ClubKind.Football => 3, ClubKind.Cricket => 1, _ => 1 };
        var mine = Clubs.Where(c => c.Home == f.Id && c.Kind == kind).ToList();
        var inClubs = new HashSet<int>(Clubs.SelectMany(c => c.Members));
        // regulars who live within reach and fit the club
        var keen = new List<int>();
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive || p.SportVisits < 3 || inClubs.Contains(p.Id)) continue;
            if (kind is ClubKind.Football or ClubKind.Cricket && (p.Age < 16 || p.Age > 50)) continue;
            var hh = _c.Pop.Households[p.Household];
            if (hh.Home < 0 || Vector2.Distance(_c.Zones.Buildings[hh.Home].Centre, f.Centre) > 2500) continue;
            keen.Add(p.Id);
            if (keen.Count > 400) break;
        }
        foreach (var cl in mine)
        {
            int room = (kind == ClubKind.Football ? 26 : 60) - cl.Members.Count;
            for (int i = 0; i < room && keen.Count > 0; i++) { cl.Members.Add(keen[^1]); _c.Pop.Persons[keen[^1]].Log(day, $"Joined {cl.Name}"); keen.RemoveAt(keen.Count - 1); }
        }
        if (mine.Count >= cap || keen.Count < (kind == ClubKind.Football ? 16 : 12)) return;
        string place = _c.StreetName(f.Seg).Split(' ')[0];
        string name = kind switch
        {
            ClubKind.Football => mine.Count == 0 ? string.Format(FootballNames[Rng.Next(FootballNames.Length)], place) : $"{Pubs[Rng.Next(Pubs.Length)]} FC",
            ClubKind.Cricket => $"{place} Cricket Club",
            ClubKind.Running => $"{place} Harriers",
            _ => $"Millbrook {place} Swimming Club",
        };
        if (Clubs.Any(c => c.Name == name)) name += $" {(char)('A' + mine.Count)}";
        var club = new Club { Id = Clubs.Count == 0 ? 1 : Clubs.Max(c => c.Id) + 1, Name = name, Kind = kind, Home = f.Id, Founded = day };
        foreach (var m in keen.Take(kind == ClubKind.Football ? 22 : 40)) { club.Members.Add(m); _c.Pop.Persons[m].Log(day, $"Founder member of {name}"); }
        Clubs.Add(club);
        _c.News($"New club: {name} formed at {_c.Describe(_c.Zones.Buildings[f.Id])} with {club.Members.Count} members");
    }

    void PlaySundayLeague(int day, Season season)
    {
        var teams = Clubs.Where(c => c.Kind == ClubKind.Football).OrderBy(_ => Rng.Next(1000)).ToList();
        if (teams.Count < 2 || season == Season.Summer) { LastRoundUp = ""; return; }
        var lines = new List<string>();
        for (int i = 0; i + 1 < teams.Count; i += 2)
        {
            var a = teams[i]; var b = teams[i + 1];
            int ga = Poisson(1.5), gb = Poisson(1.3);
            a.Played++; b.Played++;
            if (ga > gb) { a.Won++; b.Lost++; } else if (gb > ga) { b.Won++; a.Lost++; } else { a.Drawn++; b.Drawn++; }
            lines.Add($"{a.Name} {ga}–{gb} {b.Name}");
        }
        LastRoundUp = "Sunday league: " + string.Join("; ", lines);
    }

    int Poisson(double lambda)
    {
        double l = Math.Exp(-lambda), p = 1; int k = 0;
        do { k++; p *= Rng.NextDouble(); } while (p > l && k < 12);
        return k - 1;
    }

    /// <summary>Month end: the regulars count starts again.</summary>
    public void Monthly()
    {
        foreach (var p in _c.Pop.Persons) if (p.Alive) p.SportVisits = (byte)(p.SportVisits / 2);
        FeesMonth = 0;
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(Rng.State); w.Write(VisitsTotal); w.Write(LastRoundUp ?? "");
        w.Write(Clubs.Count);
        foreach (var c in Clubs)
        {
            w.Write(c.Id); w.Write(c.Name); w.Write((byte)c.Kind); w.Write(c.Home); w.Write(c.Founded);
            w.Write(c.Played); w.Write(c.Won); w.Write(c.Drawn); w.Write(c.Lost);
            w.Write(c.Members.Count); foreach (var m in c.Members) w.Write(m);
        }
    }

    internal void Read(BinaryReader r)
    {
        Rng.State = r.ReadUInt64(); VisitsTotal = r.ReadInt64(); LastRoundUp = r.ReadString();
        int n = r.ReadInt32();
        Clubs.Clear();
        for (int i = 0; i < n; i++)
        {
            var c = new Club { Id = r.ReadInt32(), Name = r.ReadString(), Kind = (ClubKind)r.ReadByte(), Home = r.ReadInt32(), Founded = r.ReadInt32() };
            c.Played = r.ReadInt32(); c.Won = r.ReadInt32(); c.Drawn = r.ReadInt32(); c.Lost = r.ReadInt32();
            int m = r.ReadInt32(); for (int k = 0; k < m; k++) c.Members.Add(r.ReadInt32());
            Clubs.Add(c);
        }
        Any = Facilities.Any();
    }
}
