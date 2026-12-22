using Godot;
using Millbrook.Core;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>
/// The building kit, a C# port of the Blender kit used for the mock-ups (art/blender/millbrook_kit.py).
/// It draws in a building's own frame: x runs along the street from the front-left corner, y runs back from
/// the front wall, z is height above the ground. Every part is a few flat quads so whole towns stay light.
/// </summary>
public sealed class Kit
{
    public readonly MeshBuilder Mb;
    public SV2 O, X, Y;      // origin (front-left corner) and the along/back directions in world space
    public float G;          // ground height
    public float W, D;       // footprint width (along x) and depth (along y)

    public Kit(MeshBuilder mb) { Mb = mb; }

    /// <summary>Sets the frame from a footprint: front-left, front-right, back-right, back-left.</summary>
    public Kit On(SV2[] fp, float ground)
    {
        O = fp[0]; G = ground;
        var ax = fp[1] - fp[0]; var ay = fp[3] - fp[0];
        W = ax.Length(); D = ay.Length();
        X = ax / W;
        // keep the back direction square to the front, pointing the way the lot goes back
        Y = new SV2(-X.Y, X.X);
        if (SV2.Dot(Y, ay) < 0) Y = -Y;
        return this;
    }

    /// <summary>A frame at any point and direction (+x = along, +y = back).</summary>
    public Kit At(SV2 origin, SV2 along, float ground)
    {
        O = origin; X = Geo.Norm(along); Y = new SV2(-X.Y, X.X); G = ground; W = D = 0;
        return this;
    }

    public SV2 P2(float x, float y) => O + X * x + Y * y;
    public Vector3 P(float x, float y, float z) { var p = P2(x, y); return new Vector3(p.X, G + z, p.Y); }
    Vector3 Dir(float x, float y, float z) { var p = X * x + Y * y; return new Vector3(p.X, z, p.Y); }

    // ---------------------------------------------------------------- primitives

