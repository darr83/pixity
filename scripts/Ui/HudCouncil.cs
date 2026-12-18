using Godot;
using Millbrook;
using Millbrook.Economy;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Society;
using Millbrook.Zoning;
using MillbrookGame.Tools;

namespace MillbrookGame.Ui;

/// <summary>Phase 5 screens: the council hub's Economy, Housing, Welfare, Justice and Policies pages,
/// and the inspector cards for businesses, lorries, households' money and the justice buildings.</summary>
public partial class Hud
{
    string _bizSort = "profit", _caseSort = "date";

    void CouncilPage(int tab)
    {
        switch (tab)
        {
            case 1: EconomyPage(); break;
            case 2: HousingPage(); break;
            case 3: WelfarePage(); break;
            case 4: JusticePage(); break;
            case 5: PoliciesPage(); break;
        }
    }

    GridContainer Grid(int cols)
    {
        var g = new GridContainer { Columns = cols };
        g.AddThemeConstantOverride("h_separation", 18);
        _budget.AddChild(g);
        return g;
    }

    void Fact(GridContainer g, string name, string value, Color? col = null)
    {
        UiKit.Label(g, name, 13);
        UiKit.Label(g, value, 13, col ?? UiKit.Mint);
    }

    void Head(string t) => UiKit.Label(_budget, t, 12, UiKit.Amber);

    // ---------------------------------------------------------------- economy

