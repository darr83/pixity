using Godot;
using Millbrook;
using Millbrook.Leisure;
using Sky = Millbrook.Leisure.Sky;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Audio;

/// <summary>
/// All the game's sound, made as it plays (no sound files): the hum of traffic under the camera, wind, rain,
/// birdsong on fine mornings, the crowd at the football ground, sirens on blue-light runs, a quiet music bed,
/// and clicks, thuds and crashes for the tools. Volume steps with the Sound button; Music toggles separately.
/// </summary>
public partial class AudioManager : Node
{
    public static AudioManager I;
    public City City;
    public Render.IsoCamera Cam;
    public float Volume = 0.8f;
    public bool Music = true;

    const int Rate = 22050;
    AudioStreamPlayer _player;
    AudioStreamGeneratorPlayback _pb;
    readonly System.Random _rnd = new(7);

    // levels the sim sets each frame; the mixer eases towards them per sample
    float _traffic, _wind, _rain, _crowd, _siren, _birds;
    float _gTraffic, _gWind, _gRain, _gCrowd, _gSiren, _gBirds;
    // noise filters
    float _brown, _lp1, _lp2, _bp1, _bp2, _windLp, _rainLp;
    double _t;
    // one-shots
    readonly List<Shot> _shots = new();
    sealed class Shot { public string Kind; public double Age, Len; public float Gain; }
    // birds: a chirp is a quick rising whistle
    double _nextChirp, _chirpStart = -1, _chirpLen; float _chirpF;
    // the crowd swells now and then (near misses, goals)
    double _roarUntil; float _roarGain;
    // music: slow chords
    static readonly float[][] Chords = { new[] { 261.6f, 329.6f, 392.0f }, new[] { 220.0f, 261.6f, 329.6f }, new[] { 174.6f, 220.0f, 261.6f }, new[] { 196.0f, 246.9f, 293.7f } };
    double _lastSpend, _listenTimer;

