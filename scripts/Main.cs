using Godot;
using Millbrook;
using Millbrook.Save;
using MillbrookGame.Render;
using MillbrookGame.Tools;
using MillbrookGame.Ui;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame;

/// <summary>
/// Boots the game: the lit 3D view (sun, sky light, soft shadows) with the HUD on top,
/// and the simulation stepped every frame within a time budget.
/// </summary>
public partial class Main : Node
{
    public City City;
    public IsoCamera Cam;
    public Hud Hud;
    public Tool CurrentTool;
    public readonly List<Tool> ToolList = new();
    public int Speed = 1;                 // 0 pause, 1..3
    public static readonly double[] SpeedFactor = { 0, 10, 60, 240 }; // game seconds per real second
    public bool MouseHover = true;

    SubViewportContainer _container;
    SubViewport _vp;
    Node3D _world;
    TerrainView _terrain;
    RoadView _roads;
    BuildingView _buildings;
    TreeView _trees;
    TrafficView _traffic;
    ServiceView _services;
    public DataOverlay Data;
    Overlay _overlay;
    ShaderMaterial _world3d;
    public WeatherView WeatherFx => _weather;
    WeatherView _weather;
    public MillbrookGame.Audio.AudioManager Audio;
    DirectionalLight3D _sun;
    Godot.Environment _env;
    double _simDebt;
    public double LastSimMs, LastViewMs;
    TransportView _transport;
    RailView _rail;
    public string SavePath => ProjectSettings.GlobalizePath("user://millbrook.sav");
    Vector2 _dragFrom; bool _dragging;
    double _lastClickTime; SV2 _lastClickPos;

    public override void _Ready()
    {
        try { Ready_(); }
        catch (Exception e) { GD.PrintErr(e.ToString()); throw; }
    }

