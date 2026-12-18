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
    MeshInstance3D _mesh;
    int _version = -1;

    public void Setup(City city, Material mat)
    {
        _city = city;
        _mesh ??= new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _mesh.MaterialOverride = mat;
        if (_mesh.GetParent() == null) AddChild(_mesh);
        _version = -1;
    }

    public void Refresh()
    {
        if (_city.Roads.Version == _version) return;
        _version = _city.Roads.Version;
        var mb = new MeshBuilder();
        var net = _city.Roads;
        foreach (var s in net.Segments)
        {
            if (!s.Alive) continue;
            var rt = s.RT;
            Strip(mb, s, -rt.HalfWidthWithPavement, rt.HalfWidthWithPavement, 0.10f, Pal.Pave, 0, s.Length);
            Strip(mb, s, -rt.HalfWidth, rt.HalfWidth, 0.16f, s.Type == RoadType.RoundaboutRing ? Pal.AsphaltL : Pal.Asphalt, 0, s.Length);
            Markings(mb, s, rt);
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
    }

    /// <summary>A strip between two sideways offsets (positive = left of A-to-B), following the road's height.</summary>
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
            mb.Box(at, into, 0.15f, 0.15f, n.Height, n.Height + 3.2f, Pal.Ink, Pal.Ink);
            mb.Box(at, into, 0.25f, 0.25f, n.Height + 2.4f, n.Height + 3.3f, Pal.Ink, Pal.Ink);
        }
    }
}
