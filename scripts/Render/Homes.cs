using Godot;
using Millbrook.Core;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;
using W = MillbrookGame.Render.Kit.Win;
using E = MillbrookGame.Render.Kit.End;
using DS = MillbrookGame.Render.Kit.DoorStyle;

namespace MillbrookGame.Render;

/// <summary>
/// Homes built from the kit. Each building's seed picks its walls, roof, windows, door, porch and extras,
/// so no two look the same. Terraces share brick and slate along the row and semis share a roof across
/// the pair; each owner then changes their own house.
/// </summary>
public static class Homes
{
    const float FH = 2.8f;

    static bool Lit(uint seed, int i) => ((seed * 2654435761u >> (i % 27)) & 7) == 0;

    static (Color frame, W style) Frames(ref Kit.Dice r, float modern, W old)
    {
        var f = r.Pick(Kit.Frames);
        if (r.Chance(modern)) f = Kit.Anthracite;
        var s = f == Kit.Anthracite ? W.Modern : old;
        return (f, s);
    }

    static Color Walls(ref Kit.Dice r, float brick) => r.Chance(brick) ? r.Pick(Kit.Bricks) : r.Pick(Kit.Renders);

    static void Body(Kit k, float x0, float x1, float d, float eave, Color wall)
    {
        k.Box(x0, 0, 0, x1, d, eave, wall);
        k.Box(x0 - 0.03f, -0.03f, 0, x1 + 0.03f, d + 0.03f, 0.35f, Kit.Plinth);
    }

    static void Bay(Kit k, float u, float w, Color wall, Color frame, Color roof)
    {
        const float depth = 0.8f;
        k.OutBox(0, u - w / 2, u + w / 2, 0, 0.8f, depth, wall);
        k.OutBox(0, u - w / 2 + 0.05f, u + w / 2 - 0.05f, 0.8f, 2.35f, depth - 0.05f, Pal.Glass);
        foreach (var m in new[] { -w / 2 + 0.05f, -0.06f, w / 2 - 0.17f })
            k.OutBox(0, u + m, u + m + 0.12f, 0.8f, 2.35f, depth + 0.01f, frame);
        k.OutBox(0, u - w / 2 - 0.08f, u + w / 2 + 0.08f, 2.35f, 2.5f, depth + 0.08f, frame);
        k.OutBox(0, u - w / 2, u + w / 2, 2.5f, 2.8f, depth, roof);
    }

    static void Porch(Kit k, int kind, float u, Color wall, Color frame, Color door, DS ds, Color roof)
    {
        switch (kind)
        {
            case 1: // flat canopy
                k.Door(0, u, door, frame, ds);
                k.OutBox(0, u - 0.85f, u + 0.85f, 2.4f, 2.54f, 0.9f, Kit.White);
                break;
            case 2: // little gable canopy on brackets
            {
                k.Door(0, u, door, frame, ds);
                var up = new Vector3(0, 1, 0);
                for (int s = -1; s <= 1; s += 2)
                    k.Face(roof, up + new Vector3(0, 0, 0), k.P(u + s * 1.0f, -1.0f, 2.35f), k.P(u, -1.0f, 2.95f), k.P(u, 0, 2.95f), k.P(u + s * 1.0f, 0, 2.35f));
                k.Face(Kit.White, new Vector3(0, 0, 0) + (k.P(0, -1, 0) - k.P(0, 0, 0)), k.P(u - 1.0f, -1.0f, 2.35f), k.P(u + 1.0f, -1.0f, 2.35f), k.P(u, -1.0f, 2.95f));
                break;
            }
            case 3: // brick or rendered box porch with a lead roof
                k.OutBox(0, u - 1.0f, u + 1.0f, 0, 2.5f, 1.3f, wall);
                k.OutBox(0, u - 1.1f, u + 1.1f, 2.5f, 2.75f, 1.4f, Kit.Lead);
                k.Door(0, u, door, frame, ds, 0.95f, 2.1f, -1.3f);
                k.Window(3, -0.65f, 1.0f, 0.6f, 1.0f, W.Modern, frame, false, null, u - 1.0f);
                break;
            default:
                k.Door(0, u, door, frame, ds);
                break;
        }
    }

