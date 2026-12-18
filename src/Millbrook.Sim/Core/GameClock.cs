namespace Millbrook.Core;

/// <summary>
/// Game time. Traffic physics runs in real seconds of game time, so a car at 30 mph
/// really covers 13.4 m per game second. Speed settings are time-lapse multipliers.
/// </summary>
public sealed class GameClock
{
    public static readonly DateTime Epoch = new(2031, 3, 10, 0, 0, 0); // a Monday
    public double Seconds; // since epoch

    public GameClock(double startSeconds = 6 * 3600) { Seconds = startSeconds; }

    public int Day => (int)(Seconds / 86400);
    public double TimeOfDay => Seconds - Day * 86400.0;
    public int Minute => (int)(Seconds / 60);
    public int HourOfDay => (int)(TimeOfDay / 3600);
    public DateTime Date => Epoch.AddSeconds(Seconds);
    public DayOfWeek DayOfWeek => Date.DayOfWeek;
    public bool IsWeekend => DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    public static double At(int day, double hour) => day * 86400.0 + hour * 3600.0;

    public string Format() => Date.ToString("ddd d MMM yyyy  HH:mm");
}
