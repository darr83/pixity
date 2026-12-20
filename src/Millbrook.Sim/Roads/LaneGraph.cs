using System.Numerics;
using Millbrook.Core;

namespace Millbrook.Roads;

public enum Turn : byte { Left, Straight, Right, UTurn }

/// <summary>A drivable path: either a lane along a segment or a connector through a junction.</summary>
public sealed class Lane
{
    public int Id;
    public bool IsConnector;
    // segment lanes
    public int Seg = -1;
    public int Dir;           // +1 = A to B, -1 = B to A
    public int Index;         // 0 = next to the centre line, highest = kerbside
    public float CentreS0, CentreS1; // range of the segment centre line this lane covers (in travel order)
    // connectors
    public int Node = -1;
    public int From = -1, To = -1;
    public Turn Turn;
    public int ApproachRank;
    public bool StopLine;                 // a stop sign faces this approach
    public int CrossIn = -1, CrossOut = -1; // pedestrian crossings driven over on the way in and out (RoadSegment.CrossKey)
    public int FromSegDir = -1, ToSegDir = -1;
    public readonly List<int> Conflicts = new();

    public Polyline Path;
    public float Speed;
    public readonly List<int> Next = new();
    public float Length => Path.Length;

    /// <summary>Converts a distance along the segment centre (from node A) into a position on this lane.</summary>
    public float CentreToLane(float centreS)
    {
        float span = CentreS1 - CentreS0;
        float f = MathF.Abs(span) < 1e-3f ? 0 : (centreS - CentreS0) / span;
        return Math.Clamp(f, 0, 1) * Length;
    }

    public float LaneToCentre(float pos)
    {
        float f = Length > 0 ? pos / Length : 0;
        return CentreS0 + (CentreS1 - CentreS0) * f;
    }
}

/// <summary>
/// Lanes and junction connectors derived from the road network. Rebuilt whenever the network changes.
/// Traffic keeps left: forward lanes sit on the left of the direction of travel.
/// </summary>
public sealed class LaneGraph
{
    public readonly List<Lane> Lanes = new();
    /// <summary>SegDir key = seg*2 + (dir &gt; 0 ? 0 : 1). Lanes ordered centre to kerb.</summary>
    public readonly Dictionary<int, int[]> BySegDir = new();
    public readonly Dictionary<int, List<int>> ConnectorsByNode = new();
    public int NetworkVersion = -1;

    public static int SegDir(int seg, int dir) => seg * 2 + (dir > 0 ? 0 : 1);
    public static int SegOf(int segDir) => segDir >> 1;
    public static int DirOf(int segDir) => (segDir & 1) == 0 ? 1 : -1;

    public int[] LanesOf(int segDir) => BySegDir.TryGetValue(segDir, out var l) ? l : Array.Empty<int>();

    public void Build(RoadNetwork net)
    {
        Lanes.Clear();
        BySegDir.Clear();
        ConnectorsByNode.Clear();

        foreach (var s in net.Segments)
        {
            if (!s.Alive) continue;
            var rt = s.RT;
            float L = s.Length;
            float s0 = s.TrimA, s1 = L - s.TrimB;
            if (s1 - s0 < 1f) { float m = L * 0.5f; s0 = m - 0.5f; s1 = m + 0.5f; }
            var core = s.Center.Slice(s0, s1);
            if (rt.OneWay) AddDir(s, s.OneWayDir, rt.LanesFwd, core, s0, s1, rt);
            else
            {
                AddDir(s, +1, rt.LanesFwd, core, s0, s1, rt);
                if (rt.LanesBack > 0) AddDir(s, -1, rt.LanesBack, core, s0, s1, rt);
            }
        }

        foreach (var n in net.Nodes)
        {
            if (!n.Alive) continue;
            BuildNodeConnectors(net, n);
        }
        NetworkVersion = net.Version;
    }

    void AddDir(RoadSegment s, int dir, int count, Polyline core, float s0, float s1, RoadType rt)
    {
        var ids = new int[count];
        Polyline dirCore = dir > 0 ? core : new Polyline(core.P.Reverse().ToArray());
        for (int i = 0; i < count; i++)
        {
            float off;
            if (rt.OneWay) off = ((count - 1) * 0.5f - i) * rt.LaneWidth;
            else off = rt.Median * 0.5f + (i + 0.5f) * rt.LaneWidth; // keep left
            var lane = new Lane
            {
                Id = Lanes.Count, Seg = s.Id, Dir = dir, Index = i,
                Path = dirCore.Offset(off), Speed = rt.Speed,
                CentreS0 = dir > 0 ? s0 : s1, CentreS1 = dir > 0 ? s1 : s0,
            };
            Lanes.Add(lane);
            ids[i] = lane.Id;
        }
        BySegDir[SegDir(s.Id, dir)] = ids;
    }