    // ---------------------------------------------------------------- terraces

    public static float Terrace(Kit k, Lot lot, Building b)
    {
        var r = new Kit.Dice(b.Seed);
        var row = new Kit.Dice(Rng.Hash(lot.Zone, 911));
        var brick = Kit.Bricks[row.Int(4)];
        var roof = row.Chance(0.75f) ? Kit.Roofs[0] : Kit.Roofs[1];
        var wall = r.Chance(0.3f) ? r.Pick(Kit.Renders) : brick;
        bool upvc = r.Chance(0.45f);
        var (frame, ws) = upvc ? Frames(ref r, 0.35f, W.Casement) : (Kit.White, W.Sash);
        float w = k.W, d = k.D, eave = 2 * FH + 0.3f, rise = 2.6f;
        bool mirror = lot.Index % 2 == 0;
        float doorX = mirror ? w - 0.95f : 0.95f, bayX = mirror ? 1.55f : w - 1.55f;
        Body(k, 0, w, d, eave, wall);
        k.Roof(0, w, 0, d, eave, rise, E.Party, E.Party, roof, wall);
        if (r.Chance(0.82f)) Bay(k, bayX, 2.3f, wall, frame, Kit.Lead);
        else k.Window(0, bayX, 0.9f, 1.0f, 1.55f, ws, frame, Lit(b.Seed, 0), Kit.Sill);
        k.Door(0, doorX, r.Pick(Kit.Doors), frame, upvc ? (r.Chance(0.5f) ? DS.Panel : DS.Fanlight) : DS.Fanlight);
        k.Window(0, bayX, FH + 0.9f, 0.95f, 1.5f, ws, frame, Lit(b.Seed, 1), Kit.Sill);
        k.Window(0, doorX, FH + 0.9f, 0.75f, 1.4f, ws, frame, Lit(b.Seed, 2), Kit.Sill);
        // rear: outrigger kitchen with a flat roof, windows above
        float ox0 = mirror ? 0.3f : w - 2.9f;
        k.Box(ox0, d, 0, ox0 + 2.6f, d + 3.2f, 2.9f, brick);
        k.Box(ox0 - 0.08f, d - 0.05f, 2.9f, ox0 + 2.68f, d + 3.3f, 3.08f, Kit.Felt);
        k.Window(2, mirror ? w - 1.2f : 1.2f, 0.9f, 1.1f, 1.2f, W.Casement, frame, Lit(b.Seed, 3), Kit.Sill);
        k.Window(2, w / 2, FH + 0.9f, 1.1f, 1.2f, W.Casement, frame, Lit(b.Seed, 4), Kit.Sill);
        if (lot.Index % 2 == 1) k.Chimney(0, d / 2, eave, eave + rise + 0.9f, brick, 4);
        if (r.Chance(0.3f)) k.Slope(r.Chance(0.5f), w / 2 - 0.45f, w / 2 + 0.45f, 0.35f, 0.65f, 0, d, eave, rise, Pal.Glass, 0);
        if (r.Chance(0.22f))
            for (int c = 0; c < 3; c++) k.Slope(false, 0.35f + c * 1.3f, 1.55f + c * 1.3f, 0.15f, 0.55f, 0, d, eave, rise, Kit.Solar, 0);
        if (r.Chance(0.22f)) k.OnWall(0, w - 0.75f, w - 0.25f, eave - 1.2f, eave - 0.7f, 0.12f, Kit.White);   // satellite dish
        return doorX;
    }

    // ---------------------------------------------------------------- semis

