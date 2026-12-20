using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Rail;
using Millbrook.Transport;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>
/// The railway: ballasted double track with sleepers and rails, viaducts over water, stations
/// (platforms, canopies, a brick station building, a footbridge and a name), depots with sidings
/// and a shed, signals that show red and green, level crossings with barriers that come down, and
/// the trains themselves in their line's colour with yellow cab ends.
/// </summary>
public partial class RailView : Node3D
{
    City _city;
    MeshInstance3D _static;
    MultiMeshInstance3D _cabs, _mids, _lamps, _arms;
    Node3D _labels;
    long _sig = long.MinValue;
    double _timer, _t;
    readonly List<(Vector3 pos, int block)> _signals = new();
    sealed class Barrier { public Vector3 Pivot; public SV2 Down; public float Len; public int Node; public float Up = 1; public Vector3 Lamp; }
    readonly List<Barrier> _barriers = new();

    static readonly Color Ballast = new("8d867b"), BallastD = new("78726a"), Sleeper = new("5b4b3d"), Steel = new("3a3d43"), Girder = new("5c6b73");
    static readonly Color Platform = new("cfcac0"), PlatformEdge = new("f2f2ee"), Canopy = new("ece7da"), Post = new("2f5d4a");
    static readonly Color Shed = new("7c929c"), ShedRoof = new("59666d"), CabYellow = new("f2c230");
    public const float RailTop = 0.32f, CarLength = 19.3f;

    public void Setup(City city, Material toon, Material vehicleMat)
    {
        _city = city;
        if (_static == null)
        {
            _static = new MeshInstance3D { MaterialOverride = toon, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
            AddChild(_static);
            _cabs = Make(CarMesh(true), vehicleMat);
            _mids = Make(CarMesh(false), vehicleMat);
            _lamps = Make(LampMesh(), vehicleMat);
            _arms = Make(ArmMesh(), vehicleMat);
            _labels = new Node3D(); AddChild(_labels);
        }
        _sig = long.MinValue;
    }

    MultiMeshInstance3D Make(Mesh mesh, Material mat)
    {
        var mmi = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, UseColors = true, Mesh = mesh },
            MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        AddChild(mmi);
        return mmi;
    }

    public void Refresh(double delta)
    {
        _t += delta;
        _timer -= delta;
        if (_timer <= 0)
        {
            _timer = 0.4;
            long sig = _city.Rail.Net.Version * 7919L + _city.Roads.Version * 31L + _city.Transit.Version;
            if (sig != _sig) { _sig = sig; BuildStatic(); }
        }
        UpdateTrains();
        UpdateLamps((float)delta);
    }

    // ---------------------------------------------------------------- track, stations, depots

    static Vector3 P(SV2 p, float h) => MeshBuilder.P(p, h);

    /// <summary>A flat strip beside the track between two offsets (positive = left of A→B) and two points along it.</summary>
    void Strip(MeshBuilder mb, RailTrack t, float s0, float s1, float o0, float o1, float lift0, float lift1, Color col)
    {
        var a = t.Center.PointAt(s0); var b = t.Center.PointAt(s1);
        var na = Geo.Left(t.Center.DirAt(s0)); var nb = Geo.Left(t.Center.DirAt(s1));
        float ha = t.HeightAtS(s0), hb = t.HeightAtS(s1);
        var q0 = P(a + na * o0, ha + lift0); var q1 = P(b + nb * o0, hb + lift0);
        var q2 = P(b + nb * o1, hb + lift1); var q3 = P(a + na * o1, ha + lift1);
        if ((q1 - q0).Cross(q2 - q0).Y < 0) mb.Quad(q0, q3, q2, q1, col); else mb.Quad(q0, q1, q2, q3, col);
    }

    void Ribbon(MeshBuilder mb, RailTrack t, float s0, float s1, float o0, float o1, float lift, Color col, float step = 3f)
    {
        for (float s = s0; s < s1 - 0.05f; s += step) Strip(mb, t, s, MathF.Min(s1, s + step), o0, o1, lift, lift, col);
    }

