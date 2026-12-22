using System.Numerics;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Leisure;

public enum AdviserKind : byte { Education, Health, Safety, Utilities, Economy, Housing, Transport, Leisure, Money }

/// <summary>One piece of advice: what's wrong, how bad, and where on the map to look.</summary>
public sealed class Advice
{
    public string Key;                  // stable id so the same problem isn't repeated as new
    public AdviserKind Kind;
    public int Severity;                // 1 note, 2 warning, 3 urgent
    public string Text;
    public string Fix;                  // what to build or change
    public Vector2? At;
    public int Since;                   // day first raised
}

/// <summary>
/// The council's advisers look over the town every morning and raise short warnings that point at a
/// problem on the map ("Primary schools near Canal Row are full: 63 children have no place"), with what
/// to do about it. Each check uses the same numbers the simulation runs on.
/// </summary>
public sealed class Advisers
{
    readonly City _c;
    public readonly List<Advice> Current = new();
    public int Raised;

    public Advisers(City c) { _c = c; }

    public static string Name(AdviserKind k) => k switch
    {
        AdviserKind.Education => "Education", AdviserKind.Health => "Health", AdviserKind.Safety => "Police & fire", AdviserKind.Utilities => "Utilities",
        AdviserKind.Economy => "Economy", AdviserKind.Housing => "Housing", AdviserKind.Transport => "Transport", AdviserKind.Leisure => "Leisure", _ => "Treasurer",
    };

