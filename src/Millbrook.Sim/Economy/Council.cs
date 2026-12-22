using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>The player's budget. Every service and road is paid for from here.</summary>
public sealed class Council
{
    public double Funds = 1_500_000;
    public double SocialRent = 420;          // per occupied social home per month
    public double SocialUpkeep = 290;        // repairs, management and the loans that built them, per social home per month
    public double BusinessRatePerJob = 9;    // per filled job per month
    public double RoadUpkeepPerMetre = 0.12; // per month
    public double TaxRate = 1.0;             // council tax multiplier (0.5–1.5)
    public double GrantPerResident = 18;     // central government grant per resident per month
    /// <summary>Extra support for a new town growing from nothing: £40 a head for the first 2,000 people, fading out between 4,000 and 10,000.</summary>
    public bool NewTownSupport;
    public double SupportGrant(int residents) => NewTownSupport ? Math.Min(residents, 2000) * 40 * Math.Clamp(1 - (residents - 4000) / 6000.0, 0, 1) : 0;
    /// <summary>Social care, libraries, planning, highways admin and the town hall, per resident per month.
    /// It grows with the town: a big town has more care homes, more paperwork and more of everything,
    /// so a city can't simply print money from council tax.</summary>
    public static double CentralCostPerResident(int residents)
    {
        double k = residents / 1000.0;
        return 2 + 2.0 * Math.Min(k, 50);   // levels off: a city past 50,000 has its care homes and town hall
    }
    /// <summary>The finance officer keeps the books near balance by nudging council tax each month (a policy the player can switch on).</summary>
    public bool AutoBalance;

    /// <summary>Called after each month's accounts: looks at the last three months (one-off building and
    /// borrowing left out) and moves council tax 5% towards a small surplus.</summary>
    public void Balance(int residents)
    {
        if (!AutoBalance || History.Count < 3 || residents <= 0) return;
        double net = 0;
        for (int i = History.Count - 3; i < History.Count; i++)
        {
            var m = History[i];
            net += (m.Income - m.Spending - m.LoanIn - m.LotSales + m.ServiceBuilding + m.RoadBuilding) / residents / 3;
        }
        if (net < 0 || Funds < 0) TaxRate = Math.Min(1.5, TaxRate + 0.05);
        else if (net > 12 && Funds > 5_000_000) TaxRate = Math.Max(0.5, TaxRate - 0.05);
        TaxRate = Math.Round(TaxRate, 2);
    }
    public double UtilityBillHome = 55, UtilityBillPerJob = 6;
    /// <summary>Budget multiplier per service category (Education, Health, Emergency, Death care, Utilities).</summary>
    public readonly double[] Budget = { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 };
    public static readonly string[] CategoryNames = { "Education", "Health", "Emergency", "Death care", "Utilities", "Transport", "Welfare", "Justice", "Leisure", "Tourism" };
    public const int Categories = 10;
    // transport policy
    public double TaxiLicenceFee = 120;      // per licensed cab per month
    public int TaxiLicences = 30;            // most cabs the council will license
    public double TaxiFareCap = 1.0;         // multiplier on the standard tariff
    public double ParkingCharge = 2.0;       // £ per visit in council car parks
    public double ConcessionRate = 1.2;      // paid to the operator per free pensioner journey

    /// <summary>What the economy, housing and welfare systems worked out this month.</summary>
    public sealed class Inputs
    {
        public double CouncilTax, CtReduction, BusinessRates, Benefits, WelfareGrant, PolicyCosts, PolicyIncome;
    }

    public sealed class Loan { public double Principal, Payment; public int MonthsLeft; }
    public readonly List<Loan> Loans = new();
    public const double LoanRate = 0.045;
    public double Approval = 60;
    public int LastElectionDay = -1;
    public string LastElection = "";

