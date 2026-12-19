using System.Diagnostics;
using System.Numerics;
using Millbrook.Core;
using Millbrook.Economy;
using Millbrook.People;
using Millbrook.Save;
using Millbrook.Services;
using Millbrook.Society;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Tests;

public static class EconomyTests
{
    /// <summary>The demo town, ready to run (fast-forward unless 'real').</summary>
    public static City Town(bool real = false, bool city = false)
    {
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c, new DemoTown.Options { City = city });
        c.Settings.FastGrowth = false;
        c.Settings.FastForward = !real;
        c.StartDay();
        return c;
    }

    static void ToMonthEnd(City c) => c.RunFor(GameClock.At((c.Clock.Day / 30 + 1) * 30, 0.6) - c.Clock.Seconds);

    static Building Place(City c, ServiceType t, Vector2 near)
    {
        bool fg = c.Settings.FastGrowth, fb = c.Settings.FreeBuilding;
        c.Settings.FastGrowth = true; c.Settings.FreeBuilding = true;
        Building b = null;
        for (int r = 0; r < 12 && b == null; r++)
            for (int a = 0; a < 12 && b == null; a++)
                b = c.PlaceService(t, near + r * 40 * new Vector2(MathF.Cos(a * MathF.PI / 6), MathF.Sin(a * MathF.PI / 6)));
        c.Settings.FastGrowth = fg; c.Settings.FreeBuilding = fb;
        return b;
    }

    [Test]
    public static void ShopsTradeAndVansRestockThem()
    {
        var c = Town(real: true);
        int vans = 0, lorries = 0, delivered = 0, imports = 0, exports = 0;
        c.Freight.Delivered += s => { delivered++; if (s.From < 0) imports++; if (s.To < 0) exports++; };
        double end = GameClock.At(c.Clock.Day + 1, 18);
        while (c.Clock.Seconds < end)
        {
            c.RunFor(600);
            vans = Math.Max(vans, c.Traffic.Vehicles.Count(v => v.Alive && v.Kind == VehicleKind.Van));
            lorries = Math.Max(lorries, c.Traffic.Vehicles.Count(v => v.Alive && v.Kind == VehicleKind.Lorry));
        }
        int customers = c.Market.All.Sum(x => x.Customers);
        float shopRevenue = c.Market.All.Where(x => x.Sector is Sector.Shop or Sector.Hospitality).Sum(x => x.Revenue);
        Console.WriteLine($"      customers {customers:N0}, shop takings £{shopRevenue:N0}, deliveries {delivered} (imports {imports}, exports {exports}), most vans on the road {vans}, lorries {lorries}");
        Assert.True(customers > 2000, $"shops had customers ({customers})");
        Assert.True(shopRevenue > 20000, "shops took money");
        Assert.True(delivered > 50 && exports > 10, $"goods moved by road ({delivered}, exports {exports})");
        Assert.True(vans > 0 && lorries > 0, "vans and lorries drove in traffic");
        var shop = c.Market.All.First(x => x.Open && x.Sector == Sector.Shop);
        Assert.True(shop.Goods > 0, "a shop paid for stock it received");
    }

    [Test]
    public static void LosingBusinessesCutBackThenCloseAndTheUnitIsRelet()
    {
        var c = Town();
        int day = c.Clock.Day;
        var open = c.Market.All.Where(x => x.Open && c.Zones.Buildings[x.Building].Workers.Count >= 4).ToList();
        // one is struggling: it cuts staff
        var weak = open.First(x => x.Sector == Sector.Factory);
        var wb = c.Zones.Buildings[weak.Building];
        int before = wb.Workers.Count + wb.Outside;
        weak.LossMonths = 3; weak.Cash = -1; weak.Revenue = -1e6f;
        // another is failing: it closes
        var shop = open.First(x => x.Sector is Sector.Shop or Sector.Hospitality);
        var sb = c.Zones.Buildings[shop.Building];
        var staff = sb.Workers.ToList();
        shop.LossMonths = 6; shop.Cash = -1e6f; shop.Revenue = -1e6f;
        c.Market.Monthly(day);
        Assert.True(wb.Workers.Count + wb.Outside < before && weak.Open, $"struggling firm cut back ({before} -> {wb.Workers.Count + wb.Outside})");
        Assert.True(!shop.Open && sb.Workers.Count == 0 && sb.JobTarget == 0, "failing shop closed and laid everyone off");
        Assert.True(staff.All(id => c.Pop.Persons[id].LostJob is JobLoss.Closure or JobLoss.Redundancy) && staff.Any(id => c.Pop.Persons[id].LostJob == JobLoss.Closure), "its staff lost their jobs because of the closure");
        Assert.True(staff.Any(id => c.Pop.Persons[id].Life.Any(e => e.Text.Contains("closed"))), "it's in their life story");
        // months later a new business takes the empty unit
        shop.ClosedDay = day - 100;
        for (int i = 0; i < 60 && sb.Business == shop.Id; i++) c.Market.Monthly(day);
        Assert.True(sb.Business != shop.Id && c.Market.Of(sb).Open, "the empty unit was re-let");
        Assert.True(sb.VacantJobs > 0, "and the new business is hiring");
    }

    [Test]
    public static void JobSeekersFindWorkAndWagesFollowShortages()
    {
        var c = Town();
        var lab = c.Labour;
        var workers = c.Pop.Persons.Where(p => p.Alive && p.Job >= 0 && !c.Zones.Buildings[p.Job].IsService).Take(40).ToList();
        foreach (var p in workers) c.Pop.Fire(p, JobLoss.Dismissed);
        c.RunFor(30 * 86400);
        int back = workers.Count(p => p.Employed);
        Assert.True(back >= 26, $"job seekers found work within a month ({back}/40)");
        // pay: grade and experience count
        var a = c.Pop.Persons.First(p => p.Alive && p.Job >= 0 && !c.Zones.Buildings[p.Job].IsService);
        var job = c.Zones.Buildings[a.Job];
        a.Grade = 0; a.Experience = 0; float w0 = lab.WageFor(a, job);
        a.Grade = 2; a.Experience = 8; float w2 = lab.WageFor(a, job);
        Assert.True(w2 > w0 * 1.3f, $"promotion and experience pay ({w0:F0} -> {w2:F0})");
        // a shortage of factory hands pushes their wages up
        float idx = lab.WageIndex[(int)Occupation.Manual];
        foreach (var b in c.Zones.Buildings.Where(b => b.Alive && b.Style == Style.Factory))
            foreach (var w in b.Workers.ToList().Take(b.Workers.Count / 2)) c.Pop.Fire(c.Pop.Persons[w], JobLoss.Dismissed);
        foreach (var p in c.Pop.Persons) if (p.Alive && !p.Employed) { p.DaysUnemployed = 0; p.WorksOutside = true; } // nobody local to hire
        for (int m = 0; m < 6; m++) lab.Monthly(c.Clock.Day);
        Assert.True(lab.WageIndex[(int)Occupation.Manual] > idx + 0.03f, $"manual wages rose in a shortage ({idx:F2} -> {lab.WageIndex[(int)Occupation.Manual]:F2})");
    }

    [Test]
    public static void ArrearsLeadToEvictionHostelAndACouncilHome()
    {
        var c = Town();
        // months behind with the rent: evicted
        var hh = c.Pop.Households.First(h => h.Alive && h.Tenure == HouseTenure.PrivateRent && h.Members.Count >= 1);
        int oldHome = hh.Home;
        hh.Arrears = 6; hh.Debt = 9000;
        c.Housing.Monthly(c.Clock.Day);
        Assert.True(hh.Home != oldHome && !c.Zones.Buildings[oldHome].Households.Contains(hh.Id), "evicted: their old home is free");
        Assert.True(hh.Tenure is HouseTenure.Temporary or HouseTenure.SocialRent, $"the council housed them ({hh.Tenure})");
        Assert.True(c.Pop.Persons[hh.Members[0]].Life.Any(e => e.Text.Contains("Evicted")), "it's in their life story");
        // with every council home taken, the next family goes to the hostel and waits
        c.Pop.Migrate(1, true);
        var hh2 = c.Pop.Households.First(h => h.Alive && h.Tenure == HouseTenure.PrivateRent && h.Id != hh.Id);
        c.Housing.MakeHomeless(hh2, "Evicted for rent arrears");
        Assert.True(hh2.Tenure == HouseTenure.Temporary && c.Zones.Buildings[hh2.Home].Service == ServiceType.Hostel, $"into the hostel ({hh2.Tenure})");
        Assert.True(c.Housing.Waiting.Contains(hh2.Id), "on the waiting list");
        Assert.Equal(0, c.Housing.AllocateSocial(), "no council home free yet");
        // a council home falls vacant: homeless families come first
        var social = c.Zones.Buildings.First(b => b.Alive && b.Tenure == Tenure.Social && b.Households.Count > 0 && !b.IsService);
        c.Pop.MoveOut(c.Pop.Households[social.Households[0]]);
        var queue = c.Housing.Waiting.Select(id => c.Pop.Households[id]).Where(h => h.Homeless).ToList();
        Assert.Equal(1, c.Housing.AllocateSocial(), "the empty council home is let");
        var housed = queue.Where(h => h.Tenure == HouseTenure.SocialRent).ToList();
        Assert.True(housed.Count == 1 && housed[0].Home == social.Id, "to a homeless family from the list");
        Assert.True(!c.Housing.Waiting.Contains(housed[0].Id), "who come off the list");
    }

    [Test]
    public static void BenefitsReachClaimantsAndTheCouncilIsPaidBack()
    {
        var c = Town();
        var jc = c.Services.Built(ServiceType.JobCentre).First();
        var p = c.Pop.Persons.Where(p => p.Alive && p.Job >= 0 && p.Age < 50 && !c.Zones.Buildings[p.Job].IsService)
                             .OrderBy(p => Vector2.Distance(c.Zones.Buildings[c.Pop.Households[p.Household].Home].Centre, jc.Centre)).First();
        c.Pop.Fire(p, JobLoss.Redundancy);
        for (int i = 0; i < 5 && !p.Registered; i++) c.Welfare.Monthly(c.Clock.Day);
        Assert.True(p.Registered, "the newly unemployed signed on at the Job Centre");
        Assert.True(c.Welfare.PaidJobseeker > 0 && c.Welfare.Claimants > 0, "jobseeker's allowance was paid");
        Assert.True(c.Welfare.ChildClaims > 0 && c.Welfare.PaidChild > 0, "families got child support");
        ToMonthEnd(c);
        var m = c.Council.History[^1];
        Console.WriteLine($"      benefits £{m.Benefits:N0}, welfare grant £{m.WelfareGrant:N0}, council tax £{m.CouncilTax:N0} (reduction £{m.CtReduction:N0}), business rates £{m.BusinessRates:N0}");
        Assert.True(m.Benefits > 0 && m.WelfareGrant > m.Benefits * 0.5, "benefits show in the budget, mostly paid back by central government");
        Assert.True(m.BusinessRates > 0 && m.CouncilTax > 0, "businesses pay rates and households council tax");
    }

    [Test]
    public static void CrimeGoesFromThe999CallToCourtAndSentence()
    {
        var c = Town();
        var court = Place(c, ServiceType.CrownCourt, new(1300, 1150));
        Assert.True(court != null, "built a crown court");
        c.Labour.Match(true);
        var homes = c.Zones.Buildings.Where(b => b.Alive && b.Homes > 0 && b.Households.Count > 0 && !b.IsService).ToList();
        Case k = null;
        Person suspect = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            suspect = c.Pop.Persons.Where(p => p.Alive && p.Age >= 20 && p.Age < 40 && p.Available && p.Record == 0).Skip(attempt * 7).First();
            var place = homes[50 + attempt];
            var victim = c.Pop.Persons[c.Pop.Households[place.Households[0]].Members[0]];
            k = c.Justice.Record(suspect, CrimeType.Burglary, place, c.Clock.Seconds + 60, serious: true, victim);
            c.RunFor(3 * 3600);
            Assert.True(victim.Life.Any(e => e.Text.Contains("burgled")), "the victim knows");
            Assert.True(k.Stage == CaseStage.Investigating || k.Stage == CaseStage.AwaitingTrial, $"under investigation ({k.Stage})");
            if (k.Stage == CaseStage.Investigating) c.Justice.ForceSolve(k);
            if (k.Stage != CaseStage.AwaitingTrial) continue; // no further action this time
            Assert.True(k.Crown, "a serious burglary goes to the crown court");
            for (int d = 0; d < 40 && k.Stage == CaseStage.AwaitingTrial; d++) c.RunFor(86400);
            if (k.Stage == CaseStage.Sentenced) break;
        }
        Console.WriteLine($"      {Case.TypeName(k.Type)}: {k.Outcome}; police arrived after {k.ResponseMin:F0} min");
        Assert.True(k.Stage == CaseStage.Sentenced, $"a case reached a sentence ({k.Stage}: {k.Outcome})");
        Assert.True(suspect.Record > 0 && suspect.Life.Any(e => e.Text.Contains("Convicted")), "the offender has a record and it's in their story");
        if (k.Sentence == Sentence.Prison) Assert.True(suspect.InPrison && suspect.Job < 0, "prison: away from home and out of work");
    }

    [Test]
    public static void LandValueFollowsServicesAndNuisance()
    {
        var c = Town();
        c.Land.Recalculate();
        var homes = c.Zones.Buildings.Where(b => b.Alive && b.Homes > 0 && !b.IsService).ToList();
        var factories = c.Zones.Buildings.Where(b => b.Alive && b.Style == Style.Factory).ToList();
        var schools = c.Services.Built(ServiceType.PrimarySchool).ToList();
        var nearSchool = homes.Where(h => schools.Any(s => Vector2.Distance(s.Centre, h.Centre) < 500) && !factories.Any(f => Vector2.Distance(f.Centre, h.Centre) < 400)).ToList();
        var nearWorks = homes.Where(h => factories.Any(f => Vector2.Distance(f.Centre, h.Centre) < 160)).ToList();
        float a = nearSchool.Average(h => h.LandValue), b = nearWorks.Count > 0 ? nearWorks.Average(h => h.LandValue) : 1;
        Console.WriteLine($"      homes near a primary school {a:F2} ({nearSchool.Count}), next to factories {b:F2} ({nearWorks.Count}); range {homes.Min(h => h.LandValue):F2}–{homes.Max(h => h.LandValue):F2}");
        Assert.True(a > b, "homes near schools are worth more than homes by the factories");
        var dear = homes.OrderByDescending(h => h.LandValue).First(h => h.Style == Style.Semi);
        var cheap = homes.OrderBy(h => h.LandValue).First(h => h.Style == Style.Semi);
        Assert.True(c.Housing.PriceOf(dear) > c.Housing.PriceOf(cheap) && Housing.Band(c.Housing.PriceOf(dear)) >= Housing.Band(c.Housing.PriceOf(cheap)), "land value sets prices and council tax bands");
    }

    [Test]
    public static void PoliciesChangeTheBudgetAndTheRules()
    {
        var c = Town();
        double baseCost = c.Policies.Monthly();
        c.Policies.Set(PolicyId.NeighbourhoodPolicing, true);
        c.Policies.Set(PolicyId.FreeSchoolMeals, true);
        double withMore = c.Policies.Monthly();
        Assert.True(withMore >= baseCost + 55_000, $"policing and school meals cost money ({baseCost:N0} -> {withMore:N0})");
        // rent controls cap how fast private rents can rise
        c.Policies.Set(PolicyId.RentControls, true);
        float r0 = c.Housing.RentIndex;
        for (int m = 0; m < 12; m++) c.Housing.Monthly(c.Clock.Day);
        Assert.True(c.Housing.RentIndex <= r0 * 1.021f, $"rents rose by at most 2% a year under rent controls ({r0:F3} -> {c.Housing.RentIndex:F3})");
    }

    [Test]
    public static void SaveKeepsTheEconomy()
    {
        var c = Town();
        c.RunFor(40 * 86400);
        c.Policies.Set(PolicyId.Rehabilitation, true);
        c.Council.TakeLoan(1_000_000);
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        Assert.Equal(c.Market.All.Count, d.Market.All.Count, "businesses");
        Assert.Equal(c.Market.All.Count(x => x.Open), d.Market.All.Count(x => x.Open), "open businesses");
        Assert.Equal(c.Market.All[5].Name, d.Market.All[5].Name, "business names");
        Assert.Equal(c.Justice.Cases.Count, d.Justice.Cases.Count, "crime cases");
        Assert.Equal(string.Join(",", c.Pop.Households.Select(h => (int)h.Tenure)), string.Join(",", d.Pop.Households.Select(h => (int)h.Tenure)), "tenures");
        Assert.True(Math.Abs(c.Pop.Households.Sum(h => h.Debt) - d.Pop.Households.Sum(h => h.Debt)) < 1, "debts");
        Assert.Equal(c.Labour.WageIndex[2], d.Labour.WageIndex[2], "wages");
        Assert.True(d.Policies.On(PolicyId.Rehabilitation) && d.Council.Loans.Count == 1, "policies and loans");
        Assert.Equal(c.Pop.Persons.Sum(p => p.Record), d.Pop.Persons.Sum(p => p.Record), "criminal records");
        d.RunFor(2 * 86400);
        Assert.True(d.Pop.Count > c.Pop.Count * 0.98, "the loaded city carries on");
    }

    [Test]
    public static void SlotsAreReusedAfterPeopleLeave()
    {
        var c = Town();
        var leaving = c.Pop.Households.Where(h => h.Alive && !h.Homeless).Take(30).ToList();
        int people = leaving.Sum(h => h.Members.Count);
        foreach (var h in leaving) c.Pop.MoveOut(h);
        foreach (var h in leaving) foreach (var m in h.Members) c.Pop.Persons[m].GoneDay = c.Clock.Day - 500;
        int freed = c.Pop.RecycleSlots(c.Clock.Day);
        Assert.Equal(people, freed, "every person who left long ago frees a slot");
        int slots = c.Pop.Persons.Count, hslots = c.Pop.Households.Count;
        c.Pop.Migrate(1, true);
        Assert.True(c.Pop.Persons.Count <= slots + Math.Max(0, c.Pop.Count - (slots - people)), "newcomers reuse the free slots");
        Assert.True(c.Pop.Households.Count <= hslots + 5, $"households reuse slots too ({hslots} -> {c.Pop.Households.Count})");
        Assert.True(c.Pop.Persons.Where(p => p.Alive).Select(p => p.Id).Distinct().Count() == c.Pop.Count, "ids stay unique");
        Assert.True(c.Pop.Persons.All(p => !p.Alive || c.Pop.Households[p.Household].Members.Contains(p.Id)), "everyone alive belongs to their household");
    }
}

