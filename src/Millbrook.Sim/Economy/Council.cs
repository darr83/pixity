using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>The player's budget. Every service and road is paid for from here.</summary>
public sealed class Council
{
    public double Funds = 1_500_000;
    public double SocialRent = 420;          // per occupied social home per month
    public double SocialUpkeep = 45;         // per social home per month
    public double BusinessRatePerJob = 9;    // per filled job per month
    public double RoadUpkeepPerMetre = 0.12; // per month
    public double TaxRate = 1.0;             // council tax multiplier (0.5–1.5)
    public double GrantPerResident = 30;     // central government grant per resident per month
    public double UtilityBillHome = 55, UtilityBillPerJob = 6;
    /// <summary>Budget multiplier per service category (Education, Health, Emergency, Death care, Utilities).</summary>
    public readonly double[] Budget = { 1, 1, 1, 1, 1 };
    public static readonly string[] CategoryNames = { "Education", "Health", "Emergency", "Death care", "Utilities" };

    public sealed class Month
    {
        public int Index;
        public double CouncilTax, SocialRents, BusinessRates, LotSales, RoadBuilding;
        public double SocialUpkeep, RoadUpkeep;
        public double Grants, UtilityBills, ServiceBuilding, Funerals;
        public double[] ServiceUpkeep = new double[5];
        public double Income => CouncilTax + SocialRents + BusinessRates + LotSales + Grants + UtilityBills;
        public double Spending => RoadBuilding + SocialUpkeep + RoadUpkeep + ServiceBuilding + ServiceUpkeep.Sum() + Funerals;
    }
    public Month Current = new();
    public readonly List<Month> History = new();
    public readonly List<(int day, double funds)> FundsByDay = new();

    public bool CanAfford(double cost) => Funds >= cost;

    public void SpendOnRoads(double cost) { Funds -= cost; Current.RoadBuilding += cost; }

    public void SellLots(double value) { Funds += value; Current.LotSales += value; }

    public void SpendOnService(double cost) { Funds -= cost; Current.ServiceBuilding += cost; }

    /// <summary>Monthly collection: council tax on private homes, rent on social homes, business rates.</summary>
    public void CollectMonth(ZoneManager zm, double roadMetres, int residents, double[] serviceUpkeep)
    {
        var m = Current;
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
                else m.CouncilTax += occupied * (info.CouncilTax > 0 ? info.CouncilTax : 110) * TaxRate;
                m.UtilityBills += occupied * UtilityBillHome;
            }
            if (b.Jobs > 0) { m.BusinessRates += b.Workers.Count * BusinessRatePerJob; m.UtilityBills += b.Workers.Count * UtilityBillPerJob; }
        }
        m.RoadUpkeep += roadMetres * RoadUpkeepPerMetre;
        m.Grants += residents * GrantPerResident;
        for (int i = 0; i < 5; i++) m.ServiceUpkeep[i] += serviceUpkeep[i];
        Funds += m.CouncilTax + m.SocialRents + m.BusinessRates + m.Grants + m.UtilityBills
               - m.SocialUpkeep - m.RoadUpkeep - m.ServiceUpkeep.Sum();
        History.Add(m);
        Current = new Month { Index = m.Index + 1 };
    }
}
