using System.Numerics;
using Millbrook.Economy;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Society;

public enum CrimeType : byte { Burglary, Theft, Shoplifting, Assault, Vandalism, VehicleCrime }
public enum CaseStage : byte { Reported, Investigating, AwaitingTrial, Sentenced, Acquitted, Unsolved, NoFurtherAction, Dropped }
public enum Sentence : byte { None, Fine, CommunityService, Probation, Prison }

/// <summary>One recorded crime and everything that happened to it, from the 999 call to the sentence.</summary>
public sealed class Case
{
    public int Id;
    public CrimeType Type;
    public int Day;
    public double Time;
    public int Place = -1;          // building
    public int Victim = -1, VictimBusiness = -1;
    public string VictimName = "", SuspectName = "";
    public int Suspect = -1;
    public float Value;
    public bool Serious, Cctv, Witness;
    public CaseStage Stage;
    public float ResponseMin = -1;  // police arrival, minutes (-1: nobody came)
    public int ChargedDay = -1, ClosedDay = -1;
    public bool Crown;
    public Sentence Sentence;
    public int SentenceDays;
    public float Fine;
    public string Outcome = "Reported";
    public bool Open => Stage is CaseStage.Reported or CaseStage.Investigating or CaseStage.AwaitingTrial;

    public static string TypeName(CrimeType t) => t switch
    {
        CrimeType.Burglary => "Burglary", CrimeType.Theft => "Theft", CrimeType.Shoplifting => "Shoplifting",
        CrimeType.Assault => "Assault", CrimeType.Vandalism => "Vandalism", _ => "Vehicle crime",
    };
}

/// <summary>
/// Crime and justice (detailed, never graphic). Each crime has a type, place, time, victim, value and a
/// suspect: someone with motive (debt, no job, no home, unhappiness, a record) and the opportunity.
/// Police respond to burglaries and assaults; detectives work a caseload, helped by CCTV, witnesses and a
/// quick response. Solved cases go to the magistrates' or crown court, each with a daily capacity; the
/// sentence is a fine, community service, probation or prison. A record makes finding work harder,
/// which can lead to reoffending unless rehabilitation and probation are funded.
/// </summary>
public sealed class Justice
{
    readonly City _c;
    public readonly List<Case> Cases = new();
    readonly Dictionary<int, Case> _byId = new();
    int _next = 1;
    public const int TimerCrime = 30;
    public int Recorded, Solved, Convicted, Unsolved, Dropped, Reoffences, Released;
    public int RecordedMonth, SolvedMonth;
    public readonly int[] ByTypeMonth = new int[6];
    public int BacklogMagistrates, BacklogCrown, Prisoners, OutOfTown, OnProbation, Detectives;
    public float Confidence = 60;
    public double CrimeRate = 0;    // per 1,000 residents per year (last 90 days)

    // spatial lookup of homes
    const float Cell = 256;
    readonly int _n;
    readonly List<int>[] _homes;
    int _homesVersion = -1;

    public Justice(City c)
    {
        _c = c;
        _n = (int)MathF.Ceiling(c.Terrain.Size / Cell);
        _homes = new List<int>[_n * _n];
        c.Services.Timer += OnTimer;
    }

    public Case Get(int id) => _byId.TryGetValue(id, out var k) ? k : null;
    public IEnumerable<Case> OpenCases => Cases.Where(k => k.Open);

    // ---------------------------------------------------------------- who offends

    float AgeFactor(int age) => age < 14 ? 0 : age < 18 ? 0.9f : age < 26 ? 1f : age < 36 ? 0.7f : age < 51 ? 0.4f : age < 66 ? 0.15f : 0;

    /// <summary>Motive: debt, no job, no home, unhappiness, a record, a hot head. 1 = an ordinary person.</summary>
    // per-day caches (looking up every police station and camera for every person is slow)
    bool _probation, _rehab, _foodBanks, _hood;
    List<Building> _cams = new(), _police = new();
    readonly Dictionary<int, float> _homeRisk = new();
    int _cacheDay = -1;

