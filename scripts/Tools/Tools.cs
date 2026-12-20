using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Roads;
using Millbrook.Zoning;
using MillbrookGame.Render;
using MillbrookGame.Ui;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Tools;

/// <summary>A build or inspect tool. The game passes it ground positions under the mouse.</summary>
public abstract class Tool
{
    public Main Game;
    public City City => Game.City;
    public abstract string Name { get; }
    public virtual string Hint => "";
    public SV2 Hover;
    public bool HoverValid;
    public virtual void OnHover(SV2 p) { Hover = p; HoverValid = true; }
    public virtual void OnClick(SV2 p, MouseButton button, bool doubleClick) { }
    public virtual bool OnKey(Key key, bool shift) => false;
    public virtual void OnWheel(int dir) { }
    public virtual void Draw(Overlay o) { }
    public virtual void Cancel() { }
    public virtual void BuildOptions(VBoxContainer box) { }
    protected void Say(string msg) => Game.Hud.Toast(msg);
}

// ------------------------------------------------------------------ roads

public sealed class RoadTool : Tool
{
    public override string Name => "Roads";
    public int Type = RoadType.Street;
    public Kerbside Kerb = Kerbside.Unmarked;
    public BikeLane Bike = BikeLane.None;
    public bool Curve;
    /// <summary>Upgrade mode: click roads to change them to the chosen type, parking and bike lanes.</summary>
    public bool Upgrade;
    DrawSnap? _start;
    SV2? _ctrl;
    List<int> _upgradeSegs = new();
    string _upgradeKey = "";
    (List<int> clear, List<(int lot, float by)> trim) _upgradePreview;

    public RoadSpec Spec => new(Type, Kerb, Bike);

    static readonly Kerbside[] KerbCycle = { Kerbside.Unmarked, Kerbside.Bays, Kerbside.PayAndDisplay, Kerbside.SingleYellow, Kerbside.DoubleYellow };
    static readonly BikeLane[] BikeCycle = { BikeLane.None, BikeLane.Painted, BikeLane.Track };

    public override string Hint => Upgrade
        ? "Click a road to change it · Shift-click for the whole street · one-way: click again to turn it round"
        : _start == null ? "Click to start a road (snaps to road ends and roads)" :
          Curve && _ctrl == null && AutoBend(SnapAt(Hover)) == null ? "Click to set the bend · Alt frees the bend from the road end" :
          "Click to finish · right-click to stop · Shift snaps angles to 15°";

    /// <summary>How far the cursor reaches to grab a road, in metres: about 14 pixels at any zoom.</summary>
    float Reach => Mathf.Max(3f, Game.Cam.OrthoSize * 0.016f);

    DrawSnap SnapAt(SV2 p) => City.Roads.SnapDraw(p, Reach, _start, Input.IsKeyPressed(Key.Shift));

    /// <summary>The bend point for a curve: on a road end's tangent line (smooth), unless Alt is held.</summary>
    SV2 BendAt(SV2 p)
    {
        if (_start?.Tangent is SV2 t && !Input.IsKeyPressed(Key.Alt))
        {
            float along = SV2.Dot(p - _start.Value.Pos, t);
            return _start.Value.Pos + t * Mathf.Max(4f, along);
        }
        return p;
    }

