using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.World;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Woodland, riverside and garden trees: Blender models (assets/models/trees.glb), one MultiMesh per kind.</summary>
public partial class TreeView : Node3D
{
    City _city;
    static readonly string[] Kinds = { "tree_broad", "tree_round", "tree_birch", "tree_poplar", "tree_conifer" };
    MultiMeshInstance3D[] _kinds;
    int _roadsV = -1, _gardensV = -1;
    List<(SV2 p, float s, bool conifer)> _natural;
    BuildingView _buildings;

    public void Setup(City city, Material mat, BuildingView buildings)
    {
        _city = city; _buildings = buildings;
        _kinds ??= Kinds.Select(k => Make(Models.Mesh("trees", k), mat)).ToArray();
        _natural = null;
        _roadsV = -1; _gardensV = -1;
    }

    MultiMeshInstance3D Make(Mesh mesh, Material mat)
    {
        var mmi = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh },
            MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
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
        var lists = Kinds.Select(_ => new List<Transform3D>()).ToArray();
        var t = _city.Terrain;
        foreach (var (p, s, c) in _natural)
        {
            if (_city.Roads.NearRoad(p, 2.5f)) continue;
            if (_city.Zones.LotsNear(p, 30).Any(l => Geo.PointInPolygon(p, _city.Zones.Lots[l].Corners))) continue;
            uint h = Rng.Hash((int)p.X, (int)p.Y, 11);
            int k = c ? 4 : h % 5 < 3 ? 0 : h % 5 == 3 ? 1 : 2;
            lists[k].Add(Xf(p, t.HeightAt(p), s, p.X * 13 + p.Y));
        }
        foreach (var (p, h, s) in _buildings.GardenTrees)
        {
            uint hh = Rng.Hash((int)(p.X * 3), (int)(p.Y * 3), 5);
            lists[1 + (int)(hh % 3)].Add(Xf(p, h, s * 0.9f, p.X + p.Y * 3));
        }
        foreach (var r in _city.Roads.Roundabouts)
            if (r.Alive) lists[1].Add(Xf(r.Centre, _city.Terrain.HeightAt(r.Centre) + 0.3f, 1.4f, 1));
        for (int k = 0; k < Kinds.Length; k++) Fill(_kinds[k], lists[k]);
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
}
