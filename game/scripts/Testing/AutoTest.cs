using Godot;
using Millbrook;
using Millbrook.Services;
using Millbrook.Zoning;
using MillbrookGame.Render;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Scripted run used to check the game end to end without a person at the keyboard:
/// builds the demo town, runs to the morning school run, sets off emergencies, drives the
/// service tool, overlays, budget and inspector, saves and loads, and writes screenshots plus a log.
/// Start with: godot --path game -- --autotest=/some/dir
/// </summary>
public partial class AutoTest : Node
{
    public Main Game;
    public string OutDir;
    int _step, _wait;
    readonly List<string> _log = new();
    double _fpsAcc; int _fpsN;
    Incident _fire;

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        Game.Speed = 0;
        Log($"start: {Game.City.Pop.Count} people, {Game.City.Services.States.Count} service buildings");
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
        var path = System.IO.Path.Combine(OutDir, name + ".png");
        img.SavePng(path);
        Log($"shot {name}: {Game.City.Clock.Format()}, cars {Game.City.Traffic.Active}, fps {(_fpsN > 0 ? _fpsAcc / _fpsN : 0):F1}");
        _fpsAcc = 0; _fpsN = 0;
    }

    Building First(ServiceType t) => Game.City.Services.Built(t).First();

    public override void _Process(double delta)
    {
        _fpsAcc += Engine.GetFramesPerSecond(); _fpsN++;
        if (_wait-- > 0) return;
        _wait = 12;
        var c = Game.City;
        var insp = (InspectTool)Game.ToolList[0];
        switch (_step++)
        {
            case 0: _wait = 30; break;
            case 1:
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                c.RunFor(Millbrook.Core.GameClock.At(0, 7.9) - c.Clock.Seconds);
                Log($"ran to the school run in {sw.ElapsedMilliseconds} ms: {c.Traffic.Active} cars, {c.Pop.Today.SchoolArrived} pupils in school, {c.Pop.Today.WorkArrived} at work");
                View(1250, 980, 4, 0); _wait = 40; break;
            }
            case 2: Shot("01_civic_road"); View(First(ServiceType.PrimarySchool).Centre, 1, 0); break;
            case 3: Shot("02_primary_school"); View(First(ServiceType.Hospital).Centre, 2, 0); break;
            case 4:
            {
                Shot("03_hospital");
                // set off a house fire, a burglary and a 999 call near the hospital, then let the crews get there
                var zm = c.Zones;
                var homes = zm.Buildings.Where(b => b.Alive && b.Homes > 0 && b.State == Millbrook.Zoning.BuildState.Built)
                                        .OrderBy(b => SV2.Distance(b.Centre, new SV2(1460, 1090))).ToList();
                _fire = c.Emergency.Raise(IncidentType.Fire, homes[0].Id);
                c.Emergency.Raise(IncidentType.Crime, homes[8].Id);
                c.Emergency.Raise(IncidentType.Medical, homes[15].Id);
                Millbrook.Traffic.Vehicle engine = null;
                for (int i = 0; i < 40 && engine == null; i++)
                {
                    c.RunFor(5);
                    engine = c.Traffic.Vehicles.FirstOrDefault(v => v.Alive && v.Kind == 1 && v.Blue);
                }
                if (engine != null) c.RunFor(15);
                if (engine != null && !engine.Alive) engine = null;
                Log($"emergency: {string.Join("; ", c.Emergency.Active.Select(i => $"{i.Type} {i.Outcome}"))}; blue-light vehicles {c.Traffic.Vehicles.Count(v => v.Alive && v.Blue)}");
                if (engine != null) { c.Traffic.Pose(engine, out var p, out _, out _); View(p, 1, 0); insp.OnClick(p, MouseButton.Left, false); Game.SetTool(insp); }
                else View(homes[0].Centre, 2, 0);
                _wait = 25; break;
            }
            case 5:
            {
                Shot("04_fire_engine");
                c.RunFor(Math.Max(10, _fire.Time + 420 - c.Clock.Seconds));
                View(c.Zones.Buildings[_fire.Building].Centre, 1, 1);
                Log($"fire: {_fire.Outcome}, damage {c.Zones.Buildings[_fire.Building].Damage:P0}");
                _wait = 25; break;
            }
            case 6:
            {
                Shot("05_fire_scene");
                insp.Vehicle = -1; insp.Building = -1;
                View(First(ServiceType.Cemetery).Centre, 2, 0); break;
            }
            case 7: Shot("06_cemetery"); View(First(ServiceType.SewageWorks).Centre + new SV2(60, -20), 4, 0); break;
            case 8: Shot("07_works_lane"); View(1295, 500, 3, 1); break;
            case 9:
            {
                Shot("08_wind_turbines");
                var st = (ServiceTool)Game.ToolList[4];
                Game.SetTool(st);
                st.SetCategory(ServiceCategory.Health);
                st.Type = ServiceType.GpSurgery;
                Game.Hud.RefreshOptions();
                st.OnHover(new SV2(1000, 1330));
                View(980, 1330, 3, 0); _wait = 25; break;
            }
            case 10:
            {
                Shot("09_service_tool");
                Game.SetTool(insp);
                Game.Data.Mode = OverlayMode.FireCover; Game.Hud.RebuildOverlays();
                View(1300, 1350, 5, 0); _wait = 30; break;
            }
            case 11:
            {
                Shot("10_overlay_fire_cover");
                Game.Data.Mode = OverlayMode.Happiness; Game.Hud.RebuildOverlays();
                _wait = 30; break;
            }
            case 12:
            {
                Shot("11_overlay_happiness");
                Game.Data.Mode = OverlayMode.None; Game.Hud.RebuildOverlays();
                var h = First(ServiceType.Hospital);
                insp.OnClick(h.Centre, MouseButton.Left, false);
                Game.Hud.ToggleBudget();
                View(h.Centre, 3, 0); _wait = 25; break;
            }
            case 13:
            {
                Shot("12_budget_and_hospital");
                Game.Hud.ToggleBudget();
                // someone with a bit of a life story
                var p = c.Pop.Persons.Where(x => x.Alive && x.Life.Count >= 3 && c.Pop.Households[x.Household].Home >= 0)
                                     .OrderByDescending(x => x.Life.Count).First();
                var home = c.Zones.Buildings[c.Pop.Households[p.Household].Home];
                insp.OnClick(home.Centre, MouseButton.Left, false);
                View(home.Centre, 1, 0); _wait = 25; break;
            }
            case 14:
            {
                Shot("13_person_life_story");
                insp.Building = -1;
                c.RunFor(Millbrook.Core.GameClock.At(1, 7.3) - c.Clock.Seconds); // Tuesday bin day for some streets
                var lorry = c.Traffic.Vehicles.FirstOrDefault(v => v.Alive && v.Kind == 5);
                Log($"bins: {c.Utilities.BinRounds} rounds, {c.Utilities.BagsCollected} bags; lorry on the road: {lorry != null}");
                if (lorry != null) { c.Traffic.Pose(lorry, out var lp, out _, out _); View(lp, 1, 2); }
                _wait = 25; break;
            }
            case 15:
            {
                Shot("14_bin_lorry");
                c.RunFor(Millbrook.Core.GameClock.At(1, 21.5) - c.Clock.Seconds);
                View(1250, 980, 4, 1); _wait = 30; break;
            }
            case 16:
            {
                Shot("15_night");
                Game.SaveGame();
                Game.LoadGame();
                Log($"after load: {Game.City.Pop.Count} people, {Game.City.Services.States.Count} service buildings, funds {Game.City.Council.Funds:N0}");
                View(1250, 980, 3, 0); _wait = 30; break;
            }
            case 17:
            {
                Shot("16_after_load");
                Game.Speed = 2;
                _wait = 100; break;
            }
            case 18:
            {
                Log($"live run at speed 2: sim {Game.LastSimMs:F1} ms/frame, fps {Engine.GetFramesPerSecond()}");
                Log($"news: {string.Join(" | ", Game.City.NewsLog.TakeLast(5).Select(n => n.text))}");
                System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "autotest.log"), _log);
                GetTree().Quit();
                break;
            }
        }
    }
}
