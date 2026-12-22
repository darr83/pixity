using Millbrook.Core;
using Millbrook.Leisure;
using Millbrook.Roads;
using Millbrook.Save;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Tests;

/// <summary>A new game from the empty valley: demand, daily money, milestones, the small-town services and saving them.</summary>
public static class NewTownTests
{
    static City Load(City c, int version = 0)
    {
        var ms = new MemoryStream();
        if (version == 0) SaveGame.Save(c, ms); else SaveGame.Save(c, ms, version);
        ms.Position = 0;
        return SaveGame.Load(ms);
    }

    static NewTownReport.Player Play(int months, City c = null)
    {
        c ??= StartingMap.Create(new CitySettings { FastForward = true });
        var p = new NewTownReport.Player(c);
        p.Start();
        Months(p, months);
        return p;
    }

    static void Months(NewTownReport.Player p, int months)
    {
        for (int m = 0; m < months; m++)
        {
            p.Month();
            p.C.RunFor(GameClock.At((p.C.Clock.Day / 30 + 1) * 30, 0.5) - p.C.Clock.Seconds);
        }
    }

    /// <summary>The new-game gate: twenty months of sensible play gives a solvent, growing small town.</summary>
    [Test]
    public static void ANewTownGrowsAndPaysItsWay()
    {
        var p = Play(3);
        var c = p.C;
        Assert.True(c.Pop.Count >= 100, $"settlers come in the first months ({c.Pop.Count})");
        double lowest = double.MaxValue;
        for (int m = 3; m < 20; m++) { Months(p, 1); lowest = Math.Min(lowest, c.Council.Funds); }
        Assert.True(lowest > 0, $"the council never runs out of money (lowest £{lowest:N0})");
        Assert.True(c.Pop.Count > 1000, $"over a thousand people after twenty months ({c.Pop.Count})");
        var last = c.Council.History.TakeLast(6).ToList();
        double running = last.Average(m => m.Income - m.Spending - m.LotSales - m.LoanIn - m.GrowthGrants + m.RoadBuilding + m.ServiceBuilding);
        Assert.True(running > 0, $"day-to-day running is in surplus (£{running:N0} a month)");
        Assert.True(c.Life.AvgHappiness > 45, $"people are content ({c.Life.AvgHappiness:F0})");
        Assert.True(c.Milestones.Reached >= 3, $"milestones passed: {c.Milestones.Reached}");
        double grants = c.Council.History.Append(c.Council.Current).Sum(m => m.GrowthGrants);
        Assert.True(Math.Abs(grants - Milestones.All.Take(c.Milestones.Reached).Sum(m => m.Grant)) < 1, $"each milestone paid its grant once (£{grants:N0})");
    }

    [Test]
    public static void MoneyMovesDailyAndTheMonthAddsUp()
    {
        var c = Play(4).C;
        // Play stops just after a month end, so the next month's accounts must explain every pound of change.
        double opening = c.Council.Funds - c.Council.PaidOnAccount;
        var balances = new HashSet<double>();
        int months = c.Council.History.Count;
        while (c.Council.History.Count == months) { balances.Add(c.Council.PaidOnAccount); c.RunFor(86400); }
        Assert.True(balances.Count > 20, $"money moves every day ({balances.Count} different balances)");
        var done = c.Council.History[^1];
        double change = c.Council.Funds - c.Council.PaidOnAccount - opening;
        Assert.True(Math.Abs(change - (done.Income - done.Spending)) < 2_000, $"the accounts explain the change in funds (£{change:N0} against £{done.Income - done.Spending:N0})");
    }

    /// <summary>The "a month" figure in the top bar has to be believable from the first morning, and after loading.</summary>
    [Test]
    public static void TheForecastIsCloseToTheAccounts()
    {
        var c = Phase6Tests.Town();
        c.RunFor(2 * 86400);
        double first = c.MonthlyForecast;
        c.RunFor(GameClock.At(30, 0.5) - c.Clock.Seconds);
        var m = c.Council.History[^1];
        double income = m.CouncilTax + m.SocialRents + m.BusinessRates + m.Grants + m.UtilityBills;
        c.RefreshForecast();
        double after = c.MonthlyForecast;
        Assert.True(Math.Abs(first - after) < income * 0.12, $"the first month's forecast £{first:N0} is near the real figure £{after:N0} (income £{income:N0})");
        var d = Load(c);
        d.RefreshForecast();
        Assert.True(Math.Abs(d.MonthlyForecast - after) < income * 0.03, $"loading doesn't change the forecast (£{after:N0}, then £{d.MonthlyForecast:N0})");
    }

