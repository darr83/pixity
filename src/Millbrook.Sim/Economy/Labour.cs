using System.Numerics;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>
/// The labour market. Vacancies go on a job board; job seekers apply to nearby posts that fit their
/// qualifications and employers pick by skill (a criminal record or a long gap counts against you).
/// Job Centre claimants search every day, everyone else about once a week. Wages for each occupation
/// drift with shortages and surpluses; experience brings promotions; people are dismissed, contracts
/// end, and commuters fill posts from outside the city when locals can't.
/// </summary>
public sealed class Labour
{
    readonly City _c;
    public readonly float[] WageIndex = { 1, 1, 1, 1, 1, 1, 1, 1 };
    public readonly int[] Vacancies = new int[8], Staff = new int[8];
    public int Hired, HiredMonth, Applications, Rejections, Dismissals, ContractsEnded, Promotions;
    public int Commuters, OutCommuters;
    public const float MinimumWage = 1450, LivingWage = 1950;

    // job board grid
    const float Cell = 400;
    readonly int _n;
    readonly List<int>[] _grid;

    public Labour(City c)
    {
        _c = c;
        _n = (int)MathF.Ceiling(c.Terrain.Size / Cell);
        _grid = new List<int>[_n * _n];
    }

    public static Occupation OccupationOf(Building b, Market m)
    {
        if (b.IsService) return ServiceInfo.Get(b.Service).Type == ServiceType.CareHome ? Occupation.Care : Occupation.PublicService;
        var x = m.Of(b);
        if (x != null) return x.Info.Occupation;
        return b.Style switch { Style.Shops => Occupation.Retail, Style.Offices or Style.OfficeTower => Occupation.Office, Style.Warehouse => Occupation.Logistics, _ => Occupation.Manual };
    }

    /// <summary>What this job pays this person per month.</summary>
    public float WageFor(Person p, Building b)
    {
        var occ = OccupationOf(b, _c.Market);
        float w;
        if (b.IsService)
        {
            w = BusinessInfo.BaseWage[(int)occ] * WageIndex[(int)occ] * (0.72f + 0.12f * p.Edu);
            if (_c.Policies.On(PolicyId.LivingWage)) w = MathF.Max(w, LivingWage);
        }
        else w = BusinessInfo.BaseWage[(int)occ] * WageIndex[(int)occ] * (1 + 0.06f * Math.Max(0, p.Edu - b.MinEdu));
        w *= 1 + 0.025f * MathF.Min(p.Experience, 12) + 0.12f * p.Grade;
        w *= 1 + ((p.Traits >> 3) & 7) * 0.012f - 0.04f;
        return MathF.Max(MinimumWage, w);
    }

    // ---------------------------------------------------------------- matching

    bool Seeking(Person p) =>
        p.Available && p.Job < 0 && !p.WorksOutside && p.IsWorkingAge && p.School < 0 && p.RetrainUntil < 0 &&
        !(p.Age < 18 && p.Attainment >= 30) && _c.Pop.Households[p.Household].Home >= 0;

    void BuildBoard(List<Building> vac)
    {
        for (int i = 0; i < _grid.Length; i++) _grid[i]?.Clear();
        foreach (var b in vac)
        {
            int cx = Math.Clamp((int)(b.Centre.X / Cell), 0, _n - 1), cy = Math.Clamp((int)(b.Centre.Y / Cell), 0, _n - 1);
            (_grid[cy * _n + cx] ??= new List<int>()).Add(b.Id);
        }
    }

