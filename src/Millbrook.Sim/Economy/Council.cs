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

    public sealed class Month
    {
        public int Index;
        public double CouncilTax, SocialRents, BusinessRates, LotSales, RoadBuilding;
        public double SocialUpkeep, RoadUpkeep;
        public double Income => CouncilTax + SocialRents + BusinessRates + LotSales;
        public double Spending => RoadBuilding + SocialUpkeep + RoadUpkeep;
    }
    public Month Current = new();
    public readonly List<Month> History = new();
    public readonly List<(int day, double funds)> FundsByDay = new();

    public bool CanAfford(double cost) => Funds >= cost;

    public void SpendOnRoads(double cost) { Funds -= cost; Current.RoadBuilding += cost; }

    public void SellLots(double value) { Funds += value; Current.LotSales += value; }

    /// <summary>Monthly collection: council tax on private homes, rent on social homes, business rates.</summary>
    public void CollectMonth(ZoneManager zm, double roadMetres)
    {
        var m = Current;
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built) continue;
            var info = StyleInfo.Get(b.Style);
            int occupied = b.Households.Count;
            if (b.Homes > 0)
            {
                if (b.Tenure == Tenure.Social)
                {
                    m.SocialRents += occupied * SocialRent;
                    m.SocialUpkeep += b.Homes * SocialUpkeep;
                }
                else m.CouncilTax += occupied * (info.CouncilTax > 0 ? info.CouncilTax : 110);
            }
            if (b.Jobs > 0) m.BusinessRates += b.Workers.Count * BusinessRatePerJob;
        }
        m.RoadUpkeep += roadMetres * RoadUpkeepPerMetre;
        Funds += m.CouncilTax + m.SocialRents + m.BusinessRates - m.SocialUpkeep - m.RoadUpkeep;
        History.Add(m);
        Current = new Month { Index = m.Index + 1 };
    }
}
