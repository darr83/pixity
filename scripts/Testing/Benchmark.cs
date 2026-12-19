using Godot;
using Millbrook.Core;

namespace MillbrookGame.Testing;

/// <summary>
/// Frame-rate benchmark for the Phase 4 gate: builds the 50,000-person city, runs the simulation to
/// the morning rush hour, then plays it at ×10 and ×60 while measuring every frame.
/// Run with: godot --path game -- --benchmark=/path/report.txt [--quit]
/// </summary>
public partial class Benchmark : Node
{
    public Main Game;
    public string OutFile;
    public bool Quit;
    public int Frames = 600;
    int _step, _frames;
    readonly List<(double frame, double sim, double view, int cars, int peds)> _samples = new();
    readonly List<string> _report = new();
    double _buildSec;

    void Log(string s) { GD.Print("[benchmark] " + s); _report.Add(s); }

    public override void _Process(double delta)
    {
        var c = Game.City;
        switch (_step)
        {
            case 0:
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Game.NewCity(true, big: true);
                c = Game.City;
                c.RunFor(GameClock.At(0, 7.6) - c.Clock.Seconds);
                _buildSec = sw.Elapsed.TotalSeconds;
                Game.MouseHover = false;
                Game.Cam.Target = new Vector3(1150, c.Terrain.HeightAt(1150, 600), 600);
                Game.Cam.ZoomIndex = 5; Game.Cam.Yaw = 0;
                Log($"city of {c.Pop.Count:N0} built and run to {c.Clock.Format()} in {_buildSec:F1} s");
                Log($"renderer {RenderingServer.GetVideoAdapterName()} ({RenderingServer.GetVideoAdapterVendor()}), window {DisplayServer.WindowGetSize()}");
                Game.Speed = 1;
                _step = 1; _frames = 0;
                break;
            }
            case 1:
            case 2:
            {
                if (_frames++ < 30) break; // settle
                if (_samples.Count == 0)
                {
                    var dir = System.IO.Path.GetDirectoryName(OutFile.StartsWith("user://") ? ProjectSettings.GlobalizePath(OutFile) : OutFile);
                    GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir ?? ".", $"benchmark_{_step}.png"));
                }
                _samples.Add((delta * 1000, Game.LastSimMs, Game.LastViewMs, c.Traffic.Active, c.Travel.Peds.Active));
                if (_samples.Count >= Frames)
                {
                    Summarise(_step == 1 ? "×10" : "×60");
                    _samples.Clear(); _frames = 0;
                    if (_step == 1) { Game.Speed = 2; _step = 2; }
                    else { _step = 3; Finish(); }
                }
                break;
            }
        }
    }

    void Summarise(string speed)
    {
        var f = _samples.Select(x => x.frame).OrderBy(x => x).ToList();
        double avg = f.Average(), p95 = f[(int)(f.Count * 0.95)];
        Log($"{speed}: {1000 / avg:F1} fps average (frame {avg:F1} ms, 95th percentile {p95:F1} ms); simulation {_samples.Average(x => x.sim):F2} ms/frame, " +
            $"scene updates {_samples.Average(x => x.view):F2} ms/frame; on screen up to {_samples.Max(x => x.cars):N0} vehicles and {_samples.Max(x => x.peds):N0} walkers; clock {Game.City.Clock.Format()}");
    }

    void Finish()
    {
        var path = OutFile.StartsWith("user://") ? ProjectSettings.GlobalizePath(OutFile) : OutFile;
        System.IO.File.WriteAllLines(path, _report);
        Log($"report written to {path}");
        if (Quit) GetTree().Quit();
    }
}
