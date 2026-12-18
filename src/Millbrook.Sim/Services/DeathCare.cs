using Millbrook.People;
using Millbrook.Zoning;

namespace Millbrook.Services;

public enum DeathStage : byte { AwaitingCollection, Collecting, AtFuneralDirector, FuneralBooked, Done }

public sealed class DeathRecord
{
    public int Id;
    public int Person;
    public int Place;           // building where they died
    public int Day;
    public string Cause;
    public DeathStage Stage;
    public int FuneralDirector = -1;
    public int Venue = -1;
    public bool Burial;
    public double FuneralTime;
    public string Result = "";
}

/// <summary>
/// When someone dies: a funeral director's private ambulance collects them, a funeral is booked
/// 7–12 days later, family travel to it, and they are buried in a cemetery plot or cremated.
/// Missing services mean delays and upset families.
/// </summary>
public sealed class DeathCare
{
    readonly City _c;
    public readonly List<DeathRecord> Records = new();
    int _next = 1;
    public int Burials, Cremations, OutOfTown;
    public const int TimerFuneral = 20, TimerContractor = 21;

    public DeathCare(City c)
    {
        _c = c;
        c.Services.TripArrived += OnTrip;
        c.Services.Timer += OnTimer;
    }

    public int Waiting => Records.Count(r => r.Stage != DeathStage.Done);

    /// <summary>Someone has died at 'place'.</summary>
    public void Die(Person p, int place, string cause)
    {
        if (!p.Alive) return;
        int day = _c.Clock.Day;
        p.Log(day, $"Died aged {p.Age} ({cause})");
        _c.OnPersonLeaves(p);
        _c.Pop.MarkDead(p);
        p.Location = place;
        var hh = _c.Pop.Households[p.Household];
        foreach (var m in hh.Members)
        {
            var o = _c.Pop.Persons[m];
            if (!o.Alive) continue;
            o.GriefDays = 30;
            o.Log(day, $"{p.Name} died");
        }
        var rec = new DeathRecord { Id = _next++, Person = p.Id, Place = place, Day = day, Cause = cause };
        Records.Add(rec);
        if (Records.Count > 400) Records.RemoveAll(r => r.Stage == DeathStage.Done && r.Day < day - 60);
        Collect(rec);
    }

    void Collect(DeathRecord r)
    {
        var place = _c.Zones.Buildings[r.Place];
        var fd = _c.Services.Nearest(ServiceType.FuneralDirector, place.Centre, b => _c.Services.UnitsAvailable(b) > 0);
        if (fd == null)
        {
            // no funeral director in town: an out-of-town contractor comes after a few days
            r.Stage = DeathStage.Collecting;
            _c.Services.After(4 * 86400, TimerContractor, r.Id);
            return;
        }
        r.FuneralDirector = fd.Id;
        r.Stage = DeathStage.Collecting;
        _c.Services.State(fd).UnitsOut++;
        _c.Services.Send(fd, place, 4, false, t => { t.Death = r.Id; t.Stage = 0; });
    }

    void OnTrip(ServiceTrip t, bool ok)
    {
        if (t.Death < 0) return;
        var r = Records.FirstOrDefault(x => x.Id == t.Death);
        var fd = _c.Zones.Buildings[t.Base];
        switch (t.Stage)
        {
            case 0: // collected: back to the funeral director
                t.Stage = 1;
                _c.Services.Continue(t, _c.Zones.Buildings[t.To], fd, false);
                break;
            case 1: // at the funeral director: book the funeral
                _c.Services.State(fd).UnitsOut = Math.Max(0, _c.Services.State(fd).UnitsOut - 1);
                if (r != null) Book(r);
                break;
            case 2: // hearse at the cemetery or crematorium
                if (r != null) Lay(r);
                t.Stage = 3;
                _c.Services.Continue(t, _c.Zones.Buildings[t.To], fd, false);
                break;
            case 3:
                _c.Services.State(fd).UnitsOut = Math.Max(0, _c.Services.State(fd).UnitsOut - 1);
                break;
        }
    }

