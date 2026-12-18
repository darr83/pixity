using Godot;
using Millbrook;
using Millbrook.Services;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Render;

public enum OverlayMode { None, Power, Water, Bins, Health, Schools, Happiness, Crime, FireCover, Transit, Parking }

/// <summary>Colours every lot by one measure (green good, amber so-so, red bad), refreshed every couple of seconds.</summary>
public partial class DataOverlay : MeshInstance3D
{
    City _city;
    public OverlayMode Mode = OverlayMode.None;
    OverlayMode _drawn = (OverlayMode)255;
    double _timer;

    public static readonly (OverlayMode mode, string name, string legend)[] Modes =
    {
        (OverlayMode.None, "Off", ""),
        (OverlayMode.Power, "Power", "Green: powered · red: in a power cut or out of reach of a substation"),
        (OverlayMode.Water, "Water", "Green: on the mains · red: dry taps (no pumping station or out of range)"),
        (OverlayMode.Bins, "Bins", "Red: rubbish piling up — build a waste depot or raise its budget"),
        (OverlayMode.Health, "Health", "How healthy the people living there are"),
        (OverlayMode.Schools, "Schools", "Share of children with a school place, weighted by how good the school is"),
        (OverlayMode.Happiness, "Happiness", "How happy residents are: health, work, services, safety and loss"),
        (OverlayMode.Crime, "Police", "Police cover: distance to a staffed police station"),
        (OverlayMode.FireCover, "Fire cover", "Expected time for a fire engine to arrive"),
        (OverlayMode.Transit, "Bus & tram", "Homes within 400 m of a stop with a running line (green), 800 m (amber), none (red)"),
        (OverlayMode.Parking, "Parking", "How full each workplace's car park is: red means drivers circle or use a car park"),
    };

    public void Setup(City city)
    {
        _city = city;
        MaterialOverride ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        CastShadow = ShadowCastingSetting.Off;
        _drawn = (OverlayMode)255;
    }

    List<SV2> _served = new();

    public void Refresh(double delta)
    {
        _timer -= delta;
        if (Mode == _drawn && _timer > 0) return;
        _timer = 2;
        _drawn = Mode;
        if (Mode == OverlayMode.Transit)
        {
            var tr = _city.Transit;
            _served = tr.Stops.Where(s => s.Alive && s.Kind != Millbrook.Transport.StopKind.TaxiRank && tr.Lines.Any(l => l.Alive && l.Ok && l.Stops.Contains(s.Id))).Select(s => s.Pos).ToList();
        }
        var mb = new MeshBuilder();
        if (Mode != OverlayMode.None)
        {
            var zm = _city.Zones;
            foreach (var b in zm.Buildings)
            {
                if (!b.Alive || b.State != BuildState.Built) continue;
                float? v = Value(b);
                if (v == null) continue;
                var col = Ramp(v.Value);
                var lot = zm.Lots[b.Lot];
                var q = lot.Corners;
                // solid palette colours: the pixel post-process would muddy anything see-through
                mb.GroundQuad(q[0], q[1], q[2], q[3], lot.Ground + 0.4f, col.Darkened(0.25f));
                var si = StyleInfo.Get(b.Style);
                float top = lot.Ground + Math.Max(Math.Max(1, b.Floors) * 3.4f, si.Floors * si.FloorHeight) + 3.8f;
                mb.Prism(b.Footprint, lot.Ground + 0.4f, top, col, col.Darkened(0.15f), col);
            }
        }
        Mesh = mb.Commit(Mesh as ArrayMesh);
    }

    static readonly Color[] Steps = { Pal.Bus, Pal.Flame, Pal.Mustard, Pal.Hivis, Pal.Zone };

    /// <summary>Five steps from red (bad) to green (good), all palette colours.</summary>
    public static Color Ramp(float v) => Steps[Math.Clamp((int)(Mathf.Clamp(v, 0, 1) * 5), 0, 4)];

    float? Value(Building b)
    {
        var c = _city;
        switch (Mode)
        {
            case OverlayMode.Power: return b.Powered ? 1 : 0;
            case OverlayMode.Water: return b.Watered ? 1 : 0;
            case OverlayMode.Bins: return b.Homes > 0 ? 1 - b.Waste / 24f : null;
            case OverlayMode.Health:
            case OverlayMode.Happiness:
            case OverlayMode.Schools:
            {
                if (b.Homes == 0 || b.Households.Count == 0) return null;
                float sum = 0; int n = 0;
                foreach (var hid in b.Households)
                    foreach (var m in c.Pop.Households[hid].Members)
                    {
                        var p = c.Pop.Persons[m];
                        if (!p.Alive) continue;
                        if (Mode == OverlayMode.Health) { sum += p.Health / 100f; n++; }
                        else if (Mode == OverlayMode.Happiness) { sum += p.Happiness / 100f; n++; }
                        else if (Education.StageFor(p.Age) is { } st && (st != ServiceType.College || p.School >= 0))
                        {
                            n++;
                            if (p.School >= 0) sum += Math.Min(1, 0.4f + 0.6f * c.Services.Quality(c.Zones.Buildings[p.School]));
                        }
                    }
                return n == 0 ? null : (Mode == OverlayMode.Health ? (sum / n - 0.4f) / 0.5f : sum / n);
            }
            case OverlayMode.Crime: return c.Emergency.PoliceCover(b.Centre);
            case OverlayMode.Transit:
            {
                if (b.Homes == 0) return null;
                float best = float.MaxValue;
                foreach (var sp in _served) best = Math.Min(best, SV2.DistanceSquared(sp, b.Centre));
                best = MathF.Sqrt(best);
                return best <= 400 ? 1 : best <= 800 ? 0.5f : 0;
            }
            case OverlayMode.Parking:
            {
                if (b.Homes > 0 || b.Jobs == 0 && !Millbrook.Transport.Parking.IsCarPark(b)) return null;
                int spaces = c.Parking.Spaces(b);
                return spaces <= 0 ? null : 1 - c.Parking.Used(b) / (float)spaces;
            }
            case OverlayMode.FireCover:
            {
                float best = 99;
                foreach (var s in c.Services.Built(ServiceType.FireStation))
                    best = Math.Min(best, SV2.Distance(s.Centre, b.Centre) * 1.35f / 13f / 60f + 1.5f);
                return 1 - (best - 3) / 9f; // 3 min = green, 12 min = red
            }
        }
        return null;
    }
}
