using Godot;
using Millbrook;
using Millbrook.World;

namespace MillbrookGame.Render;

/// <summary>Terrain chunks: low-poly ground with colours blended corner to corner (grass, banks, rock, fields, woodland), and the water.</summary>
public partial class TerrainView : Node3D
{
    City _city;
    Terrain T => _city.Terrain;
    MeshInstance3D[] _chunks;
    public Countryside Land;
    public ShaderMaterial Mat;
    ImageTexture _bed;
    bool _bedDirty;
    MeshInstance3D _water;
    public ShaderMaterial WaterMat;

    public void Setup(City city)
    {
        _city = city;
        Mat ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/terrain.gdshader") };
        Land = new Countryside(city);
        Land.Claim();
        _zonesV = city.Zones.Version;
        foreach (var c in GetChildren()) c.QueueFree();
        int n = T.ChunksPerSide;
        _chunks = new MeshInstance3D[n * n];
        for (int i = 0; i < _chunks.Length; i++)
        {
            _chunks[i] = new MeshInstance3D { MaterialOverride = Mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_chunks[i]);
        }
        System.Array.Fill(T.DirtyChunks, true);

        // one big water plane: anything below the water level is river or lake
        WaterMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
        _water = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = Vector2.One * (T.Size + 2 * Beyond), SubdivideWidth = 0, SubdivideDepth = 0 },
            MaterialOverride = WaterMat,
            Position = new Vector3(T.Size / 2, T.WaterLevel - 0.15f, T.Size / 2),
        };
        _water.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        AddChild(_water);
        _bed = null; UpdateBed();
        WaterMat.SetShaderParameter("size", T.Size); WaterMat.SetShaderParameter("level", T.WaterLevel - 0.15f);
        foreach (var m in new[] { Mat, WaterMat }) m.SetShaderParameter("land_size", T.Size);
        _outside = new MeshInstance3D { MaterialOverride = Mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_outside);
        _outsideRoads = new MeshInstance3D { MaterialOverride = RoadMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_outsideRoads);
        _outsideKey = 0; _outsideRoadsV = (-1, -1);
        UpdateDirty(int.MaxValue);
    }

    // ---------------------------------------------------------------- beyond the map

    /// <summary>How far the scenery carries on past the edge of the map, in metres. The shaders fade it into the haze.</summary>
    public const float Beyond = 480;
    public Material RoadMat;
    public TreeView Trees;
    MeshInstance3D _outside, _outsideRoads;
    int _outsideKey;
    (int, int) _outsideRoadsV;

    /// <summary>
    /// Scenery past the edge of the map: the edge's own heights carried outwards with more fields on them, and
    /// every road and railway that leaves the map running on into the distance. Rebuilt only when what leaves changes.
    /// </summary>
    public void UpdateOutside()
    {
        if (_outsideRoadsV == (_city.Roads.Version, _city.Rail.Net.Version)) return;
        _outsideRoadsV = (_city.Roads.Version, _city.Rail.Net.Version);
        var ends = Ends().ToList();
        int key = ends.Aggregate(17, (k, e) => System.HashCode.Combine(k, (int)e.at.X, (int)e.at.Y, (int)(e.half * 10)));
        if (key == _outsideKey) return;
        _outsideKey = key;

        const float cell = 16;
        int n = (int)(Beyond / cell), inner = (int)(T.Size / cell);
        var land = new MeshBuilder();
        Vector3 V(int ix, int iy) => new(ix * cell, T.HeightAt(ix * cell, iy * cell), iy * cell);
        Color C(int ix, int iy)
        {
            var p = new System.Numerics.Vector2(ix * cell, iy * cell);
            float h = T.HeightAt(p);
            if (h < T.WaterLevel) return Pal.Mud;
            if (h < T.WaterLevel + 0.35f) return Pal.Sand;
            var (col, crop) = Land.Ground(p, h, 0);
            return new Color(col, crop ? 0 : 1);
        }
        for (int y = -n; y < inner + n; y++)
        for (int x = -n; x < inner + n; x++)
        {
            if (x >= 0 && x < inner && y >= 0 && y < inner) continue;
            Vector3 a = V(x, y), b = V(x + 1, y), c = V(x + 1, y + 1), d = V(x, y + 1);
            Color ca = C(x, y), cb = C(x + 1, y), cc = C(x + 1, y + 1), cd = C(x, y + 1);
            land.Tri(a, d, c, ca, cd, cc); land.Tri(a, c, b, ca, cc, cb);
        }
        _outside.Mesh = land.Commit();

        var ways = new MeshBuilder();
        var onward = new List<(System.Numerics.Vector2, System.Numerics.Vector2, float)>();
        foreach (var (at, h, half, rail) in ends)
        {
            // straight out over the nearest edge
            var dir = new[] { (at.X, new System.Numerics.Vector2(-1, 0)), (at.Y, new System.Numerics.Vector2(0, -1)), (T.Size - at.X, new System.Numerics.Vector2(1, 0)), (T.Size - at.Y, new System.Numerics.Vector2(0, 1)) }.MinBy(e => e.Item1);
            float g = h + 0.12f, edge = Mathf.Max(T.HeightAt(at + dir.Item2 * dir.Item1), T.WaterLevel + 1) + 0.25f;
            onward.Add((at, dir.Item2, half));
            if (!rail) Strip(half + 2, -0.03f, Pal.Pave);
            Strip(half + (rail ? 0 : 0.1f), 0, rail ? Pal.PaveD : Pal.Asphalt);
            if (rail) foreach (float o in new[] { -2.5f, -1f, 1f, 2.5f }) Strip(0.12f, 0.1f, Pal.AsphaltL, o);
            else for (float s = 3; s < Beyond * 0.7f; s += 9) Dash(s, 4);

            void Dash(float from, float len)
            {
                float hs = Mathf.Lerp(g, edge, Mathf.Min(1, from / (dir.Item1 + 6))) + 0.05f, he = Mathf.Lerp(g, edge, Mathf.Min(1, (from + len) / (dir.Item1 + 6))) + 0.05f;
                Q(at + dir.Item2 * from, hs, at + dir.Item2 * (from + len), he, 0.08f, Pal.White);
            }

            void Strip(float w, float up, Color col, float offset = 0)
            {
                var side = new System.Numerics.Vector2(-dir.Item2.Y, dir.Item2.X);
                var p = at + side * offset; var q = p + dir.Item2 * (dir.Item1 + 6); var r = p + dir.Item2 * (dir.Item1 + Beyond);
                Q(p, g + up, q, edge + up, w, col); Q(q, edge + up, r, edge + up, w, col);
            }

            void Q(System.Numerics.Vector2 s, float hs, System.Numerics.Vector2 e, float he, float w, Color col)
            {
                var side = new System.Numerics.Vector2(-dir.Item2.Y, dir.Item2.X) * w;
                ways.Quad(MeshBuilder.P(s + side, hs), MeshBuilder.P(e + side, he), MeshBuilder.P(e - side, he), MeshBuilder.P(s - side, hs), col);
            }
        }
        _outsideRoads.Mesh = ways.Count > 0 ? ways.Commit() : null;
        Trees?.SetOnward(onward);
    }

    /// <summary>Where roads and tracks reach the edge of the map.</summary>
    IEnumerable<(System.Numerics.Vector2 at, float h, float half, bool rail)> Ends()
    {
        const float near = 16;
        foreach (var n in _city.Roads.Nodes)
            if (n.Alive && n.Segs.Count == 1 && !T.InBounds(n.Pos, near)) yield return (n.Pos, n.Height, _city.Roads.Segments[n.Segs[0]].HalfWidth, false);
        foreach (var n in _city.Rail.Net.Nodes)
            if (n.Alive && n.Portal) yield return (n.Pos, n.Height, Millbrook.Rail.RailNetwork.HalfWidth, true);
    }

    int _zonesV = -1;

    /// <summary>The ground's height as a texture, so the water knows how deep it is.</summary>
    void UpdateBed()
    {
        _bedDirty = false;
        var bytes = new byte[T.H.Length * 4];
        System.Buffer.BlockCopy(T.H, 0, bytes, 0, bytes.Length);
        var img = Image.CreateFromData(T.Stride, T.Stride, false, Image.Format.Rf, bytes);
        if (_bed == null) { _bed = ImageTexture.CreateFromImage(img); WaterMat.SetShaderParameter("bed", _bed); }
        else _bed.Update(img);
    }

    /// <summary>Re-meshes changed chunks; at most 'budget' per call.</summary>
    public void UpdateDirty(int budget = 6)
    {
        int n = T.ChunksPerSide;
        // a field the town has just reached stops being farmed
        if (_zonesV != _city.Zones.Version)
        {
            _zonesV = _city.Zones.Version;
            if (Land.Claim().Count > 0)
                foreach (var lot in _city.Zones.Lots.Skip(_lotsSeen).Where(l => l.Alive))
                {
                    const float reach = Countryside.FieldW;
                    int cs = (int)(Terrain.ChunkCells * T.CellSize);
                    int x0 = Mathf.Clamp((int)(lot.Centre.X - reach) / cs, 0, n - 1), x1 = Mathf.Clamp((int)(lot.Centre.X + reach) / cs, 0, n - 1);
                    int y0 = Mathf.Clamp((int)(lot.Centre.Y - reach) / cs, 0, n - 1), y1 = Mathf.Clamp((int)(lot.Centre.Y + reach) / cs, 0, n - 1);
                    for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) T.DirtyChunks[y * n + x] = true;
                }
            _lotsSeen = _city.Zones.Lots.Count;
        }
        for (int i = 0; i < _chunks.Length && budget > 0; i++)
        {
            if (!T.DirtyChunks[i]) continue;
            T.DirtyChunks[i] = false;
            BuildChunk(i % n, i / n);
            budget--;
            _bedDirty = true;
        }
        if (_bedDirty && budget > 0) UpdateBed();
    }

    int _lotsSeen;

    void BuildChunk(int cx, int cy)
    {
        var mb = new MeshBuilder();
        int x0 = cx * Terrain.ChunkCells, y0 = cy * Terrain.ChunkCells;
        int x1 = System.Math.Min(T.Cells, x0 + Terrain.ChunkCells), y1 = System.Math.Min(T.Cells, y0 + Terrain.ChunkCells);
        float cs = T.CellSize;
        // colour of every cell touching this chunk, then each corner takes the average of its four cells
        int w = x1 - x0 + 2, hgt = y1 - y0 + 2;
        var cells = new Color[w * hgt];
        for (int j = 0; j < hgt; j++)
        for (int i = 0; i < w; i++)
        {
            int ix = Mathf.Clamp(x0 - 1 + i, 0, T.Cells - 1), iy = Mathf.Clamp(y0 - 1 + j, 0, T.Cells - 1);
            cells[j * w + i] = CellColour(ix, iy, T.Get(ix, iy), T.Get(ix + 1, iy), T.Get(ix, iy + 1), T.Get(ix + 1, iy + 1));
        }
        Color Corner(int ix, int iy)
        {
            int i = ix - x0 + 1, j = iy - y0 + 1;
            var c = cells[(j - 1) * w + i - 1] + cells[(j - 1) * w + i] + cells[j * w + i - 1] + cells[j * w + i];
            return c * 0.25f;
        }
        for (int iy = y0; iy < y1; iy++)
        for (int ix = x0; ix < x1; ix++)
        {
            float h00 = T.Get(ix, iy), h10 = T.Get(ix + 1, iy), h01 = T.Get(ix, iy + 1), h11 = T.Get(ix + 1, iy + 1);
            var a = new Vector3(ix * cs, h00, iy * cs);
            var b = new Vector3((ix + 1) * cs, h10, iy * cs);
            var c = new Vector3((ix + 1) * cs, h11, (iy + 1) * cs);
            var d = new Vector3(ix * cs, h01, (iy + 1) * cs);
            Color ca = Corner(ix, iy), cb = Corner(ix + 1, iy), cc = Corner(ix + 1, iy + 1), cd = Corner(ix, iy + 1);
            // CCW seen from above
            mb.Tri(a, d, c, ca, cd, cc);
            mb.Tri(a, c, b, ca, cc, cb);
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
        if (hmin < wl + 0.35f) return Pal.Sand;
        float slope = (hmax - hmin) / T.CellSize;
        if (slope > 0.55f) return Pal.Rock;
        var (col, crop) = Land.Ground(new System.Numerics.Vector2((ix + 0.5f) * T.CellSize, (iy + 0.5f) * T.CellSize), h, slope);
        return new Color(col, crop ? 0 : 1);
    }
}
