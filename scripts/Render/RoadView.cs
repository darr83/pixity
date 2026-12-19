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
            float hw = s.HalfWidth, hwp = s.HalfWidthWithPavement;
            Strip(mb, s, -hwp, hwp, 0.10f, rt.Verge ? Verge : Pal.Pave, 0, s.Length);
            Strip(mb, s, -hw, hw, 0.16f, s.Type == RoadType.RoundaboutRing ? Pal.AsphaltL : s.Type == RoadType.IndustrialRoad ? IndustrialTop : Pal.Asphalt, 0, s.Length);
            if (hwp > hw + 0.3f && !rt.Verge)
            {
                // kerbstones between the road and the pavement
                Strip(mb, s, hw, hw + 0.25f, 0.13f, Kerb, 0, s.Length);
                Strip(mb, s, -hw - 0.25f, -hw, 0.13f, Kerb, 0, s.Length);
            }
            Extras(mb, s, rt);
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
                Disc(mb, n.Pos, s.HalfWidth + 1.2f, n.Height + 0.15f, Pal.Asphalt, 10);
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
    static readonly Color Verge = new("7fa85a");
    static readonly Color BikeRed = new("a9574a");
    static readonly Color IndustrialTop = new("5f6064");

    /// <summary>Things beside the traffic lanes: the central reservation, painted bike lanes, the
    /// cycle track behind the kerb, and parking bays.</summary>
    void Extras(MeshBuilder mb, RoadSegment s, RoadType rt)
    {
        float a = s.TrimA + 1, b = s.Length - s.TrimB - 1;
        if (b - a < 2) return;
        if (rt.Median > 0)
        {
            // raised kerb with grass and trees down the middle
            float m = rt.Median * 0.5f;
            Strip(mb, s, -m, m, 0.24f, Kerb, a + 1, b - 1);
            Strip(mb, s, -m + 0.25f, m - 0.25f, 0.27f, Pal.Lawn, a + 1.3f, b - 1.3f);
            for (float x = a + 8; x < b - 6; x += 16f)
            {
                if (s.Bridge != null && OnBridge(s, x)) continue;
                Models.Place(mb, "trees", (int)(x / 16) % 3 == 0 ? "tree_birch" : "tree_round", s.Center.PointAt(x), s.HeightAtS(x) + 0.25f, s.Center.DirAt(x), 0.75f);
            }
        }
        if (s.Bike == BikeLane.Painted)
        {
            float o0 = rt.HalfWidth, o1 = rt.HalfWidth + RoadType.PaintedBikeWidth;
            foreach (float side in new[] { 1f, -1f })
            {
                Strip(mb, s, side > 0 ? o0 + 0.1f : -o1, side > 0 ? o1 : -o0 - 0.1f, 0.18f, BikeRed, a, b);
                Dash(mb, s, a, b, side * o0 - 0.08f, side * o0 + 0.08f, Pal.Mark);
                for (float x = a + 10; x < b - 4; x += 30f) BikeSymbol(mb, s, x, side * (rt.HalfWidth + RoadType.PaintedBikeWidth * 0.5f), side);
            }
        }
        if (s.Bike == BikeLane.Track)
        {
            float o0 = s.HalfWidth + 0.25f, o1 = o0 + RoadType.TrackWidth;
            foreach (float side in new[] { 1f, -1f })
            {
                Strip(mb, s, side > 0 ? o0 : -o1, side > 0 ? o1 : -o0, 0.12f, BikeRed, s.TrimA, s.Length - s.TrimB);
                Strip(mb, s, side > 0 ? o1 : -o1 - 0.12f, side > 0 ? o1 + 0.12f : -o1, 0.14f, Kerb, s.TrimA, s.Length - s.TrimB);
                for (float x = a + 10; x < b - 4; x += 30f) BikeSymbol(mb, s, x, side * (o0 + RoadType.TrackWidth * 0.5f), side, 0.13f - 0.2f);
            }
        }
        if (s.HasBays)
        {
            // the bay edge line with a short tick between each bay
            float inner = s.HalfWidth - RoadType.BayWidth;
            float x0 = s.TrimA + 6, x1 = s.Length - s.TrimB - 6;
            foreach (float side in new[] { 1f, -1f })
            {
                Dash(mb, s, x0, x1, side * inner - 0.09f, side * inner + 0.09f, Pal.Mark);
                for (float x = x0; x <= x1 + 0.01f; x += RoadType.BayLength)
                    Dash(mb, s, x - 0.09f, x + 0.09f, side > 0 ? inner : -inner - 0.6f, side > 0 ? inner + 0.6f : -inner, Pal.Mark);
                if (s.Kerb == Kerbside.PayAndDisplay)
                    for (float x = x0 + 9; x < x1; x += 36f)
                    {
                        // a pay-and-display machine on the pavement
                        float at = s.HalfWidth + (s.Bike == BikeLane.Track ? 0.25f + RoadType.TrackWidth + 0.45f : 0.6f);
                        var p = s.Center.PointAt(x) + Geo.Left(s.Center.DirAt(x)) * at * side;
                        float h = s.HeightAtS(x) + 0.1f;
                        mb.Box(p, s.Center.DirAt(x), 0.22f, 0.16f, h, h + 1.35f, Kit.Anthracite, Pal.Mustard);
                    }
            }
        }
    }

    /// <summary>A white bicycle painted on the lane: two wheels and a frame, facing the way that side rides.</summary>
    static void BikeSymbol(MeshBuilder mb, RoadSegment s, float x, float off, float side, float dh = 0)
    {
        var c = s.Center.PointAt(x) + Geo.Left(s.Center.DirAt(x)) * off;
        var d = s.Center.DirAt(x) * side;
        float h = s.HeightAtS(x) + 0.205f + dh;
        foreach (float k in new[] { -0.55f, 0.55f })
        {
            var w = c + d * k;
            var ring = new SV2[8];
            for (int i = 0; i < 8; i++) { float an = Mathf.Tau * i / 8; ring[i] = w + 0.32f * new SV2(Mathf.Cos(an), Mathf.Sin(an)); }
            for (int i = 0; i < 8; i++) Bar(mb, (ring[i] + ring[(i + 1) % 8]) * 0.5f, Geo.Norm(ring[(i + 1) % 8] - ring[i]), 0.13f, 0.05f, h, Pal.Mark);
        }
        Bar(mb, c, d, 0.5f, 0.05f, h, Pal.Mark);
        Bar(mb, c + Geo.Left(d) * 0.15f + d * 0.1f, Geo.Norm(d + Geo.Left(d)), 0.2f, 0.05f, h, Pal.Mark);
    }

    /// <summary>Lamp posts every 32 m, alternating sides, with the lamp arm reaching out over the road.
    /// The lamp heads glow at night.</summary>
    void StreetLights(MeshBuilder mb, RoadSegment s, RoadType rt)
    {
        if (s.Type == RoadType.RoundaboutRing || !rt.Lit) return;
        float a = s.TrimA + 6, b = s.Length - s.TrimB - 6;
        int k = 0;
        for (float x = a; x <= b; x += 32f, k++)
        {
            if (s.Bridge != null && OnBridge(s, x)) continue;
            float side = k % 2 == 0 ? 1 : -1;
            var d = s.Center.DirAt(x);
            float hw = s.HalfWidth + (s.Bike == BikeLane.Track ? RoadType.TrackWidth + 0.37f : 0);
            float off = s.HalfWidthWithPavement > hw + 0.8f ? hw + 0.55f : hw + 0.8f;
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
        foreach (var sid in n.Segs) widest = Mathf.Max(widest, net.Segments[sid].HalfWidth);
        foreach (var sid in n.Segs)
        {
            var s = net.Segments[sid];
            if (s.Type == RoadType.RoundaboutRing) continue;
            bool lights = n.Control == JunctionControl.Lights;
            if (!lights && s.HalfWidth >= widest - 0.01f) continue;
            var rt = s.RT;
            // which part of the road comes in: the left-hand lanes, or all of a one-way street flowing in
            float o0 = rt.Median * 0.5f, o1 = rt.HalfWidth;
            if (rt.OneWay)
            {
                bool inbound = (s.B == n.Id) == (s.OneWayDir > 0);
                if (!inbound) continue;
                o0 = -rt.HalfWidth;
            }
            var into = net.EndDir(s, n.Id, true);
            float trim = s.A == n.Id ? s.TrimA : s.TrimB;
            var l = Geo.Left(into);
            float h = n.Height + 0.21f;
            if (lights)
            {
                var c = n.Pos - into * (trim + 0.6f) + l * (o0 + o1) * 0.5f;
                Bar(mb, c, l, (o1 - o0) * 0.5f - 0.15f, 0.2f, h, Pal.Mark);
            }
            else
                foreach (float back in new[] { 0.5f, 1.1f })
                    for (float u = o0 + 0.2f; u < o1 - 0.3f; u += 1.2f)
                        Bar(mb, n.Pos - into * (trim + back) + l * (u + 0.3f), l, 0.3f, 0.09f, h, Pal.Mark);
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
        float m = rt.Median * 0.5f;
        if (rt.OneWay)
        {
            if (s.Type == RoadType.RoundaboutRing) return;
            // lane dividers, and arrows showing the way the traffic flows
            for (int i = 1; i < rt.LanesFwd; i++)
            {
                float o = (rt.LanesFwd * 0.5f - i) * rt.LaneWidth;
                for (float x = a; x < b; x += 9f) Dash(mb, s, x, Mathf.Min(x + 2.5f, b), o - 0.1f, o + 0.1f, Pal.Mark);
            }
            for (float x = a + 8; x < b - 8; x += 36f)
                for (int i = 0; i < rt.LanesFwd; i++)
                    Arrow(mb, s, x, ((rt.LanesFwd - 1) * 0.5f - i) * rt.LaneWidth, s.OneWayDir);
        }
        else
        {
            if (rt.CentreLine && m == 0)
                for (float x = a; x < b; x += 9f)
                    Dash(mb, s, x, Mathf.Min(x + 3.5f, b), -0.12f, 0.12f, Pal.Mark);
            for (int k = 1; k < rt.LanesFwd; k++)
            {
                float o = m + k * rt.LaneWidth;
                for (float x = a; x < b; x += 9f)
                {
                    Dash(mb, s, x, Mathf.Min(x + 2.5f, b), o - 0.1f, o + 0.1f, Pal.Mark);
                    Dash(mb, s, x, Mathf.Min(x + 2.5f, b), -o - 0.1f, -o + 0.1f, Pal.Mark);
                }
            }
        }
        if (s.Kerb is Kerbside.SingleYellow or Kerbside.DoubleYellow)
        {
            // yellow lines along the kerb: double means no parking at any time
            foreach (float side in new[] { -1f, 1f })
            {
                float o = side * (s.HalfWidth - 0.35f);
                Dash(mb, s, a, b, o - 0.08f, o + 0.08f, Pal.Yellow);
                if (s.Kerb == Kerbside.DoubleYellow) Dash(mb, s, a, b, o - side * 0.3f - 0.08f, o - side * 0.3f + 0.08f, Pal.Yellow);
            }
        }
    }

    /// <summary>A white arrow painted in a lane, pointing the way the traffic goes.</summary>
    static void Arrow(MeshBuilder mb, RoadSegment s, float x, float off, int dir)
    {
        var d = s.Center.DirAt(x) * dir;
        var l = Geo.Left(s.Center.DirAt(x));
        var c = s.Center.PointAt(x) + l * off;
        float h = s.HeightAtS(x) + 0.205f;
        Bar(mb, c - d * 0.8f, d, 1.6f, 0.1f, h, Pal.Mark);
        var tip = c + d * 1.9f;
        mb.GroundPoly(new[] { tip, c + d * 0.8f + l * 0.5f, c + d * 0.8f - l * 0.5f }, h, Pal.Mark);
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
            float w = s.HalfWidthWithPavement;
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
                mb.Box(P[i], d, 1.2f, s.HalfWidth * 0.8f, wl - 1.5f, h0 - 1.3f, Pal.StoneD, Pal.StoneD);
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
            var at = n.Pos - into * trim + Geo.Left(into) * (s.HalfWidth + 0.6f);
            Models.Place(mb, "props", "prop_trafficlight", at, n.Height + 0.1f, into);
        }
    }
}
