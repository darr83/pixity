using System.Numerics;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>
/// Household money and the benefits the council pays (fictional, UK-style). Each month every household
/// compares income (pay, pensions, benefits) with costs (rent or mortgage, council tax, food, energy,
/// transport). A shortfall eats savings, then becomes debt; lasting debt brings rent arrears, then
/// eviction. The Job Centre signs people on, matches them faster and runs retraining.
/// </summary>
public sealed class Welfare
{
    readonly City _c;
    public const float Pension = 880;           // state pension (paid by central government)
    // benefit levels (multipliers the player sets, 0.5–1.5) and rules
    public float JobseekerLevel = 1, HousingLevel = 1, ChildLevel = 1, SicknessLevel = 1;
    public bool Generous = true;
    public const float Jobseeker = 340, Child = 85, Sickness = 500;

    // this month's totals (for the panel and the budget)
    public float PaidJobseeker, PaidHousing, PaidChild, PaidSickness, CtReduction, CouncilTaxPaid, CouncilTaxUnpaid, FoodBankHelp;
    public int Claimants, HousingClaims, ChildClaims, SickClaims, InDebt, InArrears, Retraining, Retrained, FoodBankUsers;
    public float AvgDisposable, MedianIncome;
    public int Registered;

    public Welfare(City c) { _c = c; }

    public float BenefitSpend => PaidJobseeker + PaidHousing + PaidChild + PaidSickness;

    /// <summary>The Job Centre that covers a home (within 3 km, with room on its caseload), if any.</summary>
    Building JobCentreFor(Vector2 p, Dictionary<int, int> load)
    {
        Building best = null; float bd = 3000f * 3000f;
        foreach (var b in _c.Services.Built(ServiceType.JobCentre))
        {
            int cap = (int)(ServiceInfo.Get(ServiceType.JobCentre).Capacity * _c.Services.Quality(b) * (float)Math.Min(1.3, _c.Council.Budget[(int)ServiceCategory.Welfare]));
            load.TryGetValue(b.Id, out int used);
            if (used >= cap) continue;
            float d = Vector2.DistanceSquared(b.Centre, p);
            if (d < bd) { bd = d; best = b; }
        }
        return best;
    }

