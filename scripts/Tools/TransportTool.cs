using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Transport;
using MillbrookGame.Render;
using MillbrookGame.Ui;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Tools;

/// <summary>
/// Getting around: bus stops, tram rails and stops, taxi ranks, footpaths, and the line editor
/// (click stops in order, Enter to finish). Depots, the taxi firm and car parks are in Services.
/// </summary>
public sealed class TransportTool : Tool
{
    public enum Mode { BusStop, TramStop, TaxiRank, TramTrack, Footpath, BusLine, TramLine, Remove }
    public Mode Current = Mode.BusStop;
    SV2? _start;
    readonly List<int> _lineStops = new();
    public bool Circular;

    public override string Name => "Transport";
    public override string Hint => Current switch
    {
        Mode.TramTrack or Mode.Footpath => _start == null ? "Click where it starts" : "Click where it ends · right-click to stop",
        Mode.BusLine or Mode.TramLine => _lineStops.Count == 0 ? "Click stops in order" : $"{_lineStops.Count} stops · click more · Enter or double-click to create · Backspace undoes",
        Mode.Remove => "Click a stop, footpath or tram rail to remove it",
        _ => "Click beside a road to build",
    };

    static readonly (Mode m, string name, string key)[] Modes =
    {
        (Mode.BusStop, "Bus stop", "1"), (Mode.TramStop, "Tram stop", "2"), (Mode.TaxiRank, "Taxi rank", "3"), (Mode.TramTrack, "Tram rails", "4"),
        (Mode.Footpath, "Footpath", "5"), (Mode.BusLine, "New bus line", "6"), (Mode.TramLine, "New tram line", "7"), (Mode.Remove, "Remove", "8"),
    };

    public void SetMode(Mode m)
    {
        Current = m; _start = null; _lineStops.Clear();
        Game.Hud.RefreshOptions();
    }

    public override void Cancel() { _start = null; _lineStops.Clear(); }

    int StopNear(SV2 p, StopKind? kind)
    {
        int best = -1; float bd = 18;
        foreach (var s in City.Transit.Stops)
        {
            if (!s.Alive || (kind.HasValue && s.Kind != kind.Value)) continue;
            float d = SV2.Distance(s.Pos, p);
            if (d < bd) { bd = d; best = s.Id; }
        }
        return best;
    }

