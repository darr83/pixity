using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.World;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Woodland, riverside and garden trees drawn with two MultiMeshes (broadleaf and conifer).</summary>
public partial class TreeView : Node3D
{
    City _city;
    MultiMeshInstance3D _broad, _conifer;
    int _roadsV = -1, _gardensV = -1;
    List<(SV2 p, float s, bool conifer)> _natural;
    BuildingView _buildings;

    public void Setup(City city, Material mat, BuildingView buildings)
    {
        _city = city; _buildings = buildings;
        _broad ??= Make(BroadleafMesh(), mat);
        _conifer ??= Make(ConiferMesh(), mat);
        _natural = null;
        _roadsV = -1; _gardensV = -1;
    }

    MultiMeshInstance3D Make(Mesh mesh, Material mat)
    {
        var mmi = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh },
            MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(mmi);
        return mmi;
    }

    public void Refresh()
    {
        if (_roadsV == _city.Roads.Version + _city.Zones.Version * 7919 && _gardensV == _buildings.TreesVersion) return;
        _roadsV = _city.Roads.Version + _city.Zones.Version * 7919;
        _gardensV = _buildings.TreesVersion;
        _natural ??= Natural();
        var broad = new List<Transform3D>(); var con = new List<Transform3D>();
        var t = _city.Terrain;
        foreach (var (p, s, c) in _natural)
        {
            if (_city.Roads.NearRoad(p, 2.5f)) continue;
            if (_city.Zones.LotsNear(p, 30).Any(l => Geo.PointInPolygon(p, _city.Zones.Lots[l].Corners))) continue;
            (c ? con : broad).Add(Xf(p, t.HeightAt(p), s, p.X * 13 + p.Y));
        }
        foreach (var (p, h, s) in _buildings.GardenTrees) broad.Add(Xf(p, h, s, p.X + p.Y * 3));
        foreach (var r in _city.Roads.Roundabouts)
            if (r.Alive) broad.Add(Xf(r.Centre, _city.Terrain.HeightAt(r.Centre) + 0.3f, 1.4f, 1));
        Fill(_broad, broad); Fill(_conifer, con);
    }

    static Transform3D Xf(SV2 p, float h, float s, float rot)
    {
        var basis = Basis.FromEuler(new Vector3(0, rot % 6.28f, 0)).Scaled(new Vector3(s, s, s));
        return new Transform3D(basis, new Vector3(p.X, h, p.Y));
    }

    static void Fill(MultiMeshInstance3D mmi, List<Transform3D> xs)
    {
        var mm = mmi.Multimesh;
        mm.InstanceCount = xs.Count;
        for (int i = 0; i < xs.Count; i++) mm.SetInstanceTransform(i, xs[i]);
    }

    List<(SV2, float, bool)> Natural()
    {
        var list = new List<(SV2, float, bool)>();
        var t = _city.Terrain;
        var noise = new ValueNoise(_city.Settings.Seed + 99);
        var rng = new Rng(_city.Settings.Seed + 5);
        float step = 9f;
        for (float y = step; y < t.Size - step; y += step)
        for (float x = step; x < t.Size - step; x += step)
        {
            var p = new SV2(x + rng.Range(-3, 3), y + rng.Range(-3, 3));
            float h = t.HeightAt(p);
            if (h < t.WaterLevel + 0.6f) continue;
            float u = p.X / t.Size, v = p.Y / t.Size;
            float wood = noise.Fbm(u * 9, v * 9, 3);
            bool forest = h > 11 && wood > 0.58f;
            bool bank = h < t.WaterLevel + 2.2f && t.Slope(p) < 0.4f;
            double chance = forest ? 0.75 : bank ? 0.22 : 0.012;
            if (!rng.Chance(chance)) continue;
            list.Add((p, rng.Range(0.8f, 1.35f), forest && rng.Chance(0.4)));
        }
        return list;
    }

    static Mesh BroadleafMesh()
    {
        var mb = new MeshBuilder();
        mb.Box(SV2.Zero, new SV2(1, 0), 0.25f, 0.25f, 0, 2.2f, Pal.Trunk, Pal.Trunk);
        // faceted canopy: two stacked octagonal prisms with a cap
        // rounded, faceted canopy built from three octagonal layers
        Oct(mb, 1.9f, 1.6f, 2.4f, Pal.LeafD, Pal.LeafD);
        Oct(mb, 2.6f, 2.4f, 4.4f, Pal.Leaf, Pal.LeafD);
        Oct(mb, 1.9f, 4.4f, 5.4f, Pal.LeafL, Pal.Leaf);
        return mb.Commit();
    }

    static Mesh ConiferMesh()
    {
        var mb = new MeshBuilder();
        mb.Box(SV2.Zero, new SV2(1, 0), 0.2f, 0.2f, 0, 1.6f, Pal.Trunk, Pal.Trunk);
        Cone(mb, 2.0f, 1.2f, 5.0f, Pal.ForestD);
        Cone(mb, 1.4f, 3.6f, 7.4f, Pal.Forest);
        return mb.Commit();
    }

    static void Oct(MeshBuilder mb, float r, float y0, float y1, Color side, Color dark)
    {
        var pts = new SV2[8];
        for (int i = 0; i < 8; i++) { float a = Mathf.Tau * (i + 0.5f) / 8; pts[i] = r * new SV2(Mathf.Cos(a), Mathf.Sin(a)); }
        mb.Prism(pts, y0, y1, side, dark, side.Lightened(0.06f));
    }

    static void Cone(MeshBuilder mb, float r, float y0, float y1, Color col)
    {
        var apex = new Vector3(0, y1, 0);
        for (int i = 0; i < 6; i++)
        {
            float a0 = Mathf.Tau * i / 6, a1 = Mathf.Tau * (i + 1) / 6;
            var p0 = new Vector3(r * Mathf.Cos(a0), y0, r * Mathf.Sin(a0));
            var p1 = new Vector3(r * Mathf.Cos(a1), y0, r * Mathf.Sin(a1));
            // outward-facing: counter-clockwise seen from outside
            if ((p1 - p0).Cross(apex - p0).Dot(new Vector3(p0.X + p1.X, 0, p0.Z + p1.Z)) > 0) mb.Tri(p0, p1, apex, i % 2 == 0 ? col : col.Darkened(0.12f));
            else mb.Tri(p1, p0, apex, i % 2 == 0 ? col : col.Darkened(0.12f));
        }
    }
}
