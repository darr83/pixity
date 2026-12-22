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
    public int Speed = 1;                 // 0 pause, 1..4
    public static readonly double[] SpeedFactor = { 0, 10, 60, 240, 960 }; // game seconds per real second
    public GameSettings Settings = new();
    /// <summary>The name the player's last save went under; quick save uses it again.</summary>
    public string SaveName = "Millbrook";
    /// <summary>True for a person playing, false for the scripted screenshot and test runs.</summary>
    bool _interactive;
    int _resume = 1;
    CanvasLayer _ui;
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
    public Godot.Environment Env => _env;
    double _simDebt;
    public double LastSimMs, LastViewMs;
    TransportView _transport;
    RailView _rail;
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
            // no reflections of the plain background: they lay a grey haze over everything in Forward+
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Filmic, TonemapExposure = 1.12f, TonemapWhite = 3f,
            SsaoEnabled = true, SsaoRadius = 2.2f, SsaoIntensity = 2.2f,
            GlowEnabled = true, GlowIntensity = 0.5f, GlowStrength = 0.9f, GlowBloom = 0, GlowHdrThreshold = 1.05f, GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Additive,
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

        _ui = new CanvasLayer();
        AddChild(_ui);
        Hud = new Hud();
        _ui.AddChild(Hud);

        // a new game starts on the empty map; the demo town is for showing off, screenshots and tests
        bool demo = args.Contains("--demo") || args.Any(a => a.StartsWith("--artshots") || a.StartsWith("--roadshots") || a.StartsWith("--junctionshots") || a.StartsWith("--roundaboutshots") || a.StartsWith("--railshots") || a.StartsWith("--autotest"));
        NewCity(demo, setupHud: false);
        Hud.Setup(this);
        _interactive = !args.Any(a => a.StartsWith("--") && !a.StartsWith("--demo") && !a.StartsWith("--weather"));
        if (_interactive) Settings = GameSettings.Load();
        ApplySettings();
        if (_interactive)
        {
            GetTree().AutoAcceptQuit = false;       // closing the window saves first
            if (!demo) ToTitle();
        }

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
        else if (args.Contains("--uitest")) AddChild(new Testing.UiTest { Game = this });
        else if (args.Any(a => a.StartsWith("--showcase")))
        {
            var dir = args.First(a => a.StartsWith("--showcase")).Split('=').ElementAtOrDefault(1) ?? "user://showcase";
            AddChild(new Testing.Showcase { Game = this, OutDir = dir, Only = args.FirstOrDefault(a => a.StartsWith("--only="))?.Split('=')[1].Split(',') });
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
            AddChild(new Testing.Shot { Game = this, File = args.First(a => a.StartsWith("--shot=")).Split('=')[1], Zoom = Arg("--zoom="), Yaw = Arg("--yaw="), Ui = args.FirstOrDefault(a => a.StartsWith("--ui="))?.Split('=')[1] ?? "" });
            if (Arg("--time=") is var hour and >= 0) City.Clock.Seconds = Math.Floor(City.Clock.Seconds / 86400) * 86400 + hour * 3600;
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
        _terrain.RoadMat = _world3d;
        _world3d.SetShaderParameter("land_size", city.Terrain.Size);
        _terrain.Setup(city);
        _roads.Setup(city, _world3d);
        _buildings.Setup(city, _world3d);
        _trees.Setup(city, _world3d, _buildings, _terrain.Land);
        _terrain.Trees = _trees; _terrain.UpdateOutside();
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
        _trees.RefreshAll();
    }

    // ---------------------------------------------------------------- saving

    double _savedAt = -1, _sinceAutosave;
    /// <summary>Has the clock moved or anything been built since the last save?</summary>
    public bool Unsaved => _savedAt < 0 || City.Clock.Seconds - _savedAt > 600 || City.CanUndo;

    /// <summary>Quick save, under the name last used.</summary>
    public void SaveGame() => SaveAs(SaveName);

    public void SaveAs(string name)
    {
        SaveName = name;
        SaveSlots.Save(City, name);
        _savedAt = City.Clock.Seconds; _sinceAutosave = 0;
        Hud.Toast($"Saved as \"{name}\"");
    }

    /// <summary>Quick load: the newest save, whichever it is.</summary>
    public void LoadGame()
    {
        var last = SaveSlots.All().FirstOrDefault();
        if (last == null) { Hud.Toast("No save yet. Press F5 to save."); return; }
        LoadSlot(last);
    }

    public void LoadSlot(SaveInfo slot)
    {
        City city;
        try { city = SaveSlots.Load(slot); }
        catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or InvalidOperationException)
        {
            GD.PrintErr(e.ToString());
            Hud.Toast($"\"{slot.Name}\" couldn't be loaded: {e.Message}");
            return;
        }
        AttachCity(city);
        if (!slot.Auto && !slot.Name.Contains('(')) SaveName = slot.Name;
        _savedAt = City.Clock.Seconds; _sinceAutosave = 0;
        LookAtTown();
        Hud.CloseMenu();
        Hud.Toast($"Loaded \"{slot.Name}\". Anyone who was mid-journey has arrived.");
    }

    /// <summary>Points the camera at the middle of what's been built.</summary>
    void LookAtTown()
    {
        var at = StartingMap.Focus; int n = 0; var sum = SV2.Zero;
        foreach (var b in City.Zones.Buildings) if (b.Alive) { sum += b.Centre; n++; }
        if (n > 0) at = sum / n;
        Cam.Target = new Vector3(at.X, City.Terrain.HeightAt(at), at.Y);
    }

    public void ToTitle()
    {
        // a finished little town on a fine morning, seen past the menu
        NewCity(false, setupHud: false);
        SampleTown.Build(City);
        City.Weather.Force = Millbrook.Leisure.Sky.Sunny; City.Weather.Daily(City.Clock.Day); _weather.Snap = true;
        while (City.Clock.TimeOfDay < 9.5 * 3600) City.Clock.Seconds += 600;
        var at = StartingMap.ValleyEnd + new SV2(-60, -190);
        Cam.Target = new Vector3(at.X, City.Terrain.HeightAt(at), at.Y); Cam.ZoomIndex = 3; Cam.Yaw = 0;
        Speed = 1; Hud.RebuildSpeeds();
        Hud.OpenMenu(true);
    }

    public void QuitGame()
    {
        if (_interactive && !Hud.TitleOpen && !Skipping && Unsaved) SaveSlots.Autosave(City);
        SaveSlots.Finish();
        GetTree().Quit();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest && _interactive) QuitGame();
    }

    public void ApplySettings()
    {
        Audio.Volume = Settings.Volume; Audio.Music = Settings.Music;
        if (_interactive)
        {
            var mode = Settings.Fullscreen ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
            if ((GetWindow().Mode == Window.ModeEnum.Fullscreen) != Settings.Fullscreen) GetWindow().Mode = mode;
        }
        _vp.Msaa3D = Settings.Quality switch { 0 => Viewport.Msaa.Disabled, 1 => Viewport.Msaa.Msaa2X, _ => Viewport.Msaa.Msaa4X };
        _env.SsaoEnabled = Settings.Quality > 0;
        _sun.DirectionalShadowMode = Settings.Quality > 1 ? DirectionalLight3D.ShadowMode.Parallel4Splits : DirectionalLight3D.ShadowMode.Parallel2Splits;
    }

    public void UndoBuild()
    {
        if (City.Undo()) PlaySound("demolish");
        Hud.Toast(City.LastMessage);
    }

    static void PlaySound(string sound) => MillbrookGame.Audio.AudioManager.Play(sound);

    // ---------------------------------------------------------------- skipping ahead

    double _skipFrom, _skipTo; int _skipSpeed;
    public bool Skipping { get; private set; }
    public double SkipProgress => _skipTo <= _skipFrom ? 1 : (City.Clock.Seconds - _skipFrom) / (_skipTo - _skipFrom);

    /// <summary>
    /// Runs the town forward without acting out the traffic. It works on a copy loaded from a snapshot, because
    /// loading is what brings everyone who is out on the road safely indoors; the snapshot is also the autosave.
    /// </summary>
    public void StartSkip(double until)
    {
        if (Skipping) return;
        var data = SaveSlots.Snapshot(City);
        if (_interactive) SaveSlots.Autosave(City, data);
        using var ms = new System.IO.MemoryStream(data);
        var city = Millbrook.Save.SaveGame.Load(ms);
        city.Settings.FastForward = true;
        city.Tutorial.CouncilOpened = City.Tutorial.CouncilOpened;
        AttachCity(city);
        _skipFrom = city.Clock.Seconds; _skipTo = until; _skipSpeed = Speed;
        Skipping = true;
    }

    void StepSkip()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double funds = City.Council.Funds;
        while (City.Clock.Seconds < _skipTo && sw.Elapsed.TotalMilliseconds < 45)
        {
            City.Tick();
            if (funds >= 0 && City.Council.Funds < 0) { FinishSkip("The council has run out of money, so the skip stopped here."); return; }
        }
        if (City.Clock.Seconds >= _skipTo) FinishSkip($"It's {City.Clock.Format()}. {City.Pop.Count:N0} people live here now.");
    }

    public void StopSkip() { if (Skipping) FinishSkip($"Stopped at {City.Clock.Format()}."); else Hud.CloseMenu(); }

    void FinishSkip(string why)
    {
        Skipping = false;
        City.Settings.FastForward = false;
        City.Transit.Tick(City.Clock.Seconds);
        City.Taxis.Refresh();
        Speed = _skipSpeed; Hud.RebuildSpeeds();
        Hud.SkipDone(why);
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
        if (Skipping) { StepSkip(); _simDebt = 0; }
        else if (!Hud.MenuOpen || Hud.TitleOpen) _simDebt += SpeedFactor[Hud.TitleOpen ? 1 : Speed] * Math.Min(delta, 0.1);
        int ticks = 0;
        while (_simDebt >= City.Dt && sw.Elapsed.TotalMilliseconds < 12)
        {
            City.Tick();
            _simDebt -= City.Dt;
            ticks++;
        }
        if (_simDebt > 5) _simDebt = 5; // can't keep up: run slower instead of piling up
        if (_interactive && !Skipping && !Hud.MenuOpen && Speed > 0 && Settings.AutosaveMinutes > 0 && (_sinceAutosave += delta) > Settings.AutosaveMinutes * 60)
        {
            _sinceAutosave = 0;
            SaveSlots.Autosave(City);
        }
        float scale = Settings.ScaleFor(GetViewport().GetVisibleRect().Size);
        if (scale != Hud.UiScale) { Hud.UiScale = scale; _ui.Scale = new Vector2(scale, scale); }
        LastSimMs = sw.Elapsed.TotalMilliseconds;

        Cam.LowResHeight = (int)(_vp.Size.Y);
        // shadows cover what the camera can see at this zoom
        _sun.DirectionalShadowMaxDistance = Cam.Distance + Cam.OrthoSize * 1.4f;
        if (!Hud.MenuOpen) KeyboardPan(delta);
        sw.Restart();
        _terrain.UpdateDirty();
        _terrain.UpdateOutside();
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
        if (MouseHover && !Hud.MenuOpen && ScreenToGround(mouse, out var g)) CurrentTool.OnHover(g);
        _overlay.Begin();
        if (!Hud.MenuOpen) CurrentTool.Draw(_overlay);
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
        // light by five in the morning and until about nine at night, so the player always sees what they're building
        float day = Mathf.SmoothStep(0, 1, Mathf.Clamp((float)Math.Min((h - 4.6) / 2.2, (21.2 - h) / 2.4), 0, 1));
        float dusk = 1 - Mathf.Abs(day - 0.5f) * 2;
        // golden light for an hour or two either side
        float gold = Mathf.Clamp((float)Math.Max(1 - Math.Abs(h - 6.6) / 1.9, 1 - Math.Abs(h - 19.2) / 2.2), 0, 1);
        // the sun stays over the viewer's shoulder whichever way the camera faces, so fronts are always lit;
        // it climbs through the day and drops low at dawn and dusk. The sky light turns blue at night.
        float arc = Mathf.Clamp((float)((h - 5) / 16.0), 0, 1);
        _sun.RotationDegrees = new Vector3(-(27 + 27 * Mathf.Sin(arc * Mathf.Pi)), Cam.YawNow + 38 - 34 * (arc - 0.5f), 0);
        // at night the same light is a blue moon; cloud and rain take the edge off the sun, fog greys everything
        var wv = _weather;
        float cloud = wv.Overcast, fog = wv.Fog;
        _sun.LightEnergy = Mathf.Lerp(0.42f, 1.22f, day) * (1 - 0.55f * cloud) * (1 - 0.3f * fog);
        _sun.LightColor = new Color("8fa6e0").Lerp(new Color("fff0d8"), day).Lerp(new Color("ffb878"), gold * 0.55f * day * (1 - cloud)).Lerp(new Color("dfe3ea"), cloud * 0.6f * day);
        _sun.ShadowEnabled = true;
        _sun.ShadowOpacity = (0.55f + 0.33f * day) * (1 - 0.55f * cloud);
        _env.AmbientLightColor = new Color("6f82c0").Lerp(new Color("b9d0ee"), day).Lerp(new Color("e2c4b8"), gold * 0.35f * (1 - cloud)).Lerp(new Color("c8ccd3"), cloud * day * 0.7f);
        _env.AmbientLightEnergy = Mathf.Lerp(0.42f, 0.47f, day) * (1 + 0.4f * cloud);
        _env.AdjustmentSaturation = 1.10f - 0.28f * cloud - 0.2f * fog;
        _env.AdjustmentContrast = 1.05f - 0.05f * cloud;
        _env.FogEnabled = fog > 0.02f;
        _env.FogLightColor = new Color("bfc5cc").Lerp(new Color("2a3042"), 1 - day);
        _env.FogDensity = 0.0006f + 0.004f * fog * fog;
        _env.FogSkyAffect = 1;
        var tint = new Vector3(0.86f, 0.90f, 1.0f).Lerp(new Vector3(1, 1, 1), day);
        float night = 1 - day;
        var skyCol = new Color("9cc4e8").Lerp(new Color("ffd2a4"), gold * 0.5f).Lerp(new Color("c4cad2"), cloud);
        _world3d.SetShaderParameter("sky", skyCol);
        foreach (var m in new[] { _world3d, _terrain.Mat })
        {
            m.SetShaderParameter("tint", tint);
            m.SetShaderParameter("snow", wv.SnowCover);
            m.SetShaderParameter("wet", wv.Rain);
            m.SetShaderParameter("autumn", wv.Autumn);
            m.SetShaderParameter("winter", wv.Winter);
        }
        _world3d.SetShaderParameter("night", night);
        _traffic.Mat.SetShaderParameter("tint", tint);
        _traffic.Mat.SetShaderParameter("night", night);
        _terrain.WaterMat?.SetShaderParameter("tint", tint);
        _roads.PoolMat.SetShaderParameter("night", night);
        var back = new Color("1c2440").Lerp(new Color("cfe0ee").Lerp(new Color("b9c0c9"), cloud), day).Lerp(new Color("f0c8a0"), dusk * 0.35f * (1 - cloud));
        _env.GlowEnabled = night > 0.2f && Settings.Quality > 0;
        _env.BackgroundColor = back.Lerp(_env.FogLightColor, fog);
        foreach (var m in new[] { _world3d, _terrain.Mat, _terrain.WaterMat }) m?.SetShaderParameter("haze", _env.BackgroundColor);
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
        if (Hud.MenuOpen)
        {
            if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) Hud.MenuBack();
            return;
        }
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
            else if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && ScreenToGround(mb.Position, out var up)) CurrentTool.OnRelease(up);
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            Cam.Pan(mm.Position - _dragFrom);
            _dragFrom = mm.Position;
        }
        else if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            if (k.Keycode == Key.Z && k.IsCommandOrControlPressed()) { UndoBuild(); return; }
            if (CurrentTool.OnKey(k.Keycode, k.ShiftPressed)) return;
            switch (k.Keycode)
            {
                case Key.Q: Cam.Rotate(-1); break;
                case Key.E: Cam.Rotate(1); break;
                case Key.Equal or Key.KpAdd: Cam.Zoom(-1); break;
                case Key.Minus or Key.KpSubtract: Cam.Zoom(1); break;
                case Key.Space: if (Speed > 0) { _resume = Speed; Speed = 0; } else Speed = _resume; Hud.RebuildSpeeds(); break;
                case Key.Key1 when CurrentTool is not (RoadTool or JunctionTool): Speed = 1; Hud.RebuildSpeeds(); break;
                case Key.Key2 when CurrentTool is not RoadTool: Speed = 2; Hud.RebuildSpeeds(); break;
                case Key.Key3 when CurrentTool is not RoadTool: Speed = 3; Hud.RebuildSpeeds(); break;
                case Key.Key4 when CurrentTool is not RoadTool: Speed = 4; Hud.RebuildSpeeds(); break;
                case Key.Period: Hud.OpenSkip(); break;
                case Key.Escape:
                    if (Hud.ClosePanels()) break;
                    if (CurrentTool == ToolList[0]) Hud.OpenMenu(false);
                    else { CurrentTool.Cancel(); SetTool(ToolList[0]); }
                    break;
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
                case Key.N: Audio.Music = Settings.Music = !Audio.Music; if (_interactive) Settings.Save(); Hud.Toast(Audio.Music ? "Music on" : "Music off"); break;
                case Key.F5: SaveGame(); break;
                case Key.F9: LoadGame(); break;
            }
        }
    }


}
