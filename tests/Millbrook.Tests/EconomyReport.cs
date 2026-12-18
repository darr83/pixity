using Millbrook;
using Millbrook.Economy;
using Millbrook.People;
using Millbrook.Society;

namespace Millbrook.Tests;

public static class EconomyReport
{
    public static string Line(City c)
    {
        var (open, closed, rev, profit) = c.Market.Totals();
        var co = c.Council;
        var last = co.History.Count > 0 ? co.History[^1] : null;
        var w = c.Welfare; var h = c.Housing; var j = c.Justice;
        int jobs = c.Zones.Buildings.Where(b => b.Alive).Sum(b => b.Jobs);
        return $"{c.Clock.Format()} pop {c.Pop.Count:N0} emp {c.Pop.Employed:N0} unemp {c.UnemploymentRate * 100:F1}% jobs {jobs:N0} vac {c.Zones.Buildings.Where(b => b.Alive).Sum(b => b.VacantJobs):N0} comm {c.Labour.Commuters} out {c.Labour.OutCommuters} | biz {open}/{open + closed} rev £{rev / 1e6:F2}m prof £{profit / 1e6:F2}m sp {c.Market.SpendingPower:F2} | " +
               $"rent {h.RentIndex:F2} price {h.PriceIndex:F2} vacP {h.VacancyPrivate * 100:F1}% wait {h.WaitingList} rough {h.RoughSleepers} hostel {h.InHostels} evict {h.Evictions} | debt {w.InDebt} arrears {w.InArrears} claim {w.Claimants} | " +
               $"crime {j.CrimeRate:F0}/1k solved {j.Solved}/{j.Recorded} court {j.BacklogMagistrates}+{j.BacklogCrown} pris {j.Prisoners}+{j.OutOfTown} | happy {c.Life.AvgHappiness:F0} appr {co.Approval:F0} | funds £{co.Funds / 1e6:F2}m net £{(last == null ? 0 : (last.Income - last.Spending) / 1e3):F0}k | wage idx {string.Join(",", c.Labour.WageIndex.Select(x => x.ToString("F2")))} | slots {c.Pop.Persons.Count:N0}/{c.Pop.Households.Count:N0}";
    }

    public static string Budget(City c)
    {
        var m = c.Council.History.Count > 0 ? c.Council.History[^1] : null;
        if (m == null) return "";
        return $"  income: ctax {m.CouncilTax / 1e3:F0}k soc {m.SocialRents / 1e3:F0}k rates {m.BusinessRates / 1e3:F0}k grants {m.Grants / 1e3:F0}k util {m.UtilityBills / 1e3:F0}k fares {m.Fares / 1e3:F0}k park {m.ParkingFees / 1e3:F0}k welfGrant {m.WelfareGrant / 1e3:F0}k pol+ {m.PolicyIncome / 1e3:F0}k\n" +
               $"  spend: upkeep {string.Join(",", m.ServiceUpkeep.Select(x => (x / 1e3).ToString("F0")))}k roads {m.RoadUpkeep / 1e3:F0}k socUp {m.SocialUpkeep / 1e3:F0}k benefits {m.Benefits / 1e3:F0}k policy {m.PolicyCosts / 1e3:F0}k conc {m.Concessions / 1e3:F0}k fleet {m.FleetCosts / 1e3:F0}k build {(m.ServiceBuilding + m.RoadBuilding) / 1e3:F0}k funerals {m.Funerals / 1e3:F0}k\n" +
               $"  welfare: jsa {c.Welfare.PaidJobseeker / 1e3:F0}k housing {c.Welfare.PaidHousing / 1e3:F0}k child {c.Welfare.PaidChild / 1e3:F0}k sick {c.Welfare.PaidSickness / 1e3:F0}k ctr {c.Welfare.CtReduction / 1e3:F0}k unpaidCT {c.Welfare.CouncilTaxUnpaid / 1e3:F0}k median income £{c.Welfare.MedianIncome:F0} disp £{c.Welfare.AvgDisposable:F0}";
    }

