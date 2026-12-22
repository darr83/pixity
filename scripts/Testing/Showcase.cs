using Godot;
using Millbrook;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Builds the sample market town and photographs it from several places and at several times of day.
/// Start with: godot --path . -- --showcase=DIR [--only=name,name]
/// </summary>
public partial class Showcase : Node
{
    public Main Game;
    public string OutDir;
    public string[] Only;
    City C => Game.City;
    static readonly SV2 O = StartingMap.ValleyEnd;
    static SV2 P(float x, float y) => O + new SV2(x, y);

    sealed record View(string Name, SV2 At, int Zoom, int Yaw, float Hour, string Sky = "Sunny", Action<Showcase> Before = null);

    readonly View[] _views =
    {
        new("town_morning", P(0, -150), 5, 0, 9),
        new("town_noon", P(-40, -170), 4, 0, 12.5f),
        new("high_street", P(0, -150), 2, 0, 11),
        new("terraces", P(-200, -130), 2, 0, 15),
        new("house_close_up", P(200, -90), 1, 1, 10),
        new("services", P(200, 95), 3, 0, 13),
        new("utilities", P(-230, 100), 3, 0, 14),
        new("evening", P(0, -170), 3, 0, 19.3f),
        new("night", P(0, -150), 3, 0, 22),
        new("dawn", P(0, -100), 4, 0, 6.2f),
        new("river", new SV2(620, 1400), 5, 0, 12),
        new("rain", P(0, -150), 3, 0, 12, "Rain"),
        new("valley", P(0, 0), 6, 0, 11),
        new("map_edge", P(0, 520), 3, 0, 11),
        new("inspector", P(-40, -150), 3, 0, 11, "Sunny", s =>
        {
            s.Game.Hud.Visible = true;
            ((Tools.InspectTool)s.Game.ToolList[0]).Building = s.C.Zones.Buildings.First(b => b.Alive && b.Style == Style.Shops && b.Workers.Count > 0 && b.Households.Count > 0).Id;
        }),
        new("interface", P(-40, -150), 4, 0, 11, "Sunny", s => { s.Game.Hud.Visible = true; }),
    };
    List<View> _todo;
    int _wait = 5, _i = -1;

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        SampleTown.Build(C);
        GD.Print($"[showcase] {C.Pop.Count} people, {C.Zones.Buildings.Count(b => b.Alive)} buildings");
        Game.Speed = 0; Game.Hud.RebuildSpeeds();
        _todo = _views.Where(v => Only == null || Only.Contains(v.Name)).ToList();
    }

    public override void _Process(double delta)
    {
        if (--_wait > 0) return;
        if (_i >= 0)
        {
            var file = $"{OutDir}/{_todo[_i].Name}.png";
            GetViewport().GetTexture().GetImage().SavePng(file);
            GD.Print($"[showcase] {file}");
        }
        if (++_i >= _todo.Count) { GetTree().Quit(); return; }
        var v = _todo[_i];
        Game.Cam.ZoomIndex = v.Zoom; Game.Cam.Yaw = v.Yaw;
        Game.Cam.Target = new Vector3(v.At.X, C.Terrain.HeightAt(v.At), v.At.Y);
        // run a few minutes up to the hour, so there is traffic about
        double day = Math.Floor(C.Clock.Seconds / 86400) * 86400, to = day + v.Hour * 3600;
        C.Clock.Seconds = to - 420;
        while (C.Clock.Seconds < to) C.Tick();
        Enum.TryParse<Millbrook.Leisure.Sky>(v.Sky, out var sky);
        C.Weather.Force = sky; C.Weather.Daily(C.Clock.Day); C.Weather.RainNow = v.Sky == "Rain" ? 1 : 0;
        Game.WeatherFx.Snap = true;
        Game.Hud.Visible = false;
        v.Before?.Invoke(this);
        _wait = 14;
    }
}
