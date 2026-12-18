using System.Diagnostics;
using Millbrook.Core;
using Millbrook.People;
using Millbrook.Save;
using Millbrook.Services;

namespace Millbrook.Tests;

public static class ServiceTests
{
    static City _town;
    /// <summary>The demo town with its services, built once and shared by the quick checks.</summary>
    static City Town()
    {
        if (_town != null) return _town;
        _town = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(_town);
        _town.Settings.FastGrowth = false;
        _town.StartDay();
        return _town;
    }

    [Test]
    public static void DemoTownHasEveryKindOfService()
    {
        var c = Town();
        foreach (var t in new[] { ServiceType.PrimarySchool, ServiceType.SecondarySchool, ServiceType.College, ServiceType.GpSurgery, ServiceType.Hospital,
                                  ServiceType.FireStation, ServiceType.PoliceStation, ServiceType.AmbulanceStation, ServiceType.FuneralDirector,
                                  ServiceType.Cemetery, ServiceType.Crematorium, ServiceType.GasPowerStation, ServiceType.WaterPumping, ServiceType.WasteDepot })
            Assert.True(c.Services.Built(t).Any(), $"town has a {t}");
        Assert.True(c.Utilities.Unpowered == 0, $"every building has power ({c.Utilities.Unpowered} without)");
    }

    [Test]
    public static void ServiceNeedsTheRightGround()
    {
        var c = Helpers.FlatCity(200);
        c.BuildRoad(new(100, 400), null, new(700, 400), Roads.RoadType.Street);
        Assert.True(c.PlaceService(ServiceType.WaterPumping, new(400, 440)) == null, "a pumping station needs a river or lake");
        Assert.True(c.PlaceService(ServiceType.PrimarySchool, new(400, 445)) != null, c.LastMessage);
        Assert.True(c.PlaceService(ServiceType.PrimarySchool, new(400, 445)) == null, "two buildings can't share a plot");
    }

    [Test]
    public static void SaveKeepsServicesAndLifeStories()
    {
        var c = Town();
        var ms = new MemoryStream();
        SaveGame.Save(c, ms);
        ms.Position = 0;
        var d = SaveGame.Load(ms);
        Assert.True(d.Services.States.Count == c.Services.States.Count, "service buildings survive");
        var p = c.Pop.Persons.First(x => x.Alive && x.School >= 0);
        var q = d.Pop.Persons[p.Id];
        Assert.True(q.School == p.School && q.Gp == p.Gp && q.Life.Count == p.Life.Count, "school, GP and life story survive");
        Assert.True(Math.Abs(d.Council.TaxRate - c.Council.TaxRate) < 1e-9, "tax rate survives");
    }
}

public static class Phase3Gate
{
    static bool Has(Person p, string text) => p.Life.Any(e => e.Text.Contains(text));

    static void RunDays(City c, double days, Func<bool> until = null)
    {
        double end = c.Clock.Seconds + days * 86400;
        while (c.Clock.Seconds < end) { c.Tick(); if (until != null && c.Clock.Seconds % 600 == 0 && until()) return; }
    }

    /// <summary>Phase 3 gate: a sim is born, schooled, employed, treated and buried.</summary>
    [Test(Slow = true)]
    public static void Phase3_BornSchooledEmployedTreatedBuried()
    {
        var sw = Stopwatch.StartNew();
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c);
        c.Settings.FastGrowth = false;
        c.StartDay();

        // born: a mother due tomorrow goes into labour and gives birth in hospital
        var mum = c.Pop.Persons.First(p => p.Alive && p.Female && p.Age is >= 24 and <= 36 && p.PregnantDue < 0 && p.Available &&
                                           c.Pop.Households[p.Household].Members.Count(m => c.Pop.Persons[m].IsAdult) == 2);
        mum.PregnantDue = c.Clock.Day + 1;
        Person kid = null;
        c.Health.BabyBorn += b => { if (b.Household == mum.Household) kid = b; };
        RunDays(c, 4, () => kid != null);
        Assert.True(kid != null, "the baby was born");
        Console.WriteLine($"      {kid.Name}: {kid.Life[0].Text}");
        Assert.True(Has(kid, "Born at Millbrook General Hospital"), "born in the hospital");

        // schooled: at four they start primary school and are taken there
        bool atSchool = false;
        c.Pop.Arrived += (p, t) => { if (p == kid && t.Purpose == Purpose.School) atSchool = true; };
        kid.Age = 4; kid.BirthDay = c.Clock.Day - 4 * 365 - 50; kid.Attainment = 5;
        RunDays(c, 6, () => atSchool);
        Assert.True(kid.School >= 0 && c.Zones.Buildings[kid.School].Service == ServiceType.PrimarySchool, "enrolled at primary school");
        Assert.True(atSchool, "arrived at school on a school day");

