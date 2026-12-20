using Godot;
using Millbrook;
using Millbrook.Leisure;
using Sky = Millbrook.Leisure.Sky;

namespace MillbrookGame.Render;

/// <summary>
/// The weather on screen: rain and snow falling round wherever the camera looks, and how grey, misty, snowy
/// and autumnal the light and the land are. Main reads Overcast and Fog when it sets the sun and the sky.
/// </summary>
public partial class WeatherView : Node3D
{
    City _city;
    IsoCamera _cam;
    CpuParticles3D _rain, _snow;
    /// <summary>0 clear .. 1 heavy cloud; eases towards the weather so it never jumps.</summary>
    public float Overcast, Fog, Rain, Snow, SnowCover, Autumn, Winter;
    /// <summary>For screenshots: show the season as if it were this day of the year.</summary>
    public int? DayOfYear;
    /// <summary>Jump straight to the weather instead of easing (screenshots).</summary>
    public bool Snap;

    public void Setup(City city, IsoCamera cam)
    {
        _city = city; _cam = cam;
        if (_rain != null) return;
        var rainMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.85f, 0.9f, 1f, 0.7f), CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _rain = new CpuParticles3D
        {
            Amount = 2800, Lifetime = 0.9f, Emitting = false, LocalCoords = false, Preprocess = 1,
            Mesh = new BoxMesh { Size = new Vector3(0.12f, 2.6f, 0.12f), Material = rainMat },
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, Gravity = new Vector3(-3, -60, 1),
            InitialVelocityMin = 18, InitialVelocityMax = 24, Direction = new Vector3(0, -1, 0), Spread = 3,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_rain);
        var snowMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 1, 1, 0.95f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        _snow = new CpuParticles3D
        {
            Amount = 2800, Lifetime = 7f, Emitting = false, LocalCoords = false, Preprocess = 7,
            Mesh = new SphereMesh { Radius = 0.22f, Height = 0.44f, RadialSegments = 4, Rings = 2, Material = snowMat },
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, Gravity = new Vector3(0.6f, -3.2f, 0.3f),
            InitialVelocityMin = 0.2f, InitialVelocityMax = 1.2f, Direction = new Vector3(0, -1, 0), Spread = 70,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_snow);
    }

    /// <summary>Changing the amount restarts the particles, so it only steps between a few levels.</summary>
    static void SetAmount(CpuParticles3D p, float ratio)
    {
        int level = Mathf.Clamp(Mathf.RoundToInt(ratio * 4), 1, 4);
        int amount = 700 * level;
        if (p.Amount != amount) p.Amount = amount;
    }

    public void Refresh(double delta)
    {
        var w = _city.Weather;
        float k = Snap ? 1 : 1 - Mathf.Exp(-(float)delta * 1.5f);
        float overcast = w.Today switch { Sky.Sunny or Sky.Heatwave => 0, Sky.Cloudy => 0.45f, Sky.Showers => 0.55f, Sky.Fog => 0.6f, _ => 0.85f };
        if (w.RainNow > 0) overcast = Mathf.Max(overcast, 0.6f + 0.3f * w.RainNow);
        Overcast = Mathf.Lerp(Overcast, overcast, k);
        Fog = Mathf.Lerp(Fog, w.FogNow, k);
        Rain = Mathf.Lerp(Rain, w.RainNow, k * 2);
        Snow = Mathf.Lerp(Snow, w.Snowing ? 1 : 0, k);
        SnowCover = Mathf.Lerp(SnowCover, Mathf.Clamp(w.SnowCover, 0, 1), Snap ? 1 : k * 0.5f);
        // leaves turn from late September, fall by December; the land is dull until March
        float doy = DayOfYear ?? _city.Clock.Date.DayOfYear;
        Autumn = Mathf.Clamp(1 - Mathf.Abs(doy - 300) / 45f, 0, 1);
        Winter = Mathf.Clamp(1 - Mathf.Min(Mathf.Abs(doy - 15), Mathf.Abs(doy - 380)) / 60f, 0, 1);

        // the falling weather follows the camera and covers what it can see
        float size = Mathf.Clamp(_cam.OrthoSize, 30, 420);
        var at = _cam.Target + new Vector3(0, 40, 0);
        foreach (var p in new[] { _rain, _snow })
        {
            p.Position = at;
            p.EmissionBoxExtents = new Vector3(size * 0.9f, 4, size * 0.9f);
        }
        float density = Mathf.Clamp(260f / size, 0.25f, 1);   // fewer, so the far zooms don't turn to static
        _rain.Emitting = Rain > 0.08f && size < 400;
        SetAmount(_rain, Rain * density);
        _snow.Emitting = Snow > 0.2f && size < 400;
        SetAmount(_snow, Snow * density);
        _snow.Position = _cam.Target + new Vector3(0, 22, 0);
    }
}
