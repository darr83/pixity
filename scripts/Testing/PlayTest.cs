using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Leisure;
using Millbrook.Services;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;
using Sky = Millbrook.Leisure.Sky;

namespace MillbrookGame.Testing;

/// <summary>
/// The Phase 6 play-through, in the real game with nobody at the keyboard. It starts a new game with the
/// tutorial and follows every step with the player's own money, then opens the demo town and goes to the
/// football, books an event, reads the advisers and the Gazette, shows each kind of weather and the seasons,
/// saves and loads, and runs flat out. Every step writes a screenshot; problems are logged and fail the run.
/// Start with: godot --path . -- --playtest=/some/dir
/// </summary>
public partial class PlayTest : Node
{
    public Main Game;
    public string OutDir;
    int _step, _wait = 30;
    readonly List<string> _log = new();
    readonly List<string> _problems = new();
    double _fpsAcc; int _fpsN;
    SV2 _end;
    int _booked = -1;

    City C => Game.City;

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        Game.Speed = 0;
        Game.NewCity(false, tutorial: true);
        _end = StartingMap.ValleyEnd;
        Log($"new game: funds £{C.Council.Funds:N0}, tutorial step {C.Tutorial.Step + 1} '{C.Tutorial.Current?.Title}'");
    }

    void Log(string s) { GD.Print("[playtest] " + s); _log.Add(s); }
    void Problem(string s) { Log("PROBLEM: " + s); _problems.Add(s); }
    void Check(bool ok, string what) { if (!ok) Problem(what); }

    void View(SV2 p, int zoom, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, C.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoom + 1; Game.Cam.Yaw = yaw;
    }

    void Shot(string name)
    {
        var img = GetViewport().GetTexture().GetImage();
        img.SavePng(System.IO.Path.Combine(OutDir, name + ".png"));
        Log($"shot {name}: {C.Clock.Format()}, {C.Pop.Count:N0} people, £{C.Council.Funds:N0}, {C.Weather.Describe()}, fps {(_fpsN > 0 ? _fpsAcc / _fpsN : 0):F0}");
        _fpsAcc = 0; _fpsN = 0;
    }

    /// <summary>Builds a service near a point, paying for it like a player.</summary>
    Building Place(ServiceType t, SV2 near)
    {
        for (int r = 0; r < 14; r++)
            for (int a = 0; a < 12; a++)
            {
                var b = C.PlaceService(t, near + r * 40 * new SV2(MathF.Cos(a * MathF.PI / 6), MathF.Sin(a * MathF.PI / 6)));
                if (b != null) return b;
            }
        Problem($"couldn't build a {ServiceInfo.Get(t).Name}: {C.LastMessage}");
        return null;
    }

    void Tutor(string what)
    {
        var t = C.Tutorial;
        bool done = t.Check(C);
        Log($"tutorial after {what}: step {t.Step + 1}/{Tutorial.Steps.Length} '{t.Current?.Title ?? "finished"}' (funds £{C.Council.Funds:N0})");
    }

    void RunTo(int day, double hour) { double at = GameClock.At(day, hour); if (C.Clock.Seconds < at) C.RunFor(at - C.Clock.Seconds); }

    public override void _Process(double delta)
    {
        _fpsAcc += Engine.GetFramesPerSecond(); _fpsN++;
        if (_wait-- > 0) return;
        _wait = 20;
        var c = C;
        switch (_step++)
        {
            // ------------------------------------------------ a new game with the tutorial
            case 0: View(_end, 3, 0); break;
            case 1: Shot("01_tutorial_welcome"); c.Tutorial.Next(); break;
            case 2:
            {
                var e = _end;
                Check(c.BuildRoad(e, e + new SV2(-120, -100), e + new SV2(-260, -60), Millbrook.Roads.RoadType.Street), "first street: " + c.LastMessage);
                Check(c.BuildRoad(e, e + new SV2(60, -170), e + new SV2(20, -320), Millbrook.Roads.RoadType.Street), "second street: " + c.LastMessage);
                Tutor("two streets");
                var homes = new[] { e + new SV2(-260, -160), e + new SV2(-10, -160), e + new SV2(-10, -20), e + new SV2(-260, -20) };
                Check(c.CreateZone(homes, ZoneType.Residential, Style.Semi, Tenure.Private) != null, "homes: " + c.LastMessage);
                Tutor("homes");
                var shops = new[] { e + new SV2(30, -320), e + new SV2(90, -320), e + new SV2(90, -40), e + new SV2(30, -40) };
                Check(c.CreateZone(shops, ZoneType.Commercial, Style.Shops, Tenure.Private) != null, "shops: " + c.LastMessage);
                Tutor("shops");
                View(e + new SV2(-100, -150), 3, 0);
                break;
            }
            case 3:
            {
                Shot("02_tutorial_first_streets");
                var e = _end;
                Place(ServiceType.WindTurbine, e + new SV2(150, -200));
                Place(ServiceType.Substation, e + new SV2(-100, -40));
                Tutor("power");
                // the river: lay a street down to the bank for the pumping station
                SV2 river = default; float best = float.MaxValue;
                for (int i = 0; i < 3600; i++)
                {
                    var p = e + new SV2(i % 60 - 30, i / 60 - 30) * 25;
                    if (!c.Terrain.InBounds(p) || c.Terrain.IsWater(p) || !c.Services.NearWater(p, 50)) continue;
                    float d = SV2.Distance(p, e); if (d < best) { best = d; river = p; }
                }
                var start = e + new SV2(-260, -60);
                var to = river + SV2.Normalize(start - river) * 10;
                Check(c.BuildRoad(start, (start + to) / 2, to, Millbrook.Roads.RoadType.Street), "road to the river: " + c.LastMessage);
                Place(ServiceType.WaterPumping, to);
                Place(ServiceType.WaterTower, e + new SV2(-150, -40));
                Tutor("water");
                Game.Speed = 3;
                View(e + new SV2(-100, -150), 2, 1);
                _wait = 60;
                break;
            }
            case 4:
            {
                Game.Speed = 0;
                int guard = 0;
                while (c.Pop.Count < 100 && guard++ < 60) c.RunFor(86400);
                RunTo(c.Clock.Day, 11);
                Tutor("people moving in");
                Check(c.Pop.Count >= 100, $"people moved in ({c.Pop.Count})");
                break;
            }
            case 5:
            {
                Shot("03_tutorial_people_arrive");
                Place(ServiceType.PrimarySchool, _end + new SV2(-60, -20));
                Tutor("school");
                Game.Hud.ToggleBudget();
                Tutor("opening the council");
                break;
            }
            case 6:
            {
                Shot("04_tutorial_council");
                Game.Hud.ToggleBudget();
                Place(ServiceType.Park, _end + new SV2(-300, -100));
                Tutor("park");
                c.Tutorial.Next();
                Check(!c.Tutorial.Active, "the tutorial finishes");
                Check(c.Council.Funds > 0, $"the tutorial is affordable (funds £{c.Council.Funds:N0})");
                View(_end + new SV2(-150, -120), 2, 0);
                _wait = 40;
                break;
            }
            case 7:
            {
                Shot("05_tutorial_done");
                Log($"tutorial town: {c.Pop.Count} people, {c.Advisers.Current.Count} adviser notes: {string.Join(" | ", c.Advisers.Current.Take(4).Select(a => a.Text))}");
                // ------------------------------------------------ the demo town with its leisure quarter
                Game.NewCity(true);
                var f = Game.City.Football;
                Check(f.Active, "the demo town has a football club");
                break;
            }
            case 8:
            {
                var f = c.Football;
                var home = f.Fixtures.Where(x => !x.Played && x.Home == f.Us && x.Hour > 14).OrderBy(x => x.Day).FirstOrDefault();
                if (home == null) { Problem("no home game coming up"); break; }
                RunTo(home.Day, home.Hour + 0.6);
                Log($"match day: {f.Describe(home)}, {c.Pop.Persons.Count(p => p.Alive && p.Location == f.Stadium)} residents in the ground, {c.Visitors.InToday} visitor vehicles today");
                View(f.Ground.Centre, 2, 1);
                _wait = 40;
                break;
            }
            case 9: Shot("06_match_day"); View(c.Football.Ground.Centre, 0, 2); _wait = 30; break;
            case 10:
            {
                Shot("07_match_day_close");
                RunTo(c.Clock.Day, 18);
                Log("result: " + c.Football.LastReport);
                Check(c.Football.Fixtures.Any(x => x.Played), "the match was played");
                Game.Hud.ToggleLife(2);
                _wait = 25;
                break;
            }
            case 11: Shot("08_town_life_football"); Game.Hud.ToggleLife(0); _wait = 25; break;
            case 12: Shot("09_town_life_advisers"); Game.Hud.ToggleLife(1); _wait = 25; break;
            case 13:
            {
                Shot("10_town_life_events");
                var park = c.Services.Built(ServiceType.Park).First();
                // the next Saturday at least five days away
                // the first free Saturday (or Sunday) at least five days away: park runs and fairs book some up
                CityEvent e = null;
                for (int day = c.Clock.Day + 5; day < c.Clock.Day + 60 && e == null; day++)
                    if (GameClock.Epoch.AddDays(day).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                        e = c.Events.Schedule(EventType.MusicFestival, park.Id, day, 1, true, true);
                Check(e != null, "booking a music festival: " + c.Events.LastError);
                _booked = e?.Id ?? -1;
                Game.Hud.ToggleLife(1);
                _wait = 25;
                break;
            }
            case 14:
            {
                Shot("11_event_booked");
                Game.Hud.ToggleLife(-1);
                var e = c.Events.Calendar.FirstOrDefault(x => x.Id == _booked);
                if (e == null) break;
                c.Weather.Force = Sky.Sunny;
                RunTo(e.Day - 1, 23.5); c.RunFor(1); RunTo(e.Day, e.Info.StartHour + 2);
                c.Weather.Force = null;
                Log($"festival: state {e.State}, {e.Attended:N0} there, expected {e.Expected:N0}");
                Check(e.State is EventState.On or EventState.Done, "the festival happened");
                View(c.Zones.Buildings[e.Venue].Centre, 1, 0);
                _wait = 40;
                break;
            }
            case 15:
            {
                Shot("12_festival");
                var e = c.Events.Calendar.First(x => x.Id == _booked);
                RunTo(e.Day, 23);
                Log($"festival over: {e.Attended:N0} came, rated {e.Rating:F0} ({e.Note}), £{e.Income - e.Cost:N0}");
                Check(e.State == EventState.Done && e.Rating >= 0, "the festival finished and was rated");
                // into Monday: the Gazette comes out
                int mon = c.Clock.Day + 1;
                while (GameClock.Epoch.AddDays(mon).DayOfWeek != DayOfWeek.Monday) mon++;
                RunTo(mon, 9);
                Check(c.Gazette.Latest != null, "the Gazette came out");
                Log("Gazette: " + c.Gazette.Latest?.Headline);
                Game.Hud.ToggleLife(4);
                _wait = 25;
                break;
            }
            case 16: Shot("13_gazette"); Game.Hud.ToggleLife(3); _wait = 25; break;
            case 17:
            {
                Shot("14_town_life_visitors");
                Game.Hud.ToggleLife(-1);
                // ------------------------------------------------ weather and seasons
                Game.WeatherFx.Snap = true;
                c.Weather.Force = Sky.Rain; c.Weather.Daily(c.Clock.Day); c.Weather.RainNow = 1;
                View(new SV2(1300, 1350), 1, 0);
                _wait = 40;
                break;
            }
            case 18:
            {
                Shot("15_rain");
                c.Weather.Force = Sky.Fog; c.Weather.Daily(c.Clock.Day); c.Weather.FogNow = 0.9f;
                View(new SV2(1300, 1350), 2, 0);
                _wait = 30;
                break;
            }
            case 19:
            {
                Shot("16_fog");
                c.Weather.Force = Sky.Snow; c.Weather.Daily(c.Clock.Day); c.Weather.SnowCover = 1;
                Game.WeatherFx.DayOfYear = 20;
                View(new SV2(1300, 1350), 1, 1);
                _wait = 40;
                break;
            }
            case 20:
            {
                Shot("17_snow");
                c.Weather.Force = Sky.Sunny; c.Weather.Daily(c.Clock.Day); c.Weather.SnowCover = 0;
                Game.WeatherFx.DayOfYear = 300;
                View(c.Services.Built(ServiceType.Park).First().Centre, 1, 0);
                _wait = 40;
                break;
            }
            case 21:
            {
                Shot("18_autumn");
                Game.WeatherFx.DayOfYear = null; Game.WeatherFx.Snap = false;
                c.Weather.Force = null;
                RunTo(c.Clock.Day, 21.5);
                View(c.Football.Ground.Centre, 2, 3);
                _wait = 40;
                break;
            }
            case 22:
            {
                Shot("19_night_ground");
                // ------------------------------------------------ save, load, run flat out
                var table = string.Join(";", c.Football.Standings.Select(t => t.Name + t.Pts));
                int eds = c.Gazette.Editions.Count, events = c.Events.Calendar.Count;
                Game.SaveGame();
                Game.LoadGame();
                var d = Game.City;
                Check(string.Join(";", d.Football.Standings.Select(t => t.Name + t.Pts)) == table, "the league table survives saving");
                Check(d.Gazette.Editions.Count == eds && d.Events.Calendar.Count == events, "the Gazette and the calendar survive saving");
                Log($"saved and loaded: {d.Pop.Count:N0} people, {d.Football.DivisionName}, {d.Events.Calendar.Count} events in the calendar");
                RunTo(d.Clock.Day + 1, 8.2);
                View(new SV2(1300, 1350), 3, 0);
                Game.Speed = 3;
                _wait = 120;
                break;
            }
            case 23:
            {
                Log($"live at the top speed: sim {Game.LastSimMs:F1} ms, scene {Game.LastViewMs:F1} ms per frame, fps {Engine.GetFramesPerSecond()}");
                Shot("20_after_load_running");
                Game.Speed = 0;
                Log(_problems.Count == 0 ? "PLAYTEST PASSED" : $"PLAYTEST FAILED: {_problems.Count} problems");
                System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "playtest.log"), _log);
                GetTree().Quit(_problems.Count == 0 ? 0 : 1);
                break;
            }
        }
    }
}