    /// <summary>When a curve starts at a road end and the cursor is on another road end, the bend that joins them smoothly.</summary>
    SV2? AutoBend(DrawSnap end)
    {
        if (!Curve || _ctrl != null || _start?.Tangent is not SV2 ta || end.Tangent is not SV2 tb) return null;
        return City.Roads.SmoothJoin(_start.Value.Pos, ta, end.Pos, tb);
    }

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button == MouseButton.Right) { Cancel(); return; }
        if (button != MouseButton.Left) return;
        if (Upgrade) { ClickUpgrade(p); return; }
        if (_start == null)
        {
            var s = City.Roads.SnapDraw(p, Reach);
            _start = s; return;
        }
        var end = SnapAt(p);
        var auto = AutoBend(end);
        if (Curve && _ctrl == null && auto == null) { _ctrl = BendAt(p); return; }
        var ctrl = auto ?? _ctrl;
        if (City.BuildRoad(_start.Value.Pos, ctrl, end.Pos, Spec, checkAngles: true))
        {
            // carry on from the end just built (it is now a road end, so the next piece continues smoothly)
            _start = City.Roads.SnapDraw(end.Pos, 1f);
            _ctrl = null;
        }
        Say(City.LastMessage);
    }

    void ClickUpgrade(SV2 p)
    {
        var segs = HoverSegs(p);
        if (segs.Count == 0) return;
        var s = City.Roads.Segments[segs[0]];
        if (s.Spec == Spec && s.RT.OneWay) City.ReverseRoads(segs);
        else City.UpgradeRoads(segs, Spec);
        _upgradeKey = "";
        Say(City.LastMessage);
    }

    List<int> HoverSegs(SV2 p)
    {
        int seg = City.Roads.NearestSegment(p, Reach, out _);
        if (seg < 0 || City.Roads.Segments[seg].Type == RoadType.RoundaboutRing) return new List<int>();
        return Input.IsKeyPressed(Key.Shift) ? City.Roads.StreetOf(seg) : new List<int> { seg };
    }

    public override void Cancel() { _start = null; _ctrl = null; }

    public override bool OnKey(Key key, bool shift)
    {
        if (key >= Key.Key1 && key <= Key.Key9)
        {
            int i = (int)(key - Key.Key1);
            if (i < RoadType.Menu.Length) SetType(RoadType.Menu[i]);
            return true;
        }
        if (key == Key.C) { Curve = !Curve; _ctrl = null; Game.Hud.RefreshOptions(); return true; }
        if (key == Key.U) { Upgrade = !Upgrade; Cancel(); Game.Hud.RefreshOptions(); return true; }
        if (key == Key.K) { Kerb = KerbCycle[(Array.IndexOf(KerbCycle, Kerb) + 1) % KerbCycle.Length]; Game.Hud.RefreshOptions(); return true; }
        if (key == Key.G) { Bike = BikeCycle[(Array.IndexOf(BikeCycle, Bike) + 1) % BikeCycle.Length]; Game.Hud.RefreshOptions(); return true; }
        if (key == Key.Backspace && _ctrl != null) { _ctrl = null; return true; }
        return false;
    }

    /// <summary>For the screenshot runs: pick a road type as the buttons do.</summary>
    public void SetTypeForShots(int type) => SetType(type);

    void SetType(int type)
    {
        Type = type;
        var rt = RoadType.Get(type);
        Kerb = rt.DefaultKerb; Bike = rt.DefaultBike;
        Game.Hud.RefreshOptions();
    }

    static readonly Color Ok = new(0.31f, 0.9f, 0.55f, 0.45f), Bad = new(1, 0.3f, 0.3f, 0.45f), SnapCol = new(1, 1, 1, 0.95f), GuideCol = new(0.45f, 0.75f, 1f, 0.8f);

    public override void Draw(Overlay o)
    {
        if (Upgrade) { DrawUpgrade(o); return; }
        var spec = Spec;
        var snap = SnapAt(Hover);
        DrawSnapMarker(o, snap);
        if (_start == null) { if (!snap.Snapped) o.Marker(Hover, 1.5f, new Color(0.3f, 0.9f, 0.55f, 0.8f)); Game.Hud.SetCursorText(snap.Label); return; }
        var a = _start.Value.Pos;
        DrawSnapMarker(o, _start.Value);
        if (Curve && _ctrl == null && AutoBend(snap) == null)
        {
            var bend = BendAt(Hover);
            o.Line(a, bend, 0.6f, new Color(1, 1, 1, 0.6f));
            o.Marker(bend, 1.2f, new Color(1, 0.85f, 0.3f, 0.9f));
            Game.Hud.SetCursorText(_start.Value.Tangent.HasValue ? "bend follows the road end (Alt frees it)" : "set the bend");
            return;
        }
        var ctrl = AutoBend(snap) ?? _ctrl;
        var b = snap.Pos;
        var curve = ctrl.HasValue ? CubicBezier.Quadratic(a, ctrl.Value, b) : CubicBezier.Line(a, b);
        var pl = curve.Flatten(2f);
        float cost = City.RoadCost(a, ctrl, b, spec);
        string problem = SV2.Distance(a, b) < 8 ? "too short" : City.Roads.CheckRoad(a, ctrl, b, Type);
        bool afford = City.Settings.FreeBuilding || City.Council.CanAfford(cost);
        bool good = afford && problem == null;
        bool water = pl.P.Any(p => City.Terrain.IsWater(p));
        if (snap.Kind == SnapKind.Guide) o.Line(snap.GuideFrom, snap.GuideFrom + (b - snap.GuideFrom) * 1.6f, 0.3f, GuideCol);
        o.Ribbon(pl.P, spec.HalfWidthWithPavement, good ? Ok : Bad);
        o.Ribbon(pl.P, spec.HalfWidth, good ? new Color(0.2f, 0.6f, 0.4f, 0.35f) : new Color(0.7f, 0.2f, 0.2f, 0.35f));
        o.Ribbon(pl.P, 0.35f, new Color(1, 1, 1, 0.8f));
        if (spec.RT.OneWay) DrawArrows(o, pl, 1);
        if (ctrl.HasValue) o.Marker(ctrl.Value, 1.5f, new Color(1, 0.85f, 0.3f, 0.9f));
        string what = problem ?? (afford ? null : "not enough money");
        Game.Hud.SetCursorText($"{pl.Length:F0} m · £{cost:N0}{(water ? " · bridge" : "")}{(snap.Label != null ? " · " + snap.Label : "")}{(what != null ? " · " + what : "")}");
    }

    void DrawSnapMarker(Overlay o, DrawSnap s)
    {
        switch (s.Kind)
        {
            case SnapKind.End: o.Ring(s.Pos, 3.2f, 0.7f, SnapCol); o.Marker(s.Pos, 1.2f, SnapCol); break;
            case SnapKind.Junction: o.Ring(s.Pos, 3.2f, 0.7f, new Color(1, 0.85f, 0.3f, 0.95f)); break;
            case SnapKind.Road: o.Marker(s.Pos, 2.0f, SnapCol); break;
            case SnapKind.Guide: o.Marker(s.Pos, 1.4f, GuideCol); break;
        }
    }

    static void DrawArrows(Overlay o, Polyline pl, int dir)
    {
        for (float x = 6; x < pl.Length - 4; x += 14)
        {
            var d = pl.DirAt(x) * dir; var l = Geo.Left(d); var c = pl.PointAt(x);
            o.Line(c - d * 1.5f, c + d * 1.2f, 0.4f, new Color(1, 1, 1, 0.9f));
            o.Line(c + d * 1.6f, c + d * 0.4f + l * 1.0f, 0.4f, new Color(1, 1, 1, 0.9f));
            o.Line(c + d * 1.6f, c + d * 0.4f - l * 1.0f, 0.4f, new Color(1, 1, 1, 0.9f));
        }
    }

    void DrawUpgrade(Overlay o)
    {
        var segs = HoverSegs(Hover);
        if (segs.Count == 0) { Game.Hud.SetCursorText("pick a road"); _upgradeKey = ""; return; }
        var spec = Spec;
        var first = City.Roads.Segments[segs[0]];
        bool flip = first.Spec == spec && first.RT.OneWay;
        string key = string.Join(",", segs) + spec + City.Roads.Version;
        if (key != _upgradeKey) { _upgradeKey = key; _upgradePreview = City.FrontageAfterUpgrade(segs, spec); _upgradeSegs = segs; }
        float cost = segs.Sum(id => City.Roads.UpgradeCost(id, spec));
        foreach (var id in segs)
        {
            var s = City.Roads.Segments[id];
            float outer = City.Roads.OuterAfterUpgrade(id, spec, true);
            o.Ribbon(s.Center.P, Mathf.Max(outer, s.HalfWidthWithPavement), new Color(0.35f, 0.66f, 0.94f, 0.4f));
            if (spec.RT.OneWay) DrawArrows(o, s.Center, flip ? -s.OneWayDir : s.Flip ? -1 : 1);
        }
        foreach (var lot in _upgradePreview.clear) o.Fill(City.Zones.Lots[lot].Corners, new Color(1, 0.25f, 0.2f, 0.5f));
        foreach (var (lot, _) in _upgradePreview.trim) o.Outline(City.Zones.Lots[lot].Corners, 0.4f, new Color(1, 0.85f, 0.3f, 0.8f));
        float len = segs.Sum(id => City.Roads.Segments[id].Length);
        string now = Millbrook.City.Describe(first.Spec);
        Game.Hud.SetCursorText(flip ? $"{len:F0} m · turn the one-way round" :
            cost <= 0 ? $"{now} · no change" :
            $"{len:F0} m: {now} → {Millbrook.City.Describe(spec)} · £{cost:N0}" +
            (_upgradePreview.trim.Count > 0 ? $" · {_upgradePreview.trim.Count} front gardens shorter" : "") +
            (_upgradePreview.clear.Count > 0 ? $" · clears {_upgradePreview.clear.Count} lots" : ""));
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Roads");
        var mode = new HBoxContainer(); box.AddChild(mode);
        UiKit.Button(mode, "Build", () => { Upgrade = false; Cancel(); Game.Hud.RefreshOptions(); }, !Upgrade, 110);
        UiKit.Button(mode, "Upgrade (U)", () => { Upgrade = true; Cancel(); Game.Hud.RefreshOptions(); }, Upgrade, 110);
        var grid = new GridContainer { Columns = 2 };
        box.AddChild(grid);
        for (int i = 0; i < RoadType.Menu.Length; i++)
        {
            int t = RoadType.Menu[i];
            var rt = RoadType.Get(t);
            UiKit.Button(grid, $"{i + 1} {rt.Name}", () => SetType(t), Type == t, 150);
        }
        var rtSel = RoadType.Get(Type);
        UiKit.Small(box, $"{rtSel.Blurb}\n{rtSel.Lanes} lanes{(rtSel.OneWay ? ", one way" : "")} · {rtSel.SpeedMph} mph · £{Spec.CostPerMetre:N0}/m");
        if (!Upgrade)
        {
            var row = new HBoxContainer(); box.AddChild(row);
            UiKit.Button(row, "Straight", () => { Curve = false; Game.Hud.RefreshOptions(); }, !Curve, 110);
            UiKit.Button(row, "Curved (C)", () => { Curve = true; Game.Hud.RefreshOptions(); }, Curve, 110);
        }
        UiKit.Small(box, "KERBSIDE (K)");
        var kerb = new HFlowContainer(); box.AddChild(kerb);
        foreach (var k in KerbCycle)
        {
            var kk = k;
            UiKit.Button(kerb, RoadType.KerbName(k), () => { Kerb = kk; Game.Hud.RefreshOptions(); }, Kerb == k, 0);
        }
        UiKit.Small(box, Kerb switch
        {
            Kerbside.Bays => "Marked bays on both sides (adds 2 m each side).\nShoppers and visitors park here free.",
            Kerbside.PayAndDisplay => "Marked bays that charge the parking tariff.\nThe money goes to the council.",
            Kerbside.SingleYellow => "No parking 8:00–18:30. Terraced homes\ncan only park outside in the evening.",
            Kerbside.DoubleYellow => "No parking at any time. Keeps the road clear;\nterraced homes must park elsewhere.",
            _ => "No markings: residents park outside their homes.",
        });
        UiKit.Small(box, "CYCLING (G)");
        var bike = new HBoxContainer(); box.AddChild(bike);
        foreach (var bl in BikeCycle)
        {
            var bb = bl;
            UiKit.Button(bike, RoadType.BikeName(bl), () => { Bike = bb; Game.Hud.RefreshOptions(); }, Bike == bl, 0);
        }
        UiKit.Small(box, Bike switch
        {
            BikeLane.Painted => "A 1.5 m lane painted beside the traffic.\nMore people cycle where lanes join up.",
            BikeLane.Track => "A 2 m kerbed track behind the kerb. Safest,\nso the most people cycle; can run beside dual carriageways.",
            _ => "Only keen cyclists ride here.",
        });
        var roads = City.Roads;
        UiKit.Small(box, $"Town: {roads.BikeLaneMetres / 1000:F1} km of bike lanes · {City.Parking.BaysInUse:N0} of {City.Parking.BaysTotal:N0} bays in use");
        UiKit.Small(box, Upgrade ? "Shift-click changes the whole street. Wider roads\nnarrow the pavement first, then front gardens." :
                                   "Starts and ends snap to road ends (white ring),\njunctions (amber) and roads. Blue lines are guides.");
    }
}

