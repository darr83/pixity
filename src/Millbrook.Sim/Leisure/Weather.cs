using Millbrook.Core;

namespace Millbrook.Leisure;

public enum Season : byte { Spring, Summer, Autumn, Winter }
public enum Sky : byte { Sunny, Cloudy, Showers, Rain, Fog, Snow, Heatwave }

/// <summary>
/// Seasons and the day's weather. Each morning the sky is rolled from what usually follows
/// yesterday's weather at this time of year (a Pennine valley: plenty of rain, the odd heatwave,
/// snow in winter). Weather changes how people travel (rain and snow put them off walking and
/// cycling), how fast traffic moves, how many turn up to outdoor events and how visitors feel.
/// It has its own random numbers so the rest of the town plays out the same with or without it.
/// </summary>
public sealed class Weather
{
    readonly City _c;
    public readonly Rng Rng;
    public Sky Today = Sky.Cloudy;
    public float TempC = 9;
    /// <summary>Rain falling right now, 0..1 (showers come and go through the day).</summary>
    public float RainNow;
    /// <summary>Fog thickness right now, 0..1 (thickest at dawn).</summary>
    public float FogNow;
    /// <summary>Snow lying on the ground, 0..1. Builds up on snowy days and melts in the thaw.</summary>
    public float SnowCover;
    public int Day = -1;
    /// <summary>For tests: when set, every day has this sky.</summary>
    public Sky? Force;
    public readonly int[] DaysOf = new int[7];

    public Weather(City c) { _c = c; Rng = new Rng(c.Settings.Seed ^ 0x57EA7E5ul); }

    public static Season SeasonOf(DateTime d) => d.Month switch
    {
        3 or 4 or 5 => Season.Spring, 6 or 7 or 8 => Season.Summer, 9 or 10 or 11 => Season.Autumn, _ => Season.Winter,
    };
    public Season Season => SeasonOf(_c.Clock.Date);

    /// <summary>How far through the year, 0..1 from 1 January.</summary>
    public float YearPhase => (_c.Clock.Date.DayOfYear - 1) / 365f;

    // chance of each sky by season, before yesterday's weather is taken into account
    static readonly float[][] Base =
    {
        //            Sunny Cloudy Showers Rain  Fog   Snow  Heat
        new float[] { 0.26f, 0.30f, 0.22f, 0.15f, 0.06f, 0.01f, 0.00f }, // spring
        new float[] { 0.40f, 0.24f, 0.16f, 0.10f, 0.02f, 0.00f, 0.08f }, // summer
        new float[] { 0.18f, 0.30f, 0.20f, 0.20f, 0.12f, 0.00f, 0.00f }, // autumn
        new float[] { 0.14f, 0.32f, 0.12f, 0.18f, 0.12f, 0.12f, 0.00f }, // winter
    };
    static readonly float[] MeanTemp = { 11, 18, 12, 4 };

    /// <summary>06:00 style daily roll (called at midnight).</summary>
    public void Daily(int day)
    {
        Day = day;
        var date = GameClock.Epoch.AddDays(day);
        var season = SeasonOf(date);
        if (Force is Sky f) Today = f;
        else
        {
            var w = (float[])Base[(int)season].Clone();
            // weather comes in spells: yesterday's sky is likely again
            w[(int)Today] += Today is Sky.Heatwave or Sky.Snow ? 0.45f : 0.3f;
            if (season != Season.Winter) w[(int)Sky.Snow] = 0;
            if (season != Season.Summer) w[(int)Sky.Heatwave] = 0;
            float total = w.Sum(), r = Rng.NextFloat() * total;
            int i = 0;
            for (; i < w.Length - 1; i++) { r -= w[i]; if (r <= 0) break; }
            Today = (Sky)i;
        }
        float mean = MeanTemp[(int)season];
        TempC = Today switch
        {
            Sky.Heatwave => Rng.Range(26f, 31f),
            Sky.Snow => Rng.Range(-4f, 1.5f),
            Sky.Sunny => mean + Rng.Range(1f, 5f),
            Sky.Rain or Sky.Showers => mean + Rng.Range(-3f, 1f),
            _ => mean + Rng.Range(-2f, 2f),
        };
        if (season == Season.Winter && Today != Sky.Snow && Rng.Chance(0.2)) TempC = Math.Min(TempC, Rng.Range(-3f, 2f));
        DaysOf[(int)Today]++;
        if (Today == Sky.Snow) SnowCover = Math.Min(1, SnowCover + 0.45f);
        else SnowCover = Math.Max(0, SnowCover - (TempC > 4 ? 0.5f : TempC > 1 ? 0.25f : 0.05f));
        Hourly(_c.Clock.HourOfDay);
    }

