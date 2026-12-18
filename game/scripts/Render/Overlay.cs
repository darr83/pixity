using Godot;
using Millbrook;
using Millbrook.Core;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Tool previews drawn on top of the world: ribbons, outlines, markers.</summary>
public partial class Overlay : MeshInstance3D
{
    ImmediateMesh _im;
    City _city;
    readonly List<(Vector3 a, Vector3 b, Vector3 c, Color col)> _tris = new();

    public void Setup(City city)
    {
        _city = city;
        _im ??= new ImmediateMesh();
        Mesh = _im;
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            NoDepthTest = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        CastShadow = ShadowCastingSetting.Off;
    }

    float H(SV2 p) => _city.Terrain.HeightAt(p) + 0.5f;

    public void Begin() { _tris.Clear(); }

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col) => _tris.Add((a, b, c, col));

    public void Ribbon(IReadOnlyList<SV2> pts, float halfW, Color col)
    {
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var d = Geo.Norm(pts[i + 1] - pts[i]); var l = Geo.Left(d);
            var a = pts[i] + l * halfW; var b = pts[i + 1] + l * halfW; var c = pts[i + 1] - l * halfW; var e = pts[i] - l * halfW;
            var A = V(a); var B = V(b); var C = V(c); var E = V(e);
            Tri(A, B, C, col); Tri(A, C, E, col);
        }
    }

    public void Line(SV2 a, SV2 b, float w, Color col) => Ribbon(new[] { a, b }, w * 0.5f, col);

    public void Outline(IReadOnlyList<SV2> poly, float w, Color col, bool closed = true)
    {
        int n = closed ? poly.Count : poly.Count - 1;
        for (int i = 0; i < n; i++) Line(poly[i], poly[(i + 1) % poly.Count], w, col);
    }

    public void Fill(IReadOnlyList<SV2> poly, Color col)
    {
        // fan from centroid: fine for the mostly-convex shapes people draw
        var c = Geo.Centroid(poly);
        for (int i = 0; i < poly.Count; i++) Tri(V(c), V(poly[i]), V(poly[(i + 1) % poly.Count]), col);
    }

    public void Marker(SV2 p, float r, Color col)
    {
        var pts = new SV2[8];
        for (int i = 0; i < 8; i++) { float a = Mathf.Tau * i / 8; pts[i] = p + r * new SV2(Mathf.Cos(a), Mathf.Sin(a)); }
        Fill(pts, col);
    }

    public void Ring(SV2 c, float r, float w, Color col)
    {
        var pts = new SV2[40];
        for (int i = 0; i < 40; i++) { float a = Mathf.Tau * i / 40; pts[i] = c + r * new SV2(Mathf.Cos(a), Mathf.Sin(a)); }
        Outline(pts, w, col);
    }

    Vector3 V(SV2 p) => new(p.X, H(p), p.Y);

    public void End()
    {
        _im.ClearSurfaces();
        if (_tris.Count == 0) return;
        _im.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        foreach (var (a, b, c, col) in _tris)
        {
            _im.SurfaceSetColor(col); _im.SurfaceAddVertex(a);
            _im.SurfaceSetColor(col); _im.SurfaceAddVertex(b);
            _im.SurfaceSetColor(col); _im.SurfaceAddVertex(c);
        }
        _im.SurfaceEnd();
    }
}
