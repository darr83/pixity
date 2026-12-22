using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.World;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>
/// Trees and hedges: woods, copses, riverside, hedgerows round the fields, and gardens. The Blender models
/// (assets/models/trees.glb) are drawn with MultiMeshes, one set for each square of the map, so squares out
/// of sight cost nothing and building only touches the squares it happens in.
/// </summary>
public partial class TreeView : Node3D
{
    const float Tile = 256;
    const int Hedge = 5, Bush = 6;
    static readonly string[] Kinds = { "tree_broad", "tree_round", "tree_birch", "tree_poplar", "tree_conifer" };

    struct Plant { public SV2 P; public float H, S, Rot; public byte Kind; }

    City _city;
    BuildingView _buildings;
    Countryside _land;
    Material _mat;
    Mesh[] _meshes;
    int _side;
    List<Plant>[] _wild, _garden;
    MultiMeshInstance3D[][] _drawn;
    bool[] _dirty;
    int _railV = -1;
    readonly HashSet<int> _tracksAlive = new();
    int _roadsV = -1, _zonesV = -1, _gardensV = -1, _lotsSeen;
    readonly HashSet<int> _segsAlive = new();

    public void Setup(City city, Material mat, BuildingView buildings, Countryside land)
    {
        _city = city; _buildings = buildings; _land = land; _mat = mat;
        _meshes ??= Kinds.Select(k => (Mesh)Models.Mesh("trees", k)).Append(HedgeMesh(3.4f, 0.62f, 1.35f)).Append(HedgeMesh(1.3f, 0.65f, 1.0f)).ToArray();
        foreach (var c in GetChildren()) c.QueueFree();
        _side = Mathf.CeilToInt(city.Terrain.Size / Tile);
        int n = _side * _side + 4;   // and one for each side beyond the map
        _wild = new List<Plant>[n]; _garden = new List<Plant>[n]; _drawn = new MultiMeshInstance3D[n][]; _dirty = new bool[n];
        for (int i = 0; i < n; i++) { _wild[i] = new(); _garden[i] = new(); _drawn[i] = new MultiMeshInstance3D[_meshes.Length]; _dirty[i] = true; }
        Sow();
        _roadsV = city.Roads.Version; _zonesV = city.Zones.Version; _gardensV = -1;
        _lotsSeen = city.Zones.Lots.Count;
        _railV = -1; _tracksAlive.Clear();
        _segsAlive.Clear(); foreach (var s in city.Roads.Segments) if (s.Alive) _segsAlive.Add(s.Id);
    }

    int TileOf(SV2 p)
    {
        float size = _city.Terrain.Size;
        int outside = p.X < 0 ? 0 : p.X > size ? 1 : p.Y < 0 ? 2 : p.Y > size ? 3 : -1;
        return outside >= 0 ? _side * _side + outside : Inside(p);
    }

    int Inside(SV2 p) => Mathf.Clamp((int)(p.Y / Tile), 0, _side - 1) * _side + Mathf.Clamp((int)(p.X / Tile), 0, _side - 1);

    List<(SV2 at, SV2 dir, float half)> _onward = new();

    /// <summary>The roads and tracks that carry on past the edge of the map: nothing grows on them.</summary>
    public void SetOnward(List<(SV2 at, SV2 dir, float half)> ways)
    {
        _onward = ways;
        for (int i = _side * _side; i < _dirty.Length; i++) _dirty[i] = true;
    }

    void Touch(SV2 lo, SV2 hi)
    {
        const float m = 12;
        for (int y = Mathf.Clamp((int)((lo.Y - m) / Tile), 0, _side - 1); y <= Mathf.Clamp((int)((hi.Y + m) / Tile), 0, _side - 1); y++)
            for (int x = Mathf.Clamp((int)((lo.X - m) / Tile), 0, _side - 1); x <= Mathf.Clamp((int)((hi.X + m) / Tile), 0, _side - 1); x++)
                _dirty[y * _side + x] = true;
    }

    void TouchRoad(RoadSegment s)
    {
        var lo = s.Center.P[0]; var hi = lo;
        foreach (var p in s.Center.P) { lo = SV2.Min(lo, p); hi = SV2.Max(hi, p); }
        Touch(lo - new SV2(15, 15), hi + new SV2(15, 15));
    }

