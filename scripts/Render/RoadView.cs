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
    RoadJoins _joins;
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
void fragment() { ALBEDO = COLOR.rgb * COLOR.rgb * night * 0.9; }",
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
        _joins = new RoadJoins(net);
        foreach (var s in net.Segments)
        {
            if (!s.Alive) continue;
            var rt = s.RT;
            float c0 = _joins.End(s.Id, 0).Cut, c1 = s.Length - _joins.End(s.Id, 1).Cut;
            bool tapered = _joins.End(s.Id, 0).TaperLen > 0 || _joins.End(s.Id, 1).TaperLen > 0;
            if (tapered)
            {
                StripF(mb, s, x => { var (_, p) = _joins.WidthAt(s, x); return (-p, p); }, 0.10f, rt.Verge ? Verge : Pal.Pave, c0, c1);
                StripF(mb, s, x => { var (w, _) = _joins.WidthAt(s, x); return (-w, w); }, 0.16f, TopColour(s), c0, c1);
            }
            else
            {
                Strip(mb, s, -s.HalfWidthWithPavement, s.HalfWidthWithPavement, 0.10f, rt.Verge ? Verge : Pal.Pave, c0, c1);
                Strip(mb, s, -s.HalfWidth, s.HalfWidth, 0.16f, TopColour(s), c0, c1);
            }
            if (s.HalfWidthWithPavement > s.HalfWidth + 0.3f && !rt.Verge)
            {
                // kerbstones between the road and the pavement
                if (tapered)
                {
                    StripF(mb, s, x => { var (w, _) = _joins.WidthAt(s, x); return (w, w + 0.25f); }, 0.13f, Kerb, c0, c1);
                    StripF(mb, s, x => { var (w, _) = _joins.WidthAt(s, x); return (-w - 0.25f, -w); }, 0.13f, Kerb, c0, c1);
                }
                else
                {
                    Strip(mb, s, s.HalfWidth, s.HalfWidth + 0.25f, 0.13f, Kerb, c0, c1);
                    Strip(mb, s, -s.HalfWidth - 0.25f, -s.HalfWidth, 0.13f, Kerb, c0, c1);
                }
            }
            Extras(mb, s, rt);
            Markings(mb, s, rt);
            Hatching(mb, s);
            Crossings(mb, s);
            StreetLights(mb, s, rt);
            if (s.Bridge != null && s.Bridge.Any(b => b)) Bridge(mb, s, rt);
        }
        foreach (var shape in _joins.Junctions.Values) JunctionSurface(mb, shape);
        foreach (var n in net.Nodes)
        {
            if (!n.Alive) continue;
            if (n.Segs.Count == 1)
            {
                // turning head at a dead end
                var s = net.Segments[n.Segs[0]];
                Disc(mb, n.Pos, s.HalfWidth + 1.2f, n.Height + 0.15f, Pal.Asphalt, 10);
            }
            if (n.Signalled) LightPoles(mb, n);
            if (n.Segs.Count >= 2) StopLines(mb, n);
        }
        foreach (var r in net.Roundabouts)
        {
            if (!r.Alive) continue;
            float h = r.Nodes.Count > 0 ? net.Nodes[r.Nodes[0]].Height : _city.Terrain.HeightAt(r.Centre);
            float inner = r.Radius - net.RingSegments(r.Id).Select(x => x.HalfWidth).DefaultIfEmpty(RoadType.Get(RoadType.RoundaboutRing).HalfWidth).Max();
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
        var (a, b) = Plain(s, 1);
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
                Strip(mb, s, side > 0 ? o0 : -o1, side > 0 ? o1 : -o0, 0.12f, BikeRed, a - 1, b + 1);
                Strip(mb, s, side > 0 ? o1 : -o1 - 0.12f, side > 0 ? o1 + 0.12f : -o1, 0.14f, Kerb, a - 1, b + 1);
                for (float x = a + 10; x < b - 4; x += 30f) BikeSymbol(mb, s, x, side * (o0 + RoadType.TrackWidth * 0.5f), side, 0.13f - 0.2f);
            }
        }
        if (s.HasBays)
        {
            // the bay edge line with a short tick between each bay
            float inner = s.HalfWidth - RoadType.BayWidth;
            float x0 = a + 5, x1 = b - 5;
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
        if (RoadType.IsRing(s.Type) || !rt.Lit) return;
        var (a, b) = Plain(s, 6);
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

    /// <summary>How an arm ranks at a junction (the same rule the traffic uses): signs first, then the size of the road.</summary>
    static int Rank(RoadSegment s, int node) => s.Sign[s.EndAt(node)] switch
    {
        ApproachSign.Priority => 10, ApproachSign.GiveWay => -1, ApproachSign.Stop => -2, _ => s.RT.Priority,
    };

    /// <summary>The part of a road's width that carries traffic into a node (sideways offsets left of the way in). False if nothing drives in.</summary>
    static bool InboundSpan(RoadSegment s, int node, out float o0, out float o1)
    {
        var rt = s.RT;
        o0 = rt.Median * 0.5f; o1 = rt.HalfWidth;
        if (!rt.OneWay) return true;
        o0 = -rt.HalfWidth;
        return (s.B == node) == (s.OneWayDir > 0);
    }

    /// <summary>A line across the lanes coming into a node: solid (stop) or dashed (give way; two rows at a junction, one at a zebra).</summary>
    void LineAcross(MeshBuilder mb, RoadNode n, RoadSegment s, bool solid, int rows = 2)
    {
        if (!InboundSpan(s, n.Id, out float o0, out float o1)) return;
        var into = _city.Roads.EndDir(s, n.Id, true);
        float trim = s.A == n.Id ? s.TrimA : s.TrimB;
        var l = Geo.Left(into);
        float h = n.Height + 0.21f;
        if (solid)
        {
            var c = n.Pos - into * (trim + 0.6f) + l * (o0 + o1) * 0.5f;
            Bar(mb, c, l, (o1 - o0) * 0.5f - 0.15f, 0.2f, h, Pal.Mark);
        }
        else
            for (int r = 0; r < rows; r++)
                for (float u = o0 + 0.2f; u < o1 - 0.3f; u += 1.2f)
                    Bar(mb, n.Pos - into * (trim + 0.5f + r * 0.6f) + l * (u + 0.3f), l, 0.3f, 0.09f, h, Pal.Mark);
    }

    /// <summary>Stop lines at traffic lights and stop signs, give-way dashes where a road gives way (by its sign,
    /// or because it is the smaller road), the lines before crossings, the signs themselves and lane arrows.
    /// Traffic drives on the left, so the lines cross the left half of each road as it comes in.</summary>
    void StopLines(MeshBuilder mb, RoadNode n)
    {
        var net = _city.Roads;
        bool junction = n.Segs.Count >= 3 && n.RoundaboutId < 0;
        bool lights = n.Signalled;
        bool rb = n.RoundaboutId >= 0;
        bool rbLanes = rb && n.Segs.Any(x => net.Segments[x].Type == RoadType.RoundaboutRing2);
        float widest = 0; int top = int.MinValue; bool signed = false;
        foreach (var sid in n.Segs)
        {
            var s = net.Segments[sid];
            widest = Mathf.Max(widest, s.HalfWidth);
            top = Math.Max(top, Rank(s, n.Id));
            signed |= s.Sign[s.EndAt(n.Id)] != ApproachSign.Auto;
        }
        foreach (var sid in n.Segs)
        {
            var s = net.Segments[sid];
            if (RoadType.IsRing(s.Type))
            {
                // a signalled roundabout: ring traffic stops before each entry too
                if (rb && lights && n.Segs.Count >= 3) LineAcross(mb, n, s, true);
                continue;
            }
            int e = s.EndAt(n.Id);
            var sign = junction && !lights ? s.Sign[e] : ApproachSign.Auto;
            // a crossing on this arm, or (where a road has been cut for one) on the road straight ahead
            var cross = s.Cross[e];
            if (n.Segs.Count == 2) foreach (var o in n.Segs) if (o != sid && net.Segments[o].Cross[net.Segments[o].EndAt(n.Id)] != Crossing.None) cross = net.Segments[o].Cross[net.Segments[o].EndAt(n.Id)];
            bool givesWay = n.Segs.Count >= 3 && !lights && (junction && signed ? Rank(s, n.Id) < top : s.HalfWidth < widest - 0.01f);
            if (rb) givesWay = n.Segs.Count >= 3 && !lights; // roundabouts: every road in gives way to the ring
            if ((junction || rb) && lights || sign == ApproachSign.Stop || cross == Crossing.Signal) LineAcross(mb, n, s, true);
            else if (givesWay) LineAcross(mb, n, s, false);
            else if (cross == Crossing.Zebra) LineAcross(mb, n, s, false, 1);
            if (sign is ApproachSign.Stop or ApproachSign.GiveWay) SignPost(mb, n, s, sign);
            if (junction || (rb && (rbLanes || s.LaneTurns[e] != null))) LaneArrows(mb, n, s);
        }
    }

    static readonly Color SignRed = new("c8102e"), PoleGrey = new("8a8f98"), Amber = new("f2a900"), BeaconBlack = new("1d1f24");

    /// <summary>A stop sign (red octagon) or give way sign (white triangle, red border) on a pole at the near-side kerb, facing the traffic.</summary>
    void SignPost(MeshBuilder mb, RoadNode n, RoadSegment s, ApproachSign sign)
    {
        if (!InboundSpan(s, n.Id, out _, out _)) return;
        var into = _city.Roads.EndDir(s, n.Id, true);
        float trim = s.A == n.Id ? s.TrimA : s.TrimB;
        var l = Geo.Left(into);
        var at = n.Pos - into * (trim + 1.6f) + l * (s.HalfWidth + 0.75f);
        float h = n.Height + 0.1f;
        mb.Cylinder(at, 0.06f, h, h + 2.3f, PoleGrey, PoleGrey, 6);
        var up = Vector3.Up; var side = new Vector3(l.X, 0, l.Y); var face = new Vector3(-into.X, 0, -into.Y);
        var c = new Vector3(at.X, h + 2.7f, at.Y) + face * 0.07f;
        void Poly(Vector3 centre, float r, int sides, float rot, Color col)
        {
            for (int i = 0; i < sides; i++)
            {
                float a0 = rot + Mathf.Tau * i / sides, a1 = rot + Mathf.Tau * (i + 1) / sides;
                var p0 = centre + side * (r * Mathf.Cos(a0)) + up * (r * Mathf.Sin(a0));
                var p1 = centre + side * (r * Mathf.Cos(a1)) + up * (r * Mathf.Sin(a1));
                mb.Tri(centre, p0, p1, col); mb.Tri(centre, p1, p0, col);
            }
        }
        if (sign == ApproachSign.Stop)
        {
            Poly(c, 0.62f, 8, Mathf.Tau / 16, SignRed);
            Poly(c + face * 0.02f, 0.27f, 4, Mathf.Tau / 8, Pal.Mark); // the white lettering, as a block
        }
        else
        {
            Poly(c, 0.75f, 3, -Mathf.Tau / 4, SignRed);                 // point down
            Poly(c + face * 0.02f, 0.45f, 3, -Mathf.Tau / 4, Pal.Mark);
        }
    }

    /// <summary>Arrows painted in each lane before a junction, where the road has more than one lane in or the player has set lane control.</summary>
    void LaneArrows(MeshBuilder mb, RoadNode n, RoadSegment s)
    {
        int e = s.EndAt(n.Id);
        int lanes = s.LanesInto(e);
        var set = s.LaneTurns[e];
        if (set != null && set.Length != lanes) set = null;
        if (lanes == 0 || (lanes < 2 && set == null)) return;
        float trim = e == 0 ? s.TrimA : s.TrimB;
        if (s.Length - s.TrimA - s.TrimB < 22) return;
        byte can = LaneGraph.TurnsAvailable(_city.Roads, s, n.Id);
        var mask = set ?? LaneGraph.DefaultLaneTurns(lanes);
        var rt = s.RT;
        float x = e == 1 ? s.Length - trim - 7.5f : trim + 7.5f;
        var d = s.Center.DirAt(x) * (e == 1 ? 1 : -1);
        var l = Geo.Left(d);
        float h = s.HeightAtS(x) + 0.207f;
        for (int i = 0; i < lanes; i++)
        {
            int bits = mask[i] & can;
            if (bits == 0) continue;
            float off = rt.OneWay ? ((lanes - 1) * 0.5f - i) * rt.LaneWidth : rt.Median * 0.5f + (i + 0.5f) * rt.LaneWidth;
            var c = s.Center.PointAt(x) + l * off;
            bool ahead = (bits & TurnBits.Straight) != 0;
            Bar(mb, c - d * (ahead ? 0.5f : 1.0f), d, ahead ? 1.9f : 1.4f, 0.1f, h, Pal.Mark);
            if (ahead) mb.GroundPoly(new[] { c + d * 2.5f, c + d * 1.4f + l * 0.45f, c + d * 1.4f - l * 0.45f }, h, Pal.Mark);
            foreach (var (bit, sd) in new[] { (TurnBits.Left, 1f), (TurnBits.Right, -1f) })
            {
                if ((bits & bit) == 0) continue;
                var t = l * sd;
                var elbow = c + d * 0.3f;
                Bar(mb, elbow + t * 0.4f, t, 0.45f, 0.1f, h, Pal.Mark);
                mb.GroundPoly(sd > 0 ? new[] { elbow + t * 1.35f, elbow + t * 0.7f - d * 0.42f, elbow + t * 0.7f + d * 0.42f }
                                     : new[] { elbow + t * 1.35f, elbow + t * 0.7f + d * 0.42f, elbow + t * 0.7f - d * 0.42f }, h, Pal.Mark);
            }
        }
    }

    /// <summary>Zebra stripes with Belisha beacons, or the studs and signal poles of a push-button crossing.</summary>
    void Crossings(MeshBuilder mb, RoadSegment s)
    {
        for (int e = 0; e < 2; e++)
        {
            var kind = s.Cross[e];
            if (kind == Crossing.None) continue;
            float at = s.CrossingS(e);
            var c = s.Center.PointAt(at); var d = s.Center.DirAt(at); var l = Geo.Left(d);
            float h = s.HeightAtS(at) + 0.208f, hw = s.HalfWidth;
            var node = _city.Roads.Nodes[s.NodeAt(e)];
            if (kind == Crossing.Zebra)
            {
                for (float u = -hw + 0.35f; u < hw - 0.6f; u += 1.0f)
                    Bar(mb, c + l * (u + 0.25f), d, 1.3f, 0.25f, h, Pal.Mark);
                foreach (float side in new[] { -1f, 1f })
                {
                    // Belisha beacon: black and white pole, amber globe (the glow is a lamp drawn with the traffic)
                    var p = c + l * side * (hw + 0.55f) + d * side * 1.5f;
                    float g = s.HeightAtS(at) + 0.1f;
                    for (int k = 0; k < 4; k++) mb.Cylinder(p, 0.07f, g + k * 0.55f, g + (k + 1) * 0.55f, k % 2 == 0 ? BeaconBlack : Pal.Mark, Pal.Mark, 6);
                    mb.Cylinder(p, 0.2f, g + 2.2f, g + 2.55f, Amber, Amber, 8);
                }
            }
            else
            {
                foreach (float edge in new[] { -1.35f, 1.35f })
                    for (float u = -hw + 0.3f; u < hw - 0.2f; u += 0.7f)
                        Bar(mb, c + d * edge + l * u, l, 0.14f, 0.09f, h, Pal.Mark);
                if (!node.Signalled)
                    foreach (float side in new[] { -1f, 1f })
                        Models.Place(mb, "props", "prop_trafficlight", c + l * side * (hw + 0.6f) - d * side * 1.9f, s.HeightAtS(at) + 0.1f, d * side);
            }
        }
    }

    static void Bar(MeshBuilder mb, SV2 c, SV2 along, float halfLen, float halfWid, float h, Color col)
    {
        var n = new SV2(-along.Y, along.X) * halfWid; var a = along * halfLen;
        mb.GroundQuad(c - a - n, c + a - n, c + a + n, c - a + n, h, col);
    }

    static void Strip(MeshBuilder mb, RoadSegment s, float o0, float o1, float dh, Color col, float s0, float s1) =>
        StripF(mb, s, _ => (o0, o1), dh, col, s0, s1);

    /// <summary>A strip whose sideways offsets can change along the road (tapers). It starts and ends exactly at s0 and s1.</summary>
    static void StripF(MeshBuilder mb, RoadSegment s, Func<float, (float, float)> off, float dh, Color col, float s0, float s1)
    {
        var P = s.Center.P; var cum = s.Center.Cum;
        s0 = Mathf.Max(s0, 0); s1 = Mathf.Min(s1, s.Length);
        if (s1 - s0 < 0.01f) return;
        var at = new List<float> { s0 };
        for (int i = 0; i < P.Length; i++) if (cum[i] > s0 + 0.05f && cum[i] < s1 - 0.05f) at.Add(cum[i]);
        at.Add(s1);
        SV2 prevL = default, prevR = default; float prevH = 0; bool have = false;
        foreach (float si in at)
        {
            var d = DirNear(s, si);
            var left = Geo.Left(d);
            var c = s.Center.PointAt(si);
            var (o0, o1) = off(si);
            var L = c + left * o1; var R = c + left * o0;
            float h = s.HeightAtS(si) + dh;
            if (have)
            {
                var a = MeshBuilder.P(prevL, prevH); var b = MeshBuilder.P(L, h);
                var cc = MeshBuilder.P(R, h); var e = MeshBuilder.P(prevR, prevH);
                if ((b - a).Cross(cc - a).Y < 0) mb.Quad(a, e, cc, b, col); else mb.Quad(a, b, cc, e, col);
            }
            prevL = L; prevR = R; prevH = h; have = true;
        }
    }

    /// <summary>The direction of a road at s, smoothed across polyline corners so strips meet without notches.</summary>
    static SV2 DirNear(RoadSegment s, float si)
    {
        var P = s.Center.P; var cum = s.Center.Cum;
        for (int i = 0; i < P.Length; i++)
            if (Mathf.Abs(cum[i] - si) < 0.05f)
                return Geo.Norm(i == 0 ? P[1] - P[0] : i == P.Length - 1 ? P[i] - P[i - 1] : P[i + 1] - P[i - 1]);
        return s.Center.DirAt(Mathf.Clamp(si, 0.01f, s.Length - 0.01f));
    }

    /// <summary>Asphalt colour of a road's top.</summary>
    static Color TopColour(RoadSegment s) => RoadType.IsRing(s.Type) ? Pal.AsphaltL : s.Type == RoadType.IndustrialRoad ? IndustrialTop : Pal.Asphalt;

    /// <summary>The stretch of a road clear of junctions, tapers and hatching, padded by 'pad' metres (the old trim + pad when nothing else applies).</summary>
    (float a, float b) Plain(RoadSegment s, float pad)
    {
        var e0 = _joins.End(s.Id, 0); var e1 = _joins.End(s.Id, 1);
        float a = Mathf.Max(s.TrimA + pad, e0.MarkFrom + pad - 2), b = s.Length - Mathf.Max(s.TrimB + pad, e1.MarkFrom + pad - 2);
        return (a, b);
    }

    // ---------------------------------------------------------------- junction surfaces and hatching

    /// <summary>The paved middle of a junction, its kerbed corners and pavements, and any hatched gores.</summary>
    void JunctionSurface(MeshBuilder mb, JunctionShape j)
    {
        var node = _city.Roads.Nodes[j.Node];
        var top = Pal.Asphalt;
        if (node.Segs.All(id => _city.Roads.Segments[id].Type == RoadType.IndustrialRoad)) top = IndustrialTop;
        var o = j.Outline; var oh = j.OutlineH;
        for (int t = 0; t + 2 < j.Tris.Length; t += 3)
        {
            int ia = j.Tris[t], ib = j.Tris[t + 1], ic = j.Tris[t + 2];
            Flat(mb, MeshBuilder.P(o[ia], oh[ia] + 0.16f), MeshBuilder.P(o[ib], oh[ib] + 0.16f), MeshBuilder.P(o[ic], oh[ic] + 0.16f), top);
        }
        foreach (var c in j.Corners)
        {
            bool kerbed = !c.Verge;
            for (int i = 0; i + 1 < c.Kerb.Length; i++)
            {
                float h0 = c.H[i], h1 = c.H[i + 1];
                FlatQuad(mb, c.Kerb[i], c.Kerb[i + 1], c.Back[i + 1], c.Back[i], h0 + 0.10f, h1 + 0.10f, c.Verge ? Verge : Pal.Pave);
                if (kerbed)
                {
                    var k0 = c.Kerb[i] + Geo.Norm(c.Back[i] - c.Kerb[i]) * 0.25f;
                    var k1 = c.Kerb[i + 1] + Geo.Norm(c.Back[i + 1] - c.Kerb[i + 1]) * 0.25f;
                    FlatQuad(mb, c.Kerb[i], c.Kerb[i + 1], k1, k0, h0 + 0.13f, h1 + 0.13f, Kerb);
                }
            }
        }
        for (int i = 0; i < j.Noses.Count; i++)
        {
            var nose = j.Noses[i]; float nh = j.NoseH[i];
            mb.GroundPoly(nose, nh + 0.11f, Pal.Pave);
            var k0 = nose[0] + Geo.Norm(nose[3] - nose[0]) * 0.25f; var k1 = nose[3] + Geo.Norm(nose[0] - nose[3]) * 0.25f;
            mb.GroundQuad(nose[0], k0, k1, nose[3], nh + 0.14f, Kerb);
        }
        foreach (var g in j.Gores)
        {
            var mid = (g.Left + g.Right) * 0.5f;
            float len = SV2.Distance(g.Apex, mid);
            if (len < 1) continue;
            var ax = (mid - g.Apex) / len; var side = Geo.Left(ax);
            // which way the gore opens: Left is on the +side, Right on the -side
            float wNose = SV2.Distance(g.Left, g.Right);
            float sgn = SV2.Dot(g.Left - mid, side) >= 0 ? 1 : -1;
            HatchArea(mb, (x, u) => g.Apex + ax * x + side * u * sgn, _ => g.Height + 0.205f, x => wNose * x / len, 0, len, g.Kind, g.Flow, 2.2f, false);
        }
    }

    /// <summary>The hatched areas down the middle of a road near its ends: lane drops, ghost islands and roundabout splitters.</summary>
    void Hatching(MeshBuilder mb, RoadSegment s)
    {
        for (int e = 0; e < 2; e++)
        {
            var es = _joins.End(s.Id, e);
            if (es.Hatch == null) continue;
            float x0 = es.Hatch[0].x, x1 = es.Hatch[^1].x;
            float Sa(float x) => e == 0 ? x : s.Length - x;
            float spacing = s.RT.SpeedMph >= 40 ? 3.2f : 2.4f;
            HatchArea(mb, (x, u) =>
            {
                float sa = Mathf.Clamp(Sa(x), 0, s.Length);
                var d = s.Center.DirAt(Mathf.Clamp(sa, 0.01f, s.Length - 0.01f)) * (e == 0 ? 1 : -1);
                return s.Center.PointAt(sa) - Geo.Left(d) * u;
            }, x => s.HeightAtS(Mathf.Clamp(Sa(x), 0, s.Length)) + 0.205f, x => RoadJoins.HatchWidth(es, x), x0, x1, es.Kind, es.Flow, spacing, true);
        }
    }

    /// <summary>
    /// A UK hatched area in a local frame: x runs along it, u across (width w(x), centred on u = 0).
    /// White boundary lines either side, closed across any blunt end, filled with diagonal stripes
    /// (diagram 1040) or with chevrons pointing the way the traffic goes (diagram 1040.4).
    /// </summary>
    static void HatchArea(MeshBuilder mb, Func<float, float, SV2> map, Func<float, float> height, Func<float, float> width,
        float x0, float x1, HatchKind kind, int flow, float spacing, bool edges)
    {
        const float Line = 0.15f, Stripe = 0.2f;
        float step = 0.6f;
        // boundary lines
        for (float x = x0; x < x1 - 0.01f; x += step)
        {
            float xa = x, xb = Mathf.Min(x + step, x1);
            float wa = width(xa), wb = width(xb);
            if (wa < 0.05f && wb < 0.05f) continue;
            foreach (float sd in new[] { 1f, -1f })
            {
                float ua = sd * wa * 0.5f, ub = sd * wb * 0.5f;
                float ia = sd * Mathf.Max(0, wa * 0.5f - Line), ib = sd * Mathf.Max(0, wb * 0.5f - Line);
                FlatQuad(mb, map(xa, ia), map(xb, ib), map(xb, ub), map(xa, ua), height(xa) + 0.004f, height(xb) + 0.004f, Pal.Mark);
            }
        }
        if (edges)
            foreach (float xe in new[] { x0, x1 })
            {
                float we = width(xe);
                if (we < 0.4f) continue;
                float dx = xe == x0 ? Line : -Line;
                FlatQuad(mb, map(xe, -we * 0.5f), map(xe, we * 0.5f), map(xe + dx, we * 0.5f), map(xe + dx, -we * 0.5f), height(xe) + 0.004f, height(xe) + 0.004f, Pal.Mark);
            }
        // the fill
        for (float x = x0 + spacing * 0.5f; x < x1; x += spacing)
        {
            float w = width(x);
            if (w < 0.6f) continue;
            float half = w * 0.5f - Line;
            if (kind == HatchKind.Chevron)
            {
                // a V with its point the way the traffic goes
                float dir = flow >= 0 ? 1 : -1;
                float tip = x + dir * half * 0.9f;
                if (tip < x0 || tip > x1) continue;
                foreach (float sd in new[] { 1f, -1f })
                    Bar2(mb, map(x, sd * half), map(tip, 0), Stripe, height(x) + 0.002f, height(tip) + 0.002f);
            }
            else
            {
                // a diagonal across, at about 45 degrees
                float xb = x + w * 0.9f;
                if (xb > x1) { xb = x1; }
                float wb = width(xb);
                if (wb < 0.3f) { // run out to where the area closes
                    for (float t = xb; t > x; t -= 0.25f) { if (width(t) >= 0.6f) { xb = t; wb = width(t); break; } }
                }
                Bar2(mb, map(x, half), map(xb, -(wb * 0.5f - Line)), Stripe, height(x) + 0.002f, height(xb) + 0.002f);
            }
        }
    }

    /// <summary>A painted bar from a to b, 'wide' across.</summary>
    static void Bar2(MeshBuilder mb, SV2 a, SV2 b, float wide, float ha, float hb)
    {
        var d = Geo.Norm(b - a); var l = Geo.Left(d) * (wide * 0.5f);
        FlatQuad(mb, a - l, b - l, b + l, a + l, ha, hb, Pal.Mark);
    }

    /// <summary>A quad on the ground, a-b-c-d round its edge, with a height at the a/d end and the b/c end. Faces up whatever the winding.</summary>
    static void FlatQuad(MeshBuilder mb, SV2 a, SV2 b, SV2 c, SV2 d, float hStart, float hEnd, Color col)
    {
        var pa = MeshBuilder.P(a, hStart); var pb = MeshBuilder.P(b, hEnd); var pc = MeshBuilder.P(c, hEnd); var pd = MeshBuilder.P(d, hStart);
        Flat(mb, pa, pb, pc, col); Flat(mb, pa, pc, pd, col);
    }

    static void Flat(MeshBuilder mb, Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        if ((b - a).Cross(c - a).Y < 0) mb.Tri(a, c, b, col); else mb.Tri(a, b, c, col);
    }

    void Markings(MeshBuilder mb, RoadSegment s, RoadType rt)
    {
        var (a, b) = Plain(s, 2);
        if (b - a < 4) return;
        float m = rt.Median * 0.5f;
        if (rt.OneWay)
        {
            if (RoadType.IsRing(s.Type))
            {
                // two lanes round: a dashed line between them
                if (rt.LanesFwd > 1) for (float x = a - 1; x < b + 1; x += 6f) Dash(mb, s, x, Mathf.Min(x + 3f, b + 1), -0.1f, 0.1f, Pal.Mark);
                return;
            }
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
            if (n.RoundaboutId >= 0 && s.LanesInto(s.EndAt(n.Id)) == 0) continue; // a roundabout: heads only where traffic comes in
            var into = _city.Roads.EndDir(s, n.Id, true);
            float trim = s.A == n.Id ? s.TrimA : s.TrimB;
            var at = n.Pos - into * trim + Geo.Left(into) * (s.HalfWidth + 0.6f);
            Models.Place(mb, "props", "prop_trafficlight", at, n.Height + 0.1f, into);
        }
    }
}