    /// <summary>Daily: retraining finishes; people sign on or off.</summary>
    public void Daily(int day)
    {
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive) continue;
            if (p.RetrainUntil >= 0 && day >= p.RetrainUntil)
            {
                p.RetrainUntil = -1;
                if (p.Edu < 4) p.Edu = (byte)(p.Edu == 0 ? 1 : p.Edu == 1 ? 3 : p.Edu + 1);
                Retrained++;
                p.Log(day, "Finished a retraining course");
            }
            if (p.Employed && p.Registered) p.Registered = false;
        }
    }

    /// <summary>Month end: everyone's money, benefits, debt and arrears.</summary>
    public void Monthly(int day)
    {
        var pop = _c.Pop;
        var zm = _c.Zones;
        var housing = _c.Housing;
        var rng = _c.Rng;
        PaidJobseeker = PaidHousing = PaidChild = PaidSickness = CtReduction = CouncilTaxPaid = CouncilTaxUnpaid = FoodBankHelp = 0;
        Claimants = HousingClaims = ChildClaims = SickClaims = InDebt = InArrears = FoodBankUsers = 0;
        Registered = 0;
        var load = new Dictionary<int, int>();
        bool retrain = _c.Policies.On(PolicyId.Retraining);
        int retrainSlots = 0;
        if (retrain) foreach (var jc in _c.Services.Built(ServiceType.JobCentre)) retrainSlots += (int)(45 * _c.Services.Quality(jc));
        Retraining = 0;
        foreach (var p in pop.Persons) if (p.Alive && p.RetrainUntil >= 0) Retraining++;
        retrainSlots = Math.Max(0, retrainSlots - Retraining);
        var foodBanks = _policyFoodBanks();
        var fbLoad = new Dictionary<int, int>();
        double dispSum = 0; int dispN = 0;
        var incomes = new List<float>();

        foreach (var hh in pop.Households)
        {
            if (!hh.Alive || hh.Home < 0) continue;
            var home = zm.Buildings[hh.Home];
            float wages = 0, pension = 0, jsa = 0, child = 0, sick = 0;
            int adults = 0, kids = 0, cars = hh.HasCar ? 1 : 0;
            Building jc = null; bool jcLooked = false;
            foreach (var m in hh.Members)
            {
                var p = pop.Persons[m];
                if (!p.Alive) continue;
                if (p.InPrison) continue;
                if (p.IsChild) { kids++; continue; }
                adults++;
                if (p.Employed) { wages += p.Wage * 0.8f; continue; }
                if (p.Retired) { pension += Pension; continue; }
                if (p.School >= 0 || p.AwayUntil >= 0) continue;
                // out of work: sign on? (much likelier with a Job Centre nearby)
                if (!jcLooked) { jc = JobCentreFor(home.Centre, load); jcLooked = true; }
                bool ill = p.Health < 35 || p.Condition is Condition.Serious or Condition.Chronic;
                if (ill && p.Gp >= 0) { sick += Sickness * SicknessLevel; SickClaims++; continue; }
                if (!p.Registered)
                {
                    double takeUp = jc != null ? 0.85 : 0.3;
                    if (!Generous) takeUp *= 0.75;
                    if (rng.Chance(takeUp)) p.Registered = true;
                }
                if (p.Registered)
                {
                    if (jc != null) { load[jc.Id] = load.GetValueOrDefault(jc.Id) + 1; }
                    else if (rng.Chance(0.15)) { p.Registered = false; continue; } // no Job Centre: claims lapse
                    jsa += Jobseeker * JobseekerLevel * (Generous ? 1 : 0.85f);
                    Claimants++; Registered++;
                    // retraining for the long-term unemployed
                    if (retrain && jc != null && retrainSlots > 0 && p.DaysUnemployed > 120 && p.Edu < 4 && p.Age < 58 && rng.Chance(0.35))
                    {
                        retrainSlots--;
                        p.RetrainUntil = day + rng.Range(90, 181);
                        p.Log(day, "Started a retraining course at the Job Centre");
                        _c.Council.SpendOnPolicy(1800);
                    }
                }
            }
            if (adults == 0) continue;
            float income = wages + pension;
            if (kids > 0 && (Generous || income < 2600)) { child = Child * kids * ChildLevel; ChildClaims++; }
            float benefits = jsa + child + sick;

            // housing support: tops up low-income renters so rent doesn't swallow everything
            float rent = hh.Tenure is HouseTenure.PrivateRent or HouseTenure.SocialRent ? hh.HousingCost : 0;
            float hs = 0;
            if (rent > 0)
            {
                float threshold = (Generous ? 1100 : 820) + (adults + kids - 1) * (Generous ? 250 : 180);
                float left = income + benefits - rent;
                if (left < threshold) { hs = MathF.Min(rent * 0.8f, threshold - left) * HousingLevel; HousingClaims++; }
            }
            benefits += hs;

            // council tax, with a reduction for low incomes
            float ct = hh.Homeless ? 0 : housing.CouncilTaxOf(home);
            float ctr = 0;
            if (ct > 0 && income + benefits < 1400) ctr = ct * (Generous ? 0.75f : 0.5f);
            ct -= ctr;

            float costs = hh.HousingCost + ct + 210 * adults + 140 * kids + 120 + 25 * (adults + kids)
                        + cars * 170 + hh.Fares + 110 * adults;
            // food banks soften the worst months
            if (hh.Debt > 500 && foodBanks.Count > 0)
            {
                var fb = foodBanks.FirstOrDefault(f => Vector2.DistanceSquared(f.Centre, home.Centre) < 2000f * 2000f && fbLoad.GetValueOrDefault(f.Id) < ServiceInfo.Get(ServiceType.FoodBank).Capacity);
                if (fb != null) { fbLoad[fb.Id] = fbLoad.GetValueOrDefault(fb.Id) + 1; costs -= 90; FoodBankHelp += 90; FoodBankUsers++; }
            }
            float total = income + benefits;
            float balance = total - costs;
            if (balance >= 0)
            {
                float repay = MathF.Min(hh.Debt, balance * 0.6f);
                hh.Debt -= repay;
                hh.Savings += (balance - repay) * 0.5f;
                dispSum += balance; dispN++;
            }
            else
            {
                float fromSavings = MathF.Min(hh.Savings, -balance);
                hh.Savings -= fromSavings;
                hh.Debt += -balance - fromSavings;
                dispN++;
            }
            hh.Debt *= 1.012f;
            if (hh.Debt < 1) hh.Debt = 0;
            // council tax is collected unless the household is drowning in debt
            if (hh.Debt > 4000) CouncilTaxUnpaid += ct; else CouncilTaxPaid += ct;
            CtReduction += ctr;
            // arrears: more than a month and a half's rent or mortgage owed
            if (hh.HousingCost > 0 && hh.Debt > hh.HousingCost * 1.5f && balance < hs * 0.5f) hh.Arrears++;
            else if (hh.Arrears > 0) hh.Arrears--;
            if (hh.Debt > 500) InDebt++;
            if (hh.Arrears > 0) InArrears++;
            if (hh.HasCar && hh.Debt > 5000 && rng.Chance(0.2)) { hh.HasCar = false; foreach (var m in hh.Members) pop.Persons[m].Log(day, "Sold the car to pay debts"); }
            hh.Income = income; hh.Benefits = benefits; hh.Costs = costs; hh.Fares = 0;
            incomes.Add(total);
            PaidJobseeker += jsa; PaidChild += child; PaidSickness += sick; PaidHousing += hs;
        }
        AvgDisposable = dispN > 0 ? (float)(dispSum / dispN) : 0;
        incomes.Sort();
        MedianIncome = incomes.Count > 0 ? incomes[incomes.Count / 2] : 0;
        // how freely people spend in local shops
        _c.Market.SpendingPower = Math.Clamp(0.6f + AvgDisposable / 2500f, 0.6f, 1.3f);
        // registered claimants with no Job Centre lose their registration over time
        foreach (var p in pop.Persons) if (p.Alive && p.Employed) p.Registered = false;
    }

    List<Building> _policyFoodBanks() =>
        _c.Policies.On(PolicyId.FoodBankGrants) ? _c.Services.Built(ServiceType.FoodBank).ToList() : new List<Building>();
}