    /// <summary>Daily, 02:00: job seekers apply for posts. 'everyone' searches regardless of the weekly rhythm (instant growth).</summary>
    public int Match(bool everyone = false)
    {
        var zm = _c.Zones;
        var vac = zm.Buildings.Where(b => b.Alive && b.VacantJobs > 0).ToList();
        if (vac.Count == 0) return 0;
        BuildBoard(vac);
        var free = new Dictionary<int, int>(vac.Count);
        foreach (var b in vac) free[b.Id] = b.VacantJobs;
        int hired = 0;
        var pop = _c.Pop;
        bool rehab = _c.Policies.On(PolicyId.Rehabilitation);
        // employers are less choosy when posts are hard to fill
        int seekers = 0;
        foreach (var q in pop.Persons) if (q.Alive && Seeking(q)) seekers++;
        float ease = Math.Clamp(vac.Sum(b => b.VacantJobs) / (float)Math.Max(1, seekers), 0, 1.5f);
        foreach (var p in pop.Persons)
        {
            if (!p.Alive || !Seeking(p)) continue;
            bool fresh = p.LostJob is JobLoss.LeftEducation or JobLoss.Arrived && p.DaysUnemployed < 30;
            if (!everyone && !fresh && (p.Id + _c.Clock.Day) % (p.Registered ? 2 : 7) != 0) continue;
            if (p.Age >= 64 && _c.Rng.Chance(0.5)) continue;
            var home = zm.Buildings[pop.Households[p.Household].Home].Centre;
            float reach = everyone ? 6000 : (p.Registered ? 4200 : 3200) + (p.DaysUnemployed > 180 ? 800 : 0);
            int cx = Math.Clamp((int)(home.X / Cell), 0, _n - 1), cy = Math.Clamp((int)(home.Y / Cell), 0, _n - 1);
            int rad = (int)MathF.Ceiling(reach / Cell);
            Building best = null; float bestScore = float.MaxValue;
            int tries = 0;
            for (int y = Math.Max(0, cy - rad); y <= Math.Min(_n - 1, cy + rad); y++)
            for (int x = Math.Max(0, cx - rad); x <= Math.Min(_n - 1, cx + rad); x++)
            {
                var list = _grid[y * _n + x];
                if (list == null) continue;
                foreach (var id in list)
                {
                    if (free[id] <= 0) continue;
                    var b = zm.Buildings[id];
                    if (p.Edu < b.MinEdu) continue;
                    float d = Vector2.Distance(home, b.Centre);
                    if (d > reach) continue;
                    tries++;
                    float score = d / 1000f + (b.MinEdu < p.Edu - 1 ? 1.2f : 0) + _c.Rng.Range(0, 1.2f);
                    if (score < bestScore) { bestScore = score; best = b; }
                }
            }
            if (best == null) continue;
            Applications++;
            // the employer decides
            // competition: most applications fail (fewer when the Job Centre helps, or when work is plentiful)
            float accept = everyone ? 0.9f : 0.1f + 0.25f * ease + (p.Registered ? 0.06f : 0) + (fresh ? 0.05f : 0);
            if (p.Record > 0) accept -= (rehab ? 0.12f : 0.25f) * Math.Min(3, (int)p.Record);
            if (p.DaysUnemployed > 365) accept -= 0.12f;
            if (p.Health < 35) accept -= 0.25f;
            if (_c.Pop.Households[p.Household].Tenure == HouseTenure.Homeless) accept -= 0.3f;
            if (!_c.Rng.Chance(Math.Max(0.02f, accept))) { Rejections++; continue; }
            _c.Pop.Hire(p, best);
            free[best.Id]--;
            hired++;
        }
        hired += _c.Pop.PublicSectorMoves(vac, free);
        Hired += hired; HiredMonth += hired;
        return hired;
    }

    // ---------------------------------------------------------------- monthly