    /// <summary>Showers come and go; fog lifts by mid-morning.</summary>
    public void Hourly(int hour)
    {
        RainNow = Today switch
        {
            Sky.Rain => Rng.Range(0.6f, 1f),
            Sky.Showers => Rng.Chance(0.4) ? Rng.Range(0.4f, 0.8f) : 0,
            _ => 0,
        };
        FogNow = Today == Sky.Fog ? Math.Clamp(1.2f - Math.Max(0, hour - 6) * 0.18f, 0.15f, 1) : 0;
        if (Today == Sky.Fog && (hour < 5 || hour > 20)) FogNow = 0.8f;
    }

    /// <summary>How much cloud is over the sun, 0..1.</summary>
    public float CloudCover => Today switch { Sky.Sunny or Sky.Heatwave => 0f, Sky.Showers => 0.55f, Sky.Cloudy => 0.6f, _ => 0.95f };

    public bool Wet => Today is Sky.Rain or Sky.Showers || RainNow > 0.2f;
    public bool Snowing => Today == Sky.Snow;

    /// <summary>Extra discomfort for walking or cycling, as a multiplier on its cost (1 = none).</summary>
    public double WalkFactor => Today switch
    {
        Sky.Rain => 1.7, Sky.Showers => 1.25, Sky.Snow => 1.9, Sky.Heatwave => 1.15, _ => 1.0,
    };

    public double CycleFactor => Today switch
    {
        Sky.Rain => 2.2, Sky.Showers => 1.4, Sky.Snow => 3.5, Sky.Fog => 1.2, _ => 1.0,
    };

    /// <summary>How fast drivers dare go (1 = normal).</summary>
    public float TrafficFactor => Today switch
    {
        Sky.Snow => 0.72f, Sky.Rain => 0.9f, Sky.Fog => 0.82f, _ => 1f,
    };

    /// <summary>Share of the expected crowd who still come to an outdoor event.</summary>
    public float OutdoorTurnout => Today switch
    {
        Sky.Sunny => 1.1f, Sky.Heatwave => 1.0f, Sky.Cloudy => 0.95f, Sky.Fog => 0.85f, Sky.Showers => 0.75f, Sky.Rain => 0.55f, Sky.Snow => 0.45f, _ => 1f,
    };

    /// <summary>A small nudge to everyone's mood.</summary>
    public float Mood => Today switch
    {
        Sky.Sunny => 2f, Sky.Heatwave => 0.5f, Sky.Rain => -1.5f, Sky.Fog => -0.5f, Sky.Snow => 0.5f, _ => 0f,
    };

    public static string Name(Sky s) => s switch
    {
        Sky.Sunny => "Sunny", Sky.Cloudy => "Cloudy", Sky.Showers => "Showers", Sky.Rain => "Rain", Sky.Fog => "Fog", Sky.Snow => "Snow", Sky.Heatwave => "Heatwave", _ => "",
    };

    public static string Name(Season s) => s.ToString();

    public string Describe() => $"{Name(Today)}, {TempC:F0}°C";

    internal void Write(BinaryWriter w)
    {
        w.Write(Rng.State); w.Write((byte)Today); w.Write(TempC); w.Write(SnowCover); w.Write(Day);
        foreach (var d in DaysOf) w.Write(d);
    }

    internal void Read(BinaryReader r)
    {
        Rng.State = r.ReadUInt64(); Today = (Sky)r.ReadByte(); TempC = r.ReadSingle(); SnowCover = r.ReadSingle(); Day = r.ReadInt32();
        for (int i = 0; i < DaysOf.Length; i++) DaysOf[i] = r.ReadInt32();
        Hourly(_c.Clock.HourOfDay);
    }
}
