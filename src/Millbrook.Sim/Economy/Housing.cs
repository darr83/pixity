using System.Numerics;
using Millbrook.People;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>
/// The housing market. Homes are owned (outright or with a mortgage), rented privately or rented from
/// the council. Prices and rents follow land value and a market index that rises when homes are scarce.
/// Households move when their home is too small, too dear or too far from work; families who fall too
/// far behind are evicted, go to a hostel if there's room or sleep rough, and join the social housing
/// waiting list. Empty council homes go to the list first.
/// </summary>
public sealed class Housing
{
    readonly City _c;
    public float RentIndex = 1, PriceIndex = 1;
    public int Moves, MovesMonth, Evictions, EvictionsMonth, LeftCity, LeftMonth, Allocations;
    public int RoughSleepers, InHostels, WaitingList, Overcrowded;
    public float VacancyPrivate, VacancySocial, RentShare = 0.3f;
    public readonly List<int> Waiting = new();   // household ids, oldest first

    public Housing(City c) { _c = c; }

    // ---------------------------------------------------------------- prices

    public static int Bedrooms(Style s) => s switch { Style.Terrace => 2, Style.Semi => 3, Style.Detached => 4, Style.Shops => 1, _ => 2 };
    public static int Sleeps(Building b) => Bedrooms(b.Style) + 2;
    static float BasePrice(Style s) => s switch { Style.Terrace => 150_000, Style.Semi => 215_000, Style.Detached => 330_000, Style.Shops => 115_000, Style.Tower => 105_000, _ => 132_000 };
    static float BaseRent(Style s) => s switch { Style.Terrace => 690, Style.Semi => 900, Style.Detached => 1300, Style.Shops => 600, Style.Tower => 590, _ => 640 };

    public float PriceOf(Building b) => BasePrice(b.Style) * b.LandValue * PriceIndex;
    public float RentOf(Building b) => b.Tenure == Tenure.Social ? (float)_c.Council.SocialRent : BaseRent(b.Style) * b.LandValue * RentIndex;
    public static float MortgageFor(float price) => price * 0.88f * 0.0056f;

    public static char Band(float price) => price < 90_000 ? 'A' : price < 120_000 ? 'B' : price < 160_000 ? 'C' : price < 210_000 ? 'D' : price < 280_000 ? 'E' : price < 360_000 ? 'F' : price < 480_000 ? 'G' : 'H';
    public static float BandTax(char band) => band switch { 'A' => 95, 'B' => 110, 'C' => 126, 'D' => 142, 'E' => 173, 'F' => 205, 'G' => 237, _ => 284 };
    public float CouncilTaxOf(Building b) => BandTax(b.Tenure == Tenure.Social ? 'A' : Band(PriceOf(b))) * (float)_c.Council.TaxRate;

    /// <summary>Monthly take-home pay the household could expect (used before anyone has a job).</summary>
    public float ExpectedIncome(Household hh)
    {
        float inc = 0;
        foreach (var m in hh.Members)
        {
            var p = _c.Pop.Persons[m];
            if (!p.Alive) continue;
            if (p.Employed) inc += p.Wage * 0.8f;
            else if (p.Retired) inc += Welfare.Pension;
            else if (p.IsWorkingAge && p.School < 0) inc += (1500 + p.Edu * 420) * 0.8f * 0.85f;
        }
        return inc;
    }