    void EconomyPage()
    {
        var c = _game.City; var lab = c.Labour; var m = c.Market;
        var (open, closed, rev, profit) = m.Totals();
        int jobs = c.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built).Sum(b => b.Jobs);
        int vac = c.Zones.Buildings.Where(b => b.Alive).Sum(b => b.VacantJobs);
        Head("JOBS");
        var g = Grid(4);
        Fact(g, "In work", $"{c.Pop.Employed:N0}");
        Fact(g, "Unemployment", $"{c.UnemploymentRate:P1}", c.UnemploymentRate > 0.08 ? UiKit.Red : c.UnemploymentRate > 0.05 ? UiKit.Amber : UiKit.Mint);
        Fact(g, "Jobs in the city", $"{jobs:N0}");
        Fact(g, "Vacancies", $"{vac:N0}");
        Fact(g, "Commuting in", $"{lab.Commuters:N0}");
        Fact(g, "Working outside", $"{lab.OutCommuters:N0}");
        Fact(g, "Hired this month", $"{lab.HiredMonth:N0}");
        Fact(g, "Promotions (total)", $"{lab.Promotions:N0}");
        var reasons = c.Pop.Persons.Where(p => p.Alive && p.IsWorkingAge && !p.Employed && p.School < 0 && p.Available && p.RetrainUntil < 0)
                         .GroupBy(p => p.LostJob).OrderByDescending(x => x.Count())
                         .Select(x => $"{Why(x.Key)} {x.Count():N0}");
        UiKit.Small(_budget, "Out of work because: " + string.Join(" · ", reasons));
        Head("WAGES BY OCCUPATION (market rate per month · index · vacancies)");
        var w = Grid(4);
        for (int o = 0; o < 8; o++)
        {
            UiKit.Label(w, BusinessInfo.OccupationNames[o], 13);
            UiKit.Label(w, $"£{BusinessInfo.BaseWage[o] * lab.WageIndex[o]:N0}", 13, UiKit.Mint);
            UiKit.Label(w, $"{lab.WageIndex[o] * 100:F0}%", 13, lab.WageIndex[o] > 1.05f ? UiKit.Amber : lab.WageIndex[o] < 0.95f ? UiKit.Blue : UiKit.Text);
            UiKit.Label(w, $"{lab.Vacancies[o]:N0} open", 13, UiKit.Muted);
        }
        Head("BUSINESSES");
        UiKit.Small(_budget, $"{open} trading, {closed} empty units · last month's takings £{rev:N0}, profit £{profit:N0} · {m.OpeningsMonth} opened and {m.ClosuresMonth} closed this month · " +
                             $"spending power {m.SpendingPower * 100:F0}% · demand for office work {m.OfficeDemand * 100:F0}%, for goods {m.ExportDemand * 100:F0}%");
        UiKit.Small(_budget, $"Goods yesterday: {c.Freight.DeliveriesYesterday} deliveries by van and lorry ({c.Freight.ImportsYesterday} imports, {c.Freight.ExportsYesterday} exports) · {c.Freight.OnRoad} on the road now");
        var sort = new HBoxContainer(); _budget.AddChild(sort);
        UiKit.Small(sort, "Sort by ");
        foreach (var k in new[] { "profit", "takings", "staff", "name" }) { var kk = k; UiKit.Button(sort, k, () => { _bizSort = kk; RebuildBudget(); }, _bizSort == k, 0); }
        var list = m.All.Where(x => c.Zones.Buildings[x.Building].Alive && c.Zones.Buildings[x.Building].Business == x.Id).ToList();
        list = _bizSort switch
        {
            "takings" => list.OrderByDescending(x => x.LastRevenue).ToList(),
            "staff" => list.OrderByDescending(x => c.Zones.Buildings[x.Building].Workers.Count).ToList(),
            "name" => list.OrderBy(x => x.Name).ToList(),
            _ => list.OrderByDescending(x => x.LastProfit).ToList(),
        };
        var t = Grid(5);
        foreach (var h in new[] { "Business", "Staff", "Takings", "Profit", "" }) UiKit.Label(t, h, 11, UiKit.Muted);
        foreach (var x in list.Take(10).Concat(list.Count > 14 ? list.TakeLast(4) : Enumerable.Empty<Business>()))
        {
            var b = c.Zones.Buildings[x.Building];
            var bid = b.Id;
            UiKit.Button(t, $"{x.Name} ({x.Info.Name.ToLower()})", () => Inspect(bid), false, 0);
            UiKit.Label(t, x.Open ? $"{b.Workers.Count + b.Outside}/{b.Jobs}" : "closed", 13);
            UiKit.Label(t, $"£{x.LastRevenue:N0}", 13);
            UiKit.Label(t, $"£{x.LastProfit:N0}", 13, x.LastProfit >= 0 ? UiKit.Mint : UiKit.Red);
            UiKit.Label(t, x.LossMonths >= 3 ? "struggling" : "", 12, UiKit.Red);
        }
    }

    static string Why(JobLoss r) => r switch
    {
        JobLoss.LeftEducation => "left school or university", JobLoss.Closure => "business closed", JobLoss.Redundancy => "made redundant",
        JobLoss.Dismissed => "dismissed", JobLoss.ContractEnded => "contract ended", JobLoss.Arrived => "new to the city",
        JobLoss.Prison => "out of prison", JobLoss.Health => "ill health", JobLoss.Retired => "retired", _ => "never worked",
    };

    void Inspect(int building)
    {
        var insp = _game.ToolList.OfType<InspectTool>().First();
        _game.SetTool(insp);
        insp.Vehicle = -1; insp.Stop = -1; insp.Walker = -1; insp.Follow = false; insp.Building = building;
        var p = _game.City.Zones.Buildings[building].Centre;
        _game.Cam.Target = new Vector3(p.X, _game.City.Terrain.HeightAt(p.X, p.Y), p.Y);
        _budgetPanel.Visible = false;
    }

    // ---------------------------------------------------------------- housing

    void HousingPage()
    {
        var c = _game.City; var h = c.Housing;
        Head("THE HOUSING MARKET");
        var g = Grid(4);
        Fact(g, "Rents", $"{h.RentIndex * 100:F0}% of normal", h.RentIndex > 1.2f ? UiKit.Red : UiKit.Mint);
        Fact(g, "House prices", $"{h.PriceIndex * 100:F0}% of normal", h.PriceIndex > 1.2f ? UiKit.Amber : UiKit.Mint);
        Fact(g, "Empty private homes", $"{h.VacancyPrivate:P1}", h.VacancyPrivate < 0.02f ? UiKit.Red : UiKit.Mint);
        Fact(g, "Empty council homes", $"{h.VacancySocial:P1}");
        Fact(g, "Renters' rent share", $"{h.RentShare:P0} of income", h.RentShare > 0.4f ? UiKit.Red : UiKit.Mint);
        Fact(g, "Overcrowded homes", $"{h.Overcrowded:N0}", h.Overcrowded > 0 ? UiKit.Amber : UiKit.Mint);
        Fact(g, "Moves this month", $"{h.MovesMonth:N0}");
        Fact(g, "Left the city this month", $"{h.LeftMonth:N0}");
        var ten = c.Pop.Households.Where(x => x.Alive).GroupBy(x => x.Tenure).ToDictionary(x => x.Key, x => x.Count());
        UiKit.Small(_budget, $"Owners {ten.GetValueOrDefault(HouseTenure.Owner):N0} · mortgages {ten.GetValueOrDefault(HouseTenure.Mortgage):N0} · private renters {ten.GetValueOrDefault(HouseTenure.PrivateRent):N0} · council tenants {ten.GetValueOrDefault(HouseTenure.SocialRent):N0}");
        Head("TYPICAL PRICES (average land value)");
        var p = Grid(4);
        foreach (var st in new[] { Style.Terrace, Style.Semi, Style.Detached, Style.Flats, Style.Tower })
        {
            var homes = c.Zones.Buildings.Where(b => b.Alive && b.Style == st && b.Tenure == Tenure.Private && b.State == BuildState.Built).ToList();
            if (homes.Count == 0) continue;
            float price = homes.Average(b => c.Housing.PriceOf(b)), rent = homes.Average(b => c.Housing.RentOf(b));
            UiKit.Label(p, StyleInfo.Get(st).Name, 13);
            UiKit.Label(p, $"£{price:N0}", 13, UiKit.Mint);
            UiKit.Label(p, $"£{rent:N0}/month", 13, UiKit.Mint);
            UiKit.Label(p, $"band {Housing.Band(price)} · £{Housing.BandTax(Housing.Band(price)) * c.Council.TaxRate:N0}", 12, UiKit.Muted);
        }
        Head("HOMELESSNESS AND COUNCIL HOUSING");
        var hg = Grid(4);
        Fact(hg, "Waiting list", $"{h.WaitingList:N0} households", h.WaitingList > 50 ? UiKit.Amber : UiKit.Mint);
        Fact(hg, "In hostels", $"{h.InHostels:N0} people", h.InHostels > 0 ? UiKit.Amber : UiKit.Mint);
        Fact(hg, "Sleeping rough", $"{h.RoughSleepers:N0} people", h.RoughSleepers > 0 ? UiKit.Red : UiKit.Mint);
        Fact(hg, "Evictions (total)", $"{h.Evictions:N0}");
        Fact(hg, "Council homes let", $"{h.Allocations:N0}");
        int hostelPlaces = c.Services.Built(ServiceType.Hostel).Count() * ServiceInfo.Get(ServiceType.Hostel).Capacity;
        Fact(hg, "Hostel places", $"{hostelPlaces} households");
        UiKit.Small(_budget, "Not enough homes means rising rents, overcrowding and people leaving. Zone more homes (the Social switch makes council housing for the waiting list), " +
                             "build hostels for families who lose their home, and fund housing support (Welfare) to stop evictions.");
        Stepper2("Council rent", c.Council.SocialRent, v => c.Council.SocialRent = v, 250, 700, 10, "/month", "£");
    }

    // ---------------------------------------------------------------- welfare

    void WelfarePage()
    {
        var c = _game.City; var w = c.Welfare;
        Head("BENEFIT LEVELS (100% = standard)");
        Slider("Jobseeker's", w.JobseekerLevel, v => w.JobseekerLevel = (float)v, 0.5, 1.5, 0.1, $"£{Welfare.Jobseeker * w.JobseekerLevel:N0}/month for each unemployed person signed on · {w.Claimants:N0} claimants · £{w.PaidJobseeker:N0} last month");
        Slider("Housing support", w.HousingLevel, v => w.HousingLevel = (float)v, 0.5, 1.5, 0.1, $"tops up low-income renters' rent; stops evictions · {w.HousingClaims:N0} households · £{w.PaidHousing:N0}");
        Slider("Child support", w.ChildLevel, v => w.ChildLevel = (float)v, 0.5, 1.5, 0.1, $"£{Welfare.Child * w.ChildLevel:N0} per child · {w.ChildClaims:N0} families · £{w.PaidChild:N0}");
        Slider("Sickness support", w.SicknessLevel, v => w.SicknessLevel = (float)v, 0.5, 1.5, 0.1, $"for people too ill to work (needs a GP) · {w.SickClaims:N0} · £{w.PaidSickness:N0}");
        var rules = new HBoxContainer(); _budget.AddChild(rules);
        UiKit.Label(rules, "Rules", 14).CustomMinimumSize = new Vector2(130, 0);
        UiKit.Button(rules, "Generous", () => { w.Generous = true; RebuildBudget(); }, w.Generous, 0);
        UiKit.Button(rules, "Strict", () => { w.Generous = false; RebuildBudget(); }, !w.Generous, 0);
        UiKit.Small(_budget, "   Generous keeps people housed and healthy but costs more; strict saves money but raises debt, crime and people leaving.");
        Head("HOUSEHOLD MONEY (LAST MONTH)");
        var g = Grid(4);
        Fact(g, "Median income", $"£{w.MedianIncome:N0}");
        Fact(g, "Left after bills", $"£{w.AvgDisposable:N0} on average");
        Fact(g, "In debt", $"{w.InDebt:N0} households", w.InDebt > 0 ? UiKit.Amber : UiKit.Mint);
        Fact(g, "Behind on rent", $"{w.InArrears:N0}", w.InArrears > 0 ? UiKit.Red : UiKit.Mint);
        Fact(g, "Food bank users", $"{w.FoodBankUsers:N0}");
        Fact(g, "Council tax cut", $"£{w.CtReduction:N0}");
        Fact(g, "On retraining", $"{w.Retraining:N0} (finished {w.Retrained:N0})");
        Fact(g, "Paid by government", "75% of benefits");
        int jc = c.Services.Built(ServiceType.JobCentre).Count();
        UiKit.Small(_budget, jc == 0 ? "No Job Centre: fewer people claim, and job seekers search more slowly. Build one in Services → Welfare." :
                                      $"{jc} Job Centre{(jc > 1 ? "s" : "")} · {w.Registered:N0} signed on. Turn on Adult retraining (Policies) to send the long-term unemployed on courses.");
        UiKit.Small(_budget, $"The state pension (£{Welfare.Pension:N0}/month) is paid by central government.");
    }

    // ---------------------------------------------------------------- justice

    void JusticePage()
    {
        var c = _game.City; var j = c.Justice;
        Head("CRIME AND JUSTICE");
        var g = Grid(4);
        Fact(g, "Crime rate", $"{j.CrimeRate:F0} per 1,000 a year", j.CrimeRate > 60 ? UiKit.Red : j.CrimeRate > 35 ? UiKit.Amber : UiKit.Mint);
        Fact(g, "Public confidence", $"{j.Confidence:F0}%", j.Confidence < 40 ? UiKit.Red : UiKit.Mint);
        Fact(g, "Recorded / solved", $"{j.Recorded:N0} / {j.Solved:N0}");
        Fact(g, "Convictions", $"{j.Convicted:N0}");
        Fact(g, "Detectives", $"{j.Detectives}", j.Detectives == 0 ? UiKit.Red : UiKit.Mint);
        Fact(g, "Court backlog", $"{j.BacklogMagistrates} minor · {j.BacklogCrown} serious", j.BacklogCrown + j.BacklogMagistrates > 30 ? UiKit.Red : UiKit.Mint);
        Fact(g, "In prison", $"{j.Prisoners} here · {j.OutOfTown} elsewhere");
        Fact(g, "On probation", $"{j.OnProbation}");
        UiKit.Small(_budget, $"Reoffences {j.Reoffences:N0} · cases dropped {j.Dropped:N0} · unsolved {j.Unsolved:N0}. CCTV cameras and a quick police response help solve cases; probation and the rehabilitation scheme cut reoffending.");
        Head("CASE LOG");
        var sort = new HBoxContainer(); _budget.AddChild(sort);
        UiKit.Small(sort, "Sort by ");
        foreach (var k in new[] { "date", "type", "stage", "open" }) { var kk = k; UiKit.Button(sort, kk, () => { _caseSort = kk; RebuildBudget(); }, _caseSort == kk, 0); }
        IEnumerable<Case> cases = j.Cases;
        cases = _caseSort switch
        {
            "type" => cases.OrderBy(k => k.Type).ThenByDescending(k => k.Time),
            "stage" => cases.OrderBy(k => k.Stage).ThenByDescending(k => k.Time),
            "open" => cases.Where(k => k.Open).OrderByDescending(k => k.Time),
            _ => cases.OrderByDescending(k => k.Time),
        };
        var t = Grid(4);
        foreach (var h in new[] { "When", "Crime", "Where / victim", "Outcome" }) UiKit.Label(t, h, 11, UiKit.Muted);
        foreach (var k in cases.Where(k => k.Time <= c.Clock.Seconds).Take(28))
        {
            UiKit.Small(t, Millbrook.Core.GameClock.Epoch.AddSeconds(k.Time).ToString("d MMM HH:mm"));
            UiKit.Label(t, Case.TypeName(k.Type) + (k.Serious ? " (serious)" : ""), 12);
            var pid = k.Place;
            string where = pid >= 0 ? c.StreetName(c.Zones.Buildings[pid].Seg) : "";
            UiKit.Button(t, $"{where}{(k.VictimName != "" ? " · " + k.VictimName : "")}", () => { if (pid >= 0) Inspect(pid); }, false, 0);
            string who = k.Stage is CaseStage.AwaitingTrial or CaseStage.Sentenced or CaseStage.Acquitted ? $"{k.SuspectName}: " : "";
            UiKit.Label(t, who + k.Outcome, 12, k.Stage == CaseStage.Sentenced ? UiKit.Mint : k.Open ? UiKit.Amber : UiKit.Muted);
        }
    }

    // ---------------------------------------------------------------- policies

    void PoliciesPage()
    {
        var c = _game.City; var pol = c.Policies; var co = c.Council;
        Head($"APPROVAL {co.Approval:F0}% · NEXT LOCAL ELECTION {Millbrook.Core.GameClock.Epoch.AddDays((c.Clock.Day / 1440 + 1) * 1440):MMMM yyyy}");
        if (co.LastElection != "") UiKit.Small(_budget, "Last election: " + co.LastElection);
        UiKit.Small(_budget, $"Policies cost £{pol.LastMonthCost:N0} last month{(pol.LastMonthIncome > 0 ? $" and brought in £{pol.LastMonthIncome:N0}" : "")}.");
        foreach (var info in PolicyInfo.All)
        {
            var id = info.Id;
            bool on = pol.On(id);
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.BgDark, on ? UiKit.Mint : UiKit.Border, 0, on ? 2 : 1));
            _budget.AddChild(card);
            var v = new VBoxContainer(); card.AddChild(v);
            var row = new HBoxContainer(); v.AddChild(row);
            UiKit.Label(row, info.Name, 15, on ? UiKit.Mint : UiKit.Text);
            row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            UiKit.Small(row, pol.CostByPolicy[(int)id] > 0 ? $"£{pol.CostByPolicy[(int)id]:N0} last month  " : "");
            UiKit.Button(row, on ? "On" : "Off", () => { pol.Set(id, !on); RebuildBudget(); }, on, 52);
            UiKit.Small(v, info.Effect);
            UiKit.Small(v, "Cost: " + info.Cost);
        }
    }

    void Stepper2(string name, double value, Action<double> set, double min, double max, double step, string unit, string prefix = "")
    {
        var row = new HBoxContainer(); _budget.AddChild(row);
        UiKit.Label(row, name, 14).CustomMinimumSize = new Vector2(130, 0);
        UiKit.Button(row, "−", () => { set(Math.Max(min, value - step)); RebuildBudget(); }, false, 30);
        UiKit.Label(row, $"{prefix}{value:N0}{unit}", 14, UiKit.Amber).CustomMinimumSize = new Vector2(110, 0);
        UiKit.Button(row, "+", () => { set(Math.Min(max, value + step)); RebuildBudget(); }, false, 30);
    }

    // ---------------------------------------------------------------- inspector cards

    void BusinessCard(Building b, Business x)
    {
        var c = _game.City;
        var info = x.Info;
        UiKit.Title(_info, x.Name);
        UiKit.Small(_info, $"{info.Name} · {c.StreetName(b.Seg)} · {(x.Open ? $"open since {Millbrook.Core.GameClock.Epoch.AddDays(x.OpenedDay):MMM yyyy}" : "closed")}");
        if (!x.Open)
        {
            UiKit.Label(_info, $"Empty unit: to let since {Millbrook.Core.GameClock.Epoch.AddDays(x.ClosedDay):d MMM yyyy}", 13, UiKit.Amber);
            UiKit.Small(_info, "A new business may take it on; busier, better-off areas are let sooner.");
            return;
        }
        Meter("Staff", (b.Workers.Count + b.Outside) / (float)Math.Max(1, b.Jobs), $"{b.Workers.Count} local{(b.Outside > 0 ? $" + {b.Outside} commuting in" : "")} / {b.Jobs}");
        Meter("Reputation", x.Reputation, "");
        var g = new GridContainer { Columns = 2 }; g.AddThemeConstantOverride("h_separation", 16); _info.AddChild(g);
        void F(string a, string v, Color? col = null) { UiKit.Label(g, a, 13); UiKit.Label(g, v, 13, col ?? UiKit.Mint); }
        F("Takings (month)", $"£{x.LastRevenue:N0}");
        F("Profit (month)", $"£{x.LastProfit:N0}", x.LastProfit >= 0 ? UiKit.Mint : UiKit.Red);
        F("Cash", $"£{x.Cash:N0}", x.Cash >= 0 ? UiKit.Mint : UiKit.Red);
        F("Wages · rent · rates", $"£{x.Wages:N0} · £{x.Rent:N0} · £{x.Rates:N0}");
        switch (x.Sector)
        {
            case Sector.Shop or Sector.Hospitality:
                F("Customers (month)", $"{x.LastCustomers:N0} · {x.Customers:N0} so far");
                F("Stock", $"{x.Stock:F1} crates{(x.OnOrder > 0 ? $" (+{x.OnOrder:F0} on order)" : "")}", x.Stock < 1 ? UiKit.Red : UiKit.Mint);
                F("Prices", $"{x.Price * 100:F0}% of normal");
                if (x.StockOuts > 0) UiKit.Small(_info, $"{x.StockOuts} customers found it out of stock this month");
                break;
            case Sector.Factory:
                F("Made this month", $"{x.Made:F0} crates");
                F("Sold · exported", $"{x.Sold:F0} · {x.Exported:F0}");
                F("In the yard", $"{x.Stock:F0} crates");
                break;
            case Sector.Warehouse:
                F("Held", $"{x.Stock:F0} crates{(x.OnOrder > 0 ? $" (+{x.OnOrder:F0} coming)" : "")}");
                F("Sent to shops", $"{x.Sold:F0} crates");
                break;
            default:
                F("Office work", $"demand {c.Market.OfficeDemand * 100:F0}%");
                break;
        }
        if (x.LossMonths >= 3) UiKit.Label(_info, $"Struggling: {x.LossMonths} months of losses", 13, UiKit.Red);
        UiKit.Small(_info, $"Land value {b.LandValue * 100:F0}% of average · {c.Labour.WageIndex[(int)info.Occupation] * 100:F0}% {BusinessInfo.OccupationNames[(int)info.Occupation].ToLower()} wages");
    }

    void FreightCard(Millbrook.Traffic.Vehicle v, Shipment s)
    {
        var c = _game.City;
        UiKit.Title(_info, v.Kind == Millbrook.Traffic.VehicleKind.Lorry ? "Lorry" : "Delivery van");
        string Where(int b) => b >= 0 ? (c.Market.OfId(b)?.Name ?? c.Describe(c.Zones.Buildings[b])) : "out of town";
        UiKit.Small(_info, s.From < 0 ? "Import from outside the city" : s.To < 0 ? "Export" : "Delivery");
        Box("CARRYING", $"{s.Qty:F0} crates from {Where(s.From)}", $"to {Where(s.To)} · £{s.Qty * s.Price:N0} · {v.Speed * 2.237f:F0} mph");
    }

    void MoneyLines(Person p)
    {
        var c = _game.City;
        var hh = c.Pop.Households[p.Household];
        string tenure = hh.Tenure switch
        {
            HouseTenure.Owner => "Own their home outright", HouseTenure.Mortgage => $"Mortgage £{hh.HousingCost:N0}/month",
            HouseTenure.PrivateRent => $"Rent privately: £{hh.HousingCost:N0}/month", HouseTenure.SocialRent => $"Council tenant: £{hh.HousingCost:N0}/month",
            HouseTenure.Temporary => "Homeless: in a hostel", _ => "Homeless: sleeping rough",
        };
        UiKit.Label(_info, tenure, 13, hh.Homeless ? UiKit.Red : UiKit.Text);
        if (hh.Income + hh.Benefits > 0)
            UiKit.Small(_info, $"Household last month: income £{hh.Income:N0}{(hh.Benefits > 0 ? $" + benefits £{hh.Benefits:N0}" : "")}, bills £{hh.Costs:N0}");
        if (hh.Debt > 50) UiKit.Label(_info, $"Debt £{hh.Debt:N0}{(hh.Arrears > 0 ? $" · {hh.Arrears} months behind on the rent" : "")}", 13, hh.Arrears > 0 ? UiKit.Red : UiKit.Amber);
        else if (hh.Savings > 0) UiKit.Small(_info, $"Savings £{hh.Savings:N0}");
        if (hh.WaitingSince >= 0 && c.Housing.Waiting.Contains(hh.Id)) UiKit.Small(_info, $"On the council housing waiting list since {Millbrook.Core.GameClock.Epoch.AddDays(Math.Max(0, hh.WaitingSince)):MMM yyyy}");
        if (p.Registered) UiKit.Small(_info, "Signed on at the Job Centre");
        if (p.RetrainUntil >= 0) UiKit.Small(_info, $"On a retraining course until {Millbrook.Core.GameClock.Epoch.AddDays(p.RetrainUntil):d MMM yyyy}");
        if (p.Record > 0) UiKit.Label(_info, $"Criminal record: {p.Record} conviction{(p.Record > 1 ? "s" : "")}{(p.ProbationUntil >= 0 ? " · on probation" : "")}", 13, UiKit.Amber);
        if (p.InPrison) UiKit.Label(_info, $"In prison until {Millbrook.Core.GameClock.Epoch.AddDays(p.PrisonUntil):d MMM yyyy}", 13, UiKit.Red);
    }

    /// <summary>Extra lines on a service card for the welfare and justice buildings.</summary>
    void SocietyCard(Building b, ServiceInfo info)
    {
        var c = _game.City; var j = c.Justice;
        switch (b.Service)
        {
            case ServiceType.JobCentre:
                UiKit.Label(_info, $"Signed on (city-wide) {c.Welfare.Registered:N0} · caseload up to {info.Capacity:N0}", 13);
                UiKit.Small(_info, $"{c.Welfare.Retraining} on retraining courses{(c.Policies.On(PolicyId.Retraining) ? "" : " (turn on Adult retraining in Policies)")}");
                break;
            case ServiceType.Hostel:
                Meter("Places", b.Households.Count / (float)info.Capacity, $"{b.Households.Count}/{info.Capacity} households");
                foreach (var hid in b.Households.Take(4))
                {
                    var hh = c.Pop.Households[hid];
                    var p = c.Pop.Persons[hh.Members[0]];
                    UiKit.Small(_info, $"{Names.Last(p.Last)} family ({hh.Members.Count}) · here since {Millbrook.Core.GameClock.Epoch.AddDays(Math.Max(0, hh.HomelessSince)):d MMM}");
                }
                break;
            case ServiceType.FoodBank:
                UiKit.Label(_info, c.Policies.On(PolicyId.FoodBankGrants) ? $"Helped {c.Welfare.FoodBankUsers:N0} households last month" : "Closed: no council grant (turn on Food bank grants)", 13,
                            c.Policies.On(PolicyId.FoodBankGrants) ? UiKit.Mint : UiKit.Red);
                break;
            case ServiceType.MagistratesCourt:
            case ServiceType.CrownCourt:
                bool crown = b.Service == ServiceType.CrownCourt;
                UiKit.Label(_info, $"Hears up to {info.Capacity} cases a weekday · waiting {(crown ? j.BacklogCrown : j.BacklogMagistrates)}", 13);
                foreach (var k in j.Cases.Where(k => k.Crown == crown && k.Stage is CaseStage.Sentenced or CaseStage.Acquitted).OrderByDescending(k => k.ClosedDay).Take(4))
                    UiKit.Small(_info, $"{k.SuspectName}: {Case.TypeName(k.Type).ToLower()} — {k.Outcome}");
                break;
            case ServiceType.Prison:
                int inside = c.Pop.Persons.Count(p => p.Alive && p.Location == b.Id && p.Activity == Activity.Prison);
                Meter("Cells", inside / (float)info.Capacity, $"{inside}/{info.Capacity}");
                UiKit.Small(_info, $"{j.Released:N0} released so far · {j.OutOfTown} serving sentences out of town");
                break;
            case ServiceType.ProbationOffice:
                UiKit.Label(_info, $"Supervising {j.OnProbation} offenders", 13);
                break;
            case ServiceType.CctvCamera:
                int seen = j.Cases.Count(k => k.Cctv && k.Place >= 0 && System.Numerics.Vector2.Distance(c.Zones.Buildings[k.Place].Centre, b.Centre) < 160);
                UiKit.Small(_info, $"{seen} recorded crimes caught on camera nearby");
                break;
        }
    }
}