        // exams: GCSEs at 16 and A-levels at 18
        kid.Age = 15; kid.BirthDay = c.Clock.Day + 1 - 16 * 365; kid.Attainment = 66;
        RunDays(c, 2);
        Assert.True(kid.Age == 16 && Has(kid, "Passed GCSEs") && kid.Edu >= 1, "passed GCSEs");
        kid.Age = 17; kid.BirthDay = c.Clock.Day + 1 - 18 * 365; kid.Attainment = 62;
        RunDays(c, 2);
        Assert.True(kid.Age == 18 && Has(kid, "Passed A-levels") && kid.Edu >= 2 && kid.School < 0, "passed A-levels and left school");

        // employed
        RunDays(c, 6, () => kid.Job >= 0);
        Assert.True(kid.Job >= 0, "found a job");

        // treated: falls seriously ill, sees the GP, is referred and treated in hospital
        kid.Condition = Condition.Serious; kid.ConditionDays = 0;
        RunDays(c, 30, () => Has(kid, "Treated and sent home") || Has(kid, "Sent home"));
        Assert.True(Has(kid, "Saw the GP"), "saw the GP");
        Assert.True(Has(kid, "Admitted to Millbrook General Hospital"), "admitted to hospital");
        Assert.True(Has(kid, "sent home") || Has(kid, "Sent home"), "discharged");

        // buried: dies, is collected by the funeral director and laid to rest after a funeral
        var home = c.Pop.Households[kid.Household].Home;
        c.DeathCare.Die(kid, kid.Location >= 0 ? kid.Location : home, "an accident");
        var rec = c.DeathCare.Records.Last(r => r.Person == kid.Id);
        RunDays(c, 16, () => rec.Stage == DeathStage.Done);
        Assert.True(rec.Stage == DeathStage.Done && (Has(kid, "Buried at") || Has(kid, "Cremated at")), "laid to rest");

        foreach (var e in kid.Life) Console.WriteLine($"        {GameClock.Epoch.AddDays(e.Day):d MMM yyyy}  {e.Text}");
        Console.WriteLine($"      {sw.Elapsed.TotalSeconds:F0}s real, {c.Clock.Day} game days");
    }

    /// <summary>Phase 3 gate, part 2: the whole town's services keep up for four months.</summary>
    [Test(Slow = true)]
    public static void Phase3_TownServicesFor120Days()
    {
        var sw = Stopwatch.StartNew();
        var c = new City(new CitySettings { FastGrowth = true });
        DemoTown.Build(c);
        c.Settings.FastGrowth = false;
        c.StartDay();
        int pop0 = c.Pop.Count;
        double fundsLow = double.MaxValue;
        for (int d = 0; d < 120; d++)
        {
            RunDays(c, 1);
            fundsLow = Math.Min(fundsLow, c.Council.Funds);
            if (d == 60)
            {
                // save and load halfway through: everything carries on
                var ms = new MemoryStream(); SaveGame.Save(c, ms); ms.Position = 0;
                c = SaveGame.Load(ms);
            }
            if (d % 20 == 19) Console.WriteLine("      " + Report.Line(c));
        }
        var hist = c.Pop.History.Where(h => h.Day > 61).ToList();
        var schoolDays = hist.Where(h => h.SchoolExpected > 0).ToList();
        var workDays = hist.Where(h => h.WorkExpected > 1000).ToList();
        int births = c.Pop.History.Sum(h => h.Births), deaths = c.Pop.History.Sum(h => h.Deaths);
        double school = schoolDays.Sum(h => h.SchoolArrived) / (double)Math.Max(1, schoolDays.Sum(h => h.SchoolExpected));
        double work = workDays.Sum(h => h.WorkArrived) / (double)Math.Max(1, workDays.Sum(h => h.WorkExpected));
        var e = c.Emergency;
        Console.Write(Report.Full(c).Split('\n').Take(5).Aggregate("", (a, l) => a + "      " + l + "\n"));
        Console.WriteLine($"      pop {pop0} → {c.Pop.Count}, births {births}, deaths {deaths}, school attendance {school:P1}, work {work:P1}, lowest funds £{fundsLow:N0}, {sw.Elapsed.TotalSeconds:F0}s real");
        Assert.True(births > 15 && deaths > 3, "people are born and die");
        Assert.True(school > 0.95, "95% of pupils reach school (after loading a save too)");
        Assert.True(work > 0.95, "95% of workers reach work");
        Assert.True(c.Education.Unplaced < c.Pop.Count * 0.02, "almost every child has a school place");
        Assert.True(c.Health.AvgGpWaitDays < 5, "GP waits under a week");
        Assert.True(e.AvgResponseMin(IncidentType.Fire) is > 0 and < 10 && e.AvgResponseMin(IncidentType.Medical) is > 0 and < 10, "fire and ambulance arrive within 10 minutes");
        Assert.True(c.DeathCare.Waiting <= 6, "funerals keep up");
        Assert.True(c.DeathCare.Burials + c.DeathCare.Cremations >= deaths - 8, "the dead are buried or cremated");
        Assert.True(c.Utilities.Unpowered == 0 && c.Utilities.Unwatered == 0, "power and water reach every building");
        Assert.True(c.Utilities.BinRounds > 300, "bins are collected");
        Assert.True(fundsLow > 0, "the council stays solvent");
    }
}
