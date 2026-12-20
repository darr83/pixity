using System.Numerics;
using Millbrook.Core;
using Millbrook.Rail;

namespace Millbrook.Save;

/// <summary>
/// Version 8 of the save file: the railway (track, stations, depots), which stops are stations or
/// the main line at the edge of the map, and how many carriages each train line runs. Older saves
/// have no railway. Trains start the day again from their depots after loading, like buses.
/// </summary>
static class SaveV8
{
    static void W(BinaryWriter w, Vector2 v) { w.Write(v.X); w.Write(v.Y); }
    static Vector2 RV(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle());

    public static void Write(City c, BinaryWriter w)
    {
        var net = c.Rail.Net;
        w.Write(net.Nodes.Count);
        foreach (var n in net.Nodes) { w.Write(n.Alive); W(w, n.Pos); w.Write(n.Height); }
        w.Write(net.Tracks.Count);
        foreach (var t in net.Tracks)
        {
            w.Write(t.Alive); w.Write(t.A); w.Write(t.B);
            W(w, t.Curve.P0); W(w, t.Curve.P1); W(w, t.Curve.P2); W(w, t.Curve.P3);
            w.Write(t.Alive ? t.Heights.Length : 0);
            if (t.Alive) foreach (var h in t.Heights) w.Write(h);
        }
        w.Write(net.Stations.Count);
        foreach (var s in net.Stations) { w.Write(s.Alive); w.Write(s.Track); w.Write(s.S); w.Write((sbyte)s.Side); w.Write(s.Name ?? ""); w.Write(s.Stop); }
        w.Write(net.Depots.Count);
        foreach (var d in net.Depots) { w.Write(d.Alive); w.Write(d.Track); w.Write(d.S); w.Write((sbyte)d.Side); }
        var tr = c.Transit;
        w.Write(tr.Stops.Count);
        foreach (var s in tr.Stops) { w.Write(s.Station); w.Write(s.Portal); }
        w.Write(tr.Lines.Count);
        foreach (var l in tr.Lines) w.Write((byte)l.Cars);
        w.Write(c.Rail.InTotal); w.Write(c.Rail.OutTotal); w.Write(c.Rail.Rng.State);
    }

    public static void Read(City c, BinaryReader r)
    {
        var net = c.Rail.Net;
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) { bool alive = r.ReadBoolean(); var p = RV(r); net.LoadNode(p, r.ReadSingle(), alive); }
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            bool alive = r.ReadBoolean(); int a = r.ReadInt32(), b = r.ReadInt32();
            var curve = new CubicBezier(RV(r), RV(r), RV(r), RV(r));
            var h = new float[r.ReadInt32()];
            for (int k = 0; k < h.Length; k++) h[k] = r.ReadSingle();
            net.LoadTrack(alive, a, b, curve, h);
        }
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
            net.LoadStation(new Station { Id = i, Alive = r.ReadBoolean(), Track = r.ReadInt32(), S = r.ReadSingle(), Side = r.ReadSByte(), Name = r.ReadString(), Stop = r.ReadInt32() });
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
            net.LoadDepot(new RailDepot { Id = i, Alive = r.ReadBoolean(), Track = r.ReadInt32(), S = r.ReadSingle(), Side = r.ReadSByte() });
        net.LoadDone();
        var tr = c.Transit;
        n = r.ReadInt32();
        for (int i = 0; i < n; i++) { int st = r.ReadInt32(), portal = r.ReadInt32(); if (i < tr.Stops.Count) { tr.Stops[i].Station = st; tr.Stops[i].Portal = portal; } }
        n = r.ReadInt32();
        for (int i = 0; i < n; i++) { int cars = r.ReadByte(); if (i < tr.Lines.Count) tr.Lines[i].Cars = Math.Clamp(cars, 3, 8); }
        c.Rail.InTotal = r.ReadInt64(); c.Rail.OutTotal = r.ReadInt64(); c.Rail.Rng.State = r.ReadUInt64();
        if (net.Tracks.Count > 0) net.SyncCrossings();
    }
}
