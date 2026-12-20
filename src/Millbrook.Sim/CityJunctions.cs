using System.Numerics;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Transport;

namespace Millbrook;

/// <summary>
/// Junction control: the player can put traffic lights in or take them out, set give way, stop and
/// priority signs on each road into a junction, say which lanes turn which way, and add zebra and
/// push-button crossings at junctions or part-way along a road.
/// </summary>
public sealed partial class City
{
    public const float LightsCost = 12000, SignCost = 300, ZebraCost = 4000, SignalCrossingCost = 15000;

    public static string ControlName(JunctionControl c) => c switch
    {
        JunctionControl.Lights => "Traffic lights", JunctionControl.Priority => "Signs and markings",
        JunctionControl.Roundabout => "Roundabout", _ => "No control",
    };
    public static string SignName(ApproachSign s) => s switch
    {
        ApproachSign.Priority => "Priority", ApproachSign.GiveWay => "Give way", ApproachSign.Stop => "Stop", _ => "Automatic",
    };
    public static string CrossingName(Crossing c) => c switch { Crossing.Zebra => "Zebra", Crossing.Signal => "Push-button", _ => "None" };
    public static float CrossingCost(Crossing c) => c switch { Crossing.Zebra => ZebraCost, Crossing.Signal => SignalCrossingCost, _ => 0 };

    bool PayForRoads(float cost)
    {
        if (cost <= 0 || Settings.FreeBuilding) return true;
        if (!Council.CanAfford(cost)) { LastMessage = $"Not enough money (£{cost:N0})"; return false; }
        Council.SpendOnRoads(cost);
        return true;
    }

    void JunctionChanged()
    {
        Roads.Finish();
        RefreshNetwork();
    }

    bool IsJunction(int node) => node >= 0 && node < Roads.Nodes.Count && Roads.Nodes[node].Alive && Roads.Nodes[node].RoundaboutId < 0;

    /// <summary>Puts traffic lights in (Lights) or takes them out (Priority: signs and road markings). The choice sticks.</summary>
    public bool SetJunctionControl(int node, JunctionControl control)
    {
        if (!IsJunction(node)) { LastMessage = "Roundabouts look after themselves"; return false; }
        var n = Roads.Nodes[node];
        if (control is not (JunctionControl.Lights or JunctionControl.Priority)) { LastMessage = "Choose lights or signs"; return false; }
        if (n.Segs.Count < 3) { LastMessage = "Only junctions of three or more roads can have lights or signs"; return false; }
        if (n.Control == control && n.ControlLocked) { LastMessage = "No change"; return false; }
        if (n.Control != control && control == JunctionControl.Lights && !PayForRoads(LightsCost)) return false;
        n.Control = control; n.ControlLocked = true;
        JunctionChanged();
        LastMessage = control == JunctionControl.Lights ? $"Traffic lights installed (£{LightsCost:N0})" : "Traffic lights removed: signs and markings";
        return true;
    }

    /// <summary>Hands a junction back to the game: lights where two main roads cross, give-way elsewhere; signs and lane control cleared.</summary>
    public bool ResetJunction(int node)
    {
        if (!IsJunction(node)) return false;
        var n = Roads.Nodes[node];
        n.ControlLocked = false; n.GreenSeconds = 0;
        foreach (var sid in n.Segs)
        {
            var s = Roads.Segments[sid]; int e = s.EndAt(node);
            s.Sign[e] = ApproachSign.Auto; s.LaneTurns[e] = null;
        }
        JunctionChanged();
        LastMessage = "Junction back to automatic";
        return true;
    }

    /// <summary>How long each road's green lasts at a set of lights (8–60 seconds).</summary>
    public bool SetGreenTime(int node, int seconds)
    {
        if (node >= 0 && node < Roads.Nodes.Count && Roads.Nodes[node].RoundaboutId >= 0) return SetRoundaboutGreen(Roads.Nodes[node].RoundaboutId, seconds);
        if (!IsJunction(node)) return false;
        Roads.Nodes[node].GreenSeconds = (byte)Math.Clamp(seconds, 8, 60);
        JunctionChanged();
        LastMessage = $"Green for {Roads.Nodes[node].GreenSeconds} seconds each way";
        return true;
    }

    /// <summary>The sign facing traffic that arrives at the junction along this road.</summary>
    public bool SetSign(int seg, int node, ApproachSign sign)
    {
        if (IsRoundaboutNode(node)) { LastMessage = "Traffic always gives way to the right at a roundabout"; return false; }
        if (!IsJunction(node) || !Roads.Segments[seg].Alive) { LastMessage = "Not at a junction"; return false; }
        var s = Roads.Segments[seg]; int e = s.EndAt(node);
        if (s.Sign[e] == sign) { LastMessage = "No change"; return false; }
        if (s.LanesInto(e) == 0) { LastMessage = "No traffic arrives along that road"; return false; }
        if (sign != ApproachSign.Auto && !PayForRoads(SignCost)) return false;
        s.Sign[e] = sign;
        JunctionChanged();
        LastMessage = sign == ApproachSign.Auto ? "Sign removed" : $"{SignName(sign)} sign put up (£{SignCost:N0})";
        return true;
    }

