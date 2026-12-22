using System.Numerics;
using Millbrook.Economy;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook;

/// <summary>Zoning, redevelopment, demolition and undo: what the building tools call.</summary>
public sealed partial class City
{
    // ---------------------------------------------------------------- zoning

    public ZonePlan PreviewZone(IReadOnlyList<Vector2> poly, ZoneType type, Style style, Tenure tenure, ZoneLayout layout = ZoneLayout.Classic, bool replace = false)
        => Priced(Zones.Plan(poly, type, style, tenure, layout, replace));

    /// <summary>Lots down the sides of existing roads (sides: 1 left, 2 right, 3 both).</summary>
    public ZonePlan PreviewAlong(IReadOnlyList<int> segs, int sides, Style style, Tenure tenure, bool replace = false)
        => Priced(Zones.PlanAlong(segs, sides, style, tenure, replace));

    ZonePlan Priced(ZonePlan plan)
    {
        foreach (var id in plan.Cleared) plan.ClearCost += DemolitionCost(id);
        return plan;
    }

    /// <summary>Confirms a zone: builds its access roads, lays out lots and, for private land, sells them.</summary>
    public Zone CreateZone(IReadOnlyList<Vector2> poly, ZoneType type, Style style, Tenure tenure, ZoneLayout layout = ZoneLayout.Classic, bool replace = false)
    {
        var plan = PreviewZone(poly, type, style, tenure, layout, replace);
        if (!CanCreate(plan)) return null;
        ClearForPlan(plan);
        int roadType = type == ZoneType.Industrial ? RoadType.Street : RoadType.Close;
        var made = new List<int>();
        _tracking = made;
        foreach (var (a, c, b) in plan.NewRoads)
            made.AddRange(Roads.AddRoad(a, c, b, roadType, out _));
        _tracking = null;
        if (!Settings.FreeBuilding) Council.SpendOnRoads(plan.RoadCost);
        if (layout != ZoneLayout.Classic && made.Count > 0) AfterRoadChange(); else RefreshNetwork();
        return Sold(Zones.Create(poly, type, style, tenure, Clock.Day), made, plan);
    }

    public Zone CreateAlong(IReadOnlyList<int> segs, int sides, Style style, Tenure tenure, bool replace = false)
    {
        var plan = PreviewAlong(segs, sides, style, tenure, replace);
        if (!CanCreate(plan)) return null;
        ClearForPlan(plan);
        return Sold(Zones.CreateAlong(segs, sides, style, tenure, Clock.Day), null, plan);
    }

    bool CanCreate(ZonePlan plan)
    {
        if (plan.Error != null) { LastMessage = plan.Error; return false; }
        if (Settings.FreeBuilding || Council.CanAfford(plan.RoadCost + plan.ClearCost)) return true;
        LastMessage = plan.ClearCost > 0 ? $"Not enough money: roads and buying out what's there cost £{plan.RoadCost + plan.ClearCost:N0}" : "Not enough money for the new roads";
        return false;
    }

    void ClearForPlan(ZonePlan plan)
    {
        if (plan.Cleared.Count == 0) return;
        if (!Settings.FreeBuilding) Council.SpendOnRoads(plan.ClearCost);
        foreach (var id in plan.Cleared) if (Zones.Lots[id].Alive) DemolishLot(id);
    }

    Zone Sold(Zone zone, List<int> roads, ZonePlan plan)
    {
        if (zone.SaleIncome > 0) Council.SellLots(zone.SaleIncome);
        LastMessage = zone.Lots.Count == 0 ? "No lots fitted" :
            $"{zone.Lots.Count} lots zoned" + (zone.SaleIncome > 0 ? $", sold for £{zone.SaleIncome:N0}" : ", kept as council housing") +
            (plan.Cleared.Count > 0 ? $"; {plan.Cleared.Count} old lots cleared for £{plan.ClearCost:N0}" : "");
        // clearing people's homes can't be taken back, so only plain zoning can be undone
        if (plan.Cleared.Count > 0) ForgetUndo();
        else RememberLots($"the {StyleInfo.Get(zone.Style).Name.ToLower()}", zone.Lots.ToArray(), roads, plan.RoadCost, zone.SaleIncome);
        UpdateDemand();
        if (Settings.FastGrowth) GrowNow();
        return zone;
    }

    // ---------------------------------------------------------------- demolition

    /// <summary>
    /// What clearing a lot costs the council. An empty private plot is bought back for what it was sold for;
    /// a building costs its owner's price and a bit more; the council's own buildings only cost the wrecking crew.
    /// </summary>
    public float DemolitionCost(int lotId)
    {
        var lot = Zones.Lots[lotId];
        if (lot.Building < 0) return 0;
        var b = Zones.Buildings[lot.Building];
        if (b.IsService) return b.State == BuildState.Built ? ServiceInfo.Get(b.Service).Cost * 0.03f : 0;
        float price = StyleInfo.Get(b.Style).SalePrice;
        if (b.State == BuildState.Planned) return b.Tenure == Tenure.Social ? 0 : price;
        return b.Tenure == Tenure.Social ? price * 0.4f : price * 2.5f;
    }