    public void Daily(int day)
    {
        var found = new List<Advice>();
        void Add(string key, AdviserKind k, int sev, string text, string fix, Vector2? at = null) => found.Add(new Advice { Key = key, Kind = k, Severity = sev, Text = text, Fix = fix, At = at });
        var zm = _c.Zones; var pop = _c.Pop; var sv = _c.Services;
        int people = pop.Count;
        var homes = zm.Buildings.Where(b => b.Alive && b.Homes > 0 && b.State == BuildState.Built && b.Households.Count > 0).ToList();
        if (people < 30) { Replace(found, day); return; }

        // ---- utilities: buildings with no power or water, and where they cluster
        var dark = homes.Where(b => !b.Powered).ToList();
        if (dark.Count > 0)
            Add("power", AdviserKind.Utilities, dark.Count > 20 ? 3 : 2, $"{dark.Count} homes have no electricity{Near(dark)}",
                _c.Utilities.PowerSupplyKw < _c.Utilities.PowerDemandKw ? "Build more power: a National Grid link is steady, a wind turbine or solar farm is cheap to run, a gas power station does a whole city" : "Build a substation nearer to them", Centre(dark));
        var dry = homes.Where(b => !b.Watered).ToList();
        if (dry.Count > 0)
            Add("water", AdviserKind.Utilities, 3, $"{dry.Count} homes have no running water{Near(dry)}", "Build a water pumping station by the river and a water tower nearby", Centre(dry));
        var bins = homes.Where(b => b.Waste > 12 * Math.Max(1, b.Households.Count)).ToList();
        if (bins.Count > 10) Add("bins", AdviserKind.Utilities, 2, $"Rubbish is piling up outside {bins.Count} homes{Near(bins)}", sv.Built(ServiceType.WasteDepot).Any() ? "Raise the utilities budget or build another waste depot" : "Build a waste depot", Centre(bins));
        if (_c.Utilities.RiverPolluted) Add("sewage", AdviserKind.Utilities, 2, "Sewage is overflowing into the river", "Build a reed-bed sewage works (small town) or a full sewage works", null);

        // ---- schools, stage by stage
        var unplaced = new Dictionary<ServiceType, List<Building>>();
        var away = new List<Building>();
        foreach (var p in pop.Persons)
        {
            if (!p.Alive || p.School >= 0 || p.AwayUntil >= 0 || p.Age < 4 || p.Age > 17) continue;
            var stage = Education.StageFor(p.Age);
            if (stage == null || stage == ServiceType.College && (p.Job >= 0 || p.Attainment < 30)) continue;
            var hh = pop.Households[p.Household];
            if (hh.Home < 0) continue;
            if (_c.Education.SentOutOfTown(stage.Value)) { away.Add(zm.Buildings[hh.Home]); continue; }
            if (!unplaced.TryGetValue(stage.Value, out var l)) unplaced[stage.Value] = l = new List<Building>();
            l.Add(zm.Buildings[hh.Home]);
        }
        foreach (var (stage, where) in unplaced)
        {
            if (where.Count <= 15) continue;
            string school = stage == ServiceType.PrimarySchool ? "primary school" : stage == ServiceType.College ? "sixth form college" : "secondary school";
            bool none = !_c.Education.Schools(stage).Any();
            bool staff = !none && _c.Education.Schools(stage).Any(b => sv.State(b).Pupils.Count < ServiceInfo.Get(b.Service).Capacity * 0.95f);
            Add("school" + (int)stage, AdviserKind.Education, where.Count > 150 ? 3 : 2,
                none ? $"There's no {school}: {where.Count} children have nowhere to go"
                     : staff ? $"The {school} is short of teachers: {where.Count} children have no place" : $"The {school}s{Near(where)} are full: {where.Count} children have no place",
                none ? $"Build a {(stage == ServiceType.SecondarySchool ? "community high school or a secondary school" : school)}"
                     : staff ? "Teachers need a degree: more private homes bring more graduates, and a bigger education budget helps" : $"Build another {school} near them", Centre(where));
        }
        if (away.Count > 60 && people > 1000)
            Add("away", AdviserKind.Education, 1, $"{away.Count} older children go by coach to school in the next town", "A community high school would keep them here and teach them better", Centre(away));

        // ---- health
        if (!sv.Built(ServiceType.GpSurgery).Any() && people > 300) Add("gp", AdviserKind.Health, 2, "Nobody can see a GP: the town has no surgery", "Build a GP surgery", Centre(homes));
        else if (_c.Health.AvgGpWaitDays > 4) Add("gpwait", AdviserKind.Health, 2, $"GP waits are {_c.Health.AvgGpWaitDays:F0} days", "Build another GP surgery or raise the health budget", null);
        if (!sv.Built(ServiceType.Hospital).Any() && people > 4000) Add("hospital", AdviserKind.Health, 2, $"{people:N0} people and no hospital: emergencies go out of town", "Build a hospital", null);
        var cem = sv.Built(ServiceType.Cemetery).ToList();
        if (cem.Count > 0 && cem.All(b => sv.State(b).Plots > ServiceInfo.Get(ServiceType.Cemetery).Capacity * 0.9)) Add("cemetery", AdviserKind.Health, 1, "The cemetery is nearly full", "Build another cemetery or a crematorium", cem[0].Centre);

        // ---- safety
        if (people > 2000 && !sv.Built(ServiceType.FireStation).Any()) Add("fire", AdviserKind.Safety, 3, "No fire station: a fire could spread unchecked", "Build a fire station", Centre(homes));
        if (people > 2000 && !sv.Built(ServiceType.PoliceStation).Any()) Add("police", AdviserKind.Safety, 2, "No police station: crime goes unpunished", "Build a police station", Centre(homes));
        else if (_c.Justice.CrimeRate > 60)
        {
            var hot = _c.Justice.Cases.Where(k => _c.Clock.Day - k.Day < 60 && k.Place >= 0 && zm.Buildings[k.Place].Alive).Select(k => zm.Buildings[k.Place]).ToList();
            Add("crime", AdviserKind.Safety, 2, $"Crime is high ({_c.Justice.CrimeRate:F0} per 1,000 a year){Near(hot)}", "More police, CCTV, or the neighbourhood policing policy", hot.Count > 0 ? Centre(hot) : null);
        }

        // ---- economy and housing
        double un = _c.UnemploymentRate;
        if (un > 0.1) Add("jobs", AdviserKind.Economy, un > 0.15 ? 3 : 2, $"{un * 100:F0}% of workers are unemployed",
            _c.Wants.Industry >= _c.Wants.Offices ? "Most have no A-levels: zone industry, or switch on adult retraining" : "Zone offices for them, or some industry", null);
        int vacant = zm.Buildings.Where(b => b.Alive).Sum(b => b.VacantJobs);
        int jobs = zm.Buildings.Where(b => b.Alive && b.State == BuildState.Built).Sum(b => b.Jobs);
        if (jobs > 200 && vacant > jobs * 0.15) Add("workers", AdviserKind.Economy, 2, $"{vacant:N0} jobs are going unfilled", un > 0.08 ? "The people out of work don't have the right qualifications: adult retraining and good schools help" : "Zone more homes so more people can move in", null);
        int homeless = _c.Housing.RoughSleepers + _c.Housing.InHostels;
        if (homeless > Math.Max(10, people / 300)) Add("homeless", AdviserKind.Housing, homeless > people / 100 ? 3 : 2, $"{homeless} people are homeless ({_c.Housing.RoughSleepers} sleeping rough)", "Zone social housing or build a hostel", null);
        if (_c.Housing.WaitingList > 200) Add("waiting", AdviserKind.Housing, 1, $"{_c.Housing.WaitingList} households are waiting for a council home", "Zone social housing", null);

        // ---- traffic: where cars are stuck
        var stuck = new Dictionary<int, int>();
        foreach (var v in _c.Traffic.Vehicles)
        {
            if (!v.Alive || v.Stuck < 90 || v.Lane < 0 || v.Lane >= _c.Lanes.Lanes.Count) continue;
            int seg = _c.Lanes.Lanes[v.Lane].Seg;
            if (seg >= 0) stuck[seg] = stuck.GetValueOrDefault(seg) + 1;
        }
        if (stuck.Count > 0)
        {
            var (seg, n) = stuck.OrderByDescending(kv => kv.Value).First();
            if (n >= 6) Add("jam", AdviserKind.Transport, n > 15 ? 3 : 2, $"Traffic is jammed on {_c.StreetName(seg)} ({n} vehicles stuck)", "Add another route, a roundabout, or buses", _c.Roads.Segments[seg].Center.PointAt(_c.Roads.Segments[seg].Center.Length / 2));
        }
        if (_c.Transit.Lines.Any(l => l.Alive && !l.Ok)) Add("line", AdviserKind.Transport, 2, $"Line {_c.Transit.Lines.First(l => l.Alive && !l.Ok).Name} isn't running: {_c.Transit.Lines.First(l => l.Alive && !l.Ok).Problem}", "Open the Lines panel to fix it", null);
        if (people > 3000 && !_c.Transit.Lines.Any(l => l.Alive)) Add("buses", AdviserKind.Transport, 1, "There are no buses: people without cars struggle to get about", "Build a bus depot, stops and a line", null);

        // ---- leisure and tourism
        if (people > 1500 && !_c.Zones.Buildings.Any(b => b.Alive && b.IsService && Sport.IsSport(b.Service)))
            Add("leisure", AdviserKind.Leisure, 1, "Residents want somewhere to play sport and walk the dog", "Build a park or playing fields", Centre(homes));
        if (_c.Football.Active && _c.Football.InSeason && _c.Football.Position <= 4 && _c.Football.Division + 1 < Football.GroundNeeded.Length && _c.Football.Capacity < Football.GroundNeeded[_c.Football.Division + 1])
            Add("stand", AdviserKind.Leisure, 2, $"Millbrook Town are {_c.Football.Position} in the table but the ground is too small for promotion", $"Add a stand (needs {Football.GroundNeeded[_c.Football.Division + 1]:N0} places)", _c.Football.Ground?.Centre);
        if (_c.Tourism.RoomsTotal > 0 && _c.Tourism.GuestsTonight > _c.Tourism.RoomsTotal * 1.8f) Add("hotels", AdviserKind.Leisure, 1, "The hotels are full: visitors are going home instead of staying", "Build another hotel", null);
        foreach (var e in _c.Events.Upcoming.Take(6))
        {
            if (e.Day - day > 7 || e.Auto) continue;
            var b = _c.Zones.Buildings[e.Venue];
            var (_, crowd) = _c.Events.Estimate(e.Type, b, e.Size, e.Stewards, e.Police);
            if (!e.Stewards && crowd > 500) Add($"ev{e.Id}", AdviserKind.Leisure, 2, $"The {e.Name.ToLower()} expects {crowd:N0} people but has no stewards", "Add stewards in the events calendar", b.Centre);
            else if (e.Info.Rowdy && !e.Police && crowd > 1500) Add($"ev{e.Id}", AdviserKind.Leisure, 2, $"The {e.Name.ToLower()} expects {crowd:N0} people and no police", "Ask for police in the events calendar", b.Centre);
        }

        // ---- money
        var co = _c.Council;
        if (co.Funds < 0) Add("funds", AdviserKind.Money, 3, $"The council is £{-co.Funds:N0} overdrawn", "Raise council tax, cut budgets or borrow", null);
        else if (co.History.Count >= 3 && co.History.TakeLast(3).All(m => m.Income - m.LotSales - m.LoanIn < m.Spending - m.RoadBuilding - m.ServiceBuilding))
            Add("deficit", AdviserKind.Money, 2, "The council has spent more than it took in for three months running", "Raise council tax a little or trim service budgets", null);
        if (co.Funds > 25_000_000 && people > 1000) Add("surplus", AdviserKind.Money, 1, $"The council is sitting on £{co.Funds / 1e6:F0}m", "Lower council tax, or invest in services, transport or leisure", null);

        Replace(found, day);
    }

    void Replace(List<Advice> found, int day)
    {
        foreach (var a in found)
        {
            var old = Current.FirstOrDefault(x => x.Key == a.Key);
            a.Since = old?.Since ?? day;
            if (old == null) Raised++;
        }
        Current.Clear();
        Current.AddRange(found.OrderByDescending(a => a.Severity).ThenBy(a => a.Since));
    }

    static Vector2? Centre(List<Building> bs)
    {
        if (bs.Count == 0) return null;
        // the middle of the biggest cluster: the building with the most others close by
        var best = bs[0]; int bestN = -1;
        foreach (var b in bs.Take(300))
        {
            int n = 0;
            foreach (var o in bs) if (Vector2.DistanceSquared(o.Centre, b.Centre) < 250 * 250) n++;
            if (n > bestN) { bestN = n; best = b; }
        }
        return best.Centre;
    }

    string Near(List<Building> bs)
    {
        var c = Centre(bs);
        if (c == null) return "";
        int seg = _c.Roads.NearestSegment(c.Value, 200, out _);
        return seg >= 0 ? $" near {_c.StreetName(seg)}" : "";
    }
}
