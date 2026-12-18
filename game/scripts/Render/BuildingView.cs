using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Lots and buildings, one mesh per zone: gardens, hedges, driveways, houses, flats, shops and factories.</summary>
public partial class BuildingView : Node3D
{
    City _city;
    Material _mat;
    readonly Dictionary<int, MeshInstance3D> _zoneMeshes = new();
    readonly Dictionary<int, long> _signature = new();
    int _version = -1;
    readonly Queue<int> _todo = new();
    public readonly List<(SV2 pos, float h, float scale)> GardenTrees = new();
    public int TreesVersion;

    public void Setup(City city, Material mat)
    {
        _city = city; _mat = mat;
        foreach (var m in _zoneMeshes.Values) m.QueueFree();
        _zoneMeshes.Clear(); _signature.Clear(); _todo.Clear();
        _version = -1;
    }

    public void Refresh(int budget = 4)
    {
        var zm = _city.Zones;
        if (zm.Version != _version)
        {
            _version = zm.Version;
            foreach (var z in zm.Zones)
            {
                long sig = Signature(z);
                if (_signature.TryGetValue(z.Id, out var old) && old == sig) continue;
                _signature[z.Id] = sig;
                if (!_todo.Contains(z.Id)) _todo.Enqueue(z.Id);
            }
        }
        while (budget-- > 0 && _todo.Count > 0) BuildZone(_todo.Dequeue());
    }

    public void RefreshAll() { Refresh(0); while (_todo.Count > 0) BuildZone(_todo.Dequeue()); }

    long Signature(Zone z)
    {
        if (!z.Alive) return -1;
        long s = z.Lots.Count * 7919L;
        foreach (var id in z.Lots)
        {
            var lot = _city.Zones.Lots[id];
            if (lot.Building < 0) continue;
            var b = _city.Zones.Buildings[lot.Building];
            s = s * 31 + (int)b.State * 3 + (b.Households.Count > 0 ? 1 : 0) + (b.Alive ? 0 : 11);
        }
        return s;
    }

