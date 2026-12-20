using System.Numerics;
using Millbrook.Roads;

namespace Millbrook;

/// <summary>
/// Roundabout control: one or two lanes round the ring, lane arrows on the roads in (which exits each
/// lane is for), crossings on the arms, and traffic lights on every entry (a signalled roundabout).
/// </summary>
public sealed partial class City
{
    /// <summary>Signal heads for one entry of a roundabout (the entry and the ring traffic just before it).</summary>
    public const float RoundaboutLightsPerEntry = 6000;

    bool IsRoundaboutNode(int node) => node >= 0 && node < Roads.Nodes.Count && Roads.Nodes[node].Alive && Roads.Nodes[node].RoundaboutId >= 0;

    bool LiveRoundabout(int rb) => rb >= 0 && rb < Roads.Roundabouts.Count && Roads.Roundabouts[rb].Alive && Roads.RingNodes(rb).Any();

    /// <summary>The roundabout whose ring or island is at p (or -1).</summary>
    public int RoundaboutAt(Vector2 p, float reach = 4f)
    {
        int best = -1; float bd = float.MaxValue;
        foreach (var r in Roads.Roundabouts)
        {
            if (!LiveRoundabout(r.Id)) continue;
            float d = Vector2.Distance(r.Centre, p);
            float hw = Roads.RingSegments(r.Id).Select(s => s.HalfWidth).DefaultIfEmpty(2.5f).Max();
            if (d < r.Radius + hw + reach && d < bd) { bd = d; best = r.Id; }
        }
        return best;
    }

    /// <summary>The roads into and out of a roundabout: each with the ring node it meets.</summary>
    public List<(RoadSegment seg, int node)> RoundaboutArms(int rb)
    {
        var list = new List<(RoadSegment, int)>();
        foreach (var n in Roads.RingNodes(rb))
            foreach (var sid in n.Segs)
                if (!RoadType.IsRing(Roads.Segments[sid].Type)) list.Add((Roads.Segments[sid], n.Id));
        return list;
    }

    /// <summary>Ring nodes where traffic can come in (these get signal heads).</summary>
    IEnumerable<RoadNode> RoundaboutEntries(int rb) =>
        Roads.RingNodes(rb).Where(n => n.Segs.Any(sid => !RoadType.IsRing(Roads.Segments[sid].Type) && Roads.Segments[sid].LanesInto(Roads.Segments[sid].EndAt(n.Id)) > 0));

    public bool RoundaboutSignalled(int rb) => Roads.RingNodes(rb).Any(n => n.ControlLocked);

    public float RoundaboutLightsCost(int rb) => RoundaboutLightsPerEntry * Math.Max(1, RoundaboutEntries(rb).Count());

    /// <summary>What it costs to widen a roundabout's ring to two lanes.</summary>
    public float RoundaboutWidenCost(int rb) =>
        Roads.RingSegments(rb).Sum(s => s.Length) * (RoadType.Get(RoadType.RoundaboutRing2).CostPerMetre - RoadType.Get(RoadType.RoundaboutRing).CostPerMetre);

    /// <summary>One or two lanes round the ring. Widening eats into the island and the ends of the roads in; buildings in the way are cleared.</summary>
    public bool SetRoundaboutLanes(int rb, int lanes)
    {
        if (!LiveRoundabout(rb)) { LastMessage = "No roundabout there"; return false; }
        lanes = Math.Clamp(lanes, 1, 2);
        if (Roads.RingLanes(rb) == lanes) { LastMessage = "No change"; return false; }
        var r = Roads.Roundabouts[rb];
        if (lanes == 2 && r.Radius - RoadType.Get(RoadType.RoundaboutRing2).HalfWidth < 8f) { LastMessage = "Too small for two lanes: build a bigger roundabout"; return false; }
        float cost = lanes == 2 ? RoundaboutWidenCost(rb) : 0;
        if (!PayForRoads(cost)) return false;
        Roads.SetRingLanes(rb, lanes);
        AfterRoadChange();
        LastMessage = lanes == 2 ? $"Two lanes round the roundabout (£{cost:N0})" : "One lane round the roundabout";
        return true;
    }

    /// <summary>Traffic lights on every entry of a roundabout (and on the ring just before each one), or back to give way.</summary>
    public bool SetRoundaboutSignals(int rb, bool on)
    {
        if (!LiveRoundabout(rb)) { LastMessage = "No roundabout there"; return false; }
        if (RoundaboutSignalled(rb) == on) { LastMessage = "No change"; return false; }
        if (on && !PayForRoads(RoundaboutLightsCost(rb))) return false;
        float cost = RoundaboutLightsCost(rb);
        foreach (var n in Roads.RingNodes(rb)) n.ControlLocked = false;
        if (on) foreach (var n in RoundaboutEntries(rb)) n.ControlLocked = true;
        JunctionChanged();
        LastMessage = on ? $"Traffic lights on the roundabout (£{cost:N0})" : "Roundabout lights taken out: give way to the right";
        return true;
    }

    /// <summary>How long each green lasts at a signalled roundabout (8–60 seconds), at every entry.</summary>
    public bool SetRoundaboutGreen(int rb, int seconds)
    {
        if (!LiveRoundabout(rb)) return false;
        byte g = (byte)Math.Clamp(seconds, 8, 60);
        foreach (var n in Roads.RingNodes(rb)) n.GreenSeconds = g;
        JunctionChanged();
        LastMessage = $"Green for {g} seconds at each entry";
        return true;
    }

    /// <summary>A roundabout back to how it was built: give way, automatic lanes (the ring keeps its lanes and crossings stay).</summary>
    public bool ResetRoundabout(int rb)
    {
        if (!LiveRoundabout(rb)) return false;
        foreach (var n in Roads.RingNodes(rb)) { n.ControlLocked = false; n.GreenSeconds = 0; }
        foreach (var (s, node) in RoundaboutArms(rb)) s.LaneTurns[s.EndAt(node)] = null;
        JunctionChanged();
        LastMessage = "Roundabout back to automatic";
        return true;
    }
}
