using Godot;
using Millbrook;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Transport;
using Millbrook.Zoning;
using MillbrookGame.Render;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Scripted run used to check the game end to end without a person at the keyboard:
/// builds the demo town, runs to the morning rush, looks at trams, buses, taxis and walkers,
/// drives the transport tool, lines panel and overlays, saves and loads, and writes screenshots and a log.
/// Start with: godot --path game -- --autotest=/some/dir
/// </summary>
public partial class AutoTest : Node
{
    public Main Game;
    public string OutDir;
    int _step, _wait;
    readonly List<string> _log = new();
    double _fpsAcc; int _fpsN;

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        Game.Speed = 0;
        Log($"start: {Game.City.Pop.Count} people, {Game.City.Transit.Lines.Count} lines, {Game.City.Transit.Stops.Count} stops");
    }

    void Log(string s) { GD.Print("[autotest] " + s); _log.Add(s); }

    void View(float x, float z, int zoom, int yaw)
    {
        Game.Cam.Target = new Vector3(x, Game.City.Terrain.HeightAt(x, z), z);
        Game.Cam.ZoomIndex = zoom; Game.Cam.Yaw = yaw;
    }

    void View(SV2 p, int zoom, int yaw) => View(p.X, p.Y, zoom, yaw);

    void Shot(string name)
    {
        var img = GetViewport().GetTexture().GetImage();
        img.SavePng(System.IO.Path.Combine(OutDir, name + ".png"));
        var c = Game.City;
        Log($"shot {name}: {c.Clock.Format()}, cars {c.Traffic.Active}, walkers {c.Travel.Peds.Active}, fps {(_fpsN > 0 ? _fpsAcc / _fpsN : 0):F1}");
        _fpsAcc = 0; _fpsN = 0;
    }

    InspectTool Insp => (InspectTool)Game.ToolList[0];

    void Inspect(int vehicle = -1, int stop = -1, int walker = -1, int building = -1)
    {
        Game.SetTool(Insp);
        Insp.Vehicle = vehicle; Insp.Stop = stop; Insp.Walker = walker; Insp.Building = building; Insp.Follow = false;
    }

    SV2 Pos(Vehicle v) { Game.City.Traffic.Pose(v, out var p, out _, out _); return p; }

    public override void _Process(double delta)
    {
        _fpsAcc += Engine.GetFramesPerSecond(); _fpsN++;
        if (_wait-- > 0) return;
        _wait = 14;
        var c = Game.City;
        switch (_step++)
        {
            case 0: _wait = 30; break;
            case 1:
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                c.RunFor(Millbrook.Core.GameClock.At(0, 8.05) - c.Clock.Seconds);
                var t = c.Pop.Today;
                Log($"ran to the rush hour in {sw.ElapsedMilliseconds} ms: {c.Traffic.Active} vehicles, {c.Travel.Peds.Active} walking; car {t.CarTrips} walk {t.WalkTrips} cycle {t.CycleTrips} bus {t.BusTrips} tram {t.TramTrips} taxi {t.TaxiTrips}; boardings {c.Transit.BoardingsToday}");
                View(1300, 1470, 3, 0); _wait = 40; break;
            }
            case 2:
            {
                Shot("01_high_street_tram");
                var tram = c.Traffic.Vehicles.Where(v => v.Alive && v.Kind == VehicleKind.Tram).OrderByDescending(v => c.Transit.VehicleOf(v.Id)?.Riders.Count ?? 0).FirstOrDefault();
                if (tram != null) { View(Pos(tram), 1, 0); Inspect(vehicle: tram.Id); }
                _wait = 25; break;
            }
            case 3:
            {
                Shot("02_tram_close_up");
                // a bus out on a main road, where houses don't hide it
                var bus = c.Traffic.Vehicles.Where(v => v.Alive && v.Kind is VehicleKind.Bus or VehicleKind.DoubleDecker)
                                            .OrderByDescending(v => c.Roads.NearestSegment(Pos(v), 6, out _) is int sg && sg >= 0 && c.Roads.Segments[sg].Type >= 2 ? 1 : 0)
                                            .ThenByDescending(v => c.Transit.VehicleOf(v.Id)?.Riders.Count ?? 0).FirstOrDefault();
                if (bus != null) { View(Pos(bus), 2, 2); Inspect(vehicle: bus.Id); }
                _wait = 25; break;
            }
            case 4:
            {
                Shot("03_bus");
                var st = c.Transit.Stops.Where(s => s.Alive && s.Kind != StopKind.TaxiRank && c.Roads.Segments[s.Seg].Type >= 2).OrderByDescending(s => s.Waiting.Count).First();
                View(st.Pos, 1, 0); Inspect(stop: st.Id);
                _wait = 25; break;
            }
            case 5:
            {
                Shot("04_bus_stop");
                // the busiest pavement: centre on a group of walkers
                var w = c.Travel.Peds.All.Where(x => x.Alive && x.Look != 255).OrderBy(x => x.Id).Skip(40).FirstOrDefault();
                if (w != null) { View(c.Travel.Peds.Where(w, c.Clock.Seconds, out _), 1, 2); Inspect(walker: w.Id); }
                _wait = 25; break;
            }
            case 6:
            {
                Shot("05_walkers");
                c.RunFor(1500);
                var cab = c.Traffic.Vehicles.FirstOrDefault(v => v.Alive && v.Kind is VehicleKind.BlackCab or VehicleKind.Minicab);
                Log($"taxis: {c.Taxis.JobsToday} jobs, {c.Taxis.FreeCabs}/{c.Taxis.Licensed} free; cab on the road: {cab != null}");
                if (cab != null) { View(Pos(cab), 1, 0); Inspect(vehicle: cab.Id); }
                else { var rank = c.Transit.Stops.First(s => s.Kind == StopKind.TaxiRank); View(rank.Pos, 1, 0); Inspect(stop: rank.Id); }
                _wait = 25; break;
            }
            case 7:
            {
                Shot("06_taxi");
                var tt = (TransportTool)Game.ToolList[6];
                Game.SetTool(tt);
                tt.SetMode(TransportTool.Mode.BusLine);
                View(1300, 1300, 5, 0); _wait = 35; break;
            }
            case 8:
            {
                Shot("07_transport_tool_routes");
                Game.SetTool(Insp); Inspect();
                Game.Hud.OpenLines(c.Transit.Lines.First(l => l.Mode == TransitMode.Tram).Id);
                _wait = 25; break;
            }
            case 9:
            {
                Shot("08_lines_panel");
                Game.Hud.CloseLines();
                Game.Data.Mode = OverlayMode.Transit; Game.Hud.RebuildOverlays();
                View(1300, 1350, 5, 0); _wait = 35; break;
            }
            case 10:
            {
                Shot("09_overlay_transit_coverage");
                Game.Data.Mode = OverlayMode.None; Game.Hud.RebuildOverlays();
                var depot = c.Services.Built(ServiceType.BusDepot).First();
                View(depot.Centre + new SV2(-40, 20), 2, 0); _wait = 25; break;
            }
            case 11:
            {
                Shot("10_depots_and_car_park");
                // build a new bus line with the tool, like a player would
                var tt = (TransportTool)Game.ToolList[6];
                Game.SetTool(tt);
                tt.SetMode(TransportTool.Mode.BusStop);
                int before = c.Transit.Stops.Count;
                foreach (var p in new[] { new SV2(760, 1450), new SV2(1000, 1452), new SV2(1200, 1455), new SV2(1500, 1435) }) tt.OnClick(p, MouseButton.Left, false);
                var made = c.Transit.Stops.Skip(before).Where(s => s.Alive).ToList();
                tt.SetMode(TransportTool.Mode.BusLine);
                foreach (var s in made) tt.OnClick(s.Pos, MouseButton.Left, false);
                tt.OnKey(Key.Enter, false);
                Game.Hud.CloseLines();
                var nl = c.Transit.Lines[^1];
                Log($"tool: built {made.Count} stops and line {nl.Name}: {(nl.Ok ? "running" : nl.Problem)}, round trip {nl.CycleSeconds / 60:F0} min");
                tt.SetMode(TransportTool.Mode.Footpath);
                tt.OnClick(new SV2(1150, 1770), MouseButton.Left, false);
                tt.OnHover(new SV2(1150, 1700));
                View(1000, 1480, 4, 0); _wait = 30; break;
            }
            case 12:
            {
                Shot("11_new_line_and_footpath_tool");
                Game.SetTool(Insp); Inspect();
                c.RunFor(Millbrook.Core.GameClock.At(0, 21.2) - c.Clock.Seconds);
                View(1300, 1450, 3, 1); _wait = 35; break;
            }
            case 13:
            {
                Shot("12_night_high_street");
                Game.SaveGame();
                Game.LoadGame();
                var d = Game.City;
                Log($"after load: {d.Pop.Count} people, {d.Transit.Lines.Count(l => l.Alive)} lines, {d.Transit.Stops.Count(s => s.Alive)} stops, {d.Walk.Paths.Count} footpaths, {d.Roads.Segments.Count(s => s.Alive && s.Tram)} tram roads");
                d.RunFor(Millbrook.Core.GameClock.At(1, 7.9) - d.Clock.Seconds);
                Log($"next morning: {d.Transit.Vehicles.Count(v => v.Traffic >= 0)} buses/trams out, boardings {d.Transit.BoardingsToday}");
                View(1300, 1470, 2, 0); _wait = 35; break;
            }
            case 14:
            {
                Shot("13_next_morning_after_load");
                Game.Speed = 2;
                _wait = 90; break;
            }
            case 15:
            {
                Log($"live at ×60: sim {Game.LastSimMs:F1} ms, scene updates {Game.LastViewMs:F1} ms per frame, fps {Engine.GetFramesPerSecond()}");
                System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "autotest.log"), _log);
                GetTree().Quit();
                break;
            }
        }
    }
}