    void Cache()
    {
        if (_cacheDay == _c.Clock.Day) return;
        _cacheDay = _c.Clock.Day;
        _probation = _c.Services.Built(ServiceType.ProbationOffice).Any();
        _rehab = _c.Policies.On(PolicyId.Rehabilitation);
        _foodBanks = _c.Policies.On(PolicyId.FoodBankGrants) && _c.Services.Built(ServiceType.FoodBank).Any();
        _hood = _c.Policies.On(PolicyId.NeighbourhoodPolicing);
        _cams = _c.Services.Built(ServiceType.CctvCamera).ToList();
        _police = _c.Services.Built(ServiceType.PoliceStation).ToList();
        _homeRisk.Clear();
    }

    public float Motive(Person p)
    {
        Cache();
        var hh = _c.Pop.Households[p.Household];
        float m = 1;
        if (hh.Debt > 1500) m += 2.5f;
        if (p.IsWorkingAge && !p.Employed && p.School < 0) m += 2;
        if (hh.Homeless) m += hh.Tenure == HouseTenure.Homeless ? 4 : 2;
        if (p.Happiness < 35) m += 1.5f;
        if (p.Record > 0)
        {
            float re = 2.5f + p.Record * 0.8f;
            if (p.ProbationUntil >= 0) re *= _probation ? 0.5f : 0.8f;
            if (_rehab) re *= 0.45f;
            m += re;
        }
        if ((p.Traits & 0xC0) == 0) m *= 1.8f;
        if (hh.Debt > 500 && _foodBanks) m *= 0.9f;
        return m * AgeFactor(p.Age) * (p.Female ? 0.45f : 1f);
    }

    public float CctvAt(Vector2 p)
    {
        Cache();
        foreach (var b in _cams)
            if (Vector2.DistanceSquared(b.Centre, p) < 160 * 160) return 1;
        return 0;
    }

    float PoliceCover(Vector2 p)
    {
        Cache();
        float c = 0;
        foreach (var s in _police)
            c = MathF.Max(c, Math.Clamp(1.6f - Vector2.Distance(s.Centre, p) / 1500f, 0, 1) * _c.Services.Quality(s));
        c = MathF.Min(1, c);
        if (_hood && c > 0) c = MathF.Min(1, c + 0.25f);
        return c;
    }

    void IndexHomes()
    {
        if (_homesVersion == _c.Zones.Version) return;
        _homesVersion = _c.Zones.Version;
        foreach (var l in _homes) l?.Clear();
        foreach (var b in _c.Zones.Buildings)
        {
            if (!b.Alive || b.Homes == 0 || b.State != BuildState.Built) continue;
            int cx = Math.Clamp((int)(b.Centre.X / Cell), 0, _n - 1), cy = Math.Clamp((int)(b.Centre.Y / Cell), 0, _n - 1);
            (_homes[cy * _n + cx] ??= new List<int>()).Add(b.Id);
        }
    }

    Building HomeNear(Vector2 p, int avoid)
    {
        int cx = Math.Clamp((int)(p.X / Cell), 0, _n - 1), cy = Math.Clamp((int)(p.Y / Cell), 0, _n - 1);
        for (int t = 0; t < 12; t++)
        {
            int x = cx + _c.Rng.Range(-5, 6), y = cy + _c.Rng.Range(-5, 6);
            if (x < 0 || y < 0 || x >= _n || y >= _n) continue;
            var list = _homes[y * _n + x];
            if (list == null || list.Count == 0) continue;
            var b = _c.Zones.Buildings[list[_c.Rng.Next(list.Count)]];
            if (b.Id == avoid || b.Households.Count == 0 || b.IsService) continue;
            // burglars prefer better-off streets
            if (_c.Rng.Chance(0.35 + 0.3 * Math.Min(1.5, b.LandValue))) return b;
        }
        return null;
    }