    void BuildStatic()
    {
        var mb = new MeshBuilder();
        var net = _city.Rail.Net;
        var terrain = _city.Terrain;
        _signals.Clear(); _barriers.Clear();
        foreach (var c in _labels.GetChildren()) c.QueueFree();

        foreach (var t in net.Tracks)
        {
            if (!t.Alive) continue;
            float L = t.Length;
            int n = t.Center.P.Length;
            for (int i = 0; i < n - 1; i++)
            {
                float s0 = t.Center.Cum[i], s1 = t.Center.Cum[i + 1];
                bool bridge = t.Bridge[i] && t.Bridge[i + 1];
                Strip(mb, t, s0, s1, -3.7f, 3.7f, 0.18f, 0.18f, Ballast);
                if (bridge)
                {
                    // a girder viaduct: side girders, and a pier every so often
                    foreach (int side in new[] { 1, -1 })
                    {
                        Strip(mb, t, s0, s1, 3.7f * side, 4.3f * side, 0.18f, 0.18f, Girder);
                        Strip(mb, t, s0, s1, 4.3f * side, 4.3f * side + 0.001f, 1.3f, -1.4f, Girder);
                        Strip(mb, t, s0, s1, 3.7f * side, 3.7f * side + 0.001f, 1.3f, 0.18f, Girder);
                        Strip(mb, t, s0, s1, 3.7f * side, 4.3f * side, 1.3f, 1.3f, Girder.Lightened(0.15f));
                    }
                    if (i % 7 == 3)
                    {
                        var c = t.Center.P[i]; var d = t.Center.DirAt(s0);
                        mb.Box(c, d, 1.2f, 3.9f, terrain.WaterLevel - 3, t.Heights[i] - 1.3f, Pal.StoneD, Pal.Stone);
                    }
                }
                else
                    foreach (int side in new[] { 1, -1 }) Strip(mb, t, s0, s1, 3.7f * side, 4.9f * side, 0.18f, -0.1f, BallastD);
                foreach (float line in new[] { RailNetwork.LineOffset, -RailNetwork.LineOffset })
                {
                    foreach (float f in new[] { 0.25f, 0.75f })
                    {
                        float sm = s0 + (s1 - s0) * f;
                        Strip(mb, t, sm - 0.14f, sm + 0.14f, line - 1.25f, line + 1.25f, 0.215f, 0.215f, Sleeper);
                    }
                    foreach (float g in new[] { -0.72f, 0.72f })
                    {
                        Strip(mb, t, s0, s1, line + g - 0.075f, line + g + 0.075f, RailTop, RailTop, Steel);
                        Strip(mb, t, s0, s1, line + g - 0.075f, line + g - 0.074f, RailTop, 0.2f, Steel);
                        Strip(mb, t, s0, s1, line + g + 0.075f, line + g + 0.076f, 0.2f, RailTop, Steel);
                    }
                }
            }
            // buffer stops where the line just ends
            foreach (int node in new[] { t.A, t.B })
            {
                var nd = net.Nodes[node];
                if (nd.Tracks.Count != 1 || nd.Portal) continue;
                var d = net.OutDir(t.Id, node);
                foreach (float line in new[] { RailNetwork.LineOffset, -RailNetwork.LineOffset })
                    mb.Box(nd.Pos + Geo.Left(d) * line + d * 1.2f, d, 0.5f, 1.1f, nd.Height + 0.2f, nd.Height + 1.5f, new Color("b5352c"), new Color("d9d2c4"));
            }
            // signals at the start of every block, on the left of the line they protect
            foreach (int dir in new[] { 1, -1 })
            {
                int dt = RailNetwork.Dt(t.Id, dir);
                int blocks = net.BlocksOn(dt);
                float span = net.BlockSpan(dt);
                for (int k = 0; k < blocks; k++)
                {
                    float u = k * span + 2;
                    float s = net.SOf(dt, u);
                    if (net.Stations.Any(st => st.Alive && st.Track == t.Id && MathF.Abs(st.S - s) < RailNetwork.PlatformLength / 2 + 3)) continue;
                    var p = net.PointOn(dt, u, out var d, out float h) + Geo.Left(d) * 2.3f;
                    mb.Box(p, d, 0.09f, 0.09f, h, h + 4.4f, Steel, Steel);
                    mb.Box(p, d, 0.16f, 0.3f, h + 3.5f, h + 4.7f, new Color("22252a"), new Color("22252a"));
                    _signals.Add((P(p - d * 0.2f, h + 4.1f), net.BlockAt(dt, u, out _)));
                }
            }
            // level crossings: the road carried across the rails, with half-barriers on each approach
            foreach (var (s, roadNode) in t.Crossings)
            {
                var rn = _city.Roads.Nodes[roadNode];
                if (!rn.Alive || rn.Segs.Count == 0) continue;
                var rs = _city.Roads.Segments[rn.Segs[0]];
                var along = Geo.Norm(_city.Roads.EndDir(rs, roadNode, true));
                var c = t.Center.PointAt(s); float h = t.HeightAtS(s);
                var tn = Geo.Left(t.Center.DirAt(s));
                float hw = rs.HalfWidth;
                var side = Geo.Left(along);
                float reach = RailNetwork.HalfWidth + 0.8f;
                mb.GroundQuad(c - along * reach - side * hw, c + along * reach - side * hw, c + along * reach + side * hw, c - along * reach + side * hw, h + RailTop - 0.015f, Pal.Asphalt);
                foreach (int from in new[] { 1, -1 })
                {
                    var r = along * -from;                 // the way traffic on this side drives towards the track
                    var left = Geo.Left(r);
                    var pivot = c - r * (RailNetwork.HalfWidth + 2.4f) + left * (hw + 0.7f);
                    mb.Box(pivot, r, 0.22f, 0.22f, h + 0.1f, h + 1.15f, Pal.White, Pal.White);
                    mb.Box(pivot + left * 0.6f, r, 0.07f, 0.07f, h + 0.1f, h + 3.0f, Pal.White, Pal.White);
                    mb.Box(pivot + left * 0.6f, r, 0.1f, 0.42f, h + 2.3f, h + 2.8f, new Color("22252a"), new Color("22252a"));
                    _barriers.Add(new Barrier { Pivot = P(pivot, h + 1.05f), Down = -left, Len = hw + 0.5f, Node = roadNode, Lamp = P(pivot + left * 0.6f - r * 0.12f, h + 2.55f) });
                }
            }
        }

        foreach (var st in net.Stations) if (st.Alive) Station(mb, st);
        foreach (var d in net.Depots) if (d.Alive) Depot(mb, d);
        mb.Commit((ArrayMesh)(_static.Mesh ??= new ArrayMesh()));
    }

