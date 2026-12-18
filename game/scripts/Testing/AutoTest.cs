using Godot;
using Millbrook;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Scripted run used to check the game end to end without a person at the keyboard:
/// builds the demo town, runs to rush hour, drives the tools, saves and loads, and
/// writes screenshots plus a log. Start with: godot --path game -- --autotest=/some/dir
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
        Log($"start: {Game.City.Pop.Count} people, {Game.City.Roads.Segments.Count(s => s.Alive)} road segments");
    }

    void Log(string s) { GD.Print("[autotest] " + s); _log.Add(s); }

    void View(float x, float z, int zoom, int yaw)
    {
        Game.Cam.Target = new Vector3(x, Game.City.Terrain.HeightAt(x, z), z);
        Game.Cam.ZoomIndex = zoom; Game.Cam.Yaw = yaw;
    }

    void Shot(string name)
    {
        var img = GetViewport().GetTexture().GetImage();
        var path = System.IO.Path.Combine(OutDir, name + ".png");
        img.SavePng(path);
        Log($"shot {name}: {Game.City.Clock.Format()}, cars {Game.City.Traffic.Active}, fps {(_fpsN > 0 ? _fpsAcc / _fpsN : 0):F1}");
        _fpsAcc = 0; _fpsN = 0;
    }

    public override void _Process(double delta)
    {
        _fpsAcc += Engine.GetFramesPerSecond(); _fpsN++;
        if (_wait-- > 0) return;
        _wait = 12;
        var c = Game.City;
        switch (_step++)
        {
            case 0: _wait = 30; break;
            case 1:
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                c.RunFor(Millbrook.Core.GameClock.At(0, 8.1) - c.Clock.Seconds);
                Log($"ran to rush hour in {sw.ElapsedMilliseconds} ms: {c.Traffic.Active} cars on the road, {c.Pop.Today.WorkArrived} at work");
                View(1250, 1350, 5, 0); _wait = 40; break;
            }
            case 2: Shot("01_overview"); View(1300, 1300, 1, 0); break;
            case 3: Shot("02_roundabout"); View(990, 1440, 2, 1); break;
            case 4: Shot("03_terraces"); View(1300, 1470, 1, 3); break;
            case 5: Shot("04_high_street"); View(1660, 1520, 3, 2); break;
            case 6: Shot("05_industry"); View(1300, 1180, 2, 0); break;
            case 7:
            {
                Shot("06_flats_and_semis");
                var insp = (InspectTool)Game.ToolList[0];
                Game.SetTool(insp);
                var v = c.Traffic.Vehicles.Where(v => v.Alive).OrderBy(v => { c.Traffic.Pose(v, out var p, out _, out _); return SV2.Distance(p, new SV2(1300, 1360)); }).FirstOrDefault();
                if (v != null) { insp.OnClick(Pose(v), MouseButton.Left, false); c.Traffic.Pose(v, out var p2, out _, out _); View(p2.X, p2.Y, 1, 0); }
                _wait = 20; break;
            }
            case 8:
            {
                Shot("07_inspect_car");
                var zt = (ZoneTool)Game.ToolList[3];
                Game.SetTool(zt);
                zt.SetType(Millbrook.Zoning.ZoneType.Residential);
                zt.Style = Millbrook.Zoning.Style.Semi; zt.Tenure = Millbrook.Zoning.Tenure.Private;
                foreach (var p in new[] { new SV2(660, 1742), new SV2(1250, 1745), new SV2(1240, 1930), new SV2(980, 1960), new SV2(670, 1920) }) zt.Points.Add(p);
                zt.OnHover(new SV2(660, 1840));
                Game.Hud.RefreshOptions();
                View(960, 1850, 4, 0); _wait = 30; break;
            }
            case 9:
            {
                Shot("08_zoning_preview");
                var zt = (ZoneTool)Game.ToolList[3];
                double before = c.Council.Funds;
                zt.Confirm();
                Log($"zone confirmed: {c.LastMessage}; funds {before:N0} -> {c.Council.Funds:N0}");
                Game.SetTool(Game.ToolList[0]);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                c.RunFor(Millbrook.Core.GameClock.At(2, 14) - c.Clock.Seconds);
                var states = c.Zones.Zones[^1].Lots.Select(l => c.Zones.Buildings[c.Zones.Lots[l].Building].State).GroupBy(s => s).Select(g => $"{g.Key} {g.Count()}");
                Log($"ran 2 more days in {sw.ElapsedMilliseconds} ms; new zone: {string.Join(", ", states)}; pop {c.Pop.Count}");
                View(960, 1850, 2, 0); _wait = 40; break;
            }
            case 10:
            {
                Shot("09_new_estate_growing");
                var rt = (RoadTool)Game.ToolList[1];
                Game.SetTool(rt);
                rt.Type = Millbrook.Roads.RoadType.ARoad; rt.Curve = true;
                rt.OnClick(new SV2(1960, 1270), MouseButton.Left, false);
                rt.OnClick(new SV2(1900, 1050), MouseButton.Left, false);
                rt.OnHover(new SV2(1700, 900));
                Game.Hud.RefreshOptions();
                View(1850, 1120, 4, 0); _wait = 20; break;
            }
            case 11:
            {
                Shot("10_road_tool");
                Game.ToolList[1].Cancel();
                Game.SetTool(Game.ToolList[0]);
                c.RunFor(Millbrook.Core.GameClock.At(2, 21.5) - c.Clock.Seconds);
                View(1250, 1350, 4, 1); _wait = 30; break;
            }
            case 12:
            {
                Shot("11_night");
                Game.SaveGame();
                Game.LoadGame();
                Log($"after load: {Game.City.Pop.Count} people, funds {Game.City.Council.Funds:N0}");
                View(1300, 1300, 2, 0); _wait = 30; break;
            }
            case 13:
            {
                Shot("12_after_load");
                Game.Speed = 2;
                _wait = 120; break;
            }
            case 14:
            {
                Log($"live run at speed 2: sim {Game.LastSimMs:F1} ms/frame, fps {Engine.GetFramesPerSecond()}");
                System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "autotest.log"), _log);
                GetTree().Quit();
                break;
            }
        }
    }

    SV2 Pose(Millbrook.Traffic.Vehicle v) { Game.City.Traffic.Pose(v, out var p, out _, out _); return p; }
}
