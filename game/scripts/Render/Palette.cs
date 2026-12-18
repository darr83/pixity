using Godot;

namespace MillbrookGame.Render;

/// <summary>The fixed modern pixel palette. Meshes use these as vertex colours; the post shader snaps to them.</summary>
public static class Pal
{
    static Color C(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);

    public static readonly Color Grass = C(104, 168, 76), GrassL = C(126, 186, 88), GrassD = C(84, 146, 70), GrassDD = C(60, 112, 62);
    public static readonly Color Forest = C(46, 96, 64), ForestD = C(34, 74, 56);
    public static readonly Color Water = C(58, 128, 204), WaterL = C(110, 180, 236), WaterD = C(42, 98, 176);
    public static readonly Color Sand = C(214, 198, 146), Mud = C(150, 128, 92), Rock = C(140, 136, 128);
    public static readonly Color Asphalt = C(74, 80, 98), AsphaltL = C(92, 98, 118), Pave = C(178, 182, 190), PaveD = C(150, 154, 166);
    public static readonly Color Mark = C(240, 236, 222), Yellow = C(244, 196, 64);
    public static readonly Color Lawn = C(140, 200, 96), Lawn2 = C(128, 190, 88), Hedge = C(56, 112, 64), Drive = C(198, 186, 166), Path = C(214, 204, 186);
    public static readonly Color Dirt = C(196, 160, 112), DirtD = C(170, 136, 96);
    public static readonly Color Brick = C(184, 86, 66), BrickD = C(140, 62, 54), Render = C(234, 228, 216), RenderD = C(192, 186, 178);
    public static readonly Color Buff = C(214, 190, 150), Slate = C(100, 108, 136), SlateD = C(76, 84, 110), Tile = C(196, 104, 76), TileD = C(150, 74, 60);
    public static readonly Color Stone = C(196, 190, 176), StoneD = C(152, 146, 136), Concrete = C(210, 206, 198), RoofFlat = C(120, 126, 140);
    public static readonly Color Glass = C(156, 206, 236), Lit = C(255, 224, 140), Door = C(52, 44, 52);
    public static readonly Color Trunk = C(108, 78, 58), Leaf = C(62, 140, 72), LeafL = C(96, 172, 82), LeafD = C(40, 102, 60);
    public static readonly Color Rape = C(236, 210, 70), Wheat = C(214, 186, 112), Plough = C(150, 112, 80);
    public static readonly Color Bus = C(214, 50, 52), Zone = C(80, 230, 140), White = C(250, 250, 250), Ink = C(24, 28, 40);
    public static readonly Color Teal = C(56, 160, 150), Navy = C(60, 80, 130), Mustard = C(224, 172, 64), Plum = C(150, 72, 112), Scaffold = C(196, 150, 70);
    public static readonly Color Siren = C(70, 120, 255), Hivis = C(220, 240, 60), Flame = C(255, 120, 40);
    /// <summary>Line colours for buses and trams, by Line.Color.</summary>
    public static readonly Color[] Lines = { C(42, 160, 150), C(210, 52, 60), C(236, 178, 40), C(46, 70, 140), C(150, 72, 112), C(90, 180, 70), C(240, 120, 40), C(70, 120, 255) };

    public static readonly Color[] Cars = { C(230, 230, 236), C(50, 60, 80), C(200, 60, 60), C(60, 120, 200), C(236, 190, 60), C(120, 130, 140), C(40, 150, 130), C(150, 60, 110) };

    /// <summary>The palette sent to the post shader: each base colour at the toon light bands.</summary>
    public static Vector3[] PostPalette()
    {
        var bases = new[] { Grass, GrassL, GrassD, GrassDD, Forest, ForestD, Water, WaterL, WaterD, Sand, Mud, Rock, Asphalt, Pave, Mark, Yellow,
                            Lawn, Hedge, Drive, Dirt, Brick, Render, Buff, Slate, Tile, Stone, Concrete, RoofFlat, Glass, Lit, Door, Trunk, Leaf, LeafL,
                            Rape, Wheat, Plough, Bus, Zone, White, Ink, Teal, Navy, Mustard, Plum, Scaffold, Siren, Hivis, Flame, Lines[0], Lines[1], Lines[2], Lines[3], Lines[5], Lines[6] };
        var list = new List<Vector3>();
        foreach (var b in bases)
        {
            foreach (var k in new[] { 1.0f, 0.86f, 0.72f })
            {
                if (list.Count >= 192) break;
                if (k < 1 && (b == White || b == Ink || b == Lit || b == Zone || b == Siren || b == Flame)) continue;
                list.Add(new Vector3(b.R * k, b.G * k, b.B * k));
            }
        }
        return list.ToArray();
    }
}
