namespace Millbrook.Economy;

public enum PolicyId : byte
{
    LivingWage, FreeSchoolMeals, RentControls, LateNightLicensing, Retraining, Rehabilitation,
    VictimSupport, NeighbourhoodPolicing, SmallBusinessRelief, FoodBankGrants,
    TouristTax, FreeSwimming,
}

/// <summary>A policy card: what it does and what it costs each month.</summary>
public sealed class PolicyInfo
{
    public PolicyId Id;
    public string Name;
    public string Effect;
    public string Cost;
    public static readonly PolicyInfo[] All =
    {
        new() { Id = PolicyId.LivingWage,          Name = "Living wage",            Effect = "Council staff are paid at least £1,950 a month. Services recruit and keep staff more easily.", Cost = "Higher service wages" },
        new() { Id = PolicyId.FreeSchoolMeals,     Name = "Free school meals",      Effect = "Pupils from low-income homes get a free lunch: better attainment and child health.", Cost = "£28 per pupil from a low-income home" },
        new() { Id = PolicyId.RentControls,        Name = "Rent controls",          Effect = "Private rents rise by at most 2% a year. Fewer private homes get built.", Cost = "Free" },
        new() { Id = PolicyId.LateNightLicensing,  Name = "Late-night licensing",   Effect = "Pubs and takeaways stay open later and take more money; more late-night assaults.", Cost = "Earns £150 per licensed venue" },
        new() { Id = PolicyId.Retraining,          Name = "Adult retraining",       Effect = "Job Centres send long-term unemployed people on 3–6 month courses that add a qualification.", Cost = "£1,800 per trainee" },
        new() { Id = PolicyId.Rehabilitation,      Name = "Rehabilitation scheme",  Effect = "Courses, housing and job help for offenders: much less reoffending and fairer hiring.", Cost = "£45 per offender a month + £12,000" },
        new() { Id = PolicyId.VictimSupport,       Name = "Victim support",         Effect = "Victims of crime recover twice as fast and are less likely to move away.", Cost = "£9,000 a month" },
        new() { Id = PolicyId.NeighbourhoodPolicing, Name = "Neighbourhood policing", Effect = "Officers on foot patrol near every police station: better cover, less crime, more witnesses.", Cost = "£55,000 per police station a month" },
        new() { Id = PolicyId.SmallBusinessRelief, Name = "Small business rate relief", Effect = "High-street shops, cafés and pubs pay half business rates.", Cost = "Half the rates from shops" },
        new() { Id = PolicyId.FoodBankGrants,      Name = "Food bank grants",       Effect = "Charities run food banks (build them in Services) for households in debt.", Cost = "£6,000 per food bank a month" },
        new() { Id = PolicyId.TouristTax,          Name = "Tourist tax",            Effect = "£2 a night on every hotel guest. A few visitors choose to stay elsewhere.", Cost = "Earns £2 per guest-night" },
        new() { Id = PolicyId.FreeSwimming,        Name = "Free swimming",          Effect = "Children and pensioners swim free at leisure centres: more of them exercise and they're healthier.", Cost = "The fees they'd have paid" },
    };
    public static PolicyInfo Get(PolicyId id) => All[(int)id];
}

/// <summary>The policies the council has switched on, and their monthly bill.</summary>
public sealed class Policies
{
    readonly City _c;
    public readonly bool[] Active = new bool[PolicyInfo.All.Length];
    public double LastMonthCost, LastMonthIncome;
    public readonly double[] CostByPolicy = new double[PolicyInfo.All.Length];

    public Policies(City c)
    {
        _c = c;
        // a sensible start: food bank grants and victim support are on
        Active[(int)PolicyId.FoodBankGrants] = true;
        Active[(int)PolicyId.VictimSupport] = true;
    }

    public bool On(PolicyId id) => Active[(int)id];
    public void Set(PolicyId id, bool on) { Active[(int)id] = on; _c.News($"Council {(on ? "adopts" : "scraps")} policy: {PolicyInfo.Get(id).Name}"); }

    /// <summary>Month end: the cost of each active policy (retraining is paid as courses start).</summary>
    public double Monthly()
    {
        Array.Clear(CostByPolicy);
        var sv = _c.Services;
        double income = 0;
        if (On(PolicyId.LivingWage))
        {
            double extra = 0;
            foreach (var b in _c.Zones.Buildings)
            {
                if (!b.Alive || !b.IsService) continue;
                foreach (var w in b.Workers)
                {
                    var p = _c.Pop.Persons[w];
                    float without = Labour.LivingWage; // the floor's cost over what they'd otherwise get, roughly
                    if (p.Wage <= without + 1) extra += 180;
                }
            }
            CostByPolicy[(int)PolicyId.LivingWage] = extra;
        }
        if (On(PolicyId.FreeSchoolMeals))
        {
            int pupils = 0;
            foreach (var p in _c.Pop.Persons)
            {
                if (!p.Alive || p.School < 0 || p.Age > 15) continue;
                var hh = _c.Pop.Households[p.Household];
                if (hh.Income < 2200) pupils++;
            }
            CostByPolicy[(int)PolicyId.FreeSchoolMeals] = pupils * 28;
        }
        if (On(PolicyId.LateNightLicensing))
            income += _c.Market.All.Count(x => x.Open && x.Info.Evening) * 150;
        if (On(PolicyId.Rehabilitation))
            CostByPolicy[(int)PolicyId.Rehabilitation] = 12_000 + 45 * _c.Pop.Persons.Count(p => p.Alive && p.Record > 0);
        if (On(PolicyId.VictimSupport)) CostByPolicy[(int)PolicyId.VictimSupport] = 9_000;
        if (On(PolicyId.NeighbourhoodPolicing)) CostByPolicy[(int)PolicyId.NeighbourhoodPolicing] = 55_000 * sv.Built(Services.ServiceType.PoliceStation).Count();
        if (On(PolicyId.FoodBankGrants)) CostByPolicy[(int)PolicyId.FoodBankGrants] = 6_000 * sv.Built(Services.ServiceType.FoodBank).Count();
        LastMonthCost = CostByPolicy.Sum();
        LastMonthIncome = income;
        return LastMonthCost - income;
    }
}