    void Book(DeathRecord r)
    {
        r.Stage = DeathStage.FuneralBooked;
        int days = _c.Rng.Range(7, 13);
        r.FuneralTime = (_c.Clock.Day + days) * 86400.0 + 11 * 3600;
        _c.Services.At(r.FuneralTime - 1800, TimerFuneral, r.Id);
        var p = _c.Pop.Persons[r.Person];
        // the family pays if they can; otherwise the council does
        var hh = _c.Pop.Households[p.Household];
        if (hh.Savings >= 3800) hh.Savings -= 3800;
        else { _c.Council.Funds -= 1800; _c.Council.Current.Funerals += 1800; }
    }

    void OnTimer(int kind, int a, int b)
    {
        var r = Records.FirstOrDefault(x => x.Id == a);
        if (r == null) return;
        if (kind == TimerContractor) { Book(r); return; }
        if (kind != TimerFuneral) return;
        var p = _c.Pop.Persons[r.Person];
        var place = _c.Zones.Buildings[r.Place].Centre;
        var cem = _c.Services.Nearest(ServiceType.Cemetery, place, x => _c.Services.State(x).Plots < ServiceInfo.Get(ServiceType.Cemetery).Capacity);
        var crem = _c.Services.Nearest(ServiceType.Crematorium, place);
        r.Burial = cem != null && (crem == null || _c.Rng.Chance(0.4));
        var venue = r.Burial ? cem : crem;
        if (venue == null)
        {
            OutOfTown++;
            r.Stage = DeathStage.Done; r.Result = "Funeral held out of town";
            p.Log(_c.Clock.Day, "Funeral held out of town");
            foreach (var m in _c.Pop.Households[p.Household].Members) { var o = _c.Pop.Persons[m]; if (o.Alive) o.GriefDays = Math.Max(o.GriefDays, 20); }
            return;
        }
        r.Venue = venue.Id;
        // the hearse leaves the funeral director (or comes from out of town)
        var fd = r.FuneralDirector >= 0 ? _c.Zones.Buildings[r.FuneralDirector] : null;
        if (fd != null && fd.Alive)
        {
            _c.Services.State(fd).UnitsOut++;
            _c.Services.Send(fd, venue, 4, false, t => { t.Death = r.Id; t.Stage = 2; });
        }
        else Lay(r);
        // mourners: the family travel to the funeral and home again afterwards
        foreach (var m in _c.Pop.Households[p.Household].Members)
        {
            var o = _c.Pop.Persons[m];
            if (!o.Alive || !o.Available || o.Age < 8) continue;
            _c.Pop.GoTo(o.Id, venue.Id, Purpose.Funeral, r.FuneralTime - 1500);
            _c.Pop.GoTo(o.Id, _c.Pop.Households[o.Household].Home, Purpose.Home, r.FuneralTime + 5400);
        }
    }

    void Lay(DeathRecord r)
    {
        if (r.Stage == DeathStage.Done) return;
        var p = _c.Pop.Persons[r.Person];
        var venue = _c.Zones.Buildings[r.Venue];
        var st = _c.Services.State(venue);
        st.Served++;
        if (r.Burial) { st.Plots++; Burials++; r.Result = $"Buried at {_c.Describe(venue)}"; }
        else { st.UsedToday++; Cremations++; r.Result = $"Cremated at {_c.Describe(venue)}"; }
        r.Stage = DeathStage.Done;
        p.Log(_c.Clock.Day, r.Result);
    }

    public void AfterLoad() => Records.Clear();

    /// <summary>After loading: someone who had died but not yet been laid to rest is collected again.</summary>
    public void Restart(Person p)
    {
        var place = p.Location >= 0 && _c.Zones.Buildings[p.Location].Alive ? p.Location : _c.Pop.Households[p.Household].Home;
        if (place < 0) return;
        var rec = new DeathRecord { Id = _next++, Person = p.Id, Place = place, Day = p.DeathDay, Cause = "" };
        Records.Add(rec);
        Collect(rec);
    }
}