    void Station(MeshBuilder mb, Station st)
    {
        var net = _city.Rail.Net;
        var t = net.Tracks[st.Track];
        float half = RailNetwork.PlatformLength / 2, s0 = st.S - half, s1 = st.S + half;
        const float inner = 3.3f, outer = 7.3f, top = 1.15f;
        foreach (int side in new[] { 1, -1 })
        {
            Ribbon(mb, t, s0, s1, inner * side, outer * side, top, Platform, 5f);
            Ribbon(mb, t, s0, s1, inner * side, (inner + 0.18f) * side, top + 0.01f, PlatformEdge, 5f);
            Ribbon(mb, t, s0, s1, (inner + 0.55f) * side, (inner + 0.72f) * side, top + 0.01f, Pal.Yellow, 5f);
            for (float s = s0; s < s1 - 0.05f; s += 5f)
            {
                float e = MathF.Min(s1, s + 5f);
                Strip(mb, t, s, e, inner * side, inner * side + 0.001f * side, top, 0.1f, Pal.StoneD);
                Strip(mb, t, s, e, outer * side, outer * side + 0.001f * side, top, -0.2f, Pal.StoneD);
            }
            // a canopy over the middle of each platform
            for (float s = st.S - 24; s <= st.S + 24.1f; s += 8f)
            {
                var p = t.Center.PointAt(s) + Geo.Left(t.Center.DirAt(s)) * 5.6f * side;
                mb.Box(p, t.Center.DirAt(s), 0.12f, 0.12f, t.HeightAtS(s) + top, t.HeightAtS(s) + top + 3.3f, Post, Post);
            }
            Ribbon(mb, t, st.S - 26, st.S + 26, (inner + 1.7f) * side, (outer + 0.5f) * side, top + 3.3f, Canopy, 6f);
            Ribbon(mb, t, st.S - 26, st.S + 26, (inner + 1.7f) * side, (outer + 0.5f) * side, top + 3.5f, Pal.Slate, 6f);
            // a running-in board at each end
            foreach (float s in new[] { s0 + 8, s1 - 8 })
            {
                var d = t.Center.DirAt(s);
                var p = t.Center.PointAt(s) + Geo.Left(d) * (outer - 0.5f) * side;
                float h = t.HeightAtS(s) + top;
                mb.Box(p - d * 1.3f, d, 0.06f, 0.06f, h, h + 2.3f, Post, Post); mb.Box(p + d * 1.3f, d, 0.06f, 0.06f, h, h + 2.3f, Post, Post);
                mb.Box(p, d, 1.5f, 0.05f, h + 1.5f, h + 2.2f, Pal.Navy, Pal.Navy);
            }
        }
        // the station building, on its side of the line, with a forecourt
        var dir = t.Center.DirAt(st.S);
        var n = Geo.Left(dir) * st.Side;
        float g = t.HeightAtS(st.S);
        var bc = st.Pos + n * (outer + 5.2f);
        var fp = new[] { bc - dir * 15 - n * 4.4f, bc + dir * 15 - n * 4.4f, bc + dir * 15 + n * 4.4f, bc - dir * 15 + n * 4.4f };
        mb.GroundQuad(st.Pos + n * outer - dir * 22, st.Pos + n * outer + dir * 22, st.Pos + n * (outer + 16) + dir * 22, st.Pos + n * (outer + 16) - dir * 22, g + 0.12f, Pal.Pave);
        mb.GableHouse(fp, g + 0.1f, 4.6f, 2.6f, Pal.Brick, Pal.BrickD, Pal.Slate, Pal.SlateD);
        // windows and doors on the forecourt side, and a clock gable in the middle
        for (int k = -4; k <= 4; k++)
        {
            var w = bc + n * 4.42f + dir * (k * 3.2f);
            bool door = k == 0;
            mb.Wall(w - dir * (door ? 1.0f : 0.7f), w + dir * (door ? 1.0f : 0.7f), g + (door ? 0.15f : 1.3f), g + (door ? 2.9f : 3.3f), bc, door ? Pal.Door : Pal.Glass);
        }
        mb.Box(bc + n * 4.6f, dir, 2.2f, 0.5f, g + 3.1f, g + 3.3f, Canopy, Pal.Slate);
        mb.Cylinder(bc, 0.9f, g + 7.3f, g + 8.6f, Pal.Stone, Pal.Slate, 8);
        // footbridge between the platforms
        float fs = st.S + 46;
        var fd = t.Center.DirAt(fs); var fn = Geo.Left(fd); var fc = t.Center.PointAt(fs); float fh = t.HeightAtS(fs);
        foreach (int side in new[] { 1, -1 })
        {
            mb.Box(fc + fn * (outer - 1.1f) * side, fd, 1.2f, 1.0f, fh + top, fh + 6.0f, Girder, Girder);
            mb.Box(fc + fn * (outer - 1.1f) * side - fd * 4.2f, fd, 3.0f, 0.9f, fh + top, fh + 3.4f, Girder, Platform);
        }
        mb.Box(fc, fn, outer - 0.2f, 1.1f, fh + 5.3f, fh + 6.0f, Girder, Girder.Lightened(0.2f));
        mb.Box(fc, fn, outer - 0.2f, 1.25f, fh + 7.6f, fh + 7.8f, Pal.Slate, Pal.Slate);
        // the path out to the road
        var stop = st.Stop >= 0 && st.Stop < _city.Transit.Stops.Count ? _city.Transit.Stops[st.Stop] : null;
        if (stop != null && stop.Seg >= 0 && _city.Roads.Segments[stop.Seg].Alive)
        {
            var rs = _city.Roads.Segments[stop.Seg];
            var road = rs.Center.PointAt(stop.S);
            var from = st.Pos + n * (outer + 15.5f);
            var kerb = road + Geo.Norm(from - road) * (rs.HalfWidthWithPavement - 0.5f);
            float len = SV2.Distance(from, kerb);
            if (len > 2 && SV2.Dot(kerb - from, n) > -4)
            {
                var pd = Geo.Norm(kerb - from); var pn = Geo.Left(pd) * 1.6f;
                for (float a = 0; a < len; a += 4)
                {
                    var p0 = from + pd * a; var p1 = from + pd * MathF.Min(len, a + 4);
                    float h0 = _city.Terrain.HeightAt(p0) + 0.14f, h1 = _city.Terrain.HeightAt(p1) + 0.14f;
                    mb.Quad(P(p0 - pn, h0), P(p1 - pn, h1), P(p1 + pn, h1), P(p0 + pn, h0), Pal.Path);
                    mb.Quad(P(p0 - pn, h0), P(p0 + pn, h0), P(p1 + pn, h1), P(p1 - pn, h1), Pal.Path);
                }
            }
        }
        _labels.AddChild(new Label3D
        {
            Text = st.Name, Position = P(bc, g + 13), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0011f,
            FontSize = 30, OutlineSize = 10, Modulate = new Color("f4f4f0"), OutlineModulate = new Color("1d2a44"), NoDepthTest = true,
        });
    }

