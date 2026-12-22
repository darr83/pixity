using Godot;
using Millbrook;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Builds a small market town on the empty valley with the same commands the player's tools use, then
/// photographs it from several places and at several times of day.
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
        new("interface", P(-40, -150), 4, 0, 11, "Sunny", s => { s.Game.Hud.Visible = true; }),
    };
    List<View> _todo;
    int _wait = 5, _i = -1;

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        Build(C);
        Game.Speed = 0; Game.Hud.RebuildSpeeds();
        _todo = _views.Where(v => Only == null || Only.Contains(v.Name)).ToList();
    }

    void Road(SV2 a, SV2? c, SV2 b, RoadSpec spec) { if (!C.BuildRoad(a, c, b, spec, true)) GD.Print($"[showcase] road: {C.LastMessage}"); }
    void Zone(Style style, Tenure tenure, ZoneLayout layout, params SV2[] poly)
    {
        if (C.CreateZone(poly, StyleInfo.Get(style).Zone, style, tenure, layout) == null) GD.Print($"[showcase] {style}: {C.LastMessage}");
    }
    void Service(ServiceType t, SV2 p) { if (C.PlaceService(t, p, nudge: true) == null) GD.Print($"[showcase] {t}: {C.LastMessage}"); }

    void Build(City c)
    {
        c.Settings.FastGrowth = true; c.Settings.FreeBuilding = true;
        var street = new RoadSpec(RoadType.Street, Kerbside.Unmarked, BikeLane.None);
        var high = new RoadSpec(RoadType.HighStreet, Kerbside.Bays, BikeLane.None);
        Road(O, null, P(-430, 30), street);
        Road(O, null, P(430, -20), street);
        Road(O, null, P(10, -290), high);
        Road(P(10, -290), null, P(-430, -270), street);
        Road(P(10, -290), null, P(430, -300), street);
        Road(P(-430, 30), null, P(-430, -270), street);
        Road(P(430, -20), null, P(430, -300), street);
        Zone(Style.Shops, Tenure.Private, ZoneLayout.None, P(-32, -280), P(42, -280), P(32, -20), P(-32, -20));
        // services first, so homes fill in round them
        Service(ServiceType.CommunitySchool, P(120, 40)); Service(ServiceType.GpSurgery, P(215, 30)); Service(ServiceType.FireStation, P(270, 30));
        Service(ServiceType.Park, P(340, 60)); Service(ServiceType.PrimarySchool, P(150, -330)); Service(ServiceType.PoliceStation, P(60, 25));
        Service(ServiceType.SolarFarm, P(-390, 80)); Service(ServiceType.GridConnection, P(-300, 60)); Service(ServiceType.SmallSewage, P(-230, 60)); Service(ServiceType.WindTurbine, P(-170, 50));
        Zone(Style.Terrace, Tenure.Private, ZoneLayout.Streets, P(-415, 25), P(-415, -262), P(-40, -278), P(-40, 0));
        Zone(Style.Semi, Tenure.Private, ZoneLayout.Streets, P(48, -4), P(48, -285), P(240, -292), P(240, -10));
        Zone(Style.Detached, Tenure.Private, ZoneLayout.Closes, P(245, -10), P(245, -292), P(425, -298), P(425, -22));
        Zone(Style.Detached, Tenure.Private, ZoneLayout.Closes, P(-425, -272), P(-425, -420), P(-20, -430), P(-20, -290));
        Zone(Style.Flats, Tenure.Social, ZoneLayout.None, P(200, -298), P(425, -300), P(425, -350), P(200, -350));
        Zone(Style.Offices, Tenure.Private, ZoneLayout.None, P(-160, 10), P(-20, 5), P(-20, 60), P(-160, 60));
        c.Settings.FastGrowth = false; c.Settings.FreeBuilding = false;
        c.StartDay();
        GD.Print($"[showcase] {c.Pop.Count} people, {c.Zones.Buildings.Count(b => b.Alive)} buildings");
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
