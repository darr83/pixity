using Millbrook.Core;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook;

/// <summary>What the town wants more of right now, and why. Worked out each morning; drives building and the HUD's bars.</summary>
public sealed class DemandState
{
    /// <summary>0 (enough already) to 1 (build more now).</summary>
    public double Homes = 0.3, Shops = 0.3, Offices = 0.1, Industry = 0.3;
    public string HomesWhy = "", ShopsWhy = "", OfficesWhy = "", IndustryWhy = "";
    /// <summary>Jobs' worth of new offices and industry the town could staff. Building work stops when it runs out.</summary>
    public double OfficeRoom, IndustryRoom, ShopRoom;
    public double Commercial => Math.Max(Shops, Offices);
}

public sealed partial class City
{
    public readonly DemandState Wants = new();

    /// <summary>Until a new town has this many people, settlers come whatever the town can offer yet.</summary>
    const int Founders = 150;

    /// <summary>One shop unit for this many residents is about what the tills can stand.</summary>
    public const double ResidentsPerShop = 38;

    /// <summary>
    /// Works out demand for shops, offices and industry from the people who live here: shops follow
    /// customers; offices follow people with A-levels or better who need work; factories and warehouses
    /// follow everyone else who needs work. A few posts are always wanted, so a new town can start.
    /// </summary>
    public void UpdateDemand()
    {
        int shops = 0, offices = 0, vacOffice = 0, vacInd = 0, comingOffice = 0, comingInd = 0, homes = 0, vacantHomes = 0, plannedHomes = 0;
        foreach (var b in Zones.Buildings)
        {
            if (!b.Alive || b.IsService) continue;
            var zone = StyleInfo.Get(b.Style).Zone;
            bool started = b.State != BuildState.Planned;
            if (b.Style == Style.Shops) { if (started) shops++; }
            else if (zone == ZoneType.Commercial)
            {
                if (b.State == BuildState.Built) { offices++; vacOffice += b.VacantJobs; } else if (started) comingOffice += b.Jobs;
            }
            else if (zone == ZoneType.Industrial)
            {
                if (b.State == BuildState.Built) vacInd += b.VacantJobs; else if (started) comingInd += b.Jobs;
            }
            if (zone == ZoneType.Residential)
            {
                if (b.State == BuildState.Built) { homes += b.Homes; vacantHomes += b.VacantHomes; } else plannedHomes += b.Homes;
            }
        }
        int skilled = 0, manual = 0;
        foreach (var p in Pop.Persons)
        {
            if (!p.Available || p.Employed || !p.IsWorkingAge || p.School >= 0 || p.AwayUntil >= 0 || p.RetrainUntil >= 0) continue;
            if (p.Edu >= 2) skilled++; else manual++;
        }
        int people = Pop.Count;
        double starter = 40 + people * 0.05;   // posts that newcomers and commuters would take

        double shopTarget = 5 + people / ResidentsPerShop;
        Wants.ShopRoom = shopTarget - shops;
        Wants.Shops = Math.Clamp(Wants.ShopRoom / Math.Max(5, shopTarget * 0.35), 0, 1);
        Wants.ShopsWhy = Wants.ShopRoom <= 0 ? $"{shops} shops is plenty for {people:N0} people" : $"{people:N0} people could keep about {shopTarget:F0} shops busy; there are {shops}";

        Wants.OfficeRoom = skilled + starter - vacOffice - comingOffice;
        Wants.Offices = people < 150 ? 0 : Math.Clamp(Wants.OfficeRoom / (60 + people * 0.05), 0, 1);
        if (people < 150) Wants.OfficeRoom = 0;
        Wants.OfficesWhy = people < 150 ? "Firms want a town of at least 150 people first" : vacOffice + comingOffice > skilled + starter ? $"{vacOffice + comingOffice:N0} office jobs are already empty or on the way" : $"{skilled:N0} people with A-levels or better are looking for work";

        Wants.IndustryRoom = manual + starter - vacInd - comingInd;
        Wants.Industry = Math.Clamp(Wants.IndustryRoom / (60 + people * 0.05), 0, 1);
        Wants.IndustryWhy = Wants.IndustryRoom <= 0 ? $"{vacInd + comingInd:N0} factory and warehouse jobs are already empty or on the way" : $"{manual:N0} people without A-levels are looking for work";

        Wants.Homes = vacantHomes + plannedHomes > Math.Max(30, homes * 0.12) ? Math.Min(Demand, 0.25) : Demand;
        bool founding = Milestones.Active && people < Founders;
        if (founding && vacantHomes + plannedHomes < 60) { Wants.Homes = Math.Max(Wants.Homes, 0.7); Wants.HomesWhy = "The first settlers are waiting for somewhere to live"; return; }
        Wants.HomesWhy = vacantHomes + plannedHomes > Math.Max(30, homes * 0.12) ? $"{vacantHomes + plannedHomes:N0} homes are empty or still to be built" :
            Demand > 0.6 ? "People want to move in: there's work and the town is well liked" : Demand > 0.3 ? "A steady stream of people want to move in" :
            Life.AvgHappiness < 50 ? "People are put off: residents aren't happy" : "Few people want to move here: more jobs would bring them";
    }