    public static float Semi(Kit k, Lot lot, Building b)
    {
        var pair = new Kit.Dice(Rng.Hash(lot.Zone * 131 + lot.Index / 2, 17));
        var r = new Kit.Dice(b.Seed);
        var roof = pair.Pick(Kit.Roofs);
        var baseWall = Walls(ref pair, 0.6f);
        bool hip = pair.Chance(0.6f), bays = pair.Chance(0.5f);
        float rise = pair.Range(2.7f, 3.2f);
        var wall = r.Chance(0.35f) ? r.Pick(Kit.Renders) : baseWall;
        var (frame, ws) = Frames(ref r, 0.3f, r.Chance(0.75f) ? W.Casement : W.Sash);
        bool sharedRight = lot.Index % 2 == 0;
        float w = k.W, d = k.D, eave = 2 * FH + 0.3f;
        float doorX = sharedRight ? 1.0f : w - 1.0f, mainX = sharedRight ? w - 1.9f : 1.9f;
        Body(k, 0, w, d, eave, wall);
        var outer = hip ? E.Hip : E.Gable;
        k.Roof(0, w, 0, d, eave, rise, sharedRight ? outer : E.Party, sharedRight ? E.Party : outer, roof, wall);
        if (bays) Bay(k, mainX, 2.4f, wall, frame, Kit.Lead);
        else k.Window(0, mainX, 0.9f, 1.5f, 1.3f, ws, frame, Lit(b.Seed, 0), Kit.Sill);
        Porch(k, r.Int(4), doorX, wall, frame, r.Pick(Kit.Doors), r.Chance(0.5f) ? DS.Panel : DS.Slot, roof);
        k.Window(0, mainX, FH + 0.9f, 1.4f, 1.25f, ws, frame, Lit(b.Seed, 1), Kit.Sill);
        k.Window(0, doorX, FH + 1.0f, 0.7f, 1.0f, ws, frame, Lit(b.Seed, 2), Kit.Sill);
        k.Window(2, w / 2, 0.9f, 1.6f, 1.2f, ws == W.Modern ? W.Modern : W.Casement, frame, Lit(b.Seed, 3), Kit.Sill);
        k.Window(2, w / 2, FH + 0.9f, 1.2f, 1.15f, ws == W.Modern ? W.Modern : W.Casement, frame, Lit(b.Seed, 4), Kit.Sill);
        k.Window(sharedRight ? 3 : 1, d / 2, FH + 1.0f, 0.6f, 0.9f, W.Casement, frame, false, Kit.Sill);
        if (sharedRight) k.Chimney(w - 0.05f, d / 2, eave, eave + rise + 0.9f, Kit.Bricks[0], 4);
        if (r.Chance(0.35f))
        {
            float a = sharedRight ? w - 0.4f : 0.4f, dir = sharedRight ? -1 : 1;
            for (int c = 0; c < 3; c++)
                for (int row = 0; row < 2; row++)
                {
                    float x0 = a + dir * c * 1.0f, x1 = x0 + dir * 0.95f;
                    k.Slope(true, Math.Min(x0, x1), Math.Max(x0, x1), 0.15f + row * 0.38f, 0.5f + row * 0.38f, 0, d, eave, rise, Kit.Solar);
                }
        }
        return doorX;
    }

    // ---------------------------------------------------------------- detached

