using System.Numerics;
using Millbrook.People;
using Millbrook.Traffic;
using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>
/// Every shop, firm, factory and warehouse. Customers pick shops by distance, price and reputation;
/// shops need stock, which comes by van from warehouses, factories or (dearer) importers outside;
/// factories make goods and export the surplus. Each month a business pays wages, rent, rates and
/// energy; if it keeps losing money it cuts staff and eventually closes, and the empty unit is
/// later taken by someone new.
/// </summary>
public sealed class Market
{
    readonly City _c;
    public readonly List<Business> All = new();
    public float SpendingPower = 1;     // how freely households spend (1 = normal)
    public float OfficeDemand = 1;      // demand for the city's office services from outside
    public float ExportDemand = 1;      // demand for its goods
    public int Openings, Closures, Redundancies;
    public int OpeningsMonth, ClosuresMonth;
    public float RatesMonth;

    // prices per crate
    public const float RawCost = 30, ExportPrice = 90, FactoryPrice = 105, WarehousePrice = 115, ImportPrice = 135, WarehouseBuy = 100, ImportToWarehouse = 120;
    public const float CratesPerWorkerDay = 2.0f;
    static readonly float[] RentPerJob = { 150, 170, 175, 85, 70 };      // by sector, £/month at average land value
    static readonly float[] EnergyPerJob = { 45, 60, 40, 95, 50 };

    // shop lookup
    readonly List<int>[] _shopGrid;
    readonly List<int>[] _eveGrid;
    const float GridCell = 256;
    readonly int _gridN;
    int _gridDay = -1, _gridVersion = -1;

    public Market(City c)
    {
        _c = c;
        _gridN = (int)MathF.Ceiling(c.Terrain.Size / GridCell);
        _shopGrid = new List<int>[_gridN * _gridN];
        _eveGrid = new List<int>[_gridN * _gridN];
        c.Pop.Arrived += OnArrived;
        c.Freight.Delivered += OnDelivered;
    }

    public Business Of(Building b) => b != null && b.Business >= 0 ? All[b.Business] : null;
    public Business OfId(int building) => building >= 0 ? Of(_c.Zones.Buildings[building]) : null;
    public IEnumerable<Business> OpenNow => All.Where(x => x.Open && _c.Zones.Buildings[x.Building].Alive && _c.Zones.Buildings[x.Building].Business == x.Id);

    public static bool Trades(Building b) => b.Alive && !b.IsService && b.Jobs > 0 &&
        b.Style is Style.Shops or Style.Offices or Style.OfficeTower or Style.Factory or Style.Warehouse;

    // ---------------------------------------------------------------- opening

    /// <summary>Gives every finished workplace a business (called daily and after instant growth).</summary>
    public void Sync()
    {
        foreach (var b in _c.Zones.Buildings)
        {
            if (!Trades(b) || b.State != BuildState.Built) continue;
            if (b.Business >= 0 && All[b.Business].Building == b.Id) continue;
            OpenIn(b, null, quiet: true);
        }
    }

    BusinessKind PickKind(Building b)
    {
        uint seed = b.Seed;
        switch (b.Style)
        {
            case Style.Shops:
            {
                // what's missing nearby? (prefer kinds with fewest open within 700 m)
                var near = new int[BusinessInfo.All.Length];
                foreach (var x in All)
                {
                    if (!x.Open || x.Sector is not (Sector.Shop or Sector.Hospitality)) continue;
                    var xb = _c.Zones.Buildings[x.Building];
                    if (xb.Id != b.Id && Vector2.DistanceSquared(xb.Centre, b.Centre) < 700 * 700) near[(int)x.Kind]++;
                }
                BusinessKind best = BusinessInfo.HighStreet[seed % (uint)BusinessInfo.HighStreet.Length];
                float bestScore = float.MaxValue;
                for (int i = 0; i < BusinessInfo.HighStreet.Length; i++)
                {
                    var k = BusinessInfo.HighStreet[i];
                    float score = near[(int)k] + (float)_c.Rng.NextDouble() * 1.5f;
                    if (score < bestScore) { bestScore = score; best = k; }
                }
                return best;
            }
            case Style.OfficeTower:
                return seed % 3 == 0 ? BusinessKind.CallCentre : BusinessInfo.OfficeKinds[seed % (uint)BusinessInfo.OfficeKinds.Length];
            case Style.Offices: return BusinessInfo.OfficeKinds[(seed / 3) % (uint)BusinessInfo.OfficeKinds.Length];
            case Style.Factory: return BusinessInfo.FactoryKinds[(seed / 5) % (uint)BusinessInfo.FactoryKinds.Length];
            default: return BusinessKind.Distribution;
        }
    }

