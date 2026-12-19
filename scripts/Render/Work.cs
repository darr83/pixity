using Godot;
using Millbrook.Core;
using Millbrook.Economy;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;
using W = MillbrookGame.Render.Kit.Win;
using E = MillbrookGame.Render.Kit.End;
using DS = MillbrookGame.Render.Kit.DoorStyle;

namespace MillbrookGame.Render;

/// <summary>High-street shops, offices, office towers, factories and warehouses built from the kit.
/// Shopfronts and yards show the business inside; a closed shop is boarded up with a "to let" board.</summary>
public static class Work
{
    static bool Lit(uint seed, int i) => ((seed * 2654435761u >> (i % 27)) & 7) == 0;
    static Color H(string h) => new(h);

    static Color Brand(BusinessKind? kind, ref Kit.Dice r) => kind switch
    {
        BusinessKind.CornerShop => r.Pick(new[] { H("1f3a5f"), H("c8382e"), H("2f6b4f") }),
        BusinessKind.Bakery => H("d9b48a"),
        BusinessKind.Cafe => r.Pick(new[] { H("3d6e7a"), H("2f6b4f"), H("e8e3d8") }),
        BusinessKind.Pub => r.Pick(new[] { H("1f3d2c"), H("5a1f2a"), H("1d2330") }),
        BusinessKind.Takeaway => r.Pick(new[] { H("c8382e"), H("e0b040") }),
        BusinessKind.Salon => r.Pick(new[] { H("7b3b5b"), H("1d1f24"), H("e6b8c4") }),
        BusinessKind.Pharmacy => H("2f8a5a"),
        BusinessKind.Hardware => H("d2742a"),
        BusinessKind.Florist => H("6f8f7a"),
        BusinessKind.Clothes => r.Pick(new[] { H("1d1f24"), H("2f4a73"), H("e8e3d8") }),
        _ => r.Pick(Kit.Brands),
    };

    // ---------------------------------------------------------------- shops