    public static float Detached(Kit k, Lot lot, Building b)
    {
        var r = new Kit.Dice(b.Seed);
        var wall = Walls(ref r, 0.55f);
        var roof = r.Pick(Kit.Roofs);
        var (frame, ws) = Frames(ref r, 0.35f, r.Pick(new[] { W.Casement, W.Casement, W.Georgian, W.Sash }));
        int roofType = r.Int(4);              // 0 gable, 1-2 hip, 3 hip with a front gable wing
        float w = k.W, d = k.D, eave = 2 * FH + 0.4f, rise = r.Range(2.6f, 3.3f);
        float doorX = w * r.Pick(new[] { 0.5f, 0.38f, 0.62f });
        Body(k, 0, w, d, eave, wall);
        var end = roofType == 0 ? E.Gable : E.Hip;
        k.Roof(0, w, 0, d, eave, rise, end, end, roof, wall);
        var doorCol = r.Pick(Kit.Doors);
        if (roofType == 3)
        {
            // gable wing stepping forward on the side away from the door; its ridge runs front to back
            float gx = doorX < w / 2 ? w * 0.72f : w * 0.28f, gw = 3.4f;
            k.Box(gx - gw / 2, -1.2f, 0, gx + gw / 2, 0.1f, eave, wall);
            var wing = new Kit(k.Mb).At(k.P2(gx, d / 2), -k.Y, k.G);
            wing.Roof(0, d / 2 + 1.2f, -gw / 2, gw, eave, rise * 0.85f, E.Party, E.Gable, roof, wall);
            k.Window(0, gx, 0.9f, 1.5f, 1.3f, ws == W.Sash ? W.Casement : ws, frame, Lit(b.Seed, 7), Kit.Sill, -1.2f);
            k.Window(0, gx, FH + 0.9f, 1.2f, 1.2f, ws == W.Sash ? W.Casement : ws, frame, Lit(b.Seed, 8), Kit.Sill, -1.2f);
        }
        else
        {
            float other = doorX < w / 2 ? w * 0.75f : w * 0.25f;
            if (r.Chance(0.35f)) Bay(k, other, 2.4f, wall, frame, Kit.Lead);
            else k.Window(0, other, 0.9f, 1.5f, 1.3f, ws, frame, Lit(b.Seed, 0), Kit.Sill);
            k.Window(0, other, FH + 0.9f, 1.3f, 1.25f, ws, frame, Lit(b.Seed, 1), Kit.Sill);
        }
        float near = doorX < w / 2 ? w * 0.15f : w * 0.85f;
        if (Math.Abs(near - doorX) > 1.3f) k.Window(0, near, 0.9f, 1.0f, 1.3f, ws, frame, Lit(b.Seed, 2), Kit.Sill);
        k.Window(0, doorX, FH + 1.0f, 0.8f, 1.1f, ws, frame, Lit(b.Seed, 3), Kit.Sill);
        Porch(k, r.Int(4), doorX, wall, frame, doorCol, r.Chance(0.5f) ? DS.Panel : DS.Slot, roof);
        for (int i = 0; i < 2; i++)
        {
            k.Window(2, w * (0.28f + 0.44f * i), 0.9f, 1.5f, 1.2f, ws == W.Modern ? W.Modern : W.Casement, frame, Lit(b.Seed, 4 + i), Kit.Sill);
            k.Window(2, w * (0.28f + 0.44f * i), FH + 0.9f, 1.2f, 1.15f, ws == W.Modern ? W.Modern : W.Casement, frame, Lit(b.Seed, 6 + i), Kit.Sill);
        }
        k.Window(3, d / 2, FH + 1.0f, 0.7f, 1.0f, W.Casement, frame, false, Kit.Sill);
        if (r.Chance(0.6f)) k.Chimney(r.Chance(0.5f) ? 0.7f : w - 0.7f, d / 2 + (roofType == 0 ? 0.6f : 0), eave, eave + rise + 0.9f, Kit.Bricks[r.Int(4)], r.Chance(0.5f) ? 1 : 2);
        if (r.Chance(0.4f))
        {
            int cols = Math.Max(2, Math.Min(4, (int)((w - 2.8f) / 1.05f)));
            float sx = w / 2 - cols * 0.525f;
            for (int c = 0; c < cols; c++)
                for (int row = 0; row < 2; row++)
                    k.Slope(true, sx + c * 1.05f + 0.03f, sx + (c + 1) * 1.05f - 0.03f, 0.15f + row * 0.38f, 0.5f + row * 0.38f, 0, d, eave, rise, Kit.Solar);
        }
        else if (r.Chance(0.4f)) k.Slope(true, w / 2 - 0.4f, w / 2 + 0.4f, 0.45f, 0.72f, 0, d, eave, rise, Pal.Glass);
        // garage on the drive side (the drive is on the right of detached lots)
        var lotW = SV2.Distance(lot.Corners[0], lot.Corners[1]);
        if (r.Chance(0.55f) && lotW - w > 3.6f)
        {
            float gx0 = w + 0.05f, gx1 = Math.Min(w + 3.2f, lotW * 0.94f - lotW * 0.08f);
            k.Box(gx0, 0.6f, 0, gx1, d - 0.4f, 2.6f, wall);
            k.Box(gx0 - 0.05f, 0.45f, 2.6f, gx1 + 0.1f, d - 0.3f, 2.78f, Kit.Lead);
            var gd = r.Pick(new[] { Kit.White, Kit.Anthracite, new Color("2f5f7e"), new Color("8a6a4a") });
            k.OnWall(0, gx0 + 0.3f, gx1 - 0.3f, 0.05f, 2.15f, 0.03f, gd, 0.6f);
            for (int i = 1; i < 5; i++) k.OnWall(0, gx0 + 0.3f, gx1 - 0.3f, 0.05f + i * 0.42f, 0.08f + i * 0.42f, 0.04f, gd.Darkened(0.2f), 0.6f);
        }
        return doorX;
    }

