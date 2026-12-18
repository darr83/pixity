using Godot;
using Millbrook;
using Millbrook.World;

namespace MillbrookGame.Render;

/// <summary>Terrain chunks: flat-shaded cells coloured as grass, banks, rock, hedged fields and woodland.</summary>
public partial class TerrainView : Node3D
{
    City _city;
    Terrain T => _city.Terrain;
    MeshInstance3D[] _chunks;
    ValueNoise _noise;
    Material _mat;
    MeshInstance3D _water;
    public ShaderMaterial WaterMat;

    public void Setup(City city, Material mat)
    {
        _city = city;
        _mat = mat;
        _noise = new ValueNoise(city.Settings.Seed + 99);
        foreach (var c in GetChildren()) c.QueueFree();
        int n = T.ChunksPerSide;
        _chunks = new MeshInstance3D[n * n];
        for (int i = 0; i < _chunks.Length; i++)
        {
            _chunks[i] = new MeshInstance3D { MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_chunks[i]);
        }
        System.Array.Fill(T.DirtyChunks, true);

        // one big water plane: anything below the water level is river or lake
        WaterMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
        _water = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(T.Size, T.Size), SubdivideWidth = 0, SubdivideDepth = 0 },
            MaterialOverride = WaterMat,
            Position = new Vector3(T.Size / 2, T.WaterLevel - 0.15f, T.Size / 2),
        };
        AddChild(_water);
        UpdateDirty(int.MaxValue);
    }

    /// <summary>Re-meshes changed chunks; at most 'budget' per call.</summary>
    public void UpdateDirty(int budget = 6)
    {
        int n = T.ChunksPerSide;
        for (int i = 0; i < _chunks.Length && budget > 0; i++)
        {
            if (!T.DirtyChunks[i]) continue;
            T.DirtyChunks[i] = false;
            BuildChunk(i % n, i / n);
            budget--;
        }
    }

    void BuildChunk(int cx, int cy)
    {
        var mb = new MeshBuilder();
        int x0 = cx * Terrain.ChunkCells, y0 = cy * Terrain.ChunkCells;
        int x1 = System.Math.Min(T.Cells, x0 + Terrain.ChunkCells), y1 = System.Math.Min(T.Cells, y0 + Terrain.ChunkCells);
        float cs = T.CellSize;
        for (int iy = y0; iy < y1; iy++)
        for (int ix = x0; ix < x1; ix++)
        {
            float h00 = T.Get(ix, iy), h10 = T.Get(ix + 1, iy), h01 = T.Get(ix, iy + 1), h11 = T.Get(ix + 1, iy + 1);
            var a = new Vector3(ix * cs, h00, iy * cs);
            var b = new Vector3((ix + 1) * cs, h10, iy * cs);
            var c = new Vector3((ix + 1) * cs, h11, (iy + 1) * cs);
            var d = new Vector3(ix * cs, h01, (iy + 1) * cs);
            var col = CellColour(ix, iy, h00, h10, h01, h11);
            // CCW seen from above
            mb.Tri(a, d, c, col);
            mb.Tri(a, c, b, col);
        }
        _chunks[cy * T.ChunksPerSide + cx].Mesh = mb.Commit();
    }

    Color CellColour(int ix, int iy, float h00, float h10, float h01, float h11)
    {
        float hmin = Mathf.Min(Mathf.Min(h00, h10), Mathf.Min(h01, h11));
        float hmax = Mathf.Max(Mathf.Max(h00, h10), Mathf.Max(h01, h11));
        float h = (h00 + h10 + h01 + h11) * 0.25f;
        float wl = T.WaterLevel;
        if (hmax < wl) return Pal.Mud;
        if (hmin < wl + 0.5f) return Pal.Sand;
        float slope = (hmax - hmin) / T.CellSize;
        if (slope > 0.55f) return Pal.Rock;
        uint hash = Millbrook.Core.Rng.Hash(ix, iy, 7);
        float x = ix * T.CellSize, y = iy * T.CellSize;
        float u = x / T.Size, v = y / T.Size;
        // woodland on higher ground
        float wood = _noise.Fbm(u * 9, v * 9, 3);
        if (h > 11 && wood > 0.58f) return (hash % 5 == 0) ? Pal.ForestD : Pal.Forest;
        // hedged patchwork fields on the hillsides
        if (h > 8.5f && slope < 0.3f)
        {
            float jx = (_noise.Noise(u * 20, v * 20) - 0.5f) * 30, jy = (_noise.Noise(u * 20 + 7, v * 20) - 0.5f) * 30;
            float fx = (x + jx) / 90f, fy = (y + jy) / 64f;
            int fieldX = Mathf.FloorToInt(fx), fieldY = Mathf.FloorToInt(fy);
            float bx = fx - fieldX, by = fy - fieldY;
            if (bx < 0.05f || by < 0.07f) return Pal.Hedge;
            uint fh = Millbrook.Core.Rng.Hash(fieldX, fieldY, 3) % 9;
            return fh switch
            {
                0 => Pal.Rape, 1 or 2 => Pal.Wheat, 3 => Pal.Plough, 4 => Pal.GrassL,
                _ => (hash % 7 == 0) ? Pal.GrassD : Pal.Grass,
            };
        }
        // soft clumps rather than a checkerboard
        float clump = _noise.Noise(x / 23f, y / 23f);
        if (clump > 0.8f && hash % 4 == 0) return Pal.GrassL;
        if (clump < 0.2f && hash % 4 == 0) return Pal.GrassD;
        return Pal.Grass;
    }
}