    public static void Shop(Kit k, Lot lot, Building b, Business biz, int floors, float fh)
    {
        var r = new Kit.Dice(b.Seed);
        var wall = r.Chance(0.55f) ? r.Pick(Kit.Bricks) : r.Pick(Kit.Renders);
        var frame = r.Chance(0.7f) ? Kit.White : Kit.Anthracite;
        bool open = biz == null || biz.Open;
        var kind = biz?.Kind;
        var brand = open ? Brand(kind, ref r) : H("8c8a86");
        float w = k.W, d = k.D, ground = 4.0f, top = ground + (floors - 1) * fh;
        k.Box(0, 0, 0, w, d, top, wall);
        // shopfront: pilasters, stall riser, big window, door, fascia with a lettered sign
        k.OnWall(0, 0.1f, w - 0.1f, 0, ground - 0.2f, 0.12f, brand);
        bool doorLeft = r.Chance(0.5f);
        float dx = doorLeft ? 1.1f : w - 1.1f;
        float gx0 = doorLeft ? 1.9f : 0.45f, gx1 = doorLeft ? w - 0.45f : w - 1.9f;
        k.OnWall(0, gx0, gx1, 0.5f, 3.0f, 0.15f, open ? (Lit(b.Seed, 1) || kind is BusinessKind.Pub or BusinessKind.Takeaway ? new Color(Pal.Glass.R, Pal.Glass.G, Pal.Glass.B, 0.2f) : Pal.Glass) : H("e8e3d8"));
        k.OnWall(0, gx0 - 0.05f, gx1 + 0.05f, 0.42f, 0.5f, 0.16f, frame);
        k.Door(0, dx, open ? H("1d1f24") : H("8c8a86"), brand.Darkened(0.2f), DS.Glazed, 1.0f, 2.6f, float.NaN, false);
        k.OutBox(0, 0.05f, w - 0.05f, ground - 0.85f, ground - 0.1f, 0.3f, brand);
        var letters = brand.Luminance > 0.6f ? H("1d1f24") : H("f6f3ea");
        float sw = (w - 1.6f) * r.Range(0.5f, 0.85f);
        k.OnWall(0, w / 2 - sw / 2, w / 2 + sw / 2, ground - 0.65f, ground - 0.3f, 0.31f, open ? letters : H("c9c6be"));
        if (open && r.Chance(kind is BusinessKind.Cafe or BusinessKind.Bakery or BusinessKind.Florist or BusinessKind.Clothes ? 0.8f : 0.3f))
        {
            var aw = r.Pick(new[] { H("c8382e"), H("2f6b4f"), H("1f3a5f"), H("e0b040"), H("ece4d4"), brand });
            k.Face(aw, new Vector3(0, 1, 0), k.P(0.25f, -0.3f, ground - 1.0f), k.P(w - 0.25f, -0.3f, ground - 1.0f), k.P(w - 0.25f, -1.8f, ground - 1.6f), k.P(0.25f, -1.8f, ground - 1.6f));
            k.Face(aw.Darkened(0.1f), k.P(0, -1, 0) - k.P(0, 0, 0), k.P(0.25f, -1.8f, ground - 1.6f), k.P(w - 0.25f, -1.8f, ground - 1.6f), k.P(w - 0.25f, -1.8f, ground - 1.85f), k.P(0.25f, -1.8f, ground - 1.85f));
        }
        if (!open)
        {
            // "to let" board on a post above the fascia
            k.OutBox(0, w / 2 - 0.9f, w / 2 + 0.9f, ground + 0.3f, ground + 1.2f, 0.06f, H("f6f3ea"), float.NaN, 0.1f);
            k.OutBox(0, w / 2 - 0.9f, w / 2 + 0.9f, ground + 0.3f, ground + 0.55f, 0.07f, H("c8382e"), float.NaN, 0.1f);
        }
        ShopProps(k, kind, open, w, ground, ref r);
        // flats above
        var ws = r.Pick(new[] { W.Sash, W.Sash, W.Casement, W.Georgian });
        for (int f = 1; f < floors; f++)
        {
            float z = ground + (f - 1) * fh + 0.7f;
            k.Window(0, w * 0.27f, z, 1.0f, 1.6f, ws, frame, Lit(b.Seed, f * 2), Kit.Sill);
            k.Window(0, w * 0.73f, z, 1.0f, 1.6f, ws, frame, Lit(b.Seed, f * 2 + 1), Kit.Sill);
            k.Window(2, w * 0.5f, z, 1.1f, 1.3f, W.Casement, frame, Lit(b.Seed, f * 3), Kit.Sill);
        }
        k.Door(2, w * 0.25f, Kit.Anthracite, frame, DS.Panel);
        // roof line: pitched behind a parapet, flat, or a shaped gable to the street
        bool first = lot.Index == 0;
        switch (r.Int(4))
        {
            case 0:
                k.Roof(0, w, 0, d, top, 3.0f, E.Party, E.Party, Kit.Roofs[r.Int(2)], wall);
                k.Chimney(0.1f, d / 2, top, top + 4.0f, wall, 3);
                break;
            case 1:
                k.FlatRoof(0, 0, w, d, top, Pal.RoofFlat, wall, 0.9f);
                k.OutBox(0, -0.05f, w + 0.05f, top + 0.75f, top + 0.95f, 0.15f, Kit.Coping);
                break;
            case 2:
                k.FlatRoof(0, 0, w, d, top, Pal.RoofFlat, wall, 0.45f);
                break;
            default:
            {
                var rk = new Kit(k.Mb).At(k.P2(w / 2, 0), k.Y, k.G);
                rk.Roof(0, d, -w / 2, w, top, 3.2f, E.Party, E.Party, Kit.Roofs[1], wall);
                // shaped (Dutch) gable rising in front of it
                k.Box(0, -0.15f, top, w, 0.2f, top + 2.0f, wall);
                k.Box(w / 2 - 1.1f, -0.15f, top + 2.0f, w / 2 + 1.1f, 0.2f, top + 3.1f, wall);
                k.Box(w / 2 - 1.2f, -0.2f, top + 3.1f, w / 2 + 1.2f, 0.25f, top + 3.25f, Kit.Coping);
                k.Window(0, w / 2, top + 0.5f, 0.9f, 1.2f, W.Sash, frame, Lit(b.Seed, 9), null, -0.15f);
                break;
            }
        }
    }

