using System.Numerics;
using Millbrook.People;
using Millbrook.Zoning;

namespace Millbrook.Services;

public enum Condition : byte { None, Minor, Serious, Chronic, Emergency }

/// <summary>
/// Health and the health service: daily health, illness, GP registration and appointments,
/// hospital waiting lists and wards, maternity, care homes and mortality.
/// Every appointment and admission is a real trip.
/// </summary>
public sealed class Health
{
    readonly City _c;
    public int Sick, OnWaitingLists, InHospital;
    public double AvgGpWaitDays;
    public int GpVisitsTotal, AdmissionsTotal, BirthsInHospital, HomeBirths;
    readonly Dictionary<int, int> _queuedDay = new(); // person -> day they asked for a GP appointment

    public Health(City c)
    {
        _c = c;
        c.Pop.Arrived += OnArrived;
    }

    // ---------------------------------------------------------------- daily

    public void Daily(int day)
    {
        var pop = _c.Pop;
        var rng = _c.Rng;
        var date = Core.GameClock.Epoch.AddDays(day);
        float season = date.Month is 11 or 12 or 1 or 2 or 3 ? 1.8f : 1f;
        Sick = 0;
        var toDie = new List<(Person, int)>();

        foreach (var p in pop.Persons.ToList())
        {
            if (!p.Alive || p.AwayUntil >= 0) continue;
            var hh = pop.Households[p.Household];
            var home = hh.Home >= 0 ? _c.Zones.Buildings[hh.Home] : null;

            // slow drift toward what this person's life supports
            float target = 93 - Math.Max(0, p.Age - 35) * 0.55f;
            target += p.Gp >= 0 ? 2 : -3;
            if (p.IsWorkingAge && p.Job < 0 && p.School < 0) target -= 3;
            if (home != null && !home.Watered) target -= 8;
            if (home != null && !home.Powered) target -= 3;
            if (home != null && home.Waste > 20) target -= 2;
            if (p.GriefDays > 0) target -= 4;
            if (_c.Utilities.RiverPolluted) target -= 1.5f;
            target += _c.Sport.HealthBonus(p, day);
            p.Health += (target - p.Health) * 0.015f;
            if (p.GriefDays > 0) p.GriefDays--;
            if (p.CrimeVictimDays > 0) p.CrimeVictimDays--;

            // conditions
            switch (p.Condition)
            {
                case Condition.Minor:
                    if (--p.ConditionDays <= 0) Recover(p);
                    break;
                case Condition.Serious:
                    if (p.Hospital < 0) { p.Health -= 0.35f; p.ConditionDays++; if (!p.GpQueued && !p.WaitingList) BookGp(p); }
                    // without a GP or hospital people eventually turn up at A&E themselves
                    if (p.Hospital < 0 && !p.WaitingList && p.ConditionDays > 12 && rng.Chance(0.1)) Refer(p, selfReferral: true);
                    break;
                case Condition.Chronic:
                    p.ConditionDays++;
                    if (p.ConditionDays > 30) { p.Health -= 0.12f; if (!p.GpQueued) BookGp(p); }
                    break;
            }
            if (p.Condition != Condition.None && p.Condition != Condition.Chronic) Sick++;

            // new illness
            if (p.Condition == Condition.None)
            {
                float frail = 1 + (70 - p.Health) / 50f;
                if (rng.Chance(0.0016 * season * Math.Max(0.3f, frail)))
                {
                    p.Condition = Condition.Minor; p.ConditionDays = rng.Range(3, 9);
                    if (rng.Chance(0.25)) BookGp(p);
                }
                else if (rng.Chance(0.00012 * (1 + p.Age / 25.0) * Math.Max(0.5f, frail)))
                {
                    p.Condition = Condition.Serious; p.ConditionDays = 0;
                    p.Log(day, "Fell seriously ill");
                    BookGp(p);
                }
                else if (p.Age > 55 && rng.Chance(0.00008 * (p.Age - 50) / 10.0))
                {
                    p.Condition = Condition.Chronic; p.ConditionDays = 0;
                    p.Log(day, "Diagnosed with a long-term condition");
                }
                else if (rng.Chance(0.000012 * Math.Pow(1 + p.Age / 18.0, 2) * Math.Max(0.6f, frail)))
                {
                    // a 999 call: the emergency service takes over
                    _c.Emergency.ReportMedical(p, home);
                }
            }

            // pregnancy and birth
            if (p.PregnantDue >= 0 && day >= p.PregnantDue && p.Activity != Activity.Hospital && p.Activity != Activity.Travelling) GoIntoLabour(p, day);
            else if (p.PregnantDue < 0 && p.Female && p.Age >= 18 && p.Age <= 44 && p.Condition == Condition.None && HasPartner(p) &&
                     rng.Chance(0.085 / 365 * (p.ArrivedDay >= 0 ? 270 : 1) * (hh.Members.Count(m => pop.Persons[m].Alive && pop.Persons[m].IsChild) >= 3 ? 0.2 : 1)))
            {
                p.PregnantDue = day + (p.ArrivedDay >= 0 ? 1 + rng.Next(269) : 270); // newcomers may already be expecting
                p.Log(day, "Expecting a baby");
            }
            if (p.ArrivedDay >= 0) p.ArrivedDay = -2;

            // care homes for frail older people
            if (p.Age >= 80 && p.Health < 35 && p.Activity != Activity.CareHome && p.Activity != Activity.Hospital && rng.Chance(0.02)) MoveToCareHome(p);

            // mortality (Gompertz curve, worse when unwell)
            double q = 0.0005 * Math.Exp(0.09 * (p.Age - 30));
            q *= Math.Clamp(1 + (65 - p.Health) / 25.0, 0.5, 4);
            if (p.Condition == Condition.Serious && p.Hospital < 0 && p.ConditionDays > 60) q += 0.05;
            if (rng.Chance(Math.Min(0.5, q / 365))) toDie.Add((p, p.Location >= 0 ? p.Location : hh.Home));
        }
        foreach (var (p, place) in toDie) _c.DeathCare.Die(p, place, "natural causes");

        Registration();
        GpDay(day);
        HospitalDay(day);
        OnWaitingLists = _c.Services.States.Values.Where(s => s.Type == ServiceType.Hospital).Sum(s => s.Queue.Count);
        InHospital = pop.Persons.Count(p => p.Alive && p.Activity == Activity.Hospital);
    }