    Person AdultIn(Building b)
    {
        if (b == null || b.Households.Count == 0) return null;
        var hh = _c.Pop.Households[b.Households[_c.Rng.Next(b.Households.Count)]];
        foreach (var m in hh.Members) { var q = _c.Pop.Persons[m]; if (q.Alive && q.IsAdult && q.Available) return q; }
        return null;
    }

    // ---------------------------------------------------------------- daily

    public void Daily(int day)
    {
        Cache();
        var pop = _c.Pop;
        var rng = _c.Rng;
        IndexHomes();
        double dayStart = day * 86400.0;
        bool late = _c.Policies.On(PolicyId.LateNightLicensing);
        var dow = Core.GameClock.Epoch.AddDays(day).DayOfWeek;
        bool weekendNight = dow is DayOfWeek.Friday or DayOfWeek.Saturday;
        const double baseRate = 0.0005;

        foreach (var p in pop.Persons)
        {
            if (!p.Alive) continue;
            p.SinceOffence += 1;
            if (p.Age < 14 || p.Age > 65 || !p.Available || p.InPrison) continue;
            var hh = pop.Households[p.Household];
            if (hh.Home < 0) continue;
            var home = _c.Zones.Buildings[hh.Home];
            float motive = Motive(p);
            if (motive <= 0) continue;
            if (!_homeRisk.TryGetValue(home.Id, out float risk))
                _homeRisk[home.Id] = risk = (1 - 0.45f * PoliceCover(home.Centre)) * (1 - 0.25f * CctvAt(home.Centre));
            double chance = baseRate * motive * risk;
            if (!rng.Chance(chance)) continue;
            Commit(p, hh, home, day, dayStart, late, weekendNight);
        }
        Investigate(day);
        Courts(day);
        Releases(day);
        CommunityService(day);
        if (Cases.Count > 4000)
        {
            int cut = 0;
            for (int i = 0; i < Cases.Count && Cases.Count - cut > 3000; i++)
                if (!Cases[i].Open && day - Cases[i].ClosedDay > 60) { _byId.Remove(Cases[i].Id); Cases[i] = null; cut++; }
            Cases.RemoveAll(k => k == null);
        }
    }