    static void ShopProps(Kit k, BusinessKind? kind, bool open, float w, float ground, ref Kit.Dice r)
    {
        if (!open) return;
        switch (kind)
        {
            case BusinessKind.Cafe:
                for (int i = 0; i < 2; i++)
                {
                    float x = 1.2f + i * (w - 2.4f);
                    k.Box(x - 0.35f, -1.6f, 0, x + 0.35f, -0.9f, 0.75f, H("e8e3d8"));
                    k.Box(x - 0.8f, -1.45f, 0, x - 0.45f, -1.05f, 0.45f, H("2f6b4f"));
                    k.Box(x + 0.45f, -1.45f, 0, x + 0.8f, -1.05f, 0.45f, H("2f6b4f"));
                }
                break;
            case BusinessKind.Florist:
            case BusinessKind.CornerShop:
            case BusinessKind.Hardware:
            {
                var cols = kind == BusinessKind.Florist ? new[] { H("e6b8c4"), H("f2c230"), H("c8382e"), H("f4f4f0"), H("9b6bc6") }
                         : kind == BusinessKind.CornerShop ? new[] { H("e8763a"), H("86a85a"), H("c8382e"), H("f2c230") }
                         : new[] { H("2f5f9e"), H("8a6a4a"), H("3d7a4a") };
                for (int i = 0; i < 4; i++)
                {
                    float x = 0.6f + i * 0.6f;
                    k.Box(x, -0.9f, 0, x + 0.5f, -0.4f, 0.45f, H("8a6a4a"));
                    k.Box(x + 0.05f, -0.85f, 0.45f, x + 0.45f, -0.45f, 0.62f, cols[(i + r.Int(5)) % cols.Length]);
                }
                break;
            }
            case BusinessKind.Pub:
                // hanging sign and baskets
                k.OutBox(0, w - 0.55f, w - 0.45f, ground + 0.3f, ground + 0.4f, 1.0f, Kit.Anthracite);
                k.OutBox(0, w - 0.52f, w - 0.48f, ground - 0.7f, ground + 0.3f, 0.75f, H("e0b040"), float.NaN, 0.5f);
                foreach (var x in new[] { 0.6f, w - 1.6f })
                    k.OutBox(0, x - 0.25f, x + 0.25f, ground + 0.1f, ground + 0.5f, 0.45f, H("6f9a4e"), float.NaN, 0.05f);
                break;
            case BusinessKind.Pharmacy:
                k.OutBox(0, w - 0.75f, w - 0.65f, ground + 0.2f, ground + 1.0f, 0.6f, H("3fbf6a"), float.NaN, 0.2f);
                break;
        }
    }

    // ---------------------------------------------------------------- offices

    public static void Offices(Kit k, Lot lot, Building b, Business biz, int floors, float fh)
    {
        var r = new Kit.Dice(b.Seed);
        float w = k.W, d = k.D, top = floors * fh + 0.3f;
        bool brick = r.Chance(0.4f);
        var wall = brick ? r.Pick(Kit.Bricks) : r.Pick(new[] { H("e8e3d8"), H("c9cdd2"), H("d6d3cc") });
        var accent = r.Pick(Kit.Accents);
        k.Box(0, 0, 0, w, d, top, wall);
        for (int f = 0; f < floors; f++)
        {
            float z = f * fh + 0.7f;
            // ribbon windows: long glazing bands with slim mullions
            foreach (int side in new[] { 0, 2 })
            {
                k.OnWall(side, 0.8f, w - 0.8f, z, z + 2.0f, 0.03f, Kit.Anthracite);
                k.OnWall(side, 0.9f, w - 0.9f, z + 0.08f, z + 1.92f, 0.05f, Lit(b.Seed, f + side) ? new Color(Pal.Glass.R, Pal.Glass.G, Pal.Glass.B, 0.2f) : Pal.Glass);
                for (float x = 0.9f + 1.6f; x < w - 1.0f; x += 1.6f) k.OnWall(side, x - 0.04f, x + 0.04f, z, z + 2.0f, 0.07f, Kit.Anthracite);
            }
            foreach (int side in new[] { 1, 3 })
            {
                k.OnWall(side, 0.8f, d - 0.8f, z, z + 2.0f, 0.03f, Kit.Anthracite);
                k.OnWall(side, 0.9f, d - 0.9f, z + 0.08f, z + 1.92f, 0.05f, Lit(b.Seed, f + side + 3) ? new Color(Pal.Glass.R, Pal.Glass.G, Pal.Glass.B, 0.2f) : Pal.Glass);
            }
        }
        // full-height accent stair tower and a glass entrance with a canopy
        float sx = r.Chance(0.5f) ? 0.4f : w - 3.8f;
        k.Box(sx, -0.4f, 0, sx + 3.4f, 1.0f, top + 1.2f, accent);
        k.Door(0, w / 2, Kit.Anthracite, Kit.Anthracite, DS.Glazed, 2.4f, 2.8f, float.NaN, false);
        k.OutBox(0, w / 2 - 2.8f, w / 2 + 2.8f, 3.2f, 3.45f, 2.2f, accent);
        k.FlatRoof(0, 0, w, d, top, Pal.RoofFlat, wall.Darkened(0.05f), 0.6f);
        k.Box(w * 0.3f, d * 0.3f, top, w * 0.55f, d * 0.65f, top + 1.8f, H("9a9c9f"));
        // company sign on a plinth by the path
        var sign = new Kit(k.Mb).On(new[] { k.P2(w / 2 + 3.2f, -3.2f), k.P2(w / 2 + 5.2f, -3.2f), k.P2(w / 2 + 5.2f, -2.9f), k.P2(w / 2 + 3.2f, -2.9f) }, k.G);
        sign.Box(0, 0, 0, sign.W, sign.D, 1.1f, accent);
    }