    void Ready_()
    {
        var args = OS.GetCmdlineUserArgs();
        GetWindow().Title = "Millbrook";

        _container = new SubViewportContainer { Stretch = true, StretchShrink = 1 };
        _container.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _container.MouseFilter = Control.MouseFilterEnum.Ignore;
        AddChild(_container);
        _vp = new SubViewport { Msaa3D = Viewport.Msaa.Msaa4X, HandleInputLocally = false, PositionalShadowAtlasSize = 0 };
        _container.AddChild(_vp);

        _world = new Node3D { Name = "World" };
        _vp.AddChild(_world);
        _env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("cfe0ee"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color("c6d4e6"), AmbientLightEnergy = 0.5f, AmbientLightSkyContribution = 0,
            TonemapMode = Godot.Environment.ToneMapper.Filmic, TonemapExposure = 1.0f, TonemapWhite = 6f,
            SsaoEnabled = true, SsaoRadius = 1.6f, SsaoIntensity = 1.4f,
            AdjustmentEnabled = true, AdjustmentSaturation = 1.08f, AdjustmentContrast = 1.04f,
        };
        _world.AddChild(new WorldEnvironment { Environment = _env });
        _sun = new DirectionalLight3D
        {
            Name = "Sun", LightEnergy = 1.25f, LightColor = new Color("fff1dc"), ShadowEnabled = true, ShadowBlur = 1.4f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits, ShadowBias = 0.06f, ShadowNormalBias = 1.2f,
            RotationDegrees = new Vector3(-52, -118, 0),
        };
        _world.AddChild(_sun);
        Cam = new IsoCamera { Name = "Camera" };
        _world.AddChild(Cam);

        _world3d = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/world.gdshader") };
        _terrain = new TerrainView(); _world.AddChild(_terrain);
        _roads = new RoadView(); _world.AddChild(_roads);
        _buildings = new BuildingView(); _world.AddChild(_buildings);
        _trees = new TreeView(); _world.AddChild(_trees);
        _traffic = new TrafficView(); _world.AddChild(_traffic);
        _services = new ServiceView(); _world.AddChild(_services);
        _transport = new TransportView(); _world.AddChild(_transport);
        _rail = new RailView(); _world.AddChild(_rail);
        Data = new DataOverlay(); _world.AddChild(Data);
        _overlay = new Overlay(); _world.AddChild(_overlay);
        _weather = new WeatherView(); _world.AddChild(_weather);
        Audio = new MillbrookGame.Audio.AudioManager { Name = "Audio" }; AddChild(Audio);

        ToolList.Add(new InspectTool { Game = this });
        ToolList.Add(new RoadTool { Game = this });
        ToolList.Add(new RoundaboutTool { Game = this });
        ToolList.Add(new ZoneTool { Game = this });
        ToolList.Add(new ServiceTool { Game = this });
        ToolList.Add(new BulldozeTool { Game = this });
        ToolList.Add(new TransportTool { Game = this });
        ToolList.Add(new JunctionTool { Game = this });
        ToolList.Add(new RailTool { Game = this });
        CurrentTool = ToolList[0];

        var ui = new CanvasLayer();
        AddChild(ui);
        Hud = new Hud();
        ui.AddChild(Hud);

        // a new game starts on the empty map; the demo town is for showing off, screenshots and tests
        bool demo = args.Contains("--demo") || args.Any(a => a.StartsWith("--artshots") || a.StartsWith("--roadshots") || a.StartsWith("--junctionshots") || a.StartsWith("--roundaboutshots") || a.StartsWith("--railshots") || a.StartsWith("--autotest"));
        NewCity(demo, setupHud: false);
        Hud.Setup(this);

        // --weather=rain|snow|fog|sunny forces the sky (handy with --shot)
        if (args.FirstOrDefault(a => a.StartsWith("--weather="))?.Split('=')[1] is { } wx && Enum.TryParse<Millbrook.Leisure.Sky>(wx, true, out var sky))
        {
            City.Weather.Force = sky; City.Weather.Daily(City.Clock.Day);
            if (sky == Millbrook.Leisure.Sky.Snow) City.Weather.SnowCover = 1;
            if (sky == Millbrook.Leisure.Sky.Rain) City.Weather.RainNow = 1;
            if (sky == Millbrook.Leisure.Sky.Fog) City.Weather.FogNow = 0.9f;
            _weather.Snap = true;
        }
        if (args.Any(a => a.StartsWith("--benchmark")))
        {
            var file = args.First(a => a.StartsWith("--benchmark")).Split('=').ElementAtOrDefault(1) ?? "user://benchmark.txt";
            int frames = int.TryParse(args.FirstOrDefault(a => a.StartsWith("--frames="))?.Split('=')[1], out int f) ? f : 600;
            AddChild(new Testing.Benchmark { Game = this, OutFile = file, Quit = args.Contains("--quit"), Frames = frames });
        }
        else if (args.Any(a => a.StartsWith("--artshots")))
        {
            var dir = args.First(a => a.StartsWith("--artshots")).Split('=').ElementAtOrDefault(1) ?? "user://artshots";
            var only = args.FirstOrDefault(a => a.StartsWith("--only="))?.Split('=')[1].Split(',');
            if (args.Contains("--big")) NewCity(true, big: true);
            AddChild(new Testing.ArtShots { Game = this, OutDir = dir, Only = only });
        }
        else if (args.Any(a => a.StartsWith("--roundaboutshots")))
        {
            var dir = args.First(a => a.StartsWith("--roundaboutshots")).Split('=').ElementAtOrDefault(1) ?? "user://roundaboutshots";
            AddChild(new Testing.RoundaboutShots { Game = this, OutDir = dir });
        }
        else if (args.Any(a => a.StartsWith("--junctionshots")))
        {
            var dir = args.First(a => a.StartsWith("--junctionshots")).Split('=').ElementAtOrDefault(1) ?? "user://junctionshots";
            AddChild(new Testing.JunctionShots { Game = this, OutDir = dir });
        }
        else if (args.Any(a => a.StartsWith("--hatchshots")))
        {
            var dir = args.First(a => a.StartsWith("--hatchshots")).Split('=').ElementAtOrDefault(1) ?? "user://hatchshots";
            AddChild(new Testing.HatchShots { Game = this, OutDir = dir });
        }
        else if (args.Any(a => a.StartsWith("--railshots")))
        {
            var dir = args.First(a => a.StartsWith("--railshots")).Split('=').ElementAtOrDefault(1) ?? "user://railshots";
            if (args.Contains("--big")) NewCity(true, big: true);
            AddChild(new Testing.RailShots { Game = this, OutDir = dir });
        }
        else if (args.Any(a => a.StartsWith("--roadshots")))
        {
            var dir = args.First(a => a.StartsWith("--roadshots")).Split('=').ElementAtOrDefault(1) ?? "user://roadshots";
            AddChild(new Testing.RoadShots { Game = this, OutDir = dir });
        }
        else if (args.Any(a => a.StartsWith("--shot=")))
        {
            int Arg(string name) => int.TryParse(args.FirstOrDefault(a => a.StartsWith(name))?.Split('=')[1], out int v) ? v : -1;
            AddChild(new Testing.Shot { Game = this, File = args.First(a => a.StartsWith("--shot=")).Split('=')[1], Zoom = Arg("--zoom="), Yaw = Arg("--yaw=") });
        }
        else if (args.Any(a => a.StartsWith("--playtest")))
        {
            var dir = args.First(a => a.StartsWith("--playtest")).Split('=').ElementAtOrDefault(1) ?? "user://playtest";
            AddChild(new Testing.PlayTest { Game = this, OutDir = dir });
        }
        else if (args.Any(a => a.StartsWith("--autotest")))
        {
            var dir = args.First(a => a.StartsWith("--autotest")).Split('=').ElementAtOrDefault(1) ?? "user://autotest";
            AddChild(new Testing.AutoTest { Game = this, OutDir = dir });
        }
    }