    string _snapLabel;
    /// <summary>Footpath ends snap to other path ends and to pavements (Alt places freely).</summary>
    PlotSnap PathSnap(SV2 p) => Input.IsKeyPressed(Key.Alt) ? new PlotSnap { Pos = p } : City.SnapPath(p, Mathf.Max(3f, Game.Cam.OrthoSize * 0.016f));

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button == MouseButton.Right) { Cancel(); return; }
        switch (Current)
        {
            case Mode.BusStop: City.BuildStop(p, StopKind.Bus); Say(City.LastMessage); break;
            case Mode.TramStop: City.BuildStop(p, StopKind.Tram); Say(City.LastMessage); break;
            case Mode.TaxiRank: City.BuildStop(p, StopKind.TaxiRank); Say(City.LastMessage); break;
            case Mode.TramTrack:
                if (_start == null) { _start = p; break; }
                City.LayTramTrack(_start.Value, p); Say(City.LastMessage); _start = p;
                break;
            case Mode.Footpath:
                p = PathSnap(p).Pos; // path ends and pavements
                if (_start == null) { _start = p; break; }
                City.BuildFootpath(_start.Value, null, p); Say(City.LastMessage); _start = p;
                break;
            case Mode.BusLine:
            case Mode.TramLine:
            {
                var kind = Current == Mode.TramLine ? StopKind.Tram : StopKind.Bus;
                int st = StopNear(p, kind);
                if (st < 0) { Say($"Click a {(kind == StopKind.Tram ? "tram" : "bus")} stop (build stops first)"); break; }
                if (_lineStops.Count > 0 && _lineStops[^1] == st) { if (dbl) Finish(); break; }
                if (_lineStops.Count > 1 && _lineStops[0] == st) { Circular = true; Finish(); break; }
                _lineStops.Add(st);
                if (dbl) Finish();
                break;
            }
            case Mode.Remove:
            {
                int st = StopNear(p, null);
                if (st >= 0) { var name = City.Transit.Stops[st].Name; City.Transit.RemoveStop(st); Say($"Removed {name}"); break; }
                int fp = City.Walk.NearestPath(p, 6);
                if (fp >= 0) { City.Walk.RemovePath(fp); Say("Footpath removed"); break; }
                int seg = City.Roads.NearestSegment(p, 8, out _);
                if (seg >= 0 && City.Roads.Segments[seg].Tram) { City.RemoveTramTrack(seg); Say("Tram rails taken up"); }
                break;
            }
        }
        Game.Hud.RefreshOptions();
    }

    void Finish()
    {
        if (_lineStops.Count < 2) { Say("A line needs at least two stops"); return; }
        var l = City.CreateLine(Current == Mode.TramLine ? TransitMode.Tram : TransitMode.Bus, _lineStops, Circular);
        Say(City.LastMessage);
        _lineStops.Clear(); Circular = false;
        if (l != null) Game.Hud.OpenLines(l.Id);
    }

    public override bool OnKey(Key key, bool shift)
    {
        if (key >= Key.Key1 && key <= Key.Key8) { SetMode(Modes[(int)(key - Key.Key1)].m); return true; }
        if ((key == Key.Enter || key == Key.KpEnter) && _lineStops.Count > 0) { Finish(); return true; }
        if (key == Key.Backspace && _lineStops.Count > 0) { _lineStops.RemoveAt(_lineStops.Count - 1); Game.Hud.RefreshOptions(); return true; }
        return false;
    }

    public override void Draw(Overlay o)
    {
        var tr = City.Transit;
        // stops of the kind we're working with
        foreach (var s in tr.Stops)
        {
            if (!s.Alive) continue;
            var col = s.Kind switch { StopKind.Tram => Pal.Teal, StopKind.TaxiRank => Pal.Yellow, _ => Pal.Bus };
            o.Marker(s.Pos, 2.2f, new Color(col, 0.9f));
            if (Current is not (Mode.BusLine or Mode.TramLine)) o.Ring(s.Pos, 400, 0.8f, new Color(col, 0.18f));
        }
        switch (Current)
        {
            case Mode.TramTrack or Mode.TramStop:
                foreach (var s in City.Roads.Segments) if (s.Alive && s.Tram) o.Ribbon(s.Center.P, 1.4f, new Color(0.31f, 0.9f, 0.55f, 0.6f));
                break;
        }
        var end = Hover;
        if (Current == Mode.Footpath)
        {
            var snap = PathSnap(Hover);
            end = snap.Pos;
            if (snap.Snapped) { o.Ring(end, 2.2f, 0.5f, new Color(1, 1, 1, 0.95f)); _snapLabel = snap.Label; } else _snapLabel = null;
        }
        if (_start != null) { o.Line(_start.Value, end, 1.6f, new Color(1, 1, 1, 0.8f)); o.Marker(_start.Value, 1.5f, Colors.White); }
        if (Current is Mode.BusLine or Mode.TramLine)
        {
            for (int i = 0; i < _lineStops.Count; i++)
            {
                var a = tr.Stops[_lineStops[i]].Pos;
                o.Marker(a, 3.5f, new Color(1, 1, 1, 0.95f));
                if (i > 0) o.Line(tr.Stops[_lineStops[i - 1]].Pos, a, 2.4f, new Color(0.31f, 0.9f, 0.55f, 0.9f));
            }
            if (_lineStops.Count > 0) o.Line(tr.Stops[_lineStops[^1]].Pos, Hover, 1.2f, new Color(1, 1, 1, 0.5f));
            int near = StopNear(Hover, Current == Mode.TramLine ? StopKind.Tram : StopKind.Bus);
            Game.Hud.SetCursorText(near >= 0 ? tr.Stops[near].Name : "");
        }
        else if (Current is Mode.BusStop or Mode.TramStop or Mode.TaxiRank)
        {
            int seg = City.Roads.NearestSegment(Hover, 25, out float s);
            if (seg >= 0)
            {
                var rs = City.Roads.Segments[seg];
                var c = rs.Center.PointAt(s);
                bool ok = Current != Mode.TramStop || rs.Tram;
                o.Marker(c, 3, ok ? new Color(0.31f, 0.9f, 0.55f, 0.8f) : new Color(1, 0.3f, 0.3f, 0.8f));
                if (Current != Mode.TaxiRank) o.Ring(c, 400, 1.2f, new Color(0.31f, 0.9f, 0.55f, 0.5f));
                float cost = Current == Mode.TaxiRank ? City.RankCost : City.StopCost;
                Game.Hud.SetCursorText(ok ? $"£{cost:N0} · {City.StreetName(seg)}" : "Lay tram rails here first");
            }
            else Game.Hud.SetCursorText("Must be beside a road");
        }
        else if (Current == Mode.Footpath && _start != null)
            Game.Hud.SetCursorText($"{SV2.Distance(_start.Value, end):F0} m · £{SV2.Distance(_start.Value, end) * City.FootpathCostPerMetre:N0}{(_snapLabel != null ? " · " + _snapLabel : "")}");
        else if (Current == Mode.Footpath)
            Game.Hud.SetCursorText(_snapLabel ?? "");
        else if (Current == Mode.TramTrack && _start != null)
            Game.Hud.SetCursorText("Rails follow the quickest road route");
        else Game.Hud.SetCursorText("");
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Getting around");
        var grid = new GridContainer { Columns = 2 }; box.AddChild(grid);
        foreach (var (m, name, key) in Modes)
        {
            var mm = m;
            UiKit.Button(grid, $"{key} {name}", () => SetMode(mm), Current == m, 150);
        }
        UiKit.Small(box, Current switch
        {
            Mode.BusStop => $"£{City.StopCost:N0}. Shelters on both sides; serves both directions. Homes within 400 m count as covered.",
            Mode.TramStop => "Platforms on roads with tram rails.",
            Mode.TaxiRank => "Cabs wait here between fares. Put them at the high street, stations and the hospital.",
            Mode.TramTrack => $"£{City.TramTrackCostPerMetre:N0}/m. Click two points: rails are laid along the roads between them (both ways round roundabouts).",
            Mode.Footpath => $"£{City.FootpathCostPerMetre:N0}/m. Shortcuts for walkers through parks and between estates.",
            Mode.BusLine or Mode.TramLine => "Click stops in the order the line calls at them. Click the first stop again for a circular line. Needs a depot.",
            _ => "",
        });
        if (_lineStops.Count > 0) UiKit.Label(box, string.Join(" → ", _lineStops.Select(i => City.Transit.Stops[i].Name)), 12, UiKit.Mint);
        UiKit.Button(box, "Lines and timetables (L)", () => Game.Hud.OpenLines(-1), false, 0);
    }
}
