namespace Millbrook.Roads;

public sealed partial class RoadNetwork
{
    /// <summary>The nodes of a roundabout's ring.</summary>
    public IEnumerable<RoadNode> RingNodes(int rb) => Nodes.Where(n => n.Alive && n.RoundaboutId == rb);

    /// <summary>The arcs of a roundabout's ring.</summary>
    public IEnumerable<RoadSegment> RingSegments(int rb) =>
        Segments.Where(s => s.Alive && RoadType.IsRing(s.Type) && Nodes[s.A].RoundaboutId == rb);

    /// <summary>Lanes round the ring (1 or 2).</summary>
    public int RingLanes(int rb) => RingSegments(rb).Select(s => s.RT.LanesFwd).DefaultIfEmpty(1).First();

    /// <summary>Repaints a roundabout's ring as one lane or two (the ring stays the same size; the island and the entries give way to the wider road).</summary>
    public void SetRingLanes(int rb, int lanes)
    {
        int type = lanes >= 2 ? RoadType.RoundaboutRing2 : RoadType.RoundaboutRing;
        foreach (var s in RingSegments(rb).ToList())
        {
            s.Type = type;
            ComputeProfile(s);
        }
        Finish();
    }
}