    /// <summary>Works out how a household that has just moved in holds its home and what it costs.</summary>
    public void SetUpTenure(Household hh, Building b, bool settled)
    {
        if (b.IsService) { hh.Tenure = HouseTenure.Temporary; hh.HousingCost = 0; return; }
        if (b.Tenure == Tenure.Social) { hh.Tenure = HouseTenure.SocialRent; hh.HousingCost = RentOf(b); return; }
        float price = PriceOf(b), rent = RentOf(b);
        float inc = ExpectedIncome(hh);
        bool older = hh.Members.All(m => !_c.Pop.Persons[m].Alive || _c.Pop.Persons[m].Age >= 58 || !_c.Pop.Persons[m].IsAdult);
        var rng = _c.Rng;
        if (older && hh.Savings > 5000 && rng.Chance(0.7)) { hh.Tenure = HouseTenure.Owner; hh.Price = price; hh.HousingCost = 0; return; }
        bool canBuy = hh.Savings >= price * 0.1f && inc * 12 * 4.5f >= price * 0.88f;
        if (settled && !canBuy && inc * 12 * 4.5f >= price * 0.88f * 0.7f && rng.Chance(0.55)) canBuy = true; // bought years ago, cheaper then
        if (canBuy && rng.Chance(0.85))
        {
            hh.Tenure = HouseTenure.Mortgage; hh.Price = price;
            hh.HousingCost = MortgageFor(price) * (settled ? rng.Range(0.6f, 1f) : 1f);
            if (!settled) hh.Savings -= price * 0.1f;
            return;
        }
        hh.Tenure = HouseTenure.PrivateRent; hh.HousingCost = rent;
    }

    // ---------------------------------------------------------------- moving

    /// <summary>Moves a household (already in the city) to another home.</summary>
    public void Relocate(Household hh, Building to, string why)
    {
        var zm = _c.Zones;
        int old = hh.Home;
        if (old >= 0) zm.Buildings[old].Households.Remove(hh.Id);
        hh.Home = to.Id;
        if (!to.IsService) to.Households.Add(hh.Id);
        else to.Households.Add(hh.Id);
        if (hh.CarAt == old || hh.CarAt < 0) { hh.CarAt = to.Id; if (hh.CarBay >= 0) { _c.Parking.ReleaseBay(hh.CarBay); hh.CarBay = -1; } }
        foreach (var m in hh.Members)
        {
            var p = _c.Pop.Persons[m];
            if (!p.Alive) continue;
            if (p.Location == old && p.Trip < 0) { p.Location = to.Id; p.Activity = Activity.Home; }
            p.Log(_c.Clock.Day, why);
        }
        bool wasHomeless = hh.Homeless;
        hh.MovedInDay = _c.Clock.Day;
        hh.Arrears = 0;
        SetUpTenure(hh, to, false);
        if (wasHomeless && !hh.Homeless) hh.HomelessSince = -1;
        Waiting.Remove(hh.Id); hh.WaitingSince = -1;
        Moves++; MovesMonth++;
    }

    /// <summary>Evicted (or the home was lost): a hostel bed if there's one, otherwise the street.</summary>
    public void MakeHomeless(Household hh, string why)
    {
        var zm = _c.Zones;
        var oldB = hh.Home >= 0 ? zm.Buildings[hh.Home] : null;
        var near = oldB?.Centre ?? new Vector2(_c.Terrain.Size / 2);
        var hostel = FreeHostel(near);
        foreach (var m in hh.Members) { var p = _c.Pop.Persons[m]; if (p.Alive) p.Log(_c.Clock.Day, why); }
        if (hostel != null) { Relocate(hh, hostel, $"Moved into {_c.Describe(hostel)} (temporary housing)"); hh.Tenure = HouseTenure.Temporary; hh.HousingCost = 0; }
        else
        {
            if (oldB != null) oldB.Households.Remove(hh.Id);
            var street = StreetSpot(near);
            if (street == null) { _c.Pop.MoveOut(hh); LeftCity++; LeftMonth++; return; }
            hh.Home = street.Id;
            hh.Tenure = HouseTenure.Homeless; hh.HousingCost = 0;
            foreach (var m in hh.Members)
            {
                var p = _c.Pop.Persons[m];
                if (!p.Alive) continue;
                if (p.Trip < 0) { p.Location = street.Id; p.Activity = Activity.Street; }
                p.Log(_c.Clock.Day, "Sleeping rough");
            }
        }
        if (hh.HomelessSince < 0) hh.HomelessSince = _c.Clock.Day;
        JoinWaitingList(hh);
    }