    void Depot(MeshBuilder mb, RailDepot d)
    {
        var net = _city.Rail.Net;
        var t = net.Tracks[d.Track];
        float half = RailNetwork.PlatformLength / 2, s0 = d.S - half, s1 = d.S + half;
        int side = d.Side;
        Ribbon(mb, t, s0, s1, 4.3f * side, 27f * side, 0.14f, BallastD, 6f);
        foreach (float line in new[] { 8.5f, 13.5f, 18.5f })
        {
            for (float s = s0 + 6; s < s1 - 6; s += 1.5f) Strip(mb, t, s - 0.14f, s + 0.14f, (line - 1.25f) * side, (line + 1.25f) * side, 0.17f, 0.17f, Sleeper);
            foreach (float g in new[] { -0.72f, 0.72f }) Ribbon(mb, t, s0 + 4, s1 - 4, (line + g - 0.075f) * side, (line + g + 0.075f) * side, 0.28f, Steel, 6f);
            // the points off the main line, drawn as a short diagonal of rail at each end
            foreach (float end in new[] { s0 - 14, s1 - 4 })
            {
                bool first = end < d.S;
                float a = first ? end : end, b = a + 18;
                for (float s = a; s < b; s += 3)
                {
                    float f0 = (s - a) / 18, f1 = (MathF.Min(b, s + 3) - a) / 18;
                    if (!first) { f0 = 1 - f0; f1 = 1 - f1; }
                    float o0 = RailNetwork.LineOffset + (line - RailNetwork.LineOffset) * f0, o1 = RailNetwork.LineOffset + (line - RailNetwork.LineOffset) * f1;
                    foreach (float g in new[] { -0.72f, 0.72f })
                    {
                        var p0 = t.Center.PointAt(s) + Geo.Left(t.Center.DirAt(s)) * (o0 + g) * side;
                        var p1 = t.Center.PointAt(MathF.Min(b, s + 3)) + Geo.Left(t.Center.DirAt(MathF.Min(b, s + 3))) * (o1 + g) * side;
                        var w = Geo.Left(Geo.Norm(p1 - p0)) * 0.075f;
                        float h0 = t.HeightAtS(s) + 0.3f, h1 = t.HeightAtS(MathF.Min(b, s + 3)) + 0.3f;
                        mb.Quad(P(p0 - w, h0), P(p1 - w, h1), P(p1 + w, h1), P(p0 + w, h0), Steel);
                        mb.Quad(P(p0 - w, h0), P(p0 + w, h0), P(p1 + w, h1), P(p1 - w, h1), Steel);
                    }
                }
            }
        }
        // the shed over the sidings at one end, and a row of carriages waiting outside it
        float ss = d.S + 28;
        var dir = t.Center.DirAt(ss); var n = Geo.Left(dir) * side;
        var c = t.Center.PointAt(ss) + n * 13.5f;
        float gh = t.HeightAtS(ss);
        var fp = new[] { c - dir * 30 - n * 9f, c + dir * 30 - n * 9f, c + dir * 30 + n * 9f, c - dir * 30 + n * 9f };
        mb.GableHouse(fp, gh + 0.1f, 6.2f, 2.4f, Shed, Shed.Darkened(0.15f), ShedRoof, ShedRoof.Darkened(0.15f));
        foreach (float line in new[] { 8.5f, 13.5f, 18.5f })
        {
            var door = t.Center.PointAt(ss) + n * line - dir * 30.05f;
            mb.Wall(door - n * 1.9f, door + n * 1.9f, gh + 0.2f, gh + 5.2f, c, new Color("2b3036"));
        }
        // a staff building and a lamp
        var office = t.Center.PointAt(d.S - 50) + Geo.Left(t.Center.DirAt(d.S - 50)) * side * 24f;
        mb.Box(office, t.Center.DirAt(d.S - 50), 7, 2.6f, gh + 0.1f, gh + 3.4f, Pal.Brick, Pal.RoofFlat);
        _labels.AddChild(new Label3D
        {
            Text = "Train depot", Position = P(c, gh + 13), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0009f,
            FontSize = 30, OutlineSize = 10, Modulate = new Color("f4f4f0"), OutlineModulate = new Color("1d2a44"), NoDepthTest = true,
        });
    }