    /// <summary>The bulldozer: clears a lot and pays for it.</summary>
    public bool Bulldoze(int lotId)
    {
        float cost = DemolitionCost(lotId);
        if (!Settings.FreeBuilding && cost > 0 && !Council.CanAfford(cost)) { LastMessage = $"Not enough money to buy this out (£{cost:N0})"; return false; }
        if (!Settings.FreeBuilding && cost > 0) Council.SpendOnRoads(cost);
        DemolishLot(lotId);
        LastMessage = cost > 0 ? $"Lot cleared (£{cost:N0})" : "Lot cleared";
        return true;
    }

    /// <summary>Takes a road away, joining up what it used to cut.</summary>
    void RemoveAndHeal(int seg)
    {
        var s = Roads.Segments[seg];
        if (!s.Alive) return;
        int a = s.A, b = s.B;
        Roads.RemoveSegment(seg);
        bool healed = Roads.Heal(a);
        healed |= Roads.Heal(b);
        if (healed) Roads.Finish();
    }

    // ---------------------------------------------------------------- undo

    sealed class UndoStep
    {
        public string What;
        public int Day;
        public readonly HashSet<int> Roads = new();
        public int[] Lots = Array.Empty<int>();
        public double Paid, Sold;
    }

    readonly List<UndoStep> _undo = new();
    List<int> _tracking;
    const int UndoSteps = 30, UndoDays = 5;

    UndoStep LastUndo()
    {
        while (_undo.Count > 0 && Clock.Day - _undo[^1].Day > UndoDays) _undo.RemoveAt(_undo.Count - 1);
        return _undo.Count > 0 ? _undo[^1] : null;
    }

    public bool CanUndo => LastUndo() != null;
    public string UndoText => LastUndo()?.What ?? "";
    void ForgetUndo() => _undo.Clear();

    void Remember(UndoStep u)
    {
        if (Settings.FastGrowth) return;   // towns built by the generator aren't the player's to undo
        u.Day = Clock.Day;
        _undo.Add(u);
        if (_undo.Count > UndoSteps) _undo.RemoveAt(0);
    }

    void RememberRoads(string what, List<int> made, double cost)
    {
        var u = new UndoStep { What = what, Paid = Settings.FreeBuilding ? 0 : cost };
        u.Roads.UnionWith(made);
        Remember(u);
    }

    void RememberLots(string what, int[] lots, List<int> roads, double cost, double sold)
    {
        var u = new UndoStep { What = what, Lots = lots, Paid = Settings.FreeBuilding ? 0 : cost, Sold = sold };
        if (roads != null) u.Roads.UnionWith(roads.Where(id => Roads.Segments[id].Alive));
        Remember(u);
    }

    void UndoSplit(int old, int s1, int s2)
    {
        if (_tracking != null && _tracking.Contains(old)) { _tracking.Add(s1); _tracking.Add(s2); }
        foreach (var u in _undo) if (u.Roads.Remove(old)) { u.Roads.Add(s1); u.Roads.Add(s2); }
    }

    void UndoMerged(int s1, int s2, int merged)
    {
        // a piece that is only half this step's road stays when the step is undone
        foreach (var u in _undo) { bool a = u.Roads.Remove(s1), b = u.Roads.Remove(s2); if (a && b) u.Roads.Add(merged); }
    }

    /// <summary>Takes back the last road, zone or service built in the past few days and returns the money.</summary>
    public bool Undo()
    {
        var u = LastUndo();
        if (u == null) { LastMessage = "Nothing to undo"; return false; }
        if (u.Sold > 0 && !Council.CanAfford(u.Sold - u.Paid)) { LastMessage = "Not enough money to buy the lots back"; return false; }
        _undo.RemoveAt(_undo.Count - 1);
        foreach (var l in u.Lots) if (Zones.Lots[l].Alive) DemolishLot(l);
        foreach (var r in u.Roads.ToList()) if (Roads.Segments[r].Alive) RemoveAndHeal(r);
        if (u.Roads.Count > 0) AfterRoadChange();
        if (u.Paid > 0) Council.SpendOnRoads(-u.Paid);
        if (u.Sold > 0) Council.SellLots(-u.Sold);
        UpdateDemand();
        LastMessage = $"Undone: {u.What}" + (u.Paid - u.Sold > 0 ? $" (£{u.Paid - u.Sold:N0} back)" : "");
        return true;
    }
}