    public static void OfficeTower(Kit k, Lot lot, Building b, int floors, float fh)
    {
        var r = new Kit.Dice(b.Seed);
        float w = k.W, d = k.D, top = floors * fh;
        var glass = r.Pick(new[] { H("2c4258"), H("30545c"), H("3a4656") });
        var fin = r.Pick(new[] { H("e8e3d8"), H("c9cdd2"), H("3a3d42"), H("c98f6b") });
        k.Box(0.25f, 0.25f, 0, w - 0.25f, d - 0.25f, top, glass);
        for (int f = 0; f <= floors; f++)
        {
            // floor slabs, and lit offices at night
            k.Box(0, 0, f * fh - 0.2f, w, d, f * fh + 0.2f, fin);
            if (f < floors && Lit(b.Seed, f))
                k.OnWall(0, w * 0.2f, w * 0.6f, f * fh + 0.5f, f * fh + fh - 0.5f, 0.0f, new Color(glass.R, glass.G, glass.B, 0.2f), 0.25f);
        }
        int nx = Math.Max(4, (int)(w / 1.6f)), ny = Math.Max(4, (int)(d / 1.6f));
        for (int i = 0; i <= nx; i++) { float x = i * w / nx; k.Box(x - 0.09f, -0.25f, 0, x + 0.09f, 0.25f, top, fin); k.Box(x - 0.09f, d - 0.25f, 0, x + 0.09f, d + 0.25f, top, fin); }
        for (int i = 0; i <= ny; i++) { float y = i * d / ny; k.Box(-0.25f, y - 0.09f, 0, 0.25f, y + 0.09f, top, fin); k.Box(w - 0.25f, y - 0.09f, 0, w + 0.25f, y + 0.09f, top, fin); }
        k.Box(w * 0.25f, d * 0.3f, top + 0.2f, w * 0.75f, d * 0.7f, top + 3.0f, H("9a9c9f"));
        k.OutBox(0, w / 2 - 3.5f, w / 2 + 3.5f, 3.4f, 3.7f, 3.0f, fin);
    }

    // ---------------------------------------------------------------- industry

