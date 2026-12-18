using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Services;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>
/// Service buildings (schools, hospital, stations, cemetery, power and water works), plus the things on top
/// of the town that change minute to minute: fires, uncollected bin bags and turning wind turbines.
/// </summary>
public partial class ServiceView : Node3D
{
    City _city;
    MeshInstance3D _static, _dynamic;
    readonly List<(Node3D rotor, float phase)> _rotors = new();
    long _sig = long.MinValue;
    double _timer, _dynTimer, _t;
    Material _mat;

    public void Setup(City city, Material mat)
    {
        _city = city; _mat = mat;
        _static ??= Add();
        _dynamic ??= Add();
        foreach (var (r, _) in _rotors) r.QueueFree();
        _rotors.Clear();
        _sig = long.MinValue;
        Refresh(1, force: true);
    }

    MeshInstance3D Add()
    {
        var mi = new MeshInstance3D { MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(mi);
        return mi;
    }

    public void Refresh(double delta, bool force = false)
    {
        _t += delta;
        _timer -= delta;
        if (_timer <= 0 || force)
        {
            _timer = 0.5;
            long sig = Signature();
            if (sig != _sig) { _sig = sig; BuildStatic(); }
        }
        _dynTimer -= delta;
        if (_dynTimer <= 0 || force) { _dynTimer = 0.12; BuildDynamic(); }
        // turbines turn with the wind (and faster when the game runs faster)
        float speed = _city.Utilities.Wind * 1.6f;
        foreach (var (r, ph) in _rotors) r.Rotation = new Vector3(0, r.Rotation.Y, (float)(_t * speed + ph));
    }

    long Signature()
    {
        long s = _city.Zones.Version;
        foreach (var st in _city.Services.States.Values)
        {
            var b = _city.Zones.Buildings[st.Building];
            s = s * 31 + st.Building * 7 + (int)b.State * 3 + (int)(b.Progress * 5) + (int)(b.Damage * 4) * 11 + st.Plots / 6 + (b.Alive ? 0 : 17);
        }
        // buses and trams in their depots, cabs at their offices
        foreach (var v in _city.Transit.Vehicles) if (v.State == Millbrook.Transport.VehState.Depot) s = s * 7 + v.Depot;
        foreach (var cab in _city.Taxis.Cabs) if (cab.State == Millbrook.Transport.CabState.Idle && cab.Rank < 0) s = s * 5 + cab.Firm;
        return s;
    }

    // ---------------------------------------------------------------- static

    void BuildStatic()
    {
        foreach (var (r, _) in _rotors) r.QueueFree();
        _rotors.Clear();
        var mb = new MeshBuilder();
        foreach (var b in _city.Zones.Buildings)
        {
            if (!b.Alive || !b.IsService) continue;
            var lot = _city.Zones.Lots[b.Lot];
            float g = lot.Ground + 0.06f;
            if (b.State != BuildState.Built)
            {
                mb.GroundQuad(lot.Corners[0], lot.Corners[1], lot.Corners[2], lot.Corners[3], g, Pal.Dirt);
                var info = ServiceInfo.Get(b.Service);
                BuildingView.Scaffold(mb, b.Footprint, g, g + Math.Max(1, info.Floors) * 3.4f * (0.3f + 0.7f * b.Progress));
                continue;
            }
            Draw(mb, lot, b, g);
            if (b.Damage > 0.05f) Scorch(mb, b, g);
        }
        _static.Mesh = mb.Commit();
    }

    static SV2[] R(Lot l, float u0, float v0, float u1, float v1) => new[] { l.At(u0, v0), l.At(u1, v0), l.At(u1, v1), l.At(u0, v1) };
    static SV2 Mid(SV2[] q) => (q[0] + q[1] + q[2] + q[3]) * 0.25f;
    static SV2 Across(Lot l) => Geo.Norm(l.Corners[1] - l.Corners[0]);
    static SV2 Back(Lot l) => Geo.Norm(l.At(0.5f, 1) - l.At(0.5f, 0));

    static void Ground(MeshBuilder mb, SV2[] q, float g, Color c) => mb.GroundQuad(q[0], q[1], q[2], q[3], g, c);

    /// <summary>Flat-roofed block with window bands on every floor; returns its roof height.</summary>
    static float Block(MeshBuilder mb, SV2[] q, float g, int floors, Color wall, uint seed, float floorH = 3.4f, Color? roof = null, float spacing = 1.6f)
    {
        float top = g + floors * floorH;
        mb.Prism(q, g, top, wall, wall.Darkened(0.18f), roof ?? Pal.RoofFlat);
        BuildingView.Parapet(mb, q, top);
        var c = Mid(q);
        for (int f = 0; f < floors; f++)
            for (int side = 0; side < 4; side++)
                BuildingView.WindowBand(mb, q[side], q[(side + 1) % 4], c, g + f * floorH + 1.0f, 1.4f, spacing, seed + (uint)(f * 4 + side), 0.45f);
        return top;
    }

    static void Fence(MeshBuilder mb, SV2[] q, float g, Color col, float h = 1.4f, bool front = true)
    {
        for (int i = 0; i < 4; i++)
        {
            if (!front && i == 0) continue;
            BuildingView.Edge(mb, q[i], q[(i + 1) % 4], g, h, 0.12f, col);
        }
    }

    static void Sign(MeshBuilder mb, Lot l, float u, float g, Color face)
    {
        var p = l.At(u, 0.04f);
        mb.Box(p, Across(l), 1.6f, 0.15f, g + 0.4f, g + 1.6f, face, face);
        mb.Box(p, Across(l), 0.08f, 0.08f, g, g + 0.4f, Pal.StoneD, Pal.StoneD);
    }

    static void Bay(MeshBuilder mb, Lot l, float u0, float v0, float u1, float v1, float g)
    {
        Ground(mb, R(l, u0, v0, u1, v1), g + 0.02f, Pal.Asphalt);
        int n = Math.Max(1, (int)((u1 - u0) * SV2.Distance(l.Corners[0], l.Corners[1]) / 2.8f));
        for (int i = 0; i <= n; i++)
        {
            float u = u0 + (u1 - u0) * i / n;
            var a = l.At(u, v0 + 0.01f); var b = l.At(u, v0 + (v1 - v0) * 0.45f);
            mb.Box((a + b) * 0.5f, Geo.Norm(b - a), SV2.Distance(a, b) * 0.5f, 0.08f, g + 0.03f, g + 0.05f, Pal.Mark, Pal.Mark);
        }
    }

    void Draw(MeshBuilder mb, Lot l, Building b, float g)
    {
        uint seed = b.Seed;
        var all = R(l, 0, 0, 1, 1);
        switch (b.Service)
        {
            case ServiceType.PrimarySchool:
            {
                Ground(mb, all, g, Pal.Lawn);
                var main = R(l, 0.08f, 0.1f, 0.62f, 0.42f);
                Block(mb, main, g, 1, Pal.Brick.Lightened(0.06f), seed, 3.8f, Pal.Slate);
                Block(mb, R(l, 0.5f, 0.1f, 0.68f, 0.6f), g, 1, Pal.Brick, seed + 5, 3.8f, Pal.Slate);
                var yard = R(l, 0.08f, 0.62f, 0.92f, 0.94f);
                Ground(mb, yard, g + 0.02f, Pal.AsphaltL);
                // hopscotch and a painted circle
                for (int i = 0; i < 4; i++) Ground(mb, R(l, 0.2f + i * 0.04f, 0.72f, 0.23f + i * 0.04f, 0.76f), g + 0.04f, i % 2 == 0 ? Pal.Yellow : Pal.Mark);
                mb.Cylinder(l.At(0.7f, 0.78f), 3, g + 0.03f, g + 0.05f, Pal.Teal, Pal.Teal, 10);
                Fence(mb, yard, g, Pal.Navy, 1.6f);
                mb.Box(l.At(0.84f, 0.25f), Across(l), 2.2f, 1.4f, g, g + 2.4f, Pal.Mustard, Pal.Mustard.Darkened(0.2f)); // climbing frame
                Sign(mb, l, 0.85f, g, Pal.Teal);
                break;
            }
            case ServiceType.SecondarySchool:
            {
                Ground(mb, all, g, Pal.Lawn2);
                Block(mb, R(l, 0.05f, 0.08f, 0.6f, 0.36f), g, 2, Pal.Brick, seed, 3.6f);
                Block(mb, R(l, 0.6f, 0.08f, 0.8f, 0.3f), g, 1, Pal.Concrete, seed + 3, 6.5f, null, 4f); // sports hall
                Ground(mb, R(l, 0.05f, 0.4f, 0.45f, 0.6f), g + 0.02f, Pal.AsphaltL);
                // football pitch with lines and goals
                var pitch = R(l, 0.5f, 0.42f, 0.95f, 0.95f);
                Ground(mb, pitch, g + 0.02f, Pal.Grass);
                for (int i = 0; i < 4; i++) BuildingView.Edge(mb, pitch[i], pitch[(i + 1) % 4], g + 0.03f, 0.02f, 0.18f, Pal.Mark);
                BuildingView.Edge(mb, l.At(0.5f, 0.685f), l.At(0.95f, 0.685f), g + 0.03f, 0.02f, 0.18f, Pal.Mark);
                foreach (var v in new[] { 0.44f, 0.93f }) mb.Box(l.At(0.725f, v), Across(l), 2.4f, 0.12f, g, g + 2.2f, Pal.White, Pal.White);
                Bay(mb, l, 0.05f, 0.66f, 0.42f, 0.95f, g);
                Sign(mb, l, 0.9f, g, Pal.Navy);
                break;
            }
            case ServiceType.College:
            {
                Ground(mb, all, g, Pal.Pave);
                float top = Block(mb, R(l, 0.1f, 0.1f, 0.7f, 0.5f), g, 3, Pal.Concrete, seed, 3.5f, null, 1.1f);
                mb.Box(l.At(0.4f, 0.1f) - Back(l) * 0.4f, Across(l), 6f, 0.5f, g, top + 0.6f, Pal.Teal, Pal.Teal); // atrium fin
                Ground(mb, R(l, 0.72f, 0.1f, 0.95f, 0.5f), g + 0.02f, Pal.Lawn);
                Bay(mb, l, 0.08f, 0.58f, 0.95f, 0.95f, g);
                Sign(mb, l, 0.85f, g, Pal.Teal);
                break;
            }
            case ServiceType.GpSurgery:
            {
                Ground(mb, all, g, Pal.Lawn);
                var q = R(l, 0.08f, 0.15f, 0.6f, 0.6f);
                mb.GableHouse(q, g, 2 * 3.1f, 2.4f, Pal.Render, Pal.RenderD, Pal.Tile, Pal.TileD);
                BuildingView.WindowBand(mb, q[0], q[1], Mid(q), g + 1.0f, 1.3f, 2f, seed);
                BuildingView.WindowBand(mb, q[0], q[1], Mid(q), g + 4.1f, 1.3f, 2f, seed + 1);
                BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.5f, 2.3f, 1.8f, Pal.Glass);
                Cross(mb, l.At(0.34f, 0.15f) - Back(l) * 0.12f, Across(l), g + 4.6f, Pal.LeafL);
                Bay(mb, l, 0.64f, 0.08f, 0.95f, 0.95f, g);
                break;
            }
            case ServiceType.Hospital:
            {
                Ground(mb, all, g, Pal.Pave);
                float top = Block(mb, R(l, 0.08f, 0.12f, 0.62f, 0.5f), g, 5, Pal.Concrete, seed, 3.6f, null, 1.3f);
                Block(mb, R(l, 0.62f, 0.12f, 0.8f, 0.42f), g, 2, Pal.Stone, seed + 2, 3.6f);
                // A&E canopy in red, the blue hospital sign, a helipad on the roof
                mb.Box(l.At(0.71f, 0.08f), Across(l), 5f, 2f, g + 3.6f, g + 4.0f, Pal.Bus, Pal.Bus);
                mb.Box(l.At(0.35f, 0.12f) - Back(l) * 0.1f, Across(l), 5f, 0.1f, top - 2.2f, top - 0.6f, Pal.Navy, Pal.Navy);
                var pad = l.At(0.35f, 0.31f);
                mb.Cylinder(pad, 6, top, top + 0.15f, Pal.Asphalt, Pal.Asphalt, 12);
                mb.Box(pad, Across(l), 2.2f, 0.4f, top + 0.15f, top + 0.2f, Pal.Yellow, Pal.Yellow);
                mb.Box(pad + Across(l) * 2f, Back(l), 2f, 0.4f, top + 0.15f, top + 0.2f, Pal.Yellow, Pal.Yellow);
                mb.Box(pad - Across(l) * 2f, Back(l), 2f, 0.4f, top + 0.15f, top + 0.2f, Pal.Yellow, Pal.Yellow);
                Bay(mb, l, 0.08f, 0.6f, 0.95f, 0.95f, g);
                Ground(mb, R(l, 0.82f, 0.1f, 0.96f, 0.5f), g + 0.02f, Pal.Lawn);
                break;
            }
            case ServiceType.CareHome:
            {
                Ground(mb, all, g, Pal.Lawn);
                var q = R(l, 0.08f, 0.12f, 0.75f, 0.45f);
                mb.GableHouse(q, g, 2 * 3.0f, 2.8f, Pal.Buff, Pal.Buff.Darkened(0.15f), Pal.Slate, Pal.SlateD);
                BuildingView.WindowBand(mb, q[0], q[1], Mid(q), g + 1.0f, 1.3f, 2.4f, seed);
                BuildingView.WindowBand(mb, q[0], q[1], Mid(q), g + 4.0f, 1.3f, 2.4f, seed + 1);
                BuildingView.WindowBand(mb, q[2], q[3], Mid(q), g + 1.0f, 1.3f, 2.4f, seed + 2);
                mb.Prism(R(l, 0.3f, 0.45f, 0.55f, 0.55f), g, g + 2.6f, Pal.Glass, Pal.Glass.Darkened(0.1f), Pal.White); // conservatory
                Ground(mb, R(l, 0.15f, 0.62f, 0.85f, 0.9f), g + 0.02f, Pal.Path);
                for (int i = 0; i < 4; i++) mb.Box(l.At(0.25f + i * 0.17f, 0.76f), Across(l), 0.8f, 0.3f, g, g + 0.5f, Pal.Trunk, Pal.Trunk); // benches
                Ground(mb, R(l, 0.78f, 0.1f, 0.96f, 0.5f), g + 0.02f, Pal.AsphaltL);
                break;
            }
            case ServiceType.FireStation:
            {
                Ground(mb, all, g, Pal.PaveD);
                var q = R(l, 0.08f, 0.3f, 0.7f, 0.85f);
                Block(mb, q, g, 2, Pal.Brick, seed, 4.2f);
                for (int i = 0; i < 3; i++) BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.2f + i * 0.3f, 4f, 3.6f, Pal.Bus);
                Ground(mb, R(l, 0.08f, 0f, 0.7f, 0.3f), g + 0.02f, Pal.Asphalt);
                var tower = l.At(0.84f, 0.65f);
                mb.Box(tower, Across(l), 2.2f, 2.2f, g, g + 16, Pal.BrickD, Pal.RoofFlat); // drill tower
                BuildingView.WindowBand(mb, tower - Across(l) * 2.2f - Back(l) * 2.2f, tower + Across(l) * 2.2f - Back(l) * 2.2f, tower, g + 5, 1.5f, 2f, 1);
                BuildingView.WindowBand(mb, tower - Across(l) * 2.2f - Back(l) * 2.2f, tower + Across(l) * 2.2f - Back(l) * 2.2f, tower, g + 10, 1.5f, 2f, 2);
                break;
            }
            case ServiceType.PoliceStation:
            {
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.08f, 0.15f, 0.7f, 0.6f);
                Block(mb, q, g, 3, Pal.Stone, seed, 3.4f);
                BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.5f, 2.6f, 2f, Pal.Navy);
                var lamp = l.At(0.39f, 0.15f) - Back(l) * 0.8f;
                mb.Box(lamp, Across(l), 0.08f, 0.08f, g, g + 2.6f, Pal.Ink, Pal.Ink);
                mb.Box(lamp, Across(l), 0.35f, 0.35f, g + 2.6f, g + 3.3f, Pal.Siren, Pal.White); // the blue lamp
                Bay(mb, l, 0.08f, 0.66f, 0.95f, 0.95f, g);
                Fence(mb, R(l, 0.06f, 0.64f, 0.97f, 0.97f), g, Pal.Ink, 2.2f, false);
                break;
            }
            case ServiceType.AmbulanceStation:
            {
                Ground(mb, all, g, Pal.PaveD);
                var q = R(l, 0.1f, 0.35f, 0.75f, 0.85f);
                Block(mb, q, g, 1, Pal.Render, seed, 4.6f);
                for (int i = 0; i < 4; i++) BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.15f + i * 0.23f, 3.6f, 3f, i % 2 == 0 ? Pal.LeafL : Pal.Yellow);
                Ground(mb, R(l, 0.1f, 0f, 0.75f, 0.35f), g + 0.02f, Pal.Asphalt);
                break;
            }
            case ServiceType.FuneralDirector:
            {
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.08f, 0.08f, 0.92f, 0.6f);
                mb.GableHouse(q, g, 2 * 3.2f, 2.4f, Pal.StoneD, Pal.StoneD.Darkened(0.15f), Pal.Slate, Pal.SlateD);
                mb.Wall(q[0], q[1], g, g + 3.0f, Mid(q), Pal.Plum.Darkened(0.35f));
                BuildingView.WindowBand(mb, q[0], q[1], Mid(q), g + 0.6f, 1.8f, 3f, seed, 0.6f);
                Ground(mb, R(l, 0.08f, 0.66f, 0.92f, 0.95f), g + 0.02f, Pal.Asphalt);
                break;
            }
            case ServiceType.Cemetery:
            {
                Ground(mb, all, g, Pal.Grass);
                // central path, a small chapel, yews round the edge and rows of headstones filling up as plots are used
                Ground(mb, R(l, 0.47f, 0f, 0.53f, 0.95f), g + 0.02f, Pal.Path);
                Ground(mb, R(l, 0.05f, 0.47f, 0.95f, 0.53f), g + 0.02f, Pal.Path);
                var chapel = R(l, 0.38f, 0.04f, 0.62f, 0.2f);
                var rot = new[] { chapel[1], chapel[2], chapel[3], chapel[0] };
                mb.GableHouse(rot, g, 4.5f, 3.5f, Pal.Stone, Pal.StoneD, Pal.Slate, Pal.SlateD);
                var st = _city.Services.State(b);
                int stones = 60 + st.Plots;
                int perRow = 14, k = 0;
                for (int row = 0; row < 16 && k < stones; row++)
                    for (int col = 0; col < perRow && k < stones; col++, k++)
                    {
                        float u = 0.08f + col * 0.84f / perRow + (col >= perRow / 2 ? 0.06f : 0);
                        float v = 0.25f + row * 0.045f + (row >= 6 ? 0.05f : 0);
                        if (v > 0.93f) break;
                        uint h = (uint)(row * 31 + col) * 2654435761u;
                        var col2 = (h >> 7) % 4 == 0 ? Pal.Rock : Pal.Stone;
                        mb.Box(l.At(u, v), Across(l), 0.4f, 0.12f, g, g + 0.7f + (h >> 12) % 3 * 0.15f, col2, col2.Lightened(0.1f));
                    }
                foreach (var u in new[] { 0.03f, 0.97f })
                    for (int i = 0; i < 6; i++) mb.Cone(l.At(u, 0.1f + i * 0.16f), 1.4f, 0.2f, g, g + 6, Pal.ForestD, 6);
                Fence(mb, all, g, Pal.StoneD, 1.2f);
                break;
            }
            case ServiceType.Crematorium:
            {
                Ground(mb, all, g, Pal.Lawn);
                var q = R(l, 0.15f, 0.12f, 0.75f, 0.5f);
                mb.GableHouse(new[] { q[1], q[2], q[3], q[0] }, g, 5.5f, 3.8f, Pal.Buff, Pal.Buff.Darkened(0.15f), Pal.Slate, Pal.SlateD);
                mb.Cylinder(l.At(0.8f, 0.4f), 1.3f, g, g + 18, Pal.BrickD, Pal.Ink, 8);
                Ground(mb, R(l, 0.1f, 0.6f, 0.9f, 0.92f), g + 0.02f, Pal.Path);
                for (int i = 0; i < 5; i++) mb.Box(l.At(0.18f + i * 0.16f, 0.76f), Across(l), 1.2f, 1.2f, g, g + 0.5f, Pal.Rape, Pal.Plum); // rose beds
                break;
            }
            case ServiceType.GasPowerStation:
            {
                Ground(mb, all, g, Pal.AsphaltL);
                Block(mb, R(l, 0.08f, 0.1f, 0.55f, 0.5f), g, 1, Pal.Navy.Lightened(0.25f), seed, 12f, null, 5f);
                foreach (var u in new[] { 0.65f, 0.8f }) mb.Cone(l.At(u, 0.3f), 2.4f, 1.6f, g, g + 42, Pal.Concrete, 10);
                foreach (var u in new[] { 0.65f, 0.8f }) mb.Cylinder(l.At(u, 0.3f), 1.62f, g + 39, g + 42, Pal.Bus, Pal.Ink, 10);
                for (int i = 0; i < 3; i++) mb.Cylinder(l.At(0.2f + i * 0.22f, 0.75f), 4.5f, g, g + 7, Pal.Stone, Pal.RoofFlat, 12); // gas tanks
                Fence(mb, all, g, Pal.Ink, 2.2f);
                break;
            }
            case ServiceType.WindTurbine:
            {
                Ground(mb, R(l, 0.2f, 0.2f, 0.8f, 0.8f), g, Pal.Dirt);
                var c = l.At(0.5f, 0.5f);
                mb.Cone(c, 1.3f, 0.6f, g, g + 48, Pal.White, 8);
                mb.Box(c, Back(l), 2.2f, 0.9f, g + 47, g + 49.4f, Pal.White, Pal.White); // nacelle
                AddRotor(MeshBuilder.P(c - Back(l) * 2.4f, g + 48.2f), Back(l), seed);
                break;
            }
            case ServiceType.Substation:
            {
                Ground(mb, all, g, Pal.Rock);
                for (int i = 0; i < 3; i++)
                {
                    var p = l.At(0.25f + i * 0.25f, 0.5f);
                    mb.Box(p, Across(l), 1.6f, 1.2f, g, g + 2.6f, Pal.RoofFlat, Pal.Concrete);
                    mb.Box(p, Across(l), 0.15f, 0.15f, g + 2.6f, g + 5.5f, Pal.Concrete, Pal.Concrete);
                }
                BuildingView.Edge(mb, l.At(0.1f, 0.5f), l.At(0.9f, 0.5f), g + 5.3f, 0.15f, 0.1f, Pal.Ink);
                Fence(mb, R(l, 0.05f, 0.05f, 0.95f, 0.95f), g, Pal.Ink, 2.4f);
                break;
            }
            case ServiceType.WaterPumping:
            {
                Ground(mb, all, g, Pal.Lawn2);
                var q = R(l, 0.12f, 0.15f, 0.62f, 0.55f);
                mb.GableHouse(q, g, 8f, 4f, Pal.Brick, Pal.BrickD, Pal.Slate, Pal.SlateD);
                BuildingView.WindowBand(mb, q[0], q[1], Mid(q), g + 2.5f, 4f, 2.6f, seed, 1.2f);
                mb.Cylinder(l.At(0.75f, 0.3f), 1.2f, g, g + 24, Pal.BrickD, Pal.Ink, 8);
                mb.Cylinder(l.At(0.78f, 0.72f), 5, g, g + 3, Pal.Concrete, Pal.WaterL, 12);
                break;
            }
            case ServiceType.WaterTower:
            {
                Ground(mb, all, g, Pal.Lawn2);
                var c = l.At(0.5f, 0.5f);
                mb.Cylinder(c, 1.6f, g, g + 20, Pal.Concrete, Pal.Concrete, 8);
                mb.Cone(c, 2.5f, 6f, g + 19, g + 22, Pal.Concrete, 12);
                mb.Cylinder(c, 6f, g + 22, g + 27, Pal.Teal, Pal.RoofFlat, 12);
                break;
            }
            case ServiceType.SewageWorks:
            {
                Ground(mb, all, g, Pal.Lawn2);
                for (int i = 0; i < 2; i++)
                    for (int j = 0; j < 2; j++)
                    {
                        var c = l.At(0.25f + i * 0.33f, 0.3f + j * 0.4f);
                        mb.Cylinder(c, 9, g, g + 1.6f, Pal.Concrete, Pal.Mud, 14);
                        mb.Box(c, Across(l), 9f, 0.25f, g + 1.6f, g + 2.2f, Pal.Yellow, Pal.Yellow); // rotating bridge
                    }
                mb.Prism(R(l, 0.82f, 0.12f, 0.96f, 0.88f), g, g + 1.2f, Pal.Concrete, Pal.StoneD, Pal.WaterD);
                Fence(mb, all, g, Pal.Ink, 2f);
                break;
            }
            case ServiceType.WasteDepot:
            {
                Ground(mb, all, g, Pal.AsphaltL);
                var shed = R(l, 0.1f, 0.35f, 0.75f, 0.9f);
                mb.GableHouse(new[] { shed[1], shed[2], shed[3], shed[0] }, g, 8, 2, Pal.Teal.Darkened(0.15f), Pal.Teal.Darkened(0.3f), Pal.RoofFlat, Pal.RoofFlat.Darkened(0.15f));
                for (int i = 0; i < 3; i++) BuildingView.Door(mb, shed[0], shed[1], Mid(shed), g, 0.2f + i * 0.3f, 5.5f, 4.5f, Pal.PaveD);
                for (int i = 0; i < 4; i++) mb.Box(l.At(0.85f, 0.4f + i * 0.13f), Back(l), 1.8f, 1.1f, g, g + 1.4f, i % 2 == 0 ? Pal.Mustard : Pal.LeafL, Pal.Ink); // skips
                break;
            }
            case ServiceType.BusDepot:
            case ServiceType.TramDepot:
            {
                bool tram = b.Service == ServiceType.TramDepot;
                Ground(mb, all, g, Pal.AsphaltL);
                var shed = R(l, 0.08f, 0.42f, 0.92f, 0.95f);
                mb.GableHouse(new[] { shed[1], shed[2], shed[3], shed[0] }, g, 8.5f, 2.5f, tram ? Pal.BrickD : Pal.Concrete, (tram ? Pal.BrickD : Pal.Concrete).Darkened(0.2f), Pal.RoofFlat, Pal.RoofFlat.Darkened(0.15f));
                int doors = tram ? 3 : 4;
                for (int i = 0; i < doors; i++) BuildingView.Door(mb, shed[0], shed[1], Mid(shed), g, (i + 0.5f) / doors, 5.5f, 4.8f, Pal.PaveD);
                if (tram)
                    for (int i = 0; i < doors; i++)
                        foreach (var off in new[] { -0.72f, 0.72f })
                        {
                            float u = (0.08f + 0.84f * (i + 0.5f) / doors) + off / SV2.Distance(l.Corners[0], l.Corners[1]);
                            BuildingView.Edge(mb, l.At(u, 0.0f), l.At(u, 0.42f), g + 0.03f, 0.03f, 0.09f, Pal.Rock);
                        }
                // vehicles parked in the yard
                int parked = _city.Transit.Vehicles.Count(v => v.Depot == b.Id && v.State == Millbrook.Transport.VehState.Depot);
                int k = 0;
                for (int row = 0; row < 2 && k < parked; row++)
                    for (int i = 0; i < 6 && k < parked; i++, k++)
                    {
                        var p0 = l.At(0.12f + i * 0.14f, 0.12f + row * 0.15f);
                        var col = Pal.Lines[(k + (int)(seed % 8)) % Pal.Lines.Length];
                        mb.Box(p0, Back(l), tram ? 7f : 5.6f, 1.25f, g, g + 3f, col, Pal.White);
                    }
                Sign(mb, l, 0.92f, g, tram ? Pal.Teal : Pal.Bus);
                break;
            }
            case ServiceType.TaxiOffice:
            {
                Ground(mb, all, g, Pal.Asphalt);
                var q = R(l, 0.1f, 0.4f, 0.9f, 0.92f);
                Block(mb, q, g, 2, Pal.Render, seed, 3.2f);
                mb.Box(l.At(0.5f, 0.4f) - Back(l) * 0.15f, Across(l), 6f, 0.15f, g + 3.0f, g + 3.8f, Pal.Yellow, Pal.Yellow);
                int idle = _city.Taxis.Cabs.Count(c => c.Firm == b.Id && c.State == Millbrook.Transport.CabState.Idle && c.Rank < 0);
                for (int i = 0; i < Math.Min(idle, 6); i++)
                    mb.Box(l.At(0.15f + i * 0.14f, 0.18f), Back(l), 2.2f, 0.9f, g, g + 1.5f, i % 2 == 0 ? Pal.Ink : Pal.Cars[i % Pal.Cars.Length], Pal.Ink);
                break;
            }
            case ServiceType.CarPark:
            {
                Ground(mb, all, g, Pal.Asphalt);
                int perRow = Math.Max(1, (int)(SV2.Distance(l.Corners[0], l.Corners[1]) / 2.6f));
                for (int row = 0; row < 4; row++)
                {
                    float v0 = 0.08f + row * 0.23f;
                    for (int i = 0; i <= perRow; i++)
                    {
                        float u = 0.04f + 0.92f * i / perRow;
                        BuildingView.Edge(mb, l.At(u, v0), l.At(u, v0 + 0.1f), g + 0.03f, 0.02f, 0.1f, Pal.Mark);
                    }
                }
                Fence(mb, all, g, Pal.StoneD, 0.6f, false);
                mb.Box(l.At(0.06f, 0.05f), Across(l), 0.3f, 0.25f, g, g + 1.5f, Pal.Mustard, Pal.Ink); // pay and display
                break;
            }
            case ServiceType.MultiStoreyCarPark:
            {
                Ground(mb, all, g, Pal.Asphalt);
                var q = R(l, 0.05f, 0.05f, 0.95f, 0.95f);
                var info = ServiceInfo.Get(b.Service);
                for (int f = 0; f <= info.Floors; f++)
                {
                    float h = g + f * info.FloorHeight;
                    mb.Prism(q, h, h + 0.45f, Pal.Concrete, Pal.Concrete.Darkened(0.2f), f == info.Floors ? Pal.Asphalt : Pal.Concrete);
                }
                for (int i = 0; i < 4; i++) for (int j = 0; j < 3; j++)
                    mb.Box(l.At(0.07f + i * 0.286f, 0.07f + j * 0.43f), Across(l), 0.35f, 0.35f, g, g + info.Floors * info.FloorHeight, Pal.Concrete, Pal.Concrete);
                mb.Box(l.At(0.9f, 0.5f), Back(l), 6f, 2.2f, g, g + info.Floors * info.FloorHeight + 2.5f, Pal.Teal.Darkened(0.2f), Pal.RoofFlat); // stair tower
                Sign(mb, l, 0.15f, g, Pal.Navy);
                break;
            }
            case ServiceType.JobCentre:
            {
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.06f, 0.18f, 0.94f, 0.85f);
                Block(mb, q, g, 2, Pal.Render, seed, 3.4f, null, 1.3f);
                mb.Box(l.At(0.5f, 0.17f), Across(l), 6f, 0.25f, g + 3.0f, g + 4.0f, Pal.Teal, Pal.Teal); // fascia
                BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.5f, 3f, 2.4f, Pal.Teal);
                Sign(mb, l, 0.12f, g, Pal.Teal);
                break;
            }
            case ServiceType.Hostel:
            {
                Ground(mb, all, g, Pal.Lawn);
                var q = R(l, 0.08f, 0.12f, 0.92f, 0.62f);
                Block(mb, q, g, 3, Pal.Brick, seed, 3.0f, null, 1.2f);
                BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.3f, 1.6f, 2.2f, Pal.Navy);
                Ground(mb, R(l, 0.12f, 0.7f, 0.88f, 0.95f), g + 0.02f, Pal.Path);
                Fence(mb, R(l, 0.04f, 0.66f, 0.96f, 0.98f), g, Pal.Hedge, 1.2f, false);
                break;
            }
            case ServiceType.FoodBank:
            {
                // a church-hall style building run by volunteers
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.1f, 0.15f, 0.9f, 0.85f);
                mb.GableHouse(q, g, 3.6f, 2.4f, Pal.Buff, Pal.Buff.Darkened(0.18f), Pal.Slate, Pal.SlateD);
                BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.5f, 1.8f, 2.4f, Pal.Mustard);
                for (int i = 0; i < 3; i++) mb.Box(l.At(0.25f + i * 0.25f, 0.08f), Across(l), 0.5f, 0.45f, g, g + 0.8f, Pal.Mustard, Pal.Mustard); // crates
                break;
            }
            case ServiceType.MagistratesCourt:
            case ServiceType.CrownCourt:
            {
                bool crown = b.Service == ServiceType.CrownCourt;
                Ground(mb, all, g, Pal.PaveD);
                var q = R(l, 0.1f, 0.22f, 0.9f, 0.88f);
                float top = Block(mb, q, g, crown ? 3 : 2, Pal.Stone, seed, 4.0f, null, 2.2f);
                // steps and a portico of columns
                mb.Prism(R(l, 0.3f, 0.12f, 0.7f, 0.22f), g, g + 0.8f, Pal.StoneD, Pal.StoneD, Pal.Stone);
                int cols = crown ? 6 : 4;
                for (int i = 0; i < cols; i++)
                    mb.Box(l.At(0.32f + i * 0.36f / (cols - 1), 0.17f), Across(l), 0.35f, 0.35f, g + 0.8f, g + (crown ? 9 : 6.5f), Pal.Render, Pal.Render);
                mb.Prism(R(l, 0.28f, 0.12f, 0.72f, 0.24f), g + (crown ? 9 : 6.5f), g + (crown ? 10.2f : 7.5f), Pal.Stone, Pal.StoneD, Pal.Stone);
                if (crown) mb.Box(Mid(q), Across(l), 3.2f, 3.2f, top, top + 4.5f, Pal.Teal.Darkened(0.2f), Pal.Teal); // copper dome
                break;
            }
            case ServiceType.Prison:
            {
                // high perimeter wall, cell blocks, an exercise yard and watchtowers
                Ground(mb, all, g, Pal.Dirt);
                var yard = R(l, 0.05f, 0.05f, 0.95f, 0.95f);
                Ground(mb, R(l, 0.08f, 0.08f, 0.92f, 0.92f), g + 0.02f, Pal.Concrete);
                for (int i = 0; i < 4; i++) BuildingView.Edge(mb, yard[i], yard[(i + 1) % 4], g, 6f, 0.6f, Pal.StoneD);
                foreach (var (u0, v0, u1, v1) in new[] { (0.12f, 0.15f, 0.42f, 0.32f), (0.12f, 0.42f, 0.42f, 0.59f), (0.12f, 0.69f, 0.42f, 0.86f), (0.55f, 0.15f, 0.88f, 0.4f) })
                    Block(mb, R(l, u0, v0, u1, v1), g, 3, Pal.Brick, seed + (uint)(u0 * 100 + v0 * 10), 3.2f, null, 0.9f);
                Ground(mb, R(l, 0.55f, 0.5f, 0.88f, 0.86f), g + 0.04f, Pal.Asphalt);
                foreach (var c in yard)
                {
                    var t = c + (Mid(yard) - c) * 0.03f;
                    mb.Box(t, Across(l), 1.6f, 1.6f, g, g + 9, Pal.StoneD, Pal.RoofFlat);
                    mb.Box(t, Across(l), 2.0f, 2.0f, g + 9, g + 10.5f, Pal.Glass, Pal.RoofFlat);
                }
                break;
            }
            case ServiceType.ProbationOffice:
            {
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.1f, 0.2f, 0.9f, 0.85f);
                Block(mb, q, g, 2, Pal.Buff, seed, 3.2f, null, 1.4f);
                BuildingView.Door(mb, q[0], q[1], Mid(q), g, 0.5f, 1.6f, 2.2f, Pal.Plum);
                Sign(mb, l, 0.15f, g, Pal.Plum);
                break;
            }
            case ServiceType.CctvCamera:
            {
                var p = l.At(0.5f, 0.3f);
                mb.Box(p, Across(l), 0.12f, 0.12f, g, g + 6, Pal.Ink, Pal.Ink);
                mb.Box(p - Back(l) * 0.4f, Across(l), 0.25f, 0.45f, g + 5.6f, g + 6.0f, Pal.White, Pal.White);
                break;
            }
            default:
                Block(mb, b.Footprint, g, Math.Max(1, ServiceInfo.Get(b.Service).Floors), Pal.Concrete, seed);
                break;
        }
    }

    static void Cross(MeshBuilder mb, SV2 p, SV2 across, float h, Color col)
    {
        mb.Box(p, across, 0.9f, 0.08f, h - 0.3f, h + 0.3f, col, col);
        mb.Box(p, across, 0.3f, 0.08f, h - 0.9f, h + 0.9f, col, col);
    }

    static void Scorch(MeshBuilder mb, Building b, float g)
    {
        var c = b.Centre;
        mb.GroundPoly(b.Footprint, g + 0.08f, Pal.Ink);
        if (b.Damage > 0.5f) mb.Box(c, new SV2(1, 0), 3, 3, g, g + 3, Pal.Ink, Pal.Ink);
    }

    void AddRotor(Vector3 hub, SV2 facing, uint seed)
    {
        var mb = new MeshBuilder();
        // three blades in the XY plane of the rotor node; the node faces along 'facing'
        for (int i = 0; i < 3; i++)
        {
            float a = Mathf.Tau * i / 3;
            var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
            var n = new Vector3(-d.Y, d.X, 0);
            var root = d * 0.8f; var tip = d * 19f;
            var w0 = n * 0.9f; var w1 = n * 0.25f;
            var z = new Vector3(0, 0, 0.15f);
            mb.Quad(root - w0 + z, tip - w1 + z, tip + w1 + z, root + w0 + z, Pal.White);
            mb.Quad(root + w0 - z, tip + w1 - z, tip - w1 - z, root - w0 - z, Pal.White.Darkened(0.12f));
        }
        var node = new Node3D { Position = hub, Rotation = new Vector3(0, Mathf.Atan2(facing.X, facing.Y), 0) };
        node.AddChild(new MeshInstance3D { Mesh = mb.Commit(), MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        AddChild(node);
        _rotors.Add((node, seed % 100 / 16f));
    }

    // ---------------------------------------------------------------- dynamic: fires and bin bags

    void BuildDynamic()
    {
        var mb = new MeshBuilder();
        var zm = _city.Zones;
        // flames on buildings with a fire still burning
        foreach (var inc in _city.Emergency.Active)
        {
            if (inc.Type != IncidentType.Fire || inc.Done) continue;
            var b = zm.Buildings[inc.Building];
            if (!b.Alive) continue;
            float g = b.Ground + 0.06f;
            float roof = g + Math.Max(1, b.Floors) * 3.0f + 1;
            var fp = b.Footprint;
            for (int i = 0; i < 7; i++)
            {
                uint h = (uint)(inc.Id * 97 + i * 31);
                var p = SV2.Lerp(SV2.Lerp(fp[0], fp[1], (h % 100) / 100f), SV2.Lerp(fp[3], fp[2], (h % 100) / 100f), ((h >> 8) % 100) / 100f);
                float flick = 0.6f + 0.4f * Mathf.Sin((float)_t * 9 + i * 1.7f);
                float tall = (2.5f + (h >> 4) % 3) * flick * (0.5f + inc.Building % 3 * 0.1f + Math.Min(1, b.Damage * 3));
                mb.Box(p, new SV2(1, 0), 0.9f, 0.9f, roof - 1, roof - 1 + tall, Pal.Bus, Pal.Mustard);
                mb.Box(p, new SV2(0.7f, 0.7f), 0.5f, 0.5f, roof - 1 + tall * 0.4f, roof - 1 + tall * 1.25f, Pal.Yellow, Pal.Lit);
                // smoke above
                mb.Box(p + new SV2(1.5f, -1.5f) * (1 + i % 3), new SV2(1, 0), 1.2f, 1.2f, roof + tall + i * 1.6f, roof + tall + i * 1.6f + 1.8f, Pal.Rock.Darkened(0.3f), Pal.Rock);
            }
        }
        // bin bags piling up outside homes that missed their collection
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.Waste < 6 || b.State != BuildState.Built) continue;
            var lot = zm.Lots[b.Lot];
            int bags = Math.Min(8, (int)(b.Waste / 6));
            var across = Across(lot);
            for (int i = 0; i < bags; i++)
            {
                var p = lot.At(0.12f + (i % 4) * 0.05f, 0.05f) + across * 0.2f * (i / 4);
                mb.Box(p, across, 0.35f, 0.35f, lot.Ground, lot.Ground + 0.55f + (i / 4) * 0.4f, Pal.Ink, Pal.Ink.Lightened(0.15f));
            }
        }
        _dynamic.Mesh = mb.Commit(_dynamic.Mesh as ArrayMesh);
    }
}