// ------------------------------------------------------------------ roundabouts

public sealed class RoundaboutTool : Tool
{
    public override string Name => "Roundabout";
    public float Radius = 22;
    public override string Hint => "Click to place · [ ] or Ctrl+wheel to resize";

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button != MouseButton.Left) return;
        City.BuildRoundabout(p, Radius);
        Say(City.LastMessage);
    }

    public override bool OnKey(Key key, bool shift)
    {
        if (key == Key.Bracketleft) { Radius = Mathf.Max(12, Radius - 2); return true; }
        if (key == Key.Bracketright) { Radius = Mathf.Min(50, Radius + 2); return true; }
        return false;
    }

    public override void OnWheel(int dir) { Radius = Mathf.Clamp(Radius + dir * 2, 12, 50); }

    public override void Draw(Overlay o)
    {
        o.Ring(Hover, Radius, RoadType.Get(RoadType.RoundaboutRing).HalfWidth * 2, new Color(0.31f, 0.9f, 0.55f, 0.5f));
        Game.Hud.SetCursorText($"radius {Radius:F0} m · £{Mathf.Tau * Radius * RoadType.Get(RoadType.RoundaboutRing).CostPerMetre:N0}");
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Roundabout");
        UiKit.Small(box, "Cuts any roads inside the circle and joins them\nto a one-way ring that flows clockwise.");
        var row = new HBoxContainer(); box.AddChild(row);
        UiKit.Button(row, "Smaller", () => Radius = Mathf.Max(12, Radius - 4), false, 100);
        UiKit.Button(row, "Larger", () => Radius = Mathf.Min(50, Radius + 4), false, 100);
    }
}