    public void Refresh(int budget = 6)
    {
        var net = _city.Roads; var zm = _city.Zones;
        if (_roadsV != net.Version)
        {
            _roadsV = net.Version;
            foreach (var s in net.Segments)
                if (s.Alive ? _segsAlive.Add(s.Id) : _segsAlive.Remove(s.Id)) TouchRoad(s);
        }
        var rail = _city.Rail.Net;
        if (_railV != rail.Version)
        {
            _railV = rail.Version;
            foreach (var t in rail.Tracks)
                if (t.Alive ? _tracksAlive.Add(t.Id) : _tracksAlive.Remove(t.Id))
                {
                    var lo = t.Center.P[0]; var hi = lo;
                    foreach (var p in t.Center.P) { lo = SV2.Min(lo, p); hi = SV2.Max(hi, p); }
                    Touch(lo, hi);
                }
        }
        if (_zonesV != zm.Version)
        {
            _zonesV = zm.Version;
            for (; _lotsSeen < zm.Lots.Count; _lotsSeen++) { var l = zm.Lots[_lotsSeen]; Touch(SV2.Min(SV2.Min(l.Corners[0], l.Corners[1]), SV2.Min(l.Corners[2], l.Corners[3])), SV2.Max(SV2.Max(l.Corners[0], l.Corners[1]), SV2.Max(l.Corners[2], l.Corners[3]))); }
        }
        if (_gardensV != _buildings.TreesVersion)
        {
            _gardensV = _buildings.TreesVersion;
            Gardens();
        }
        for (int i = 0; i < _dirty.Length && budget > 0; i++)
            if (_dirty[i]) { _dirty[i] = false; Draw(i); budget--; }
    }

    public void RefreshAll() => Refresh(int.MaxValue);

    // ---------------------------------------------------------------- what grows where

    void Sow()
    {
        var t = _city.Terrain;
        var rng = new Rng(_city.Settings.Seed + 5);
        void Add(SV2 p, float h, float s, int kind, float rot) => _wild[TileOf(p)].Add(new Plant { P = p, H = h, S = s, Kind = (byte)kind, Rot = rot });

        Outside(Add);
        const float step = 9f;
        for (float y = step; y < t.Size - step; y += step)
        for (float x = step; x < t.Size - step; x += step)
        {
            var p = new SV2(x + rng.Range(-3.6f, 3.6f), y + rng.Range(-3.6f, 3.6f));
            float h = t.HeightAt(p);
            if (h < t.WaterLevel + 0.6f) continue;
            bool forest = _land.Woodland(p, h);
            bool bank = h < t.WaterLevel + 2.4f && t.Slope(p) < 0.4f;
            bool copse = !forest && _land.Copse(p);
            double chance = forest ? 0.85 : bank ? 0.26 : copse ? 0.55 : 0.006;
            double roll = rng.NextDouble(); float size = rng.Range(0.85f, 1.45f), rot = rng.Range(0, 6.28f); double pick = rng.NextDouble();
            if (roll > chance) continue;
            int kind = forest ? (pick < 0.35 ? 4 : pick < 0.75 ? 0 : pick < 0.9 ? 1 : 2) : bank ? (pick < 0.3 ? 3 : pick < 0.6 ? 2 : 0) : pick < 0.6 ? 0 : pick < 0.85 ? 1 : 2;
            Add(p, h, forest || copse ? size * 1.15f : size, kind, rot);
            if ((forest || bank || copse) && pick < 0.3) { var q = p + new SV2(3.1f * MathF.Cos(rot), 3.1f * MathF.Sin(rot)); Add(q, t.HeightAt(q), 0.7f + size * 0.3f, Bush, rot); }
        }

        // hedges along the edges of the fields, with the odd gap for a gate and an oak every so often
        const float d = 3f;
        for (float y = d; y < t.Size - d; y += d)
        for (float x = d; x < t.Size - d; x += d)
        {
            var p = new SV2(x, y);
            var f = _land.FieldAt(p); var fx = _land.FieldAt(p + new SV2(d, 0)); var fy = _land.FieldAt(p + new SV2(0, d));
            int ax = (int)MathF.Floor(f.X), ay = (int)MathF.Floor(f.Y);
            bool cx = (int)MathF.Floor(fx.X) != ax || (int)MathF.Floor(fx.Y) != ay, cy = (int)MathF.Floor(fy.X) != ax || (int)MathF.Floor(fy.Y) != ay;
            if (!cx && !cy) continue;
            float h = t.HeightAt(p);
            if (!_land.Farmed(p, h) || t.Slope(p) > 0.34f) continue;
            // is this the long side of a field (rows) or the short one?
            bool row = (int)MathF.Floor(fx.Y) != ay || (int)MathF.Floor(fy.Y) != ay;
            // one plant per step along the hedge, whichever way it runs over the sampling squares
            float along = row ? f.X * Countryside.FieldW : f.Y * Countryside.FieldH;
            uint hash = Rng.Hash((int)MathF.Floor(along / 2.9f), row ? ay * 2 + (int)(MathF.Round(f.Y) * 7) : ax * 2 + 1 + (int)(MathF.Round(f.X) * 7), row ? ax : ay);
            if (hash % 29 == 0) continue;   // gateways and gaps
            var at = OnEdge(p, row);
            var dir = row ? new SV2(0.94f, 0.34f) : new SV2(-0.34f, 0.94f);
            if (!_seen.Add(((int)(at.X / 2.6f), (int)(at.Y / 2.6f)))) continue;
            float s = 0.85f + (hash >> 8) % 100 / 260f;
            Add(at, t.HeightAt(at), s, Hedge, MathF.Atan2(-dir.Y, dir.X) + ((int)((hash >> 16) % 100) - 50) / 500f);
            if (hash % 23 == 1) Add(at, t.HeightAt(at), 0.95f + (hash >> 5) % 50 / 100f, (hash >> 11) % 4 == 0 ? 1 : 0, hash % 6);
        }
        _seen.Clear();
    }

