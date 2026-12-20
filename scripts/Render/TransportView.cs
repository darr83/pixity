using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Transport;
using Millbrook.People;
using Millbrook.Services;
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
    MultiMeshInstance3D _bikes;
    readonly MultiMeshInstance3D[] _people = new MultiMeshInstance3D[PedModels.Length];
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
            for (int k = 0; k < PedModels.Length; k++) _people[k] = MakeMulti(Models.Mesh("people", PedModels[k]), vehicleMat);
            _bikes = MakeMulti(Models.Mesh("people", "ped_cyclist"), vehicleMat);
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
            if (!st.Alive || st.Kind == StopKind.Station || st.Seg < 0) continue; // stations are drawn with the railway
            var s = net.Segments[st.Seg];
            var c = s.Center.PointAt(st.S);
            var dir = s.Center.DirAt(st.S);
            float h = s.HeightAtS(st.S);
            float off = s.PavementOffset + s.PavementWidth * 0.05f;
            switch (st.Kind)
            {
                case StopKind.Bus:
                    // a shelter and a flag on each side of the road
                    foreach (int side in new[] { 1, -1 })
                    {
                        var p = c + Geo.Left(dir) * off * side;
                        Shelter(mb, p, -dir * side, h, Kit.Anthracite);
                        Flag(mb, p + dir * 3.2f * side, h, Pal.Bus);
                    }
                    // yellow "BUS STOP" box marked on the road
                    foreach (int side in new[] { 1, -1 })
                    {
                        var p = c + Geo.Left(dir) * (s.HalfWidth - 1.6f) * side;
                        BoxOutline(mb, p, dir, 7f, 1.4f, h + 0.06f, Pal.Yellow);
                    }
                    break;
                case StopKind.Tram:
                    foreach (int side in new[] { 1, -1 })
                    {
                        var p = c + Geo.Left(dir) * (off + 0.4f) * side;
                        mb.Box(p, dir, 9f, 1.1f, h, h + 0.35f, Pal.Stone, Pal.Pave);           // raised platform
                        mb.Box(p - Geo.Left(dir) * 0.95f * side, dir, 9f, 0.12f, h + 0.35f, h + 0.37f, Pal.Yellow, Pal.Yellow);
                        Shelter(mb, p + Geo.Left(dir) * 0.3f * side, -dir * side, h + 0.35f, Pal.Teal);
                        mb.Box(p + dir * 6f, dir, 0.3f, 0.3f, h + 0.35f, h + 1.9f, Pal.Teal, Pal.Mustard); // ticket machine
                    }
                    break;
                default:
                {
                    var p = c + Geo.Left(dir) * (s.HalfWidth - 1.3f);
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
            float lane = rt.OneWay ? 0 : rt.Median * 0.5f + (lanesPerDir - 0.5f) * rt.LaneWidth;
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

    /// <summary>A modern glass shelter. <paramref name="along"/> is chosen so the kit's +y points away from the road:
    /// the open side faces the kerb, the back panel and an advert panel (lit at night) face the pavement.</summary>
    static void Shelter(MeshBuilder mb, SV2 p, SV2 along, float h, Color frame)
    {
        var k = new Kit(mb).At(p, along, h);
        var glass = new Color(0.72f, 0.84f, 0.88f, 0.9f);
        const float L = 1.7f, D = 0.75f, Ht = 2.35f;
        foreach (float x in new[] { -L, L })
            foreach (float y in new[] { -D * 0.6f, D })
                k.Box(x - 0.05f, y - 0.05f, 0, x + 0.05f, y + 0.05f, Ht, frame);
        k.Box(-L, D - 0.03f, 0.15f, L, D + 0.03f, Ht - 0.1f, glass);                     // back panel
        k.Box(-L - 0.03f, -D * 0.6f, 0.15f, -L + 0.03f, D, Ht - 0.1f, glass);           // end screen
        k.Box(L - 0.06f, -D * 0.6f, 0.15f, L + 0.06f, D, Ht - 0.1f, frame);            // advert panel
        k.Box(L - 0.08f, -D * 0.5f, 0.35f, L + 0.08f, D - 0.1f, Ht - 0.3f, new Color(0.95f, 0.93f, 0.86f, 0.3f));
        k.Box(-L - 0.25f, -D - 0.3f, Ht, L + 0.25f, D + 0.15f, Ht + 0.12f, frame);       // roof
        k.Box(-L * 0.7f, D - 0.45f, 0.45f, L * 0.5f, D - 0.05f, 0.52f, H("8a6a4e"));    // perch seat
        k.Box(-L * 0.68f, D - 0.2f, 0, -L * 0.68f + 0.06f, D - 0.1f, 0.45f, frame);
        k.Box(L * 0.48f - 0.06f, D - 0.2f, 0, L * 0.48f, D - 0.1f, 0.45f, frame);
    }

    static Color H(string hex) => new(hex);

    static void Flag(MeshBuilder mb, SV2 p, float h, Color c)
    {
        // a pole with the round-topped flag and a timetable case
        mb.Cylinder(p, 0.05f, h, h + 3.0f, Kit.Anthracite, Kit.Anthracite, 8);
        mb.Box(p + new SV2(0.22f, 0), new SV2(1, 0), 0.22f, 0.03f, h + 2.35f, h + 2.95f, Pal.White, Pal.White);
        mb.Box(p + new SV2(0.22f, 0), new SV2(1, 0), 0.16f, 0.04f, h + 2.6f, h + 2.85f, c, c);
        mb.Box(p, new SV2(1, 0), 0.18f, 0.06f, h + 1.2f, h + 1.75f, H("e0b040"), H("e0b040"));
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

    /// <summary>The people made in Blender. Clothes take the instance colour; the instance alpha picks skin and hair.</summary>
    static readonly string[] PedModels = { "ped_adult", "ped_adult_skirt", "ped_teen", "ped_child", "ped_older", "ped_pupil",
        "ped_police", "ped_paramedic", "ped_firefighter", "ped_nurse", "ped_bincrew" };
    const int Adult = 0, Skirt = 1, Teen = 2, Child = 3, Older = 4, Pupil = 5, Police = 6, Paramedic = 7, Firefighter = 8, Nurse = 9, BinCrew = 10;
    /// <summary>School blazer and jumper colours, one per school.</summary>
    static readonly Color[] Blazers = { new("1f3a6b"), new("6b1f2a"), new("1f5a3a"), new("2a2c30"), new("5a2a6b"), new("8a1c1c"), new("1c4f7a") };

    /// <summary>Which model, clothes and looks someone gets. Pupils wear their school's colour on the school run,
    /// and police, fire crews, paramedics, nurses and bin crews wear their uniform.</summary>
    (int model, Color col) Look(int person, int salt)
    {
        var pop = _city.Pop.Persons;
        uint hsh = (uint)(person * 2654435761u + (uint)salt * 40503u);
        float a = ((person < 0 ? hsh : (uint)person * 2246822519u) >> 8) % 30 / 30f + 0.5f / 30f;
        var clothes = Clothes[(hsh >> 4) % (uint)Clothes.Length];
        if (person < 0 || person >= pop.Count) return (Adult, new Color(clothes, a));
        var p = pop[person];
        if (p.School >= 0 && p.Age < 17 && p.Trip >= 0 && _city.Pop.Trips.TryGetValue(p.Trip, out var t) && (t.Purpose == Purpose.School || t.From == p.School))
            return (Pupil, new Color(Blazers[p.School % Blazers.Length], a));
        if (p.Age < 11) return (Child, new Color(clothes, a));
        if (p.Age < 17) return (Teen, new Color(clothes, a));
        if (p.Job >= 0 && p.Job < _city.Zones.Buildings.Count)
        {
            var job = _city.Zones.Buildings[p.Job];
            if (job.IsService)
                switch (job.Service)
                {
                    case ServiceType.PoliceStation: return (Police, new Color(1, 1, 1, a));
                    case ServiceType.FireStation: return (Firefighter, new Color(1, 1, 1, a));
                    case ServiceType.AmbulanceStation: return (Paramedic, new Color(1, 1, 1, a));
                    case ServiceType.Hospital: return (Nurse, new Color(1, 1, 1, a));
                    case ServiceType.WasteDepot: return (BinCrew, new Color(1, 1, 1, a));
                }
        }
        if (p.Age >= 72) return (Older, new Color(clothes.Lerp(new Color("8a8478"), 0.4f), a));
        return (p.Female && (hsh >> 12) % 3 == 0 ? Skirt : Adult, new Color(clothes, a));
    }

    void UpdatePeople()
    {
        var peds = _city.Travel.Peds;
        double now = _city.Clock.Seconds;
        var bm = _bikes.Multimesh;
        var np = new int[PedModels.Length]; int nb = 0;
        int want = peds.Active + 400;
        foreach (var mmi in _people)
        {
            var pm = mmi.Multimesh;
            if (pm.InstanceCount < 64 || pm.InstanceCount > want * 3) pm.InstanceCount = Math.Max(64, want / 4);
        }
        if (bm.InstanceCount < 64) bm.InstanceCount = 256;
        void Put(int k, Transform3D xf, Color c)
        {
            var pm = _people[k].Multimesh;
            if (np[k] >= pm.InstanceCount) { if (pm.InstanceCount > want + 1000) return; pm.InstanceCount = np[k] + 256; }
            pm.SetInstanceTransform(np[k], xf); pm.SetInstanceColor(np[k], Colors.White); pm.SetInstanceCustomData(np[k], c); np[k]++;
        }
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
                var (_, c) = Look(w.Person, w.Id);
                bm.SetInstanceTransform(nb, xf); bm.SetInstanceColor(nb, Colors.White); bm.SetInstanceCustomData(nb, c); nb++;
            }
            else
            {
                var (k, c) = Look(w.Person, w.Look);
                Put(k, xf, c);
            }
        }
        // riders waiting at stops stand around the shelter
        foreach (var st in _city.Transit.Stops)
        {
            if (!st.Alive || st.Waiting.Count == 0) continue;
            float h = _city.Terrain.HeightAt(st.Pos) + 0.1f;
            int n = Math.Min(st.Waiting.Count, 14);
            for (int i = 0; i < n; i++)
            {
                uint hsh = (uint)(st.Id * 131 + i * 977);
                var off = new SV2((hsh % 100) / 100f * 5f - 2.5f, ((hsh >> 8) % 100) / 100f * 2.4f - 1.2f);
                var p = st.Pos + off;
                var xf = new Transform3D(Basis.FromEuler(new Vector3(0, (hsh % 628) / 100f, 0)), new Vector3(p.X, h, p.Y));
                int person = _city.Transit.Riders.TryGetValue(st.Waiting[i], out var r) ? r.Person : -1;
                var (k, c) = Look(person, i);
                Put(k, xf, c);
            }
        }
        for (int k = 0; k < PedModels.Length; k++) _people[k].Multimesh.VisibleInstanceCount = np[k];
        bm.VisibleInstanceCount = nb;
    }
}