    void Commit(Person p, Household hh, Building home, int day, double dayStart, bool late, bool weekendNight)
    {
        var rng = _c.Rng;
        bool needy = hh.Debt > 1500 || !p.Employed && p.IsWorkingAge || hh.Homeless;
        bool young = p.Age < 26;
        int r = rng.Next(100);
        CrimeType type;
        if (needy) type = r < 34 ? CrimeType.Shoplifting : r < 60 ? CrimeType.Burglary : r < 74 ? CrimeType.VehicleCrime : r < 90 ? CrimeType.Theft : CrimeType.Assault;
        else if (young) type = r < 26 ? CrimeType.Vandalism : r < 46 ? CrimeType.Assault : r < 64 ? CrimeType.Shoplifting : r < 78 ? CrimeType.Theft : r < 90 ? CrimeType.Burglary : CrimeType.VehicleCrime;
        else type = r < 35 ? CrimeType.Assault : r < 60 ? CrimeType.Theft : r < 80 ? CrimeType.Vandalism : CrimeType.Shoplifting;
        if (type == CrimeType.Assault && !weekendNight && !late && rng.Chance(0.35)) type = CrimeType.Vandalism;

        var k = new Case { Id = _next++, Type = type, Day = day, Suspect = p.Id, SuspectName = p.Name };
        double hour = rng.Range(8f, 22f);
        Building place = null;
        switch (type)
        {
            case CrimeType.Burglary:
            {
                place = HomeNear(home.Centre, home.Id);
                var v = AdultIn(place);
                if (v != null) { k.Victim = v.Id; k.VictimName = v.Name; }
                k.Value = rng.Range(300f, 3200f);
                k.Serious = k.Value > 1200 || rng.Chance(0.3);
                hour = rng.Chance(0.6) ? rng.Range(10f, 17f) : rng.Range(22f, 28f);
                break;
            }
            case CrimeType.Shoplifting:
            {
                place = _c.Market.PickShop(home.Centre, false);
                var x = _c.Market.Of(place);
                if (x != null) { k.VictimBusiness = x.Id; k.VictimName = x.Name; x.Stock = MathF.Max(0, x.Stock - 0.6f); }
                k.Value = rng.Range(15f, 160f);
                hour = rng.Range(9f, 18f);
                break;
            }
            case CrimeType.Theft:
            {
                place = rng.Chance(0.5) ? _c.Market.PickShop(home.Centre, false) : HomeNear(home.Centre, home.Id);
                var v = AdultIn(HomeNear(place?.Centre ?? home.Centre, -1));
                if (v != null) { k.Victim = v.Id; k.VictimName = v.Name; }
                k.Value = rng.Range(40f, 650f);
                break;
            }
            case CrimeType.VehicleCrime:
            {
                place = HomeNear(home.Centre, home.Id);
                var v = AdultIn(place);
                if (v != null) { k.Victim = v.Id; k.VictimName = v.Name; }
                k.Value = rng.Chance(0.2) ? rng.Range(3000f, 9000f) : rng.Range(150f, 900f);
                k.Serious = k.Value > 3000;
                hour = rng.Range(20f, 29f);
                break;
            }
            case CrimeType.Assault:
            {
                place = _c.Market.PickShop(home.Centre, true) ?? _c.Market.PickShop(home.Centre, false) ?? home;
                var v = AdultIn(HomeNear(place.Centre, -1));
                if (v != null) { k.Victim = v.Id; k.VictimName = v.Name; }
                k.Serious = rng.Chance(0.3);
                hour = rng.Range(20f, 26f);
                break;
            }
            default: // vandalism
            {
                var near = _c.Zones.BuildingAt(home.Centre + new Vector2(rng.Range(-400f, 400f), rng.Range(-400f, 400f)));
                place = near >= 0 ? _c.Zones.Buildings[near] : null;
                if (place == null || !place.Alive || place.State != BuildState.Built) place = HomeNear(home.Centre, -1);
                k.Value = rng.Range(80f, 1500f);
                hour = rng.Range(18f, 27f);
                var x = _c.Market.Of(place);
                if (x != null) { k.VictimBusiness = x.Id; k.VictimName = x.Name; x.Revenue -= k.Value; }
                else if (place != null && place.IsService) { k.VictimName = _c.Describe(place); _c.Council.SpendOnService(k.Value); }
                else { var v = AdultIn(place); if (v != null) { k.Victim = v.Id; k.VictimName = v.Name; } }
                if (place != null) place.Waste += 3;
                break;
            }
        }
        if (place == null) { _next--; return; }
        k.Place = place.Id;
        k.Time = dayStart + hour * 3600;
        k.Cctv = CctvAt(place.Centre) > 0;
        k.Witness = _c.Rng.Chance(0.25 + (hour is > 9 and < 18 ? 0.15 : 0) + (_c.Policies.On(PolicyId.NeighbourhoodPolicing) ? 0.15 : 0));
        if (k.Victim == k.Suspect) { k.Victim = -1; k.VictimName = ""; }
        Cases.Add(k); _byId[k.Id] = k;
        p.SinceOffence = 0;
        if (p.Record > 0) Reoffences++;
        _c.Services.At(k.Time, TimerCrime, k.Id);
    }

