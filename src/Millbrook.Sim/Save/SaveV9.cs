namespace Millbrook.Save;

/// <summary>
/// Version 9 of the save file: town milestones and their growth grants, and how much of this month's
/// money has already been paid on account. Older saves have neither: they settle up at month end as before.
/// </summary>
static class SaveV9
{
    public static void Write(City c, BinaryWriter w)
    {
        w.Write(c.Milestones.Active); w.Write(c.Milestones.Reached);
        w.Write(c.Council.PaidOnAccount);
        var months = c.Council.History.Append(c.Council.Current).ToList();
        w.Write(months.Count);
        foreach (var m in months) w.Write(m.GrowthGrants);
    }

    public static void Read(City c, BinaryReader r)
    {
        c.Milestones.Active = c.Council.NewTownSupport = r.ReadBoolean(); c.Milestones.Reached = r.ReadInt32();
        c.Council.PaidOnAccount = r.ReadDouble();
        var months = c.Council.History.Append(c.Council.Current).ToList();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) { double v = r.ReadDouble(); if (i < months.Count) months[i].GrowthGrants = v; }
    }
}
