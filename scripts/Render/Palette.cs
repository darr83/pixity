using Godot;

namespace MillbrookGame.Render;

/// <summary>The clean-style colour set (sRGB). Meshes use these as vertex colours; the scene's lights do the shading.</summary>
public static class Pal
{
    static Color C(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);
    static Color H(string hex) => new(hex);
    /// <summary>Vertex alphas that tell world.gdshader what a surface is made of.</summary>
    public const float BrickA = 0.96f, TileA = 0.85f, GlassA = 0.75f;
    static Color S(string hex, float a) => new(new Color(hex), a);

    public static readonly Color Grass = H("83a862"), GrassL = H("90b26c"), GrassD = H("749c58"), GrassDD = H("5f8a4c");
    public static readonly Color Forest = H("4f7a4a"), ForestD = H("3f6840");
    public static readonly Color Water = H("4d8cb8"), WaterL = H("84b4d4"), WaterD = H("3a6f96");
    public static readonly Color Sand = H("d9cba0"), Mud = H("8f7f66"), Rock = H("9a968e");
    public static readonly Color Asphalt = H("55595f"), AsphaltL = H("686c72"), Pave = H("c6c2ba"), PaveD = H("aeaba4");
    public static readonly Color Mark = H("f2f2ee"), Yellow = H("e8c34a");
    public static readonly Color Lawn = H("82ad5a"), Lawn2 = H("78a052"), Hedge = H("4f7a43"), Drive = H("b8b0a2"), Path = H("d8d2c4");
    public static readonly Color Dirt = H("b99a74"), DirtD = H("9c7f5e");
    public static readonly Color Brick = S("b5654a", BrickA), BrickD = S("8f4e3e", BrickA), Render = H("f0ebe1"), RenderD = H("d8d0c2");
    public static readonly Color Buff = S("d9b48a", BrickA), Slate = S("4a5260", TileA), SlateD = S("3e4552", TileA), Tile = S("b4573c", TileA), TileD = S("8f4530", TileA);
    public static readonly Color Stone = H("cfc8ba"), StoneD = H("a9a297"), Concrete = H("d6d3cc"), RoofFlat = H("9a9c9f");
    public static readonly Color Glass = S("3a4c60", GlassA), Lit = H("ffe08a"), Door = H("3a3d42");
    public static readonly Color Trunk = H("6b5240"), Leaf = H("5e8a45"), LeafL = H("86a85a"), LeafD = H("4f7a43");
    public static readonly Color Rape = H("e8cf52"), Wheat = H("d8c08a"), Plough = H("9a7a5c");
    public static readonly Color Bus = H("c8382e"), Zone = H("50e68c"), White = H("f4f4f0"), Ink = H("1d1f24");
    public static readonly Color Teal = H("3d8f86"), Navy = H("2f4a73"), Mustard = H("e0b040"), Plum = H("7b3b5b"), Scaffold = H("c9a25a");
    public static readonly Color Siren = H("3a6cff"), Hivis = H("e6e94a"), Flame = H("ff7828");
    /// <summary>Line colours for buses and trams, by Line.Color.</summary>
    public static readonly Color[] Lines = { C(42, 160, 150), C(210, 52, 60), C(236, 178, 40), C(46, 70, 140), C(150, 72, 112), C(90, 180, 70), C(240, 120, 40), C(70, 120, 255) };

    public static readonly Color[] Cars = { H("e9e9e6"), H("2a2c30"), H("d9443a"), H("2c5ea8"), H("8f979e"), H("4f9a72"), H("e0b23a"), H("a7aeb4"), H("c9cdd2"), H("7a2a30"), H("5f93cc"), H("b8a48a") };
}