// ------------------------------------------------------------------ zoning

public sealed class ZoneTool : Tool
{
    public override string Name => "Zoning";
    public ZoneType Type = ZoneType.Residential;
    public Style Style = Style.Semi;
    public Tenure Tenure = Tenure.Private;
    public readonly List<SV2> Points = new();
    ZonePlan _plan;
    string _planKey = "";
    double _planTimer;

    public override string Hint => Points.Count < 3 ? "Click to add points around the land (snaps to roads, junctions and corners · Alt places freely · Shift 15°)"
        : "Click the first point, double-click or Enter to confirm · Backspace removes a point · right-click cancels";

    float Reach => Mathf.Max(3f, Game.Cam.OrthoSize * 0.016f);

    /// <summary>Where a click at p would put the next point: snapped to junctions, corners, roads and guide lines unless Alt is held.</summary>
    PlotSnap SnapAt(SV2 p) => Input.IsKeyPressed(Key.Alt) ? new PlotSnap { Pos = p } : City.SnapPlot(p, Reach, Points, Input.IsKeyPressed(Key.Shift));

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button == MouseButton.Right) { Cancel(); return; }
        if (button != MouseButton.Left) return;
        if (dbl && Points.Count >= 3) { Confirm(); return; }
        var snap = SnapAt(p);
        if (snap.Kind == PlotSnapKind.Close) { Confirm(); return; }
        if (Points.Count > 0 && SV2.Distance(Points[^1], snap.Pos) < 3) return;
        Points.Add(snap.Pos);
    }

    public void Confirm()
    {
        if (Points.Count < 3) return;
        var z = City.CreateZone(Points.ToList(), Type, Style, Tenure);
        if (z != null) Audio.AudioManager.Play("zone");
        Say(City.LastMessage);
        if (z != null) { Points.Clear(); _plan = null; _planKey = ""; }
    }

    public override bool OnKey(Key key, bool shift)
    {
        if (key == Key.Enter || key == Key.KpEnter) { Confirm(); return true; }
        if (key == Key.Backspace && Points.Count > 0) { Points.RemoveAt(Points.Count - 1); return true; }
        return false;
    }

    public override void Cancel() { Points.Clear(); _plan = null; _planKey = ""; }

    public void SetType(ZoneType t)
    {
        Type = t;
        Style = StyleInfo.For(t).First().Style;
        if (t == ZoneType.Residential) Style = Style.Semi;
        _planKey = "";
        Game.Hud.RefreshOptions();
    }

    public override void Draw(Overlay o)
    {
        var pts = Points.ToList();
        var snap = HoverValid ? SnapAt(Hover) : new PlotSnap { Pos = Hover };
        if (HoverValid && pts.Count > 0 && snap.Kind != PlotSnapKind.Close) pts.Add(snap.Pos);
        string snapText = snap.Label;
        if (HoverValid)
        {
            // show what the cursor has caught
            var white = new Color(1, 1, 1, 0.95f); var amber = new Color(1, 0.85f, 0.3f, 0.95f); var blue = new Color(0.45f, 0.75f, 1f, 0.8f);
            switch (snap.Kind)
            {
                case PlotSnapKind.Close: o.Ring(snap.Pos, 3.2f, 0.7f, new Color(0.31f, 0.9f, 0.55f, 0.95f)); break;
                case PlotSnapKind.Junction: o.Ring(snap.Pos, 3.2f, 0.7f, amber); break;
                case PlotSnapKind.Corner: o.Ring(snap.Pos, 2.2f, 0.5f, white); o.Marker(snap.Pos, 0.9f, white); break;
                case PlotSnapKind.Road: o.Marker(snap.Pos, 2.0f, white); break;
                case PlotSnapKind.Guide: o.Line(snap.GuideFrom, snap.GuideFrom + (snap.Pos - snap.GuideFrom) * 1.5f, 0.3f, blue); o.Marker(snap.Pos, 1.4f, blue); break;
                default: if (pts.Count == 0) o.Marker(Hover, 1.5f, new Color(0.3f, 0.9f, 0.55f, 0.8f)); break;
            }
        }
        if (pts.Count < 3) Game.Hud.SetCursorText(pts.Count == 2 ? $"{SV2.Distance(pts[0], pts[1]):F0} m{(snapText != null ? " · " + snapText : "")}" : snapText);
        var col = Type switch { ZoneType.Residential => new Color(0.31f, 0.9f, 0.55f), ZoneType.Commercial => new Color(0.35f, 0.66f, 0.94f), _ => new Color(0.96f, 0.77f, 0.25f) };
        if (pts.Count >= 3)
        {
            o.Fill(pts, new Color(col, 0.22f));
            // live preview of roads and lots, refreshed a few times a second
            string key = string.Join(";", pts.Select(p => $"{p.X:F0},{p.Y:F0}")) + Type + Style + Tenure;
            _planTimer -= 1 / 60.0;
            if (key != _planKey && _planTimer <= 0)
            {
                _planKey = key; _planTimer = 0.15;
                _plan = City.PreviewZone(pts, Type, Style, Tenure);
            }
            if (_plan != null)
            {
                foreach (var (a, c, b) in _plan.NewRoads)
                {
                    var curve = c.HasValue ? CubicBezier.Quadratic(a, c.Value, b) : CubicBezier.Line(a, b);
                    o.Ribbon(curve.Flatten(2f).P, 3.5f, new Color(1, 1, 1, 0.35f));
                }
                foreach (var lot in _plan.Lots) o.Outline(lot, 0.35f, new Color(1, 1, 1, 0.75f));
                Game.Hud.SetCursorText((_plan.Error ?? $"{_plan.Lots.Count} lots · {(_plan.Homes > 0 ? _plan.Homes + " homes" : _plan.Jobs + " jobs")}" +
                    (_plan.SaleIncome > 0 ? $" · sells for £{_plan.SaleIncome:N0}" : Type == ZoneType.Residential ? " · council housing" : "")) +
                    (snapText != null ? " · " + snapText : ""));
            }
        }
        if (pts.Count >= 2) o.Outline(pts, 0.8f, new Color(col, 0.95f), pts.Count >= 3);
        foreach (var p in Points) o.Marker(p, 1.6f, new Color(1, 1, 1, 0.95f));
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Draw zone");
        var row = new HBoxContainer(); box.AddChild(row);
        UiKit.Button(row, "Homes", () => SetType(ZoneType.Residential), Type == ZoneType.Residential, 92);
        UiKit.Button(row, "Shops/offices", () => SetType(ZoneType.Commercial), Type == ZoneType.Commercial, 120);
        UiKit.Button(row, "Industry", () => SetType(ZoneType.Industrial), Type == ZoneType.Industrial, 92);
        UiKit.Small(box, "STYLE");
        var row2 = new HFlowContainer(); box.AddChild(row2);
        foreach (var info in StyleInfo.For(Type))
        {
            var s = info.Style;
            UiKit.Button(row2, info.Name, () => { Style = s; _planKey = ""; Game.Hud.RefreshOptions(); }, Style == s, 0);
        }
        if (Type == ZoneType.Residential)
        {
            UiKit.Small(box, "TENURE");
            var row3 = new HBoxContainer(); box.AddChild(row3);
            UiKit.Button(row3, "Private", () => { Tenure = Tenure.Private; _planKey = ""; Game.Hud.RefreshOptions(); }, Tenure == Tenure.Private, 150);
            UiKit.Button(row3, "Social", () => { Tenure = Tenure.Social; _planKey = ""; Game.Hud.RefreshOptions(); }, Tenure == Tenure.Social, 150);
            UiKit.Small(box, Tenure == Tenure.Private
                ? "Lots are sold now for a one-off sum.\nOwners then pay council tax."
                : "The council keeps the homes and collects\nmonthly rent. Lower-income households move in.");
        }
        var row4 = new HBoxContainer(); box.AddChild(row4);
        UiKit.Button(row4, "Undo point", () => { if (Points.Count > 0) Points.RemoveAt(Points.Count - 1); }, false, 110);
        UiKit.Button(row4, "Confirm plot", Confirm, true, 150);
    }
}

