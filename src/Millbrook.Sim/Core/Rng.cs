namespace Millbrook.Core;

/// <summary>Small, fast, seedable random number generator (xorshift64*). Same seed = same game.</summary>
public sealed class Rng
{
    public ulong State;

    public Rng(ulong seed) { State = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }

    public ulong NextU64()
    {
        ulong x = State;
        x ^= x >> 12; x ^= x << 25; x ^= x >> 27;
        State = x;
        return x * 0x2545F4914F6CDD1DUL;
    }

    public float NextFloat() => (NextU64() >> 40) * (1f / (1 << 24));
    public double NextDouble() => (NextU64() >> 11) * (1.0 / (1UL << 53));
    public int Next(int n) => n <= 0 ? 0 : (int)(NextU64() % (ulong)n);
    public int Range(int lo, int hiExclusive) => lo + Next(hiExclusive - lo);
    public float Range(float lo, float hi) => lo + (hi - lo) * NextFloat();
    public bool Chance(double p) => NextDouble() < p;
    public T Pick<T>(IReadOnlyList<T> list) => list[Next(list.Count)];

    /// <summary>Normal distribution (Box–Muller).</summary>
    public float Gaussian(float mean, float sd)
    {
        double u1 = 1.0 - NextDouble(), u2 = NextDouble();
        return mean + sd * (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
    }

    public static uint HashOf(int a) => Hash(a, 77, 13);

    /// <summary>Stable hash for per-object seeds (lots, buildings) so details survive save/load.</summary>
    public static uint Hash(int a, int b = 0, int c = 0)
    {
        unchecked
        {
            uint h = 2166136261;
            h = (h ^ (uint)a) * 16777619; h = (h ^ (uint)b) * 16777619; h = (h ^ (uint)c) * 16777619;
            h ^= h >> 15; h *= 0x2C1B3C6D; h ^= h >> 12;
            return h;
        }
    }
}
