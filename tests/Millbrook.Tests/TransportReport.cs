using Millbrook.Transport;

namespace Millbrook.Tests;

public static class TransportReport
{
    public static string Line(City c)
    {
        var t = c.Pop.Today;
        var tr = c.Transit;
        int buses = tr.Vehicles.Count(v => v.Traffic >= 0);
        string states = string.Join(",", tr.Vehicles.GroupBy(v => v.State).Select(g => $"{g.Key}:{g.Count()}"));
        int waiting = tr.Stops.Sum(s => s.Waiting.Count);
        int riding = tr.Riders.Values.Count(r => r.Vehicle >= 0);
        return $"{c.Clock.Format()} cars {c.Traffic.Active} peds {c.Travel.Peds.Active} | car {t.CarTrips} walk {t.WalkTrips} cycle {t.CycleTrips} bus {t.BusTrips} tram {t.TramTrips} taxi {t.TaxiTrips} lift {t.LiftTrips} | " +
               $"transit on road {buses} [{states}] carparks {c.Parking.TotalUsedInCarParks} cp {c.Parking.CarParkToday} street {c.Parking.OnStreetToday} nCP {c.Parking.CarParks.Count} waiting {waiting} riding {riding} boarded {tr.BoardingsToday} gaveUp {tr.GaveUpToday} | cabs free {c.Taxis.FreeCabs}/{c.Taxis.Licensed} jobs {c.Taxis.JobsToday} noCab {c.Taxis.NoCabToday} | work {t.WorkArrived}/{t.WorkExpected} late {t.WorkLate} failed {t.CarFailed}";
    }

    public static string Full(City c)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var l in c.Transit.Lines.Where(l => l.Alive))
            sb.AppendLine($"  {l.Name,-3} {l.Mode,-4} {l.Stops.Count} stops, {l.Allocated} vehicles, runs {l.RunsToday}, boardings {l.BoardingsToday}, punctual {l.Punctuality:P0} (avg late {(l.LateCount > 0 ? l.LateSum / l.LateCount / 60 : 0):F1} min), load {l.AvgLoad:P0}, fares £{l.FaresMonth:N0} cost £{l.CostMonth:N0} {(l.Ok ? "" : l.Problem)}");
        foreach (var s in c.Transit.Stops.Where(s => s.Alive)) sb.Append($"{s.Name}:{s.BoardedTotal} ");
        sb.AppendLine();
        sb.AppendLine($"  parking: car parks used {c.Parking.TotalUsedInCarParks}, taxis takings £{c.Taxis.TakingsToday:N0}, plans {c.Transit.Planner.Plans}, walk routes {c.Travel.WalkRoutes}");
        return sb.ToString();
    }
}