    // ---------------------------------------------------------------- flats and towers

    public static void Flats(Kit k, Lot lot, Building b, int floors)
    {
        var r = new Kit.Dice(b.Seed);
        var brick = r.Pick(Kit.Bricks);
        var accent = r.Pick(Kit.Accents);
        float w = k.W, d = k.D, fh = 3.0f, top = floors * fh + 0.4f;
        k.Box(0, 0, 0, w, d, top, brick);
        float core = w * r.Pick(new[] { 0.25f, 0.5f, 0.75f });
        k.Box(core - 1.7f, -0.5f, 0, core + 1.7f, 0.2f, top + 1.0f, accent);
        int bays = Math.Max(2, (int)(w / 4f));
        for (int f = 0; f < floors; f++)
        {
            float z = f * fh + 0.9f;
            for (int i = 0; i < bays; i++)
            {
                float x = (i + 0.5f) * w / bays;
                if (Math.Abs(x - core) < 2.3f) continue;
                k.Window(0, x, z, 1.9f, 1.6f, W.Modern, Kit.Anthracite, Lit(b.Seed + (uint)f, i), Kit.Anthracite);
                k.Window(2, x, z, 1.9f, 1.6f, W.Modern, Kit.Anthracite, Lit(b.Seed + (uint)f + 7, i), Kit.Anthracite);
                if (f > 0 && i % 2 == 0)
                {
                    k.OutBox(0, x - 1.4f, x + 1.4f, z - 0.95f, z - 0.77f, 1.5f, Kit.Coping);
                    k.OnWall(0, x - 1.4f, x + 1.4f, z - 0.77f, z + 0.25f, 1.48f, new Color("9fb9c8"));
                }
            }
            int sideBays = Math.Max(1, (int)(d / 4.5f));
            for (int i = 0; i < sideBays; i++)
            {
                float y = (i + 0.5f) * d / sideBays;
                k.Window(1, y, z, 1.4f, 1.5f, W.Modern, Kit.Anthracite, Lit(b.Seed + (uint)f + 3, i), null);
                k.Window(3, y, z, 1.4f, 1.5f, W.Modern, Kit.Anthracite, Lit(b.Seed + (uint)f + 5, i), null);
            }
        }
        k.Door(0, core, Kit.Anthracite, Kit.Anthracite, DS.Glazed, 1.6f, 2.4f, -0.5f, false);
        k.OutBox(0, core - 1.9f, core + 1.9f, 2.7f, 2.9f, 1.6f, accent, -0.5f);
        k.FlatRoof(0, 0, w, d, top, Pal.RoofFlat, r.Chance(0.5f) ? accent : brick);
        if (r.Chance(0.6f))
            for (int i = 0; i < (int)(w / 2.4f) - 1; i++)
                k.Box(1.2f + i * 2.4f, d * 0.35f, top + 0.1f, 3.0f + i * 2.4f, d * 0.35f + 3, top + 0.25f, Kit.Solar);
    }