public static class Phase5Gate
{
    /// <summary>Saves and loads in its own method, so nothing of the old city lingers in the caller's frame.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static City Reload(City c)
    {
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        int pop = c.Pop.Count, biz = c.Market.All.Count;
        var d = SaveGame.Load(ms);
        d.Settings.FastForward = true;
        Assert.Equal(pop, d.Pop.Count, "save at year 10 kept everyone");
        Assert.Equal(biz, d.Market.All.Count, "and every business");
        Console.WriteLine($"      (saved and loaded at year 10: {ms.Length / 1e6:F1} MB file)");
        return d;
    }

    /// <summary>
    /// The Phase 5 gate: the 50,000-person city runs headless for 20 game years and stays stable:
    /// population, jobs, money, housing, crime and happiness stay in sensible ranges, a save in the
    /// middle loads and carries on, and memory doesn't grow.
    /// </summary>
    [Test(Slow = true)]
    public static void Phase5_TwentyYearHeadlessRunStaysStable()
    {
        var sw = Stopwatch.StartNew();
        var c = EconomyTests.Town(real: false, city: true);
        int startPop = c.Pop.Count;
        Console.WriteLine($"      built the city in {sw.Elapsed.TotalSeconds:F1}s: {startPop:N0} people, {c.Market.All.Count} businesses; running 20 years fast-forward");
        Console.WriteLine("      year  people  unemp  jobs filled  firms open  funds     net/res  rent  wage  homeless  crime/1k  solved  prison  happy  approval  memory   slots");
        var mems = new long[21];
        int peakPop = startPop;
        var problems = new List<string>();
        for (int year = 1; year <= 20; year++)
        {
            for (int m = 0; m < 12; m++)
            {
                c.RunFor(GameClock.At((c.Clock.Day / 30 + 1) * 30, 0.6) - c.Clock.Seconds);
                var mo = c.Council.History[^1];
                double net = (mo.Income - mo.Spending) / Math.Max(1, c.Pop.Count);
                if (c.Council.Funds < -5e6) problems.Add($"y{year}: funds £{c.Council.Funds:N0}");
                if (year > 1 && (net < -60 || net > 220)) problems.Add($"y{year}m{m}: net per resident £{net:F0}");
            }
            if (year == 10) c = Reload(c); // save in the middle and carry on from the loaded copy
            var (open, closed, _, _) = c.Market.Totals();
            int jobs = c.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built).Sum(b => b.Jobs);
            int filled = c.Zones.Buildings.Where(b => b.Alive).Sum(b => b.Workers.Count + b.Outside);
            int homeless = c.Housing.RoughSleepers + c.Housing.InHostels;
            var last = c.Council.History[^1];
            double netRes = (last.Income - last.Spending) / Math.Max(1, c.Pop.Count);
            double wage = c.Labour.WageIndex.Average();
            long mem = GC.GetTotalMemory(true);
            mems[year] = mem;
            peakPop = Math.Max(peakPop, c.Pop.Count);
            double un = c.UnemploymentRate;
            var j = c.Justice;
            Console.WriteLine($"      {year,4}  {c.Pop.Count,6:N0}  {un * 100,4:F1}%  {filled * 100.0 / Math.Max(1, jobs),9:F0}%  {open * 100.0 / Math.Max(1, open + closed),8:F0}%  £{c.Council.Funds / 1e6,6:F0}m  £{netRes,5:F0}  {c.Housing.RentIndex,4:F2}  {wage,4:F2}  {homeless,8}  {j.CrimeRate,8:F0}  {(j.Recorded > 0 ? j.Solved * 100.0 / j.Recorded : 0),5:F0}%  {j.Prisoners + j.OutOfTown,6}  {c.Life.AvgHappiness,5:F0}  {c.Council.Approval,8:F0}  {mem / 1e6,5:F0} MB  {c.Pop.Persons.Count:N0}");
            if (c.Pop.Count < startPop * 0.8 || c.Pop.Count > startPop * 1.5) problems.Add($"y{year}: population {c.Pop.Count}");
            if (year > 1 && (un > 0.16 || un < 0.003)) problems.Add($"y{year}: unemployment {un:P1}");
            if (open < (open + closed) * 0.85) problems.Add($"y{year}: only {open}/{open + closed} businesses open");
            if (homeless > c.Pop.Count * 0.015) problems.Add($"y{year}: {homeless} homeless");
            if (year > 1 && (j.CrimeRate < 10 || j.CrimeRate > 120)) problems.Add($"y{year}: crime {j.CrimeRate:F0}/1k");
            if (c.Life.AvgHappiness < 45 || c.Life.AvgHappiness > 85) problems.Add($"y{year}: happiness {c.Life.AvgHappiness:F0}");
            if (wage < 0.86 || wage > 1.34) problems.Add($"y{year}: wages {wage:F2}");
        }
        long memEnd = mems[20];
        double perPerson = memEnd / (double)c.Pop.Count;
        Console.WriteLine($"      20 years in {sw.Elapsed.TotalMinutes:F1} min; memory {mems[2] / 1e6:F0} → {mems[9] / 1e6:F0} MB (years 2–9), {mems[11] / 1e6:F0} → {mems[20] / 1e6:F0} MB (years 11–20, after reloading), {perPerson / 1e3:F1} KB per resident; " +
                          $"person slots {c.Pop.Persons.Count:N0} (peak population {peakPop:N0}, {c.Pop.Recycled:N0} slots reused)");
        Console.WriteLine($"      totals: {c.Market.Closures} closures, {c.Market.Openings} openings, {c.Housing.Evictions} evictions, {c.Justice.Recorded:N0} crimes, {c.Justice.Convicted:N0} convictions, {c.Labour.Promotions:N0} promotions");
        foreach (var p in problems.Take(12)) Console.WriteLine("      problem: " + p);
        Assert.True(problems.Count == 0, $"{problems.Count} out-of-range readings (first: {problems.FirstOrDefault()})");
        Assert.True(mems[9] < mems[2] * 1.35 && mems[20] < mems[11] * 1.35, $"memory stays flat ({mems[2] / 1e6:F0}->{mems[9] / 1e6:F0}, {mems[11] / 1e6:F0}->{mems[20] / 1e6:F0} MB)");
        Assert.True(perPerson < 3000, $"memory per resident {perPerson:F0} bytes");
        Assert.True(c.Pop.Persons.Count < peakPop * 1.45, $"person slots are reused ({c.Pop.Persons.Count} for a peak of {peakPop})");
    }
}
