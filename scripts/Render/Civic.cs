using System;
using Godot;
using Millbrook.Core;
using SV2 = System.Numerics.Vector2;
using W = MillbrookGame.Render.Kit.Win;
using DS = MillbrookGame.Render.Kit.DoorStyle;
using E = MillbrookGame.Render.Kit.End;

namespace MillbrookGame.Render;

/// <summary>
/// Building parts for council buildings, built on the same kit as homes and shops so every service
/// gets proper framed windows, doors, plinths, parapets and signs. Quads are in lot order:
/// front-left, front-right, back-right, back-left.
/// </summary>
public static class Civic
{
    static bool Lit(uint seed, int i) => ((seed * 2654435761u >> (i % 27)) & 7) < 2;
    static Color H(string h) => new(h);
    public static readonly Color Plant = H("b9bcc0"), Glass = H("a9c4d0");

    public static Kit K(MeshBuilder mb, SV2[] q, float g) => new Kit(mb).On(q, g);

    /// <summary>Which front windows to leave out on the ground floor.</summary>
    public enum Gap : byte { None, Centre, All }

    /// <summary>A flat-roofed block with framed windows on every floor, floor bands, a plinth, a parapet
    /// and roof plant. Returns the height of its roof.</summary>
    public static float Block(MeshBuilder mb, SV2[] q, float g, int floors, Color wall, uint seed, float fh = 3.4f,
        Color? roof = null, float spacing = 1.6f, W style = W.Modern, Color? frame = null, Gap gap = Gap.Centre)
    {
        var k = K(mb, q, g);
        float top = floors * fh;
        k.Box(0, 0, 0, k.W, k.D, top, wall);
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? k.W : k.D;
            k.OnWall(s, 0, len, 0, 0.45f, 0.02f, Kit.Plinth);
            for (int f = 1; f < floors; f++) k.OnWall(s, 0, len, f * fh - 0.14f, f * fh + 0.06f, 0.02f, wall.Darkened(0.1f));
        }
        Windows(k, floors, fh, seed, spacing, style, frame ?? Kit.Anthracite, gap);
        k.FlatRoof(0, 0, k.W, k.D, top, roof ?? Pal.RoofFlat, Kit.Coping, 0.5f);
        if (k.W > 9 && k.D > 7)
        {
            var r = new Kit.Dice(seed ^ 0x51ED);
            float px = r.Range(0.2f, 0.6f) * k.W, py = r.Range(0.25f, 0.55f) * k.D;
            k.Box(px, py, top, px + 2.6f, py + 1.7f, top + 1.3f, Plant);
            k.Box(px + 3.2f, py + 0.2f, top, px + 4.4f, py + 1.4f, top + 0.9f, Plant.Darkened(0.1f));
        }
        return g + top;
    }

    /// <summary>Evenly spaced windows on all four walls of a kit box.</summary>
    public static void Windows(Kit k, int floors, float fh, uint seed, float spacing, W style, Color frame, Gap gap = Gap.Centre, float z0 = 0)
    {
        float pitch = 1.3f + spacing;
        float h = Math.Clamp(fh * 0.42f, 1.2f, 3.0f), w = Math.Clamp(pitch * 0.55f, 0.8f, 3.4f);
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? k.W : k.D;
            int n = (int)((len - 1.2f) / pitch);
            if (n < 1) continue;
            float start = (len - (n - 1) * pitch) / 2;
            for (int f = 0; f < floors; f++)
                for (int i = 0; i < n; i++)
                {
                    float u = start + i * pitch;
                    if (s == 0 && f == 0 && (gap == Gap.All || gap == Gap.Centre && Math.Abs(u - len / 2) < pitch * 0.7f)) continue;
                    k.Window(s, u, z0 + f * fh + (fh - h) * 0.55f, w, h, style, frame, Lit(seed, f * 31 + s * 7 + i));
                }
        }
    }

    /// <summary>A building with a pitched roof (gables at both ends) and windows on each floor.
    /// Returns the eaves height.</summary>
    public static float Gabled(MeshBuilder mb, SV2[] q, float g, float eave, float rise, Color wall, Color roof, uint seed,
        W style = W.Casement, Color? frame = null, E ends = E.Gable)
    {
        var k = K(mb, q, g);
        k.Box(0, 0, 0, k.W, k.D, eave, wall);
        for (int s = 0; s < 4; s++) k.OnWall(s, 0, s % 2 == 0 ? k.W : k.D, 0, 0.4f, 0.02f, Kit.Plinth);
        k.Roof(0, k.W, 0, k.D, eave, Math.Min(rise, k.D * 0.6f), ends, ends, roof, wall, 0.35f);
        int floors = Math.Max(1, (int)Math.Round(eave / 3.1f));
        float fh = eave / floors;
        Windows(k, floors, fh, seed, 1.5f, style, frame ?? Kit.White);
        return g + eave;
    }

    /// <summary>A portal-frame shed (depots, garages) with its ridge running back from the street, a cladding
    /// stripe, roof lights and a strip of high windows down the sides. Returns the eaves height.</summary>
    public static float Shed(MeshBuilder mb, SV2[] q, float g, float eave, float rise, Color clad, Color roof, uint seed)
    {
        var k = K(mb, q, g);
        float w = k.W, d = k.D;
        k.Box(0, 0, 0, w, d, eave, clad);
        var rk = new Kit(mb).At(k.P2(w / 2, 0), k.Y, k.G);
        rise = Math.Min(rise, w * 0.25f);
        rk.Roof(0, d, -w / 2, w, eave, rise, E.Gable, E.Gable, roof, clad, 0.4f);
        int lights = Math.Max(2, (int)(d / 9));
        for (int i = 0; i < lights; i++)
        {
            float y = d * (i + 0.3f) / lights;
            rk.Slope(true, y, y + d * 0.35f / lights, 0.3f, 0.7f, -w / 2, w, eave, rise, Glass, 0.4f);
            rk.Slope(false, y, y + d * 0.35f / lights, 0.3f, 0.7f, -w / 2, w, eave, rise, Glass, 0.4f);
        }
        k.OnWall(0, 0, w, eave - 1.0f, eave - 0.55f, 0.03f, clad.Darkened(0.25f));
        foreach (int s in new[] { 1, 3 })
        {
            k.OnWall(s, 0, d, 0, 0.6f, 0.02f, Kit.Plinth);
            k.OnWall(s, 1, d - 1, eave - 2.2f, eave - 1.2f, 0.03f, Pal.Glass);
        }
        return g + eave;
    }

    /// <summary>A door on the front wall of quad q: u is 0..1 along the front. Wide doors are roller shutters.</summary>
    public static void Door(MeshBuilder mb, SV2[] q, float g, float u, float h, float w, Color c)
    {
        var k = K(mb, q, g);
        float x = u * k.W;
        if (w >= 2.6f)
        {
            // an appliance-bay or loading door: a coloured frame round a ribbed shutter
            k.OnWall(0, x - w / 2 - 0.25f, x + w / 2 + 0.25f, 0, h + 0.25f, 0.03f, c);
            k.OnWall(0, x - w / 2, x + w / 2, 0, h, 0.05f, H("d4d7db"));
            for (int s = 1; s < (int)(h / 0.45f); s++) k.OnWall(0, x - w / 2, x + w / 2, s * 0.45f, s * 0.45f + 0.04f, 0.07f, H("b4b8bd"));
            return;
        }
        k.Door(0, x, c, Kit.Anthracite, w > 1.4f ? DS.Glazed : DS.Panel, w, h);
        k.OutBox(0, x - w / 2 - 0.7f, x + w / 2 + 0.7f, h + 0.25f, h + 0.45f, 1.4f, Kit.Anthracite);   // entrance canopy
    }

    /// <summary>A freestanding totem sign at the front of a lot: plinth, coloured panel and a white name band.</summary>
    public static void Sign(MeshBuilder mb, SV2 p, SV2 across, float g, Color face)
    {
        var k = new Kit(mb).At(p, across, g);
        k.Box(-1.1f, -0.2f, 0, 1.1f, 0.2f, 0.4f, Kit.Plinth);
        k.Box(-0.9f, -0.1f, 0.4f, 0.9f, 0.1f, 2.0f, face);
        k.Box(-0.8f, -0.12f, 1.35f, 0.8f, 0.12f, 1.8f, Kit.White);
    }
}