    // ---------------------------------------------------------------- trains

    static void SideBox(MeshBuilder mb, float x0, float x1, float h0, float h1, float halfW, Color col)
    {
        // thin panels just proud of both sides of the body
        foreach (int s in new[] { 1, -1 })
        {
            float z = (halfW + 0.02f) * s;
            var a = new Vector3(x0, h0, z); var b = new Vector3(x1, h0, z); var c = new Vector3(x1, h1, z); var d = new Vector3(x0, h1, z);
            if (s > 0) mb.Quad(a, b, c, d, col); else mb.Quad(b, a, d, c, col);
        }
    }

    static void Solid(MeshBuilder mb, float x0, float x1, float h0, float h1, float halfW, Color col)
    {
        var fp = new[] { new SV2(x0, -halfW), new SV2(x1, -halfW), new SV2(x1, halfW), new SV2(x0, halfW) };
        mb.Prism(fp, h0, h1, col, col, col);
        mb.GroundPoly(new[] { fp[3], fp[2], fp[1], fp[0] }, h0, col);
    }

    /// <summary>One carriage, 19.3 m long, centred on the origin and facing +X. Cab cars have a yellow end at the front.</summary>
    static Mesh CarMesh(bool cab)
    {
        var mb = new MeshBuilder();
        var tint = new Color(1, 1, 1, 1);
        Color Fixed(Color c) => new(c.R, c.G, c.B, 0.9f);
        Color Glow(Color c) => new(c.R, c.G, c.B, 0.3f);
        float hl = CarLength / 2;
        Solid(mb, -hl + 0.6f, hl - 0.6f, 0.05f, 0.75f, 1.15f, Fixed(new Color("2b2e33")));      // underframe and bogies
        Solid(mb, -hl, hl, 0.75f, 3.45f, 1.38f, tint);                                            // body in the line's colour
        Solid(mb, -hl + 0.15f, hl - 0.15f, 3.45f, 3.72f, 1.15f, Fixed(new Color("9ea4aa")));       // roof
        SideBox(mb, -hl, hl, 0.75f, 1.25f, 1.38f, Fixed(new Color("e9e9e4")));                     // pale skirt
        var glass = Glow(new Color(0.36f, 0.44f, 0.52f));
        float[] doors = { -5.6f, 5.6f };
        // windows between the doors
        foreach (var (a, b) in new[] { (-hl + 1.2f, -6.6f), (-4.6f, 4.6f), (6.6f, hl - (cab ? 2.6f : 1.2f)) })
            SideBox(mb, a, b, 1.95f, 2.9f, 1.385f, glass);
        foreach (float dx in doors)
        {
            SideBox(mb, dx - 0.85f, dx + 0.85f, 0.85f, 3.2f, 1.385f, Fixed(new Color("f1f1ec")));
            SideBox(mb, dx - 0.6f, dx + 0.6f, 1.9f, 2.9f, 1.39f, glass);
        }
        if (cab)
        {
            // the driver's end: yellow warning panel, windscreen and lights
            mb.Quad(new Vector3(hl + 0.02f, 0.8f, -1.38f), new Vector3(hl + 0.02f, 0.8f, 1.38f), new Vector3(hl + 0.02f, 3.4f, 1.38f), new Vector3(hl + 0.02f, 3.4f, -1.38f), Fixed(CabYellow));
            mb.Quad(new Vector3(hl + 0.04f, 2.1f, -1.1f), new Vector3(hl + 0.04f, 2.1f, 1.1f), new Vector3(hl + 0.04f, 3.1f, 1.1f), new Vector3(hl + 0.04f, 3.1f, -1.1f), Fixed(new Color("1e2329")));
            foreach (float z in new[] { -0.95f, 0.95f })
                mb.Quad(new Vector3(hl + 0.05f, 1.1f, z - 0.2f), new Vector3(hl + 0.05f, 1.1f, z + 0.2f), new Vector3(hl + 0.05f, 1.45f, z + 0.2f), new Vector3(hl + 0.05f, 1.45f, z - 0.2f), Glow(new Color(1f, 0.95f, 0.8f)));
            SideBox(mb, hl - 2.3f, hl - 0.2f, 2.0f, 2.9f, 1.385f, Fixed(new Color("1e2329")));
        }
        return mb.Commit();
    }