    Building FreeHostel(Vector2 near)
    {
        Building best = null; float bd = float.MaxValue;
        foreach (var h in _c.Services.Built(ServiceType.Hostel))
        {
            int cap = (int)(ServiceInfo.Get(ServiceType.Hostel).Capacity * Math.Min(1.1f, _c.Services.Quality(h)));
            if (h.Households.Count >= cap) continue;
            float d = Vector2.DistanceSquared(h.Centre, near);
            if (d < bd) { bd = d; best = h; }
        }
        return best;
    }

    /// <summary>Where rough sleepers stay: the town centre (a high street shop), or any public building.</summary>
    Building StreetSpot(Vector2 near)
    {
        var zm = _c.Zones;
        Building best = null; float bd = float.MaxValue;
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built || b.Homes > 0) continue;
            if (b.Style != Style.Shops && !(b.IsService && b.Service is ServiceType.GpSurgery or ServiceType.PoliceStation or ServiceType.Hospital)) continue;
            float d = Vector2.DistanceSquared(b.Centre, near);
            if (d < bd) { bd = d; best = b; }
        }
        return best;
    }

    public void JoinWaitingList(Household hh)
    {
        if (hh.WaitingSince >= 0) { if (!Waiting.Contains(hh.Id)) Waiting.Add(hh.Id); return; }
        hh.WaitingSince = _c.Clock.Day;
        Waiting.Add(hh.Id);
    }

    int Priority(Household hh)
    {
        if (hh.Tenure == HouseTenure.Homeless) return 4;
        if (hh.Tenure == HouseTenure.Temporary) return 3;
        int members = LiveMembers(hh);
        var home = _c.Zones.Buildings[hh.Home];
        if (members > Sleeps(home)) return 2;
        return 1;
    }

    int LiveMembers(Household hh) { int n = 0; foreach (var m in hh.Members) if (_c.Pop.Persons[m].Alive) n++; return n; }

    /// <summary>Offers empty council homes to the waiting list, most urgent first. Returns how many were let.</summary>
    public int AllocateSocial()
    {
        Waiting.RemoveAll(id => !_c.Pop.Households[id].Alive);
        if (Waiting.Count == 0) return 0;
        var vacant = _c.Zones.Buildings.Where(b => b.Alive && b.Tenure == Tenure.Social && b.VacantHomes > 0).ToList();
        if (vacant.Count == 0) return 0;
        int let = 0;
        foreach (var hid in Waiting.OrderByDescending(id => Priority(_c.Pop.Households[id])).ThenBy(id => _c.Pop.Households[id].WaitingSince).ToList())
        {
            var hh = _c.Pop.Households[hid];
            if (hh.WaitingSince > _c.Clock.Day) continue;
            int members = LiveMembers(hh);
            var near = _c.Zones.Buildings[hh.Home].Centre;
            var home = vacant.Where(b => b.VacantHomes > 0).OrderBy(b => (Sleeps(b) >= members ? 0 : 5000) + Vector2.Distance(b.Centre, near)).FirstOrDefault();
            if (home == null) break;
            Relocate(hh, home, $"Given a council home at {_c.Describe(home)}");
            let++; Allocations++;
        }
        return let;
    }

    // ---------------------------------------------------------------- monthly

    public void Monthly(int day)
    {
        var zm = _c.Zones;
        var pop = _c.Pop;
        var rng = _c.Rng;
        MovesMonth = EvictionsMonth = LeftMonth = 0;
        bool controls = _c.Policies.On(PolicyId.RentControls);

        // market indices follow how many homes stand empty
        int privHomes = 0, privVac = 0, socHomes = 0, socVac = 0;
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.Homes == 0 || b.State != BuildState.Built || b.IsService) continue;
            if (b.Tenure == Tenure.Social) { socHomes += b.Homes; socVac += b.VacantHomes; }
            else { privHomes += b.Homes; privVac += b.VacantHomes; }
        }
        VacancyPrivate = privHomes > 0 ? privVac / (float)privHomes : 0;
        VacancySocial = socHomes > 0 ? socVac / (float)socHomes : 0;
        // ... and on what people earn: rents and prices head toward a level set by scarcity and incomes
        double share = 0; int renters = 0;
        foreach (var hh in pop.Households)
            if (hh.Alive && hh.Tenure == HouseTenure.PrivateRent && hh.Income + hh.Benefits > 0) { share += Math.Min(1.5, hh.HousingCost / (hh.Income + hh.Benefits)); renters++; }
        RentShare = renters > 0 ? (float)(share / renters) : 0.3f;
        float incomes = Math.Clamp(MathF.Pow(MathF.Max(1, _c.Welfare.MedianIncome) / 3000f, 0.7f), 0.7f, 1.4f);
        float scarcity = Math.Clamp(1 + (0.04f - VacancyPrivate) * 6, 0.75f, 1.35f);
        float rentTarget = scarcity * incomes;
        if (controls) rentTarget = MathF.Min(rentTarget, RentIndex * 1.0017f);
        RentIndex = Math.Clamp(RentIndex + (rentTarget - RentIndex) * 0.03f, 0.6f, 2f);
        PriceIndex = Math.Clamp(PriceIndex + (scarcity * 1.05f * incomes - PriceIndex) * 0.025f, 0.6f, 2f);

        // households: rent reviews, evictions, moving for space, cost or work
        var vacantPrivate = zm.Buildings.Where(b => b.Alive && b.Tenure == Tenure.Private && b.VacantHomes > 0 && !b.IsService).ToList();
        Overcrowded = 0;
        foreach (var hh in pop.Households.ToList())
        {
            if (!hh.Alive || hh.Home < 0) continue;
            var home = zm.Buildings[hh.Home];
            int members = LiveMembers(hh);
            if (members == 0) continue;
            if (hh.Tenure == HouseTenure.PrivateRent && rng.Chance(1 / 12.0))
            {
                float now = RentOf(home);
                hh.HousingCost = controls ? MathF.Min(now, hh.HousingCost * 1.02f) : now;
            }
            if (hh.Tenure == HouseTenure.SocialRent) hh.HousingCost = (float)_c.Council.SocialRent;
            if (hh.Tenure == HouseTenure.Mortgage && day - hh.MovedInDay > 25 * 360) { hh.Tenure = HouseTenure.Owner; hh.HousingCost = 0; }

            // eviction after months of arrears (the council is slower to evict its own tenants)
            int limit = hh.Tenure == HouseTenure.SocialRent ? 8 : 4;
            if (!hh.Homeless && hh.Arrears >= limit)
            {
                Evictions++; EvictionsMonth++;
                bool council = hh.Tenure == HouseTenure.SocialRent;
                _c.News($"A family was evicted from {_c.Describe(home)}");
                MakeHomeless(hh, hh.Tenure == HouseTenure.Mortgage ? "Home repossessed" : "Evicted for rent arrears");
                // evicted by the council for arrears: not offered another council home for a year
                if (council && hh.Alive) hh.WaitingSince = day + 360;
                continue;
            }

            if (hh.Homeless)
            {
                // try the private market if they can now afford it; rough sleepers may give up on the city
                if (hh.Tenure == HouseTenure.Homeless)
                {
                    var hostel = FreeHostel(home.Centre);
                    if (hostel != null) { Relocate(hh, hostel, $"Found a place at {_c.Describe(hostel)}"); hh.Tenure = HouseTenure.Temporary; hh.HousingCost = 0; continue; }
                    if (rng.Chance(0.2)) { foreach (var m in hh.Members) pop.Persons[m].Log(day, "Left Millbrook with nowhere to live"); pop.MoveOut(hh); LeftCity++; LeftMonth++; continue; }
                }
                else if (rng.Chance(0.03)) { pop.MoveOut(hh); LeftCity++; LeftMonth++; continue; }
                TryPrivate(hh, members, vacantPrivate, "Found a home after being homeless", 0.45f);
                continue;
            }

            bool crowded = members > Sleeps(home);
            if (crowded) Overcrowded++;
            if (day - hh.MovedInDay < 180 || day - hh.LastMoveCheck < 90) continue;
            float inc = hh.Income + hh.Benefits;
            bool dear = hh.Tenure is HouseTenure.PrivateRent or HouseTenure.Mortgage && inc > 0 && hh.HousingCost > inc * 0.45f;
            bool far = false;
            foreach (var m in hh.Members) { var p = pop.Persons[m]; if (p.Alive && p.Job >= 0 && p.CommuteEst > 2700) far = true; }
            if (!crowded && !dear && !far) continue;
            hh.LastMoveCheck = day;
            if (crowded && (hh.Tenure == HouseTenure.SocialRent || inc < 1800)) JoinWaitingList(hh);
            if (hh.Tenure == HouseTenure.SocialRent && !crowded) continue; // council tenants rarely give up a secure tenancy
            bool moved = TryPrivate(hh, members, vacantPrivate, crowded ? "Moved to a bigger home" : dear ? "Moved somewhere cheaper" : "Moved closer to work", 0.4f);
            if (!moved && crowded && members > Sleeps(home) + 1 && rng.Chance(0.12))
            {
                foreach (var m in hh.Members) pop.Persons[m].Log(day, "Left Millbrook to find a bigger home");
                pop.MoveOut(hh); LeftCity++; LeftMonth++;
                continue;
            }
            if (!moved && dear && hh.Debt > 3000 && rng.Chance(0.1))
            {
                foreach (var m in hh.Members) pop.Persons[m].Log(day, "Left Millbrook: couldn't afford to live here");
                pop.MoveOut(hh); LeftCity++; LeftMonth++;
            }
        }
        AllocateSocial();
        Recount();
    }

    /// <summary>Waiting list and homelessness counts (also after loading a save).</summary>
    public void Recount()
    {
        var pop = _c.Pop;
        Waiting.RemoveAll(id => !pop.Households[id].Alive);
        WaitingList = Waiting.Count;
        RoughSleepers = InHostels = 0;
        foreach (var hh in pop.Households)
        {
            if (!hh.Alive) continue;
            if (hh.Tenure == HouseTenure.Homeless) RoughSleepers += LiveMembers(hh);
            else if (hh.Tenure == HouseTenure.Temporary) InHostels += LiveMembers(hh);
        }
    }

    bool TryPrivate(Household hh, int members, List<Building> vacant, string why, float maxShare)
    {
        float inc = hh.Income + hh.Benefits;
        if (inc <= 0) return false;
        var zm = _c.Zones;
        var near = zm.Buildings[hh.Home].Centre;
        var work = hh.Members.Select(m => _c.Pop.Persons[m]).Where(p => p.Alive && p.Job >= 0).Select(p => zm.Buildings[p.Job].Centre).ToList();
        Building best = null; float bestScore = float.MaxValue;
        for (int i = 0; i < vacant.Count; i++)
        {
            var b = vacant[_c.Rng.Next(vacant.Count)];
            if (i > 40) break;
            if (b.VacantHomes == 0 || b.Id == hh.Home || Sleeps(b) < members) continue;
            float rent = RentOf(b);
            bool buy = hh.Savings >= PriceOf(b) * 0.1f && inc * 12 * 4.5f >= PriceOf(b) * 0.88f;
            float cost = buy ? MortgageFor(PriceOf(b)) : rent;
            if (cost > inc * maxShare) continue;
            float commute = work.Count > 0 ? work.Min(w => Vector2.Distance(w, b.Centre)) : Vector2.Distance(near, b.Centre) * 0.3f;
            float score = commute / 1000f + cost / inc * 3 - b.LandValue * 0.8f;
            if (score < bestScore) { bestScore = score; best = b; }
        }
        if (best == null) return false;
        Relocate(hh, best, $"{why}: {_c.Describe(best)}");
        if (best.VacantHomes == 0) vacant.Remove(best);
        return true;
    }

    public void AfterLoad() { }
}
