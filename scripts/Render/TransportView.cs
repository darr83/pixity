using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Transport;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>
/// Things built for getting around: tram rails and overhead wires, footpaths, bus and tram stops,
/// taxi ranks, and (while the transport tool or panel is open) each line's route in its colour.
/// Also the people: everyone walking or cycling, and riders waiting at stops.
/// </summary>
public partial class TransportView : Node3D
{
    City _city;
    MeshInstance3D _static, _routes;
    MultiMeshInstance3D _people, _bikes;
    long _sig = long.MinValue;
    int _routesFor = -1;
    public bool ShowRoutes;
    public int HighlightLine = -1;
    double _timer;

    public void Setup(City city, Material toon, Material vehicleMat)
    {
        _city = city;
        if (_static == null)
        {
            _static = new MeshInstance3D { MaterialOverride = toon, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
            AddChild(_static);
            _routes = new MeshInstance3D
            {
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, NoDepthTest = false },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            AddChild(_routes);
            _people = MakeMulti(PersonMesh(), vehicleMat);
            _bikes = MakeMulti(BikeMesh(), vehicleMat);
        }
        _sig = long.MinValue; _routesFor = -1;
    }

    MultiMeshInstance3D MakeMulti(Mesh mesh, Material mat)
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
        _timer -= delta;
        if (_timer <= 0)
        {
            _timer = 0.5;
            long sig = _city.Roads.Version * 7919L + _city.Transit.Version * 31L + _city.Walk.Version;
            if (sig != _sig) { _sig = sig; BuildStatic(); }
            int rs = ShowRoutes ? _city.Transit.Version * 17 + HighlightLine + 1 : -1;
            if (rs != _routesFor) { _routesFor = rs; BuildRoutes(); }
        }
        UpdatePeople();
    }

    // ---------------------------------------------------------------- rails, paths, stops

    void BuildStatic()
    {
        var mb = new MeshBuilder();
        var net = _city.Roads;
        foreach (var s in net.Segments)
        {
            if (!s.Alive || !s.Tram) continue;
            Rails(mb, s);
        }
        foreach (var f in _city.Walk.Paths)
        {
            if (!f.Alive) continue;
            var pts = f.Line.P;
            for (int i = 0; i < pts.Length - 1; i++)
            {
                var a = pts[i]; var b = pts[i + 1];
                var n = Geo.Left(Geo.Norm(b - a)) * 1.1f;
                float ha = _city.Terrain.HeightAt(a) + 0.12f, hb = _city.Terrain.HeightAt(b) + 0.12f;
                mb.Quad(MeshBuilder.P(a - n, ha), MeshBuilder.P(b - n, hb), MeshBuilder.P(b + n, hb), MeshBuilder.P(a + n, ha), Pal.Path);
            }
        }
        foreach (var st in _city.Transit.Stops)
        {
            if (!st.Alive) continue;
            var s = net.Segments[st.Seg];
            var c = s.Center.PointAt(st.S);
            var dir = s.Center.DirAt(st.S);
            float h = s.HeightAtS(st.S);
            float off = s.RT.HalfWidth + s.RT.Pavement * 0.6f;
            switch (st.Kind)
            {
                case StopKind.Bus:
                    // a shelter and a flag on each side of the road
                    foreach (int side in new[] { 1, -1 })
                    {
                        var p = c + Geo.Left(dir) * off * side;
                        Shelter(mb, p, dir, h, Pal.Lines[0]);
                        Flag(mb, p + dir * 3.2f * side, h, Pal.Bus);
                    }
                    // yellow "BUS STOP" box marked on the road
                    foreach (int side in new[] { 1, -1 })
                    {
                        var p = c + Geo.Left(dir) * (s.RT.HalfWidth - 1.6f) * side;
                        BoxOutline(mb, p, dir, 7f, 1.4f, h + 0.06f, Pal.Yellow);
                    }
                    break;
                case StopKind.Tram:
                    foreach (int side in new[] { 1, -1 })
                    {
                        var p = c + Geo.Left(dir) * (off + 0.4f) * side;
                        mb.Box(p, dir, 9f, 1.1f, h, h + 0.35f, Pal.Stone, Pal.Pave);           // raised platform
                        mb.Box(p - Geo.Left(dir) * 0.95f * side, dir, 9f, 0.12f, h + 0.35f, h + 0.37f, Pal.Yellow, Pal.Yellow);
                        Shelter(mb, p + Geo.Left(dir) * 0.3f * side, dir, h + 0.35f, Pal.Teal);
                        mb.Box(p + dir * 6f, dir, 0.3f, 0.3f, h + 0.35f, h + 1.9f, Pal.Teal, Pal.Mustard); // ticket machine
                    }
                    break;
                default:
                {
                    var p = c + Geo.Left(dir) * (s.RT.HalfWidth - 1.3f);
                    BoxOutline(mb, p, dir, 12f, 1.2f, h + 0.06f, Pal.Yellow);
                    Flag(mb, c + Geo.Left(dir) * off + dir * 6f, h, Pal.Ink);
                    break;
                }
            }
        }
        _static.Mesh = mb.Commit(_static.Mesh as ArrayMesh);
    }

