using System.Numerics;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>
/// Land value per 64 m square, worked out monthly from access to jobs, schools, GPs, police cover,
/// public transport, water and views, minus noise, industry, pollution and crime. 1 = city average.
/// It sets rents, house prices, council tax bands, business rents, and how soon empty lots get built on.
/// </summary>
public sealed class LandValue
{
    readonly City _c;
    public const float CellSize = 64;
    public readonly int N;
    public readonly float[] Value;
    public readonly float[] Jobs, Services, Transit, Scenery, Nuisance, Crime; // the parts, for the overlay and tooltips
    public int Version;

    public LandValue(City c)
    {
        _c = c;
        N = (int)MathF.Ceiling(c.Terrain.Size / CellSize);
        Value = new float[N * N]; Array.Fill(Value, 1);
        Jobs = new float[N * N]; Services = new float[N * N]; Transit = new float[N * N];
        Scenery = new float[N * N]; Nuisance = new float[N * N]; Crime = new float[N * N];
    }

    Vector2 CentreOf(int i) => new((i % N + 0.5f) * CellSize, (i / N + 0.5f) * CellSize);

    public float At(Vector2 p)
    {
        float fx = p.X / CellSize - 0.5f, fy = p.Y / CellSize - 0.5f;
        int x0 = Math.Clamp((int)MathF.Floor(fx), 0, N - 1), y0 = Math.Clamp((int)MathF.Floor(fy), 0, N - 1);
        int x1 = Math.Min(N - 1, x0 + 1), y1 = Math.Min(N - 1, y0 + 1);
        float tx = Math.Clamp(fx - x0, 0, 1), ty = Math.Clamp(fy - y0, 0, 1);
        float a = Value[y0 * N + x0] * (1 - tx) + Value[y0 * N + x1] * tx;
        float b = Value[y1 * N + x0] * (1 - tx) + Value[y1 * N + x1] * tx;
        return a * (1 - ty) + b * ty;
    }

    public void Recalculate()
    {
        var zm = _c.Zones;
        int n2 = N * N;
        // jobs within reach (a smooth sum over the grid)
        var jobsCell = new float[n2];
        foreach (var b in zm.Buildings)
        {
            if (!b.Alive || b.Jobs == 0 || b.State != BuildState.Built) continue;
            jobsCell[Idx(b.Centre)] += b.Jobs;
        }
        var nonZero = new List<int>();
        for (int i = 0; i < n2; i++) if (jobsCell[i] > 0) nonZero.Add(i);
        float maxJ = 1;
        for (int i = 0; i < n2; i++)
        {
            var p = CentreOf(i);
            float j = 0;
            foreach (var k in nonZero) j += jobsCell[k] * MathF.Exp(-Vector2.Distance(p, CentreOf(k)) / 1100f);
            Jobs[i] = j; maxJ = MathF.Max(maxJ, j);
        }
        for (int i = 0; i < n2; i++) Jobs[i] = MathF.Sqrt(Jobs[i] / maxJ);

        Array.Clear(Services); Array.Clear(Transit); Array.Clear(Scenery); Array.Clear(Nuisance);
        var sv = _c.Services;
        var schools = _c.Education.Schools(ServiceType.PrimarySchool).Concat(_c.Education.Schools(ServiceType.SecondarySchool)).ToList();
        var gps = sv.Built(ServiceType.GpSurgery).ToList();
        var nasty = zm.Buildings.Where(b => b.Alive && b.State == BuildState.Built &&
            (b.Style is Style.Factory or Style.Warehouse || b.IsService && b.Service is ServiceType.GasPowerStation or ServiceType.SewageWorks or ServiceType.WasteDepot or ServiceType.Prison)).ToList();
        var terrain = _c.Terrain;
        var crimes = _c.Justice.CrimeGrid(N, CellSize);
        var homesCell = new float[n2];
        foreach (var b in zm.Buildings) if (b.Alive && b.Homes > 0) homesCell[Idx(b.Centre)] += b.Homes;
        bool transit = _c.Transit.Planner.HasService;

        for (int i = 0; i < n2; i++)
        {
            var p = CentreOf(i);
            float s = 0;
            foreach (var sc in schools)
                if (Vector2.DistanceSquared(sc.Centre, p) < 1000 * 1000) { s += 0.07f * Math.Clamp(sv.State(sc).Score > 0 ? sv.State(sc).Score : 0.9f, 0.5f, 1.2f); break; }
            foreach (var g in gps) if (Vector2.DistanceSquared(g.Centre, p) < 1000 * 1000) { s += 0.05f; break; }
            s += 0.06f * _c.Emergency.PoliceCover(p);
            Services[i] = s;
            if (transit && _c.Transit.Covered(p, 400)) Transit[i] = 0.07f;
            float h = terrain.HeightAt(p) - terrain.WaterLevel;
            float sce = Math.Clamp(h * 0.004f, 0, 0.08f);
            if (h > 0.5f)
                for (int a = 0; a < 8; a++)
                {
                    var q = p + 110 * new Vector2(MathF.Cos(a * MathF.PI / 4), MathF.Sin(a * MathF.PI / 4));
                    if (terrain.IsWater(q)) { sce += 0.1f; break; }
                }
            Scenery[i] = sce;
            float nu = 0;
            foreach (var b in nasty)
            {
                float d = Vector2.Distance(b.Centre, p);
                bool heavy = b.IsService;
                float r = heavy ? 420 : 220;
                if (d < r) nu = MathF.Max(nu, (heavy ? 0.16f : 0.11f) * (1 - d / r));
            }
            foreach (var id in _c.Roads.QueryPoint(p, 60))
            {
                var sg = _c.Roads.Segments[id];
                if (sg.Type is RoadType.ARoad or RoadType.DualCarriageway or RoadType.Avenue) { nu += 0.05f; break; }
            }
            Nuisance[i] = nu;
            float homes = MathF.Max(8, homesCell[i]);
            Crime[i] = Math.Clamp(crimes[i] / homes * 0.6f, 0, 0.2f);
        }
        // combine, then scale so the average home is 1
        double sum = 0; int cnt = 0;
        for (int i = 0; i < n2; i++)
        {
            Value[i] = MathF.Pow((0.75f + 0.25f * Jobs[i]) * MathF.Max(0.3f, 1 + 2 * Services[i] + 1.5f * Transit[i] + 1.5f * Scenery[i] - 2 * Nuisance[i] - 1.5f * Crime[i]), 2f);
            if (homesCell[i] > 0) { sum += Value[i] * homesCell[i]; cnt += (int)homesCell[i]; }
        }
        float mean = cnt > 0 ? (float)(sum / cnt) : 1;
        for (int i = 0; i < n2; i++) Value[i] = Math.Clamp(Value[i] / mean, 0.4f, 2.2f);
        foreach (var b in zm.Buildings) if (b.Alive) b.LandValue = At(b.Centre);
        Version++;
    }

    int Idx(Vector2 p) => Math.Clamp((int)(p.Y / CellSize), 0, N - 1) * N + Math.Clamp((int)(p.X / CellSize), 0, N - 1);
}