    static Mesh LampMesh()
    {
        var mb = new MeshBuilder();
        var tint = new Color(1, 1, 1, 1);
        mb.Box(SV2.Zero, new SV2(1, 0), 0.07f, 0.17f, -0.17f, 0.17f, tint, tint);
        return mb.Commit();
    }

    /// <summary>A barrier arm one metre long from the origin along +X (scaled to the road's width), red and white.</summary>
    static Mesh ArmMesh()
    {
        var mb = new MeshBuilder();
        for (int k = 0; k < 5; k++)
        {
            var col = k % 2 == 0 ? new Color(0.82f, 0.16f, 0.14f, 0.9f) : new Color(0.95f, 0.95f, 0.93f, 0.9f);
            var fp = new[] { new SV2(k * 0.2f, -0.07f), new SV2(k * 0.2f + 0.2f, -0.07f), new SV2(k * 0.2f + 0.2f, 0.07f), new SV2(k * 0.2f, 0.07f) };
            mb.Prism(fp, -0.07f, 0.07f, col, col, col);
            mb.GroundPoly(new[] { fp[3], fp[2], fp[1], fp[0] }, -0.07f, col);
        }
        return mb.Commit();
    }

    static Transform3D Xf(SV2 p, float h, SV2 d)
    {
        float yaw = Mathf.Atan2(-d.Y, d.X);
        return new Transform3D(Basis.FromEuler(new Vector3(0, yaw, 0)), new Vector3(p.X, h, p.Y));
    }