    void Rails(MeshBuilder mb, RoadSegment s)
    {
        var rt = s.RT;
        int lanesPerDir = Math.Max(1, rt.LanesFwd);
        float trimA = s.TrimA * 0.6f, trimB = s.TrimB * 0.6f;   // rails run on into the junction
        var line = s.Center;
        float L = line.Length;
        foreach (int dir in new[] { 1, -1 })
        {
            if (rt.OneWay && dir < 0) continue;
            // the tram runs in the kerbside lane
            float lane = rt.OneWay ? 0 : (lanesPerDir - 0.5f) * rt.LaneWidth;
            foreach (float g in new[] { -0.72f, 0.72f })
            {
                float o = (lane + g) * -dir; // left of travel is the left of A→B for dir +1 (UK)
                o = -o;
                for (float a = 0; a < L - 0.1f; a += 3f)
                {
                    float b = Math.Min(L, a + 3f);
                    var p0 = line.PointAt(a); var p1 = line.PointAt(b);
                    var n0 = Geo.Left(line.DirAt(a)); var n1 = Geo.Left(line.DirAt(b));
                    float h0 = s.HeightAtS(a) + 0.065f, h1 = s.HeightAtS(b) + 0.065f;
                    var w0 = n0 * 0.09f; var w1 = n1 * 0.09f;
                    var c0 = p0 + n0 * o; var c1 = p1 + n1 * o;
                    mb.Quad(MeshBuilder.P(c0 - w0, h0), MeshBuilder.P(c1 - w1, h1), MeshBuilder.P(c1 + w1, h1), MeshBuilder.P(c0 + w0, h0), Pal.Rock);
                }
            }
        }
        // overhead line poles every 30 m on the pavement edge
        for (float a = 8; a < L - 4; a += 30)
        {
            var p = line.PointAt(a); var n = Geo.Left(line.DirAt(a));
            float h = s.HeightAtS(a);
            foreach (int side in rt.OneWay ? new[] { 1 } : new[] { 1, -1 })
            {
                var q = p + n * (rt.HalfWidth + 0.4f) * side;
                mb.Box(q, line.DirAt(a), 0.12f, 0.12f, h, h + 6.2f, Pal.Ink, Pal.Ink);
                mb.Box((q + p) * 0.5f, n, Math.Max(0.1f, rt.HalfWidth * 0.5f), 0.06f, h + 6.0f, h + 6.12f, Pal.Ink, Pal.Ink);
            }
        }
    }

