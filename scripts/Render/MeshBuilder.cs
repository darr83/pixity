using Godot;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Collects flat-shaded, vertex-coloured triangles (lit by the scene's sun, so no baked shading) and turns them into an ArrayMesh.</summary>
public sealed class MeshBuilder
{
    readonly List<Vector3> _v = new();
    readonly List<Vector3> _n = new();
    readonly List<Color> _c = new();

    public int Count => _v.Count;

    public static Vector3 P(SV2 p, float h) => new(p.X, h, p.Y);

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        var n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-12f) return;
        n = n.Normalized();
        // Godot uses clockwise front faces; we always pass counter-clockwise seen from outside, so flip
        _v.Add(a); _v.Add(c); _v.Add(b);
        _n.Add(n); _n.Add(n); _n.Add(n);
        _c.Add(col); _c.Add(col); _c.Add(col);
    }

    /// <summary>A triangle with a colour per corner (smooth terrain colouring), counter-clockwise seen from the front.</summary>
    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
    {
        var n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-12f) return;
        n = n.Normalized();
        _v.Add(a); _v.Add(c); _v.Add(b);
        _n.Add(n); _n.Add(n); _n.Add(n);
        _c.Add(ca); _c.Add(cc); _c.Add(cb);
    }

    /// <summary>A triangle already in Godot's winding, with its own vertex normals (imported models).</summary>
    public void Raw(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Color col)
    {
        _v.Add(a); _v.Add(b); _v.Add(c);
        _n.Add(na); _n.Add(nb); _n.Add(nc);
        _c.Add(col); _c.Add(col); _c.Add(col);
    }

    /// <summary>Quad a-b-c-d in counter-clockwise order when seen from the front side.</summary>
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        Tri(a, b, c, col);
        Tri(a, c, d, col);
    }

    /// <summary>A flat quad lying on the ground, facing up (works for any winding of the 2D points).</summary>
    public void GroundQuad(SV2 a, SV2 b, SV2 c, SV2 d, float h, Color col)
    {
        var pa = P(a, h); var pb = P(b, h); var pc = P(c, h); var pd = P(d, h);
        // ensure the normal points up
        if ((pb - pa).Cross(pc - pa).Y < 0) Quad(pa, pd, pc, pb, col);
        else Quad(pa, pb, pc, pd, col);
    }

    /// <summary>Upward-facing triangle fan around a convex polygon.</summary>
    public void GroundPoly(IReadOnlyList<SV2> poly, float h, Color col)
    {
        for (int i = 1; i < poly.Count - 1; i++)
        {
            var a = P(poly[0], h); var b = P(poly[i], h); var c = P(poly[i + 1], h);
            if ((b - a).Cross(c - a).Y < 0) Tri(a, c, b, col); else Tri(a, b, c, col);
        }
    }

    /// <summary>A vertical wall between two ground points, facing outward from 'inside'.</summary>
    public void Wall(SV2 a, SV2 b, float h0, float h1, SV2 inside, Color col)
    {
        var pa0 = P(a, h0); var pb0 = P(b, h0); var pb1 = P(b, h1); var pa1 = P(a, h1);
        var n = (pb0 - pa0).Cross(pa1 - pa0);
        var mid = (a + b) * 0.5f;
        var outward = new Vector3(mid.X - inside.X, 0, mid.Y - inside.Y);
        if (n.Dot(outward) >= 0) Quad(pa0, pb0, pb1, pa1, col);
        else Quad(pb0, pa0, pa1, pb1, col);
    }

    /// <summary>An extruded prism over a convex footprint: walls plus a flat top.</summary>
    public void Prism(IReadOnlyList<SV2> fp, float h0, float h1, Color wall, Color wallDark, Color top)
    {
        var c = SV2.Zero; foreach (var p in fp) c += p; c /= fp.Count;
        for (int i = 0; i < fp.Count; i++)
        {
            var a = fp[i]; var b = fp[(i + 1) % fp.Count];
            var e = b - a;
            // faces turned toward the sun side get the light colour
            var nrm = new SV2(e.Y, -e.X);
            if (SV2.Dot(nrm, (a + b) * 0.5f - c) < 0) nrm = -nrm;
            Wall(a, b, h0, h1, c, wall);
        }
        GroundPoly(fp, h1, top);
    }

    /// <summary>Box from a footprint of 4 points with a gable roof whose ridge runs from edge 3-0 to edge 1-2.</summary>
    public void GableHouse(SV2[] fp, float ground, float wallH, float roofH, Color wall, Color wallDark, Color roof, Color roofDark)
    {
        Prism(fp, ground, ground + wallH, wall, wallDark, roof);
        float top = ground + wallH;
        var r0 = (fp[3] + fp[0]) * 0.5f; var r1 = (fp[1] + fp[2]) * 0.5f;
        var R0 = P(r0, top + roofH); var R1 = P(r1, top + roofH);
        // two roof slopes
        Quad(P(fp[0], top), P(fp[1], top), R1, R0, roof);
        Quad(P(fp[2], top), P(fp[3], top), R0, R1, roof);
        // gable ends
        var cen = (fp[0] + fp[1] + fp[2] + fp[3]) * 0.25f;
        GableEnd(fp[3], fp[0], r0, top, roofH, cen, wall);
        GableEnd(fp[1], fp[2], r1, top, roofH, cen, wall);
    }

    void GableEnd(SV2 a, SV2 b, SV2 r, float top, float roofH, SV2 inside, Color col)
    {
        var pa = P(a, top); var pb = P(b, top); var pr = P(r, top + roofH);
        var n = (pb - pa).Cross(pr - pa);
        var outward = new Vector3((a.X + b.X) * 0.5f - inside.X, 0, (a.Y + b.Y) * 0.5f - inside.Y);
        if (n.Dot(outward) >= 0) Tri(pa, pb, pr, col); else Tri(pb, pa, pr, col);
    }

    /// <summary>Small axis-free box centred at c with half-extents, rotated to direction d.</summary>
    public void Box(SV2 c, SV2 d, float halfLen, float halfWid, float h0, float h1, Color side, Color top)
    {
        var n = new SV2(d.Y, -d.X);
        var fp = new[] { c - d * halfLen - n * halfWid, c + d * halfLen - n * halfWid, c + d * halfLen + n * halfWid, c - d * halfLen + n * halfWid };
        Prism(fp, h0, h1, side, side, top);
    }

    /// <summary>An upright n-sided prism (tanks, chimneys, masts).</summary>
    public void Cylinder(SV2 c, float r, float h0, float h1, Color side, Color top, int n = 8)
    {
        var fp = new SV2[n];
        for (int i = 0; i < n; i++) { float a = Mathf.Tau * (i + 0.5f) / n; fp[i] = c + r * new SV2(Mathf.Cos(a), Mathf.Sin(a)); }
        Prism(fp, h0, h1, side, side, top);
    }

    /// <summary>A tapering upright prism (wind turbine mast, chimney stack).</summary>
    public void Cone(SV2 c, float r0, float r1, float h0, float h1, Color side, int n = 8)
    {
        for (int i = 0; i < n; i++)
        {
            float a0 = Mathf.Tau * i / n, a1 = Mathf.Tau * (i + 1) / n;
            var d0 = new SV2(Mathf.Cos(a0), Mathf.Sin(a0)); var d1 = new SV2(Mathf.Cos(a1), Mathf.Sin(a1));
            var col = side;
            Quad(P(c + d0 * r0, h0), P(c + d1 * r0, h0), P(c + d1 * r1, h1), P(c + d0 * r1, h1), col);
            Quad(P(c + d0 * r0, h0), P(c + d0 * r1, h1), P(c + d1 * r1, h1), P(c + d1 * r0, h0), col); // both sides: no gaps whichever way round
        }
    }

    public ArrayMesh Commit(ArrayMesh mesh = null)
    {
        mesh ??= new ArrayMesh();
        mesh.ClearSurfaces();
        if (_v.Count == 0) return mesh;
        // big meshes go in several surfaces so no single surface gets too large
        const int Max = 60000;
        for (int start = 0; start < _v.Count; start += Max)
        {
            int n = Math.Min(Max, _v.Count - start);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _v.GetRange(start, n).ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = _n.GetRange(start, n).ToArray();
            arrays[(int)Mesh.ArrayType.Color] = _c.GetRange(start, n).ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        return mesh;
    }

    public void Clear() { _v.Clear(); _n.Clear(); _c.Clear(); }
}