    void UpdateTrains()
    {
        var sim = _city.Rail.Sim;
        var terrain = _city.Terrain;
        int cabs = 0, mids = 0;
        var cm = _cabs.Multimesh; var mm = _mids.Multimesh;
        foreach (var t in sim.Trains)
        {
            if (!t.Alive || t.Outside || t.Trail.Count == 0) continue;
            var col = Pal.Lines[Math.Abs(t.Color) % Pal.Lines.Length];
            for (int i = 0; i < t.Cars; i++)
            {
                float d = t.Head - (i + 0.5f) * Train.CarLength;
                var p = sim.PointAt(t, d, out var dir, out float h);
                if (!terrain.InBounds(p, -6)) continue;
                bool first = i == 0, last = i == t.Cars - 1;
                if (first || last)
                {
                    if (cm.InstanceCount <= cabs) cm.InstanceCount = cabs + 16;
                    cm.SetInstanceTransform(cabs, Xf(p, h + RailTop, last && !first ? -dir : dir));
                    cm.SetInstanceColor(cabs, Colors.White); cm.SetInstanceCustomData(cabs, col);
                    cabs++;
                }
                else
                {
                    if (mm.InstanceCount <= mids) mm.InstanceCount = mids + 32;
                    mm.SetInstanceTransform(mids, Xf(p, h + RailTop, dir));
                    mm.SetInstanceColor(mids, Colors.White); mm.SetInstanceCustomData(mids, col);
                    mids++;
                }
            }
        }
        cm.VisibleInstanceCount = cabs; mm.VisibleInstanceCount = mids;
    }

