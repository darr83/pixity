using Godot;
using Millbrook;
using Millbrook.Roads;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Moving cars, parked cars and traffic-light heads, each one MultiMesh with per-car colours.</summary>
public partial class TrafficView : Node3D
{
    City _city;
    MultiMeshInstance3D _moving, _parked, _lights;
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
    }

    MultiMeshInstance3D Make(Mesh mesh)
    {
        var mmi = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh },
            MaterialOverride = Mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(mmi);
        return mmi;
    }

    public void Refresh(double delta)
    {
        var tr = _city.Traffic;
        var mm = _moving.Multimesh;
        int n = 0;
        foreach (var v in tr.Vehicles) if (v.Alive) n++;
        if (mm.InstanceCount < n || mm.InstanceCount > n * 2 + 64) mm.InstanceCount = Mathf.Max(64, n + n / 2);
        int i = 0;
        foreach (var v in tr.Vehicles)
        {
            if (!v.Alive) continue;
            tr.Pose(v, out var p, out float h, out var d);
            mm.SetInstanceTransform(i, Xf(p, h + 0.17f, d));
            mm.SetInstanceCustomData(i, Pal.Cars[v.Color % Pal.Cars.Length]);
            i++;
        }
        mm.VisibleInstanceCount = i;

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
        for (int i = 0; i < xs.Count; i++) { mm.SetInstanceTransform(i, xs[i].Item1); mm.SetInstanceCustomData(i, xs[i].Item2); }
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
                mm.SetInstanceCustomData(i, _city.Traffic.IsGreenPublic(n.Id, sd) ? new Color(0.3f, 1f, 0.4f) : new Color(1f, 0.25f, 0.2f));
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

    static Mesh LightMesh()
    {
        var mb = new MeshBuilder();
        mb.Box(SV2.Zero, new SV2(1, 0), 0.32f, 0.32f, 0, 0.6f, new Color(1, 1, 1, 1), new Color(1, 1, 1, 1));
        return mb.Commit();
    }
}
