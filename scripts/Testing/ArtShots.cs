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
        double goal = Millbrook.Core.GameClock.At(c.Clock.Day, 8.4);
        if (c.Clock.Seconds < goal) c.RunFor(goal - c.Clock.Seconds);
        Game.Speed = 0;
        Plan();
        var tmb = new MeshBuilder(); tmb.Box(SV2.Zero, new SV2(1, 0), 1, 1, 0, 1, new Color(1, 1, 1, 1), new Color(0.5f, 0.5f, 0.5f, 0.3f));
        var tm = tmb.Commit(); var ca = tm.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Color].AsColorArray();
        Log($"colour readback: {ca[0]} {ca[^1]} format {tm.SurfaceGetFormat(0)}");
        if (Only != null) _shots.RemoveAll(s => !Only.Any(o => s.name.Contains(o)));
        Log($"{_shots.Count} shots planned, {c.Pop.Count} people, {c.Traffic.Active} vehicles, {c.Travel.Peds.Active} walkers");
    }

    void Log(string s) { GD.Print("[artshots] " + s); _log.Add(s); }

    void View(SV2 p, int zoom, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, Game.City.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoom; Game.Cam.Yaw = yaw;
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
            var v = c.Traffic.Vehicles.Where(v => v.Alive && v.Kind == 0).Skip(40).FirstOrDefault();
            if (v != null) { c.Traffic.Pose(v, out var p, out _, out _); View(p, 0, 1); }
        }));
        _shots.Add(("21_buses_and_people", () =>
        {
            var st = c.Transit.Stops.Where(s => s.Alive).OrderByDescending(s => s.Waiting.Count).FirstOrDefault();
            if (st != null) View(st.Pos, 0, 0);
        }));
        _shots.Add(("22_service_vehicles", () =>
        {
            var v = c.Traffic.Vehicles.FirstOrDefault(v => v.Alive && v.Kind >= VehicleKind.FireEngine && v.Kind <= VehicleKind.BinLorry);
            if (v != null) { c.Traffic.Pose(v, out var p, out _, out _); View(p, 0, 2); }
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