// ------------------------------------------------------------------ bulldozer

public sealed class BulldozeTool : Tool
{
    public override string Name => "Bulldoze";
    public override string Hint => "Click a building to clear its lot, or a road to remove it";

    /// <summary>Roads are grabbed anywhere on their surface, and from a little further when zoomed out.</summary>
    float RoadReach
    {
        get
        {
            float reach = Mathf.Max(3f, Game.Cam.OrthoSize * 0.016f);
            int near = City.Roads.NearestSegment(Hover, reach + 12, out _);
            return near >= 0 ? Mathf.Max(reach, City.Roads.Segments[near].HalfWidth + reach * 0.5f) : reach;
        }
    }

    int HoverLot() => City.Zones.LotsNear(Hover, 40).FirstOrDefault(l => Geo.PointInPolygon(Hover, City.Zones.Lots[l].Corners), -1);

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button != MouseButton.Left) return;
        int lot = HoverLot();
        if (lot >= 0) { City.DemolishLot(lot); Audio.AudioManager.Play("demolish"); Say("Lot cleared"); return; }
        int seg = City.Roads.NearestSegment(p, RoadReach, out _);
        if (seg >= 0) { City.RemoveRoad(seg); Audio.AudioManager.Play("demolish"); Say("Road removed"); }
    }

    public override void Draw(Overlay o)
    {
        int lot = HoverLot();
        if (lot >= 0) { o.Fill(City.Zones.Lots[lot].Corners, new Color(1, 0.25f, 0.2f, 0.45f)); return; }
        int seg = City.Roads.NearestSegment(Hover, RoadReach, out _);
        if (seg >= 0) { var s = City.Roads.Segments[seg]; o.Ribbon(s.Center.P, s.HalfWidthWithPavement, new Color(1, 0.25f, 0.2f, 0.45f)); }
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Bulldoze");
        UiKit.Small(box, "Clearing a lot moves its household out\nand its workers lose their jobs.");
    }
}