    /// <summary>Lane control: which ways each lane arriving at the junction may go (TurnBits per lane, lane 0 nearest the centre). Null goes back to automatic.</summary>
    public bool SetLaneTurns(int seg, int node, byte[] turns)
    {
        bool rb = IsRoundaboutNode(node);
        if ((!rb && !IsJunction(node)) || !Roads.Segments[seg].Alive) { LastMessage = "Not at a junction"; return false; }
        var s = Roads.Segments[seg]; int e = s.EndAt(node);
        if (rb && RoadType.IsRing(s.Type)) { LastMessage = "Set the arrows on the roads into the roundabout"; return false; }
        if (turns != null)
        {
            int lanes = s.LanesInto(e);
            if (turns.Length != lanes) { LastMessage = $"That road has {lanes} lane{(lanes == 1 ? "" : "s")} into the junction"; return false; }
            byte can = LaneGraph.TurnsAvailable(Roads, s, node);
            byte any = 0;
            foreach (var t in turns) any |= (byte)(t & can);
            if (any == 0) { LastMessage = "At least one lane must lead somewhere"; return false; }
            // at a roundabout the arrows only sort traffic into lanes: every exit must still be reachable
            if (rb && (any & can) != can) { LastMessage = $"Every exit needs a lane: nothing marked {MissingTurns((byte)(can & ~any))}"; return false; }
            turns = turns.Select(t => (byte)(t & TurnBits.All)).ToArray();
        }
        s.LaneTurns[e] = turns;
        JunctionChanged();
        LastMessage = turns == null ? "Lanes back to automatic" : "Lane arrows painted";
        return true;
    }

    static string MissingTurns(byte bits) => string.Join(" or ", new[] { (TurnBits.Left, "left"), (TurnBits.Straight, "ahead"), (TurnBits.Right, "right") }.Where(x => (bits & x.Item1) != 0).Select(x => x.Item2));

    /// <summary>A crossing over this road where it meets the junction.</summary>
    public bool SetCrossing(int seg, int node, Crossing kind)
    {
        var s = Roads.Segments[seg];
        if (!s.Alive || node < 0 || !Roads.Nodes[node].Alive) return false;
        int e = s.EndAt(node);
        if (s.Cross[e] == kind) { LastMessage = "No change"; return false; }
        if (RoadType.IsRing(s.Type)) { LastMessage = "Put crossings on the roads into the roundabout"; return false; }
        if (kind != Crossing.None && s.Length < 2 * (RoadNetwork.CrossDepth + 4)) { LastMessage = "That stretch of road is too short for a crossing"; return false; }
        if (!PayForRoads(CrossingCost(kind))) return false;
        s.Cross[e] = kind;
        JunctionChanged();
        LastMessage = kind == Crossing.None ? "Crossing removed" : $"{CrossingName(kind)} crossing built (£{CrossingCost(kind):N0})";
        return true;
    }

    /// <summary>A crossing part-way along a road, at the nearest point to p. The road is cut in two there.</summary>
    public bool BuildCrossing(Vector2 p, Crossing kind, float reach = 8f)
    {
        if (kind == Crossing.None) return false;
        int seg = Roads.NearestSegment(p, reach, out float along);
        if (seg < 0) { LastMessage = "Click on a road"; return false; }
        var s = Roads.Segments[seg];
        if (RoadType.IsRing(s.Type)) { LastMessage = "Put crossings on the roads into the roundabout"; return false; }
        // near a junction: the crossing goes on that arm of the junction
        float keep = 14f;
        if (along < s.TrimA + keep) return SetCrossing(seg, s.A, kind);
        if (s.Length - along < s.TrimB + keep) return SetCrossing(seg, s.B, kind);
        if (!Settings.FreeBuilding && !Council.CanAfford(CrossingCost(kind))) { LastMessage = $"Not enough money (£{CrossingCost(kind):N0})"; return false; }
        int node = Roads.SplitSegment(seg, s.Center.TAt(along));
        var n = Roads.Nodes[node];
        var first = Roads.Segments[n.Segs[0]];
        first.Cross[first.EndAt(node)] = kind;
        if (!Settings.FreeBuilding) Council.SpendOnRoads(CrossingCost(kind));
        JunctionChanged();
        foreach (var lotId in Zones.LotsInConflict()) DemolishLot(lotId);
        LastMessage = $"{CrossingName(kind)} crossing built (£{CrossingCost(kind):N0})";
        return true;
    }

    /// <summary>Every marked crossing: where it is, which way the road runs there, and how wide the road is.</summary>
    public IEnumerable<(int key, Crossing kind, Vector2 pos, Vector2 dir, float halfWidth)> AllCrossings()
    {
        foreach (var s in Roads.Segments)
        {
            if (!s.Alive) continue;
            for (int e = 0; e < 2; e++)
            {
                if (s.Cross[e] == Crossing.None) continue;
                float at = s.CrossingS(e);
                yield return (RoadSegment.CrossKey(s.Id, e), s.Cross[e], s.Center.PointAt(at), s.Center.DirAt(at), s.HalfWidth);
            }
        }
    }
}
