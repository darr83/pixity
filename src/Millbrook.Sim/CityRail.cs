using System.Numerics;
using Millbrook.Core;
using Millbrook.Rail;
using Millbrook.Transport;

namespace Millbrook;

/// <summary>Railway commands: laying track, stations, depots and train lines.</summary>
public sealed partial class City
{
    public Railway Rail;

    void InitRail()
    {
        Rail = new Railway(this);
        Rail.Sim.Reached += Transit.OnTrainReached;
        Rail.Sim.Recalled += Transit.OnTrainsRecalled;
        Traffic.NodeClosed = Rail.Sim.CrossingClosed;
        Zones.Blocked = p => Rail.Net.Tracks.Count > 0 && Rail.Net.Occupied(p, 1.5f);
        Zones.NothingBlocked = () => Rail.Net.Tracks.Count == 0;
    }

    public float TrackCost(CubicBezier curve)
    {
        var pl = Polyline.FromCurve(curve, 3f);
        return pl.Length * Railway.TrackCostPerMetre + Rail.Net.BridgeLength(pl) * Railway.BridgeExtraPerMetre;
    }

    /// <summary>What laying track from a to b would be: the curve, its cost, and why it can't be built (or null).</summary>
    public (CubicBezier curve, float cost, string problem) PlanTrack(Vector2 a, Vector2? ctrl, Vector2 b)
    {
        var curve = Rail.Net.PlanTrack(a, ctrl, b);
        return (curve, TrackCost(curve), Rail.Net.CheckTrack(curve));
    }

    /// <summary>Lays double track from a to b. Ends that touch existing track join it smoothly.</summary>
    public bool BuildTrack(Vector2 a, Vector2? ctrl, Vector2 b)
    {
        var (curve, cost, problem) = PlanTrack(a, ctrl, b);
        if (problem != null) { LastMessage = problem; return false; }
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = $"Not enough money (£{cost:N0})"; return false; }
        var t = Rail.Net.AddTrack(curve);
        if (t == null) { LastMessage = "Can't lay track there"; return false; }
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        RailChanged();
        int crossings = t.Crossings.Count;
        bool portal = Rail.Net.Nodes[t.A].Portal || Rail.Net.Nodes[t.B].Portal;
        LastMessage = $"Laid {t.Length:N0} m of railway (£{cost:N0})" + (crossings > 0 ? $", {crossings} level crossing{(crossings == 1 ? "" : "s")}" : "") +
                      (portal ? ". It reaches the edge of the map: trains can now run to the rest of the country" : "");
        return true;
    }

    /// <summary>Lays track along an exact curve (generated layouts use this; the player's tool uses BuildTrack).</summary>
    public RailTrack BuildTrackCurve(CubicBezier curve)
    {
        var problem = Rail.Net.CheckTrack(curve);
        if (problem != null) { LastMessage = problem; return null; }
        float cost = TrackCost(curve);
        if (!Settings.FreeBuilding && !Council.CanAfford(cost)) { LastMessage = $"Not enough money (£{cost:N0})"; return null; }
        var t = Rail.Net.AddTrack(curve);
        if (t == null) { LastMessage = "Can't lay track there"; return null; }
        if (!Settings.FreeBuilding) Council.SpendOnRoads(cost);
        RailChanged();
        return t;
    }

    void RailChanged()
    {
        if (Rail.Net.SyncCrossings()) { RefreshNetwork(); foreach (var lotId in Zones.LotsInConflict()) DemolishLot(lotId); }
        Transit.Version++;
    }

    public void RemoveTrack(int id)
    {
        Rail.Net.RemoveTrack(id);
        RailChanged();
        LastMessage = "Track lifted";
    }

    public Station BuildStation(Vector2 p)
    {
        if (!Settings.FreeBuilding && !Council.CanAfford(Railway.StationCost)) { LastMessage = $"Not enough money (£{Railway.StationCost:N0})"; return null; }
        var st = Rail.Net.AddStation(p, out var err);
        if (st == null) { LastMessage = err; return null; }
        if (!Settings.FreeBuilding) Council.SpendOnService(Railway.StationCost);
        Transit.Version++;
        if (!Settings.FastForward) Transit.Tick(Clock.Seconds); else Transit.RebuildNow();
        var stop = Transit.Stops[st.Stop];
        LastMessage = $"{st.Name} station built (£{Railway.StationCost:N0})" + (stop.Seg < 0 ? ". There is no road nearby: people will have a long walk" : "");
        return st;
    }

    public RailDepot BuildTrainDepot(Vector2 p)
    {
        if (!Settings.FreeBuilding && !Council.CanAfford(Railway.DepotCost)) { LastMessage = $"Not enough money (£{Railway.DepotCost:N0})"; return null; }
        var d = Rail.Net.AddDepot(p, out var err);
        if (d == null) { LastMessage = err; return null; }
        if (!Settings.FreeBuilding) Council.SpendOnService(Railway.DepotCost);
        Transit.Version++;
        LastMessage = $"Train depot built (£{Railway.DepotCost:N0}): sidings for {RailNetwork.DepotTrains} trains";
        return d;
    }

    public void RemoveStation(int id)
    {
        Rail.Net.RemoveStation(id);
        Transit.Version++;
        LastMessage = "Station removed";
    }

    public void RemoveTrainDepot(int id)
    {
        Rail.Net.RemoveDepot(id);
        Transit.Version++;
        LastMessage = "Train depot removed";
    }

    /// <summary>How many carriages the line's trains have (3 to 8, 100 passengers each).</summary>
    public void SetCars(Line l, int cars)
    {
        cars = Math.Clamp(cars, 3, 8);
        if (l.Mode != TransitMode.Train || l.Cars == cars) return;
        l.Cars = cars;
        // trains are re-formed at the depot
        foreach (var v in Transit.Vehicles.Where(v => v.Line == l.Id)) v.Retired = true;
        Transit.MarkDirty(l);
        LastMessage = $"Line {l.Name}: {cars}-car trains, {l.Capacity} passengers";
    }

    /// <summary>The main-line stop at the edge of the map nearest p (for adding to a train line), or -1.</summary>
    public int PortalStopNear(Vector2 p, float reach = 80)
    {
        int best = -1; float bd = reach;
        foreach (var s in Transit.Stops)
        {
            if (!s.Alive || s.Portal < 0) continue;
            float d = Vector2.Distance(s.Pos, p);
            if (d < bd) { bd = d; best = s.Id; }
        }
        return best;
    }
}
