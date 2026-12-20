using Millbrook.Roads;

namespace Millbrook.Save;

/// <summary>
/// Version 7 of the save file: junction control (light timings, the sign, lane control and
/// pedestrian crossing at each end of every road). Older saves have none of these, so their
/// junctions work as they always did.
/// </summary>
static class SaveV7
{
    public static void Write(City c, BinaryWriter w)
    {
        var nodes = c.Roads.Nodes;
        w.Write(nodes.Count);
        foreach (var n in nodes) w.Write(n.GreenSeconds);
        var segs = c.Roads.Segments;
        w.Write(segs.Count);
        foreach (var s in segs)
            for (int e = 0; e < 2; e++)
            {
                w.Write((byte)s.Sign[e]); w.Write((byte)s.Cross[e]);
                var t = s.LaneTurns[e];
                w.Write((byte)(t?.Length ?? 0));
                if (t != null) w.Write(t);
            }
    }

    public static void Read(City c, BinaryReader r)
    {
        var nodes = c.Roads.Nodes;
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) { byte g = r.ReadByte(); if (i < nodes.Count) nodes[i].GreenSeconds = g; }
        var segs = c.Roads.Segments;
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
            for (int e = 0; e < 2; e++)
            {
                var sign = (ApproachSign)r.ReadByte(); var cross = (Crossing)r.ReadByte();
                int len = r.ReadByte();
                byte[] turns = len > 0 ? r.ReadBytes(len) : null;
                if (i >= segs.Count) continue;
                segs[i].Sign[e] = sign; segs[i].Cross[e] = cross; segs[i].LaneTurns[e] = turns;
            }
        c.Roads.Finish();
    }
}
