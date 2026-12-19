using Godot;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>
/// Models made in Blender (art/blender/build_assets.py) and exported to assets/models/*.glb.
/// Each one is flattened into a vertex-coloured mesh so it can share the game's shaders and be
/// stamped into the merged meshes or drawn with MultiMeshes. Vertex alpha carries the material's role:
/// 1 = per-instance tint, 0.8 = skin, 0.7 = hair, 0.3 = glows at night, 0.9 = fixed colour.
/// </summary>
public static class Models
{
    public const float TintA = 1f, SkinA = 0.8f, HairA = 0.7f, LitA = 0.3f, FixedA = 0.9f;

    sealed class Part
    {
        public Vector3[] V, N;
        public Color[] C;
    }

    static readonly Dictionary<string, Node> _files = new();
    static readonly Dictionary<string, Part> _parts = new();
    static readonly Dictionary<string, ArrayMesh> _meshes = new();

    /// <summary>The model as one mesh, for MultiMeshes. Missing models give a small grey box so the game still runs.</summary>
    public static ArrayMesh Mesh(string file, string name)
    {
        string key = file + "/" + name;
        if (_meshes.TryGetValue(key, out var m)) return m;
        var mb = new MeshBuilder();
        Stamp(mb, file, name, Transform3D.Identity);
        m = mb.Commit();
        _meshes[key] = m;
        return m;
    }

    public static bool Has(string file, string name) => Get(file, name) != null;

    /// <summary>Appends the model to a MeshBuilder at the given transform. tint replaces "tint" parts when given.</summary>
    public static void Stamp(MeshBuilder mb, string file, string name, Transform3D xf, Color? tint = null)
    {
        var p = Get(file, name);
        if (p == null) { mb.Box(new SV2(xf.Origin.X, xf.Origin.Z), new SV2(1, 0), 0.5f, 0.5f, xf.Origin.Y, xf.Origin.Y + 1, Pal.Rock, Pal.Rock); return; }
        var nb = xf.Basis.Inverse().Transposed();
        for (int i = 0; i < p.V.Length; i += 3)
        {
            var c = p.C[i];
            if (tint.HasValue && c.A > 0.95f) c = new Color(tint.Value.R, tint.Value.G, tint.Value.B, FixedA);
            mb.Raw(xf * p.V[i], xf * p.V[i + 1], xf * p.V[i + 2], (nb * p.N[i]).Normalized(), (nb * p.N[i + 1]).Normalized(), (nb * p.N[i + 2]).Normalized(), c);
        }
    }

    /// <summary>Stamps a model standing on the ground at p, facing direction d (its +X), scaled.</summary>
    public static void Place(MeshBuilder mb, string file, string name, SV2 p, float h, SV2 d, float scale = 1f, Color? tint = null)
    {
        float yaw = Mathf.Atan2(-d.Y, d.X);
        var xf = new Transform3D(Basis.FromEuler(new Vector3(0, yaw, 0)).Scaled(new Vector3(scale, scale, scale)), new Vector3(p.X, h, p.Y));
        Stamp(mb, file, name, xf, tint);
    }

    static Part Get(string file, string name)
    {
        string key = file + "/" + name;
        if (_parts.TryGetValue(key, out var part)) return part;
        if (!_files.TryGetValue(file, out var root))
        {
            var path = $"res://assets/models/{file}.glb";
            var scene = ResourceLoader.Exists(path) ? GD.Load<PackedScene>(path) : null;
            root = scene?.Instantiate();
            if (root == null) GD.PushWarning($"Models: {path} is missing; run art/blender/build_assets.py");
            _files[file] = root;
        }
        part = root == null ? null : Flatten(Find(root, name));
        if (root != null && part == null) GD.PushWarning($"Models: no model '{name}' in {file}.glb");
        _parts[key] = part;
        return part;
    }

    static MeshInstance3D Find(Node n, string name)
    {
        if (n is MeshInstance3D mi && (n.Name == name || (n.GetParent()?.Name == name))) return mi;
        foreach (var c in n.GetChildren())
        {
            var r = Find(c, name);
            if (r != null) return r;
        }
        return null;
    }

    static Part Flatten(MeshInstance3D mi)
    {
        if (mi?.Mesh == null) return null;
        var v = new List<Vector3>(); var nrm = new List<Vector3>(); var col = new List<Color>();
        // the model's own transform inside the file (Blender object placement), without the scene root
        var xf = Transform3D.Identity;
        for (Node n = mi; n is Node3D n3 && n.GetParent() != null; n = n.GetParent()) xf = n3.Transform * xf;
        var nb = xf.Basis.Inverse().Transposed();
        var mesh = mi.Mesh;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var arrays = mesh.SurfaceGetArrays(s);
            var verts = arrays[(int)Godot.Mesh.ArrayType.Vertex].AsVector3Array();
            var norms = arrays[(int)Godot.Mesh.ArrayType.Normal].AsVector3Array();
            var idxV = arrays[(int)Godot.Mesh.ArrayType.Index];
            int[] idx = idxV.VariantType == Variant.Type.Nil ? Enumerable.Range(0, verts.Length).ToArray() : idxV.AsInt32Array();
            var mat = mi.GetActiveMaterial(s) ?? mesh.SurfaceGetMaterial(s);
            var c = RoleColour(mat);
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                // glTF winding is counter-clockwise; MeshBuilder.Raw takes counter-clockwise too
                for (int k = 0; k < 3; k++)
                {
                    int j = idx[i + k];
                    v.Add(xf * verts[j]);
                    nrm.Add(norms.Length > j ? (nb * norms[j]).Normalized() : Vector3.Up);
                    col.Add(c);
                }
            }
        }
        return new Part { V = v.ToArray(), N = nrm.ToArray(), C = col.ToArray() };
    }

    static Color RoleColour(Material mat)
    {
        string name = mat?.ResourceName ?? "";
        var albedo = mat is BaseMaterial3D bm ? bm.AlbedoColor : new Color(0.8f, 0.8f, 0.8f);
        // ResourceName may carry a ".001" suffix from Blender
        int dot = name.IndexOf('.');
        if (dot > 0) name = name[..dot];
        return name switch
        {
            "tint" => new Color(1, 1, 1, TintA),
            "skin" => new Color(albedo.R, albedo.G, albedo.B, SkinA),
            "hair" => new Color(albedo.R, albedo.G, albedo.B, HairA),
            "lit" => new Color(albedo.R, albedo.G, albedo.B, LitA),
            _ => new Color(albedo.R, albedo.G, albedo.B, FixedA),
        };
    }
}