    public static void Tower(Kit k, Lot lot, Building b, int floors, float fh)
    {
        var r = new Kit.Dice(b.Seed);
        var conc = r.Chance(0.5f) ? Pal.Concrete : Pal.Stone;
        var panel = r.Pick(new[] { Pal.Teal, Pal.Mustard, new Color("c8382e"), new Color("4b6a9a"), new Color("d27a4a") });
        float w = k.W, d = k.D, top = floors * fh + 0.4f;
        k.Box(0, 0, 0, w, d, top, conc);
        int bays = Math.Max(3, (int)(w / 3.2f)), sideBays = Math.Max(3, (int)(d / 3.2f));
        for (int f = 0; f < floors; f++)
        {
            float z = f * fh + 0.8f;
            for (int i = 0; i < bays; i++)
            {
                float x = (i + 0.5f) * w / bays;
                k.Window(0, x, z, 1.8f, 1.4f, W.Modern, Kit.White, Lit(b.Seed + (uint)f, i), null);
                k.Window(2, x, z, 1.8f, 1.4f, W.Modern, Kit.White, Lit(b.Seed + (uint)f + 9, i), null);
            }
            for (int i = 0; i < sideBays; i++)
            {
                float y = (i + 0.5f) * d / sideBays;
                k.Window(1, y, z, 1.8f, 1.4f, W.Modern, Kit.White, Lit(b.Seed + (uint)f + 3, i), null);
                k.Window(3, y, z, 1.8f, 1.4f, W.Modern, Kit.White, Lit(b.Seed + (uint)f + 5, i), null);
            }
            // balconies in coloured panels up the middle of the front
            if (f > 0)
            {
                k.OutBox(0, w * 0.32f, w * 0.68f, f * fh, f * fh + 0.15f, 1.3f, Kit.Coping);
                k.OutBox(0, w * 0.32f, w * 0.68f, f * fh + 0.15f, f * fh + 1.1f, 0.08f, panel, float.NaN, 1.22f);
            }
            // floor bands
            k.OnWall(0, 0, w, f * fh, f * fh + 0.2f, 0.02f, conc.Darkened(0.08f));
        }
        k.FlatRoof(0, 0, w, d, top, Pal.RoofFlat, conc.Darkened(0.05f), 0.6f);
        k.Box(w / 2 - 3f, d / 2 - 2.5f, top, w / 2 + 3f, d / 2 + 2.5f, top + 3f, conc.Darkened(0.1f));
        k.Door(0, w / 2, Kit.Anthracite, Kit.Anthracite, DS.Glazed, 2.4f, 2.6f, float.NaN, false);
        k.OutBox(0, w / 2 - 2.2f, w / 2 + 2.2f, 2.9f, 3.15f, 2.2f, panel);
    }

    // ---------------------------------------------------------------- gardens

    /// <summary>Bins, sheds, fences and patios: the bits around a house. kit is set to the lot.</summary>
    public static void Garden(Kit lotKit, Lot lot, Building b, float setback, float houseDepth, float doorU)
    {
        var r = new Kit.Dice(b.Seed ^ 0xA5A5u);
        float w = lotKit.W, d = lotKit.D;
        float back = setback + houseDepth;
        // patio behind the house, a fence round the back garden
        lotKit.Box(0.4f, back, 0.02f, w - 0.4f, Math.Min(d - 0.5f, back + 2.6f), 0.05f, new Color("cfc8ba"));
        lotKit.Box(0, d - 0.08f, 0, w, d, 1.5f, Kit.Fence);
        if (b.Style != Style.Terrace || lot.Index % 2 == 0) lotKit.Box(w - 0.08f, back, 0, w, d, 1.5f, Kit.Fence);
        if (b.Style != Style.Terrace && r.Chance(0.5f) && d - back > 6)
        {
            float sx = r.Range(1.2f, w - 3.4f);
            var shed = r.Pick(new[] { new Color("7d6a52"), new Color("5f7f78"), new Color("8c9aa0") });
            lotKit.Box(sx, d - 2.4f, 0, sx + 2.2f, d - 0.6f, 2.0f, shed);
            lotKit.Box(sx - 0.15f, d - 2.55f, 2.0f, sx + 2.35f, d - 0.45f, 2.12f, Kit.Felt);
        }
        // wheelie bins by the front path: black, green, blue, brown
        var bins = new[] { new Color("2b2d31"), new Color("3d7a4a"), new Color("2f5f9e"), new Color("7a5232") };
        int n = 1 + r.Int(3);
        float bu = doorU > w / 2 ? doorU - 1.4f : doorU + 1.0f;
        float bv = Math.Max(0.6f, setback - 1.0f);
        for (int i = 0; i < n; i++)
            Models.Place(lotKit.Mb, "props", "prop_wheeliebin", lotKit.P2(bu + (doorU > w / 2 ? -i : i) * 0.68f, bv), lotKit.G, -lotKit.Y, 1f, bins[(r.Int(4) + i) % 4]);
    }
}