    public sealed class Month
    {
        public int Index;
        public double CouncilTax, SocialRents, BusinessRates, LotSales, RoadBuilding;
        public double SocialUpkeep, RoadUpkeep;
        public double Grants, UtilityBills, ServiceBuilding, Funerals;
        public double Fares, ParkingFees, TaxiLicences, Concessions, FleetCosts;
        public double Benefits, WelfareGrant, PolicyCosts, PolicyIncome, LoanIn, LoanRepayments, CtReduction;
        public double[] ServiceUpkeep = new double[Categories];
        // Phase 6: leisure fees and the football ground's rent, events, and tourism (tourist tax, hotel rates, tours)
        public double LeisureIncome, EventIncome, EventCosts, TourismIncome, CentralCosts;
        public double GrowthGrants;   // milestone grants from government (version 9)
        public double Income => CouncilTax + SocialRents + BusinessRates + LotSales + Grants + UtilityBills + Fares + ParkingFees + TaxiLicences + WelfareGrant + PolicyIncome + LoanIn + LeisureIncome + EventIncome + TourismIncome + GrowthGrants;
        public double Spending => RoadBuilding + SocialUpkeep + RoadUpkeep + ServiceBuilding + ServiceUpkeep.Sum() + Funerals + Concessions + FleetCosts + Benefits + PolicyCosts + LoanRepayments + EventCosts + CentralCosts;
    }
    public Month Current = new();
    public readonly List<Month> History = new();
    public readonly List<(int day, double funds)> FundsByDay = new();

    public bool CanAfford(double cost) => Funds >= cost;

    public void SpendOnRoads(double cost) { Funds -= cost; Current.RoadBuilding += cost; }

    public void SellLots(double value) { Funds += value; Current.LotSales += value; }

    public void SpendOnService(double cost) { Funds -= cost; Current.ServiceBuilding += cost; }

    public void TakeFare(double fare) { Funds += fare; Current.Fares += fare; }
    public void PayConcession(double v) { Funds -= v; Current.Concessions += v; }
    public void TakeParking(double fee) { Funds += fee; Current.ParkingFees += fee; }
    public void PayFleet(double v) { Funds -= v; Current.FleetCosts += v; }
    public void SpendOnPolicy(double v) { Funds -= v; Current.PolicyCosts += v; }
    public void TakeLeisure(double v) { Funds += v; Current.LeisureIncome += v; }
    public void TakeEvent(double v) { Funds += v; Current.EventIncome += v; }
    public void PayEvent(double v) { Funds -= v; Current.EventCosts += v; }
    public void TakeTourism(double v) { Funds += v; Current.TourismIncome += v; }

    /// <summary>Borrows money over ten years at a fixed rate.</summary>
    public Loan TakeLoan(double amount)
    {
        double r = LoanRate / 12; int n = 120;
        var l = new Loan { Principal = amount, Payment = amount * r / (1 - Math.Pow(1 + r, -n)), MonthsLeft = n };
        Loans.Add(l);
        Funds += amount; Current.LoanIn += amount;
        return l;
    }
    public double LoanBalance => Loans.Sum(l => l.Payment * l.MonthsLeft);

    public void TakeGrowthGrant(double v) { Funds += v; Current.GrowthGrants += v; }

    /// <summary>Money already paid into the funds this month against the month-end accounts.</summary>
    public double PaidOnAccount;
    int _lastResidents;

    public void OnAccount(double v) { Funds += v; PaidOnAccount += v; }