    /// <summary>The chance today that a pegged-out lot starts building, from the demand for what it is.</summary>
    double StartChance(Building b)
    {
        var info = StyleInfo.Get(b.Style);
        double want = b.IsService ? 1 : info.Zone switch
        {
            ZoneType.Residential => 0.12 + (Milestones.Active && Pop.Count < Founders ? Math.Max(Demand, 0.7) : Demand) * 0.88,
            ZoneType.Industrial => Wants.IndustryRoom > 0 ? 0.25 + Wants.Industry * 0.75 : 0,
            _ => b.Style == Style.Shops ? (Wants.ShopRoom > 0 ? 0.25 + Wants.Shops * 0.75 : 0) : Wants.OfficeRoom > 0 ? 0.25 + Wants.Offices * 0.75 : 0,
        };
        return want * Math.Clamp(b.LandValue, 0.5, 1.5);
    }

    void OnStarted(Building b)
    {
        if (b.IsService) return;
        if (b.Style == Style.Shops) Wants.ShopRoom--;
        else if (StyleInfo.Get(b.Style).Zone == ZoneType.Commercial) Wants.OfficeRoom -= b.Jobs;
        else if (StyleInfo.Get(b.Style).Zone == ZoneType.Industrial) Wants.IndustryRoom -= b.Jobs;
    }

    /// <summary>Why a pegged-out lot is still empty, for the inspector.</summary>
    public string WaitingFor(Building b)
    {
        if (b.State == BuildState.Building) return $"Being built: {b.Progress * 100:F0}%";
        if (b.State != BuildState.Planned || b.IsService) return "";
        var (d, why) = StyleInfo.Get(b.Style).Zone switch
        {
            ZoneType.Residential => (Math.Max(Demand, 0.1), Wants.HomesWhy),
            ZoneType.Industrial => (Wants.Industry, Wants.IndustryWhy),
            _ => b.Style == Style.Shops ? (Wants.Shops, Wants.ShopsWhy) : (Wants.Offices, Wants.OfficesWhy),
        };
        return d <= 0 ? $"Waiting for demand: {why}" : $"A builder will start soon ({why.ToLower()[0]}{why[1..]})";
    }

    // ---------------------------------------------------------------- money through the month

    /// <summary>What the regular income and costs come to over a month at today's rates (building work and one-offs left out).</summary>
    public double MonthlyForecast { get; private set; }

    /// <summary>Each morning the council gets a thirtieth of the month's expected balance on account,
    /// so money moves every day; the month-end accounts settle the difference to the penny.</summary>
    void PayOnAccount()
    {
        MonthlyForecast = Council.Forecast(Zones, Roads.TotalLength(), Pop.Count, Services.MonthlyUpkeep(), Taxis.Licensed);
        Council.OnAccount(MonthlyForecast / 30);
    }

    public void RefreshForecast() => MonthlyForecast = Council.Forecast(Zones, Roads.TotalLength(), Pop.Count, Services.MonthlyUpkeep(), Taxis.Licensed);
}
