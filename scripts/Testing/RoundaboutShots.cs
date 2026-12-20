using Godot;
using Millbrook;
using Millbrook.Roads;
using Millbrook.Transport;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Screenshots of roundabout control: a two-lane signalled roundabout with lane arrows and push-button
/// crossings, a one-lane roundabout with zebras on its arms, and the junction tool's roundabout panel.
/// Start with: godot --path . -- --roundaboutshots=/some/dir
/// </summary>
public partial class RoundaboutShots : Node
{
    public Main Game;
    public string OutDir;
    int _step = -1, _wait = 40;
    readonly List<(string name, Action setup)> _shots = new();
    readonly List<string> _log = new();
    SV2 _o;
    int _trip = 950000;

    City C => Game.City;
    JunctionTool Tool => Game.ToolList.OfType<JunctionTool>().First();
    SV2 P(float u, float v) => _o + new SV2(u, v);
    SV2 A => P(120, 130);
    SV2 B => P(320, 130);

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        C.Settings.FreeBuilding = true;
        double goal = Millbrook.Core.GameClock.At(C.Clock.Day, 10.5);
        if (C.Clock.Seconds < goal) C.RunFor(goal - C.Clock.Seconds);
        Game.Speed = 0;
        BuildShowcase();
        Plan();
        Log($"{_shots.Count} shots planned; showcase at {_o}");
    }

    void Log(string s) { GD.Print("[roundaboutshots] " + s); _log.Add(s); }

    void View(SV2 p, int zoomIndex, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, C.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoomIndex; Game.Cam.Yaw = yaw;
    }

    int SegAt(SV2 p) => C.Roads.NearestSegment(p, 6, out _);
    /// <summary>The ring node where the road through p meets a roundabout.</summary>
    int RingEnd(SV2 p) { var s = C.Roads.Segments[SegAt(p)]; return C.Roads.Nodes[s.A].RoundaboutId >= 0 ? s.A : s.B; }
    void Check(bool ok) { if (!ok) Log("failed: " + C.LastMessage); }

    void BuildShowcase()
    {
        var t = C.Terrain;
        SV2 best = new(300, 300); float bestScore = float.MaxValue;
        for (float y = 200; y < 2400; y += 40)
        for (float x = 200; x < 2400; x += 40)
        {
            bool ok = true; float lo = float.MaxValue, hi = float.MinValue;
            for (float v = -10; v <= 270 && ok; v += 30)
            for (float u = -10; u <= 450 && ok; u += 30)
            {
                var p = new SV2(x + u, y + v);
                if (!t.InBounds(p, 10) || t.HeightAt(p) < t.WaterLevel + 1f || C.Roads.NearRoad(p, 12)) ok = false;
                else { float h = t.HeightAt(p); lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
            }
            if (!ok || hi - lo > 12) continue;
            float score = SV2.Distance(new SV2(x + 220, y + 130), new SV2(1300, 1330)) + (hi - lo) * 30;
            if (score < bestScore) { bestScore = score; best = new SV2(x, y); }
        }
        _o = best;
        void Road(SV2 a, SV2 b, int type) { if (!C.BuildRoad(a, null, b, RoadSpec.Default(type))) Log($"road failed: {C.LastMessage}"); }
        Road(P(0, 130), P(440, 130), RoadType.DualCarriageway);
        Road(P(120, 0), P(120, 260), RoadType.DualCarriageway);
        Road(P(320, 0), P(320, 260), RoadType.Street);
        Check(C.BuildRoundabout(A, 32));
        Check(C.BuildRoundabout(B, 20));
        int ra = C.RoundaboutAt(A), rb = C.RoundaboutAt(B);

        // A: two lanes round, traffic lights, lane arrows from the west and south, push-button crossings on two arms
        Check(C.SetRoundaboutLanes(ra, 2));
        Check(C.SetRoundaboutSignals(ra, true));
        Check(C.SetLaneTurns(SegAt(P(40, 130)), RingEnd(P(40, 130)), new[] { (byte)(TurnBits.Straight | TurnBits.Right), TurnBits.Left }));
        Check(C.SetLaneTurns(SegAt(P(120, 220)), RingEnd(P(120, 220)), new[] { TurnBits.Right, (byte)(TurnBits.Straight | TurnBits.Left) }));
        Check(C.SetCrossing(SegAt(P(120, 60)), RingEnd(P(120, 60)), Crossing.Signal));
        Check(C.SetCrossing(SegAt(P(40, 130)), RingEnd(P(40, 130)), Crossing.Signal));
        // B: one lane, give way, zebras on the side street's arms
        Check(C.SetCrossing(SegAt(P(320, 70)), RingEnd(P(320, 70)), Crossing.Zebra));
        Check(C.SetCrossing(SegAt(P(320, 200)), RingEnd(P(320, 200)), Crossing.Zebra));
        Log($"roundabouts {ra} and {rb}; {C.AllCrossings().Count()} crossings");
    }

    void Car(SV2 from, SV2 to)
    {
        int a = C.Roads.NearestSegment(from, 6, out float sa), b = C.Roads.NearestSegment(to, 6, out float sb);
        if (a < 0 || b < 0) return;
        var route = C.Router.Route(a, sa, b, sb, out _);
        if (route != null) C.Traffic.Spawn(route, sa, b, sb, _trip++, (int)(Millbrook.Core.Rng.Hash(_trip, 7) % 12));
    }

    void Walker(SV2 from, SV2 to)
    {
        int a = C.Roads.NearestSegment(from, 14, out float sa), b = C.Roads.NearestSegment(to, 14, out float sb);
        if (a < 0 || b < 0) return;
        var path = C.Walk.Route(new Spot(from, a, sa), new Spot(to, b, sb), out _);
        if (path != null) C.Travel.Peds.Add(path, C.Clock.Seconds, 1.25f + (_trip++ % 5) * 0.05f, -1, (byte)(_trip % 12));
    }

    /// <summary>Runs the showcase for a while with traffic from every arm and people walking round.</summary>
    void Busy(double seconds)
    {
        var ends = new[] { P(6, 127), P(434, 133), P(117, 6), P(123, 254), P(318, 6), P(322, 254) };
        double end = C.Clock.Seconds + seconds; int i = 0;
        while (C.Clock.Seconds < end)
        {
            if (i % 3 == 0)
            {
                int k = (i / 3) % ends.Length, j = (k + 1 + (i / 18) % (ends.Length - 1)) % ends.Length;
                Car(ends[k], ends[j]);
            }
            if (i % 10 == 1) Walker(P(100, 70), P(140, 70));     // over the north arm of A
            if (i % 10 == 6) Walker(P(60, 112), P(60, 148));     // over the west arm of A
            if (i % 8 == 3) Walker(P(305, 85), P(335, 85));      // zebras at B
            if (i % 8 == 7) Walker(P(335, 178), P(305, 178));
            C.Tick(); i++;
        }
    }

    void UntilSomeoneCrosses(SV2 p)
    {
        var near = C.AllCrossings().OrderBy(x => SV2.Distance(x.pos, p)).First();
        for (int i = 0; i < 180; i++)
        {
            Busy(0.5);
            double now = C.Clock.Seconds;
            if (C.Travel.Peds.All.Any(w => w.Alive && C.Travel.Peds.OnCrossing(w, now) == near.key)) return;
        }
    }

    void Plan()
    {
        _shots.Add(("rb_01_overview", () => { Busy(180); View(P(240, 150), 3, 0); }));
        _shots.Add(("rb_02_two_lanes_and_lights", () => { Busy(20); View(A, 1, 0); }));
        _shots.Add(("rb_03_lane_arrows_west", () => { Busy(6); View(P(72, 132), 0, 0); }));
        _shots.Add(("rb_04_push_button_on_arm", () => { UntilSomeoneCrosses(P(120, 90)); View(P(118, 88), 1, 3); }));
        _shots.Add(("rb_05_zebras_one_lane", () => { UntilSomeoneCrosses(P(320, 105)); View(B, 1, 2); }));
        _shots.Add(("rb_06_tool_two_lane_lights", () =>
        {
            Game.SetTool(Tool); Tool.SelectRoundabout(C.RoundaboutAt(A));
            View(P(130, 130), 1, 0);
        }));
        _shots.Add(("rb_07_tool_give_way", () =>
        {
            Tool.SelectRoundabout(C.RoundaboutAt(B));
            View(P(330, 130), 1, 0);
        }));
        _shots.Add(("rb_08_night_lights", () =>
        {
            Game.SetTool(Game.ToolList[0]);
            C.RunFor(Millbrook.Core.GameClock.At(C.Clock.Day, 21.5) - C.Clock.Seconds);
            Busy(30);
            Log($"traffic: {C.Traffic.Arrived} trips done, {C.Traffic.Failed} gave up, {C.Traffic.Detours} detours");
            View(A, 2, 3);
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
            System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "roundaboutshots.log"), _log);
            GetTree().Quit();
            return;
        }
        _shots[_step].setup();
        _wait = 14;
    }
}
