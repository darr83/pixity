using System.Collections.Generic;
using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Roads;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

/// <summary>Road meshes: pavements, asphalt, markings, roundabout islands and bridges.</summary>
public partial class RoadView : Node3D
{
    City _city;
    MeshInstance3D _mesh, _pools;
    int _version = -1;
    readonly List<(SV2 p, float h)> _lamps = new();

    /// <summary>Warm pools of light under the street lamps, added on top of the ground and faded in at night.</summary>
    public readonly ShaderMaterial PoolMat = new()
    {
        Shader = new Shader
        {
            Code = @"shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;
uniform float night = 0.0;
void fragment() { ALBEDO = COLOR.rgb * night; }",
        },
    };

    public void Setup(City city, Material mat)
    {
        _city = city;
        _mesh ??= new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _mesh.MaterialOverride = mat;
        if (_mesh.GetParent() == null) AddChild(_mesh);
        _pools ??= new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = PoolMat };
        if (_pools.GetParent() == null) AddChild(_pools);
        _version = -1;
    }

    public void Refresh()
    {
        if (_city.Roads.Version == _version) return;
        _version = _city.Roads.Version;
        var mb = new MeshBuilder();
        var net = _city.Roads;
        _lamps.Clear();
        foreach (var s in net.Segments)
        {
            if (!s.Alive) continue;
            var rt = s.RT;
            Strip(mb, s, -rt.HalfWidthWithPavement, rt.HalfWidthWithPavement, 0.10f, Pal.Pave, 0, s.Length);
            Strip(mb, s, -rt.HalfWidth, rt.HalfWidth, 0.16f, s.Type == RoadType.RoundaboutRing ? Pal.AsphaltL : Pal.Asphalt, 0, s.Length);
            if (rt.HalfWidthWithPavement > rt.HalfWidth + 0.3f)
            {
                // kerbstones between the road and the pavement
                Strip(mb, s, rt.HalfWidth, rt.HalfWidth + 0.25f, 0.13f, Kerb, 0, s.Length);
                Strip(mb, s, -rt.HalfWidth - 0.25f, -rt.HalfWidth, 0.13f, Kerb, 0, s.Length);
            }
            Markings(mb, s, rt);
            StreetLights(mb, s, rt);
            if (s.Bridge != null && s.Bridge.Any(b => b)) Bridge(mb, s, rt);
        }
        foreach (var n in net.Nodes)
        {
            if (!n.Alive) continue;
            if (n.Segs.Count == 1)
            {
                // turning head at a dead end
                var s = net.Segments[n.Segs[0]];
                Disc(mb, n.Pos, s.RT.HalfWidth + 1.2f, n.Height + 0.15f, Pal.Asphalt, 10);
            }
            if (n.Control == JunctionControl.Lights) LightPoles(mb, n);
            if (n.Segs.Count >= 3) StopLines(mb, n);
        }
        foreach (var r in net.Roundabouts)
        {
            if (!r.Alive) continue;
            float h = r.Nodes.Count > 0 ? net.Nodes[r.Nodes[0]].Height : _city.Terrain.HeightAt(r.Centre);
            float inner = r.Radius - RoadType.Get(RoadType.RoundaboutRing).HalfWidth;
            Disc(mb, r.Centre, inner, h + 0.2f, Pal.Pave, 24);
            Disc(mb, r.Centre, inner - 1.0f, h + 0.26f, Pal.Lawn, 24);
        }
        _mesh.Mesh = mb.Commit();
        var pm = new MeshBuilder();
        var warm = new Color(0.55f, 0.4f, 0.22f); var none = new Color(0, 0, 0);
        foreach (var (p, h) in _lamps)
        {
            const int n = 12; const float r = 7.5f;
            for (int i = 0; i < n; i++)
            {
                float a0 = Mathf.Tau * i / n, a1 = Mathf.Tau * (i + 1) / n;
                var c = new Vector3(p.X, h, p.Y);
                var e0 = new Vector3(p.X + r * Mathf.Cos(a0), h, p.Y + r * Mathf.Sin(a0));
                var e1 = new Vector3(p.X + r * Mathf.Cos(a1), h, p.Y + r * Mathf.Sin(a1));
                pm.Tri(c, e0, e1, warm, none, none);
            }
        }
        _pools.Mesh = pm.Commit();
    }

    /// <summary>A strip between two sideways offsets (positive = left of A-to-B), following the road's height.</summary>
    static readonly Color Kerb = new("c9c6be");

    /// <summary>Lamp posts every 32 m, alternating sides, with the lamp arm reaching out over the road.
    /// The lamp heads glow at night.</summary>
    void StreetLights(MeshBuilder mb, RoadSegment s, RoadType rt)
    {
        if (s.Type == RoadType.RoundaboutRing) return;
        float a = s.TrimA + 6, b = s.Length - s.TrimB - 6;
        int k = 0;
        for (float x = a; x <= b; x += 32f, k++)
        {
            if (s.Bridge != null && OnBridge(s, x)) continue;
            float side = k % 2 == 0 ? 1 : -1;
            var d = s.Center.DirAt(x);
            float off = rt.HalfWidthWithPavement > rt.HalfWidth + 0.8f ? rt.HalfWidth + 0.55f : rt.HalfWidth + 0.8f;
            var p = s.Center.PointAt(x) + Geo.Left(d) * off * side;
            Models.Place(mb, "props", "prop_streetlight", p, s.HeightAtS(x) + 0.1f, -Geo.Left(d) * side);
            _lamps.Add((p - Geo.Left(d) * side * 0.85f, s.HeightAtS(x) + 0.3f));
        }
    }

    static bool OnBridge(RoadSegment s, float x)
    {
        var cum = s.Center.Cum;
        for (int i = 0; i < cum.Length; i++)
            if (cum[i] >= x) return s.Bridge[i] || i > 0 && s.Bridge[i - 1];
        return false;
    }

    /// <summary>A solid stop line at traffic lights, and give-way dashes where a smaller road meets a bigger one.
    /// Traffic drives on the left, so the lines cross the left half of each road as it comes in.</summary>
    void StopLines(MeshBuilder mb, RoadNode n)
    {
        var net = _city.Roads;
        float widest = 0;
        foreach (var sid in n.Segs) widest = Mathf.Max(widest, net.Segments[sid].RT.HalfWidth);
        foreach (var sid in n.Segs)
        {
            var s = net.Segments[sid];
            if (s.Type == RoadType.RoundaboutRing) continue;
            bool lights = n.Control == JunctionControl.Lights;
            if (!lights && s.RT.HalfWidth >= widest - 0.01f) continue;
            if (s.RT.OneWay) continue;
            var into = net.EndDir(s, n.Id, true);
            float trim = s.A == n.Id ? s.TrimA : s.TrimB;
            var l = Geo.Left(into);
            float h = n.Height + 0.21f;
            if (lights)
            {
                var c = n.Pos - into * (trim + 0.6f) + l * s.RT.HalfWidth * 0.5f;
                Bar(mb, c, l, s.RT.HalfWidth * 0.5f - 0.15f, 0.2f, h, Pal.Mark);
            }
            else
                foreach (float back in new[] { 0.5f, 1.1f })
                {
                    float w = s.RT.HalfWidth - 0.3f;
                    for (float u = 0.2f; u < w; u += 1.2f)
                        Bar(mb, n.Pos - into * (trim + back) + l * (u + 0.3f), l, 0.3f, 0.09f, h, Pal.Mark);
                }
        }
    }

    static void Bar(MeshBuilder mb, SV2 c, SV2 along, float halfLen, float halfWid, float h, Color col)
    {
        var n = new SV2(-along.Y, along.X) * halfWid; var a = along * halfLen;
        mb.GroundQuad(c - a - n, c + a - n, c + a + n, c - a + n, h, col);
    }

    static void Strip(MeshBuilder mb, RoadSegment s, float o0, float o1, float dh, Color col, float s0, float s1)
    {
        var P = s.Center.P; var cum = s.Center.Cum;
        SV2 prevL = default, prevR = default; float prevH = 0; bool have = false;
        for (int i = 0; i < P.Length; i++)
        {
            float si = cum[i];
            if (si < s0 - 0.01f || si > s1 + 0.01f) continue;
            var d = Geo.Norm(i == 0 ? P[1] - P[0] : i == P.Length - 1 ? P[i] - P[i - 1] : P[i + 1] - P[i - 1]);
            var left = Geo.Left(d);
            var L = P[i] + left * o1; var R = P[i] + left * o0;
            float h = s.Heights[i] + dh;
            if (have)
            {
                var a = MeshBuilder.P(prevL, prevH); var b = MeshBuilder.P(L, h);
                var c = MeshBuilder.P(R, h); var e = MeshBuilder.P(prevR, prevH);
                if ((b - a).Cross(c - a).Y < 0) mb.Quad(a, e, c, b, col); else mb.Quad(a, b, c, e, col);
            }
            prevL = L; prevR = R; prevH = h; have = true;
        }
    }

    static void Markings(MeshBuilder mb, RoadSegment s, RoadType rt)
    {
        float a = s.TrimA + 2, b = s.Length - s.TrimB - 2;
        if (b - a < 4) return;
        if (rt.CentreLine && !rt.OneWay)
        {
            for (float x = a; x < b; x += 9f)
                Dash(mb, s, x, Mathf.Min(x + 3.5f, b), -0.12f, 0.12f, Pal.Mark);
            if (rt.LanesFwd > 1)
                for (float x = a; x < b; x += 9f)
                {
                    Dash(mb, s, x, Mathf.Min(x + 2.5f, b), rt.LaneWidth - 0.1f, rt.LaneWidth + 0.1f, Pal.Mark);
                    Dash(mb, s, x, Mathf.Min(x + 2.5f, b), -rt.LaneWidth - 0.1f, -rt.LaneWidth + 0.1f, Pal.Mark);
                }
        }
        if (s.Type == RoadType.HighStreet)
        {
            // double yellow lines: no parking on the high street
            foreach (float side in new[] { -1f, 1f })
            {
                float o = side * (rt.HalfWidth - 0.35f);
                Dash(mb, s, a, b, o - 0.08f, o + 0.08f, Pal.Yellow);
                Dash(mb, s, a, b, o - side * 0.3f - 0.08f, o - side * 0.3f + 0.08f, Pal.Yellow);
            }
        }
    }

    static void Dash(MeshBuilder mb, RoadSegment s, float s0, float s1, float o0, float o1, Color col)
    {
        var p0 = s.Center.PointAt(s0); var p1 = s.Center.PointAt(s1);
        var d = Geo.Norm(p1 - p0); var l = Geo.Left(d);
        float h0 = s.HeightAtS(s0) + 0.2f, h1 = s.HeightAtS(s1) + 0.2f;
        var a = MeshBuilder.P(p0 + l * o0, h0); var b = MeshBuilder.P(p1 + l * o0, h1);
        var c = MeshBuilder.P(p1 + l * o1, h1); var e = MeshBuilder.P(p0 + l * o1, h0);
        if ((b - a).Cross(c - a).Y < 0) mb.Quad(a, e, c, b, col); else mb.Quad(a, b, c, e, col);
    }

    static void Disc(MeshBuilder mb, SV2 c, float r, float h, Color col, int n)
    {
        var pts = new SV2[n];
        for (int i = 0; i < n; i++) { float a = Mathf.Tau * i / n; pts[i] = c + r * new SV2(Mathf.Cos(a), Mathf.Sin(a)); }
        mb.GroundPoly(pts, h, col);
    }

    void Bridge(MeshBuilder mb, RoadSegment s, RoadType rt)
    {
        var P = s.Center.P;
        float wl = _city.Terrain.WaterLevel;
        float lastPillar = -100;
        for (int i = 0; i < P.Length - 1; i++)
        {
            if (!s.Bridge[i] && !s.Bridge[i + 1]) continue;
            var d = Geo.Norm(P[i + 1] - P[i]); var l = Geo.Left(d);
            float w = rt.HalfWidthWithPavement;
            float h0 = s.Heights[i], h1 = s.Heights[i + 1];
            foreach (float side in new[] { -1f, 1f })
            {
                var a = P[i] + l * w * side; var b = P[i + 1] + l * w * side;
                var inside = (P[i] + P[i + 1]) * 0.5f;
                // parapet
                mb.Wall(a, b, h0 + 0.1f, h0 + 1.1f, inside, Pal.Stone);
                // deck edge
                mb.Wall(a, b, h0 - 1.3f, h0 + 0.1f, inside, Pal.StoneD);
            }
            float si = s.Center.Cum[i];
            if (si - lastPillar > 22 && s.Bridge[i])
            {
                lastPillar = si;
                mb.Box(P[i], d, 1.2f, rt.HalfWidth * 0.8f, wl - 1.5f, h0 - 1.3f, Pal.StoneD, Pal.StoneD);
            }
        }
    }

    void LightPoles(MeshBuilder mb, RoadNode n)
    {
        foreach (var sid in n.Segs)
        {
            var s = _city.Roads.Segments[sid];
            var into = _city.Roads.EndDir(s, n.Id, true);
            float trim = s.A == n.Id ? s.TrimA : s.TrimB;
            var at = n.Pos - into * trim + Geo.Left(into) * (s.RT.HalfWidth + 0.6f);
            Models.Place(mb, "props", "prop_trafficlight", at, n.Height + 0.1f, into);
        }
    }
}