    [Test]
    public static void DemandFollowsTheTown()
    {
        var c = BuildToolTests.Open();
        c.UpdateDemand();
        Assert.True(c.Wants.Homes >= 0.7, "the first settlers want homes");
        Assert.Equal(0.0, c.Wants.Offices, "no firm wants an office in an empty valley");

        c = Play(12).C;
        c.UpdateDemand();
        int shops = c.Zones.Buildings.Count(b => b.Alive && b.Style == Style.Shops && b.State != BuildState.Planned);
        Assert.True(shops <= 6 + c.Pop.Count / City.ResidentsPerShop, $"no more shops than the people can keep busy ({shops} for {c.Pop.Count})");
        foreach (var (v, why, what) in new[] { (c.Wants.Homes, c.Wants.HomesWhy, "homes"), (c.Wants.Shops, c.Wants.ShopsWhy, "shops"), (c.Wants.Offices, c.Wants.OfficesWhy, "offices"), (c.Wants.Industry, c.Wants.IndustryWhy, "industry") })
        {
            Assert.True(v is >= 0 and <= 1, $"demand for {what} is between 0 and 1 ({v})");
            Assert.True(why.Length > 10, $"demand for {what} is explained");
        }
    }

    [Test]
    public static void SmallTownServicesWork()
    {
        var c = Play(8).C;
        c.Council.Funds += 20_000_000;
        var p = new NewTownReport.Player(c);
        var o = StartingMap.ValleyEnd;
        double sewage = c.Utilities.SewageCapacity;
        foreach (var t in new[] { ServiceType.GridConnection, ServiceType.SolarFarm, ServiceType.SmallSewage, ServiceType.CommunitySchool })
            Assert.NotNull(p.Service(t, o + new System.Numerics.Vector2(-60, -100)), $"{t} can be built ({c.LastMessage})");
        c.RunFor(60 * 86400);
        Assert.True(c.Utilities.SewageCapacity > sewage, "the reed beds add sewage capacity");
        Assert.True(c.Utilities.PowerSupplyKw >= 6000, $"the grid link supplies power ({c.Utilities.PowerSupplyKw:F0} kW)");
        int older = c.Pop.Persons.Count(x => x.Alive && x.Age is >= 12 and <= 15);
        int enrolled = c.Pop.Persons.Count(x => x.Alive && x.Age is >= 12 and <= 15 && x.School >= 0 && c.Zones.Buildings[x.School].Service == ServiceType.CommunitySchool);
        Assert.True(older > 0 && enrolled > 0, $"older children go to the community school ({enrolled} of {older})");
    }

    [Test]
    public static void SavesKeepMilestonesAndMoney()
    {
        var c = Play(5).C;
        c.RunFor(5 * 86400);
        var d = Load(c);
        Assert.True(d.Milestones.Active, "still playing for milestones");
        Assert.Equal(c.Milestones.Reached, d.Milestones.Reached, "milestones");
        Assert.Equal(c.Council.PaidOnAccount, d.Council.PaidOnAccount, "paid on account");
        Assert.Equal(c.Council.Funds, d.Council.Funds, "funds");
        Assert.Equal(c.Council.History.Sum(m => m.GrowthGrants), d.Council.History.Sum(m => m.GrowthGrants), "grants in the accounts");
        c.RunFor(40 * 86400); d.RunFor(40 * 86400);
        Assert.Equal(c.Milestones.Reached, d.Milestones.Reached, "no milestone is paid twice after loading");

        var old = Load(c, 8);
        Assert.False(old.Milestones.Active, "a version 8 save has no milestones to play for");
        Assert.Equal(0.0, old.Council.PaidOnAccount, "and nothing paid on account");
        Assert.Equal(c.Pop.Count, old.Pop.Count, "people in the old save");
        old.RunFor(35 * 86400);
        Assert.True(old.Pop.Count > 50 && double.IsFinite(old.Council.Funds), "an old save plays on");
    }

    /// <summary>What "skip ahead" does in the game: fast-forward for a while, then drive every trip again.</summary>
    [Test]
    public static void SkippingAheadAndPlayingOn()
    {
        var c = Play(4).C;
        Assert.True(c.Settings.FastForward, "starts in fast-forward");
        int people = c.Pop.Count;
        var d = Load(c); d.Settings.FastForward = false;
        d.RunFor(12 * 3600);
        Assert.True(Math.Abs(d.Pop.Count - people) < 80, $"the town carries on after a skip ({people}, now {d.Pop.Count})");
        Assert.True(d.Pop.Persons.Any(x => x.Alive && x.Employed), "people still have jobs");
    }
}