    /// <summary>What this month's regular income less costs should come to, using last month's figures for the
    /// parts only the month-end accounts work out (benefits and policies), scaled to today's population.</summary>
    public double Forecast(ZoneManager zm, double roadMetres, int residents, double[] serviceUpkeep, int licensedCabs)
    {
        var m = new Month();
        Tally(m, zm, roadMetres, residents, serviceUpkeep, licensedCabs, null);
        double extra = 0;
        if (History.Count > 0 && History[^1] is { } last)
        {
            // straight after loading, the size of the town last month isn't known: take it as it is now
            double k = _lastResidents > 0 ? Math.Min(1.5, residents / (double)_lastResidents) : 1;
            m.CouncilTax = last.CouncilTax * k; m.BusinessRates = last.BusinessRates * k;
            extra = (last.WelfareGrant - last.Benefits) * k + last.PolicyIncome - last.PolicyCosts;
        }
        else foreach (var b in zm.Buildings)
        {
            // the first month: council tenants pay council tax too, which only the accounts add up
            if (b.Alive && b.State == BuildState.Built && b.Homes > 0 && b.Tenure == Tenure.Social)
                m.CouncilTax += b.Households.Count * (StyleInfo.Get(b.Style).CouncilTax > 0 ? StyleInfo.Get(b.Style).CouncilTax : 110) * TaxRate;
        }
        return Regular(m) + extra - Loans.Where(l => l.MonthsLeft > 0).Sum(l => l.Payment);
    }

    static double Regular(Month m) => m.CouncilTax + m.SocialRents + m.BusinessRates + m.Grants + m.UtilityBills + m.TaxiLicences
                                    - m.SocialUpkeep - m.RoadUpkeep - m.ServiceUpkeep.Sum() - m.CentralCosts;

    /// <summary>Monthly collection: council tax on private homes, rent on social homes, business rates.</summary>
    public void CollectMonth(ZoneManager zm, double roadMetres, int residents, double[] serviceUpkeep, int licensedCabs = 0, Inputs e = null)
    {
        var m = Current;
        Tally(m, zm, roadMetres, residents, serviceUpkeep, licensedCabs, e);
        _lastResidents = residents;
        double extra = 0;
        if (e != null)
        {
            m.CouncilTax += e.CouncilTax; m.CtReduction += e.CtReduction; m.BusinessRates += e.BusinessRates;
            m.Benefits += e.Benefits; m.WelfareGrant += e.WelfareGrant;
            m.PolicyCosts += e.PolicyCosts; m.PolicyIncome += e.PolicyIncome;
            extra = e.WelfareGrant + e.PolicyIncome - e.Benefits - e.PolicyCosts;
        }
        double repay = 0;
        foreach (var l in Loans) if (l.MonthsLeft > 0) { repay += l.Payment; l.MonthsLeft--; }
        Loans.RemoveAll(l => l.MonthsLeft <= 0);
        m.LoanRepayments += repay;
        // fares, parking, concessions, fleet costs and retraining are paid as they happen
        Funds += Regular(m) + extra - repay - PaidOnAccount;
        PaidOnAccount = 0;
        History.Add(m);
        Current = new Month { Index = m.Index + 1 };
    }

    /// <summary>Adds up a month's regular income and costs at today's rates.</summary>
    void Tally(Month m, ZoneManager zm, double roadMetres, int residents, double[] serviceUpkeep, int licensedCabs, Inputs e)
    {
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built) continue;
            if (b.IsService) continue;
            var info = StyleInfo.Get(b.Style);
            int occupied = b.Households.Count;
            if (b.Homes > 0)
            {
                if (b.Tenure == Tenure.Social)
                {
                    m.SocialRents += occupied * SocialRent;
                    m.SocialUpkeep += b.Homes * SocialUpkeep;
                }
                else if (e == null) m.CouncilTax += occupied * (info.CouncilTax > 0 ? info.CouncilTax : 110) * TaxRate;
                m.UtilityBills += occupied * UtilityBillHome;
            }
            if (b.Jobs > 0) { if (e == null) m.BusinessRates += b.Workers.Count * BusinessRatePerJob; m.UtilityBills += b.Workers.Count * UtilityBillPerJob; }
        }
        m.RoadUpkeep += roadMetres * RoadUpkeepPerMetre;
        m.Grants += residents * GrantPerResident + SupportGrant(residents);
        m.CentralCosts += residents * CentralCostPerResident(residents);
        for (int i = 0; i < serviceUpkeep.Length && i < Categories; i++) m.ServiceUpkeep[i] += serviceUpkeep[i];
        m.TaxiLicences += licensedCabs * TaxiLicenceFee;
    }
}