    /// <summary>The crime happens (at its time of day): victims are told, police are called for the serious ones.</summary>
    void OnTimer(int kind, int a, int b)
    {
        if (kind != TimerCrime) return;
        var k = Get(a);
        if (k == null) return;
        int day = _c.Clock.Day;
        Recorded++; RecordedMonth++; ByTypeMonth[(int)k.Type]++;
        string what = Case.TypeName(k.Type).ToLower();
        if (k.Victim >= 0)
        {
            var v = _c.Pop.Persons[k.Victim];
            if (v.Alive)
            {
                v.CrimeVictimDays = _c.Policies.On(PolicyId.VictimSupport) ? 15 : 30;
                v.Log(day, k.Type switch
                {
                    CrimeType.Burglary => "Home was burgled", CrimeType.Assault => "Was assaulted",
                    CrimeType.VehicleCrime => "Car was broken into", CrimeType.Vandalism => "Property was vandalised", _ => "Had something stolen",
                });
                if (k.Type == CrimeType.Assault) v.Health = MathF.Max(10, v.Health - (k.Serious ? 18 : 6));
                if (k.Type is CrimeType.Burglary or CrimeType.Assault)
                {
                    var hh = _c.Pop.Households[v.Household];
                    double leave = (_c.Policies.On(PolicyId.VictimSupport) ? 0.02 : 0.05) * (v.Happiness < 45 ? 2 : 1);
                    if (!hh.Homeless && _c.Rng.Chance(leave))
                    {
                        foreach (var m in hh.Members) _c.Pop.Persons[m].Log(day, $"Moved away after a {what}");
                        _c.Pop.MoveOut(hh);
                    }
                }
            }
        }
        k.Outcome = "Under investigation";
        k.Stage = CaseStage.Investigating;
        if (k.Type is CrimeType.Burglary or CrimeType.Assault || k.Type == CrimeType.VehicleCrime && k.Serious)
        {
            var inc = _c.Emergency.ReportCrime(k.Place, k.Id);
            if (inc != null) k.Outcome = "999 call: police on the way";
        }
    }

    /// <summary>Police reached the scene (from the 999 call): a quick response can catch them in the act.</summary>
    public string OnPoliceArrived(int caseId, double responseSeconds)
    {
        var k = Get(caseId);
        if (k == null) return "Report taken";
        k.ResponseMin = (float)(responseSeconds / 60);
        if (responseSeconds < 480 && _c.Rng.Chance(0.28)) { Solve(k, "caught at the scene"); return "Suspect arrested at the scene"; }
        if (k.Stage == CaseStage.Investigating) k.Outcome = $"Police attended after {k.ResponseMin:F0} min; under investigation";
        return "Report taken; detectives assigned";
    }

    void Investigate(int day)
    {
        var sv = _c.Services;
        float det = 0;
        foreach (var st in sv.Built(ServiceType.PoliceStation)) det += 10 * sv.Quality(st);
        if (_c.Policies.On(PolicyId.NeighbourhoodPolicing)) det *= 1.2f;
        Detectives = (int)det;
        int open = 0;
        foreach (var k in Cases) if (k.Stage is CaseStage.Reported or CaseStage.Investigating) open++;
        int capacity = (int)(det * 3);
        float overload = open > capacity && capacity > 0 ? MathF.Max(0.35f, capacity / (float)open) : 1;
        int worked = 0;
        foreach (var k in Cases)
        {
            if (k.Stage != CaseStage.Investigating) continue;
            int age = day - k.Day;
            if (age > 60 || det == 0 && age > 30) { k.Stage = CaseStage.Unsolved; k.Outcome = det == 0 ? "Unsolved: no police to investigate" : "Unsolved: no leads"; k.ClosedDay = day; Unsolved++; continue; }
            if (det == 0 || worked++ >= capacity) continue;
            float pr = k.Type switch { CrimeType.Assault => 0.009f, CrimeType.Shoplifting => 0.008f, CrimeType.Burglary => 0.0045f, _ => 0.0035f };
            if (k.ResponseMin >= 0) pr *= k.ResponseMin < 8 ? 1.4f : k.ResponseMin < 15 ? 1.1f : 0.8f;
            if (k.Cctv) pr *= 1.8f;
            if (k.Witness) pr *= 1.5f;
            pr *= overload * (float)Math.Clamp(_c.Council.Budget[(int)ServiceCategory.Emergency], 0.6, 1.3);
            if (_c.Rng.Chance(pr)) Solve(k, k.Cctv ? "identified on CCTV" : k.Witness ? "named by a witness" : "detectives found them");
        }
    }

