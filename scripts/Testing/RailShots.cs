using Godot;
using Millbrook;
using Millbrook.Rail;
using Millbrook.Transport;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Screenshots of the railway in the demo town: the whole line, a train in a station, a level
/// crossing with its barriers down, the junction, the depot, the track tool and the lines panel.
/// Start with: godot --path . -- --railshots=/some/dir   (add --big for the city)
/// </summary>
public partial class RailShots : Node
{
    public Main Game;
    public string OutDir;
    int _step = -1, _wait = 40;
    readonly List<(string name, Action setup)> _shots = new();
    readonly List<string> _log = new();

    City C => Game.City;
    RailNetwork Net => C.Rail.Net;
    RailTool Tool => Game.ToolList.OfType<RailTool>().First();

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        C.Settings.FreeBuilding = true;
        // a full day first, so tourists and commuters from outside are travelling
        C.RunFor(Millbrook.Core.GameClock.At(C.Clock.Day + 1, 7.6) - C.Clock.Seconds);
        Game.Speed = 0;
        Plan();
        Log($"{_shots.Count} shots planned; {Net.TotalLength():N0} m of track, {Net.Stations.Count(s => s.Alive)} stations, {C.Rail.Sim.OnMap} trains on the map");
    }

    void Log(string s) { GD.Print("[railshots] " + s); _log.Add(s); }

    void RunTo(double hour)
    {
        double goal = Millbrook.Core.GameClock.At(C.Clock.Day, hour);
        if (C.Clock.Seconds < goal) C.RunFor(goal - C.Clock.Seconds);
    }

    void View(SV2 p, int zoomIndex, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, C.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoomIndex; Game.Cam.Yaw = yaw;
    }

    SV2 Middle(Train t) => C.Rail.Sim.PointAt(t, t.Head - t.Length / 2, out _, out _);

    /// <summary>Ticks the game until the test holds (or a game hour has gone by).</summary>
    bool Until(Func<bool> test, int maxTicks = 7200)
    {
        for (int i = 0; i < maxTicks; i++) { if (test()) return true; C.Tick(); }
        return test();
    }

    Train TrainNear(SV2 p, float reach, bool standing)
        => C.Rail.Sim.Trains.Where(t => t.Alive && !t.Outside && (!standing || t.Speed < 0.1f) && SV2.Distance(Middle(t), p) < reach)
            .OrderBy(t => SV2.Distance(Middle(t), p)).FirstOrDefault();

    void Plan()
    {
        var stations = Net.Stations.Where(s => s.Alive).ToList();
        var mid = new SV2(C.Terrain.Size / 2, C.Terrain.Size / 2);
        var central = stations.OrderBy(s => SV2.Distance(s.Pos, mid)).FirstOrDefault();

        _shots.Add(("01_the_line", () =>
        {
            Game.SetTool(Tool); Tool.SetMode(RailTool.Mode.Line);
            var c = central?.Pos ?? mid;
            View(c, 7, 0);
        }));
        if (central != null)
        {
            _shots.Add(("02_train_in_station", () =>
            {
                Game.SetTool(Game.ToolList[0]);
                bool ok = Until(() => TrainNear(central.Pos, 70, true) != null);
                Log($"train standing at {central.Name}: {ok}");
                View(central.Pos, 2, 0);
                var tn = TrainNear(central.Pos, 70, true); if (tn != null) View(Middle(tn), 2, 0);
            }));
            _shots.Add(("03_station_close", () =>
            {
                Until(() => TrainNear(central.Pos, 70, true) != null);
                var tn = TrainNear(central.Pos, 70, true);
                View(tn != null ? Middle(tn) : central.Pos, 1, 2);
            }));
        }
        var crossings = Net.Tracks.Where(t => t.Alive).SelectMany(t => t.Crossings.Select(x => (t, x.s, x.roadNode))).ToList();
        if (crossings.Count > 0)
        {
            _shots.Add(("04_level_crossing", () =>
            {
                RunTo(8.2);
                // the crossing that holds up the most cars: wait for the barriers to come down with a train close by
                (RailTrack t, float s, int roadNode) best = crossings[0]; bool got = false;
                for (int i = 0; i < 14400 && !got; i++)
                {
                    C.Tick();
                    foreach (var x in crossings)
                    {
                        if (!C.Rail.Sim.CrossingClosed(x.roadNode)) continue;
                        var p = x.t.Center.PointAt(x.s);
                        if (TrainNear(p, 45, false) == null) continue;
                        best = x; got = true; break;
                    }
                }
                Log($"level crossing with a train passing: {got}; drivers held at crossings {C.Traffic.LevelCrossingStops} times so far");
                View(best.t.Center.PointAt(best.s), 1, 0);
            }));
        }
        var junction = Net.Nodes.Where(n => n.Alive && n.Tracks.Count == 3).OrderBy(n => SV2.Distance(n.Pos, mid)).FirstOrDefault();
        if (junction != null)
            _shots.Add(("05_junction", () =>
            {
                Until(() => TrainNear(junction.Pos, 120, false) != null);
                View(junction.Pos, 2, 0);
            }));
        var depot = Net.Depots.FirstOrDefault(d => d.Alive);
        if (depot != null)
            _shots.Add(("06_depot", () => View(depot.Pos, 2, 0)));
        var viaduct = Net.Tracks.Where(t => t.Alive && t.Bridge.Any(b => b)).FirstOrDefault();
        if (viaduct != null)
            _shots.Add(("07_viaduct", () =>
            {
                int i = Array.FindIndex(viaduct.Bridge, b => b), j = Array.FindLastIndex(viaduct.Bridge, b => b);
                var p = viaduct.Center.P[(i + j) / 2];
                Until(() => TrainNear(p, 80, false) != null);
                View(p, 2, 1);
            }));
        _shots.Add(("08_laying_track", () =>
        {
            // branch off the line with the track tool: the preview shows the curve, its length and cost
            Game.SetTool(Tool); Tool.SetMode(RailTool.Mode.Track);
            SV2 a = default, best = default; string bestProblem = "none tried";
            foreach (var t in Net.Tracks.Where(x => x.Alive && x.Length > 300).OrderBy(x => SV2.Distance(x.Center.PointAt(x.Length / 2), mid)))
            foreach (float f in new[] { 0.5f, 0.35f, 0.65f, 0.2f, 0.8f })
            {
                SV2 from = t.Center.PointAt(t.Length * f), d = t.Center.DirAt(t.Length * f), l = Millbrook.Core.Geo.Left(d);
                foreach (float side in new[] { 1f, -1f })
                foreach (float along in new[] { 380f, -380f, 300f, -300f })
                foreach (float off in new[] { 110f, 150f, 80f })
                {
                    if (bestProblem == null) break;
                    var b = from + d * along + l * side * off;
                    a = from; best = b; bestProblem = C.PlanTrack(from, null, b).problem;
                }
            }
            Log($"track preview: {bestProblem ?? "can be built"}");
            Tool.OnHover(a); Tool.OnClick(a, MouseButton.Left, false);
            Tool.OnHover(best);
            View((a + best) / 2, 3, 0);
        }));
        _shots.Add(("09_station_tool", () =>
        {
            Tool.Cancel(); Tool.SetMode(RailTool.Mode.Station);
            var t = Net.Tracks.Where(x => x.Alive && x.Length > 500).OrderByDescending(x => x.Length).First();
            var p = t.Center.PointAt(t.Length * 0.5f) + Millbrook.Core.Geo.Left(t.Center.DirAt(t.Length * 0.5f)) * 14;
            Tool.OnHover(p);
            View(p, 3, 0);
        }));
        _shots.Add(("10_train_lines", () =>
        {
            Game.SetTool(Game.ToolList[0]);
            RunTo(13.3);   // by early afternoon the day's tourists have come in
            var line = C.Transit.Lines.FirstOrDefault(l => l.Alive && l.Mode == TransitMode.Train);
            if (line != null) Game.Hud.OpenLines(line.Id);
            if (central != null) View(central.Pos, 4, 0);
            foreach (var l in C.Transit.Lines.Where(l => l.Alive && l.Mode == TransitMode.Train))
                Log($"line {l.Name}: {l.Allocated} trains of {l.Cars}, {l.BoardingsToday} boardings today, {l.Punctuality:P0} on time");
            Log($"from outside today: {C.Rail.InToday} in, {C.Rail.OutToday} out; residents' train trips {C.Pop.Today.TrainTrips}");
        }));
        _shots.Add(("11_train_at_dusk", () =>
        {
            Game.Hud.CloseLines();
            RunTo(19.4);
            Train tr = null;
            Until(() => (tr = C.Rail.Sim.Trains.FirstOrDefault(t => t.Alive && !t.Outside && t.Speed > 8)) != null);
            var p = tr != null ? Middle(tr) : central?.Pos ?? mid;
            View(p, 2, 0);
        }));
    }

    public override void _Process(double delta)
    {
        if (_wait-- > 0) return;
        if (_step >= 0 && _step < _shots.Count)
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(System.IO.Path.Combine(OutDir, _shots[_step].name + ".png"));
            Log($"shot {_shots[_step].name}");
        }
        _step++;
        if (_step >= _shots.Count)
        {
            System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "railshots.log"), _log);
            GetTree().Quit();
            return;
        }
        _shots[_step].setup();
        _wait = 14;
    }
}
