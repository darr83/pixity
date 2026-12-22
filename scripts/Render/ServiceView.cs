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
        var mi = new MeshInstance3D { MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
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
        // the football ground grows as stands are added; crowds fill it on match days and events
        s = s * 13 + _city.Football.StandLevel * 3 + (CrowdAt(_city.Football.Stadium) > 0 ? 1 : 0);
        foreach (var e in _city.Events.Calendar) if (e.State == Millbrook.Leisure.EventState.On) s = s * 17 + e.Venue;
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

    /// <summary>Flat-roofed block with framed windows on every floor; returns its roof height.</summary>
    static float Block(MeshBuilder mb, SV2[] q, float g, int floors, Color wall, uint seed, float floorH = 3.4f, Color? roof = null, float spacing = 1.6f,
        Civic.Gap gap = Civic.Gap.Centre) => Civic.Block(mb, q, g, floors, wall, seed, floorH, roof, spacing, Kit.Win.Modern, null, gap);

    static void Fence(MeshBuilder mb, SV2[] q, float g, Color col, float h = 1.4f, bool front = true)
    {
        for (int i = 0; i < 4; i++)
        {
            if (!front && i == 0) continue;
            Railing(mb, q[i], q[(i + 1) % 4], g, h, col);
        }
    }

    /// <summary>One side of a fence. Low walls and hedges are solid; anything else is posts and rails you can see through.</summary>
    static void Railing(MeshBuilder mb, SV2 a, SV2 b, float g, float h, Color col)
    {
        if (h < 0.8f || col == Pal.Hedge) { BuildingView.Edge(mb, a, b, g, h, 0.12f, col); return; }
        float len = SV2.Distance(a, b); int bays = Mathf.Max(1, Mathf.RoundToInt(len / 2.6f));
        var d = Geo.Norm(b - a);
        foreach (float at in new[] { 0.12f, 0.55f, 0.94f }) mb.Box((a + b) * 0.5f, d, len * 0.5f, 0.03f, g + h * at - 0.035f, g + h * at + 0.035f, col, col.Lightened(0.08f));
        for (int i = 0; i <= bays; i++) mb.Box(a + (b - a) * (i / (float)bays), d, 0.05f, 0.05f, g, g + h, col, col.Lightened(0.12f));
    }

    static readonly Color Panel = new(new Color("22355c"), Pal.GlassA);

    /// <summary>A thin square bar between two points in the air.</summary>
    static void Strut(MeshBuilder mb, SV2 a, float ha, SV2 b, float hb, float r, Color c)
    {
        var p = MeshBuilder.P(a, ha); var q = MeshBuilder.P(b, hb);
        var d = (q - p).Normalized();
        var s = (Mathf.Abs(d.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(d).Normalized() * r; var t = d.Cross(s).Normalized() * r;
        Vector3[] k = { s + t, t - s, -s - t, s - t };
        for (int i = 0; i < 4; i++)
        {
            var u = k[i]; var v = k[(i + 1) % 4];
            if ((v - u).Cross(d).Dot(u + v) > 0) mb.Quad(p + u, p + v, q + v, q + u, c); else mb.Quad(p + v, p + u, q + u, q + v, c);
        }
    }

    static void Sign(MeshBuilder mb, Lot l, float u, float g, Color face) => Civic.Sign(mb, l.At(u, 0.04f), Across(l), g, face);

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
                Fence(mb, yard, g, new Color("2f6b4f"), 1.6f);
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
                Civic.Gabled(mb, q, g, 2 * 3.1f, 2.4f, Pal.Render, Pal.Tile, seed);
                Civic.Door(mb, q, g, 0.5f, 2.3f, 1.8f, Pal.Glass);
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
                Civic.Gabled(mb, q, g, 2 * 3.0f, 2.8f, Pal.Buff, Pal.Slate, seed);
                mb.Prism(R(l, 0.3f, 0.45f, 0.55f, 0.55f), g, g + 2.6f, Civic.Glass, Civic.Glass, Kit.White); // conservatory
                Ground(mb, R(l, 0.15f, 0.62f, 0.85f, 0.9f), g + 0.02f, Pal.Path);
                for (int i = 0; i < 4; i++) Models.Place(mb, "props", "prop_bench", l.At(0.25f + i * 0.17f, 0.76f), g, Across(l)); // benches
                Ground(mb, R(l, 0.78f, 0.1f, 0.96f, 0.5f), g + 0.02f, Pal.AsphaltL);
                break;
            }
            case ServiceType.FireStation:
            {
                Ground(mb, all, g, Pal.PaveD);
                var q = R(l, 0.08f, 0.3f, 0.7f, 0.85f);
                Block(mb, q, g, 2, Pal.Brick, seed, 4.2f, null, 1.6f, Civic.Gap.All);
                for (int i = 0; i < 3; i++) Civic.Door(mb, q, g, 0.2f + i * 0.3f, 4f, 3.6f, Pal.Bus);
                Civic.K(mb, q, g).OnWall(0, 0, Civic.K(mb, q, g).W, 4.5f, 5.3f, 0.04f, Pal.Bus);   // red fascia band
                Ground(mb, R(l, 0.08f, 0f, 0.7f, 0.3f), g + 0.02f, Pal.Asphalt);
                var tower = l.At(0.84f, 0.65f);
                {
                    // the drill tower: open window holes on each floor for ladder drills
                    var tk = new Kit(mb).At(tower - Across(l) * 2.2f - Back(l) * 2.2f, Across(l), g);
                    tk.W = tk.D = 4.4f;
                    tk.Box(0, 0, 0, 4.4f, 4.4f, 16, Pal.BrickD);
                    tk.FlatRoof(0, 0, 4.4f, 4.4f, 16, Pal.RoofFlat, Kit.Coping, 0.6f);
                    for (int f = 1; f < 5; f++) for (int sd = 0; sd < 4; sd++) tk.OnWall(sd, 1.4f, 3.0f, f * 3.2f, f * 3.2f + 1.8f, 0.03f, Pal.Ink);
                }
                break;
            }
            case ServiceType.PoliceStation:
            {
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.08f, 0.15f, 0.7f, 0.6f);
                Block(mb, q, g, 3, Pal.Stone, seed, 3.4f);
                Civic.Door(mb, q, g, 0.5f, 2.6f, 2f, Pal.Navy);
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
                Block(mb, q, g, 1, Pal.Render, seed, 4.6f, null, 1.6f, Civic.Gap.All);
                for (int i = 0; i < 4; i++) Civic.Door(mb, q, g, 0.15f + i * 0.23f, 3.6f, 3f, i % 2 == 0 ? Pal.LeafL : Pal.Yellow);
                Ground(mb, R(l, 0.1f, 0f, 0.75f, 0.35f), g + 0.02f, Pal.Asphalt);
                break;
            }
            case ServiceType.FuneralDirector:
            {
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.08f, 0.08f, 0.92f, 0.6f);
                Civic.Gabled(mb, q, g, 2 * 3.2f, 2.4f, Pal.StoneD, Pal.Slate, seed);
                mb.Wall(q[0], q[1], g, g + 3.0f, Mid(q), Pal.Plum.Darkened(0.35f));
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
                Civic.Gabled(mb, rot, g, 4.5f, 3.5f, Pal.Stone, Pal.Slate, seed);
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
                    for (int i = 0; i < 6; i++) Models.Place(mb, "trees", "tree_conifer", l.At(u, 0.1f + i * 0.16f), g, Back(l), 0.8f);
                Fence(mb, all, g, Pal.StoneD, 1.2f);
                break;
            }
            case ServiceType.Crematorium:
            {
                Ground(mb, all, g, Pal.Lawn);
                var q = R(l, 0.15f, 0.12f, 0.75f, 0.5f);
                Civic.Gabled(mb, new[] { q[1], q[2], q[3], q[0] }, g, 5.5f, 3.8f, Pal.Buff, Pal.Slate, seed);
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
            case ServiceType.CommunitySchool:
            {
                Ground(mb, all, g, Pal.Lawn2);
                Block(mb, R(l, 0.06f, 0.1f, 0.56f, 0.32f), g, 2, Pal.Brick, seed, 3.6f);
                Civic.Gabled(mb, R(l, 0.6f, 0.1f, 0.92f, 0.4f), g, 6f, 2.6f, Pal.Buff, Pal.Slate, seed + 3);   // the hall
                Ground(mb, R(l, 0.06f, 0.36f, 0.56f, 0.54f), g + 0.02f, Pal.AsphaltL);
                // a games court with its lines, a small field and the staff car park
                var court = R(l, 0.1f, 0.38f, 0.4f, 0.52f);
                for (int i = 0; i < 4; i++) BuildingView.Edge(mb, court[i], court[(i + 1) % 4], g + 0.03f, 0.02f, 0.12f, Pal.Mark);
                BuildingView.Edge(mb, l.At(0.25f, 0.38f), l.At(0.25f, 0.52f), g + 0.03f, 0.02f, 0.12f, Pal.Mark);
                var field = R(l, 0.08f, 0.6f, 0.62f, 0.95f);
                Ground(mb, field, g + 0.02f, Pal.Grass);
                for (int i = 0; i < 4; i++) BuildingView.Edge(mb, field[i], field[(i + 1) % 4], g + 0.03f, 0.02f, 0.18f, Pal.Mark);
                foreach (var u in new[] { 0.09f, 0.61f }) mb.Box(l.At(u, 0.775f), Back(l), 1.8f, 0.1f, g, g + 2.1f, Pal.White, Pal.White);
                Bay(mb, l, 0.68f, 0.5f, 0.95f, 0.92f, g);
                Fence(mb, R(l, 0.01f, 0.01f, 0.99f, 0.99f), g, new Color("2f6b4f"), 1.7f, front: false);
                Sign(mb, l, 0.58f, g, Pal.Plum);
                break;
            }
            case ServiceType.GridConnection:
            {
                Ground(mb, all, g, Pal.Rock);
                // a lattice pylon with three arms, and the transformers it feeds
                var at = l.At(0.3f, 0.55f); var x = Across(l); var y = Back(l);
                var steel = new Color("aab0b6");
                for (int i = 0; i < 4; i++)
                {
                    float sx = i % 2 == 0 ? -1 : 1, sy = i < 2 ? -1 : 1;
                    for (int k = 0; k < 6; k++)
                    {
                        float w0 = 2.8f * (1 - k / 6.6f), w1 = 2.8f * (1 - (k + 1) / 6.6f), z0 = k * 4.6f, z1 = z0 + 4.6f;
                        Strut(mb, at + x * sx * w0 + y * sy * w0, g + z0, at + x * sx * w1 + y * sy * w1, g + z1, 0.13f, steel);
                        Strut(mb, at + x * sx * w0 + y * sy * w0, g + z0, at + x * -sx * w1 + y * sy * w1, g + z1, 0.07f, steel);
                        Strut(mb, at + x * sx * w0 + y * sy * w0, g + z0, at + x * sx * w1 + y * -sy * w1, g + z1, 0.07f, steel);
                    }
                }
                foreach (var (z, arm) in new[] { (17f, 5.4f), (21.5f, 6.6f), (26f, 4.4f) })
                {
                    Strut(mb, at - x * arm, g + z, at + x * arm, g + z, 0.16f, steel);
                    foreach (var sgn in new[] { -1f, 1f }) mb.Box(at + x * sgn * (arm - 0.3f), x, 0.14f, 0.14f, g + z - 1.9f, g + z - 0.1f, Pal.Teal.Lightened(0.3f), Pal.White);
                }
                for (int i = 0; i < 2; i++)
                {
                    var p = l.At(0.68f, 0.3f + i * 0.38f);
                    mb.Box(p, x, 2.4f, 1.6f, g, g + 3.2f, new Color("7f8c8a"), Pal.Concrete);
                    for (int f = 0; f < 5; f++) mb.Box(p + x * (-1.8f + f * 0.9f), x, 0.12f, 1.9f, g + 0.4f, g + 2.8f, new Color("6c7977"), new Color("6c7977"));
                    for (int f = 0; f < 3; f++) mb.Cylinder(p + x * (-1.4f + f * 1.4f), 0.2f, g + 3.2f, g + 4.9f, new Color("8a4b3a"), Pal.White, 6);
                }
                Block(mb, R(l, 0.8f, 0.62f, 0.95f, 0.88f), g, 1, Pal.Brick, seed, 3f);
                Fence(mb, R(l, 0.03f, 0.03f, 0.97f, 0.97f), g, Pal.Ink, 2.4f);
                break;
            }
            case ServiceType.SolarFarm:
            {
                Ground(mb, all, g, Pal.Lawn2);
                // rows of tilted panels, grazed underneath
                var x = Across(l); var y = Back(l);
                float w = SV2.Distance(l.Corners[0], l.Corners[1]), d = l.Depth;
                int rows = Math.Max(2, (int)((d - 12) / 5.2f));
                for (int r = 0; r < rows; r++)
                {
                    float v = 9 + r * 5.2f;
                    for (float u = 5; u + 7.6f < w - 4; u += 8.2f)
                    {
                        var p = l.Corners[0] + x * u + y * v;
                        Vector3 A(float du, float dv, float h) { var q = p + x * du + y * dv; return new Vector3(q.X, g + h, q.Y); }
                        mb.Quad(A(0, 0, 0.7f), A(7.6f, 0, 0.7f), A(7.6f, 2.7f, 2.2f), A(0, 2.7f, 2.2f), Panel);
                        mb.Quad(A(0, 0, 0.7f), A(0, 2.7f, 2.2f), A(7.6f, 2.7f, 2.2f), A(7.6f, 0, 0.7f), Panel);
                        for (int k = 0; k <= 4; k++) mb.Quad(A(k * 1.9f - 0.04f, 0, 0.73f), A(k * 1.9f + 0.04f, 0, 0.73f), A(k * 1.9f + 0.04f, 2.7f, 2.23f), A(k * 1.9f - 0.04f, 2.7f, 2.23f), Pal.Concrete);
                        foreach (var k in new[] { 1.2f, 6.4f }) mb.Box(p + x * k + y * 2.0f, x, 0.08f, 0.08f, g, g + 1.8f, Pal.Concrete, Pal.Concrete);
                    }
                }
                mb.Box(l.At(0.93f, 0.06f), x, 1.8f, 1.2f, g, g + 2.5f, new Color("6f8f7a"), Pal.Concrete);   // the inverter
                Fence(mb, R(l, 0.01f, 0.01f, 0.99f, 0.99f), g, new Color("5b6a60"), 1.9f);
                break;
            }
            case ServiceType.SmallSewage:
            {
                Ground(mb, all, g, Pal.Lawn2);
                mb.Cylinder(l.At(0.24f, 0.28f), 5, g, g + 1.4f, Pal.Concrete, Pal.Mud, 16);
                mb.Box(l.At(0.24f, 0.28f), Across(l), 5f, 0.2f, g + 1.4f, g + 1.9f, Pal.Yellow, Pal.Yellow);
                Civic.Gabled(mb, R(l, 0.68f, 0.1f, 0.92f, 0.36f), g, 2.8f, 1.8f, Pal.Brick, Pal.Slate, seed);
                // three reed beds, each lower and cleaner than the last
                for (int i = 0; i < 3; i++)
                {
                    float u0 = 0.07f + i * 0.3f;
                    var bed = R(l, u0, 0.52f, u0 + 0.26f, 0.94f);
                    mb.Prism(bed, g, g + 0.55f, Pal.Path, Pal.Path, i == 2 ? Pal.WaterL : Pal.WaterD);
                    var dice = new Kit.Dice(seed + (uint)i * 77);
                    for (int k = 0; k < 46 - i * 12; k++)
                    {
                        var p = l.At(u0 + 0.02f + dice.F() * 0.22f, 0.55f + dice.F() * 0.36f);
                        mb.Box(p, Across(l), 0.32f, 0.32f, g + 0.5f, g + 1.4f + dice.F() * 0.8f, new Color("7f9a4c"), new Color("a9a05a"));
                    }
                }
                Fence(mb, all, g, new Color("5b6a60"), 1.5f);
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
                Civic.Gabled(mb, q, g, 8f, 4f, Pal.Brick, Pal.Slate, seed);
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
                Civic.Shed(mb, shed, g, 8, 2, Pal.Teal.Darkened(0.15f), Pal.RoofFlat, seed);
                for (int i = 0; i < 3; i++) Civic.Door(mb, shed, g, 0.2f + i * 0.3f, 5.5f, 4.5f, Pal.PaveD);
                for (int i = 0; i < 4; i++) mb.Box(l.At(0.85f, 0.4f + i * 0.13f), Back(l), 1.8f, 1.1f, g, g + 1.4f, i % 2 == 0 ? Pal.Mustard : Pal.LeafL, Pal.Ink); // skips
                break;
            }
            case ServiceType.BusDepot:
            case ServiceType.TramDepot:
            {
                bool tram = b.Service == ServiceType.TramDepot;
                Ground(mb, all, g, Pal.AsphaltL);
                var shed = R(l, 0.08f, 0.42f, 0.92f, 0.95f);
                Civic.Shed(mb, shed, g, 8.5f, 2.5f, tram ? Pal.BrickD : new Color("8c9aa0"), Pal.RoofFlat, seed);
                int doors = tram ? 3 : 4;
                for (int i = 0; i < doors; i++) Civic.Door(mb, shed, g, (i + 0.5f) / doors, 5.5f, 4.8f, Pal.PaveD);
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
                        Models.Place(mb, "vehicles", tram ? "veh_tram" : (k % 3 == 2 ? "veh_dd" : "veh_bus"), p0 + Back(l) * (tram ? 7.2f : 5.7f), g, Back(l), 1f, col);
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
                    Models.Place(mb, "vehicles", i % 2 == 0 ? "veh_blackcab" : "veh_minicab", l.At(0.15f + i * 0.14f, 0.18f) + Back(l) * 2.3f, g, Back(l), 1f, i % 2 == 0 ? new Color(0.12f, 0.12f, 0.14f) : Pal.Cars[i % Pal.Cars.Length]);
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
                Civic.Door(mb, q, g, 0.5f, 3f, 2.4f, Pal.Teal);
                Sign(mb, l, 0.12f, g, Pal.Teal);
                break;
            }
            case ServiceType.Hostel:
            {
                Ground(mb, all, g, Pal.Lawn);
                var q = R(l, 0.08f, 0.12f, 0.92f, 0.62f);
                Block(mb, q, g, 3, Pal.Brick, seed, 3.0f, null, 1.2f);
                Civic.Door(mb, q, g, 0.3f, 1.6f, 2.2f, Pal.Navy);
                Ground(mb, R(l, 0.12f, 0.7f, 0.88f, 0.95f), g + 0.02f, Pal.Path);
                Fence(mb, R(l, 0.04f, 0.66f, 0.96f, 0.98f), g, Pal.Hedge, 1.2f, false);
                break;
            }
            case ServiceType.FoodBank:
            {
                // a church-hall style building run by volunteers
                Ground(mb, all, g, Pal.Pave);
                var q = R(l, 0.1f, 0.15f, 0.9f, 0.85f);
                Civic.Gabled(mb, q, g, 3.6f, 2.4f, Pal.Buff, Pal.Slate, seed);
                Civic.Door(mb, q, g, 0.5f, 1.8f, 2.4f, Pal.Mustard);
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
                Civic.Door(mb, q, g, 0.5f, 1.6f, 2.2f, Pal.Plum);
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
            case ServiceType.Park:
            {
                Ground(mb, all, g, Pal.Lawn);
                // crossing paths, a pond, a bandstand, flower beds and trees round the edge
                var a = l.At(0.02f, 0.02f); var c2 = l.At(0.98f, 0.98f); var bq = l.At(0.98f, 0.02f); var d2 = l.At(0.02f, 0.98f);
                PathLine(mb, a, c2, g, 2.4f); PathLine(mb, bq, d2, g, 2.4f);
                PathLine(mb, l.At(0.5f, 0), l.At(0.5f, 1), g, 2.0f);
                mb.Cylinder(l.At(0.25f, 0.62f), 9, g + 0.02f, g + 0.04f, Pal.Water, Pal.Water, 14);
                mb.Cylinder(l.At(0.25f, 0.62f), 9.8f, g + 0.01f, g + 0.03f, Pal.Path, Pal.Path, 14);
                var bs = l.At(0.5f, 0.5f);
                mb.Cylinder(bs, 4.2f, g, g + 0.6f, Pal.Stone, Pal.Stone, 8);
                for (int i = 0; i < 8; i++) { float an = Mathf.Tau * i / 8; mb.Cylinder(bs + 3.8f * new SV2(Mathf.Cos(an), Mathf.Sin(an)), 0.14f, g + 0.6f, g + 3.6f, Pal.White, Pal.White, 5); }
                mb.Cone(bs, 4.8f, 0.3f, g + 3.6f, g + 5.4f, Pal.Teal.Darkened(0.15f), 8);
                foreach (var (u, v) in new[] { (0.75f, 0.3f), (0.75f, 0.72f) })
                {
                    mb.Cylinder(l.At(u, v), 3.2f, g + 0.02f, g + 0.25f, Pal.DirtD, new Color("d0505f"), 10);
                    mb.Cylinder(l.At(u, v), 1.6f, g + 0.25f, g + 0.4f, new Color("e8c34a"), new Color("e8c34a"), 8);
                }
                for (int i = 0; i < 18; i++)
                {
                    uint h = seed * 2654435761u + (uint)i * 40503u;
                    float t = i / 18f;
                    var p = t < 0.25f ? l.At(0.04f + t * 3.7f, 0.05f) : t < 0.5f ? l.At(0.96f, 0.05f + (t - 0.25f) * 3.6f) : t < 0.75f ? l.At(0.96f - (t - 0.5f) * 3.7f, 0.95f) : l.At(0.04f, 0.95f - (t - 0.75f) * 3.6f);
                    Models.Place(mb, "trees", (h >> 5) % 3 == 0 ? "tree_round" : (h >> 5) % 3 == 1 ? "tree_broad" : "tree_birch", p, g, Back(l), 0.8f + (h >> 9) % 5 * 0.08f);
                }
                foreach (var (u, v) in new[] { (0.42f, 0.42f), (0.58f, 0.58f), (0.42f, 0.58f), (0.58f, 0.42f) }) Models.Place(mb, "props", "prop_bench", l.At(u, v), g, Back(l));
                Fence(mb, all, g, new Color("2b2e33"), 1.1f);
                break;
            }
            case ServiceType.PlayingFields:
            {
                Ground(mb, all, g, Pal.Grass);
                // two pitches side by side, goalposts, a pavilion and a gravel car park by the road
                for (int k2 = 0; k2 < 2; k2++)
                {
                    float u0 = 0.04f + k2 * 0.49f, u1 = u0 + 0.43f;
                    var pq = R(l, u0, 0.24f, u1, 0.96f);
                    Stripes(mb, l, u0, 0.24f, u1, 0.96f, g, Pal.Grass, 8);
                    PitchLines(mb, l, u0, 0.24f, u1, 0.96f, g);
                }
                var pav = R(l, 0.06f, 0.02f, 0.3f, 0.16f);
                Civic.Gabled(mb, pav, g, 3.0f, 2.2f, Pal.Render, Pal.Tile, seed, Kit.Win.Casement, Kit.White);
                mb.Box(l.At(0.18f, 0.175f), Across(l), 0.12f * SV2.Distance(l.Corners[0], l.Corners[1]), 0.6f, g + 2.8f, g + 3.0f, Pal.White, Pal.White); // verandah
                Ground(mb, R(l, 0.36f, 0.02f, 0.94f, 0.18f), g + 0.02f, Pal.Drive);
                break;
            }
            case ServiceType.LeisureCentre:
            {
                Ground(mb, all, g, Pal.Pave);
                // the sports hall and pool: a tall glazed block with a curved-looking roof band, car park in front
                var hall = R(l, 0.06f, 0.42f, 0.94f, 0.96f);
                float top = Block(mb, hall, g, 2, Pal.Teal.Lightened(0.35f), seed, 4.6f, Pal.RoofFlat, 2.2f, Civic.Gap.None);
                mb.Prism(R(l, 0.06f, 0.42f, 0.94f, 0.47f), g + 0.5f, top - 0.6f, Civic.Glass, Civic.Glass, Civic.Glass);
                var foyer = R(l, 0.32f, 0.3f, 0.68f, 0.43f);
                Block(mb, foyer, g, 1, Pal.Teal, seed + 3, 4.2f, Pal.RoofFlat, 1.4f, Civic.Gap.Centre);
                Civic.Door(mb, foyer, g, 0.5f, 2.4f, 2.0f, Pal.Teal.Darkened(0.3f));
                Bay(mb, l, 0.04f, 0.03f, 0.96f, 0.26f, g);
                Sign(mb, l, 0.12f, g, Pal.Teal);
                break;
            }
            case ServiceType.Stadium:
                Stadium(mb, l, b, g, seed);
                break;
            case ServiceType.MarketSquare:
            {
                Ground(mb, all, g, Pal.PaveD);
                // setts, a market cross in the middle and rows of striped stalls
                for (int i = 1; i < 6; i++) BuildingView.Edge(mb, l.At(i / 6f, 0.02f), l.At(i / 6f, 0.98f), g + 0.02f, 0.01f, 0.08f, Pal.Pave);
                var mc = l.At(0.5f, 0.5f);
                mb.Cylinder(mc, 2.2f, g, g + 0.7f, Pal.StoneD, Pal.Stone, 8);
                mb.Box(mc, Across(l), 0.4f, 0.4f, g + 0.7f, g + 6.5f, Pal.Stone, Pal.Stone);
                Cross(mb, mc, Across(l), g + 7.2f, Pal.Stone);
                var stripe = new[] { new Color("d9443a"), new Color("2c5ea8"), new Color("4f9a72"), new Color("e0b23a") };
                for (int row = 0; row < 2; row++)
                    for (int i = 0; i < 5; i++)
                    {
                        float u = 0.12f + i * 0.19f, v = row == 0 ? 0.22f : 0.8f;
                        var p = l.At(u, v);
                        var col = stripe[(i + row * 2 + (int)(seed % 4)) % 4];
                        mb.Box(p, Across(l), 1.6f, 1.1f, g, g + 0.9f, Pal.Trunk, Pal.Pave);          // the trestle
                        mb.Box(p, Across(l), 1.8f, 1.4f, g + 2.2f, g + 2.45f, col, col.Lightened(0.35f)); // the awning
                        foreach (var dx in new[] { -1.6f, 1.6f }) mb.Box(p + Across(l) * dx, Across(l), 0.05f, 0.05f, g, g + 2.2f, Pal.Ink, Pal.Ink);
                    }
                for (int i = 0; i < 4; i++) Models.Place(mb, "props", "prop_streetlight", l.At(0.04f + i * 0.31f, 0.04f), g, Back(l));
                break;
            }
            case ServiceType.Museum:
            {
                Ground(mb, all, g, Pal.Lawn);
                // a Victorian stone hall: plinth, columns and a pediment over the entrance, steps down to the street
                var q = R(l, 0.12f, 0.24f, 0.88f, 0.86f);
                float top = Block(mb, q, g + 1.0f, 2, Pal.Stone, seed, 4.6f, Pal.Slate, 2.4f, Civic.Gap.Centre);
                mb.Prism(R(l, 0.1f, 0.22f, 0.9f, 0.88f), g, g + 1.0f, Pal.StoneD, Pal.StoneD, Pal.StoneD);
                for (int i = 0; i < 4; i++) mb.Prism(R(l, 0.36f - i * 0.0f, 0.2f - i * 0.03f, 0.64f, 0.23f - i * 0.03f), g, g + 0.25f * (4 - i), Pal.Stone, Pal.Stone, Pal.Stone);
                var porch = R(l, 0.36f, 0.12f, 0.64f, 0.24f);
                for (int i = 0; i < 6; i++) mb.Cylinder(l.At(0.37f + i * 0.052f, 0.14f), 0.45f, g + 1.0f, top - 1.0f, Pal.White, Pal.White, 8);
                mb.Prism(porch, top - 1.0f, top - 0.2f, Pal.Stone, Pal.Stone, Pal.Stone);
                var k = Civic.K(mb, porch, top - 0.2f);
                k.Roof(0, k.W, 0, k.D, 0, 2.2f, Kit.End.Gable, Kit.End.Gable, Pal.Stone, Pal.Stone, 0.1f);
                Sign(mb, l, 0.1f, g, Pal.Plum);
                break;
            }
            case ServiceType.Hotel:
            {
                Ground(mb, all, g, Pal.Pave);
                var info = ServiceInfo.Get(b.Service);
                var q = R(l, 0.06f, 0.12f, 0.94f, 0.72f);
                var wall = (seed % 3) switch { 0 => Pal.Render, 1 => Pal.Brick, _ => Pal.Buff };
                float top = Block(mb, q, g, info.Floors, wall, seed, 3.1f, Pal.RoofFlat, 1.3f, Civic.Gap.Centre);
                mb.Prism(R(l, 0.06f, 0.12f, 0.94f, 0.15f), top, top + 1.4f, Pal.Navy, Pal.Navy, Pal.Navy);    // name band on the parapet
                Civic.Door(mb, q, g, 0.5f, 2.4f, 1.8f, Pal.Navy);
                mb.Box(l.At(0.5f, 0.08f), Across(l), 3.5f, 1.4f, g + 2.8f, g + 3.1f, Pal.Navy, Pal.Navy);         // canopy
                Ground(mb, R(l, 0.06f, 0.76f, 0.94f, 0.97f), g + 0.02f, Pal.Asphalt);
                foreach (var u in new[] { 0.1f, 0.9f }) Models.Place(mb, "trees", "tree_conifer", l.At(u, 0.06f), g, Back(l), 0.5f);
                break;
            }
            case ServiceType.VisitorCentre:
            {
                Ground(mb, all, g, Pal.Lawn);
                var q = R(l, 0.1f, 0.1f, 0.6f, 0.45f);
                Civic.Gabled(mb, q, g, 3.4f, 2.8f, Pal.Stone, Pal.Slate, seed, Kit.Win.Casement, Kit.White);
                Civic.Door(mb, q, g, 0.5f, 2.2f, 1.6f, Pal.Teal);
                Sign(mb, l, 0.8f, g, Pal.Navy);
                // coach bays round the back
                Ground(mb, R(l, 0.05f, 0.55f, 0.95f, 0.95f), g + 0.02f, Pal.Asphalt);
                for (int i = 0; i <= 3; i++) BuildingView.Edge(mb, l.At(0.08f + i * 0.28f, 0.6f), l.At(0.08f + i * 0.28f, 0.9f), g + 0.03f, 0.02f, 0.12f, Pal.Yellow);
                Models.Place(mb, "props", "prop_bench", l.At(0.75f, 0.3f), g, Back(l));
                break;
            }
            default:
                Block(mb, b.Footprint, g, Math.Max(1, ServiceInfo.Get(b.Service).Floors), Pal.Concrete, seed);
                break;
        }
    }

    static void PathLine(MeshBuilder mb, SV2 a, SV2 b, float g, float w) =>
        mb.Box((a + b) * 0.5f, Geo.Norm(b - a), SV2.Distance(a, b) * 0.5f, w * 0.5f, g + 0.02f, g + 0.03f, Pal.Path, Pal.Path);

    /// <summary>Mown stripes across part of a lot.</summary>
    static void Stripes(MeshBuilder mb, Lot l, float u0, float v0, float u1, float v1, float g, Color grass, int n)
    {
        for (int i = 0; i < n; i++)
        {
            float a = v0 + (v1 - v0) * i / n, b2 = v0 + (v1 - v0) * (i + 1) / n;
            Ground(mb, R(l, u0, a, u1, b2), g + 0.015f, i % 2 == 0 ? grass : grass.Lightened(0.07f));
        }
    }

    /// <summary>White lines of a football pitch (touchlines, halfway line, centre circle, boxes) and the goals.</summary>
    static void PitchLines(MeshBuilder mb, Lot l, float u0, float v0, float u1, float v1, float g, float goalH = 2.44f)
    {
        float h = g + 0.03f, w = 0.12f;
        void Line(float ua, float va, float ub, float vb) => BuildingView.Edge(mb, l.At(ua, va), l.At(ub, vb), h, 0.01f, w, Pal.Mark);
        Line(u0, v0, u1, v0); Line(u1, v0, u1, v1); Line(u1, v1, u0, v1); Line(u0, v1, u0, v0);
        float vm = (v0 + v1) / 2, um = (u0 + u1) / 2, du = u1 - u0, dv = v1 - v0;
        Line(u0, vm, u1, vm);
        var c = l.At(um, vm);
        float r = SV2.Distance(l.At(u0, vm), l.At(u1, vm)) * 0.13f;
        for (int i = 0; i < 16; i++)
        {
            float a0 = Mathf.Tau * i / 16, a1 = Mathf.Tau * (i + 1) / 16;
            BuildingView.Edge(mb, c + r * new SV2(Mathf.Cos(a0), Mathf.Sin(a0)), c + r * new SV2(Mathf.Cos(a1), Mathf.Sin(a1)), h, 0.01f, w, Pal.Mark);
        }
        foreach (var (ve, dir) in new[] { (v0, 1f), (v1, -1f) })
        {
            float vb = ve + dir * dv * 0.16f;
            Line(um - du * 0.3f, ve, um - du * 0.3f, vb); Line(um + du * 0.3f, ve, um + du * 0.3f, vb); Line(um - du * 0.3f, vb, um + du * 0.3f, vb);
            // goal: two posts and a crossbar
            var gl = l.At(um - du * 0.06f, ve); var gr = l.At(um + du * 0.06f, ve);
            mb.Box(gl, Across(l), 0.07f, 0.07f, g, g + goalH, Pal.White, Pal.White);
            mb.Box(gr, Across(l), 0.07f, 0.07f, g, g + goalH, Pal.White, Pal.White);
            mb.Box((gl + gr) * 0.5f, Geo.Norm(gr - gl), SV2.Distance(gl, gr) * 0.5f, 0.07f, g + goalH - 0.12f, g + goalH, Pal.White, Pal.White);
        }
    }

    static readonly Color Claret = new("7a2333"), Sky = new("8ec3e6");

    /// <summary>
    /// Millbrook Town's ground: a striped pitch, a main stand with a roof, and more stands round the other sides
    /// as the club adds them (Football.StandLevel), floodlight pylons at the corners, and a crowd on match days.
    /// </summary>
    void Stadium(MeshBuilder mb, Lot l, Building b, float g, uint seed)
    {
        var f = _city.Football;
        int lvl = f.Stadium == b.Id ? f.StandLevel : 0;
        Ground(mb, R(l, 0, 0, 1, 1), g, Pal.Asphalt);
        Ground(mb, R(l, 0.13f, 0.17f, 0.87f, 0.83f), g + 0.01f, Pal.Grass);
        Stripes(mb, l, 0.17f, 0.22f, 0.83f, 0.78f, g, Pal.Grass, 12);
        PitchLines(mb, l, 0.17f, 0.22f, 0.83f, 0.78f, g);
        int crowd = CrowdAt(b.Id);
        var cap = Math.Max(1, f.Capacity);
        float full = Math.Clamp(crowd / (float)cap, 0, 1);
        // sides: 0 back (main stand), 1 left end, 2 right end, 3 front (by the road)
        var sides = new (float u0, float v0, float u1, float v1, int inward)[]
        {
            (0.12f, 0.84f, 0.88f, 0.99f, 0), (0.01f, 0.16f, 0.12f, 0.84f, 1), (0.88f, 0.16f, 0.99f, 0.84f, 2), (0.12f, 0.03f, 0.88f, 0.16f, 3),
        };
        for (int s = 0; s < 4; s++)
        {
            bool built = s == 0 || s <= lvl || (s == 3 && lvl >= 3);
            if (s == 3 && lvl < 3) { // a low terrace along the road until the last end is built
                StandSteps(mb, l, sides[s], g, 3, 0.9f, Pal.Concrete, full * 0.6f, seed + 9); continue; }
            if (!built) { Ground(mb, R(l, sides[s].u0, sides[s].v0, sides[s].u1, sides[s].v1), g + 0.02f, Pal.GrassD); continue; }   // a grass bank where a stand will go
            int rows = 5 + Math.Min(lvl, 3) * 2 + (s == 0 ? 2 : 0) + (lvl >= 4 ? 4 : 0);
            float top = StandSteps(mb, l, sides[s], g, rows, 0.75f, s % 2 == 0 ? Claret : Sky.Darkened(0.2f), full, seed + (uint)s);
            // the roof: a thin slab held up at the back
            var (u0, v0, u1, v1, _) = sides[s];
            var rq = R(l, u0, v0, u1, v1);
            mb.Prism(rq, top + 3.2f, top + 3.6f, Pal.White, Pal.White, Pal.RoofFlat);
            var back = s switch { 0 => (l.At(u0, v1), l.At(u1, v1)), 1 => (l.At(u0, v0), l.At(u0, v1)), 2 => (l.At(u1, v0), l.At(u1, v1)), _ => (l.At(u0, v0), l.At(u1, v0)) };
            for (int i = 0; i <= 6; i++) mb.Box(SV2.Lerp(back.Item1, back.Item2, i / 6f), Across(l), 0.2f, 0.2f, g, top + 3.4f, Pal.White, Pal.White);
            mb.Wall(back.Item1, back.Item2, g, top + 3.2f, l.At(0.5f, 0.5f), s % 2 == 0 ? Claret.Darkened(0.2f) : Pal.Concrete);
        }
        // floodlights: lattice pylons with a bank of lamps (glow at night)
        foreach (var (u, v) in new[] { (0.06f, 0.1f), (0.94f, 0.1f), (0.06f, 0.92f), (0.94f, 0.92f) })
        {
            var p = l.At(u, v);
            float ht = 24 + lvl * 4;
            mb.Cone(p, 0.7f, 0.35f, g, g + ht, Pal.RoofFlat, 4);
            var toward = Geo.Norm(l.At(0.5f, 0.5f) - p);
            mb.Box(p + toward * 0.6f, new SV2(-toward.Y, toward.X), 2.2f, 0.25f, g + ht, g + ht + 2.2f, new Color(1f, 0.95f, 0.8f, 0.3f), new Color(1f, 0.95f, 0.8f, 0.3f));
        }
        // the club crest board by the road
        Sign(mb, l, 0.5f, g, Claret);
    }

    /// <summary>Stepped rows of seats rising away from the pitch; a share of them show fans. Returns the top height.</summary>
    static float StandSteps(MeshBuilder mb, Lot l, (float u0, float v0, float u1, float v1, int inward) s, float g, int rows, float rise, Color seat, float full, uint seed)
    {
        var (u0, v0, u1, v1, side) = s;
        for (int r = 0; r < rows; r++)
        {
            float t0 = r / (float)rows, t1 = (r + 1) / (float)rows;
            SV2[] q = side switch
            {
                0 => R(l, u0, v0 + (v1 - v0) * t0, u1, v1),
                3 => R(l, u0, v0, u1, v1 - (v1 - v0) * t0),
                1 => R(l, u0, v0, u1 - (u1 - u0) * t0, v1),
                _ => R(l, u0 + (u1 - u0) * t0, v0, u1, v1),
            };
            float h = g + (r + 1) * rise;
            uint hsh = (seed + (uint)r * 977u) * 2654435761u;
            bool fans = ((hsh >> 11) % 100) < full * 100;
            var col = fans ? (r % 3 == 0 ? new Color("2a2c30") : r % 3 == 1 ? Claret.Lightened(0.15f) : new Color("c9cdd2")) : r % 2 == 0 ? seat : seat.Darkened(0.12f);
            mb.Prism(q, g, h, Pal.Concrete.Darkened(0.1f), Pal.Concrete.Darkened(0.2f), col);
        }
        return g + rows * rise;
    }

    /// <summary>People at a venue right now: fans at a home game, or the crowd at an event that's on.</summary>
    int CrowdAt(int building)
    {
        if (building < 0) return 0;
        int n = 0;
        var f = _city.Football;
        double hour = _city.Clock.TimeOfDay / 3600.0;
        int day = _city.Clock.Day;
        if (f.Active && f.Stadium == building)
            foreach (var fx in f.Fixtures)
                if (fx.Day == day && fx.Home == f.Us && hour >= fx.Hour - 0.75 && hour <= fx.Hour + 2) n += fx.Attendance > 0 ? fx.Attendance : f.ExpectedCrowd(fx);
        foreach (var e in _city.Events.Calendar)
            if (e.State == Millbrook.Leisure.EventState.On && e.Venue == building) n += Math.Max(e.Attended, e.Expected);
        return n;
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
        node.AddChild(new MeshInstance3D { Mesh = mb.Commit(), MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On });
        AddChild(node);
        _rotors.Add((node, seed % 100 / 16f));
    }

    // ---------------------------------------------------------------- dynamic: fires and bin bags

    static readonly Color BinBag = new(0.13f, 0.14f, 0.16f, 0.9f);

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
                // flames glow at night (vertex alpha below 0.5), with smoke drifting downwind
                var flame = new Color(0.95f, 0.42f, 0.12f, 0.3f); var core = new Color(1f, 0.82f, 0.3f, 0.3f);
                mb.Cone(p, 0.9f, 0.05f, roof - 1, roof - 1 + tall, flame, 6);
                mb.Cone(p, 0.5f, 0.05f, roof - 1, roof - 1 + tall * 0.7f, core, 6);
                var smoke = new Color(0.36f, 0.37f, 0.39f).Lerp(new Color(0.62f, 0.63f, 0.65f), i / 7f);
                float sz = 0.9f + i * 0.25f;
                mb.Cylinder(p + new SV2(1.2f, -1.2f) * (1 + i * 0.7f), sz, roof + tall + i * 1.4f, roof + tall + i * 1.4f + sz * 1.3f, smoke, smoke.Lightened(0.08f), 8);
            }
        }
        // the match: two teams and a ball on the pitch while a home game is on
        var fb = _city.Football;
        if (fb.Ground is { } ground && CrowdAt(ground.Id) > 0)
        {
            var lot = zm.Lots[ground.Lot];
            float g = lot.Ground + 0.06f;
            float t = (float)(_city.Clock.Seconds / 6.0);
            var ball = new SV2(0.5f + 0.22f * Mathf.Sin(t * 0.7f) * Mathf.Cos(t * 0.23f), 0.5f + 0.18f * Mathf.Sin(t * 0.41f + 1));
            for (int i = 0; i < 22; i++)
            {
                bool home = i < 11;
                uint h = (uint)(i * 2654435761u);
                float bu = 0.2f + 0.6f * ((h >> 3) % 100) / 100f, bv = 0.25f + 0.5f * ((h >> 11) % 100) / 100f;
                if (i % 11 == 0) { bu = 0.5f; bv = home ? 0.26f : 0.74f; }            // the keepers stay home
                // players drift towards the ball a little and jog about their spot
                var spot = new SV2(bu, bv);
                var at = SV2.Lerp(spot, ball, i % 11 == 0 ? 0.05f : 0.3f) + 0.015f * new SV2(Mathf.Sin(t * 2.3f + i), Mathf.Cos(t * 1.9f + i * 1.3f));
                var p = lot.At(at.X, at.Y);
                var kit = home ? (i % 11 == 0 ? Pal.Mustard : Claret) : (i % 11 == 0 ? Pal.Teal : Pal.White);
                mb.Box(p, Across(lot), 0.25f, 0.18f, g, g + 1.0f, home ? Pal.White : Pal.Navy, kit);  // shorts
                mb.Box(p, Across(lot), 0.28f, 0.2f, g + 1.0f, g + 1.55f, kit, kit);                  // shirt
                mb.Box(p, Across(lot), 0.13f, 0.13f, g + 1.55f, g + 1.85f, new Color("e0b9a0"), new Color("4a3628"));
            }
            mb.Cylinder(lot.At(ball.X, ball.Y), 0.25f, g, g + 0.45f, Pal.White, Pal.White, 6);
        }
        // events: a crowd on the venue (one figure for about every 12 people), with a stage, a bonfire or stalls
        foreach (var e in _city.Events.Calendar)
        {
            if (e.State != Millbrook.Leisure.EventState.On || e.Venue < 0) continue;
            var vb = zm.Buildings[e.Venue];
            if (!vb.Alive || !vb.IsService || vb.Service == ServiceType.Stadium && e.Type != Millbrook.Leisure.EventType.Concert) continue;
            var lot = zm.Lots[vb.Lot];
            float g = lot.Ground + 0.06f;
            var t = e.Type;
            var focus = new SV2(0.5f, 0.62f);
            if (t is Millbrook.Leisure.EventType.MusicFestival or Millbrook.Leisure.EventType.Concert)
            {
                var st = R(lot, 0.35f, 0.82f, 0.65f, 0.95f);
                mb.Prism(st, g, g + 1.4f, Pal.Ink, Pal.Ink, Pal.Asphalt);
                mb.Box(lot.At(0.5f, 0.95f), Across(lot), 0.15f * SV2.Distance(lot.Corners[0], lot.Corners[1]), 0.3f, g, g + 6, Pal.Ink, Pal.Ink);
                foreach (var u in new[] { 0.37f, 0.63f }) mb.Box(lot.At(u, 0.9f), Across(lot), 0.6f, 0.6f, g + 1.4f, g + 4.5f, Pal.Ink, new Color(1f, 0.4f, 0.7f, 0.3f));
                focus = new SV2(0.5f, 0.7f);
            }
            else if (t == Millbrook.Leisure.EventType.BonfireNight)
            {
                var bp = lot.At(0.5f, 0.6f);
                mb.Cone(bp, 4.5f, 0.3f, g, g + 4, Pal.Trunk, 8);
                float fl = 0.7f + 0.3f * Mathf.Sin((float)_t * 7);
                mb.Cone(bp, 3.2f, 0.1f, g + 1, g + 1 + 6 * fl, new Color(0.95f, 0.42f, 0.12f, 0.3f), 7);
            }
            else if (t is Millbrook.Leisure.EventType.SummerFair or Millbrook.Leisure.EventType.ChristmasLights)
            {
                for (int i = 0; i < 6; i++)
                {
                    var p = lot.At(0.15f + i * 0.14f, 0.3f);
                    var col = i % 2 == 0 ? new Color("d9443a") : Pal.White;
                    mb.Box(p, Across(lot), 1.6f, 1.6f, g, g + 2.2f, Pal.White, col);
                    mb.Cone(p, 1.9f, 0.1f, g + 2.2f, g + 3.4f, col, 4);
                }
            }
            int n = Math.Clamp(Math.Max(e.Attended, e.Expected / 2) / 12, 10, 380);
            float tt = (float)_t;
            for (int i = 0; i < n; i++)
            {
                uint h = (uint)(e.Id * 7919 + i) * 2654435761u;
                // gathered round the focus: closer in, thicker
                float ang = ((h >> 4) % 1000) / 1000f * Mathf.Tau, rad = MathF.Sqrt(((h >> 14) % 1000) / 1000f) * 0.4f;
                var uv = focus + new SV2(MathF.Cos(ang) * rad, MathF.Sin(ang) * rad * 0.8f - 0.12f);
                uv = SV2.Clamp(uv, new SV2(0.06f, 0.08f), new SV2(0.94f, 0.92f));
                if (vb.Service == ServiceType.Park && SV2.Distance(lot.At(uv.X, uv.Y), lot.At(0.25f, 0.62f)) < 11) continue;   // not in the pond
                var p = lot.At(uv.X, uv.Y) + 0.25f * new SV2(Mathf.Sin(tt * 1.3f + i), Mathf.Cos(tt * 1.1f + i * 0.7f));
                var coat = Pal.Cars[(h >> 20) % (uint)Pal.Cars.Length];
                mb.Box(p, Across(lot), 0.22f, 0.16f, g, g + 1.3f, coat.Darkened(0.3f), coat);
                mb.Box(p, Across(lot), 0.12f, 0.12f, g + 1.3f, g + 1.6f, new Color("e0b9a0"), new Color("4a3628"));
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
                float z = lot.Ground + (i / 4) * 0.45f;
                mb.Cone(p, 0.34f, 0.14f, z, z + 0.55f, BinBag, 6);
                mb.Cone(p, 0.12f, 0.03f, z + 0.55f, z + 0.72f, BinBag, 4);   // the tied neck
            }
        }
        _dynamic.Mesh = mb.Commit(_dynamic.Mesh as ArrayMesh);
    }
}
