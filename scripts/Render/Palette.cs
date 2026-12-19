using Godot;

namespace MillbrookGame.Render;

/// <summary>The clean-style colour set (sRGB). Meshes use these as vertex colours; the scene's lights do the shading.</summary>
public static class Pal
{
    static Color C(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);
    static Color H(string hex) => new(hex);

    public static readonly Color Grass = H("8cb369"), GrassL = H("9cc078"), GrassD = H("7aa35c"), GrassDD = H("5f8a4c");
    public static readonly Color Forest = H("4f7a4a"), ForestD = H("3f6840");
    public static readonly Color Water = H("4d8cb8"), WaterL = H("84b4d4"), WaterD = H("3a6f96");
    public static readonly Color Sand = H("d9cba0"), Mud = H("8f7f66"), Rock = H("9a968e");
    public static readonly Color Asphalt = H("55595f"), AsphaltL = H("686c72"), Pave = H("d4d0c8"), PaveD = H("b9b6af");
    public static readonly Color Mark = H("f2f2ee"), Yellow = H("e8c34a");
    public static readonly Color Lawn = H("82ad5a"), Lawn2 = H("78a052"), Hedge = H("4f7a43"), Drive = H("c4bcae"), Path = H("d8d2c4");
    public static readonly Color Dirt = H("b99a74"), DirtD = H("9c7f5e");
    public static readonly Color Brick = H("b5654a"), BrickD = H("8f4e3e"), Render = H("f0ebe1"), RenderD = H("d8d0c2");
    public static readonly Color Buff = H("d9b48a"), Slate = H("4a5260"), SlateD = H("3e4552"), Tile = H("b4573c"), TileD = H("8f4530");
    public static readonly Color Stone = H("cfc8ba"), StoneD = H("a9a297"), Concrete = H("d6d3cc"), RoofFlat = H("9a9c9f");
    public static readonly Color Glass = H("3a4c60"), Lit = H("ffe08a"), Door = H("3a3d42");
    public static readonly Color Trunk = H("6b5240"), Leaf = H("5e8a45"), LeafL = H("86a85a"), LeafD = H("4f7a43");
    public static readonly Color Rape = H("e8cf52"), Wheat = H("d8c08a"), Plough = H("9a7a5c");
    public static readonly Color Bus = H("c8382e"), Zone = H("50e68c"), White = H("f4f4f0"), Ink = H("1d1f24");
    public static readonly Color Teal = H("3d8f86"), Navy = H("2f4a73"), Mustard = H("e0b040"), Plum = H("7b3b5b"), Scaffold = H("c9a25a");
    public static readonly Color Siren = H("3a6cff"), Hivis = H("e6e94a"), Flame = H("ff7828");
    /// <summary>Line colours for buses and trams, by Line.Color.</summary>
    public static readonly Color[] Lines = { C(42, 160, 150), C(210, 52, 60), C(236, 178, 40), C(46, 70, 140), C(150, 72, 112), C(90, 180, 70), C(240, 120, 40), C(70, 120, 255) };

    public static readonly Color[] Cars = { H("e9e9e6"), H("2a2c30"), H("d9443a"), H("2c5ea8"), H("8f979e"), H("3d7a5c"), H("e0b23a"), H("6f3e8c"), H("c9cdd2"), H("7a2a30"), H("1f3a5f"), H("b8a48a") };
}