    void Solve(Case k, string how)
    {
        int day = _c.Clock.Day;
        Solved++; SolvedMonth++;
        _c.Emergency.CrimesSolved++;
        var p = k.Suspect >= 0 ? _c.Pop.Persons[k.Suspect] : null;
        if (p == null || !p.Alive) { k.Stage = CaseStage.NoFurtherAction; k.Outcome = "Solved; suspect no longer in Millbrook"; k.ClosedDay = day; return; }
        p.Log(day, $"Arrested for {Case.TypeName(k.Type).ToLower()}");
        if (!_c.Rng.Chance(0.82)) { k.Stage = CaseStage.NoFurtherAction; k.Outcome = $"Suspect arrested ({how}); no further action"; k.ClosedDay = day; return; }
        k.Stage = CaseStage.AwaitingTrial;
        k.ChargedDay = day;
        k.Crown = k.Serious && k.Type is CrimeType.Burglary or CrimeType.Assault or CrimeType.VehicleCrime;
        k.Outcome = $"Charged ({how}); awaiting the {(k.Crown ? "crown" : "magistrates'")} court";
    }

    void Courts(int day)
    {
        var sv = _c.Services;
        int mag = 0, crown = 0;
        foreach (var b in sv.Built(ServiceType.MagistratesCourt)) mag += (int)MathF.Round(ServiceInfo.Get(ServiceType.MagistratesCourt).Capacity * sv.Quality(b));
        foreach (var b in sv.Built(ServiceType.CrownCourt)) crown += (int)MathF.Round(ServiceInfo.Get(ServiceType.CrownCourt).Capacity * sv.Quality(b));
        var dow = Core.GameClock.Epoch.AddDays(day).DayOfWeek;
        bool sitting = dow is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        BacklogMagistrates = BacklogCrown = 0;
        foreach (var k in Cases)
        {
            if (k.Stage != CaseStage.AwaitingTrial) continue;
            if (day - k.ChargedDay > 240) { k.Stage = CaseStage.Dropped; k.Outcome = "Case collapsed: waited too long for court"; k.ClosedDay = day; Dropped++; continue; }
            if (sitting && day - k.ChargedDay >= 7)
            {
                if (k.Crown && crown > 0) { crown--; Hear(k, day); continue; }
                if (!k.Crown && mag > 0) { mag--; Hear(k, day); continue; }
            }
            if (k.Crown) BacklogCrown++; else BacklogMagistrates++;
        }
    }

