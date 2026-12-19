using Godot;
using Millbrook;
using Millbrook.Roads;
using Millbrook.Traffic;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Moving cars, parked cars and traffic-light heads, each one MultiMesh with per-car colours.</summary>
public partial class TrafficView : Node3D
{
    City _city;
    MultiMeshInstance3D _moving, _parked, _lights, _beacons;
    readonly MultiMeshInstance3D[] _special = new MultiMeshInstance3D[13];
    static readonly float[] RoofH = { 1.5f, 3.3f, 1.6f, 3.0f, 1.5f, 3.4f, 3.2f, 4.4f, 3.6f, 1.7f, 1.6f, 2.5f, 3.9f };
    double _t;
    double _parkTimer;
    public ShaderMaterial Mat;

    public void Setup(City city)
    {
        _city = city;
        if (_moving != null) return;
        Mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/vehicle.gdshader") };
        _moving = Make(CarMesh());
        _parked = Make(CarMesh());
        _lights = Make(LightMesh());
        for (int k = 1; k <= 12; k++) _special[k] = Make(k >= 6 ? TransportMesh(k) : SpecialMesh(k));
        _beacons = Make(BeaconMesh());
    }

    MultiMeshInstance3D Make(Mesh mesh)
    {
        var mmi = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, UseColors = true, Mesh = mesh },
            MaterialOverride = Mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        AddChild(mmi);
        return mmi;
    }

    public void Refresh(double delta)
    {
        _t += delta;
        var tr = _city.Traffic;
        var mm = _moving.Multimesh;
        int n = 0;
        foreach (var v in tr.Vehicles) if (v.Alive) n++;
        if (mm.InstanceCount < n || mm.InstanceCount > n * 2 + 64) mm.InstanceCount = Mathf.Max(64, n + n / 2);
        var counts = new int[13]; int beacons = 0;
        var bm = _beacons.Multimesh;
        int i = 0;
        bool flash = (int)(_t * 5) % 2 == 0;
        foreach (var v in tr.Vehicles)
        {
            if (!v.Alive) continue;
            tr.Pose(v, out var p, out float h, out var d);
            var xf = Xf(p, h + 0.17f, d);
            if (v.Kind == 0)
            {
                mm.SetInstanceTransform(i, xf);
                mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, Pal.Cars[v.Color % Pal.Cars.Length]);
                i++;
                continue;
            }
            int k = Math.Min((int)v.Kind, 12);
            var sm = _special[k].Multimesh;
            if (sm.InstanceCount <= counts[k] + 1) sm.InstanceCount = counts[k] + 16;
            var col = k switch
            {
                >= 6 and <= 8 => Pal.Lines[v.Color % Pal.Lines.Length],
                9 => new Color(0.12f, 0.12f, 0.14f),
                10 or 11 or 12 => Pal.Cars[v.Color % Pal.Cars.Length],
                _ => Colors.White,
            };
            sm.SetInstanceTransform(counts[k], xf);
            sm.SetInstanceColor(counts[k], Colors.White); sm.SetInstanceCustomData(counts[k], col);
            counts[k]++;
            if (k == VehicleKind.Tram)
            {
                // the second car follows the first round bends
                tr.PoseBack(v, 15.2f, out var p2, out float h2, out var d2);
                sm.SetInstanceTransform(counts[k], Xf(p2, h2 + 0.17f, d2));
                sm.SetInstanceColor(counts[k], Colors.White); sm.SetInstanceCustomData(counts[k], col);
                counts[k]++;
            }
            // blue lights flash on emergency runs; bin lorries show an amber beacon
            if (v.Blue || k == 5)
            {
                if (bm.InstanceCount <= beacons) bm.InstanceCount = beacons + 16;
                var on = k == 5 ? (flash ? Pal.Mustard : Pal.Mustard.Darkened(0.5f)) : flash ? Pal.Siren : Pal.White;
                var fwd = new SV2(d.X, d.Y) * (k == 1 ? 1.8f : k == 3 ? 1.6f : 0.1f);
                bm.SetInstanceTransform(beacons, Xf(p + fwd, h + 0.17f + RoofH[k], d));
                bm.SetInstanceColor(beacons, Colors.White); bm.SetInstanceCustomData(beacons, on);
                beacons++;
            }
        }
        mm.VisibleInstanceCount = i;
        for (int k = 1; k <= 12; k++) _special[k].Multimesh.VisibleInstanceCount = counts[k];
        bm.VisibleInstanceCount = beacons;

        _parkTimer -= delta;
        if (_parkTimer <= 0) { _parkTimer = 0.5; RefreshParked(); }
        RefreshLights();
    }

    static Transform3D Xf(SV2 p, float h, SV2 d)
    {
        float yaw = Mathf.Atan2(-d.Y, d.X);
        return new Transform3D(Basis.FromEuler(new Vector3(0, yaw, 0)), new Vector3(p.X, h, p.Y));
    }

    void RefreshParked()
    {
        var zm = _city.Zones;
        var counts = new Dictionary<int, int>();
        var xs = new List<(Transform3D, Color)>();
        foreach (var hh in _city.Pop.Households)
        {
            if (!hh.Alive || !hh.HasCar || hh.CarAt < 0) continue;
            var b = zm.Buildings[hh.CarAt];
            if (!b.Alive) continue;
            int k = counts.GetValueOrDefault(b.Id); counts[b.Id] = k + 1;
            var lot = zm.Lots[b.Lot];
            SV2 p, d = Millbrook.Core.Geo.Norm(lot.At(0.5f, 1) - lot.At(0.5f, 0));
            float depth = lot.Depth;
            switch (b.Style)
            {
                case Style.Semi:
                case Style.Detached:
                {
                    var fp = b.Footprint;
                    bool leftOpen = SV2.Distance(fp[0], lot.Corners[0]) > SV2.Distance(fp[1], lot.Corners[1]);
                    float u = b.Style == Style.Detached ? 0.83f : leftOpen ? 0.15f : 0.85f;
                    p = lot.At(u, (2.6f + k * 4.8f) / depth);
                    break;
                }
                case Style.Terrace:
                    // parked at the kerb outside
                    p = lot.At(0.5f, 0) - d * 3.3f; d = Millbrook.Core.Geo.Norm(lot.Corners[1] - lot.Corners[0]);
                    if (k > 0) continue;
                    break;
                case Style.Service when Millbrook.Transport.Parking.IsCarPark(b):
                {
                    // bays across the car park (the top deck of a multi-storey)
                    int perRow = Mathf.Max(1, (int)(SV2.Distance(lot.Corners[0], lot.Corners[1]) * 0.92f / 2.6f));
                    int row = k / perRow, col = k % perRow;
                    if (row > 3) continue;
                    p = lot.At(0.04f + 0.92f * (col + 0.5f) / perRow, 0.13f + row * 0.23f);
                    var info = Millbrook.Services.ServiceInfo.Get(b.Service);
                    xs.Add((Xf(p, b.Ground + 0.1f + (b.Service == Millbrook.Services.ServiceType.MultiStoreyCarPark ? info.Floors * info.FloorHeight + 0.45f : 0), d), Pal.Cars[hh.Id % Pal.Cars.Length]));
                    continue;
                }
                default:
                {
                    // car park rows at the back of flats, offices and works
                    int perRow = Mathf.Max(1, (int)(SV2.Distance(lot.Corners[0], lot.Corners[1]) / 2.8f));
                    int row = k / perRow, col = k % perRow;
                    if (row > 2) continue;
                    p = lot.At((col + 0.5f) / perRow, 0.92f - row * 5.2f / depth);
                    break;
                }
            }
            xs.Add((Xf(p, b.Ground + 0.1f, d), Pal.Cars[hh.Id % Pal.Cars.Length]));
        }
        var mm = _parked.Multimesh;
        if (mm.InstanceCount < xs.Count) mm.InstanceCount = xs.Count + 256;
        for (int i = 0; i < xs.Count; i++) { mm.SetInstanceTransform(i, xs[i].Item1); mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, xs[i].Item2); }
        mm.VisibleInstanceCount = xs.Count;
    }

    void RefreshLights()
    {
        var net = _city.Roads;
        var mm = _lights.Multimesh;
        int i = 0;
        foreach (var n in net.Nodes)
        {
            if (!n.Alive || n.Control != JunctionControl.Lights) continue;
            foreach (var sid in n.Segs)
            {
                var s = net.Segments[sid];
                int inDir = s.B == n.Id ? 1 : -1;
                int sd = LaneGraph.SegDir(sid, inDir);
                var into = net.EndDir(s, n.Id, true);
                float trim = s.A == n.Id ? s.TrimA : s.TrimB;
                var at = n.Pos - into * trim + Millbrook.Core.Geo.Left(into) * (s.RT.HalfWidth + 0.6f);
                if (mm.InstanceCount <= i) mm.InstanceCount = i + 64;
                mm.SetInstanceTransform(i, Xf(at, n.Height + 2.5f, into));
                mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, _city.Traffic.IsGreenPublic(n.Id, sd) ? new Color(0.3f, 1f, 0.4f) : new Color(1f, 0.25f, 0.2f));
                i++;
            }
        }
        mm.VisibleInstanceCount = i;
    }

    static Mesh CarMesh()
    {
        var mb = new MeshBuilder();
        var tint = new Color(1, 1, 1, 1);         // alpha 1 = take the car's colour
        var glass = new Color(0.55f, 0.75f, 0.85f, 0.9f);
        var dark = new Color(0.15f, 0.15f, 0.2f, 0.9f);
        mb.Box(SV2.Zero, new SV2(1, 0), 2.15f, 0.85f, 0.25f, 0.95f, tint, tint);
        mb.Box(new SV2(-0.25f, 0), new SV2(1, 0), 1.2f, 0.75f, 0.95f, 1.45f, glass, tint);
        mb.Box(new SV2(1.5f, 0), new SV2(1, 0), 0.25f, 0.86f, 0.0f, 0.35f, dark, dark);
        mb.Box(new SV2(-1.5f, 0), new SV2(1, 0), 0.25f, 0.86f, 0.0f, 0.35f, dark, dark);
        return mb.Commit();
    }

    /// <summary>Service vehicles with their own fixed colours (vertex alpha below 1 keeps the vertex colour).</summary>
    static Mesh SpecialMesh(int kind)
    {
        var mb = new MeshBuilder();
        Color F(Color c) => new(c.R, c.G, c.B, 0.9f);
        var glass = new Color(0.55f, 0.75f, 0.85f, 0.9f);
        var dark = new Color(0.15f, 0.15f, 0.2f, 0.9f);
        var x = new SV2(1, 0);
        switch (kind)
        {
            case 1: // fire engine: red, ladder on the roof
                mb.Box(SV2.Zero, x, 3.6f, 1.2f, 0.4f, 3.0f, F(Pal.Bus), F(Pal.Bus));
                mb.Box(new SV2(2.9f, 0), x, 0.6f, 1.15f, 1.6f, 2.6f, glass, F(Pal.Bus));
                mb.Box(new SV2(-0.4f, 0), x, 3.2f, 0.5f, 3.0f, 3.25f, F(Pal.Stone), F(Pal.Stone));
                mb.Box(SV2.Zero, x, 3.62f, 1.22f, 1.0f, 1.3f, F(Pal.Hivis), F(Pal.Hivis));
                break;
            case 2: // police car: white, battenburg side band
                mb.Box(SV2.Zero, x, 2.2f, 0.88f, 0.25f, 0.95f, F(Pal.White), F(Pal.White));
                mb.Box(SV2.Zero, x, 2.22f, 0.9f, 0.45f, 0.75f, F(Pal.Siren), F(Pal.Siren));
                for (int i = 0; i < 4; i++) mb.Box(new SV2(-1.6f + i * 1.05f, 0), x, 0.26f, 0.91f, 0.45f, 0.75f, F(Pal.Hivis), F(Pal.Hivis));
                mb.Box(new SV2(-0.25f, 0), x, 1.2f, 0.78f, 0.95f, 1.45f, glass, F(Pal.White));
                break;
            case 3: // ambulance: yellow van with green checks
                mb.Box(SV2.Zero, x, 2.8f, 1.1f, 0.35f, 2.8f, F(Pal.Hivis), F(Pal.White));
                for (int i = 0; i < 5; i++) mb.Box(new SV2(-2.2f + i * 1.1f, 0), x, 0.28f, 1.12f, 1.1f, 1.5f, F(Pal.LeafL), F(Pal.LeafL));
                mb.Box(new SV2(2.3f, 0), x, 0.5f, 1.05f, 1.5f, 2.3f, glass, F(Pal.Hivis));
                break;
            case 4: // hearse: long and black
                mb.Box(SV2.Zero, x, 2.8f, 0.9f, 0.25f, 0.95f, F(Pal.Ink), F(Pal.Ink));
                mb.Box(new SV2(-0.5f, 0), x, 2.0f, 0.82f, 0.95f, 1.55f, F(Pal.Glass.Darkened(0.4f)), F(Pal.Ink));
                break;
            default: // bin lorry: white cab, green body
                mb.Box(new SV2(2.8f, 0), x, 0.9f, 1.25f, 0.4f, 3.0f, F(Pal.White), F(Pal.White));
                mb.Box(new SV2(3.4f, 0), x, 0.32f, 1.2f, 1.7f, 2.6f, glass, F(Pal.White));
                mb.Box(new SV2(-0.7f, 0), x, 2.6f, 1.25f, 0.4f, 3.2f, F(Pal.LeafL.Darkened(0.2f)), F(Pal.LeafL.Darkened(0.2f)));
                break;
        }
        mb.Box(new SV2(1.5f, 0), x, 0.25f, 1.0f, 0.0f, 0.4f, dark, dark);
        mb.Box(new SV2(-1.5f, 0), x, 0.25f, 1.0f, 0.0f, 0.4f, dark, dark);
        return mb.Commit();
    }

    /// <summary>Buses, trams and taxis. Their front is at x = 0 and they extend backwards.
    /// Parts with vertex alpha 1 take the line colour (or the cab colour).</summary>
    static Mesh TransportMesh(int kind)
    {
        var mb = new MeshBuilder();
        Color F(Color c) => new(c.R, c.G, c.B, 0.9f);
        var tint = new Color(1, 1, 1, 1);
        var glass = new Color(0.55f, 0.75f, 0.85f, 0.9f);
        var dark = new Color(0.15f, 0.15f, 0.2f, 0.9f);
        var x = new SV2(1, 0);
        switch (kind)
        {
            case VehicleKind.Bus:
                mb.Box(new SV2(-5.75f, 0), x, 5.75f, 1.25f, 0.35f, 3.0f, tint, F(Pal.White));
                mb.Box(new SV2(-5.75f, 0), x, 5.77f, 1.27f, 1.35f, 2.35f, glass, F(Pal.White));
                mb.Box(new SV2(-0.15f, 0), x, 0.2f, 1.2f, 0.6f, 2.6f, glass, glass);          // windscreen
                mb.Box(new SV2(-0.5f, 0), x, 0.4f, 1.0f, 2.55f, 2.9f, F(Pal.Lit), F(Pal.Lit));  // destination blind
                foreach (var w in new[] { -1.8f, -9.3f }) mb.Box(new SV2(w, 0), x, 0.5f, 1.3f, 0.0f, 0.5f, dark, dark);
                break;
            case VehicleKind.DoubleDecker:
                mb.Box(new SV2(-5.6f, 0), x, 5.6f, 1.25f, 0.35f, 4.3f, tint, F(Pal.White));
                mb.Box(new SV2(-5.6f, 0), x, 5.62f, 1.27f, 1.3f, 2.1f, glass, glass);
                mb.Box(new SV2(-5.6f, 0), x, 5.62f, 1.27f, 2.9f, 3.8f, glass, glass);
                mb.Box(new SV2(-0.5f, 0), x, 0.4f, 1.0f, 2.2f, 2.6f, F(Pal.Lit), F(Pal.Lit));
                foreach (var w in new[] { -1.8f, -9.2f }) mb.Box(new SV2(w, 0), x, 0.5f, 1.3f, 0.0f, 0.5f, dark, dark);
                break;
            case VehicleKind.Tram:
                // one car of a two-car tram: coloured skirt, white sides, long windows, pantograph
                mb.Box(new SV2(-7.2f, 0), x, 7.0f, 1.3f, 0.3f, 1.1f, tint, tint);
                mb.Box(new SV2(-7.2f, 0), x, 7.0f, 1.3f, 1.1f, 3.3f, F(Pal.White), F(Pal.White));
                mb.Box(new SV2(-7.2f, 0), x, 7.02f, 1.32f, 1.5f, 2.7f, glass, glass);
                mb.Box(new SV2(-7.2f, 0), x, 7.0f, 1.3f, 3.3f, 3.45f, tint, tint);
                mb.Box(new SV2(-7.2f, 0), x, 1.2f, 0.15f, 3.45f, 4.6f, dark, dark);
                break;
            case VehicleKind.BlackCab:
                mb.Box(new SV2(-2.3f, 0), x, 2.3f, 0.9f, 0.25f, 1.05f, tint, tint);
                mb.Box(new SV2(-2.6f, 0), x, 1.4f, 0.82f, 1.05f, 1.75f, glass, tint);
                mb.Box(new SV2(-2.2f, 0), x, 0.2f, 0.25f, 1.75f, 1.95f, F(Pal.Lit), F(Pal.Lit)); // TAXI light
                foreach (var w in new[] { -0.8f, -3.8f }) mb.Box(new SV2(w, 0), x, 0.25f, 0.92f, 0.0f, 0.35f, dark, dark);
                break;
            case VehicleKind.Van:
                // delivery van: white body, coloured stripe and cab
                mb.Box(new SV2(-3.1f, 0), x, 3.1f, 1.0f, 0.3f, 2.4f, F(Pal.White), F(Pal.White));
                mb.Box(new SV2(-3.1f, 0), x, 3.12f, 1.02f, 1.0f, 1.3f, tint, tint);
                mb.Box(new SV2(-0.55f, 0), x, 0.5f, 0.98f, 0.3f, 1.4f, tint, tint);
                mb.Box(new SV2(-0.3f, 0), x, 0.25f, 0.92f, 1.4f, 2.2f, glass, F(Pal.White));
                foreach (var w in new[] { -1.0f, -5.0f }) mb.Box(new SV2(w, 0), x, 0.3f, 1.02f, 0.0f, 0.4f, dark, dark);
                break;
            case VehicleKind.Lorry:
                // articulated lorry: coloured cab, grey box trailer with a coloured band
                mb.Box(new SV2(-1.2f, 0), x, 1.2f, 1.25f, 0.4f, 3.1f, tint, tint);
                mb.Box(new SV2(-0.15f, 0), x, 0.2f, 1.18f, 1.7f, 2.7f, glass, glass);
                mb.Box(new SV2(-7.9f, 0), x, 5.6f, 1.3f, 0.9f, 3.9f, F(Pal.Stone), F(Pal.Stone));
                mb.Box(new SV2(-7.9f, 0), x, 5.62f, 1.32f, 2.9f, 3.3f, tint, tint);
                foreach (var w in new[] { -1.0f, -11.0f, -12.4f }) mb.Box(new SV2(w, 0), x, 0.4f, 1.3f, 0.0f, 0.55f, dark, dark);
                break;
            default: // minicab: an ordinary car with a roof sign
                mb.Box(new SV2(-2.2f, 0), x, 2.15f, 0.85f, 0.25f, 0.95f, tint, tint);
                mb.Box(new SV2(-2.45f, 0), x, 1.2f, 0.75f, 0.95f, 1.45f, glass, tint);
                mb.Box(new SV2(-2.3f, 0), x, 0.3f, 0.2f, 1.45f, 1.65f, F(Pal.Mustard), F(Pal.Mustard));
                foreach (var w in new[] { -0.7f, -3.7f }) mb.Box(new SV2(w, 0), x, 0.25f, 0.86f, 0.0f, 0.35f, dark, dark);
                break;
        }
        return mb.Commit();
    }

    static Mesh BeaconMesh()
    {
        var mb = new MeshBuilder();
        var tint = new Color(1, 1, 1, 1);
        mb.Box(SV2.Zero, new SV2(1, 0), 0.25f, 0.7f, 0, 0.3f, tint, tint);
        return mb.Commit();
    }

    static Mesh LightMesh()
    {
        var mb = new MeshBuilder();
        mb.Box(SV2.Zero, new SV2(1, 0), 0.32f, 0.32f, 0, 0.6f, new Color(1, 1, 1, 1), new Color(1, 1, 1, 1));
        return mb.Commit();
    }
}
