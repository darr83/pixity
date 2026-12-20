using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Rail;
using Millbrook.Transport;
using MillbrookGame.Render;
using MillbrookGame.Ui;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Tools;

/// <summary>
/// The railway: lay double track (it joins existing track smoothly), put stations and a depot beside it,
/// and set up train lines by clicking stations in order. Track that reaches the edge of the map links
/// the town to the main line.
/// </summary>
public sealed class RailTool : Tool
{
    public enum Mode { Track, Station, Depot, Line, Remove }
    public Mode Current = Mode.Track;
    public bool Curve;
    SV2? _start, _ctrl;
    readonly List<int> _lineStops = new();

    public override string Name => "Railway";
    public override string Hint => Current switch
    {
        Mode.Track => _start == null ? "Click to start the track (snaps to track; take it to the edge of the map to join the main line)"
                    : Curve && _ctrl == null && !StartJoins ? "Click to set the bend" : "Click to finish · right-click to stop",
        Mode.Station => "Click beside a straight stretch of track",
        Mode.Depot => "Click beside the track, away from junctions",
        Mode.Line => _lineStops.Count == 0 ? "Click stations in order (the yellow markers at the map edge are the main line)"
                   : $"{_lineStops.Count} stops · click more · Enter or double-click to create · Backspace undoes",
        _ => "Click a station, depot or stretch of track to remove it",
    };

    static readonly (Mode m, string name)[] Modes =
    {
        (Mode.Track, "Track"), (Mode.Station, "Station"), (Mode.Depot, "Depot"), (Mode.Line, "New train line"), (Mode.Remove, "Remove"),
    };

    RailNetwork Net => City.Rail.Net;
    float Reach => Mathf.Max(RailNetwork.SnapReach, Game.Cam.OrthoSize * 0.02f);
    bool StartJoins => _start != null && (Net.Snap(_start.Value).Node >= 0 || Net.Snap(_start.Value).Track >= 0);

    public void SetMode(Mode m)
    {
        Current = m; Cancel();
        Game.Hud.RefreshOptions();
    }

    public override void Cancel() { _start = null; _ctrl = null; _lineStops.Clear(); }

    /// <summary>Snaps to track, and pulls points near the edge of the map onto it so the line leaves the map.</summary>
    SV2 SnapAt(SV2 p)
    {
        var s = Net.Snap(p, Reach);
        if (s.Node >= 0 || s.Track >= 0) return s.Pos;
        float size = City.Terrain.Size, m = RailNetwork.PortalMargin, edge = 6;
        if (p.X < m) p.X = edge; else if (p.X > size - m) p.X = size - edge;
        if (p.Y < m) p.Y = edge; else if (p.Y > size - m) p.Y = size - edge;
        return p;
    }

