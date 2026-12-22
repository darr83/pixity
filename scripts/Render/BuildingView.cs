using System;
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
            var biz = _city.Market.Of(b);
            if (biz != null) s = s * 7 + (int)biz.Kind * 2 + (biz.Open ? 1 : 0);
        }
        return s;
    }

    void BuildZone(int zid)
    {
        var z = _city.Zones.Zones[zid];
        if (!_zoneMeshes.TryGetValue(zid, out var mi))
        {
            mi = new MeshInstance3D { MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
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
            // shrubs along the back fence and by the front door (small sizes are drawn as bushes)
            if ((h >> 4) % 100 < 60) GardenTrees.Add((lot.At(0.12f + (h >> 10) % 70 / 100f, 0.95f), lot.Ground, 0.3f + (h >> 18) % 15 / 100f));
            if (b.Style is Style.Semi or Style.Detached && (h >> 7) % 100 < 55) GardenTrees.Add((lot.At(0.42f + (h >> 13) % 20 / 100f, 0.1f), lot.Ground, 0.25f + (h >> 20) % 10 / 100f));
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
                Hedges(mb, lot, g, back: false, sides: false, front: true);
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
                FrontBoundary(mb, lot, g, seed, u0, u1);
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

    /// <summary>Front hedge, low wall, railings or nothing, leaving gaps for the drive and the path.</summary>
    void FrontBoundary(MeshBuilder mb, Lot lot, float g, uint seed, float driveU0, float driveU1)
    {
        var r = new Kit.Dice(seed ^ 0x5EEDu);
        int kind = r.Int(5);   // 0-1 hedge, 2 wall, 3 railings, 4 open
        if (kind == 4) return;
        var wallCol = r.Pick(Kit.Bricks);
        var segs = new List<(float, float)>();
        float a = 0.02f;
        foreach (var (g0, g1) in new[] { (driveU0 - 0.02f, driveU1 + 0.02f) }.OrderBy(t => t.Item1))
        {
            if (g0 > a + 0.05f) segs.Add((a, g0));
            a = Math.Max(a, g1);
        }
        if (a < 0.98f) segs.Add((a, 0.98f));
        foreach (var (u0, u1) in segs)
        {
            // leave a gap for the front path in the middle of the longest run
            var p0 = lot.At(u0, 0.03f); var p1 = lot.At(u1, 0.03f);
            switch (kind)
            {
                case 0: case 1: Edge(mb, p0, p1, g, 0.95f, 0.6f, Pal.Hedge); break;
                case 2: Edge(mb, p0, p1, g, 0.7f, 0.25f, wallCol); Edge(mb, p0, p1, g + 0.7f, 0.08f, 0.32f, Kit.Coping); break;
                default: Edge(mb, p0, p1, g, 0.95f, 0.06f, Kit.Anthracite); break;
            }
        }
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

    /// <summary>Scaffolding round a building going up: standards every couple of metres, ledgers and
    /// timber boards at each lift, and green debris netting on the top lift.</summary>
    internal static void Scaffold(MeshBuilder mb, SV2[] fp, float g, float top)
    {
        var tube = Pal.Scaffold; var board = new Color("c4a073"); var net = new Color(0.36f, 0.55f, 0.38f, 0.9f);
        var c = (fp[0] + fp[1] + fp[2] + fp[3]) * 0.25f;
        for (int i = 0; i < 4; i++)
        {
            // set the scaffold 1 m out from the wall
            var a = fp[i] + Geo.Norm(fp[i] - c) * 1.2f; var b = fp[(i + 1) % 4] + Geo.Norm(fp[(i + 1) % 4] - c) * 1.2f;
            float len = SV2.Distance(a, b);
            var d = Geo.Norm(b - a);
            int n = Math.Max(1, (int)(len / 2.4f));
            for (int k = 0; k <= n; k++) mb.Box(SV2.Lerp(a, b, k / (float)n), d, 0.05f, 0.05f, g, top + 1.0f, tube, tube);
            for (float z = g + 2f; z < top + 0.5f; z += 2f)
            {
                mb.Box((a + b) * 0.5f, d, len * 0.5f, 0.04f, z, z + 0.06f, tube, tube);
                mb.Box((a + b) * 0.5f - Geo.Left(d) * 0f, d, len * 0.5f, 0.35f, z - 0.05f, z, board, board);
            }
            mb.Box((a + b) * 0.5f, d, len * 0.5f, 0.02f, Math.Max(g, top - 1.8f), top + 0.9f, net, net);
        }
    }

    // ---------------------------------------------------------------- buildings

    Kit _kit;

    void DrawBuilding(MeshBuilder mb, Lot lot, Building b, StyleInfo info, float g)
    {
        if (_kit == null || _kit.Mb != mb) _kit = new Kit(mb);
        var fp = b.Footprint;
        uint seed = b.Seed;
        float wallH = info.Floors * info.FloorHeight;
        var centre = (fp[0] + fp[1] + fp[2] + fp[3]) * 0.25f;
        switch (b.Style)
        {
            case Style.Terrace:
            case Style.Semi:
            case Style.Detached:
            {
                var k = _kit.On(fp, g);
                float door = b.Style switch
                {
                    Style.Terrace => Homes.Terrace(k, lot, b),
                    Style.Semi => Homes.Semi(k, lot, b),
                    _ => Homes.Detached(k, lot, b),
                };
                var lk = new Kit(mb).On(lot.Corners, g);
                float off = SV2.Dot(fp[0] - lot.Corners[0], lk.X);
                Homes.Garden(lk, lot, b, info.Setback, info.HouseDepth, door + off);
                break;
            }
            case Style.Flats:
                Homes.Flats(_kit.On(fp, g), lot, b, info.Floors);
                break;
            case Style.Tower:
                Homes.Tower(_kit.On(fp, g), lot, b, info.Floors, info.FloorHeight);
                break;
            case Style.Shops:
                Work.Shop(_kit.On(fp, g), lot, b, _city.Market.Of(b), info.Floors, info.FloorHeight);
                break;
            case Style.Offices:
                Work.Offices(_kit.On(fp, g), lot, b, _city.Market.Of(b), info.Floors, info.FloorHeight);
                break;
            case Style.OfficeTower:
                Work.OfficeTower(_kit.On(fp, g), lot, b, info.Floors, info.FloorHeight);
                break;
            case Style.Factory:
                Work.Factory(_kit.On(fp, g), lot, b, _city.Market.Of(b), wallH);
                break;
            default:
                Work.Warehouse(_kit.On(fp, g), lot, b, wallH);
                break;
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
