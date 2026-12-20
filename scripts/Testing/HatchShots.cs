using Godot;
using Millbrook;
using Millbrook.Roads;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Screenshots of how roads join: kerb corners at junctions, tapers where a road changes width,
/// and the UK hatch markings (diagonal hatching for central islands and tapers, chevrons on
/// dual carriageways, splitter hatching on roundabout arms).
/// Start with: godot --path . -- --hatchshots=/some/dir
/// </summary>
public partial class HatchShots : Node
{
    public Main Game;
    public string OutDir;
    int _step = -1, _wait = 40;
    readonly List<(string name, Action setup)> _shots = new();
    readonly List<string> _log = new();
    SV2 _o;

    City C => Game.City;
    SV2 P(float u, float v) => _o + new SV2(u, v);

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        C.Settings.FreeBuilding = true;
        double goal = Millbrook.Core.GameClock.At(C.Clock.Day, 11.0);
        if (C.Clock.Seconds < goal) C.RunFor(goal - C.Clock.Seconds);
        Game.Speed = 0;
        BuildShowcase();
        Plan();
        Log($"{_shots.Count} shots planned; showcase at {_o}");
    }

    void Log(string s) { GD.Print("[hatchshots] " + s); _log.Add(s); }

    void View(SV2 p, int zoomIndex, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, C.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoomIndex; Game.Cam.Yaw = yaw;
    }

    void BuildShowcase()
    {
        var t = C.Terrain;
        SV2 best = new(300, 300); float bestScore = float.MaxValue;
        for (float y = 200; y < 2400; y += 40)
        for (float x = 200; x < 2400; x += 40)
        {
            bool ok = true; float lo = float.MaxValue, hi = float.MinValue;
            for (float v = -20; v <= 380 && ok; v += 30)
            for (float u = -20; u <= 460 && ok; u += 30)
            {
                var p = new SV2(x + u, y + v);
                if (!t.InBounds(p, 10) || t.HeightAt(p) < t.WaterLevel + 1f || C.Roads.NearRoad(p, 12) || C.Rail.Net.NearestTrack(p, 16, out _) >= 0) ok = false;
                else { float h = t.HeightAt(p); lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
            }
            if (!ok || hi - lo > 12) continue;
            float score = SV2.Distance(new SV2(x + 220, y + 140), new SV2(1300, 1330)) + (hi - lo) * 30;
            if (score < bestScore) { bestScore = score; best = new SV2(x, y); }
        }
        _o = best;
        void Road(SV2 a, SV2 b, int type, SV2? ctrl = null) { if (!C.BuildRoad(a, ctrl, b, RoadSpec.Default(type))) Log($"road failed: {C.LastMessage}"); }
        // row 1: an A-road with a T junction, a crossroads and a Y junction
        Road(P(0, 60), P(440, 60), RoadType.ARoad);
        Road(P(80, 60), P(80, 130), RoadType.Street);
        Road(P(200, 0), P(200, 130), RoadType.Street);
        Road(P(320, 60), P(400, 5), RoadType.Street);
        // row 2: an avenue narrowing to an A-road, then a street, then a close, with a bend at the end
        Road(P(0, 170), P(120, 170), RoadType.Avenue);
        Road(P(120, 170), P(240, 170), RoadType.ARoad);
        Road(P(240, 170), P(330, 170), RoadType.Street);
        Road(P(330, 170), P(400, 170), RoadType.Close);
        Road(P(400, 170), P(400, 120), RoadType.Close);
        // row 3: a dual carriageway into a roundabout, out as an A-road; a street T junction on the dual
        Road(P(0, 260), P(220, 260), RoadType.DualCarriageway);
        Road(P(90, 260), P(90, 210), RoadType.Street);
        Road(P(220, 260), P(440, 260), RoadType.ARoad);
        Road(P(220, 210), P(220, 260), RoadType.Street);
        Road(P(220, 260), P(220, 310), RoadType.Street);
        if (!C.BuildRoundabout(P(220, 260), 18)) Log($"roundabout failed: {C.LastMessage}");
        // row 4: a one-way street that forks in two (chevrons in the fork), and a crossroads of two streets
        Road(P(250, 350), P(330, 350), RoadType.OneWayStreet);
        Road(P(330, 350), P(420, 320), RoadType.OneWayStreet);
        Road(P(330, 350), P(420, 380), RoadType.OneWayStreet);
        Road(P(40, 350), P(160, 350), RoadType.Street);
        Road(P(100, 300), P(100, 390), RoadType.Street);
        Log($"{C.Roads.AliveSegments.Count()} segments, {C.Roads.AliveNodes.Count()} nodes");
    }

    void Plan()
    {
        _shots.Add(("hatch_01_overview", () => View(P(220, 190), 3, 0)));
        _shots.Add(("hatch_02_t_junction", () => View(P(80, 70), 0, 0)));
        _shots.Add(("hatch_03_crossroads", () => View(P(200, 65), 0, 0)));
        _shots.Add(("hatch_04_y_junction", () => View(P(328, 56), 0, 0)));
        _shots.Add(("hatch_05_avenue_taper", () => View(P(120, 170), 1, 0)));
        _shots.Add(("hatch_06_street_close_bend", () => View(P(360, 160), 1, 0)));
        _shots.Add(("hatch_07_dual_ghost_island", () => View(P(90, 255), 1, 0)));
        _shots.Add(("hatch_08_roundabout_splitters", () => View(P(220, 260), 1, 0)));
        _shots.Add(("hatch_09_one_way_fork", () => View(P(340, 350), 0, 0)));
        _shots.Add(("hatch_10_streets_crossroads", () => View(P(100, 350), 0, 0)));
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
            System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "hatchshots.log"), _log);
            GetTree().Quit();
            return;
        }
        _shots[_step].setup();
        _wait = 14;
    }
}
