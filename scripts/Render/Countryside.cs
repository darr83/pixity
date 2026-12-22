using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.World;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>
/// The patchwork of fields, woods and river banks that covers the valley. It is worked out from the seed
/// alone, so it is the same every time and nothing about it needs saving. Fields the town has reached
/// turn to plain grass.
/// </summary>
public sealed class Countryside
{
    public const float FieldW = 118, FieldH = 84;
    readonly City _c;
    readonly ValueNoise _noise;
    Terrain T => _c.Terrain;
    readonly HashSet<long> _built = new();

    public Countryside(City city) { _c = city; _noise = new ValueNoise(city.Settings.Seed + 99); }

    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;

    /// <summary>Field coordinates: the whole part names the field, the fraction is how far across it.</summary>
    public SV2 FieldAt(SV2 p)
    {
        float u = p.X / 105f, v = p.Y / 105f;
        float x = p.X + _noise.Noise(u, v) * 20, y = p.Y + _noise.Noise(u + 7, v) * 20;
        // turn the grid a little so hedges don't run square to the map
        float rx = x * 0.94f + y * 0.34f, ry = -x * 0.34f + y * 0.94f;
        // every other row is offset, like brickwork, so hedges meet at T junctions
        float fy = ry / FieldH;
        return new SV2(rx / FieldW + (((int)MathF.Floor(fy) & 1) == 0 ? 0 : 0.5f), fy);
    }

    public bool Woodland(SV2 p, float h) => h > 11 && _noise.Fbm(p.X / T.Size * 9, p.Y / T.Size * 9, 3) > 0.58f;

    /// <summary>Clumps of trees on the lower ground, away from the woods.</summary>
    public bool Copse(SV2 p) => _noise.Noise(p.X / 70f + 31, p.Y / 70f + 17) > 0.66f;

    public bool Farmed(SV2 p, float h) => h > T.WaterLevel + 2.6f && !Woodland(p, h);

    int _seen;

    /// <summary>Marks the fields the town has built on. Only looks at lots made since the last call. Returns the fields that are new.</summary>
    public List<long> Claim()
    {
        var fresh = new List<long>();
        for (; _seen < _c.Zones.Lots.Count; _seen++)
        {
            var lot = _c.Zones.Lots[_seen];
            if (!lot.Alive) continue;
            foreach (var q in lot.Corners)
            {
                var f = FieldAt(q);
                long k = Key((int)MathF.Floor(f.X), (int)MathF.Floor(f.Y));
                if (_built.Add(k)) fresh.Add(k);
            }
        }
        return fresh;
    }

    /// <summary>0 or 1: is this point in a field under crops, and what colour is the ground?</summary>
    public (Color colour, bool crop) Ground(SV2 p, float h, float slope)
    {
        float clump = _noise.Noise(p.X / 60f, p.Y / 60f);
        var grass = Pal.GrassD.Lerp(Pal.GrassL, Mathf.Clamp(clump * 1.2f - 0.1f, 0, 1));
        if (Woodland(p, h)) return (Pal.Forest, false);
        if (slope > 0.32f || !Farmed(p, h)) return (grass, false);
        var f = FieldAt(p);
        int fx = (int)MathF.Floor(f.X), fy = (int)MathF.Floor(f.Y);
        if (_built.Contains(Key(fx, fy))) return (grass, false);
        return (Rng.Hash(fx, fy, 3) % 14) switch
        {
            0 => (Pal.Rape, true), 1 or 2 => (Pal.Wheat, true), 3 => (Pal.Plough, true), 4 or 5 => (Pal.GrassL.Lerp(Pal.Wheat, 0.25f), false),
            6 or 7 => (Pal.GrassD, false), 8 => (Pal.GrassDD.Lerp(Pal.GrassD, 0.5f), true), _ => (grass, false),
        };
    }
}