    static void Shelter(MeshBuilder mb, SV2 p, SV2 dir, float h, Color frame)
    {
        mb.Box(p, dir, 1.6f, 0.6f, h + 2.2f, h + 2.35f, frame, frame);        // roof
        mb.Box(p - Geo.Left(dir) * 0.55f, dir, 1.6f, 0.05f, h, h + 2.2f, Pal.Glass, Pal.Glass);
        mb.Box(p + dir * 1.55f, dir, 0.05f, 0.6f, h, h + 2.2f, Pal.Glass, Pal.Glass);
        mb.Box(p - dir * 1.55f, dir, 0.05f, 0.6f, h, h + 2.2f, Pal.Glass, Pal.Glass);
        mb.Box(p, dir, 1.0f, 0.2f, h + 0.45f, h + 0.55f, Pal.Ink, Pal.Ink);    // bench
    }

    static void Flag(MeshBuilder mb, SV2 p, float h, Color c)
    {
        mb.Box(p, new SV2(1, 0), 0.07f, 0.07f, h, h + 2.8f, Pal.Ink, Pal.Ink);
        mb.Box(p, new SV2(1, 0), 0.35f, 0.05f, h + 2.3f, h + 2.9f, c, Pal.White);
    }

    static void BoxOutline(MeshBuilder mb, SV2 c, SV2 dir, float len, float wid, float h, Color col)
    {
        var l = Geo.Left(dir);
        var a = c - dir * len * 0.5f - l * wid * 0.5f; var b = c + dir * len * 0.5f - l * wid * 0.5f;
        var d = c + dir * len * 0.5f + l * wid * 0.5f; var e = c - dir * len * 0.5f + l * wid * 0.5f;
        foreach (var (p, q) in new[] { (a, b), (b, d), (d, e), (e, a) })
        {
            var n = Geo.Left(Geo.Norm(q - p)) * 0.08f;
            mb.Quad(MeshBuilder.P(p - n, h), MeshBuilder.P(q - n, h), MeshBuilder.P(q + n, h), MeshBuilder.P(p + n, h), col);
        }
    }

    // ---------------------------------------------------------------- line routes (tool overlay)