    /// <summary>Box from (x0,y0,z0) to (x1,y1,z1) in the frame: four sides and a top.</summary>
    public void Box(float x0, float y0, float z0, float x1, float y1, float z1, Color c)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        Mb.Box(P2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f), X, (x1 - x0) * 0.5f, (y1 - y0) * 0.5f, G + z0, G + z1, c, c);
    }

    /// <summary>A flat polygon facing 'outward' (any winding).</summary>
    public void Face(Color c, Vector3 outward, params Vector3[] p)
    {
        var n = (p[1] - p[0]).Cross(p[2] - p[0]);
        bool flip = n.Dot(outward) < 0;
        for (int i = 1; i < p.Length - 1; i++)
        {
            if (flip) Mb.Tri(p[0], p[i + 1], p[i], c);
            else Mb.Tri(p[0], p[i], p[i + 1], c);
        }
    }

    /// <summary>A rectangle on a wall. side: 0 front (y = 0), 1 right (x = W), 2 back (y = D), 3 left (x = 0).
    /// u is the frame's x on the front and back walls and its y on the side walls; out lifts it off the wall.
    /// wallAt moves the wall (a wing, a porch).</summary>
    public void OnWall(int side, float u0, float u1, float z0, float z1, float out_, Color c, float wallAt = float.NaN)
    {
        Vector3 a, b, n;
        switch (side)
        {
            case 0: { float y = (float.IsNaN(wallAt) ? 0 : wallAt) - out_; a = P(u0, y, 0); b = P(u1, y, 0); n = Dir(0, -1, 0); break; }
            case 1: { float x = (float.IsNaN(wallAt) ? W : wallAt) + out_; a = P(x, u0, 0); b = P(x, u1, 0); n = Dir(1, 0, 0); break; }
            case 2: { float y = (float.IsNaN(wallAt) ? D : wallAt) + out_; a = P(u0, y, 0); b = P(u1, y, 0); n = Dir(0, 1, 0); break; }
            default: { float x = (float.IsNaN(wallAt) ? 0 : wallAt) - out_; a = P(x, u0, 0); b = P(x, u1, 0); n = Dir(-1, 0, 0); break; }
        }
        var up0 = new Vector3(0, z0, 0); var up1 = new Vector3(0, z1, 0);
        Face(c, n, a + up0, b + up0, b + up1, a + up1);
    }

    /// <summary>Box sticking out of a wall (sills, canopies, bays): u along the wall, depth outward.</summary>
    public void OutBox(int side, float u0, float u1, float z0, float z1, float depth, Color c, float wallAt = float.NaN, float from = 0)
    {
        switch (side)
        {
            case 0: { float y = float.IsNaN(wallAt) ? 0 : wallAt; Box(u0, y - from - depth, z0, u1, y - from, z1, c); break; }
            case 1: { float x = float.IsNaN(wallAt) ? W : wallAt; Box(x + from, u0, z0, x + from + depth, u1, z1, c); break; }
            case 2: { float y = float.IsNaN(wallAt) ? D : wallAt; Box(u0, y + from, z0, u1, y + from + depth, z1, c); break; }
            default: { float x = float.IsNaN(wallAt) ? 0 : wallAt; Box(x - from - depth, u0, z0, x - from, u1, z1, c); break; }
        }
    }

    // ---------------------------------------------------------------- facade parts

    public enum Win : byte { Sash, Casement, Georgian, Modern, Shop }

    /// <summary>A window: frame, glass, glazing bars and a sill. Lit windows glow at night.</summary>
    public void Window(int side, float u, float z, float w, float h, Win style, Color frame, bool lit, Color? sill = null, float wallAt = float.NaN)
    {
        float fr = 0.09f;
        OnWall(side, u - w / 2 - fr, u + w / 2 + fr, z - fr, z + h + fr, 0.03f, frame, wallAt);
        var glass = lit ? new Color(Pal.Glass.R, Pal.Glass.G, Pal.Glass.B, 0.2f) : Pal.Glass;
        OnWall(side, u - w / 2, u + w / 2, z, z + h, 0.05f, glass, wallAt);
        const float o = 0.06f, t = 0.035f;
        switch (style)
        {
            case Win.Sash:
                OnWall(side, u - w / 2, u + w / 2, z + h * 0.5f - t, z + h * 0.5f + t, o, frame, wallAt);
                OnWall(side, u - t / 2, u + t / 2, z, z + h, o, frame, wallAt);
                break;
            case Win.Casement:
                OnWall(side, u - t, u + t, z, z + h, o, frame, wallAt);
                OnWall(side, u - w / 2, u + w / 2, z + h * 0.72f - t / 2, z + h * 0.72f + t / 2, o, frame, wallAt);
                break;
            case Win.Georgian:
                for (int k = 1; k < 3; k++)
                {
                    float uu = u - w / 2 + w * k / 3, zz = z + h * k / 3;
                    OnWall(side, uu - t / 2, uu + t / 2, z, z + h, o, frame, wallAt);
                    OnWall(side, u - w / 2, u + w / 2, zz - t / 2, zz + t / 2, o, frame, wallAt);
                }
                break;
            case Win.Modern:
                OnWall(side, u - w / 6 - t, u - w / 6 + t, z, z + h, o, frame, wallAt);
                break;
        }
        if (sill.HasValue) OutBox(side, u - w / 2 - 0.18f, u + w / 2 + 0.18f, z - fr - 0.08f, z - fr, 0.16f, sill.Value, wallAt);
    }

    public enum DoorStyle : byte { Panel, Fanlight, Slot, Glazed }

    public void Door(int side, float u, Color colour, Color frame, DoorStyle style = DoorStyle.Panel, float w = 1.0f, float h = 2.1f, float wallAt = float.NaN, bool step = true)
    {
        OnWall(side, u - w / 2 - 0.1f, u + w / 2 + 0.1f, 0, h + 0.1f, 0.03f, frame, wallAt);
        OnWall(side, u - w / 2, u + w / 2, 0, h, 0.05f, colour, wallAt);
        switch (style)
        {
            case DoorStyle.Panel: OnWall(side, u - w * 0.28f, u + w * 0.28f, h * 0.62f, h * 0.9f, 0.06f, Pal.Glass, wallAt); break;
            case DoorStyle.Slot: OnWall(side, u + w * 0.2f, u + w * 0.34f, 0.25f, h - 0.25f, 0.06f, Pal.Glass, wallAt); break;
            case DoorStyle.Glazed: OnWall(side, u - w * 0.4f, u + w * 0.4f, 0.1f, h - 0.1f, 0.06f, Pal.Glass, wallAt); break;
            case DoorStyle.Fanlight:
                OnWall(side, u - w / 2 - 0.1f, u + w / 2 + 0.1f, h + 0.1f, h + 0.55f, 0.03f, frame, wallAt);
                OnWall(side, u - w / 2, u + w / 2, h + 0.16f, h + 0.48f, 0.05f, Pal.Glass, wallAt);
                break;
        }
        if (step) OutBox(side, u - w / 2 - 0.25f, u + w / 2 + 0.25f, 0, 0.16f, 0.45f, Kit.Step, wallAt);
    }

    public void Chimney(float x, float y, float z0, float z1, Color brick, int pots = 2)
    {
        float hy = 0.3f + 0.15f * (pots - 1);
        Box(x - 0.38f, y - hy, z0, x + 0.38f, y + hy, z1, brick);
        Box(x - 0.43f, y - hy - 0.05f, z1, x + 0.43f, y + hy + 0.05f, z1 + 0.12f, Kit.Coping);
        for (int k = 0; k < pots; k++)
        {
            var p = P2(x, y - 0.15f * (pots - 1) + 0.3f * k);
            Mb.Cylinder(p, 0.11f, G + z1 + 0.12f, G + z1 + 0.45f, Kit.Pot, Kit.Pot, 6);
        }
    }

    // ---------------------------------------------------------------- roofs

    public enum End : byte { Gable, Hip, Party }

    /// <summary>
    /// A pitched roof over x0..x1 with the ridge along x at y = depth / 2 (from y0). Each end is a gable (with
    /// overhang and a gable wall), a hip, or a party wall (no overhang, for terraces and semis).
    /// Returns nothing; use Slope() to place things on the front or back slope.
    /// </summary>
    public void Roof(float x0, float x1, float y0, float depth, float eave, float rise, End left, End right, Color roof, Color wall, float over = 0.3f)
    {
        float hd = depth / 2, ym = y0 + hd;
        float drop = over * rise / hd;
        float ze = eave - drop, zr = eave + rise;
        float ol = left == End.Party ? 0 : over, or = right == End.Party ? 0 : over;
        float ex0 = x0 - ol, ex1 = x1 + or;
        float rx0 = left == End.Hip ? Math.Min(ex0 + hd + over, (x0 + x1) / 2) : ex0;
        float rx1 = right == End.Hip ? Math.Max(ex1 - hd - over, (x0 + x1) / 2) : ex1;
        var f0 = P(ex0, y0 - over, ze); var f1 = P(ex1, y0 - over, ze);
        var b0 = P(ex0, y0 + depth + over, ze); var b1 = P(ex1, y0 + depth + over, ze);
        var r0 = P(rx0, ym, zr); var r1 = P(rx1, ym, zr);
        var up = new Vector3(0, 1, 0);
        var front = Dir(0, -1, 0) + up; var back = Dir(0, 1, 0) + up;
        Face(roof, front, f0, f1, r1, r0);
        Face(roof, back, b1, b0, r0, r1);
        if (left == End.Hip) Face(roof, Dir(-1, 0, 0) + up, b0, f0, r0);
        if (right == End.Hip) Face(roof, Dir(1, 0, 0) + up, f1, b1, r1);
        // fascia boards along the eaves give the roof a clean edge
        var dn = new Vector3(0, -0.16f, 0);
        var fascia = roof.Darkened(0.12f);
        Face(fascia, Dir(0, -1, 0), f0, f1, f1 + dn, f0 + dn);
        Face(fascia, Dir(0, 1, 0), b1, b0, b0 + dn, b1 + dn);
        // ridge tiles
        if (rx1 - rx0 > 0.2f) Box(rx0, ym - 0.13f, zr - 0.04f, rx1, ym + 0.13f, zr + 0.1f, roof.Darkened(0.08f));
        for (int e = 0; e < 2; e++)
        {
            var end = e == 0 ? left : right;
            if (end == End.Hip) continue;
            float x = e == 0 ? x0 : x1;
            var n = Dir(e == 0 ? -1 : 1, 0, 0);
            Face(wall, n, P(x, y0, eave), P(x, y0 + depth, eave), P(x, ym, zr));
            if (end == End.Gable)
            {
                // verge boards
                float xe = e == 0 ? ex0 : ex1;
                var g0 = P(xe, y0 - over, ze); var g1 = P(xe, ym, zr); var g2 = P(xe, y0 + depth + over, ze);
                Face(fascia, n, g0, g1, g1 + dn, g0 + dn);
                Face(fascia, n, g1, g2, g2 + dn, g1 + dn);
            }
        }
    }

    /// <summary>A panel lying on a roof slope made by Roof(): t runs 0 at the eave to 1 at the ridge.</summary>
    public void Slope(bool front, float x0, float x1, float t0, float t1, float y0, float depth, float eave, float rise, Color c, float over = 0.3f, float lift = 0.06f)
    {
        float hd = depth / 2, drop = over * rise / hd;
        float ye = front ? y0 - over : y0 + depth + over, yr = y0 + hd;
        float ze = eave - drop, zr = eave + rise;
        Vector3 Q(float x, float t) => P(x, ye + (yr - ye) * t, ze + (zr - ze) * t + lift);
        Face(c, new Vector3(0, 1, 0), Q(x0, t0), Q(x1, t0), Q(x1, t1), Q(x0, t1));
    }

    /// <summary>Flat roof with a parapet all round.</summary>
    public void FlatRoof(float x0, float y0, float x1, float y1, float z, Color top, Color edge, float parapet = 0.5f, float th = 0.25f)
    {
        Face(top, new Vector3(0, 1, 0), P(x0, y0, z + 0.02f), P(x1, y0, z + 0.02f), P(x1, y1, z + 0.02f), P(x0, y1, z + 0.02f));
        Box(x0, y0, z, x1, y0 + th, z + parapet, edge);
        Box(x0, y1 - th, z, x1, y1, z + parapet, edge);
        Box(x0, y0 + th, z, x0 + th, y1 - th, z + parapet, edge);
        Box(x1 - th, y0 + th, z, x1, y1 - th, z + parapet, edge);
    }

    // ---------------------------------------------------------------- colours

    static Color H(string h) => new(h);
    // the shader draws brick courses and roof tiles on these, told apart by their alpha (see world.gdshader)
    static Color B(string hex) => new(new Color(hex), Pal.BrickA);
    static Color T(string hex) => new(new Color(hex), Pal.TileA);
    public static readonly Color[] Bricks = { B("b5654a"), B("a85a44"), B("c27a5c"), B("9c5a48"), B("c98f6b"), B("d9b48a") };
    public static readonly Color[] Renders = { H("f3efe6"), H("ece4d4"), H("dfe6e4"), H("e9dcc9"), H("d8dfd0"), H("f0e2d0"), H("cfd6dc") };
    public static readonly Color[] Roofs = { T("4a5260"), T("565d6b"), T("b4573c"), T("7a4f3e"), T("6d7178"), T("3b3f46") };
    public static readonly Color[] Doors = { H("c8382e"), H("1f3a5f"), H("2f6b4f"), H("1d1f24"), H("e0b040"), H("6b8fa3"), H("7b3b5b"), H("f2f2ee"), H("3d6e7a") };
    public static readonly Color[] Frames = { H("f4f4f0"), H("f4f4f0"), H("f4f4f0"), H("ece6d6"), H("8a6a4a"), H("3a3d42") };
    public static readonly Color[] Accents = { H("e8e3d8"), H("4b5a66"), H("d27a4a"), H("6f8f7a"), H("e0b65a"), H("9aa7b3") };
    public static readonly Color[] Brands = { H("2f6b4f"), H("1f3a5f"), H("c8382e"), H("e0b040"), H("3a3d42"), H("7b3b5b"), H("3d6e7a"), H("d27a4a"), H("f2f2ee") };
    public static readonly Color Anthracite = H("3a3d42"), White = H("f4f4f0"), Sill = H("d9d4ca"), Step = H("c9c6be"), Coping = H("bdb8ae");
    public static readonly Color Pot = H("b65f3e"), Lead = H("5d6570"), Felt = H("3b3f46"), Solar = H("1c2a44"), Fence = H("a8876a"), Plinth = H("8c8a86");

    /// <summary>A small deterministic random stream from a seed.</summary>
    public struct Dice
    {
        uint _s;
        public Dice(uint seed) { _s = seed * 2654435761u + 0x9E3779B9u; Next(); }
        public uint Next() { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; return _s; }
        public float F() => (Next() & 0xFFFFFF) / 16777216f;
        public bool Chance(float p) => F() < p;
        public int Int(int n) => (int)(Next() % (uint)n);
        public T Pick<T>(T[] a) => a[Int(a.Length)];
        public float Range(float a, float b) => a + (b - a) * F();
    }
}
