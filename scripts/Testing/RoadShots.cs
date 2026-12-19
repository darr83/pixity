using Godot;
using Millbrook;
using Millbrook.Roads;
using Millbrook.Zoning;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Screenshots of the road building tools: every road type, parking bays, yellow lines, bike lanes,
/// snapping and guide lines, smooth joins and the upgrade preview.
/// Start with: godot --path . -- --roadshots=/some/dir
/// </summary>
public partial class RoadShots : Node
{
    public Main Game;
    public string OutDir;
    int _step = -1, _wait = 40;
    readonly List<(string name, Action setup)> _shots = new();
    readonly List<string> _log = new();
    SV2 _o;   // corner of the showcase block

    City C => Game.City;
    RoadTool Roads => (RoadTool)Game.ToolList[1];

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        C.Settings.FreeBuilding = true;
        double goal = Millbrook.Core.GameClock.At(C.Clock.Day, 6.5);
        if (C.Clock.Seconds < goal) C.RunFor(goal - C.Clock.Seconds);
        Game.Speed = 0;
        BuildShowcase();
        Plan();
        Log($"{_shots.Count} shots planned; showcase at {_o}");
    }

    void Log(string s) { GD.Print("[roadshots] " + s); _log.Add(s); }

    void View(SV2 p, int zoomIndex, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, C.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoomIndex; Game.Cam.Yaw = yaw;
    }

    /// <summary>Finds open, fairly flat land near the town for a block of new roads.</summary>
    void BuildShowcase()
    {
        var t = C.Terrain;
        SV2 best = new(300, 300); float bestScore = float.MaxValue;
        for (float y = 200; y < 2400; y += 40)
        for (float x = 200; x < 2400; x += 40)
        {
            bool ok = true; float lo = float.MaxValue, hi = float.MinValue;
            for (float v = -20; v <= 280 && ok; v += 20)
            for (float u = -20; u <= 400 && ok; u += 20)
            {
                var p = new SV2(x + u, y + v);
                if (!t.InBounds(p, 10) || t.HeightAt(p) < t.WaterLevel + 1f || C.Roads.NearRoad(p, 12)) ok = false;
                else { float h = t.HeightAt(p); lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
            }
            if (!ok || hi - lo > 10) continue;
            float score = SV2.Distance(new SV2(x + 180, y + 130), new SV2(1300, 1330)) + (hi - lo) * 30;
            if (score < bestScore) { bestScore = score; best = new SV2(x, y); }
        }
        _o = best;
        SV2 P(float u, float v) => _o + new SV2(u, v);
        void Road(SV2 a, SV2? c, SV2 b, RoadSpec s) { if (!C.BuildRoad(a, c, b, s)) Log($"road failed: {C.LastMessage}"); }
        Road(P(0, 0), null, P(360, 0), RoadSpec.Default(RoadType.Avenue));
        Road(P(70, 0), null, P(70, 220), RoadSpec.Default(RoadType.OneWayStreet));
        Road(P(140, 220), null, P(140, 0), RoadSpec.Default(RoadType.OneWayStreet));
        Road(P(0, 220), null, P(210, 220), new RoadSpec(RoadType.Street, Kerbside.Bays, BikeLane.Painted));
        Road(P(210, 0), null, P(210, 220), new RoadSpec(RoadType.Street, Kerbside.PayAndDisplay, BikeLane.Track));
        Road(P(290, 0), null, P(290, 200), RoadSpec.Default(RoadType.IndustrialRoad));
        Road(P(140, 110), null, P(210, 110), new RoadSpec(RoadType.Close, Kerbside.SingleYellow, BikeLane.None));
        Road(P(0, 110), null, P(70, 110), new RoadSpec(RoadType.HighStreet, Kerbside.DoubleYellow, BikeLane.None));
        Road(P(210, 220), P(260, 262), P(330, 240), RoadSpec.Default(RoadType.CountryLane));
        // a loose road end for the smooth-join shot
        Road(P(370, 130), null, P(370, 180), RoadSpec.Default(RoadType.Street));
        Log(C.LastMessage);
    }

    void Plan()
    {
        SV2 P(float u, float v) => _o + new SV2(u, v);
        _shots.Add(("road_01_types", () => View(P(180, 110), 4, 0)));
        _shots.Add(("road_02_avenue_oneway", () => View(P(100, 40), 2, 0)));
        _shots.Add(("road_03_bays_and_bike_lane", () => View(P(250, 220), 1, 1)));
        _shots.Add(("road_04_cycle_track_pay_display", () => View(P(210, 160), 1, 0)));
        _shots.Add(("road_05_country_lane", () => View(P(380, 280), 2, 2)));

        // tool previews
        _shots.Add(("road_06_snap_guide", () =>
        {
            Game.SetTool(Roads); Roads.Upgrade = false; Roads.Curve = false; Roads.Cancel();
            Roads.OnHover(P(332, 240)); Roads.OnClick(P(332, 240), MouseButton.Left, false);  // grab the country lane's end
            Roads.SetTypeForShots(RoadType.CountryLane);
            var end = C.Roads.SnapDraw(P(330, 240), 4f);
            var ahead = end.Pos + (end.Tangent ?? new SV2(1, 0)) * 60 + new SV2(0, 2.5f);
            Roads.OnHover(ahead);                                                           // nearly straight on
            View(P(350, 235), 2, 0);
        }));
        _shots.Add(("road_07_snap_square_t", () =>
        {
            Roads.Cancel(); Roads.SetTypeForShots(RoadType.Street);
            Roads.OnHover(P(240, 130)); Roads.OnClick(P(240, 130), MouseButton.Left, false);
            Roads.OnHover(P(287, 137));                                                     // snaps square onto the industrial road
            View(P(265, 130), 1, 0);
        }));
        _shots.Add(("road_08_smooth_join", () =>
        {
            Roads.Cancel(); Roads.Curve = true; Game.Hud.RefreshOptions();
            Roads.OnHover(P(332, 241)); Roads.OnClick(P(332, 241), MouseButton.Left, false);  // the country lane's end
            Roads.OnHover(P(371, 182));                                                     // the street's end
            View(P(345, 215), 1, 0);
        }));

        // the town
        _shots.Add(("road_09_upgrade_preview", () =>
        {
            Roads.Cancel(); Roads.Curve = false; Roads.Upgrade = true;
            Roads.Type = RoadType.Street; Roads.Kerb = Kerbside.Unmarked; Roads.Bike = BikeLane.Track;
            Game.Hud.RefreshOptions();
            var b = First(x => x.Style == Style.Semi, 10);
            if (b == null) return;
            var s = C.Roads.Segments[b.Seg];
            Roads.OnHover(s.Center.PointAt(s.Length * 0.5f));
            View(b.Centre, 2, 1);
        }));
        _shots.Add(("road_10_semis_cycle_track", () =>
        {
            Game.SetTool(Game.ToolList[0]);
            var b = First(x => x.Style == Style.Semi, 10);
            if (b == null) return;
            C.UpgradeRoads(new[] { b.Seg }, new RoadSpec(RoadType.Street, Kerbside.Unmarked, BikeLane.Track));
            Log(C.LastMessage);
            var t = First(x => x.Style == Style.Terrace, 20);
            if (t != null) { C.UpgradeRoads(C.Roads.StreetOf(t.Seg), new RoadSpec(RoadType.Street, Kerbside.Bays, BikeLane.None)); Log(C.LastMessage); }
            var h = C.Roads.Segments.Where(s => s.Alive && s.Type == RoadType.HighStreet).Select(s => s.Id).ToList();
            C.UpgradeRoads(h, new RoadSpec(RoadType.HighStreet, Kerbside.PayAndDisplay, BikeLane.None));
            Log(C.LastMessage);
            // painted bike lanes along the main roads, for the morning's cyclists
            var main = C.Roads.Segments.Where(s => s.Alive && s.Type == RoadType.ARoad).Select(s => s.Id).ToList();
            C.UpgradeRoads(main, new RoadSpec(RoadType.ARoad, Kerbside.Unmarked, BikeLane.Painted));
            Log(C.LastMessage);
            View(b.Centre, 1, 1);
        }));
        _shots.Add(("road_11_cyclists", () =>
        {
            C.RunFor(Millbrook.Core.GameClock.At(C.Clock.Day, 7.75) - C.Clock.Seconds);
            var peds = C.Travel.Peds;
            var w = peds.All.FirstOrDefault(w => w.Alive && w.Look == 255 && C.Roads.NearestSegment(peds.Where(w, C.Clock.Seconds, out _), 4, out _) is int sg && sg >= 0 && C.Roads.Segments[sg].Bike != BikeLane.None)
                 ?? peds.All.FirstOrDefault(w => w.Alive && w.Look == 255);
            if (w != null) View(peds.Where(w, C.Clock.Seconds, out _), 0, 0);
            Log($"cyclists out: {peds.All.Count(x => x.Alive && x.Look == 255)}; bike-lane metres ridden today {C.Travel.BikeLaneMetresToday:F0}");
        }));
        _shots.Add(("road_12_terraces_bays", () =>
        {
            var t = First(x => x.Style == Style.Terrace, 20);
            if (t != null) View(t.Centre, 1, 0);
        }));
        _shots.Add(("road_13_high_street_pay_display", () =>
        {
            C.RunFor(Millbrook.Core.GameClock.At(C.Clock.Day, 12) - C.Clock.Seconds);
            Log($"bays in use {C.Parking.BaysInUse} of {C.Parking.BaysTotal}; {C.Parking.BaysToday} parked in bays today; parking fees this month £{C.Council.Current.ParkingFees:F0}");
            var seg = C.Roads.Segments.Where(s => s.Alive && s.HasBays && s.Type == RoadType.HighStreet).OrderByDescending(s => C.Parking.BaysUsed(s.Id)).FirstOrDefault();
            if (seg != null) View(seg.Center.PointAt(seg.Length * 0.5f), 1, 0);
        }));
    }

    Building First(Func<Building, bool> f, int skip = 0) =>
        C.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built && f(b)).Skip(skip).FirstOrDefault()
        ?? C.Zones.Buildings.FirstOrDefault(b => b.Alive && b.State == BuildState.Built && f(b));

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
            System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "roadshots.log"), _log);
            GetTree().Quit();
            return;
        }
        _shots[_step].setup();
        _wait = 14;
    }
}
