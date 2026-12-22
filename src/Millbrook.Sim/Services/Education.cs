using System.Numerics;
using Millbrook.People;
using Millbrook.Zoning;

namespace Millbrook.Services;

/// <summary>
/// Schools with real places. Children are enrolled at the nearest school with room, build up
/// attainment on every school day, and turn it into qualifications at 16 (GCSEs) and 18 (A-levels).
/// Some go away to university and come back with a degree.
/// </summary>
public sealed class Education
{
    readonly City _c;
    public int Unplaced;
    /// <summary>Older children who go by coach to a school in the next town, because this one is too small to have its own yet.</summary>
    public int OutOfTown;
    /// <summary>The next town takes the older children until Millbrook reaches this size.</summary>
    public const int OutOfTownUntil = 3000;
    public bool SentOutOfTown(ServiceType stage) => stage != ServiceType.PrimarySchool && _c.Pop.Count < OutOfTownUntil && !Schools(stage).Any();
    public int GcsesAwarded, ALevelsAwarded, DegreesAwarded, ToUniversity;

    public Education(City c) { _c = c; c.Pop.Birthday += OnBirthday; }

    public static ServiceType? StageFor(int age) => age switch
    {
        >= 4 and <= 10 => ServiceType.PrimarySchool,
        >= 11 and <= 15 => ServiceType.SecondarySchool,
        16 or 17 => ServiceType.College,
        _ => null,
    };

    /// <summary>Which stage a building teaches (the small community school teaches the same ages as a big secondary).</summary>
    public static ServiceType? Teaches(ServiceType t) => t switch
    {
        ServiceType.PrimarySchool or ServiceType.SecondarySchool or ServiceType.College => t,
        ServiceType.CommunitySchool => ServiceType.SecondarySchool,
        _ => null,
    };
    public static bool IsSchool(ServiceType t) => Teaches(t) != null;

