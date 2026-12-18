using Millbrook.Services;

namespace Millbrook.Tests;

/// <summary>Plain-text summaries of the services, for the report mode and the gate tests.</summary>
public static class Report
{
    public static string Line(City c)
    {
        var y = c.Pop.History.Count > 0 ? c.Pop.History[^1] : c.Pop.Today;
        var u = c.Utilities; var h = c.Health; var e = c.Emergency;
        return $"{c.Clock.Format()} pop {c.Pop.Count} | births {y.Births} deaths {y.Deaths} | school {y.SchoolArrived}/{y.SchoolExpected} runs {y.SchoolRuns} unplaced {c.Education.Unplaced} | " +
               $"sick {h.Sick} GP visits {y.DoctorVisits} wait {h.AvgGpWaitDays:F1}d list {h.OnWaitingLists} inHosp {h.InHospital} | " +
               $"fires {e.Fires} crimes {e.Crimes}/{e.CrimesSolved} 999 {e.MedicalCalls} | power {u.PowerDemandKw / 1000:F1}/{u.PowerSupplyKw / 1000:F1}MW off {u.Unpowered} water off {u.Unwatered} | " +
               $"bins {u.BinRounds} | funerals waiting {c.DeathCare.Waiting} | happy {c.Life.AvgHappiness:F0} | £{c.Council.Funds:N0} | work {y.WorkArrived}/{y.WorkExpected}";
    }

    public static string Full(City c)
    {
        var e = c.Emergency; var h = c.Health; var d = c.DeathCare; var ed = c.Education;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Response times: fire {e.AvgResponseMin(IncidentType.Fire):F1} min, police {e.AvgResponseMin(IncidentType.Crime):F1}, ambulance {e.AvgResponseMin(IncidentType.Medical):F1}");
        sb.AppendLine($"Fires {e.Fires} (lost {e.BuildingsLost}), crimes {e.Crimes} solved {e.CrimesSolved}, 999 medical {e.MedicalCalls} deaths {e.MedicalDeaths}");
        sb.AppendLine($"Births in hospital {h.BirthsInHospital}, at home {h.HomeBirths}; GP visits {h.GpVisitsTotal}; admissions {h.AdmissionsTotal}");
        sb.AppendLine($"Burials {d.Burials}, cremations {d.Cremations}, out of town {d.OutOfTown}, waiting {d.Waiting}");
        sb.AppendLine($"GCSEs {ed.GcsesAwarded}, A-levels {ed.ALevelsAwarded}, to uni {ed.ToUniversity}, degrees {ed.DegreesAwarded}; retired {c.Life.Retirements}, left home {c.Life.LeftHome}, couples {c.Life.CouplesFormed}");
        foreach (var st in c.Services.States.Values.OrderBy(s => s.Type))
        {
            var b = c.Zones.Buildings[st.Building];
            sb.AppendLine($"  {c.Describe(b),-40} staff {b.Workers.Count}/{b.Jobs} pupils {st.Pupils.Count} patients {st.Patients.Count} queue {st.Queue.Count} out {st.UnitsOut} served {st.Served} plots {st.Plots} {st.Rating} resp {st.AvgResponseMin:F1}");
        }
        var m = c.Council.History.Count > 0 ? c.Council.History[^1] : c.Council.Current;
        sb.AppendLine($"Last month: income £{m.Income:N0} (tax {m.CouncilTax:N0}, rents {m.SocialRents:N0}, grants {m.Grants:N0}, bills {m.UtilityBills:N0}), spending £{m.Spending:N0} (services {m.ServiceUpkeep.Sum():N0})");
        return sb.ToString();
    }
}
