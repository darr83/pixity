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
    public bool Curve;
    RoadNetwork.SnapResult? _start;
    SV2? _ctrl;

    public override string Hint => _start == null ? "Click to start a road" :
        Curve && _ctrl == null ? "Click to set the bend" : "Click to finish · right-click to stop · Shift snaps to 15°";

    SV2 Snapped(SV2 p)
    {
        var s = City.Roads.Snap(p, RoadType.Get(Type).HalfWidth + 3);
        if (s.Node >= 0 || s.Seg >= 0) return s.Pos;
        if (Input.IsKeyPressed(Key.Shift) && _start != null)
        {
            var from = _ctrl ?? _start.Value.Pos;
            var d = p - from;
            float a = Mathf.Round(Mathf.Atan2(d.Y, d.X) / (Mathf.Pi / 12)) * (Mathf.Pi / 12);
            float len = Mathf.Round(d.Length());
            return from + len * new SV2(Mathf.Cos(a), Mathf.Sin(a));
        }
        return p;
    }

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button == MouseButton.Right) { Cancel(); return; }
        if (button != MouseButton.Left) return;
        if (_start == null) { _start = City.Roads.Snap(p, RoadType.Get(Type).HalfWidth + 3); return; }
        if (Curve && _ctrl == null) { _ctrl = p; return; }
        var end = Snapped(p);
        if (City.BuildRoad(_start.Value.Pos, _ctrl, end, Type))
        {
            _start = City.Roads.Snap(end, 4);
            _ctrl = null;
        }
        Say(City.LastMessage);
    }

    public override void Cancel() { _start = null; _ctrl = null; }

    public override bool OnKey(Key key, bool shift)
    {
        if (key >= Key.Key1 && key <= Key.Key5) { Type = (int)(key - Key.Key1); Game.Hud.RefreshOptions(); return true; }
        if (key == Key.C) { Curve = !Curve; _ctrl = null; Game.Hud.RefreshOptions(); return true; }
        return false;
    }

    public override void Draw(Overlay o)
    {
        var rt = RoadType.Get(Type);
        var snap = City.Roads.Snap(Hover, rt.HalfWidth + 3);
        if (snap.Node >= 0 || snap.Seg >= 0) o.Marker(snap.Pos, 2.5f, new Color(1, 1, 1, 0.9f));
        if (_start == null) { o.Marker(Hover, 1.5f, new Color(0.3f, 0.9f, 0.55f, 0.8f)); return; }
        var a = _start.Value.Pos;
        if (Curve && _ctrl == null)
        {
            o.Line(a, Hover, 0.6f, new Color(1, 1, 1, 0.6f));
            return;
        }
        var b = Snapped(Hover);
        var curve = _ctrl.HasValue ? CubicBezier.Quadratic(a, _ctrl.Value, b) : CubicBezier.Line(a, b);
        var pl = curve.Flatten(2f);
        bool afford = City.Council.CanAfford(City.RoadCost(a, _ctrl, b, Type));
        bool water = pl.P.Any(p => City.Terrain.IsWater(p));
        o.Ribbon(pl.P, rt.HalfWidthWithPavement, afford ? new Color(0.31f, 0.9f, 0.55f, 0.45f) : new Color(1, 0.3f, 0.3f, 0.45f));
        o.Ribbon(pl.P, 0.35f, new Color(1, 1, 1, 0.8f));
        if (_ctrl.HasValue) o.Marker(_ctrl.Value, 1.5f, new Color(1, 0.85f, 0.3f, 0.9f));
        Game.Hud.SetCursorText($"{pl.Length:F0} m · £{City.RoadCost(a, _ctrl, b, Type):N0}{(water ? " · bridge" : "")}");
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Roads");
        var grid = new GridContainer { Columns = 2 };
        box.AddChild(grid);
        for (int i = 0; i <= RoadType.DualCarriageway; i++)
        {
            int t = i;
            var rt = RoadType.Get(i);
            UiKit.Button(grid, $"{i + 1} {rt.Name}", () => { Type = t; Game.Hud.RefreshOptions(); }, Type == i, 150);
        }
        var row = new HBoxContainer();
        box.AddChild(row);
        UiKit.Button(row, "Straight", () => { Curve = false; Game.Hud.RefreshOptions(); }, !Curve, 110);
        UiKit.Button(row, "Curved (C)", () => { Curve = true; Game.Hud.RefreshOptions(); }, Curve, 110);
        var rtSel = RoadType.Get(Type);
        UiKit.Small(box, $"{rtSel.Lanes} lanes · {rtSel.SpeedMph} mph · £{rtSel.CostPerMetre}/m");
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

    public override string Hint => Points.Count < 3 ? "Click to add points around the land" : "Double-click or Enter to confirm · Backspace removes a point · right-click cancels";

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button == MouseButton.Right) { Cancel(); return; }
        if (button != MouseButton.Left) return;
        if (dbl && Points.Count >= 3) { Confirm(); return; }
        if (Points.Count > 0 && SV2.Distance(Points[^1], p) < 3) return;
        Points.Add(p);
    }

    public void Confirm()
    {
        if (Points.Count < 3) return;
        var z = City.CreateZone(Points.ToList(), Type, Style, Tenure);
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
        if (HoverValid && pts.Count > 0) pts.Add(Hover);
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
                Game.Hud.SetCursorText(_plan.Error ?? $"{_plan.Lots.Count} lots · {(_plan.Homes > 0 ? _plan.Homes + " homes" : _plan.Jobs + " jobs")}" +
                    (_plan.SaleIncome > 0 ? $" · sells for £{_plan.SaleIncome:N0}" : Type == ZoneType.Residential ? " · council housing" : ""));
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

    int HoverLot() => City.Zones.LotsNear(Hover, 40).FirstOrDefault(l => Geo.PointInPolygon(Hover, City.Zones.Lots[l].Corners), -1);

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button != MouseButton.Left) return;
        int lot = HoverLot();
        if (lot >= 0) { City.DemolishLot(lot); Say("Lot cleared"); return; }
        int seg = City.Roads.NearestSegment(p, 3, out _);
        if (seg >= 0) { City.RemoveRoad(seg); Say("Road removed"); }
    }

    public override void Draw(Overlay o)
    {
        int lot = HoverLot();
        if (lot >= 0) { o.Fill(City.Zones.Lots[lot].Corners, new Color(1, 0.25f, 0.2f, 0.45f)); return; }
        int seg = City.Roads.NearestSegment(Hover, 3, out _);
        if (seg >= 0) { var s = City.Roads.Segments[seg]; o.Ribbon(s.Center.P, s.RT.HalfWidthWithPavement, new Color(1, 0.25f, 0.2f, 0.45f)); }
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