    int StationStopNear(SV2 p)
    {
        int best = -1; float bd = 110;
        foreach (var s in City.Transit.Stops)
        {
            if (!s.Alive || s.Kind != StopKind.Station) continue;
            float d = SV2.Distance(s.Pos, p);
            if (d < bd) { bd = d; best = s.Id; }
        }
        return best;
    }

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button == MouseButton.Right) { Cancel(); Game.Hud.RefreshOptions(); return; }
        if (button != MouseButton.Left) return;
        switch (Current)
        {
            case Mode.Track:
            {
                var q = SnapAt(p);
                if (_start == null) { _start = q; break; }
                if (Curve && _ctrl == null && !StartJoins) { _ctrl = p; break; }
                if (City.BuildTrack(_start.Value, _ctrl, q)) { _start = q; _ctrl = null; }
                Say(City.LastMessage);
                break;
            }
            case Mode.Station: City.BuildStation(p); Say(City.LastMessage); break;
            case Mode.Depot: City.BuildTrainDepot(p); Say(City.LastMessage); break;
            case Mode.Line:
            {
                int st = StationStopNear(p);
                if (st < 0) { Say("Click a station (build stations first)"); break; }
                if (_lineStops.Count > 0 && _lineStops[^1] == st) { if (dbl) Finish(); break; }
                _lineStops.Add(st);
                if (dbl) Finish();
                break;
            }
            case Mode.Remove:
            {
                foreach (var st in Net.Stations)
                    if (st.Alive && SV2.Distance(st.Pos, p) < 60 && SV2.Distance(st.Entrance, p) < 90) { City.RemoveStation(st.Id); Say($"{st.Name} station removed"); goto done; }
                foreach (var d in Net.Depots)
                    if (d.Alive && SV2.Distance(d.Pos, p) < 60) { City.RemoveTrainDepot(d.Id); Say(City.LastMessage); goto done; }
                int tr = Net.NearestTrack(p, Reach, out _);
                if (tr >= 0) { City.RemoveTrack(tr); Say(City.LastMessage); }
                done: break;
            }
        }
        Game.Hud.RefreshOptions();
    }

    void Finish()
    {
        if (_lineStops.Count < 2) { Say("A line needs at least two stops"); return; }
        var l = City.CreateLine(TransitMode.Train, _lineStops, false);
        Say(City.LastMessage);
        _lineStops.Clear();
        if (l != null) Game.Hud.OpenLines(l.Id);
    }

    public override bool OnKey(Key key, bool shift)
    {
        if (key >= Key.Key1 && key <= Key.Key5) { SetMode(Modes[(int)(key - Key.Key1)].m); return true; }
        if (key == Key.C && Current == Mode.Track) { Curve = !Curve; _ctrl = null; Game.Hud.RefreshOptions(); return true; }
        if ((key == Key.Enter || key == Key.KpEnter) && _lineStops.Count > 0) { Finish(); return true; }
        if (key == Key.Backspace && _lineStops.Count > 0) { _lineStops.RemoveAt(_lineStops.Count - 1); Game.Hud.RefreshOptions(); return true; }
        return false;
    }

    static readonly Color Good = new(0.31f, 0.9f, 0.55f, 0.85f), Bad = new(1, 0.3f, 0.3f, 0.85f), Gold = new(1f, 0.82f, 0.25f, 0.95f);

    public override void Draw(Overlay o)
    {
        var tr = City.Transit;
        // the railway as it stands, so it is easy to see what there is to join
        foreach (var t in Net.Tracks) if (t.Alive) o.Ribbon(t.Center.P, Mathf.Max(1.2f, Game.Cam.OrthoSize * 0.006f), new Color(1, 1, 1, 0.4f));
        foreach (var s in tr.Stops)
        {
            if (!s.Alive || s.Kind != StopKind.Station) continue;
            o.Marker(s.Pos, Mathf.Max(s.Portal >= 0 ? 7f : 5f, Game.Cam.OrthoSize * (s.Portal >= 0 ? 0.03f : 0.022f)), s.Portal >= 0 ? Gold : new Color(Pal.Teal, 0.9f));
        }
        string text = "";
        switch (Current)
        {
            case Mode.Track:
            {
                var q = SnapAt(Hover);
                var sn = Net.Snap(Hover, Reach);
                if (sn.Node >= 0 || sn.Track >= 0) o.Ring(q, 5f, 0.9f, new Color(1, 1, 1, 0.95f));
                if (_start == null)
                {
                    o.Marker(q, 2.5f, Colors.White);
                    text = sn.Node >= 0 ? "Carry on from the end of the track" : sn.Track >= 0 ? "Branch off here" : "";
                    break;
                }
                o.Marker(_start.Value, 2.5f, Colors.White);
                if (Curve && _ctrl == null && !StartJoins)
                {
                    o.Line(_start.Value, Hover, 1.2f, new Color(1, 1, 1, 0.6f));
                    text = "Bend point";
                    break;
                }
                if (SV2.Distance(_start.Value, q) < 5) break;
                var (curve, cost, problem) = City.PlanTrack(_start.Value, _ctrl, q);
                var pl = Polyline.FromCurve(curve, 6f);
                o.Ribbon(pl.P, RailNetwork.HalfWidth, problem == null ? Good : Bad);
                float size = City.Terrain.Size, m = RailNetwork.PortalMargin;
                bool edge = q.X < m || q.Y < m || q.X > size - m || q.Y > size - m;
                text = problem ?? $"{pl.Length:N0} m · £{cost:N0}{(edge ? " · joins the main line" : "")}";
                break;
            }
            case Mode.Station:
            case Mode.Depot:
            {
                int id = Net.NearestTrack(Hover, 80, out float s);
                if (id < 0) { text = "Must be beside the track"; break; }
                var t = Net.Tracks[id];
                var c = t.Center.PointAt(s); var d = t.Center.DirAt(s);
                float half = (Current == Mode.Station ? RailNetwork.PlatformLength : 150f) / 2;
                bool room = s > RailNetwork.EndMargin && s < t.Length - RailNetwork.EndMargin;
                int side = Geo.Cross(d, Hover - c) > 0 ? 1 : -1;
                var l = Geo.Left(d) * side;
                var col = room ? Good : Bad;
                var a = c - d * half; var b = c + d * half;
                float deep = Current == Mode.Station ? 9f : 34f;
                o.Outline(new[] { a - l * (Current == Mode.Station ? deep : 0), b - l * (Current == Mode.Station ? deep : 0), b + l * deep, a + l * deep }, 1.2f, col);
                if (Current == Mode.Station) o.Ring(c, 800, 1.2f, new Color(0.31f, 0.9f, 0.55f, 0.4f));
                text = !room ? "Too close to the end of this track or a junction"
                     : Current == Mode.Station ? $"Station · £{Railway.StationCost:N0}" : $"Train depot · £{Railway.DepotCost:N0}";
                break;
            }
            case Mode.Line:
            {
                for (int i = 0; i < _lineStops.Count; i++)
                {
                    var a = tr.Stops[_lineStops[i]].Pos;
                    o.Marker(a, 8f, new Color(1, 1, 1, 0.95f));
                    if (i > 0) o.Line(tr.Stops[_lineStops[i - 1]].Pos, a, 3f, Good);
                }
                if (_lineStops.Count > 0) o.Line(tr.Stops[_lineStops[^1]].Pos, Hover, 1.6f, new Color(1, 1, 1, 0.5f));
                int near = StationStopNear(Hover);
                if (near >= 0) { o.Ring(tr.Stops[near].Pos, 12f, 1.4f, Colors.White); text = tr.Stops[near].Name; }
                break;
            }
            case Mode.Remove:
            {
                int id = Net.NearestTrack(Hover, Reach, out _);
                if (id >= 0) { o.Ribbon(Net.Tracks[id].Center.P, RailNetwork.HalfWidth, Bad); text = $"Lift {Net.Tracks[id].Length:N0} m of track"; }
                break;
            }
        }
        Game.Hud.SetCursorText(text == "" ? null : text);
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Railway");
        var grid = new GridContainer { Columns = 2 }; box.AddChild(grid);
        for (int i = 0; i < Modes.Length; i++)
        {
            var mm = Modes[i].m;
            UiKit.Button(grid, $"{i + 1} {Modes[i].name}", () => SetMode(mm), Current == mm, 150);
        }
        if (Current == Mode.Track)
            UiKit.Button(box, Curve ? "C  Curved track: on" : "C  Curved track: off", () => { Curve = !Curve; _ctrl = null; Game.Hud.RefreshOptions(); }, Curve, 0);
        UiKit.Small(box, Current switch
        {
            Mode.Track => $"£{Railway.TrackCostPerMetre:N0}/m, viaducts over water £{Railway.TrackCostPerMetre + Railway.BridgeExtraPerMetre:N0}/m. Double track with gentle curves only " +
                          $"(radius {RailNetwork.MinRadius:N0} m or more).\nRoads it crosses get a level crossing. Run it to the edge of the map to join the main line.",
            Mode.Station => $"£{Railway.StationCost:N0}. Two {RailNetwork.PlatformLength:N0} m platforms and a station building on the side you click.\nPeople walk up to 800 m; buses and taxi ranks bring more.",
            Mode.Depot => $"£{Railway.DepotCost:N0}. Sidings and a shed for {RailNetwork.DepotTrains} trains. Trains start and end their day here.",
            Mode.Line => "Click stations in the order trains call. Needs a depot.\nStart or end at a yellow main-line marker and the trains run on to the rest of the country, bringing tourists and commuters.",
            _ => "Lifting track sends every train back to the depot while the timetable is redrawn.",
        });
        if (_lineStops.Count > 0) UiKit.Label(box, string.Join(" → ", _lineStops.Select(i => City.Transit.Stops[i].Name)), 12, UiKit.Mint);
        var net = Net;
        int stations = net.Stations.Count(s => s.Alive), depots = net.Depots.Count(d => d.Alive);
        if (net.Tracks.Any(t => t.Alive))
            UiKit.Small(box, $"{net.TotalLength() / 1000:F1} km of track · {stations} station{(stations == 1 ? "" : "s")} · {depots} depot{(depots == 1 ? "" : "s")}" +
                             (City.Rail.MainLineOk ? $" · {City.Rail.InYesterday:N0} arrived from outside yesterday" : " · not linked to the main line by a running train line"));
        UiKit.Button(box, "Lines and timetables (L)", () => Game.Hud.OpenLines(-1), false, 0);
    }
}
