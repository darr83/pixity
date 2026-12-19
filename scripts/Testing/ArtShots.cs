using Godot;
using Millbrook;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Zoning;
using MillbrookGame.Render;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Screenshots of the art: homes, high street, industry, every council building, vehicles, people and night.
/// Start with: godot --path . -- --artshots=/some/dir [--only=name,name] [--big]
/// </summary>
public partial class ArtShots : Node
{
    public Main Game;
    public string OutDir;
    public string[] Only;
    int _step = -1, _wait = 40;
    readonly List<(string name, Action setup)> _shots = new();
    readonly List<string> _log = new();

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        var c = Game.City;
        // the morning rush: traffic, walkers and buses about
        // a new town's rush hour peaks just before seven: take the traffic shots then, the buildings at 08:24
        double goal = Millbrook.Core.GameClock.At(c.Clock.Day, 6.85);
        if (c.Clock.Seconds < goal) c.RunFor(goal - c.Clock.Seconds);
        Game.Speed = 0;
        Plan();
        var busy = _shots.Where(x => x.name.StartsWith("20_") || x.name.StartsWith("21_") || x.name.StartsWith("22_")).ToList();
        var rest = _shots.Except(busy).Select(x => (x.name, (Action)(() =>
        {
            double at = Millbrook.Core.GameClock.At(c.Clock.Day, 8.4);
            if (c.Clock.Seconds < at) c.RunFor(at - c.Clock.Seconds);
            x.setup();
        }))).ToList();
        _shots.Clear(); _shots.AddRange(busy); _shots.AddRange(rest);
        if (Only != null) _shots.RemoveAll(s => !Only.Any(o => s.name.Contains(o)));
        Log($"{_shots.Count} shots planned, {c.Pop.Count} people, {c.Traffic.Active} vehicles, {c.Travel.Peds.Active} walkers");
    }

    void Log(string s) { GD.Print("[artshots] " + s); _log.Add(s); }

    void View(SV2 p, int zoom, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, Game.City.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoom + 1; Game.Cam.Yaw = yaw;
    }

    Building First(Func<Building, bool> f, int skip = 0) =>
        Game.City.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built && f(b)).Skip(skip).FirstOrDefault();

    void AddBuilding(string name, Func<Building, bool> f, int zoom = 1, int yaw = 0, int skip = 0)
    {
        _shots.Add((name, () =>
        {
            var b = First(f, skip) ?? First(f);
            if (b != null) View(b.Centre, zoom, yaw); else Log($"{name}: none in this town");
        }));
    }

    void Plan()
    {
        var c = Game.City;
        _shots.Add(("01_town", () => View(new SV2(1300, 1330), 4, 0)));
        AddBuilding("02_terraces", b => b.Style == Style.Terrace, 0, 0, 20);
        AddBuilding("03_semis", b => b.Style == Style.Semi, 0, 1, 10);
        AddBuilding("04_detached", b => b.Style == Style.Detached, 0, 0, 3);
        AddBuilding("05_flats", b => b.Style is Style.Flats or Style.Tower, 1, 2);
        AddBuilding("06_high_street", b => b.Style == Style.Shops, 0, 0, 6);
        AddBuilding("07_offices", b => b.Style is Style.Offices or Style.OfficeTower, 1, 1);
        AddBuilding("08_industry", b => b.Style is Style.Factory or Style.Warehouse, 1, 3);
        foreach (ServiceType t in Enum.GetValues<ServiceType>())
        {
            if (t == ServiceType.None) continue;
            AddBuilding($"svc_{t}", b => b.IsService && b.Service == t, 0, ((int)t) % 4);
        }
        _shots.Add(("20_traffic", () =>
        {
            var v = c.Traffic.Vehicles.Where(v => v.Alive && v.Kind == 0).Skip(4).FirstOrDefault();
            if (v != null) { c.Traffic.Pose(v, out var p, out _, out _); View(p, -1, 1); }
        }));
        _shots.Add(("21_buses_and_people", () =>
        {
            var v = c.Traffic.Vehicles.FirstOrDefault(v => v.Alive && v.Kind is VehicleKind.Bus or VehicleKind.DoubleDecker);
            var st = c.Transit.Stops.Where(s => s.Alive).OrderByDescending(s => s.Waiting.Count).FirstOrDefault();
            if (v != null) { c.Traffic.Pose(v, out var p, out _, out _); View(p, -1, 0); }
            else if (st != null) View(st.Pos, -1, 0);
        }));
        _shots.Add(("22_trams_and_taxis", () =>
        {
            var v = c.Traffic.Vehicles.FirstOrDefault(v => v.Alive && v.Kind == VehicleKind.Tram)
                 ?? c.Traffic.Vehicles.FirstOrDefault(v => v.Alive && v.Kind is VehicleKind.BlackCab or VehicleKind.Minicab);
            if (v != null) { c.Traffic.Pose(v, out var p, out _, out _); View(p, -1, 2); }
        }));
        _shots.Add(("22_school_run", () =>
        {
            var w = c.Travel.Peds.All.FirstOrDefault(w => w.Alive && w.Person >= 0 && c.Pop.Persons[w.Person].School >= 0 && c.Pop.Persons[w.Person].Age < 17);
            if (w != null) View(c.Travel.Peds.Where(w, c.Clock.Seconds, out _), -1, 3);
        }));
        _shots.Add(("23_evening", () =>
        {
            c.RunFor(Millbrook.Core.GameClock.At(c.Clock.Day, 20.6) - c.Clock.Seconds);
            View(new SV2(1300, 1330), 3, 0);
        }));
        _shots.Add(("24_night", () =>
        {
            c.RunFor(Millbrook.Core.GameClock.At(c.Clock.Day, 22.5) - c.Clock.Seconds);
            View(new SV2(1300, 1330), 2, 1);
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
            System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "artshots.log"), _log);
            GetTree().Quit();
            return;
        }
        _shots[_step].setup();
        _wait = 12;
    }
}