    public static string Detail(City c)
    {
        var sb = new System.Text.StringBuilder();
        var bySector = c.Market.All.Where(x => c.Zones.Buildings[x.Building].Business == x.Id).GroupBy(x => x.Sector);
        foreach (var g in bySector)
            sb.AppendLine($"  {g.Key}: open {g.Count(x => x.Open)}/{g.Count()} avg rev £{g.Where(x => x.Open).Select(x => x.LastRevenue).DefaultIfEmpty().Average():F0} profit £{g.Where(x => x.Open).Select(x => x.LastProfit).DefaultIfEmpty().Average():F0} cust {g.Where(x => x.Open).Select(x => x.LastCustomers).DefaultIfEmpty().Average():F0} stock {g.Where(x => x.Open).Select(x => x.Stock).DefaultIfEmpty().Average():F1} loss {g.Count(x => x.Open && x.LossMonths > 0)}");
        var reasons = c.Pop.Persons.Where(p => p.Alive && p.IsWorkingAge && !p.Employed && p.School < 0 && p.Available).GroupBy(p => p.LostJob).Select(g => $"{g.Key} {g.Count()}");
        sb.AppendLine("  unemployed by reason: " + string.Join(", ", reasons));
        var ten = c.Pop.Households.Where(h => h.Alive).GroupBy(h => h.Tenure).Select(g => $"{g.Key} {g.Count()}");
        sb.AppendLine("  tenure: " + string.Join(", ", ten));
        sb.AppendLine($"  freight yesterday {c.Freight.DeliveriesYesterday} imports {c.Freight.ImportsYesterday} exports {c.Freight.ExportsYesterday} on road {c.Freight.OnRoad}; closures {c.Market.Closures} openings {c.Market.Openings} redundancies {c.Market.Redundancies}; hired {c.Labour.Hired} dismissed {c.Labour.Dismissals} contracts {c.Labour.ContractsEnded} promotions {c.Labour.Promotions}");
        sb.AppendLine($"  justice: recorded {c.Justice.Recorded} solved {c.Justice.Solved} convicted {c.Justice.Convicted} unsolved {c.Justice.Unsolved} dropped {c.Justice.Dropped} reoffences {c.Justice.Reoffences} probation {c.Justice.OnProbation} confidence {c.Justice.Confidence:F0}; by type " + string.Join(",", Enum.GetValues<CrimeType>().Select(t => $"{t} {c.Justice.Cases.Count(k => k.Type == t)}")));
        sb.AppendLine($"  housing: moves {c.Housing.Moves} evictions {c.Housing.Evictions} left {c.Housing.LeftCity} allocations {c.Housing.Allocations} overcrowded {c.Housing.Overcrowded}; ages " + string.Join(",", c.Pop.Persons.Where(p => p.Alive).GroupBy(p => p.Age / 10 * 10).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        sb.AppendLine($"  births {c.Pop.History.Sum(d => d.Births)} deaths {c.Pop.History.Sum(d => d.Deaths)} (last 60 days); recycled {c.Pop.Recycled}; memory {GC.GetTotalMemory(false) / 1e6:F0} MB");
        return sb.ToString();
    }
}

public static class MemProbe
{
    static City _keep;
    static WeakReference Make(bool save, bool run, bool load = false)
    {
        var c = EconomyTests.Town();
        if (run) c.RunFor(5 * 86400);
        if (save) { var ms = new MemoryStream(); Save.SaveGame.Save(c, ms); if (load) { ms.Position = 0; _keep = Save.SaveGame.Load(ms); } }
        return new WeakReference(c);
    }
    public static void Run()
    {
        foreach (var (save, run, load) in new[] { (true, true, false), (true, true, true) })
        {
            var wr = Make(save, run, load);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Console.WriteLine($"save={save} run={run} load={load}: city still alive = {wr.IsAlive}, memory {GC.GetTotalMemory(true) / 1e6:F0} MB");
        }
    }
}