    // ---------------------------------------------------------------- city lifecycle

    public void NewCity(bool demo, bool setupHud = true, bool big = false, bool tutorial = false)
    {
        var settings = new CitySettings();
        var city = new City(settings);
        if (demo)
        {
            settings.FastGrowth = true;
            DemoTown.Build(city, new DemoTown.Options { City = big, Leisure = true });
            DemoRail.Build(city);
            settings.FastGrowth = false;
            city.StartDay();
        }
        else
        {
            StartingMap.Build(city);  // empty valley, one A-road in from the outside world
            if (tutorial) city.Tutorial.Start(city);
        }
        AttachCity(city);
        var focus = demo ? new SV2(1250, 1300) : StartingMap.Focus;
        Cam.Target = new Vector3(focus.X, city.Terrain.HeightAt(focus), focus.Y);
        if (setupHud) Hud.Toast(!demo ? "New map: an empty valley with one road in from the outside world. Build from it." : big ? $"Millbrook city: {city.Pop.Count:N0} people, tower blocks, an office quarter and seven lines." : "Demo town ready: 10,000 people are starting their Monday.");
    }

    void AttachCity(City city)
    {
        City = city;
        _terrain.Setup(city, _world3d);
        _roads.Setup(city, _world3d);
        _buildings.Setup(city, _world3d);
        _trees.Setup(city, _world3d, _buildings);
        _traffic.Setup(city);
        _services.Setup(city, _world3d);
        _transport.Setup(city, _world3d, _traffic.Mat);
        _rail.Setup(city, _world3d, _traffic.Mat);
        Data.Setup(city);
        _overlay.Setup(city);
        _weather.Setup(city, Cam);
        Audio.City = city; Audio.Cam = Cam;
        foreach (var t in ToolList) t.Cancel();
        _roads.Refresh();
        _buildings.RefreshAll();
        _trees.Refresh();
    }

    public void SaveGame()
    {
        SaveGame_(SavePath);
    }

