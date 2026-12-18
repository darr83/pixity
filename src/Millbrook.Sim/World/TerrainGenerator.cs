using System.Numerics;
using Millbrook.Core;

namespace Millbrook.World;

/// <summary>
/// Makes a starting map: hills to the north, a meandering river, a lake and a broad,
/// gently rolling valley floor in the middle where a town can grow.
/// </summary>
public static class TerrainGenerator
{
    public sealed class Result
    {
        public Terrain Terrain;
        public Polyline River;
        public Vector2 LakeCentre;
        public Vector2 LakeRadii;
    }

    public static Result Generate(ulong seed, int cells = 512, float cellSize = 4f)
    {
        var t = new Terrain(cells, cellSize);
        var rng = new Rng(seed);
        float size = t.Size;
        var noise = new ValueNoise(seed);

        // River: enters top-right, meanders down to the bottom-left.
        var riverPts = new List<Vector2>();
        int n = 14;
        for (int i = 0; i <= n; i++)
        {
            float f = i / (float)n;
            float x = size * (0.95f - 0.95f * f) + MathF.Sin(f * 7.5f + rng.Range(0, 0.3f)) * size * 0.05f;
            float y = size * (0.06f + 0.55f * f + 0.25f * f * f) + MathF.Cos(f * 5f) * size * 0.03f;
            riverPts.Add(new Vector2(x, y));
        }
        var river = new Polyline(SmoothChaikin(riverPts, 3).ToArray());
        var lakeC = new Vector2(size * 0.2f, size * 0.22f);
        var lakeR = new Vector2(size * 0.07f, size * 0.045f);

        for (int iy = 0; iy <= cells; iy++)
        for (int ix = 0; ix <= cells; ix++)
        {
            float x = ix * cellSize, y = iy * cellSize;
            float u = x / size, v = y / size;
            // base: rolling ground, rising strongly toward the north edge
            float h = 4f + noise.Fbm(u * 6, v * 6, 4) * 6f;
            float north = MathF.Max(0, 0.42f - v) / 0.42f;
            h += north * north * 55f * (0.6f + 0.8f * noise.Fbm(u * 3 + 10, v * 3, 3));
            h += MathF.Max(0, u - 0.8f) * 60f * noise.Fbm(u * 4, v * 4 + 5, 2); // eastern ridge
            // valley floor in the town area is gentler
            float townDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.52f, 0.62f));
            float calm = Math.Clamp((townDist - 0.12f) / 0.25f, 0, 1);
            h = 3f + (h - 3f) * (0.25f + 0.75f * calm);

            // carve river valley
            float dr = river.Closest(new Vector2(x, y), out _);
            float bed = 16f, bank = 90f;
            if (dr < bank)
            {
                float k = dr < bed ? 0 : (dr - bed) / (bank - bed);
                k = k * k * (3 - 2 * k);
                float riverH = dr < bed ? -2.2f + dr / bed * 1.6f : 0.6f;
                h = riverH + (h - riverH) * k;
            }
            // lake basin
            var dl = new Vector2((x - lakeC.X) / lakeR.X, (y - lakeC.Y) / lakeR.Y);
            float ld = dl.Length();
            if (ld < 1.6f)
            {
                float k = ld < 1f ? 0 : (ld - 1f) / 0.6f;
                k = k * k * (3 - 2 * k);
                float lakeH = -2.5f + ld * 1.5f;
                h = MathF.Min(h, lakeH + (h - lakeH) * k);
            }
            t.H[iy * t.Stride + ix] = h;
        }
        Array.Fill(t.DirtyChunks, true);
        return new Result { Terrain = t, River = river, LakeCentre = lakeC, LakeRadii = lakeR };
    }

    static List<Vector2> SmoothChaikin(List<Vector2> pts, int iterations)
    {
        for (int k = 0; k < iterations; k++)
        {
            var o = new List<Vector2> { pts[0] };
            for (int i = 0; i < pts.Count - 1; i++)
            {
                o.Add(Vector2.Lerp(pts[i], pts[i + 1], 0.25f));
                o.Add(Vector2.Lerp(pts[i], pts[i + 1], 0.75f));
            }
            o.Add(pts[^1]);
            pts = o;
        }
        return pts;
    }
}

/// <summary>Smooth value noise with octaves; deterministic per seed.</summary>
public sealed class ValueNoise
{
    readonly float[] _v = new float[256];
    readonly int[] _p = new int[512];

    public ValueNoise(ulong seed)
    {
        var r = new Rng(seed ^ 0xABCDEF);
        for (int i = 0; i < 256; i++) { _v[i] = r.NextFloat() * 2 - 1; _p[i] = i; }
        for (int i = 255; i > 0; i--) { int j = r.Next(i + 1); (_p[i], _p[j]) = (_p[j], _p[i]); }
        for (int i = 0; i < 256; i++) _p[256 + i] = _p[i];
    }

    float Lattice(int x, int y) => _v[_p[_p[x & 255] + (y & 255)]];

    public float Noise(float x, float y)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        float a = Lattice(ix, iy), b = Lattice(ix + 1, iy), c = Lattice(ix, iy + 1), d = Lattice(ix + 1, iy + 1);
        return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fy;
    }

    public float Fbm(float x, float y, int oct)
    {
        float s = 0, amp = 0.5f, f = 1, norm = 0;
        for (int i = 0; i < oct; i++) { s += amp * Noise(x * f, y * f); norm += amp; amp *= 0.5f; f *= 2.03f; }
        return s / norm * 0.5f + 0.5f; // 0..1
    }
}