    void UpdateLamps(float delta)
    {
        var sim = _city.Rail.Sim;
        var lm = _lamps.Multimesh;
        int need = _signals.Count + _barriers.Count * 2;
        if (lm.InstanceCount < need) lm.InstanceCount = need + 16;
        int k = 0;
        var red = new Color(1f, 0.18f, 0.12f, 2f); var green = new Color(0.2f, 0.95f, 0.4f, 2f);
        foreach (var (pos, block) in _signals)
        {
            lm.SetInstanceTransform(k, new Transform3D(Basis.Identity, pos));
            lm.SetInstanceColor(k, Colors.White);
            lm.SetInstanceCustomData(k, sim.OwnerOf(block) >= 0 ? red : green);
            k++;
        }
        var am = _arms.Multimesh;
        if (am.InstanceCount < _barriers.Count) am.InstanceCount = _barriers.Count + 8;
        int a = 0;
        bool flash = (int)(_t * 2.5) % 2 == 0;
        foreach (var b in _barriers)
        {
            bool closed = sim.CrossingClosed(b.Node);
            // arms take a couple of seconds to move (in real time, so they are visible at any game speed)
            b.Up = Math.Clamp(b.Up + (closed ? -1 : 1) * delta / 1.2f, 0, 1);
            float ang = b.Up * Mathf.Pi * 0.47f;
            var down = new Vector3(b.Down.X, 0, b.Down.Y);
            var x = (down * Mathf.Cos(ang) + Vector3.Up * Mathf.Sin(ang)) * b.Len;
            var y = (Vector3.Up * Mathf.Cos(ang) - down * Mathf.Sin(ang));
            var z = x.Normalized().Cross(y);
            am.SetInstanceTransform(a, new Transform3D(new Basis(x, y, z), b.Pivot));
            am.SetInstanceColor(a, Colors.White); am.SetInstanceCustomData(a, Colors.White);
            a++;
            for (int i = 0; i < 2; i++)
            {
                var off = new Vector3(b.Down.X, 0, b.Down.Y) * (i == 0 ? 0.22f : -0.22f);
                lm.SetInstanceTransform(k, new Transform3D(Basis.Identity, b.Lamp + off));
                lm.SetInstanceColor(k, Colors.White);
                bool on = closed && (flash == (i == 0));
                lm.SetInstanceCustomData(k, on ? red : new Color(0.25f, 0.06f, 0.05f, 1f));
                k++;
            }
        }
        lm.VisibleInstanceCount = k; am.VisibleInstanceCount = a;
    }
}