    void BuildRoutes()
    {
        var mb = new MeshBuilder();
        if (ShowRoutes)
        {
            var tr = _city.Transit;
            int k = 0;
            foreach (var l in tr.Lines)
            {
                if (!l.Alive || l.Pattern.Length == 0) continue;
                var col = Pal.Lines[l.Color % Pal.Lines.Length];
                if (HighlightLine >= 0 && HighlightLine != l.Id) col = col.Darkened(0.55f);
                float lift = 0.5f + (k++ % 6) * 0.08f;
                float width = HighlightLine == l.Id ? 7f : 4.5f;
                var pts = tr.RoutePoints(l, 0);
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    var a = pts[i]; var b = pts[i + 1];
                    if (SV2.Distance(a, b) < 0.05f) continue;
                    var n = Geo.Left(Geo.Norm(b - a)) * width * 0.5f;
                    float ha = _city.Terrain.HeightAt(a) + lift + 0.5f, hb = _city.Terrain.HeightAt(b) + lift + 0.5f;
                    mb.Quad(MeshBuilder.P(a - n, ha), MeshBuilder.P(b - n, hb), MeshBuilder.P(b + n, hb), MeshBuilder.P(a + n, ha), col);
                }
                foreach (var sid in l.Stops)
                {
                    var st = tr.Stops[sid];
                    if (!st.Alive) continue;
                    float h = _city.Terrain.HeightAt(st.Pos) + 1.2f;
                    mb.Box(st.Pos, new SV2(1, 0), 5f, 5f, h, h + 0.6f, Pal.White, Pal.White);
                    mb.Box(st.Pos, new SV2(1, 0), 3.2f, 3.2f, h + 0.6f, h + 0.7f, col, col);
                }
            }
        }
        _routes.Mesh = mb.Commit(_routes.Mesh as ArrayMesh);
    }

    // ---------------------------------------------------------------- people

    static readonly Color[] Clothes = { new("d65a50"), new("3c64b4"), new("f0c040"), new("50a050"), new("2c2c38"), new("e6e6ec"), new("a050a0"), new("40a8a0"), new("f08c3c"), new("6c7884"), new("b43c64"), new("8cb4dc") };

    void UpdatePeople()
    {
        var peds = _city.Travel.Peds;
        double now = _city.Clock.Seconds;
        var pm = _people.Multimesh; var bm = _bikes.Multimesh;
        int np = 0, nb = 0;
        int want = peds.Active + 400;
        if (pm.InstanceCount < want || pm.InstanceCount > want * 3) pm.InstanceCount = want + 200;
        if (bm.InstanceCount < 64) bm.InstanceCount = 256;
        foreach (var w in peds.All)
        {
            if (!w.Alive) continue;
            var p = peds.Where(w, now, out var d);
            float h = _city.Terrain.HeightAt(p) + 0.1f;
            float yaw = Mathf.Atan2(-d.Y, d.X);
            var xf = new Transform3D(Basis.FromEuler(new Vector3(0, yaw, 0)), new Vector3(p.X, h, p.Y));
            if (w.Look == 255)
            {
                if (nb >= bm.InstanceCount) bm.InstanceCount = nb + 256;
                bm.SetInstanceTransform(nb, xf); bm.SetInstanceColor(nb, Colors.White); bm.SetInstanceCustomData(nb, Clothes[w.Person % Clothes.Length]); nb++;
            }
            else
            {
                if (np >= pm.InstanceCount) break;
                pm.SetInstanceTransform(np, xf); pm.SetInstanceColor(np, Colors.White); pm.SetInstanceCustomData(np, Clothes[w.Look % Clothes.Length]); np++;
            }
        }
        // riders waiting at stops stand around the shelter
        foreach (var st in _city.Transit.Stops)
        {
            if (!st.Alive || st.Waiting.Count == 0) continue;
            float h = _city.Terrain.HeightAt(st.Pos) + 0.1f;
            int n = Math.Min(st.Waiting.Count, 14);
            for (int i = 0; i < n && np < pm.InstanceCount; i++)
            {
                uint hsh = (uint)(st.Id * 131 + i * 977);
                var off = new SV2((hsh % 100) / 100f * 5f - 2.5f, ((hsh >> 8) % 100) / 100f * 2.4f - 1.2f);
                var p = st.Pos + off;
                var xf = new Transform3D(Basis.FromEuler(new Vector3(0, (hsh % 628) / 100f, 0)), new Vector3(p.X, h, p.Y));
                pm.SetInstanceTransform(np, xf); pm.SetInstanceColor(np, Colors.White); pm.SetInstanceCustomData(np, Clothes[(st.Waiting[i] + i) % Clothes.Length]); np++;
            }
        }
        pm.VisibleInstanceCount = np;
        bm.VisibleInstanceCount = nb;
    }

    static Mesh PersonMesh()
    {
        var mb = new MeshBuilder();
        var tint = new Color(1, 1, 1, 1);
        var skin = new Color(0.86f, 0.7f, 0.58f, 0.9f);
        var legs = new Color(0.2f, 0.22f, 0.3f, 0.9f);
        mb.Box(SV2.Zero, new SV2(1, 0), 0.16f, 0.22f, 0, 0.8f, legs, legs);
        mb.Box(SV2.Zero, new SV2(1, 0), 0.2f, 0.28f, 0.8f, 1.45f, tint, tint);
        mb.Box(SV2.Zero, new SV2(1, 0), 0.13f, 0.13f, 1.45f, 1.75f, skin, skin);
        return mb.Commit();
    }

    static Mesh BikeMesh()
    {
        var mb = new MeshBuilder();
        var tint = new Color(1, 1, 1, 1);
        var frame = new Color(0.15f, 0.15f, 0.2f, 0.9f);
        var skin = new Color(0.86f, 0.7f, 0.58f, 0.9f);
        mb.Box(SV2.Zero, new SV2(1, 0), 0.85f, 0.06f, 0.05f, 0.75f, frame, frame);
        mb.Box(new SV2(-0.1f, 0), new SV2(1, 0), 0.22f, 0.22f, 0.75f, 1.45f, tint, tint);
        mb.Box(new SV2(0.05f, 0), new SV2(1, 0), 0.13f, 0.13f, 1.45f, 1.72f, skin, skin);
        return mb.Commit();
    }
}