    public override void _Ready()
    {
        I = this;
        _player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = Rate, BufferLength = 0.2f }, VolumeDb = -6 };
        AddChild(_player);
        _player.Play();
        _pb = _player.GetStreamPlayback() as AudioStreamGeneratorPlayback;
    }

    public static void Play(string kind) => I?.Add(kind);

    void Add(string kind)
    {
        if (Volume <= 0) return;
        double len = kind switch { "click" => 0.05, "build" => 0.45, "demolish" => 0.7, "zone" => 0.25, "whistle" => 0.9, _ => 0.2 };
        _shots.Add(new Shot { Kind = kind, Len = len, Gain = 1 });
        if (_shots.Count > 8) _shots.RemoveAt(0);
    }

    /// <summary>Volume steps: full, half, quiet, off.</summary>
    public string CycleVolume()
    {
        Volume = Volume > 0.7f ? 0.45f : Volume > 0.3f ? 0.2f : Volume > 0.05f ? 0 : 0.8f;
        return Volume == 0 ? "Sound off" : $"Sound {Volume * 100:F0}%";
    }

    public override void _Process(double delta)
    {
        if (City == null || _pb == null) return;
        _listenTimer -= delta;
        if (_listenTimer <= 0) { _listenTimer = 0.25; Listen(); }
        int n = _pb.GetFramesAvailable();
        if (n <= 0) return;
        var buf = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float s = Sample();
            buf[i] = new Vector2(s, s);
        }
        _pb.PushBuffer(buf);
    }

    /// <summary>What the camera can hear right now.</summary>
    void Listen()
    {
        var c = City;
        var target = new SV2(Cam.Target.X, Cam.Target.Z);
        float zoom = Cam.OrthoSize;
        float near = Mathf.Clamp(1.4f - zoom / 500f, 0.15f, 1);     // zoomed out: the town is a distant murmur
        float radius = Mathf.Max(80, zoom * 0.8f);
        int cars = 0; float siren = 0;
        foreach (var v in c.Traffic.Vehicles)
        {
            if (!v.Alive) continue;
            c.Traffic.Pose(v, out var p, out _, out _);
            float d = SV2.Distance(p, target);
            if (d < radius) cars++;
            if (v.Blue && d < radius * 1.5f) siren = Mathf.Max(siren, 1 - d / (radius * 1.5f));
        }
        var w = c.Weather;
        bool fast = c.Settings.FastForward;
        _gTraffic = Mathf.Clamp(cars / 60f, 0, 1) * near * 0.5f;
        _gWind = (0.05f + 0.12f * c.Utilities.Wind + (w.Today is Sky.Rain or Sky.Snow ? 0.08f : 0)) * (0.6f + 0.4f * (1 - near));
        _gRain = w.RainNow * 0.55f;
        _gSiren = siren * near * 0.22f;
        double hour = c.Clock.TimeOfDay / 3600.0;
        _gBirds = !w.Wet && hour > 4.5 && hour < 10 && w.Season is Season.Spring or Season.Summer ? near * 0.12f : hour > 5 && hour < 19 && !w.Wet ? near * 0.04f : 0;
        // the football crowd, loud when the camera is by the ground
        float crowd = 0;
        var f = c.Football;
        if (f.Ground is { } g)
        {
            int day = c.Clock.Day;
            foreach (var fx in f.Fixtures)
                if (fx.Day == day && fx.Home == f.Us && hour >= fx.Hour - 0.5 && hour <= fx.Hour + 1.9)
                {
                    float d = SV2.Distance(g.Centre, target);
                    crowd = Mathf.Clamp(f.ExpectedCrowd(fx) / 4000f, 0.25f, 1) * Mathf.Clamp(1 - d / (radius * 2.5f), 0, 1);
                }
        }
        foreach (var e in c.Events.Calendar)
            if (e.State == EventState.On && e.Venue >= 0)
            {
                float d = SV2.Distance(c.Zones.Buildings[e.Venue].Centre, target);
                crowd = Mathf.Max(crowd, Mathf.Clamp(e.Attended / 3000f, 0.15f, 0.8f) * Mathf.Clamp(1 - d / (radius * 2f), 0, 1));
            }
        _gCrowd = crowd * 0.45f;
        // building: money leaving for roads and buildings
        double spend = c.Council.Current.RoadBuilding + c.Council.Current.ServiceBuilding;
        if (spend > _lastSpend + 1) Add("build");
        _lastSpend = spend;
        if (fast) _gTraffic *= 0.5f;
    }

    float Noise() => (float)(_rnd.NextDouble() * 2 - 1);

    float Sample()
    {
        const float dt = 1f / Rate;
        _t += dt;
        const float ease = 0.0004f;
        _traffic += (_gTraffic - _traffic) * ease; _wind += (_gWind - _wind) * ease; _rain += (_gRain - _rain) * ease;
        _crowd += (_gCrowd - _crowd) * ease; _siren += (_gSiren - _siren) * ease; _birds += (_gBirds - _birds) * ease;
        float wn = Noise();
        // traffic: brown noise, a low rumble
        _brown = Mathf.Clamp(_brown + wn * 0.04f, -1, 1) * 0.998f;
        _lp1 += (_brown - _lp1) * 0.08f;
        float s = _lp1 * _traffic * 1.6f;
        // wind: very low noise that gusts
        _windLp += (Noise() - _windLp) * 0.012f;
        s += _windLp * _wind * (0.7f + 0.3f * Mathf.Sin((float)_t * 0.31f) * Mathf.Sin((float)_t * 0.17f)) * 2.2f;
        // rain: soft hiss
        _rainLp += (wn - _rainLp) * 0.45f;
        s += _rainLp * _rain * 0.35f;
        // crowd: band-passed murmur with roars
        _bp1 += (wn - _bp1) * 0.12f; _bp2 += (_bp1 - _bp2) * 0.12f;
        float band = _bp1 - _bp2;
        if (_crowd > 0.02f && _t > _roarUntil && _rnd.NextDouble() < 0.00002) { _roarUntil = _t + 2.5; _roarGain = 0; }
        _roarGain = _t < _roarUntil ? Mathf.Min(1, _roarGain + 0.0002f) : Mathf.Max(0, _roarGain - 0.00004f);
        s += band * _crowd * (1.6f + 3.5f * _roarGain);
        // sirens: two tones, alternating every half second
        if (_siren > 0.005f)
        {
            float fq = ((int)(_t * 2) % 2 == 0) ? 950 : 700;
            s += Mathf.Sin((float)(_t * fq * Mathf.Tau)) * _siren * 0.6f;
        }
        // birds
        if (_birds > 0.005f)
        {
            if (_chirpStart < 0 && _t > _nextChirp) { _chirpStart = _t; _chirpLen = 0.05 + _rnd.NextDouble() * 0.08; _chirpF = 2600 + (float)_rnd.NextDouble() * 1800; }
            if (_chirpStart >= 0)
            {
                double a = (_t - _chirpStart) / _chirpLen;
                if (a > 1) { _chirpStart = -1; _nextChirp = _t + (_rnd.NextDouble() < 0.6 ? 0.06 : 0.4 + _rnd.NextDouble() * 2.5); }
                else s += Mathf.Sin((float)((_t - _chirpStart) * (_chirpF + a * 900) * Mathf.Tau)) * Mathf.Sin((float)(a * Mathf.Pi)) * _birds * 0.9f;
            }
        }
        // music: a slow, quiet chord every four seconds
        if (Music)
        {
            int ch = (int)(_t / 4) % Chords.Length;
            float env = 0.5f - 0.5f * Mathf.Cos((float)((_t % 4) / 4 * Mathf.Tau));
            float m = 0;
            foreach (var hz in Chords[ch]) m += Mathf.Sin((float)(_t * hz * Mathf.Tau)) + 0.3f * Mathf.Sin((float)(_t * hz * 2 * Mathf.Tau));
            s += m * env * 0.012f;
        }
        // one-shots
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var sh = _shots[i];
            sh.Age += dt;
            if (sh.Age > sh.Len) { _shots.RemoveAt(i); continue; }
            float a = (float)(sh.Age / sh.Len), env = 1 - a;
            s += sh.Kind switch
            {
                "click" => Mathf.Sin((float)(sh.Age * 1400 * Mathf.Tau)) * env * 0.25f,
                "build" => (Mathf.Sin((float)(sh.Age * (90 - 40 * a) * Mathf.Tau)) * 0.7f + wn * 0.25f * env) * env * env * 0.8f,
                "demolish" => (wn * 0.7f + Mathf.Sin((float)(sh.Age * 55 * Mathf.Tau)) * 0.4f) * env * 0.7f,
                "zone" => Mathf.Sin((float)(sh.Age * (500 + 400 * a) * Mathf.Tau)) * env * 0.18f,
                "whistle" => Mathf.Sin((float)(sh.Age * (2800 + 120 * Mathf.Sin((float)sh.Age * 60)) * Mathf.Tau)) * (a < 0.85f ? 1 : env * 6) * 0.15f,
                _ => 0,
            };
        }
        return Mathf.Clamp(s * Volume, -1, 1);
    }
}
