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
    MultiMeshInstance3D _lights, _beacons;
    readonly MultiMeshInstance3D[] _moving = new MultiMeshInstance3D[5], _parked = new MultiMeshInstance3D[5];
    readonly MultiMeshInstance3D[] _special = new MultiMeshInstance3D[14];
    static readonly float[] RoofH = { 1.5f, 3.14f, 1.61f, 3.04f, 1.5f, 3.14f, 3.2f, 4.4f, 3.6f, 1.7f, 1.6f, 2.5f, 3.9f, 3.3f };
    double _t;
    double _parkTimer;
    public ShaderMaterial Mat;

    public void Setup(City city)
    {
        _city = city;
        if (_moving[0] != null) return;
        Mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/vehicle.gdshader") };
        for (int c = 0; c < 5; c++) { _moving[c] = Make(CarMesh(c)); _parked[c] = Make(CarMesh(c)); }
        _lights = Make(LightMesh());
        for (int k = 1; k <= 13; k++) _special[k] = Make(SpecialMesh(k));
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
        var cc = new int[5];
        foreach (var v in tr.Vehicles) if (v.Alive && v.Kind == 0) cc[Shape(v.Id)]++;
        for (int c = 0; c < 5; c++)
        {
            var m = _moving[c].Multimesh; int n = cc[c];
            if (m.InstanceCount < n || m.InstanceCount > n * 2 + 64) m.InstanceCount = Mathf.Max(64, n + n / 2);
            cc[c] = 0;
        }
        var counts = new int[14]; int beacons = 0;
        var bm = _beacons.Multimesh;
        bool flash = (int)(_t * 5) % 2 == 0;
        foreach (var v in tr.Vehicles)
        {
            if (!v.Alive) continue;
            tr.Pose(v, out var p, out float h, out var d);
            var xf = Xf(p, h + 0.17f, d);
            if (v.Kind == 0)
            {
                int c = Shape(v.Id); var mm = _moving[c].Multimesh; int i = cc[c]++;
                mm.SetInstanceTransform(i, xf);
                mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, Pal.Cars[v.Color % Pal.Cars.Length]);
                continue;
            }
            int k = Math.Min((int)v.Kind, 13);
            var sm = _special[k].Multimesh;
            if (sm.InstanceCount <= counts[k] + 1) sm.InstanceCount = counts[k] + 16;
            var col = k switch
            {
                >= 6 and <= 8 => Pal.Lines[v.Color % Pal.Lines.Length],
                9 => new Color(0.12f, 0.12f, 0.14f),
                10 or 11 or 12 => Pal.Cars[v.Color % Pal.Cars.Length],
                13 => Coaches[v.Color % Coaches.Length],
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
                if (flash) on.A = 2f;
                var fwd = new SV2(d.X, d.Y) * (k == 1 ? 3.5f : k == 3 ? 1.5f : k == 5 ? 3.1f : 0f);
                bm.SetInstanceTransform(beacons, Xf(p + fwd, h + 0.17f + RoofH[k], d));
                bm.SetInstanceColor(beacons, Colors.White); bm.SetInstanceCustomData(beacons, on);
                beacons++;
            }
        }
        for (int c = 0; c < 5; c++) _moving[c].Multimesh.VisibleInstanceCount = cc[c];
        for (int k = 1; k <= 13; k++) _special[k].Multimesh.VisibleInstanceCount = counts[k];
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
        var xs = new List<(Transform3D, Color, int)>();
        var bayNext = new Dictionary<int, int>();
        foreach (var hh in _city.Pop.Households)
        {
            if (!hh.Alive || !hh.HasCar || hh.CarAt < 0) continue;
            if (hh.CarBay >= 0)
            {
                // in a marked bay: spread along the road, alternating sides
                var bs = _city.Roads.Segments[hh.CarBay];
                if (!bs.Alive || !bs.HasBays) continue;
                int k2 = bayNext.GetValueOrDefault(hh.CarBay); bayNext[hh.CarBay] = k2 + 1;
                int perSide = Math.Max(1, bs.BayCount / 2);
                if (k2 >= bs.BayCount) continue;
                int stride = perSide % 7 != 0 ? 7 : perSide % 5 != 0 ? 5 : 1;
                int slot = (k2 / 2 * stride + (int)(Millbrook.Core.Rng.Hash(hh.CarBay) % 97)) % perSide;
                float side = k2 % 2 == 0 ? 1 : -1;
                float x = bs.TrimA + 6 + (slot + 0.5f) * RoadType.BayLength;
                var dir = bs.Center.DirAt(x);
                var at = bs.Center.PointAt(x) + Millbrook.Core.Geo.Left(dir) * bs.BayOffset * side;
                xs.Add((Xf(at, bs.HeightAtS(x) + 0.17f, dir * side), Pal.Cars[hh.Id % Pal.Cars.Length], Shape(hh.Id)));
                continue;
            }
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
                    // parked at the kerb outside (in the bay if there is one; not on yellow lines)
                {
                    var rs = b.Seg >= 0 ? _city.Roads.Segments[b.Seg] : null;
                    if (rs != null && !_city.Parking.Free(b).Equals(int.MaxValue)) continue;
                    float back = rs == null ? 3.3f : rs.Center.Closest(lot.FrontMid, out _) - (rs.HasBays ? rs.BayOffset : rs.HalfWidth - 0.8f);
                    p = lot.At(0.5f, 0) - d * back; d = Millbrook.Core.Geo.Norm(lot.Corners[1] - lot.Corners[0]);
                }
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
                    xs.Add((Xf(p, b.Ground + 0.1f + (b.Service == Millbrook.Services.ServiceType.MultiStoreyCarPark ? info.Floors * info.FloorHeight + 0.45f : 0), d), Pal.Cars[hh.Id % Pal.Cars.Length], Shape(hh.Id)));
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
            xs.Add((Xf(p, b.Ground + 0.1f, d), Pal.Cars[hh.Id % Pal.Cars.Length], Shape(hh.Id)));
        }
        var pc = new int[5];
        foreach (var x in xs) pc[x.Item3]++;
        for (int c = 0; c < 5; c++)
        {
            var mm = _parked[c].Multimesh;
            if (mm.InstanceCount < pc[c]) mm.InstanceCount = pc[c] + 64;
            pc[c] = 0;
        }
        foreach (var x in xs)
        {
            var mm = _parked[x.Item3].Multimesh; int i = pc[x.Item3]++;
            mm.SetInstanceTransform(i, x.Item1); mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, x.Item2);
        }
        for (int c = 0; c < 5; c++) _parked[c].Multimesh.VisibleInstanceCount = pc[c];
    }

    void RefreshLights()
    {
        var net = _city.Roads;
        var mm = _lights.Multimesh;
        int i = 0;
        foreach (var n in net.Nodes)
        {
            if (!n.Alive || !n.Signalled) continue;
            foreach (var sid in n.Segs)
            {
                var s = net.Segments[sid];
                if (n.RoundaboutId >= 0 && s.LanesInto(s.EndAt(n.Id)) == 0) continue;
                int inDir = s.B == n.Id ? 1 : -1;
                int sd = LaneGraph.SegDir(sid, inDir);
                var into = net.EndDir(s, n.Id, true);
                float trim = s.A == n.Id ? s.TrimA : s.TrimB;
                var at = n.Pos - into * trim + Millbrook.Core.Geo.Left(into) * (s.HalfWidth + 0.6f);
                if (mm.InstanceCount <= i) mm.InstanceCount = i + 64;
                mm.SetInstanceTransform(i, Xf(at, n.Height + 2.5f, into));
                mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, _city.Traffic.IsGreenPublic(n.Id, sd) ? new Color(0.3f, 1f, 0.4f, 2f) : new Color(1f, 0.25f, 0.2f, 2f));
                i++;
            }
        }
        // crossings: Belisha beacons flash; push-button crossings show red to traffic while the green man is on
        double now = _city.Clock.Seconds;
        bool flash = (Time.GetTicksMsec() / 500) % 2 == 0;
        foreach (var s in net.Segments)
        {
            if (!s.Alive) continue;
            for (int e = 0; e < 2; e++)
            {
                var kind = s.Cross[e];
                if (kind == Crossing.None) continue;
                float at = s.CrossingS(e);
                var c = s.Center.PointAt(at); var d = s.Center.DirAt(at); var l = Millbrook.Core.Geo.Left(d);
                float h = s.HeightAtS(at);
                if (kind == Crossing.Signal && net.Nodes[s.NodeAt(e)].Signalled) continue; // the junction's own lights
                bool held = kind == Crossing.Signal && _city.Crossings.Busy(RoadSegment.CrossKey(s.Id, e), now);
                foreach (float side in new[] { -1f, 1f })
                {
                    if (mm.InstanceCount <= i) mm.InstanceCount = i + 64;
                    if (kind == Crossing.Zebra)
                    {
                        mm.SetInstanceTransform(i, Xf(c + l * side * (s.HalfWidth + 0.55f) + d * side * 1.5f, h + 2.42f, d));
                        mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, flash ? new Color(1f, 0.72f, 0.1f, 2f) : new Color(0.55f, 0.38f, 0.05f, 1f));
                    }
                    else
                    {
                        mm.SetInstanceTransform(i, Xf(c + l * side * (s.HalfWidth + 0.6f) - d * side * 1.9f, h + 2.5f, d * side));
                        mm.SetInstanceColor(i, Colors.White); mm.SetInstanceCustomData(i, held ? new Color(1f, 0.25f, 0.2f, 2f) : new Color(0.3f, 1f, 0.4f, 2f));
                    }
                    i++;
                }
            }
        }
        mm.VisibleInstanceCount = i;
    }

    /// <summary>The five car shapes made in Blender (art/blender/build_assets.py); paint takes the instance colour.</summary>
    static readonly string[] CarShapes = { "car_hatch", "car_saloon", "car_estate", "car_suv", "car_mpv" };
    static readonly string[] SpecialModels = { "", "veh_fire", "veh_police", "veh_ambulance", "veh_hearse", "veh_binlorry",
        "veh_bus", "veh_dd", "veh_tram", "veh_blackcab", "veh_minicab", "veh_van", "veh_lorry", "veh_bus" };
    /// <summary>Which shape a car is: fixed for each car, and weighted towards hatchbacks like a real British street.</summary>
    static int Shape(int id)
    {
        int h = (int)((uint)(id * 2654435761u) >> 24) % 20;
        return h < 7 ? 0 : h < 11 ? 1 : h < 14 ? 2 : h < 18 ? 3 : 4;
    }
    static Mesh CarMesh(int shape) => Models.Mesh("cars", CarShapes[shape]);
    /// <summary>Coach liveries: visitors' coaches and away fans' coaches (the bus body in touring colours).</summary>
    static readonly Color[] Coaches = { new("f4f4f0"), new("2f4a73"), new("7a2333"), new("3d8f86"), new("e0b040") };

    static Mesh SpecialMesh(int kind) => Models.Mesh("vehicles", SpecialModels[kind]);

    static Mesh BeaconMesh()
    {
        var mb = new MeshBuilder();
        var tint = new Color(1, 1, 1, 1);
        mb.Box(SV2.Zero, new SV2(1, 0), 0.25f, 0.7f, 0, 0.3f, tint, tint);
        return mb.Commit();
    }

    static Mesh LightMesh()
    {
        // the lit lamp, on the face of the signal head that looks at oncoming traffic
        var mb = new MeshBuilder();
        mb.Box(new SV2(-0.17f, 0), new SV2(1, 0), 0.03f, 0.1f, 0.2f, 0.42f, new Color(1, 1, 1, 1), new Color(1, 1, 1, 1));
        return mb.Commit();
    }
}