    bool HasPartner(Person p)
    {
        var hh = _c.Pop.Households[p.Household];
        foreach (var m in hh.Members)
        {
            var o = _c.Pop.Persons[m];
            if (o.Id != p.Id && o.Alive && o.IsAdult && o.Female != p.Female && Math.Abs(o.Age - p.Age) < 15) return true;
        }
        return false;
    }

    void Recover(Person p)
    {
        p.Condition = Condition.None; p.ConditionDays = 0;
        p.Health = Math.Min(100, p.Health + 3);
    }

    // ---------------------------------------------------------------- GP

    void Registration()
    {
        var sv = _c.Services;
        var gps = sv.Built(ServiceType.GpSurgery).ToList();
        foreach (var g in gps) sv.State(g).Patients.Clear();
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive || p.Gp < 0) continue;
            var b = _c.Zones.Buildings[p.Gp];
            if (!b.Alive || b.Service != ServiceType.GpSurgery) { p.Gp = -1; continue; }
            sv.State(b).Patients.Add(p.Id);
        }
        if (gps.Count == 0) return;
        foreach (var p in _c.Pop.Persons)
        {
            if (!p.Alive || p.Gp >= 0 || p.AwayUntil >= 0) continue;
            var home = _c.Zones.Buildings[_c.Pop.Households[p.Household].Home].Centre;
            Building best = null; float bd = float.MaxValue;
            foreach (var g in gps)
            {
                var st = sv.State(g);
                if (st.Patients.Count >= ServiceInfo.Get(ServiceType.GpSurgery).Capacity * Math.Min(1.2f, 0.3f + sv.Staffing(g))) continue;
                float d = Vector2.Distance(home, g.Centre);
                if (d < bd) { bd = d; best = g; }
            }
            if (best == null) continue;
            p.Gp = best.Id;
            sv.State(best).Patients.Add(p.Id);
        }
    }

    void BookGp(Person p)
    {
        if (p.Gp < 0 || p.GpQueued) return;
        var st = _c.Services.State(_c.Zones.Buildings[p.Gp]);
        st.Queue.Add(p.Id);
        p.GpQueued = true;
        _queuedDay[p.Id] = _c.Clock.Day;
    }

    void GpDay(int day)
    {
        var dow = Core.GameClock.Epoch.AddDays(day).DayOfWeek;
        if (dow is DayOfWeek.Saturday or DayOfWeek.Sunday) return;
        double waitSum = 0; int waitN = 0;
        foreach (var g in _c.Services.Built(ServiceType.GpSurgery))
        {
            var st = _c.Services.State(g);
            int slots = (int)(90 * _c.Services.Quality(g));
            st.UsedToday = 0;
            int i = 0;
            while (st.UsedToday < slots && i < st.Queue.Count)
            {
                var p = _c.Pop.Persons[st.Queue[i]];
                if (!p.Alive || p.Gp != g.Id) { st.Queue.RemoveAt(i); continue; }
                if (!p.Available) { i++; continue; }
                st.Queue.RemoveAt(i);
                // appointment slot between 08:30 and 17:30
                double t = day * 86400.0 + (8.5 + 9.0 * st.UsedToday / Math.Max(1, slots)) * 3600;
                _c.Pop.GoTo(p.Id, g.Id, Purpose.Doctor, t - 900);
                _c.Pop.GoTo(p.Id, _c.Pop.Households[p.Household].Home, Purpose.Home, t + 1800);
                st.UsedToday++;
                if (_queuedDay.Remove(p.Id, out int asked)) { waitSum += day - asked; waitN++; }
            }
        }
        AvgGpWaitDays = waitN > 0 ? AvgGpWaitDays * 0.7 + 0.3 * waitSum / waitN : AvgGpWaitDays;
    }

    void OnArrived(Person p, Trip trip)
    {
        var b = _c.Zones.Buildings[trip.To];
        if (trip.Purpose == Purpose.Doctor && b.Service == ServiceType.GpSurgery)
        {
            p.GpQueued = false;
            GpVisitsTotal++;
            _c.Pop.Today.DoctorVisits++;
            _c.Services.State(b).Served++;
            switch (p.Condition)
            {
                case Condition.Minor: p.ConditionDays = Math.Min(p.ConditionDays, 1); break;
                case Condition.Chronic: p.ConditionDays = 0; p.Health = Math.Min(100, p.Health + 4); break;
                case Condition.Serious: Refer(p, false); break;
            }
            p.Log(_c.Clock.Day, p.Condition == Condition.Serious ? $"Saw the GP at {_c.Describe(b)} and was referred to hospital" : $"Saw the GP at {_c.Describe(b)}");
        }
        else if (trip.Purpose == Purpose.Hospital && b.Service == ServiceType.Hospital)
        {
            Admit(p, b, p.PregnantDue >= 0 ? 2 : _c.Rng.Range(2, 7), "planned");
        }
    }

    // ---------------------------------------------------------------- hospital

    void Refer(Person p, bool selfReferral)
    {
        var home = _c.Zones.Buildings[_c.Pop.Households[p.Household].Home].Centre;
        var h = _c.Services.Nearest(ServiceType.Hospital, home);
        if (h == null) return;
        if (p.WaitingList) return;
        p.WaitingList = true;
        var st = _c.Services.State(h);
        if (selfReferral) st.Queue.Insert(0, p.Id); else st.Queue.Add(p.Id);
    }

    public int FreeBeds(Building h)
    {
        var st = _c.Services.State(h);
        int beds = (int)(ServiceInfo.Get(ServiceType.Hospital).Capacity * Math.Min(1.15f, _c.Services.Quality(h)));
        return beds - st.Patients.Count;
    }

    void HospitalDay(int day)
    {
        var pop = _c.Pop;
        foreach (var h in _c.Services.Built(ServiceType.Hospital))
        {
            var st = _c.Services.State(h);
            // discharges
            foreach (var pid in st.Patients.ToList())
            {
                var p = pop.Persons[pid];
                if (!p.Alive || p.Hospital != h.Id) { st.Patients.Remove(pid); continue; }
                if (p.DischargeDay > day) continue;
                Discharge(p, h, day);
            }
            // planned admissions from the waiting list, keeping some beds for emergencies
            int free = FreeBeds(h) - (int)(ServiceInfo.Get(ServiceType.Hospital).Capacity * 0.12f);
            int i = 0;
            while (free > 0 && i < st.Queue.Count)
            {
                var p = pop.Persons[st.Queue[i]];
                if (!p.Alive || p.Condition != Condition.Serious) { st.Queue.RemoveAt(i); p.WaitingList = false; continue; }
                if (!p.Available || p.Location < 0) { i++; continue; }
                st.Queue.RemoveAt(i);
                pop.GoTo(p.Id, h.Id, Purpose.Hospital, day * 86400.0 + _c.Rng.Range(9f, 14f) * 3600);
                free--;
            }
        }
    }

    public void Admit(Person p, Building h, int days, string why)
    {
        var st = _c.Services.State(h);
        p.Hospital = h.Id; p.Location = h.Id; p.Activity = Activity.Hospital; p.WaitingList = false;
        p.DischargeDay = _c.Clock.Day + Math.Max(1, days);
        st.Patients.Add(p.Id);
        st.Served++;
        AdmissionsTotal++;
        if (p.PregnantDue >= 0 && _c.Clock.Day >= p.PregnantDue) { GiveBirth(p, h.Id); return; }
        p.Log(_c.Clock.Day, $"Admitted to {_c.Describe(h)} ({why})");
    }

    void Discharge(Person p, Building h, int day)
    {
        var st = _c.Services.State(h);
        st.Patients.Remove(p.Id);
        p.Hospital = -1;
        if (p.Condition is Condition.Serious or Condition.Emergency)
        {
            if (_c.Rng.Chance(0.9)) { Recover(p); p.Health = Math.Max(p.Health, 60); p.Log(day, "Treated and sent home"); }
            else { p.Condition = Condition.Serious; Refer(p, false); p.Log(day, "Sent home; needs more treatment"); }
        }
        var home = _c.Pop.Households[p.Household].Home;
        p.Activity = Activity.Home; // will travel home
        _c.Pop.GoTo(p.Id, home, Purpose.Home, _c.Clock.Seconds + _c.Rng.Range(600, 7200));
        // babies go home with their mothers
        foreach (var m in _c.Pop.Households[p.Household].Members)
        {
            var k = _c.Pop.Persons[m];
            if (k.Alive && k.Hospital < 0 && k.Activity == Activity.Hospital && k.Location == h.Id) { k.Location = home; k.Activity = Activity.Home; }
        }
    }

    // ---------------------------------------------------------------- maternity

    void GoIntoLabour(Person p, int day)
    {
        var home = _c.Zones.Buildings[_c.Pop.Households[p.Household].Home];
        var h = _c.Services.Nearest(ServiceType.Hospital, home.Centre);
        if (h != null && p.Location >= 0)
        {
            _c.Pop.GoTo(p.Id, h.Id, Purpose.Hospital, _c.Clock.Seconds + _c.Rng.Range(60, 3600));
            p.PregnantDue = day; // admitted on arrival; birth happens there
        }
        else GiveBirth(p, home.Id);
    }

    void GiveBirth(Person mother, int place)
    {
        var hh = _c.Pop.Households[mother.Household];
        var baby = _c.Pop.AddBaby(hh, mother, place);
        mother.PregnantDue = -1;
        var b = _c.Zones.Buildings[place];
        bool hospital = b.Service == ServiceType.Hospital;
        if (hospital) { BirthsInHospital++; _c.Services.State(b).Births++; baby.Activity = Activity.Hospital; mother.DischargeDay = _c.Clock.Day + 2; }
        else { HomeBirths++; baby.Location = hh.Home; }
        baby.Log(_c.Clock.Day, hospital ? $"Born at {_c.Describe(b)}" : "Born at home");
        mother.Log(_c.Clock.Day, $"Gave birth to {baby.Name}");
        _c.Services.State(b);
        BabyBorn?.Invoke(baby);
    }

    public event Action<Person> BabyBorn;

    // ---------------------------------------------------------------- care homes

    void MoveToCareHome(Person p)
    {
        var home = _c.Zones.Buildings[_c.Pop.Households[p.Household].Home].Centre;
        var ch = _c.Services.Nearest(ServiceType.CareHome, home, b => _c.Services.State(b).Patients.Count < ServiceInfo.Get(ServiceType.CareHome).Capacity);
        if (ch == null) return;
        if (p.Job >= 0) _c.Pop.Fire(p);
        p.Activity = Activity.CareHome; p.Location = ch.Id;
        _c.Services.State(ch).Patients.Add(p.Id);
        p.Log(_c.Clock.Day, $"Moved into {_c.Describe(ch)}");
    }

    /// <summary>Clears a person out of every health service (they died or left the city).</summary>
    public void Forget(Person p)
    {
        foreach (var st in _c.Services.States.Values)
        {
            st.Patients.Remove(p.Id);
            st.Queue.Remove(p.Id);
        }
        p.Hospital = -1; p.GpQueued = false; p.WaitingList = false;
        _queuedDay.Remove(p.Id);
    }
}