    public Business OpenIn(Building b, BusinessKind? kind, bool quiet = false)
    {
        var k = kind ?? PickKind(b);
        var info = BusinessInfo.Get(k);
        var x = new Business
        {
            Id = All.Count, Building = b.Id, Kind = k, OpenedDay = _c.Clock.Day,
            Name = info.Names[(int)((b.Seed + (uint)All.Count) % (uint)info.Names.Length)],
            Reputation = 0.55f + (b.Seed % 20) / 100f,
        };
        x.Cash = BaseCosts(b, x) * 3;
        if (x.Sector is Sector.Shop or Sector.Hospitality) x.Stock = 4;
        if (x.Sector == Sector.Warehouse) x.Stock = 120;
        All.Add(x);
        b.Business = x.Id;
        b.Posts = -1;
        if (!quiet) { Openings++; OpeningsMonth++; _c.News($"{x.Name} ({info.Name.ToLower()}) opened on {_c.StreetName(b.Seg)}"); }
        return x;
    }

    float BaseCosts(Building b, Business x)
    {
        int s = (int)x.Sector;
        float wage = BusinessInfo.BaseWage[(int)x.Info.Occupation] * _c.Labour.WageIndex[(int)x.Info.Occupation];
        return b.Jobs * (wage + RentPerJob[s] * b.LandValue + EnergyPerJob[s]);
    }

    void Close(Business x, string why)
    {
        var b = _c.Zones.Buildings[x.Building];
        x.Open = false; x.ClosedDay = _c.Clock.Day;
        foreach (var w in b.Workers.ToList())
        {
            var p = _c.Pop.Persons[w];
            _c.Pop.Fire(p, JobLoss.Closure);
            p.Log(_c.Clock.Day, $"Lost their job when {x.Name} closed");
            Redundancies++;
        }
        b.Outside = 0;
        b.Posts = 0;
        Closures++; ClosuresMonth++;
        _c.News($"{x.Name} on {_c.StreetName(b.Seg)} has closed ({why})");
    }

    // ---------------------------------------------------------------- customers

    void BuildGrid()
    {
        if (_gridDay == _c.Clock.Day && _gridVersion == _c.Zones.Version) return;
        _gridDay = _c.Clock.Day; _gridVersion = _c.Zones.Version;
        for (int i = 0; i < _shopGrid.Length; i++) { _shopGrid[i]?.Clear(); _eveGrid[i]?.Clear(); }
        foreach (var x in All)
        {
            if (!x.Open || x.Sector is not (Sector.Shop or Sector.Hospitality)) continue;
            var b = _c.Zones.Buildings[x.Building];
            if (!b.Alive || b.State != BuildState.Built || b.Business != x.Id) continue;
            int cell = Cell(b.Centre);
            if (x.Info.Evening) (_eveGrid[cell] ??= new List<int>()).Add(x.Id);
            if (!x.Info.Evening || x.Kind == BusinessKind.Takeaway) (_shopGrid[cell] ??= new List<int>()).Add(x.Id);
        }
    }

    int Cell(Vector2 p)
    {
        int cx = Math.Clamp((int)(p.X / GridCell), 0, _gridN - 1), cy = Math.Clamp((int)(p.Y / GridCell), 0, _gridN - 1);
        return cy * _gridN + cx;
    }

