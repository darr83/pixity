using System.Numerics;
using Millbrook.People;
using Millbrook.Zoning;

namespace Millbrook.Services;

/// <summary>
/// The rest of a life: retiring, grown-up children leaving home, couples moving in together,
/// and how happy everyone is. Happiness feeds back into who moves to (or leaves) the city.
/// </summary>
public sealed class Life
{
    readonly City _c;
    public int Retirements, LeftHome, CouplesFormed;
    public float AvgHappiness = 65;

    public Life(City c) { _c = c; }

    public void Daily(int day)
    {
        var pop = _c.Pop;
        foreach (var p in pop.Persons)
        {
            if (!p.Alive) continue;
            if (p.Age >= 67 && (p.Job >= 0 || p.WorksOutside) && _c.Rng.Chance(0.01))
            {
                pop.Fire(p, JobLoss.Retired); p.WorksOutside = false; p.Wage = 0; Retirements++;
                p.Log(day, "Retired");
            }
        }
        if (day % 30 == 10) Monthly(day);
        if (day % 7 == 3) Happiness();
    }

    void Monthly(int day)
    {
        var pop = _c.Pop;
        var rng = _c.Rng;
        var vacant = _c.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built && b.VacantHomes > 0 && !b.IsService && b.Tenure == Tenure.Private).ToList();
        // grown-up children with a job move out
        foreach (var p in pop.Persons.ToList())
        {
            if (!p.Alive || !p.Available || p.Age < 19 || p.Age > 40 || !p.Employed) continue;
            var hh = pop.Households[p.Household];
            bool withParents = hh.Members.Any(m => pop.Persons[m].Alive && pop.Persons[m].Age >= p.Age + 16);
            if (!withParents || !rng.Chance(0.12)) continue;
            if (vacant.Count == 0) { if (rng.Chance(0.04)) { p.Log(day, "Moved away from Millbrook to find a place of their own"); pop.PersonLeaves(p); } continue; }
            // a place they can afford on their own pay (council homes go through the waiting list)
            Building home = null;
            for (int t = 0; t < 12 && home == null; t++)
            {
                var c = vacant[rng.Next(vacant.Count)];
                if (c.VacantHomes > 0 && _c.Housing.RentOf(c) < p.Wage * 0.8f * 0.42f) home = c;
            }
            if (home == null)
            {
                // nothing they can afford here: some move away for work or a cheaper place
                if (rng.Chance(0.04)) { p.Log(day, "Moved away from Millbrook to find a place of their own"); pop.PersonLeaves(p); }
                continue;
            }
            pop.NewHomeFor(p, home);
            LeftHome++;
            p.Log(day, $"Moved into their own place at {_c.Describe(home)}");
            if (home.VacantHomes == 0) vacant.Remove(home);
        }
        // singles meet someone and move in together
        var singles = pop.Persons.Where(p => p.Alive && p.Available && p.Age >= 20 && p.Age <= 55 &&
            pop.Households[p.Household].Members.Count(m => pop.Persons[m].Alive && pop.Persons[m].IsAdult) == 1).ToList();
        foreach (var p in singles)
        {
            if (!p.Alive || !rng.Chance(0.008)) continue;
            var cand = singles.Where(o => o.Id != p.Id && o.Alive && o.Household != p.Household && Math.Abs(o.Age - p.Age) <= 7 &&
                                          (o.Female != p.Female || rng.Chance(0.05))).Take(40).ToList();
            if (cand.Count == 0) continue;
            var o = cand[rng.Next(cand.Count)];
            var a = pop.Households[p.Household]; var b = pop.Households[o.Household];
            if (!a.Alive || !b.Alive || a.Home < 0 || b.Home < 0) continue;
            // the smaller household moves into the bigger one's home
            var (mover, host) = a.Members.Count <= b.Members.Count ? (a, b) : (b, a);
            foreach (var m in mover.Members.ToList())
            {
                var q = pop.Persons[m];
                if (q.Alive) pop.JoinHousehold(q, host);
            }
            CouplesFormed++;
            p.Log(day, $"Moved in with {o.Name}"); o.Log(day, $"Moved in with {p.Name}");
        }
    }

    /// <summary>Weekly: everyone's happiness from health, work, school, services, safety and loss.</summary>
    void Happiness()
    {
        int day = _c.Clock.Day;
        var pop = _c.Pop;
        var zm = _c.Zones;
        double tax = _c.Council.TaxRate;
        double sum = 0; int n = 0;
        foreach (var p in pop.Persons)
        {
            if (!p.Alive || p.AwayUntil >= 0) continue;
            var hh = pop.Households[p.Household];
            var home = hh.Home >= 0 ? zm.Buildings[hh.Home] : null;
            float h = 56 + (p.Health - 60) * 0.25f;
            if (p.IsWorkingAge && p.School < 0 && p.RetrainUntil < 0) h += p.Employed ? 8 : -12;
            if (hh.Debt > 2000) h -= Math.Min(14, 4 + hh.Debt / 1500f);
            if (hh.Tenure == HouseTenure.Homeless) h -= 25; else if (hh.Tenure == HouseTenure.Temporary) h -= 12;
            if (home != null && !home.IsService && hh.Members.Count > Economy.Housing.Sleeps(home)) h -= 6;
            if (p.InPrison) h -= 20;
            if (hh.Members.Any(m => m != p.Id && pop.Persons[m].Alive && pop.Persons[m].InPrison)) h -= 8;
            if (Education.StageFor(p.Age) != null && p.Age < 16) h += p.School >= 0 ? 4 : -8;
            h += p.Gp >= 0 ? 3 : -4;
            if (home != null)
            {
                if (!home.Powered) h -= 15;
                if (!home.Watered) h -= 20;
                if (home.Waste > 12) h -= 8;
            }
            if (p.CrimeVictimDays > 0) h -= 15;
            if (p.GriefDays > 0) h -= 18;
            if (p.Job >= 0 && p.CommuteEst > 1500) h -= (p.CommuteEst - 1500) / 120f;
            h -= (float)(tax - 1) * 15;
            if (p.Activity == Activity.CareHome) h -= 3;
            h += _c.Weather.Mood + _c.Sport.Mood(p, home, day) + _c.Events.Mood(p, home, day) + _c.Football.MoodFor(p);
            p.Happiness = Math.Clamp(p.Happiness * 0.5f + Math.Clamp(h, 0, 100) * 0.5f, 0, 100);
            sum += p.Happiness; n++;
        }
        AvgHappiness = n > 0 ? (float)(sum / n) : 65;
    }
}