    readonly HashSet<(int, int)> _seen = new();

    /// <summary>Woods, copses and hedges on the scenery past the edge of the map, thinning out as it fades into the haze.</summary>
    void Outside(System.Action<SV2, float, float, int, float> add)
    {
        const float reach = 280;
        var t = _city.Terrain; var rng = new Rng(_city.Settings.Seed + 77);
        bool In(SV2 p) => t.InBounds(p);
        for (float y = -reach; y < t.Size + reach; y += 11)
        for (float x = -reach; x < t.Size + reach; x += 11)
        {
            if (In(new SV2(x, y))) { x = t.Size; continue; }
            var p = new SV2(x + rng.Range(-4f, 4f), y + rng.Range(-4f, 4f));
            float h = t.HeightAt(p);
            if (In(p) || h < t.WaterLevel + 0.6f) continue;
            bool forest = _land.Woodland(p, h);
            double pick = rng.NextDouble();
            if (rng.NextDouble() > (forest ? 0.8 : _land.Copse(p) ? 0.45 : 0.006)) continue;
            add(p, h, rng.Range(1f, 1.6f), forest && pick < 0.35 ? 4 : pick < 0.7 ? 0 : 1, rng.Range(0, 6.28f));
        }
        const float d = 3f;
        for (float y = -reach; y < t.Size + reach; y += d)
        for (float x = -reach; x < t.Size + reach; x += d)
        {
            var p = new SV2(x, y);
            if (In(p)) { x = t.Size; continue; }
            var f = _land.FieldAt(p); int ax = (int)MathF.Floor(f.X), ay = (int)MathF.Floor(f.Y);
            var fx = _land.FieldAt(p + new SV2(d, 0)); var fy = _land.FieldAt(p + new SV2(0, d));
            bool row = (int)MathF.Floor(fx.Y) != ay || (int)MathF.Floor(fy.Y) != ay;
            if (!row && (int)MathF.Floor(fx.X) == ax && (int)MathF.Floor(fy.X) == ax) continue;
            var at = OnEdge(p, row);
            if (In(at) || !_land.Farmed(at, t.HeightAt(at)) || !_seen.Add(((int)MathF.Floor(at.X / 2.6f), (int)MathF.Floor(at.Y / 2.6f)))) continue;
            var dir = row ? new SV2(0.94f, 0.34f) : new SV2(-0.34f, 0.94f);
            add(at, t.HeightAt(at), rng.Range(0.85f, 1.2f), Hedge, MathF.Atan2(-dir.Y, dir.X));
        }
        _seen.Clear();
    }

    /// <summary>Slides a point near a field's edge onto the edge itself.</summary>
    SV2 OnEdge(SV2 p, bool row)
    {
        for (int i = 0; i < 3; i++)
        {
            var f = _land.FieldAt(p);
            if (row) { float off = (f.Y - MathF.Round(f.Y)) * Countryside.FieldH; p -= new SV2(-0.34f, 0.94f) * off; }
            else { float off = (f.X - MathF.Round(f.X)) * Countryside.FieldW; if (MathF.Abs(off) > 8) break; p -= new SV2(0.94f, 0.34f) * off; }
        }
        return p;
    }

    void Gardens()
    {
        var now = new List<Plant>[_garden.Length];
        for (int i = 0; i < now.Length; i++) now[i] = new();
        foreach (var (p, h, s) in _buildings.GardenTrees)
        {
            uint hh = Rng.Hash((int)(p.X * 3), (int)(p.Y * 3), 5);
            now[TileOf(p)].Add(new Plant { P = p, H = h, S = s < 0.5f ? s * 1.6f : s * 0.8f, Kind = (byte)(s < 0.5f ? Bush : 1 + hh % 2), Rot = p.X + p.Y * 3 });
        }
        foreach (var r in _city.Roads.Roundabouts)
            if (r.Alive) now[TileOf(r.Centre)].Add(new Plant { P = r.Centre, H = _city.Terrain.HeightAt(r.Centre) + 0.3f, S = 1.4f, Kind = 1, Rot = 1 });
        for (int i = 0; i < now.Length; i++)
        {
            if (now[i].Count != _garden[i].Count || !now[i].Select(q => q.P).SequenceEqual(_garden[i].Select(q => q.P))) _dirty[i] = true;
            _garden[i] = now[i];
        }
    }