    /// <summary>Chooses where someone goes shopping (or out for the evening): near, cheap and well thought of.</summary>
    public Building PickShop(Vector2 from, bool evening)
    {
        BuildGrid();
        var grid = evening ? _eveGrid : _shopGrid;
        int cx = Math.Clamp((int)(from.X / GridCell), 0, _gridN - 1), cy = Math.Clamp((int)(from.Y / GridCell), 0, _gridN - 1);
        Business best = null; float bestScore = float.MaxValue;
        for (int r = 0; r <= 6 && (best == null || r <= 3); r++)
        {
            for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (x < 0 || y < 0 || x >= _gridN || y >= _gridN) continue;
                if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) != r) continue;
                var list = grid[y * _gridN + x];
                if (list == null) continue;
                foreach (var id in list)
                {
                    var s = All[id];
                    var b = _c.Zones.Buildings[s.Building];
                    float d = Vector2.Distance(b.Centre, from);
                    float g = -MathF.Log(MathF.Max(1e-6f, (float)_c.Rng.NextDouble())); // Gumbel noise: people differ
                    float score = d / 450f + (s.Price - 1) * 4 - s.Reputation * 1.6f - g * 0.9f;
                    if (score < bestScore) { bestScore = score; best = s; }
                }
            }
        }
        return best == null ? null : _c.Zones.Buildings[best.Building];
    }

    void OnArrived(Person p, Trip t)
    {
        if (t.Purpose is not (Purpose.Shop or Purpose.Leisure)) return;
        var b = _c.Zones.Buildings[t.To];
        var x = Of(b);
        if (x == null || !x.Open || x.Sector is not (Sector.Shop or Sector.Hospitality)) return;
        if (b.Workers.Count + b.Outside == 0) { x.Reputation = MathF.Max(0, x.Reputation - 0.004f); return; } // nobody to open up
        var info = x.Info;
        float spend = info.Spend * SpendingPower * x.Price * _c.Rng.Range(0.6f, 1.4f);
        if (info.Evening && _c.Policies.On(PolicyId.LateNightLicensing)) spend *= 1.2f;
        if (p.Age < 16) spend *= 0.4f;
        float need = info.GoodsPerVisit * spend / info.Spend;
        if (x.Stock < need)
        {
            // out of what they came for: a smaller sale, and they remember it
            x.StockOuts++;
            spend *= x.Stock / need * 0.5f;
            need = x.Stock;
            x.Reputation = MathF.Max(0, x.Reputation - 0.01f);
        }
        else x.Reputation = MathF.Min(1, x.Reputation + 0.0015f);
        x.Stock -= need;
        x.Revenue += spend;
        x.Customers++;
        var hh = _c.Pop.Households[p.Household];
        hh.Fares += 0; // (shopping comes out of the household's living costs)
    }

    /// <summary>Money spent by visitors (tourists, fans, event crowds) in shops, cafés and pubs near a place.
    /// Shared between the open businesses within 'radius', nearest first; returns what was actually spent.</summary>
    public float VisitorSpend(Vector2 near, float amount, float radius, bool evening)
    {
        if (amount <= 0) return 0;
        var near2 = new List<(Business x, float w)>();
        foreach (var x in All)
        {
            if (!x.Open || x.Sector is not (Sector.Shop or Sector.Hospitality)) continue;
            var b = _c.Zones.Buildings[x.Building];
            if (!b.Alive || b.Business != x.Id) continue;
            float d = Vector2.Distance(b.Centre, near);
            if (d > radius) continue;
            float w = (x.Sector == Sector.Hospitality || x.Info.Evening == evening ? 2f : 1f) * (1.2f - d / radius) * (0.5f + x.Reputation);
            near2.Add((x, w));
        }
        if (near2.Count == 0) return 0;
        float total = near2.Sum(t => t.w), spent = 0;
        foreach (var (x, w) in near2)
        {
            float v = amount * w / total;
            float need = x.Info.GoodsPerVisit * v / Math.Max(1, x.Info.Spend);
            if (x.Stock < need) { v *= need > 0 ? x.Stock / need : 1; need = x.Stock; x.StockOuts++; }
            x.Stock -= need;
            x.Revenue += v; x.Customers += (int)(v / Math.Max(1, x.Info.Spend));
            spent += v;
        }
        VisitorMonth += spent;
        return spent;
    }
    public float VisitorMonth, VisitorLastMonth;

    // ---------------------------------------------------------------- goods

    /// <summary>06:00 each day: factories make goods, shops and warehouses order stock, factories export.</summary>
    public void Daily(int day)
    {
        Sync();
        var dow = Core.GameClock.Epoch.AddDays(day).DayOfWeek;
        bool weekday = dow is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        var zm = _c.Zones;
        var warehouses = new List<Business>();
        var factories = new List<Business>();
        float shopUse = 0;
        foreach (var x in All)
        {
            if (!x.Open) continue;
            var b = zm.Buildings[x.Building];
            if (!b.Alive || b.Business != x.Id || b.State != BuildState.Built) continue;
            int staff = b.Workers.Count + b.Outside;
            switch (x.Sector)
            {
                case Sector.Factory:
                    if (weekday && staff > 0)
                    {
                        float made = staff * CratesPerWorkerDay * (b.Powered ? 1 : 0.2f) * (0.85f + 0.3f * x.Reputation);
                        x.Stock += made; x.Made += made;
                        x.Goods += made * RawCost;
                    }
                    factories.Add(x);
                    break;
                case Sector.Warehouse: warehouses.Add(x); break;
                case Sector.Office:
                    if (weekday && staff > 0) x.Revenue += staff * OfficeRevenue(x) / 21.7f * (b.Powered ? 1 : 0.3f);
                    break;
                default:
                    shopUse += ExpectedUse(x);
                    break;
            }
        }
        // shops restock from the nearest warehouse with stock, else a factory, else an importer
        foreach (var x in All)
        {
            if (!x.Open || x.Sector is not (Sector.Shop or Sector.Hospitality)) continue;
            var b = zm.Buildings[x.Building];
            if (!b.Alive || b.Business != x.Id) continue;
            float use = ExpectedUse(x);
            if (x.Stock + x.OnOrder >= use * 3 + 0.5f) continue;
            float qty = MathF.Ceiling(MathF.Max(use * 7, 3));
            qty = MathF.Min(qty, 40);
            var src = Nearest(warehouses, b.Centre, qty) ?? Nearest(factories, b.Centre, qty);
            byte kind = qty > 15 ? VehicleKind.Lorry : VehicleKind.Van;
            if (src != null)
            {
                src.Stock -= qty;
                _c.Freight.Send(src.Building, b.Id, qty, src.Sector == Sector.Warehouse ? WarehousePrice : FactoryPrice, kind);
            }
            else _c.Freight.Send(-1, b.Id, qty, ImportPrice, kind);
            x.OnOrder += qty;
        }
        // warehouses keep a few days' worth for the shops they serve
        if (warehouses.Count > 0)
        {
            float target = MathF.Max(150, shopUse * 6 / warehouses.Count);
            foreach (var w in warehouses)
            {
                int loads = 0;
                while (w.Stock + w.OnOrder < target && loads++ < 4)
                {
                    var f = factories.Where(f => f.Stock >= 60).OrderBy(f => Vector2.DistanceSquared(zm.Buildings[f.Building].Centre, zm.Buildings[w.Building].Centre)).FirstOrDefault();
                    if (f != null) { f.Stock -= 60; _c.Freight.Send(f.Building, w.Building, 60, WarehouseBuy, VehicleKind.Lorry); }
                    else _c.Freight.Send(-1, w.Building, 60, ImportToWarehouse, VehicleKind.Lorry);
                    w.OnOrder += 60;
                }
            }
        }
        // factories ship the rest out of town
        foreach (var f in factories)
        {
            int loads = 0;
            while (f.Stock >= 60 && loads++ < 6)
            {
                f.Stock -= 60;
                _c.Freight.Send(f.Building, -1, 60, ExportPrice * ExportDemand, VehicleKind.Lorry);
            }
        }
    }

    float ExpectedUse(Business x)
    {
        // crates a day: from last month's customers (or a guess for a new shop)
        float visits = x.LastCustomers > 0 ? x.LastCustomers / 30f : 25;
        return MathF.Max(0.3f, visits * x.Info.GoodsPerVisit);
    }

    Business Nearest(List<Business> list, Vector2 p, float qty)
    {
        Business best = null; float bd = float.MaxValue;
        foreach (var x in list)
        {
            if (x.Stock < qty) continue;
            float d = Vector2.DistanceSquared(_c.Zones.Buildings[x.Building].Centre, p);
            if (d < bd) { bd = d; best = x; }
        }
        return best;
    }

    void OnDelivered(Shipment s)
    {
        float value = s.Qty * s.Price;
        var buyer = s.To >= 0 ? OfId(s.To) : null;
        var seller = s.From >= 0 ? OfId(s.From) : null;
        if (buyer != null)
        {
            buyer.Stock += s.Qty;
            buyer.OnOrder = MathF.Max(0, buyer.OnOrder - s.Qty);
            buyer.Goods += value;
        }
        if (seller != null)
        {
            seller.Revenue += value;
            seller.Sold += s.Qty;
            if (s.To < 0) seller.Exported += s.Qty;
        }
    }

    float OfficeRevenue(Business x) => x.Kind switch
    {
        BusinessKind.CallCentre => 2550,
        BusinessKind.Insurance or BusinessKind.Recruitment => 3000,
        _ => 4300,
    } * OfficeDemand * (0.75f + 0.5f * x.Reputation);

    // ---------------------------------------------------------------- monthly accounts

    /// <summary>Month end: pay wages, rent, business rates and energy; cut back or close if losing money; new firms move in.</summary>
    public void Monthly(int day)
    {
        VisitorLastMonth = VisitorMonth; VisitorMonth = 0;
        var zm = _c.Zones;
        var lab = _c.Labour;
        float relief = _c.Policies.On(PolicyId.SmallBusinessRelief) ? 0.5f : 1f;
        RatesMonth = 0;
        OpeningsMonth = ClosuresMonth = 0;
        // the outside economy drifts (a slow business cycle)
        OfficeDemand = Math.Clamp(1 + 0.88f * (OfficeDemand - 1) + _c.Rng.Range(-0.035f, 0.035f), 0.8f, 1.2f);
        ExportDemand = Math.Clamp(1 + 0.88f * (ExportDemand - 1) + _c.Rng.Range(-0.035f, 0.035f), 0.8f, 1.2f);

        foreach (var x in All.ToList())
        {
            var b = zm.Buildings[x.Building];
            if (!b.Alive || b.Business != x.Id) { x.Open = false; continue; }
            if (!x.Open) { MaybeReopen(x, b, day); continue; }
            int s = (int)x.Sector;
            var occ = x.Info.Occupation;
            int staff = b.Workers.Count + b.Outside;
            float wages = 0;
            foreach (var w in b.Workers) wages += _c.Pop.Persons[w].Wage;
            wages += b.Outside * BusinessInfo.BaseWage[(int)occ] * lab.WageIndex[(int)occ] * 1.05f;
            x.Wages = wages;
            x.Rent = RentPerJob[s] * b.Jobs * b.LandValue;
            x.Rates = x.Rent * 0.45f * (x.Sector is Sector.Shop or Sector.Hospitality ? relief : 1f);
            x.Energy = EnergyPerJob[s] * Math.Max(staff, b.Jobs / 3);
            if (x.Sector == Sector.Warehouse) x.Revenue += staff * 1250 * ExportDemand; // regional distribution work
            RatesMonth += x.Rates;
            float profit = x.Revenue - x.Costs;
            x.Cash += profit;
            x.LastProfit = profit; x.LastRevenue = x.Revenue; x.LastCustomers = x.Customers;
            x.Profits.Add(profit); if (x.Profits.Count > 24) x.Profits.RemoveAt(0);
            // prices: busy shops that keep running out nudge prices up, quiet ones cut them
            if (x.Sector is Sector.Shop or Sector.Hospitality)
            {
                if (profit < 0) x.Price = MathF.Max(0.85f, x.Price - 0.02f);
                else if (x.StockOuts > 20 || profit > x.Revenue * 0.15f) x.Price = MathF.Min(1.2f, x.Price + 0.01f);
                if (x.Customers == 0 && staff > 0) x.Reputation = MathF.Max(0, x.Reputation - 0.05f);
            }
            else x.Reputation = Math.Clamp(x.Reputation + (b.Jobs > 0 ? (staff / (float)b.Jobs - 0.8f) * 0.04f : 0), 0.1f, 1);

            float monthCosts = MathF.Max(1, x.Costs);
            if (profit < 0) x.LossMonths++; else x.LossMonths = Math.Max(0, x.LossMonths - 1);
            if (x.LossMonths >= 3 && x.Cash < monthCosts * 0.5f && staff > 2)
            {
                // cut back: let a fifth of the staff go
                int cut = Math.Max(1, staff / 5);
                b.Posts = Math.Max(1, b.JobTarget - cut);
                int fromOutside = Math.Min(b.Outside, cut);
                b.Outside -= fromOutside; cut -= fromOutside;
                foreach (var w in b.Workers.OrderBy(w => _c.Pop.Persons[w].Experience).Take(cut).ToList())
                {
                    var p = _c.Pop.Persons[w];
                    _c.Pop.Fire(p, JobLoss.Redundancy);
                    p.Log(day, $"Made redundant by {x.Name}");
                    Redundancies++;
                }
            }
            if (x.LossMonths >= 5 && x.Cash < -monthCosts * 1.5f) Close(x, "losing money");
            else if (_c.Rng.Chance(0.0025)) Close(x, x.Sector is Sector.Shop or Sector.Hospitality ? "the owner retired" : "the firm moved away");
            else if (x.LossMonths == 0 && x.Cash > monthCosts * 2 && b.JobTarget < b.Jobs)
                b.Posts = b.JobTarget + 1 >= b.Jobs ? -1 : b.JobTarget + Math.Max(1, b.Jobs / 10);
            x.Revenue = x.Goods = 0; x.Customers = x.StockOuts = 0; x.Made = x.Sold = x.Exported = 0;
        }
    }

    void MaybeReopen(Business x, Building b, int day)
    {
        if (b.State != BuildState.Built || day - x.ClosedDay < 45) return;
        double chance = 0.22 * Math.Clamp(b.LandValue, 0.5, 1.6) * (x.Sector == Sector.Office ? OfficeDemand : x.Sector == Sector.Factory ? ExportDemand : SpendingPower);
        if (!_c.Rng.Chance(chance)) return;
        OpenIn(b, null);
    }

    /// <summary>Totals for the economy panel.</summary>
    public (int open, int closed, float revenue, float profit) Totals()
    {
        int open = 0, closed = 0; float rev = 0, prof = 0;
        foreach (var x in All)
        {
            var b = _c.Zones.Buildings[x.Building];
            if (!b.Alive || b.Business != x.Id) continue;
            if (x.Open) { open++; rev += x.LastRevenue; prof += x.LastProfit; } else closed++;
        }
        return (open, closed, rev, prof);
    }

    public void AfterLoad() { foreach (var x in All) x.OnOrder = 0; _gridDay = -1; }
}
