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
    public readonly double[] Budget = { 1, 1, 1, 1, 1, 1 };
    public static readonly string[] CategoryNames = { "Education", "Health", "Emergency", "Death care", "Utilities", "Transport" };
    public const int Categories = 6;
    // transport policy
    public double TaxiLicenceFee = 120;      // per licensed cab per month
    public int TaxiLicences = 30;            // most cabs the council will license
    public double TaxiFareCap = 1.0;         // multiplier on the standard tariff
    public double ParkingCharge = 2.0;       // £ per visit in council car parks
    public double ConcessionRate = 1.2;      // paid to the operator per free pensioner journey

    public sealed class Month
    {
        public int Index;
        public double CouncilTax, SocialRents, BusinessRates, LotSales, RoadBuilding;
        public double SocialUpkeep, RoadUpkeep;
        public double Grants, UtilityBills, ServiceBuilding, Funerals;
        public double Fares, ParkingFees, TaxiLicences, Concessions, FleetCosts;
        public double[] ServiceUpkeep = new double[Categories];
        public double Income => CouncilTax + SocialRents + BusinessRates + LotSales + Grants + UtilityBills + Fares + ParkingFees + TaxiLicences;
        public double Spending => RoadBuilding + SocialUpkeep + RoadUpkeep + ServiceBuilding + ServiceUpkeep.Sum() + Funerals + Concessions + FleetCosts;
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

    /// <summary>Monthly collection: council tax on private homes, rent on social homes, business rates.</summary>
    public void CollectMonth(ZoneManager zm, double roadMetres, int residents, double[] serviceUpkeep, int licensedCabs = 0)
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
        for (int i = 0; i < serviceUpkeep.Length && i < Categories; i++) m.ServiceUpkeep[i] += serviceUpkeep[i];
        m.TaxiLicences += licensedCabs * TaxiLicenceFee;
        // fares, parking, concessions and fleet costs are paid as they happen
        Funds += m.CouncilTax + m.SocialRents + m.BusinessRates + m.Grants + m.UtilityBills + m.TaxiLicences
               - m.SocialUpkeep - m.RoadUpkeep - m.ServiceUpkeep.Sum();
        History.Add(m);
        Current = new Month { Index = m.Index + 1 };
    }
}
