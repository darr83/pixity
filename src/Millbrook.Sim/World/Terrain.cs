using System.Numerics;
using Millbrook.Core;

namespace Millbrook.World;

/// <summary>
/// Heightfield terrain. Heights are stored per vertex on a square grid starting at (0,0).
/// Water is a single global level: any ground below it is river, lake or sea.
/// </summary>
public sealed class Terrain
{
    public const int ChunkCells = 32;
    public readonly int Cells;      // cells per side
    public readonly float CellSize; // metres
    public readonly float[] H;      // (Cells+1)^2 heights
    public float WaterLevel = 0f;
    public readonly bool[] DirtyChunks;
    public int Version;

    public Terrain(int cells = 512, float cellSize = 4f)
    {
        Cells = cells;
        CellSize = cellSize;
        H = new float[(cells + 1) * (cells + 1)];
        DirtyChunks = new bool[ChunksPerSide * ChunksPerSide];
    }

    public float Size => Cells * CellSize;
    public int ChunksPerSide => (Cells + ChunkCells - 1) / ChunkCells;
    public int Stride => Cells + 1;

    public float Get(int ix, int iy) => H[Math.Clamp(iy, 0, Cells) * Stride + Math.Clamp(ix, 0, Cells)];

    public void Set(int ix, int iy, float h)
    {
        if (ix < 0 || iy < 0 || ix > Cells || iy > Cells) return;
        H[iy * Stride + ix] = h;
        MarkDirty(ix, iy);
    }

    void MarkDirty(int ix, int iy)
    {
        int cx = Math.Min(ix / ChunkCells, ChunksPerSide - 1), cy = Math.Min(iy / ChunkCells, ChunksPerSide - 1);
        DirtyChunks[cy * ChunksPerSide + cx] = true;
        // vertices on a chunk border belong to two chunks
        if (ix % ChunkCells == 0 && cx > 0) DirtyChunks[cy * ChunksPerSide + cx - 1] = true;
        if (iy % ChunkCells == 0 && cy > 0) DirtyChunks[(cy - 1) * ChunksPerSide + cx] = true;
        if (ix % ChunkCells == 0 && iy % ChunkCells == 0 && cx > 0 && cy > 0) DirtyChunks[(cy - 1) * ChunksPerSide + cx - 1] = true;
        Version++;
    }

    public float HeightAt(Vector2 p) => HeightAt(p.X, p.Y);

    public float HeightAt(float x, float y)
    {
        float fx = Math.Clamp(x / CellSize, 0, Cells - 0.0001f), fy = Math.Clamp(y / CellSize, 0, Cells - 0.0001f);
        int ix = (int)fx, iy = (int)fy;
        float tx = fx - ix, ty = fy - iy;
        float a = Get(ix, iy), b = Get(ix + 1, iy), c = Get(ix, iy + 1), d = Get(ix + 1, iy + 1);
        return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
    }

    public bool IsWater(Vector2 p) => HeightAt(p) < WaterLevel + 0.05f;

    public bool InBounds(Vector2 p, float margin = 0) =>
        p.X >= margin && p.Y >= margin && p.X <= Size - margin && p.Y <= Size - margin;

    /// <summary>Rise per metre between the highest and lowest corner around p.</summary>
    public float Slope(Vector2 p)
    {
        float d = CellSize;
        float hx = HeightAt(p.X + d, p.Y) - HeightAt(p.X - d, p.Y);
        float hy = HeightAt(p.X, p.Y + d) - HeightAt(p.X, p.Y - d);
        return MathF.Sqrt(hx * hx + hy * hy) / (2 * d);
    }

    /// <summary>Levels ground under a quad (a lot or building) to height h, feathering the edges.</summary>
    public void FlattenPolygon(IReadOnlyList<Vector2> poly, float h, float feather = 4f)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var p in poly) { minX = MathF.Min(minX, p.X); minY = MathF.Min(minY, p.Y); maxX = MathF.Max(maxX, p.X); maxY = MathF.Max(maxY, p.Y); }
        int x0 = (int)((minX - feather) / CellSize), x1 = (int)MathF.Ceiling((maxX + feather) / CellSize);
        int y0 = (int)((minY - feather) / CellSize), y1 = (int)MathF.Ceiling((maxY + feather) / CellSize);
        for (int iy = Math.Max(0, y0); iy <= Math.Min(Cells, y1); iy++)
        for (int ix = Math.Max(0, x0); ix <= Math.Min(Cells, x1); ix++)
        {
            var v = new Vector2(ix * CellSize, iy * CellSize);
            float w;
            if (Geo.PointInPolygon(v, poly)) w = 1;
            else
            {
                float d = Geo.DistToPolygonEdge(v, poly);
                if (d > feather) continue;
                w = 1 - d / feather;
            }
            float cur = Get(ix, iy);
            if (cur < WaterLevel) continue; // never fill rivers by accident
            Set(ix, iy, cur + (h - cur) * w);
        }
    }

    /// <summary>Shapes ground to follow a road: within halfWidth it matches the road height, then blends out.</summary>
    public void FlattenAlong(Polyline path, Func<float, float> heightAtS, float halfWidth, float feather = 6f)
    {
        float r = halfWidth + feather;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var p in path.P) { minX = MathF.Min(minX, p.X); minY = MathF.Min(minY, p.Y); maxX = MathF.Max(maxX, p.X); maxY = MathF.Max(maxY, p.Y); }
        int x0 = Math.Max(0, (int)((minX - r) / CellSize)), x1 = Math.Min(Cells, (int)MathF.Ceiling((maxX + r) / CellSize));
        int y0 = Math.Max(0, (int)((minY - r) / CellSize)), y1 = Math.Min(Cells, (int)MathF.Ceiling((maxY + r) / CellSize));
        for (int iy = y0; iy <= y1; iy++)
        for (int ix = x0; ix <= x1; ix++)
        {
            var v = new Vector2(ix * CellSize, iy * CellSize);
            float d = path.Closest(v, out float s);
            if (d > r) continue;
            float target = heightAtS(s) - 0.15f;
            float cur = Get(ix, iy);
            if (cur < WaterLevel + 0.3f && target > WaterLevel + 1.5f) continue; // bridge: leave the river alone
            float w = d <= halfWidth ? 1 : 1 - (d - halfWidth) / feather;
            Set(ix, iy, cur + (target - cur) * w);
        }
    }

    public void ClearDirty() => Array.Clear(DirtyChunks);
}