    void BuildNodeConnectors(RoadNetwork net, RoadNode n)
    {
        var incoming = new List<(int segDir, RoadSegment seg)>();
        var outgoing = new List<(int segDir, RoadSegment seg)>();
        foreach (var sid in n.Segs)
        {
            var s = net.Segments[sid];
            int inDir = s.B == n.Id ? 1 : -1;
            int outDir = -inDir;
            if (BySegDir.ContainsKey(SegDir(sid, inDir))) incoming.Add((SegDir(sid, inDir), s));
            if (BySegDir.ContainsKey(SegDir(sid, outDir))) outgoing.Add((SegDir(sid, outDir), s));
        }
        var made = new List<int>();
        bool isRb = n.Control == JunctionControl.Roundabout;
        int deg = n.Segs.Count;

        foreach (var (inSd, inSeg) in incoming)
        {
            var inLanes = BySegDir[inSd];
            Vector2 inHead = net.EndDir(inSeg, n.Id, true);
            bool inRing = inSeg.Type == RoadType.RoundaboutRing;
            var options = new List<(int outSd, RoadSegment seg, float turn)>();
            foreach (var (outSd, outSeg) in outgoing)
            {
                bool uturn = outSeg.Id == inSeg.Id;
                if (uturn && deg > 1) continue;
                if (isRb && !inRing && outSeg.Type != RoadType.RoundaboutRing) continue; // enter the ring only
                Vector2 outHead = net.EndDir(outSeg, n.Id, false);
                float turn = uturn ? MathF.PI : Geo.TurnAngle(inHead, outHead);
                options.Add((outSd, outSeg, turn));
            }
            int k = inLanes.Length;
            int inEnd = inSeg.EndAt(n.Id);
            // lane control set by the player (ignored if the road has since changed its number of lanes)
            byte[] mask = isRb ? null : inSeg.LaneTurns[inEnd];
            if (mask != null && mask.Length != k) mask = null;
            var sign = isRb ? ApproachSign.Auto : inSeg.Sign[inEnd];
            int rank = isRb ? (inRing ? 10 : 0) : sign switch { ApproachSign.Priority => 10, ApproachSign.GiveWay => -1, ApproachSign.Stop => -2, _ => inSeg.RT.Priority };
            foreach (var (outSd, outSeg, turn) in options)
            {
                Turn kind = outSeg.Id == inSeg.Id ? Turn.UTurn : KindOf(turn);
                var outLanes = BySegDir[outSd];
                IEnumerable<int> fromIdx;
                if (mask != null && kind != Turn.UTurn)
                {
                    byte bit = TurnBits.Of(kind);
                    fromIdx = Enumerable.Range(0, k).Where(i => (mask[i] & bit) != 0).ToArray();
                }
                else fromIdx = kind switch
                {
                    Turn.Left => new[] { k - 1 },            // kerbside lane turns left
                    Turn.Right or Turn.UTurn => new[] { 0 }, // centre lane turns right
                    _ => Enumerable.Range(0, k),
                };
                foreach (int fi in fromIdx)
                {
                    int ti = kind switch
                    {
                        Turn.Left => Math.Max(0, outLanes.Length - 1 - (k - 1 - fi)),
                        Turn.Right or Turn.UTurn => Math.Min(fi, outLanes.Length - 1),
                        _ => Math.Min(fi, outLanes.Length - 1),
                    };
                    var from = Lanes[inLanes[fi]];
                    var to = Lanes[outLanes[ti]];
                    var c = MakeConnector(from, to, n, kind);
                    c.ApproachRank = rank;
                    c.StopLine = sign == ApproachSign.Stop;
                    c.CrossIn = inSeg.Cross[inEnd] != Crossing.None ? RoadSegment.CrossKey(inSeg.Id, inEnd) : -1;
                    int outEnd = outSeg.EndAt(n.Id);
                    c.CrossOut = outSeg.Cross[outEnd] != Crossing.None && outSeg.Id != inSeg.Id ? RoadSegment.CrossKey(outSeg.Id, outEnd) : -1;
                    c.FromSegDir = inSd; c.ToSegDir = outSd;
                    from.Next.Add(c.Id);
                    made.Add(c.Id);
                }
            }
        }

        // conflicts: crossing paths or merging into the same lane
        for (int i = 0; i < made.Count; i++)
        for (int j = i + 1; j < made.Count; j++)
        {
            var a = Lanes[made[i]]; var b = Lanes[made[j]];
            if (a.From == b.From) continue;
            if (a.To == b.To || PathsCross(a.Path, b.Path))
            {
                a.Conflicts.Add(b.Id);
                b.Conflicts.Add(a.Id);
            }
        }
        ConnectorsByNode[n.Id] = made;
    }