    void Hear(Case k, int day)
    {
        var rng = _c.Rng;
        var p = _c.Pop.Persons[k.Suspect];
        k.ClosedDay = day;
        if (!p.Alive) { k.Stage = CaseStage.Dropped; k.Outcome = "Defendant no longer in Millbrook"; Dropped++; return; }
        if (!rng.Chance(k.Cctv ? 0.9 : k.Witness ? 0.8 : 0.72))
        {
            k.Stage = CaseStage.Acquitted; k.Outcome = "Found not guilty";
            p.Log(day, $"Found not guilty of {Case.TypeName(k.Type).ToLower()}");
            return;
        }
        Convicted++;
        k.Stage = CaseStage.Sentenced;
        int prior = p.Record;
        p.Record = (byte)Math.Min(255, p.Record + 1);
        bool adult = p.Age >= 18;
        Sentence s; int days = 0;
        int r = rng.Next(100);
        switch (k.Type)
        {
            case CrimeType.Burglary:
                if (adult && (k.Serious || prior > 0) && r < 65) { s = Sentence.Prison; days = rng.Range(120, 541); }
                else s = Sentence.Probation;
                break;
            case CrimeType.Assault:
                if (k.Serious && adult && r < 70) { s = Sentence.Prison; days = rng.Range(180, 721); }
                else s = r < 50 ? Sentence.CommunityService : Sentence.Probation;
                break;
            case CrimeType.VehicleCrime:
                s = k.Serious && adult && r < 50 ? Sentence.Prison : r < 50 ? Sentence.Probation : Sentence.CommunityService;
                if (s == Sentence.Prison) days = rng.Range(90, 361);
                break;
            default:
                if (prior >= 2 && adult && r < 20) { s = Sentence.Prison; days = rng.Range(30, 121); }
                else if (prior >= 1 && r < 55) s = Sentence.Probation;
                else s = r < 60 ? Sentence.Fine : Sentence.CommunityService;
                break;
        }
        k.Sentence = s; k.SentenceDays = days;
        string court = k.Crown ? "crown court" : "magistrates' court";
        var hh = _c.Pop.Households[p.Household];
        switch (s)
        {
            case Sentence.Fine:
                k.Fine = rng.Range(100, 1001);
                hh.Debt += k.Fine;
                k.Outcome = $"Fined £{k.Fine:N0}";
                break;
            case Sentence.CommunityService:
                int hours = rng.Range(40, 201);
                p.CommunityHours += hours;
                k.Outcome = $"{hours} hours' community service";
                break;
            case Sentence.Probation:
                int months = rng.Range(6, 25);
                p.ProbationUntil = Math.Max(p.ProbationUntil, day + months * 30);
                k.Outcome = $"{months} months' probation";
                break;
            case Sentence.Prison:
                k.Outcome = $"{(days >= 360 ? $"{days / 360f:0.#} years" : $"{days / 30} months")} in prison";
                Imprison(p, day, days);
                break;
        }
        p.Log(day, $"Convicted of {Case.TypeName(k.Type).ToLower()} at the {court}: {k.Outcome.ToLower()}");
    }

    void Imprison(Person p, int day, int days)
    {
        var prison = _c.Services.Built(ServiceType.Prison)
            .FirstOrDefault(b => _c.Pop.Persons.Count(q => q.Alive && q.Location == b.Id && q.Activity == Activity.Prison) < ServiceInfo.Get(ServiceType.Prison).Capacity);
        if (p.Job >= 0) _c.Pop.Fire(p, JobLoss.Prison);
        p.WorksOutside = false;
        if (p.School >= 0) _c.Education.LeaveSchool(p);
        p.Registered = false;
        p.PrisonUntil = day + days;
        p.Activity = Activity.Prison;
        // away from home either way; without a prison in town they serve the sentence elsewhere
        p.Location = prison?.Id ?? _c.Pop.Households[p.Household].Home;
    }

    void Releases(int day)
    {
        Prisoners = OutOfTown = OnProbation = 0;
        var prisons = new HashSet<int>(_c.Services.Built(ServiceType.Prison).Select(b => b.Id));
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive) continue;
            if (p.ProbationUntil >= 0 && day >= p.ProbationUntil) p.ProbationUntil = -1;
            if (p.ProbationUntil >= 0) OnProbation++;
            if (p.PrisonUntil < 0) continue;
            if (day < p.PrisonUntil)
            {
                if (prisons.Contains(p.Location)) Prisoners++; else OutOfTown++;
                continue;
            }
            p.PrisonUntil = -1;
            Released++;
            var hh = _c.Pop.Households[p.Household];
            if (!hh.Alive) { p.Alive = false; p.GoneDay = day; _c.Pop.AdjustAlive(-1); continue; }
            p.Activity = Activity.Home;
            p.Location = hh.Home;
            p.ProbationUntil = day + 180;
            p.LostJob = JobLoss.Prison;
            p.Log(day, "Released from prison, on licence");
        }
    }

    /// <summary>Saturdays: unpaid work, which tidies the streets near the offender's home.</summary>
    void CommunityService(int day)
    {
        if (Core.GameClock.Epoch.AddDays(day).DayOfWeek != DayOfWeek.Saturday) return;
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive || p.CommunityHours <= 0 || !p.Available) continue;
            p.CommunityHours = Math.Max(0, p.CommunityHours - 8);
            var home = _c.Zones.Buildings[_c.Pop.Households[p.Household].Home];
            foreach (var id in _c.Zones.LotsNear(home.Centre, 120))
            {
                var lot = _c.Zones.Lots[id];
                if (lot.Building >= 0) { var b = _c.Zones.Buildings[lot.Building]; b.Waste = MathF.Max(0, b.Waste - 1.5f); }
            }
        }
    }

    // ---------------------------------------------------------------- monthly and the map

    public void Monthly(int day) => Stats(day, true);

    public void Stats(int day, bool monthEnd)
    {
        int recent = 0, solvedRecent = 0;
        foreach (var k in Cases)
        {
            if (day - k.Day > 90) continue;
            recent++;
            if (k.Stage is CaseStage.AwaitingTrial or CaseStage.Sentenced or CaseStage.Acquitted or CaseStage.NoFurtherAction && k.Suspect >= 0) solvedRecent++;
        }
        int pop = Math.Max(1, _c.Pop.Count);
        CrimeRate = recent / (double)pop * 1000 * 365 / 90;
        float solveRate = recent > 0 ? solvedRecent / (float)recent : 0.3f;
        float target = 45 + (solveRate - 0.25f) * 90 - (BacklogCrown + BacklogMagistrates) / 25f - (float)(CrimeRate - 40) * 0.25f;
        if (!monthEnd) { Releases(day); return; }
        Confidence = Math.Clamp(Confidence * 0.6f + Math.Clamp(target, 0, 100) * 0.4f, 0, 100);
        RecordedMonth = SolvedMonth = 0;
        Array.Clear(ByTypeMonth);
    }

    /// <summary>Crimes per land-value cell over the last 180 days (for land value and the crime overlay).</summary>
    public float[] CrimeGrid(int n, float cell)
    {
        var g = new float[n * n];
        int day = _c.Clock.Day;
        foreach (var k in Cases)
        {
            if (day - k.Day > 180 || k.Place < 0 || k.Time > _c.Clock.Seconds) continue;
            var p = _c.Zones.Buildings[k.Place].Centre;
            int x = Math.Clamp((int)(p.X / cell), 0, n - 1), y = Math.Clamp((int)(p.Y / cell), 0, n - 1);
            g[y * n + x] += 1;
        }
        return g;
    }

    public void AfterLoad()
    {
        _byId.Clear();
        foreach (var k in Cases) _byId[k.Id] = k;
        _next = Cases.Count > 0 ? Cases.Max(k => k.Id) + 1 : 1;
        // crimes scheduled for later today happen at once
        foreach (var k in Cases) if (k.Stage == CaseStage.Reported) _c.Services.At(_c.Clock.Seconds + 60, TimerCrime, k.Id);
    }

    internal void Add(Case k) { Cases.Add(k); _byId[k.Id] = k; }

    /// <summary>For tests and scenarios: records a crime by a given person at a place, happening at 'time'.</summary>
    internal Case Record(Person suspect, CrimeType type, Building place, double time, bool serious, Person victim = null)
    {
        var k = new Case { Id = _next++, Type = type, Day = (int)(time / 86400), Time = time, Place = place.Id, Suspect = suspect.Id, SuspectName = suspect.Name, Serious = serious, Value = 800 };
        if (victim != null) { k.Victim = victim.Id; k.VictimName = victim.Name; }
        Add(k);
        _c.Services.At(time, TimerCrime, k.Id);
        return k;
    }
    internal void ForceSolve(Case k) => Solve(k, "test");
}