    /// <summary>English-style school year: weekdays except Christmas, Easter, summer and half terms.</summary>
    public bool IsTermDay(int day)
    {
        var d = Core.GameClock.Epoch.AddDays(day);
        if (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
        int m = d.Month, dd = d.Day;
        if (m == 12 && dd >= 20 || m == 1 && dd <= 3) return false;   // Christmas
        if (m == 2 && dd >= 16 && dd <= 20) return false;             // February half term
        if (m == 4 && dd <= 12) return false;                          // Easter
        if (m == 5 && dd >= 26) return false;                          // May half term
        if (m == 7 && dd >= 22 || m == 8 || m == 9 && dd <= 2) return false; // summer
        if (m == 10 && dd >= 26) return false;                         // October half term
        return true;
    }

    public void Daily(int day)
    {
        var zm = _c.Zones;
        var sv = _c.Services;
        bool term = IsTermDay(day);
        Unplaced = 0; OutOfTown = 0;
        bool awayHigh = SentOutOfTown(ServiceType.SecondarySchool), awayCollege = SentOutOfTown(ServiceType.College);
        // rebuild rolls from the people who are actually enrolled
        foreach (var s in sv.States.Values) if (IsSchool(s.Type)) s.Pupils.Clear();
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive || p.School < 0) continue;
            var b = zm.Buildings[p.School];
            if (!b.Alive || Teaches(b.Service) != StageFor(p.Age)) { p.School = -1; continue; }
            sv.State(b).Pupils.Add(p.Id);
        }

        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Available) continue;
            var stage = StageFor(p.Age);
            if (stage == null) continue;
            if (stage == ServiceType.College && p.School < 0 && (p.Job >= 0 || p.Attainment < 30)) continue; // left school at 16
            if (p.School < 0) Enrol(p, stage.Value);
            if (p.School < 0 && (stage == ServiceType.College ? awayCollege : stage == ServiceType.SecondarySchool && awayHigh))
            {
                OutOfTown++;
                if (term) p.Attainment = Math.Min(100, p.Attainment + 0.017f * _c.Rng.Range(0.7f, 1.3f) * (1 - p.Attainment / 160f));
                continue;
            }
            if (p.School < 0) { Unplaced++; if (term) p.Attainment += 0.004f; continue; }
            if (!term || p.Condition is Condition.Serious or Condition.Emergency) continue;
            var school = zm.Buildings[p.School];
            float q = sv.Quality(school);
            var st = sv.State(school);
            float crowd = st.Pupils.Count / (float)Math.Max(1, ServiceInfo.Get(school.Service).Capacity);
            if (crowd > 1) q *= 1 / crowd;
            var hh = _c.Pop.Households[p.Household];
            float parents = 0; int n = 0;
            foreach (var m in hh.Members) { var a = _c.Pop.Persons[m]; if (a.Alive && a.IsAdult) { parents += a.Edu; n++; } }
            float home = 0.8f + 0.1f * (n > 0 ? parents / n : 1);
            float gain = 0.026f * q * home * _c.Rng.Range(0.7f, 1.3f) * (1 - p.Attainment / 160f);
            p.Attainment = Math.Min(100, p.Attainment + gain);
        }

        // inspections
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built || !IsSchool(b.Service)) continue;
            var st = sv.State(b);
            if (st.NextInspection == 0) st.NextInspection = day + 60 + (int)(b.Seed % 120);
            if (day < st.NextInspection) continue;
            st.NextInspection = day + 180;
            float q = sv.Quality(b);
            float crowd = st.Pupils.Count / (float)Math.Max(1, ServiceInfo.Get(b.Service).Capacity);
            if (crowd > 1) q /= crowd;
            st.Score = q;
            st.Rating = q > 1.05f ? "Outstanding" : q > 0.85f ? "Good" : q > 0.65f ? "Requires improvement" : "Inadequate";
            _c.News($"Inspectors rate {_c.Describe(b)} \"{st.Rating}\"");
        }
    }

    /// <summary>Built schools that teach a stage.</summary>
    public IEnumerable<Building> Schools(ServiceType stage) =>
        _c.Zones.Buildings.Where(b => b.Alive && b.IsService && b.State == BuildState.Built && Teaches(b.Service) == stage);

    void Enrol(Person p, ServiceType stage)
    {
        var sv = _c.Services;
        var home = _c.Zones.Buildings[_c.Pop.Households[p.Household].Home].Centre;
        Building best = null; float bd = float.MaxValue;
        foreach (var b in Schools(stage))
        {
            var st = sv.State(b);
            int cap = (int)(ServiceInfo.Get(b.Service).Capacity * Math.Min(1.1f, 0.4f + sv.Staffing(b)));
            if (st.Pupils.Count >= cap) continue;
            float d = Vector2.Distance(home, b.Centre);
            if (d < bd) { bd = d; best = b; }
        }
        if (best == null) return;
        p.School = best.Id;
        sv.State(best).Pupils.Add(p.Id);
        p.Log(_c.Clock.Day, $"Started at {_c.Describe(best)}");
    }

    void OnBirthday(Person p)
    {
        int day = _c.Clock.Day;
        if (p.Age == 16)
        {
            // GCSEs: results from years of attainment
            if (p.School >= 0 || p.Attainment > 0)
            {
                int grades = (int)Math.Clamp(p.Attainment / 11, 0, 9);
                if (p.Attainment >= 35) { p.Edu = Math.Max(p.Edu, (byte)1); GcsesAwarded++; }
                p.Log(day, p.Attainment >= 35 ? $"Passed GCSEs ({grades} good grades)" : "Left school without GCSE passes");
            }
            LeaveSchool(p);
            p.LostJob = People.JobLoss.LeftEducation; p.DaysUnemployed = 0;
        }
        else if (p.Age == 18)
        {
            if (p.School >= 0 && p.Attainment >= 55)
            {
                p.Edu = Math.Max(p.Edu, (byte)2); ALevelsAwarded++;
                p.Log(day, "Passed A-levels");
                if (p.Attainment >= 72 && _c.Rng.Chance(0.45))
                {
                    p.AwayUntil = day + 3 * 365;
                    p.Activity = Activity.Away;
                    ToUniversity++;
                    p.Log(day, "Went away to university");
                }
            }
            LeaveSchool(p);
            p.LostJob = People.JobLoss.LeftEducation; p.DaysUnemployed = 0;
        }
        else if (p.Age == 11 || p.Age == 4) LeaveSchool(p); // move up to the next school
    }

    public void LeaveSchool(Person p)
    {
        if (p.School < 0) return;
        var b = _c.Zones.Buildings[p.School];
        if (_c.Services.States.TryGetValue(b.Id, out var st)) st.Pupils.Remove(p.Id);
        p.School = -1;
    }

    /// <summary>Students coming home from university with a degree.</summary>
    public void Returns(int day)
    {
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive || p.AwayUntil < 0 || day < p.AwayUntil) continue;
            p.AwayUntil = -1;
            p.Edu = 4; DegreesAwarded++;
            var hh = _c.Pop.Households[p.Household];
            p.Activity = Activity.Home; p.Location = hh.Home;
            p.Log(day, "Graduated and came home with a degree");
            p.LostJob = People.JobLoss.LeftEducation; p.DaysUnemployed = 0;
        }
    }
}