    public static void Factory(Kit k, Lot lot, Building b, Business biz, float wallH)
    {
        var r = new Kit.Dice(b.Seed);
        var clad = r.Pick(new[] { H("6f8f9a"), H("4b6a7a"), H("3d8f86"), H("8c9aa0"), H("b9b6af"), H("2f4a73") });
        float w = k.W, d = k.D;
        // portal-frame shed with its ridge running back from the street
        k.Box(0, 0, 0, w, d, wallH, clad);
        var rk = new Kit(k.Mb).At(k.P2(w / 2, 0), k.Y, k.G);
        rk.Roof(0, d, -w / 2, w, wallH, 2.4f, E.Gable, E.Gable, H("9a9c9f"), clad, 0.4f);
        // roof lights along the slopes
        for (int i = 0; i < 4; i++)
        {
            float y = d * (0.12f + i * 0.22f);
            rk.Slope(true, y, y + d * 0.1f, 0.3f, 0.7f, -w / 2, w, wallH, 2.4f, H("c9d8e0"), 0.4f);
            rk.Slope(false, y, y + d * 0.1f, 0.3f, 0.7f, -w / 2, w, wallH, 2.4f, H("c9d8e0"), 0.4f);
        }
        // a cladding stripe, roller doors, and a two-storey brick office at the front corner
        k.OnWall(0, 0, w, wallH - 1.0f, wallH - 0.6f, 0.03f, clad.Darkened(0.25f));
        for (int i = 0; i < 2; i++)
        {
            float x = w * (0.45f + i * 0.3f);
            k.OnWall(0, x - 2.2f, x + 2.2f, 0, 4.8f, 0.04f, H("c9cdd2"));
            for (int s = 1; s < 8; s++) k.OnWall(0, x - 2.2f, x + 2.2f, s * 0.6f, s * 0.6f + 0.04f, 0.06f, H("a9adb2"));
        }
        float ow = Math.Min(9f, w * 0.3f);
        var brick = r.Pick(Kit.Bricks);
        k.Box(-0.2f, -0.2f, 0, ow, 6f, 6.4f, brick);
        k.FlatRoof(-0.2f, -0.2f, ow, 6f, 6.4f, Pal.RoofFlat, brick, 0.4f);
        for (int f = 0; f < 2; f++) k.OnWall(0, 0.6f, ow - 0.6f, f * 3.1f + 0.9f, f * 3.1f + 2.3f, 0.03f, Lit(b.Seed, f) ? new Color(Pal.Glass.R, Pal.Glass.G, Pal.Glass.B, 0.2f) : Pal.Glass, -0.2f);
        k.Door(0, ow / 2, Kit.Anthracite, Kit.Anthracite, DS.Glazed, 1.2f, 2.3f, -0.2f, false);
        // the trade shows in the yard
        switch (biz?.Kind)
        {
            case BusinessKind.FoodFactory:
                for (int i = 0; i < 2; i++) k.Mb.Cylinder(k.P2(w + 0.2f - 2.4f - i * 3.2f, d * 0.55f) + k.X * 0, 1.4f, k.G, k.G + wallH + 6, H("dfe3e6"), H("c9cdd2"), 12);
                break;
            case BusinessKind.Textiles:
            case BusinessKind.Printing:
                k.Box(w * 0.82f, d * 0.4f, 0, w * 0.82f + 1.4f, d * 0.4f + 1.4f, wallH + 9f, H("9c5a48"));
                break;
            case BusinessKind.Furniture:
                for (int i = 0; i < 3; i++) k.Box(w + 0.6f + i * 0.1f, 2 + i * 2.6f, 0, w + 2.2f, 4.2f + i * 2.6f, 1.2f, H("c4a073"));
                break;
            default:
                k.Box(w * 0.85f, d * 0.6f, 0, w * 0.85f + 1.0f, d * 0.6f + 1.0f, wallH + 7f, H("6d7178"));
                break;
        }
        // pallets by the doors
        for (int i = 0; i < 3; i++) k.Box(w * 0.3f + i * 1.4f, -2.6f, 0, w * 0.3f + i * 1.4f + 1.2f, -1.4f, 0.9f, H("c4a073"));
    }

    public static void Warehouse(Kit k, Lot lot, Building b, float wallH)
    {
        var r = new Kit.Dice(b.Seed);
        var clad = r.Pick(new[] { H("c9cdd2"), H("b9b6af"), H("8c9aa0"), H("dfe3e6") });
        var band = r.Pick(new[] { H("2f4a73"), H("c8382e"), H("3d8f86"), H("e0b040"), H("2f6b4f") });
        float w = k.W, d = k.D;
        k.Box(0, 0, 0, w, d, wallH, clad);
        k.FlatRoof(0, 0, w, d, wallH, H("a9adb2"), clad, 0.5f);
        for (int i = 0; i < 6; i++) k.Box(w * (0.1f + i * 0.14f), d * 0.2f, wallH, w * (0.1f + i * 0.14f) + 2.4f, d * 0.8f, wallH + 0.15f, H("c9d8e0"));
        k.OnWall(0, 0, w, wallH - 1.4f, wallH - 0.6f, 0.03f, band);
        k.OnWall(1, 0, d, wallH - 1.4f, wallH - 0.6f, 0.03f, band);
        k.OnWall(3, 0, d, wallH - 1.4f, wallH - 0.6f, 0.03f, band);
        // loading docks with dock shelters and yellow bay lines
        int docks = Math.Max(3, (int)(w / 5.5f));
        for (int i = 0; i < docks; i++)
        {
            float x = w * (i + 0.5f) / docks;
            k.OnWall(0, x - 1.5f, x + 1.5f, 1.0f, 4.4f, 0.04f, H("a9adb2"));
            k.OutBox(0, x - 1.8f, x + 1.8f, 0.9f, 4.8f, 0.45f, H("2a2c30"), float.NaN, 0.04f);
            k.Box(x - 1.6f, -14f, 0.03f, x - 1.45f, -1f, 0.05f, Pal.Yellow);
        }
        k.Box(0.5f, -0.25f, 0, 8f, 5f, 4.2f, band);
        k.Door(0, 4.2f, Kit.Anthracite, Kit.Anthracite, DS.Glazed, 1.4f, 2.4f, -0.2f, false);
    }
}