    static Turn KindOf(float turn) => turn < -0.6f ? Turn.Left : turn > 0.6f ? Turn.Right : Turn.Straight;

    /// <summary>The ways traffic arriving at a junction along a road could go (TurnBits), whatever the lane control says.</summary>
    public static byte TurnsAvailable(RoadNetwork net, RoadSegment inSeg, int nodeId)
    {
        var n = net.Nodes[nodeId];
        if (inSeg.LanesInto(inSeg.EndAt(nodeId)) == 0) return 0;
        var inHead = net.EndDir(inSeg, nodeId, true);
        byte bits = 0;
        foreach (var sid in n.Segs)
        {
            if (sid == inSeg.Id) continue;
            var o = net.Segments[sid];
            if (o.LanesInto(1 - o.EndAt(nodeId)) == 0) continue; // nothing drives away along it
            bits |= TurnBits.Of(KindOf(Geo.TurnAngle(inHead, net.EndDir(o, nodeId, false))));
        }
        return bits;
    }

    /// <summary>What the lanes do when there is no lane control: kerbside lane left, centre lane right, all straight on.</summary>
    public static byte[] DefaultLaneTurns(int lanes)
    {
        var m = new byte[lanes];
        for (int i = 0; i < lanes; i++)
            m[i] = (byte)(TurnBits.Straight | (i == lanes - 1 ? TurnBits.Left : 0) | (i == 0 ? TurnBits.Right : 0));
        return m;
    }

    Lane MakeConnector(Lane from, Lane to, RoadNode n, Turn kind)
    {
        Vector2 p0 = from.Path.P[^1], p3 = to.Path.P[0];
        Vector2 d0 = from.Path.DirAt(from.Length - 0.01f), d3 = to.Path.DirAt(0.01f);
        float dist = Vector2.Distance(p0, p3);
        float h = kind == Turn.UTurn ? 7f : MathF.Max(1f, dist * 0.42f);
        var curve = new CubicBezier(p0, p0 + d0 * h, p3 - d3 * h, p3);
        float speed = kind switch { Turn.Straight => MathF.Min(from.Speed, to.Speed), Turn.Left => 6.5f, Turn.Right => 7.5f, _ => 3.5f };
        var c = new Lane
        {
            Id = Lanes.Count, IsConnector = true, Node = n.Id, From = from.Id, To = to.Id, Turn = kind,
            Path = Polyline.FromCurve(curve, 1.0f), Speed = speed,
        };
        c.Next.Add(to.Id);
        Lanes.Add(c);
        return c;
    }

    static bool PathsCross(Polyline a, Polyline b)
    {
        for (int i = 0; i < a.P.Length - 1; i++)
        for (int j = 0; j < b.P.Length - 1; j++)
        {
            if (!Geo.SegmentIntersect(a.P[i], a.P[i + 1], b.P[j], b.P[j + 1], out float t, out float u)) continue;
            // ignore touching at the very ends (shared start/end points)
            float sa = a.Cum[i] + t * (a.Cum[i + 1] - a.Cum[i]);
            float sb = b.Cum[j] + u * (b.Cum[j + 1] - b.Cum[j]);
            if (sa < 0.3f || sb < 0.3f || sa > a.Length - 0.3f || sb > b.Length - 0.3f) continue;
            return true;
        }
        return false;
    }

    /// <summary>The connector to use from a lane toward the next segment-direction, if any.</summary>
    public int ConnectorFrom(int laneId, int toSegDir)
    {
        foreach (var c in Lanes[laneId].Next)
            if (Lanes[c].IsConnector && Lanes[c].ToSegDir == toSegDir) return c;
        return -1;
    }

    /// <summary>Any lane of segDir that has a connector to toSegDir, closest to preferIndex.</summary>
    public int LaneTowards(int segDir, int toSegDir, int preferIndex)
    {
        int best = -1, bd = int.MaxValue;
        foreach (var l in LanesOf(segDir))
            if (ConnectorFrom(l, toSegDir) >= 0)
            {
                int d = Math.Abs(Lanes[l].Index - preferIndex);
                if (d < bd) { bd = d; best = l; }
            }
        return best;
    }
}
