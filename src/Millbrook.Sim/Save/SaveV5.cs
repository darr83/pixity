using Millbrook.Roads;

namespace Millbrook.Save;

/// <summary>
/// Version 5 of the save file: the road building update (parking bays and yellow lines, bike lanes,
/// one-way direction and narrowed pavements on every road). Older saves get each road type's usual
/// kerbside (double yellow lines on high streets) and no bike lanes.
/// </summary>
static class SaveV5
{
    public static void Write(City c, BinaryWriter w)
    {
        var segs = c.Roads.Segments;
        w.Write(segs.Count);
        foreach (var s in segs)
        {
            w.Write((byte)s.Kerb); w.Write((byte)s.Bike); w.Write(s.Flip); w.Write(s.PavementCut);
        }
    }

    public static void Read(City c, BinaryReader r)
    {
        var segs = c.Roads.Segments;
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var kerb = (Kerbside)r.ReadByte(); var bike = (BikeLane)r.ReadByte(); bool flip = r.ReadBoolean(); float cut = r.ReadSingle();
            if (i >= segs.Count) continue;
            segs[i].Kerb = kerb; segs[i].Bike = bike; segs[i].Flip = flip; segs[i].PavementCut = cut;
        }
        c.Roads.Finish();
    }

    /// <summary>Roads from saves before version 5: each type's usual kerbside.</summary>
    public static void Upgrade(City c)
    {
        foreach (var s in c.Roads.Segments) s.Kerb = s.RT.DefaultKerb;
        c.Roads.Finish();
    }
}