    // ---------------------------------------------------------------- drawing

    void Draw(int tile)
    {
        var lists = new List<Transform3D>[_meshes.Length];
        for (int k = 0; k < lists.Length; k++) lists[k] = new();
        var net = _city.Roads; var zm = _city.Zones;
        foreach (var w in _wild[tile])
        {
            if (net.NearRoad(w.P, w.Kind >= Hedge ? 1.8f : 2.8f)) continue;
            if (tile >= _side * _side && _onward.Any(o => { var v = w.P - o.at; float t = SV2.Dot(v, o.dir); return t > 0 && (v - o.dir * t).Length() < o.half + 3; })) continue;
            if (_tracksAlive.Count > 0 && _city.Rail.Net.Occupied(w.P, w.Kind >= Hedge ? 1.5f : 3f)) continue;
            if (net.Roundabouts.Any(r => r.Alive && SV2.DistanceSquared(r.Centre, w.P) < r.Radius * r.Radius)) continue;   // the island is mown
            bool taken = false;
            foreach (var l in zm.LotsNear(w.P, 30))
            {
                var q = zm.Lots[l].Corners;
                if (Geo.PointInPolygon(w.P, q) || Geo.DistToPolygonEdge(w.P, q) < 1.6f) { taken = true; break; }
            }
            if (!taken) lists[w.Kind].Add(Xf(w, _city.Terrain.HeightAt(w.P)));
        }
        foreach (var g in _garden[tile]) lists[g.Kind].Add(Xf(g, g.H));
        for (int k = 0; k < lists.Length; k++)
        {
            var mmi = _drawn[tile][k];
            if (lists[k].Count == 0) { if (mmi != null) mmi.Visible = false; continue; }
            if (mmi == null)
            {
                mmi = _drawn[tile][k] = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = _meshes[k] },
                    MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                };
                AddChild(mmi);
            }
            mmi.Visible = true;
            var mm = mmi.Multimesh;
            mm.InstanceCount = lists[k].Count;
            var buf = new float[lists[k].Count * 12];
            for (int i = 0; i < lists[k].Count; i++)
            {
                var x = lists[k][i]; int o = i * 12;
                buf[o] = x.Basis.X.X; buf[o + 1] = x.Basis.Y.X; buf[o + 2] = x.Basis.Z.X; buf[o + 3] = x.Origin.X;
                buf[o + 4] = x.Basis.X.Y; buf[o + 5] = x.Basis.Y.Y; buf[o + 6] = x.Basis.Z.Y; buf[o + 7] = x.Origin.Y;
                buf[o + 8] = x.Basis.X.Z; buf[o + 9] = x.Basis.Y.Z; buf[o + 10] = x.Basis.Z.Z; buf[o + 11] = x.Origin.Z;
            }
            mm.Buffer = buf;
        }
    }

    static Transform3D Xf(in Plant p, float h) =>
        new(Basis.FromEuler(new Vector3(0, p.Rot, 0)).Scaled(new Vector3(p.S, p.S, p.S)), new Vector3(p.P.X, h - 0.05f, p.P.Y));

    /// <summary>A clipped, slightly lumpy hedge: a box with its shoulders cut off, along x.</summary>
    static ArrayMesh HedgeMesh(float len, float half, float h)
    {
        var mb = new MeshBuilder();
        var side = Pal.Hedge.Darkened(0.08f); var top = Pal.Hedge.Lightened(0.06f);
        float l = len / 2, li = l - 0.3f, hi = half * 0.62f, hs = h * 0.68f;
        Vector3 V(float x, float y, float z) => new(x, y, z);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, Vector3 outward)
        {
            if ((b - a).Cross(c - a).Dot(outward) < 0) mb.Quad(a, d, c, b, col); else mb.Quad(a, b, c, d, col);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            Quad(V(-l, 0, s * half), V(l, 0, s * half), V(l, hs, s * half), V(-l, hs, s * half), side, V(0, 0, s));
            Quad(V(-l, hs, s * half), V(l, hs, s * half), V(li, h, s * hi), V(-li, h, s * hi), side.Lerp(top, 0.5f), V(0, 1, s));
            Quad(V(s * l, 0, -half), V(s * l, 0, half), V(s * l, hs, half), V(s * l, hs, -half), side, V(s, 0, 0));
            Quad(V(s * l, hs, -half), V(s * l, hs, half), V(s * li, h, hi), V(s * li, h, -hi), side.Lerp(top, 0.5f), V(s, 1, 0));
        }
        Quad(V(-li, h, -hi), V(li, h, -hi), V(li, h, hi), V(-li, h, hi), top, Vector3.Up);
        return mb.Commit();
    }
}