    public void Monthly(int day)
    {
        var pop = _c.Pop;
        var zm = _c.Zones;
        var rng = _c.Rng;
        Array.Clear(Vacancies); Array.Clear(Staff);
        bool edge = _c.Freight.Edges.Count > 0;
        int seekLow = 0, seekMid = 0, seekHigh = 0;
        foreach (var p in pop.Persons)
        {
            if (!p.Alive) continue;
            if (p.Job >= 0)
            {
                var b = zm.Buildings[p.Job];
                Staff[(int)OccupationOf(b, _c.Market)]++;
                p.Experience += 1 / 12f;
                // promotion
                if (p.Grade < 3 && p.Experience >= 2 + p.Grade * 3 && p.Health > 50 && rng.Chance(0.003 + p.Edu * 0.0012))
                {
                    p.Grade++; Promotions++;
                    p.Wage = WageFor(p, b);
                    p.Log(day, "Promoted at work");
                    continue;
                }
                // dismissal: poor health, or simply not working out
                double dis = 0.0035 * (p.Health < 40 ? 4 : 1) * (p.Edu < b.MinEdu ? 2 : 1) * (p.Record > 0 ? 1.5 : 1);
                if (rng.Chance(dis))
                {
                    pop.Fire(p, p.Health < 40 ? JobLoss.Health : JobLoss.Dismissed); Dismissals++;
                    p.Log(day, p.Health < 40 ? "Lost their job after long sickness" : "Dismissed from work");
                    continue;
                }
                var occ = OccupationOf(b, _c.Market);
                if (occ is Occupation.Hospitality or Occupation.Logistics or Occupation.Retail && rng.Chance(0.01))
                {
                    pop.Fire(p, JobLoss.ContractEnded); ContractsEnded++;
                    p.Log(day, "Contract ended");
                }
            }
            else if (p.WorksOutside)
            {
                p.Experience += 1 / 12f;
                if (rng.Chance(0.01) || p.Age >= 67) { p.WorksOutside = false; p.Wage = 0; p.LostJob = p.Age >= 67 ? JobLoss.Retired : JobLoss.ContractEnded; }
            }
            else if (Seeking(p))
            {
                if (p.Edu >= 4) seekHigh++; else if (p.Edu >= 2) seekMid++; else seekLow++;
                // long-term unemployed may find work beyond the city
                if (edge && p.DaysUnemployed > 90 && rng.Chance(0.035))
                {
                    p.WorksOutside = true; p.DaysUnemployed = 0; p.LostJob = JobLoss.None;
                    p.Wage = BusinessInfo.BaseWage[(int)Occupation.Office] * 0.9f * (0.8f + 0.1f * p.Edu);
                    p.Log(day, "Found a job outside Millbrook");
                }
            }
        }
        // vacancies by occupation; commuters from outside fill some, and leave as locals become free
        Commuters = 0;
        int seekers = seekLow + seekMid + seekHigh;
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.Jobs == 0 || b.State != BuildState.Built) continue;
            int occ = (int)OccupationOf(b, _c.Market);
            Vacancies[occ] += b.VacantJobs;
            if (b.Outside > 0 && seekers > 0 && rng.Chance(0.35)) b.Outside = Math.Max(0, b.Outside - Math.Max(1, b.Outside / 4));
            if (edge && b.VacantJobs > 0 && !b.IsService)
            {
                int cap = (int)(b.JobTarget * 0.35f);
                int add = Math.Min(cap - b.Outside, (b.VacantJobs + 1) / 2);
                if (add > 0 && seekers < 200) b.Outside += add;
            }
            Commuters += b.Outside;
        }
        OutCommuters = pop.Persons.Count(p => p.Alive && p.WorksOutside);
        // wages drift with how tight each market is
        var outside = new int[8];
        foreach (var b in zm.Buildings) if (b.Alive && b.Outside > 0) outside[(int)OccupationOf(b, _c.Market)] += b.Outside;
        for (int o = 0; o < 8; o++)
        {
            // posts filled from outside the city count as shortages; suitable local job seekers as surplus
            int suitable = o == (int)Occupation.Professional ? seekHigh : o is (int)Occupation.Office or (int)Occupation.PublicService ? seekMid + seekHigh : seekers;
            float staff = MathF.Max(50, Staff[o] + outside[o]);
            float tight = (Vacancies[o] + outside[o] * 0.6f - suitable * 0.4f) / staff;
            float target = Math.Clamp(1 + tight * 1.5f, 0.88f, 1.3f);
            WageIndex[o] = Math.Clamp(WageIndex[o] + (target - WageIndex[o]) * 0.04f, 0.85f, 1.35f);
        }
        HiredMonth = 0;
        // yearly pay review
        if (day % 360 == 0)
            foreach (var p in pop.Persons)
                if (p.Alive && p.Job >= 0) p.Wage = WageFor(p, zm.Buildings[p.Job]);
    }

    public int Seekers => _c.Pop.Persons.Count(p => p.Alive && Seeking(p));
}
