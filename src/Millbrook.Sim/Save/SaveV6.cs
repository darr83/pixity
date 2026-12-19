namespace Millbrook.Save;

/// <summary>
/// Version 6 of the save file: Phase 6 (weather and seasons, sport and clubs, Millbrook Town FC,
/// the events calendar, tourism, the Gazette and the tutorial), plus each person's last game or
/// day out and the new lines in the council's monthly accounts.
/// </summary>
static class SaveV6
{
    public static void Write(City c, BinaryWriter w)
    {
        c.Weather.Write(w);
        c.Sport.Write(w);
        c.Football.Write(w);
        c.Events.Write(w);
        c.Tourism.Write(w);
        c.Gazette.Write(w);
        c.Tutorial.Write(w);
        var pop = c.Pop.Persons;
        w.Write(pop.Count);
        foreach (var p in pop) { w.Write(p.LastSport); w.Write(p.SportVisits); w.Write(p.LastOuting); }
        var months = c.Council.History.Append(c.Council.Current).ToList();
        w.Write(months.Count);
        foreach (var m in months) { w.Write(m.LeisureIncome); w.Write(m.EventIncome); w.Write(m.EventCosts); w.Write(m.TourismIncome); w.Write(m.CentralCosts); }
        w.Write(c.Council.AutoBalance);
    }

    public static void Read(City c, BinaryReader r)
    {
        c.Weather.Read(r);
        c.Sport.Read(r);
        c.Football.Read(r);
        c.Events.Read(r);
        c.Tourism.Read(r);
        c.Gazette.Read(r);
        c.Tutorial.Read(r);
        var pop = c.Pop.Persons;
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int ls = r.ReadInt32(); byte sv = r.ReadByte(); int lo = r.ReadInt32();
            if (i < pop.Count) { pop[i].LastSport = ls; pop[i].SportVisits = sv; pop[i].LastOuting = lo; }
        }
        var months = c.Council.History.Append(c.Council.Current).ToList();
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            double a = r.ReadDouble(), b = r.ReadDouble(), d = r.ReadDouble(), e = r.ReadDouble(), g = r.ReadDouble();
            if (i < months.Count) { months[i].LeisureIncome = a; months[i].EventIncome = b; months[i].EventCosts = d; months[i].TourismIncome = e; months[i].CentralCosts = g; }
        }
        c.Council.AutoBalance = r.ReadBoolean();
    }
}