    void BuildZone(int zid)
    {
        var z = _city.Zones.Zones[zid];
        if (!_zoneMeshes.TryGetValue(zid, out var mi))
        {
            mi = new MeshInstance3D { MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(mi);
            _zoneMeshes[zid] = mi;
        }
        GardenTrees.RemoveAll(t => false);
        var mb = new MeshBuilder();
        if (z.Alive)
            foreach (var lotId in z.Lots)
            {
                var lot = _city.Zones.Lots[lotId];
                if (!lot.Alive || lot.Building < 0) continue;
                var b = _city.Zones.Buildings[lot.Building];
                if (!b.Alive) continue;
                DrawLot(mb, lot, b);
            }
        mi.Mesh = mb.Commit();
        RebuildTrees();
    }

    void RebuildTrees()
    {
        GardenTrees.Clear();
        foreach (var lot in _city.Zones.Lots)
        {
            if (!lot.Alive || lot.Building < 0) continue;
            var b = _city.Zones.Buildings[lot.Building];
            if (b.State != BuildState.Built || b.Homes == 0 || b.Style is Style.Shops) continue;
            uint h = b.Seed;
            if (h % 100 < (b.Style is Style.Flats or Style.Tower ? 70 : 35))
            {
                float u = 0.25f + (h >> 8) % 50 / 100f;
                GardenTrees.Add((lot.At(u, 0.88f), lot.Ground, 0.8f + (h >> 16) % 40 / 100f));
            }
        }
        TreesVersion++;
    }

    // ---------------------------------------------------------------- lots

    void DrawLot(MeshBuilder mb, Lot lot, Building b)
    {
        float g = lot.Ground + 0.06f;
        var info = StyleInfo.Get(b.Style);
        var q = lot.Corners;
        uint seed = b.Seed;

        if (b.State == BuildState.Planned)
        {
            // pegged-out plot
            mb.GroundQuad(q[0], q[1], q[2], q[3], g, b.Homes > 0 ? Pal.GrassL : Pal.Grass);
            foreach (var c in q) mb.Box(c, new SV2(1, 0), 0.15f, 0.15f, g, g + 0.9f, Pal.White, Pal.White);
            return;
        }
        if (b.State == BuildState.Building)
        {
            mb.GroundQuad(q[0], q[1], q[2], q[3], g, Pal.Dirt);
            mb.GroundPoly(b.Footprint, g + 0.02f, Pal.DirtD);
            float hh = info.Floors * info.FloorHeight * (0.3f + 0.7f * b.Progress);
            Scaffold(mb, b.Footprint, g, g + hh);
            return;
        }

        switch (b.Style)
        {
            case Style.Terrace:
                mb.GroundQuad(q[0], q[1], q[2], q[3], g, Pal.Lawn);
                mb.GroundQuad(lot.At(0.35f, 0), lot.At(0.65f, 0), lot.At(0.65f, info.Setback / lot.Depth), lot.At(0.35f, info.Setback / lot.Depth), g + 0.02f, Pal.Path);
                Hedges(mb, lot, g, back: true, sides: false, front: true);
                break;
            case Style.Semi:
            case Style.Detached:
            {
                mb.GroundQuad(q[0], q[1], q[2], q[3], g, (seed & 1) == 0 ? Pal.Lawn : Pal.Lawn2);
                // driveway on the open side of the house
                var fp = b.Footprint;
                bool leftOpen = SV2.Distance(fp[0], q[0]) > SV2.Distance(fp[1], q[1]);
                float u0 = leftOpen ? 0.02f : 0.72f, u1 = leftOpen ? 0.28f : 0.98f;
                if (b.Style == Style.Detached) { u0 = 0.7f; u1 = 0.96f; }
                float vd = (info.Setback + info.HouseDepth * 0.8f) / lot.Depth;
                mb.GroundQuad(lot.At(u0, 0), lot.At(u1, 0), lot.At(u1, vd), lot.At(u0, vd), g + 0.02f, Pal.Drive);
                Hedges(mb, lot, g, back: true, sides: true, front: false);
                break;
            }
            case Style.Flats:
            case Style.Tower:
                mb.GroundQuad(q[0], q[1], q[2], q[3], g, Pal.Lawn2);
                mb.GroundQuad(lot.At(0, 0.85f), lot.At(1, 0.85f), q[2], q[3], g + 0.02f, Pal.AsphaltL);
                break;
            case Style.Shops:
                mb.GroundQuad(q[0], q[1], q[2], q[3], g, Pal.Pave);
                break;
            case Style.Offices:
            case Style.OfficeTower:
                mb.GroundQuad(q[0], q[1], q[2], q[3], g, Pal.Concrete);
                mb.GroundQuad(lot.At(0, 0), lot.At(1, 0), lot.At(1, 0.12f), lot.At(0, 0.12f), g + 0.02f, Pal.Lawn);
                break;
            default:
                mb.GroundQuad(q[0], q[1], q[2], q[3], g, Pal.AsphaltL);
                break;
        }
        DrawBuilding(mb, lot, b, info, g);
    }

    void Hedges(MeshBuilder mb, Lot lot, float g, bool back, bool sides, bool front)
    {
        const float w = 0.35f, h = 0.9f;
        var q = lot.Corners;
        if (back) Edge(mb, q[3], q[2], g, h, w, Pal.Hedge);
        if (sides) { Edge(mb, lot.At(0, 0.25f), q[3], g, h, w, Pal.Hedge); Edge(mb, lot.At(1, 0.25f), q[2], g, h, w, Pal.Hedge); }
        if (front) Edge(mb, q[0], q[1], g, 0.6f, 0.2f, Pal.StoneD);
    }

    internal static void Edge(MeshBuilder mb, SV2 a, SV2 b, float g, float h, float w, Color col)
    {
        var d = Geo.Norm(b - a);
        mb.Box((a + b) * 0.5f, d, SV2.Distance(a, b) * 0.5f, w * 0.5f, g, g + h, col, col.Lightened(0.08f));
    }

    internal static void Scaffold(MeshBuilder mb, SV2[] fp, float g, float top)
    {
        foreach (var c in fp) mb.Box(c, new SV2(1, 0), 0.2f, 0.2f, g, top, Pal.Scaffold, Pal.Scaffold);
        for (int i = 0; i < 4; i++)
        {
            var a = fp[i]; var b = fp[(i + 1) % 4];
            mb.Box((a + b) * 0.5f, Geo.Norm(b - a), SV2.Distance(a, b) * 0.5f, 0.15f, top - 0.3f, top, Pal.Scaffold, Pal.Scaffold);
            mb.Box((a + b) * 0.5f, Geo.Norm(b - a), SV2.Distance(a, b) * 0.5f, 0.15f, g + (top - g) * 0.5f, g + (top - g) * 0.5f + 0.25f, Pal.Scaffold, Pal.Scaffold);
        }
    }

    // ---------------------------------------------------------------- buildings

    void DrawBuilding(MeshBuilder mb, Lot lot, Building b, StyleInfo info, float g)
    {
        var fp = b.Footprint;
        uint seed = b.Seed;
        float wallH = info.Floors * info.FloorHeight;
        var centre = (fp[0] + fp[1] + fp[2] + fp[3]) * 0.25f;
        switch (b.Style)
        {
            case Style.Terrace:
            {
                // shared walls: alternate brick shades, slate roofs, ridge parallel to the street
                var wall = (lot.Index % 3) switch { 0 => Pal.Brick, 1 => Pal.Brick.Darkened(0.06f), _ => Pal.Brick.Lightened(0.05f) };
                mb.GableHouse(fp, g, wallH, 2.6f, wall, Pal.BrickD, Pal.Slate, Pal.SlateD);
                Windows(mb, fp[0], fp[1], centre, g, info, 1, seed);
                Windows(mb, fp[2], fp[3], centre, g, info, 1, seed >> 3);
                Door(mb, fp[0], fp[1], centre, g, 0.7f);
                Chimney(mb, fp, g + wallH + 2.6f);
                break;
            }
            case Style.Semi:
            case Style.Detached:
            {
                int pick = (int)(seed % 3);
                var (wall, wallD) = pick switch { 0 => (Pal.Render, Pal.RenderD), 1 => (Pal.Brick.Lightened(0.08f), Pal.BrickD), _ => (Pal.Buff, Pal.Buff.Darkened(0.15f)) };
                var (roof, roofD) = (seed >> 4) % 2 == 0 ? (Pal.Tile, Pal.TileD) : (Pal.Slate, Pal.SlateD);
                mb.GableHouse(fp, g, wallH, 3.0f, wall, wallD, roof, roofD);
                Windows(mb, fp[0], fp[1], centre, g, info, 2, seed);
                Windows(mb, fp[2], fp[3], centre, g, info, 2, seed >> 5);
                Door(mb, fp[0], fp[1], centre, g, b.Style == Style.Semi ? 0.8f : 0.5f);
                break;
            }
            case Style.Flats:
            {
                var col = (seed % 3) switch { 0 => Pal.Concrete, 1 => Pal.Buff, _ => Pal.Brick.Lightened(0.1f) };
                mb.Prism(fp, g, g + wallH, col, col.Darkened(0.18f), Pal.RoofFlat);
                Parapet(mb, fp, g + wallH);
                for (int f = 0; f < info.Floors; f++)
                {
                    WindowBand(mb, fp[0], fp[1], centre, g + f * info.FloorHeight + 1.0f, 1.3f, 2.2f, seed + (uint)f);
                    WindowBand(mb, fp[2], fp[3], centre, g + f * info.FloorHeight + 1.0f, 1.3f, 2.2f, seed + 9 + (uint)f);
                }
                Door(mb, fp[0], fp[1], centre, g, 0.5f, 2.2f);
                break;
            }
            case Style.Tower:
            {
                // 1960s council tower: concrete with coloured balcony panels and a lift motor room on top
                var col = (seed % 2) == 0 ? Pal.Concrete : Pal.Stone;
                var panel = ((seed >> 3) % 4) switch { 0 => Pal.Teal, 1 => Pal.Mustard, 2 => Pal.Bus, _ => Pal.Navy.Lightened(0.3f) };
                mb.Prism(fp, g, g + wallH, col, col.Darkened(0.2f), Pal.RoofFlat);
                Parapet(mb, fp, g + wallH);
                for (int f = 0; f < info.Floors; f++)
                    for (int side = 0; side < 4; side++)
                        WindowBand(mb, fp[side], fp[(side + 1) % 4], centre, g + f * info.FloorHeight + 0.9f, 1.3f, 2.0f, seed + (uint)(f * 4 + side), 0.55f);
                var dir = Geo.Norm(fp[1] - fp[0]);
                var outN = OutNormal(fp[0], fp[1], centre);
                for (int f = 1; f < info.Floors; f += 1)
                    mb.Box((fp[0] + fp[1]) * 0.5f + outN * 0.5f, dir, SV2.Distance(fp[0], fp[1]) * 0.18f, 0.5f, g + f * info.FloorHeight, g + f * info.FloorHeight + 1.0f, panel, panel.Darkened(0.1f));
                mb.Box(centre, dir, 3f, 2.5f, g + wallH, g + wallH + 3f, col.Darkened(0.1f), Pal.RoofFlat);
                Door(mb, fp[0], fp[1], centre, g, 0.5f, 2.4f, 2.2f);
                break;
            }
            case Style.OfficeTower:
            {
                var glass = (seed % 3) switch { 0 => Pal.Glass, 1 => Pal.Teal.Darkened(0.2f), _ => Pal.Navy.Lightened(0.2f) };
                mb.Prism(fp, g, g + wallH, glass, glass.Darkened(0.2f), Pal.RoofFlat);
                for (int f = 0; f < info.Floors; f++)
                    for (int side = 0; side < 4; side++)
                        BuildingView.Edge(mb, fp[side], fp[(side + 1) % 4], g + f * info.FloorHeight, 0.35f, 0.15f, Pal.Concrete);
                Parapet(mb, fp, g + wallH);
                mb.Box(centre, Geo.Norm(fp[1] - fp[0]), 4f, 3f, g + wallH, g + wallH + 2.5f, Pal.Rock, Pal.RoofFlat);
                break;
            }
            case Style.Shops:
            {
                var front = (seed % 5) switch { 0 => Pal.Teal, 1 => Pal.Navy, 2 => Pal.Mustard, 3 => Pal.Plum, _ => Pal.Bus };
                var upper = (seed >> 3) % 2 == 0 ? Pal.Brick : Pal.Render;
                mb.GableHouse(fp, g, wallH, 2.4f, upper, upper.Darkened(0.18f), Pal.Slate, Pal.SlateD);
                // shop front and awning on the street side
                var inside = centre;
                var a = fp[0]; var c = fp[1];
                mb.Wall(Off(a, c, inside, 0.06f).Item1, Off(a, c, inside, 0.06f).Item2, g, g + 2.9f, inside, front);
                WindowBand(mb, a, c, inside, g + 0.5f, 1.8f, 1.0f, seed, 0.1f, Pal.Glass);
                var d = Geo.Norm(c - a); var outN = OutNormal(a, c, inside);
                mb.Box((a + c) * 0.5f + outN * 0.7f, d, SV2.Distance(a, c) * 0.48f, 0.7f, g + 2.9f, g + 3.1f, front.Lightened(0.15f), front.Lightened(0.15f));
                Windows(mb, fp[0], fp[1], centre, g + info.FloorHeight, info, 1, seed, 1);
                break;
            }
            case Style.Offices:
            {
                var col = (seed % 2) == 0 ? Pal.Concrete : Pal.Stone;
                mb.Prism(fp, g, g + wallH, col, col.Darkened(0.2f), Pal.RoofFlat);
                Parapet(mb, fp, g + wallH);
                for (int f = 0; f < info.Floors; f++)
                    for (int side = 0; side < 4; side++)
                        WindowBand(mb, fp[side], fp[(side + 1) % 4], centre, g + f * info.FloorHeight + 0.9f, 1.7f, 0.6f, seed + (uint)(f * 4 + side), 0.4f);
                // roof plant
                var rc = centre;
                mb.Box(rc, Geo.Norm(fp[1] - fp[0]), 2.5f, 1.8f, g + wallH, g + wallH + 1.8f, Pal.Rock, Pal.RoofFlat);
                break;
            }
            case Style.Factory:
            {
                var col = (seed % 2) == 0 ? Pal.Navy.Lightened(0.25f) : Pal.Teal.Darkened(0.1f);
                // ridge runs back to front on factories: rotate footprint order
                var rot = new[] { fp[1], fp[2], fp[3], fp[0] };
                mb.GableHouse(rot, g, wallH, 2.2f, col, col.Darkened(0.2f), Pal.RoofFlat, Pal.RoofFlat.Darkened(0.15f));
                Door(mb, fp[0], fp[1], centre, g, 0.3f, 5.5f, 5f, Pal.PaveD);
                mb.Box(fp[2] + Geo.Norm(fp[0] - fp[2]) * 4, new SV2(1, 0), 0.8f, 0.8f, g, g + wallH + 7, Pal.BrickD, Pal.BrickD); // chimney stack
                break;
            }
            default:
            {
                mb.Prism(fp, g, g + wallH, Pal.Concrete, Pal.Concrete.Darkened(0.2f), Pal.RoofFlat);
                for (int k = 0; k < 3; k++) Door(mb, fp[0], fp[1], centre, g, 0.25f + k * 0.25f, 4.5f, 4f, Pal.PaveD);
                break;
            }
        }
    }

    internal static SV2 OutNormal(SV2 a, SV2 b, SV2 inside)
    {
        var d = Geo.Norm(b - a); var n = new SV2(d.Y, -d.X);
        if (SV2.Dot(n, (a + b) * 0.5f - inside) < 0) n = -n;
        return n;
    }

    static (SV2, SV2) Off(SV2 a, SV2 b, SV2 inside, float o)
    {
        var n = OutNormal(a, b, inside) * o;
        return (a + n, b + n);
    }

    /// <summary>Evenly spaced windows on a wall, one row per floor (skipping 'skipFloors').</summary>
    static void Windows(MeshBuilder mb, SV2 a, SV2 b, SV2 inside, float g, StyleInfo info, int perHalf, uint seed, int skipFloors = 0)
    {
        float len = SV2.Distance(a, b);
        int n = Math.Max(1, (int)(len / 2.4f));
        for (int f = skipFloors; f < info.Floors; f++)
        {
            float y0 = g + f * info.FloorHeight + 0.95f;
            for (int i = 0; i < n; i++)
            {
                float u = (i + 0.5f) / n;
                bool lit = ((seed >> (i + f * 3)) & 7) == 0;
                Pane(mb, a, b, inside, u, 0.45f / len * 2, y0, y0 + 1.1f, lit);
            }
        }
    }

    internal static void WindowBand(MeshBuilder mb, SV2 a, SV2 b, SV2 inside, float y0, float hgt, float spacing, uint seed, float gap = 0.35f, Color? col = null)
    {
        float len = SV2.Distance(a, b);
        int n = Math.Max(1, (int)(len / spacing));
        for (int i = 0; i < n; i++)
        {
            float u = (i + 0.5f) / n;
            float half = (spacing - gap) * 0.5f / len;
            bool lit = ((seed * 2654435761u >> (i % 24)) & 7) == 0;
            Pane(mb, a, b, inside, u, half, y0, y0 + hgt, lit, col);
        }
    }

    static void Pane(MeshBuilder mb, SV2 a, SV2 b, SV2 inside, float u, float halfU, float y0, float y1, bool lit, Color? col = null)
    {
        var n = OutNormal(a, b, inside) * 0.05f;
        var p0 = SV2.Lerp(a, b, Math.Clamp(u - halfU, 0, 1)) + n;
        var p1 = SV2.Lerp(a, b, Math.Clamp(u + halfU, 0, 1)) + n;
        var c = col ?? Pal.Glass;
        if (lit) c = new Color(Pal.Glass.R, Pal.Glass.G, Pal.Glass.B, 0.2f); // glows at night
        mb.Wall(p0, p1, y0, y1, inside, c);
    }

    internal static void Door(MeshBuilder mb, SV2 a, SV2 b, SV2 inside, float g, float u, float h = 2.1f, float w = 1.0f, Color? col = null)
    {
        float len = SV2.Distance(a, b);
        var n = OutNormal(a, b, inside) * 0.06f;
        float hu = w * 0.5f / len;
        mb.Wall(SV2.Lerp(a, b, u - hu) + n, SV2.Lerp(a, b, u + hu) + n, g, g + h, inside, col ?? Pal.Door);
    }

    internal static void Parapet(MeshBuilder mb, SV2[] fp, float top)
    {
        for (int i = 0; i < 4; i++)
        {
            var a = fp[i]; var b = fp[(i + 1) % 4];
            mb.Box((a + b) * 0.5f, Geo.Norm(b - a), SV2.Distance(a, b) * 0.5f, 0.2f, top, top + 0.7f, Pal.StoneD, Pal.Stone);
        }
    }

    static void Chimney(MeshBuilder mb, SV2[] fp, float ridge)
    {
        var p = SV2.Lerp((fp[3] + fp[0]) * 0.5f, (fp[1] + fp[2]) * 0.5f, 0.1f);
        mb.Box(p, Geo.Norm(fp[1] - fp[0]), 0.35f, 0.45f, ridge - 1.2f, ridge + 0.8f, Pal.BrickD, Pal.BrickD);
    }
}