    void SaveGame_(string path)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Millbrook.Save.SaveGame.Save(City, path);
        Hud.Toast($"Saved to {path} ({new System.IO.FileInfo(path).Length / 1024} KB, {sw.ElapsedMilliseconds} ms)");
    }

    public void LoadGame()
    {
        if (!System.IO.File.Exists(SavePath)) { Hud.Toast("No save yet — press F5 to save."); return; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var city = Millbrook.Save.SaveGame.Load(SavePath);
        AttachCity(city);
        Hud.Toast($"Loaded ({sw.ElapsedMilliseconds} ms). Anyone mid-journey has arrived.");
    }

    public void SetTool(Tool t)
    {
        CurrentTool?.Cancel();
        CurrentTool = t;
        Hud.RefreshOptions();
    }

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        try { Process_(delta); }
        catch (Exception e) { GD.PrintErr(e.ToString()); throw; }
    }

    void Process_(double delta)
    {
        // simulation, within a time budget so the frame rate holds
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _simDebt += SpeedFactor[Speed] * Math.Min(delta, 0.1);
        int ticks = 0;
        while (_simDebt >= City.Dt && sw.Elapsed.TotalMilliseconds < 12)
        {
            City.Tick();
            _simDebt -= City.Dt;
            ticks++;
        }
        if (_simDebt > 5) _simDebt = 5; // can't keep up: run slower instead of piling up
        LastSimMs = sw.Elapsed.TotalMilliseconds;

        Cam.LowResHeight = (int)(_vp.Size.Y);
        // shadows cover what the camera can see at this zoom
        _sun.DirectionalShadowMaxDistance = Cam.Distance + Cam.OrthoSize * 1.4f;
        KeyboardPan(delta);
        sw.Restart();
        _terrain.UpdateDirty();
        _roads.Refresh();
        _buildings.Refresh();
        _trees.Refresh();
        _traffic.Refresh(delta);
        _services.Refresh(delta);
        _transport.ShowRoutes = CurrentTool is TransportTool || Hud.LinesOpen;
        _transport.Refresh(delta);
        _rail.Refresh(delta);
        Data.Refresh(delta);
        _weather.Refresh(delta);
        LastViewMs = sw.Elapsed.TotalMilliseconds;
        DayNight();

        // tool hover + preview
        var mouse = GetViewport().GetMousePosition();
        if (MouseHover && ScreenToGround(mouse, out var g)) CurrentTool.OnHover(g);
        _overlay.Begin();
        CurrentTool.Draw(_overlay);
        _overlay.End();
        Hud.UpdateHud(delta);
    }

    void KeyboardPan(double delta)
    {
        var v = Vector2.Zero;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) v.Y += 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) v.Y -= 1;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) v.X += 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) v.X -= 1;
        if (v != Vector2.Zero) Cam.Pan(v * (float)delta * 400);
    }

    void DayNight()
    {
        double h = City.Clock.TimeOfDay / 3600.0;
        // sunrise ~6:30, sunset ~19:30 in spring
        float day = Mathf.Clamp((float)Math.Min((h - 5.5) / 2, (20.5 - h) / 2), 0, 1);
        var dusk = 1 - Mathf.Abs(day - 0.5f) * 2;
        // the sun stays over the viewer's shoulder whichever way the camera faces, so fronts are always lit;
        // it climbs through the day and drops low at dawn and dusk. The sky light turns blue at night.
        float arc = Mathf.Clamp((float)((h - 6) / 14.0), 0, 1);
        _sun.RotationDegrees = new Vector3(-(22 + 30 * Mathf.Sin(arc * Mathf.Pi)), Cam.YawNow + 35 - 30 * (arc - 0.5f), 0);
        // at night the same light is a dim blue moon; cloud and rain take the edge off the sun, fog greys everything
        var wv = _weather;
        float cloud = wv.Overcast, fog = wv.Fog;
        _sun.LightEnergy = (1.6f * day + 0.3f * (1 - day)) * (1 - 0.55f * cloud) * (1 - 0.3f * fog);
        _sun.LightColor = new Color("a4b0c8").Lerp(new Color("fff1dc"), day).Lerp(new Color("ffb070"), dusk * 0.6f * (1 - cloud)).Lerp(new Color("dfe3ea"), cloud * 0.6f);
        _sun.ShadowEnabled = true;
        _sun.ShadowOpacity = 1 - 0.6f * cloud;
        _env.AmbientLightColor = new Color("4a5266").Lerp(new Color("c6d4e6"), day).Lerp(new Color("c4c8cf"), cloud * day * 0.7f);
        _env.AmbientLightEnergy = (0.55f - 0.05f * day) * (1 + 0.45f * cloud);
        _env.AdjustmentSaturation = 1.08f - 0.28f * cloud - 0.2f * fog;
        _env.AdjustmentContrast = 1.04f - 0.06f * cloud;
        _env.FogEnabled = fog > 0.02f;
        _env.FogLightColor = new Color("bfc5cc").Lerp(new Color("2a3042"), 1 - day);
        _env.FogDensity = 0.0006f + 0.004f * fog * fog;
        _env.FogSkyAffect = 1;
        var tint = new Vector3(0.82f, 0.85f, 0.94f).Lerp(new Vector3(1, 1, 1), day);
        _world3d.SetShaderParameter("tint", tint);
        _world3d.SetShaderParameter("night", 1 - day);
        _world3d.SetShaderParameter("snow", wv.SnowCover);
        _world3d.SetShaderParameter("wet", wv.Rain);
        _world3d.SetShaderParameter("autumn", wv.Autumn);
        _world3d.SetShaderParameter("winter", wv.Winter);
        _traffic.Mat.SetShaderParameter("tint", tint);
        _traffic.Mat.SetShaderParameter("night", 1 - day);
        _terrain.WaterMat?.SetShaderParameter("tint", tint);
        _roads.PoolMat.SetShaderParameter("night", 1 - day);
        var sky = new Color("1c2440").Lerp(new Color("cfe0ee").Lerp(new Color("b9c0c9"), cloud), day).Lerp(new Color("f0c8a0"), dusk * 0.35f * (1 - cloud));
        _env.BackgroundColor = sky.Lerp(_env.FogLightColor, fog);
    }

    // ---------------------------------------------------------------- input

    /// <summary>Window position to a point on the ground, by marching the camera ray over the terrain.</summary>
    public bool ScreenToGround(Vector2 screen, out SV2 ground)
    {
        ground = default;
        var vpPos = screen;
        var o = Cam.Cam.ProjectRayOrigin(vpPos);
        var d = Cam.Cam.ProjectRayNormal(vpPos);
        var t = City.Terrain;
        float step = 4f, s = 0;
        var prev = o;
        for (int i = 0; i < 2000; i++)
        {
            var p = o + d * s;
            float hgt = Mathf.Max(t.HeightAt(p.X, p.Z), t.WaterLevel);
            if (p.Y <= hgt)
            {
                // refine between prev and p
                var a = prev; var b = p;
                for (int k = 0; k < 12; k++)
                {
                    var m = (a + b) * 0.5f;
                    if (m.Y <= Mathf.Max(t.HeightAt(m.X, m.Z), t.WaterLevel)) b = m; else a = m;
                }
                ground = new SV2(b.X, b.Z);
                return t.InBounds(ground);
            }
            prev = p; s += step;
        }
        return false;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed) { if (mb.CtrlPressed) CurrentTool.OnWheel(1); else Cam.Zoom(-1); return; }
            if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed) { if (mb.CtrlPressed) CurrentTool.OnWheel(-1); else Cam.Zoom(1); return; }
            if (mb.ButtonIndex == MouseButton.Middle) { _dragging = mb.Pressed; _dragFrom = mb.Position; return; }
            if (mb.Pressed && (mb.ButtonIndex == MouseButton.Left || mb.ButtonIndex == MouseButton.Right))
            {
                if (!ScreenToGround(mb.Position, out var g)) return;
                bool dbl = mb.DoubleClick || (Time.GetTicksMsec() / 1000.0 - _lastClickTime < 0.35 && SV2.Distance(g, _lastClickPos) < 4);
                _lastClickTime = Time.GetTicksMsec() / 1000.0; _lastClickPos = g;
                CurrentTool.OnClick(g, mb.ButtonIndex, dbl);
            }
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            Cam.Pan(mm.Position - _dragFrom);
            _dragFrom = mm.Position;
        }
        else if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            if (CurrentTool.OnKey(k.Keycode, k.ShiftPressed)) return;
            switch (k.Keycode)
            {
                case Key.Q: Cam.Rotate(-1); break;
                case Key.E: Cam.Rotate(1); break;
                case Key.Equal or Key.KpAdd: Cam.Zoom(-1); break;
                case Key.Minus or Key.KpSubtract: Cam.Zoom(1); break;
                case Key.Space: Speed = Speed == 0 ? 1 : 0; Hud.RebuildSpeeds(); break;
                case Key.Key1 when CurrentTool is not (RoadTool or JunctionTool): Speed = 1; Hud.RebuildSpeeds(); break;
                case Key.Key2 when CurrentTool is not RoadTool: Speed = 2; Hud.RebuildSpeeds(); break;
                case Key.Key3 when CurrentTool is not RoadTool: Speed = 3; Hud.RebuildSpeeds(); break;
                case Key.Escape: CurrentTool.Cancel(); SetTool(ToolList[0]); break;
                case Key.R: SetTool(ToolList[1]); break;
                case Key.O: SetTool(ToolList[2]); break;
                case Key.Z: SetTool(ToolList[3]); break;
                case Key.V: SetTool(ToolList[4]); break;
                case Key.B: SetTool(ToolList[5]); break;
                case Key.M: Hud.ToggleBudget(); break;
                case Key.T: SetTool(ToolList[6]); break;
                case Key.J: SetTool(ToolList[7]); break;
                case Key.Y: SetTool(ToolList[8]); break;
                case Key.L: if (Hud.LinesOpen) Hud.CloseLines(); else Hud.OpenLines(-1); break;
                case Key.Tab when CurrentTool is not ServiceTool: SetTool(ToolList[4]); break;
                case Key.I: SetTool(ToolList[0]); break;
                case Key.G: Hud.ToggleLife(-1); break;
                case Key.N: Audio.Music = !Audio.Music; Hud.Toast(Audio.Music ? "Music on" : "Music off"); break;
                case Key.F5: SaveGame(); break;
                case Key.F9: LoadGame(); break;
            }
        }
    }


}