// ------------------------------------------------------------------ inspect

public sealed class InspectTool : Tool
{
    public override string Name => "Inspect";
    public override string Hint => "Click a car or a building to see who's inside";
    public int Vehicle = -1;
    public int Building = -1;
    public int Stop = -1;
    public int Walker = -1;
    public bool Follow;

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button != MouseButton.Left) return;
        Vehicle = -1; Building = -1; Stop = -1; Walker = -1;
        float best = 9;
        foreach (var v in City.Traffic.Vehicles)
        {
            if (!v.Alive) continue;
            City.Traffic.Pose(v, out var vp, out _, out _);
            float d = SV2.Distance(vp, p);
            // long vehicles: also near their middle
            if (v.Length > 8) { City.Traffic.PoseBack(v, v.Length * 0.5f, out var mid, out _, out _); d = Math.Min(d, SV2.Distance(mid, p)); }
            if (d < best) { best = d; Vehicle = v.Id; }
        }
        if (Vehicle < 0)
        {
            float bs = 10;
            foreach (var st in City.Transit.Stops)
                if (st.Alive && SV2.Distance(st.Pos, p) < bs) { bs = SV2.Distance(st.Pos, p); Stop = st.Id; }
        }
        if (Vehicle < 0 && Stop < 0)
        {
            float bw = 2.5f;
            double now = City.Clock.Seconds;
            foreach (var w in City.Travel.Peds.All)
            {
                if (!w.Alive) continue;
                float d = SV2.Distance(City.Travel.Peds.Where(w, now, out _), p);
                if (d < bw) { bw = d; Walker = w.Id; }
            }
        }
        if (Vehicle < 0 && Stop < 0 && Walker < 0) Building = City.Zones.BuildingAt(p);
        if (dbl && (Vehicle >= 0 || Walker >= 0)) Follow = true;
    }

    public override bool OnKey(Key key, bool shift)
    {
        if (key == Key.F && (Vehicle >= 0 || Walker >= 0)) { Follow = !Follow; return true; }
        return false;
    }

    public override void Draw(Overlay o)
    {
        if (Vehicle >= 0)
        {
            var v = City.Traffic.Vehicles[Vehicle];
            if (!v.Alive) { Vehicle = -1; Follow = false; return; }
            City.Traffic.Pose(v, out var p, out _, out _);
            o.Ring(p, 4, 0.6f, new Color(1, 0.85f, 0.3f, 0.95f));
            // remaining route
            var pts = new List<SV2> { p };
            for (int i = v.RouteIdx + 1; i < v.Route.Length; i++)
            {
                var s = City.Roads.Segments[LaneGraph.SegOf(v.Route[i])];
                var seq = LaneGraph.DirOf(v.Route[i]) > 0 ? s.Center.P : s.Center.P.Reverse().ToArray();
                pts.AddRange(seq.Where((_, k) => k % 3 == 0));
            }
            o.Ribbon(pts, 0.6f, new Color(1, 0.85f, 0.3f, 0.6f));
            if (Follow) Game.Cam.Target = new Vector3(p.X, Game.Cam.Target.Y, p.Y);
        }
        if (Walker >= 0)
        {
            var w = City.Travel.Peds.All[Walker];
            if (!w.Alive) { Walker = -1; Follow = false; }
            else
            {
                var p = City.Travel.Peds.Where(w, City.Clock.Seconds, out _);
                o.Ring(p, 2, 0.4f, new Color(1, 0.85f, 0.3f, 0.95f));
                o.Ribbon(w.Path.Pts, 0.4f, new Color(1, 0.85f, 0.3f, 0.5f));
                if (Follow) Game.Cam.Target = new Vector3(p.X, Game.Cam.Target.Y, p.Y);
            }
        }
        if (Stop >= 0)
        {
            var st = City.Transit.Stops[Stop];
            if (!st.Alive) Stop = -1; else o.Ring(st.Pos, 5, 0.6f, new Color(1, 0.85f, 0.3f, 0.95f));
        }
        if (Building >= 0)
        {
            var b = City.Zones.Buildings[Building];
            if (!b.Alive) { Building = -1; return; }
            o.Outline(City.Zones.Lots[b.Lot].Corners, 0.6f, new Color(1, 0.85f, 0.3f, 0.95f));
        }
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Inspect");
        UiKit.Small(box, "Click a car to see its driver and route.\nDouble-click or F to follow it.\nClick a building to see who lives or works there.");
    }
}
