using System.Numerics;
using Millbrook.People;
using Millbrook.Zoning;

namespace Millbrook.Services;

public enum IncidentType : byte { Fire, Crime, Medical }

public sealed class Incident
{
    public int Id;
    public IncidentType Type;
    public int Building;
    public int Patient = -1;
    public double Time;
    public double Arrived = -1;
    public bool Done;
    public string Outcome = "Waiting for a crew";
    public int Responder = -1; // station
    public bool Lost;
}

/// <summary>
/// 999 calls. Each incident gets the nearest free fire engine, police car or ambulance, which drives
/// there through live traffic with blue lights. How fast it arrives decides the outcome.
/// </summary>
public sealed class Emergency
{
    readonly City _c;
    public readonly List<Incident> Active = new();
    public readonly List<Incident> Log = new();     // recent, newest last
    int _next = 1;
    public int Fires, BuildingsLost, Crimes, CrimesSolved, MedicalCalls, MedicalDeaths;
    readonly double[] _respSum = new double[3]; readonly int[] _respN = new int[3];

    public const int TimerIncident = 10, TimerScene = 11, TimerFireTick = 12, TimerRetry = 13;

    public Emergency(City c)
    {
        _c = c;
        c.Services.TripArrived += OnTrip;
        c.Services.Timer += OnTimer;
    }

    /// <summary>Response-time totals, for saving.</summary>
    public double[] ResponseTotals { get => _respSum.Concat(_respN.Select(n => (double)n)).ToArray(); set { for (int i = 0; i < 3; i++) { _respSum[i] = value[i]; _respN[i] = (int)value[3 + i]; } } }
    public double AvgResponseMin(IncidentType t) => _respN[(int)t] > 0 ? _respSum[(int)t] / _respN[(int)t] / 60 : 0;

    static ServiceType StationFor(IncidentType t) => t switch { IncidentType.Fire => ServiceType.FireStation, IncidentType.Crime => ServiceType.PoliceStation, _ => ServiceType.AmbulanceStation };
    static byte KindFor(IncidentType t) => t switch { IncidentType.Fire => 1, IncidentType.Crime => 2, _ => 3 };

    // ---------------------------------------------------------------- what happens today

    /// <summary>Rolls today's fires and crimes and spreads them over the day.</summary>
    public void Daily(int day)
    {
        var rng = _c.Rng;
        double start = day * 86400.0;
        foreach (var b in _c.Zones.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built || b.Damage > 0) continue;
            double pFire = b.Style is Style.Factory or Style.Warehouse ? 0.00015 : b.IsService ? 0.00001 : 0.00003;
            if (!b.Powered) pFire *= 0.5;
            if (rng.Chance(pFire)) _c.Services.At(start + rng.Range(0f, 86400f), TimerIncident, (int)IncidentType.Fire, b.Id);
        }
        foreach (var hh in _c.Pop.Households)
        {
            if (!hh.Alive || hh.Home < 0) continue;
            int jobless = 0;
            foreach (var m in hh.Members) { var p = _c.Pop.Persons[m]; if (p.Alive && p.IsWorkingAge && p.Job < 0 && p.School < 0) jobless++; }
            var home = _c.Zones.Buildings[hh.Home];
            double p0 = 0.00028 * (1 + 2.0 * jobless) * (1 - 0.55 * PoliceCover(home.Centre));
            if (rng.Chance(p0)) _c.Services.At(start + rng.Range(0f, 86400f), TimerIncident, (int)IncidentType.Crime, hh.Home);
        }
        if (Log.Count > 300) Log.RemoveRange(0, Log.Count - 300);
    }

    /// <summary>0..1: how well police cover a spot (nearest station within ~1.5 km).</summary>
    public float PoliceCover(Vector2 p)
    {
        float best = 0;
        foreach (var s in _c.Services.Built(ServiceType.PoliceStation))
            best = MathF.Max(best, Math.Clamp(1.6f - Vector2.Distance(s.Centre, p) / 1500f, 0, 1) * _c.Services.Quality(s));
        return Math.Min(1, best);
    }

    public void ReportMedical(Person p, Building home)
    {
        var at = p.Location >= 0 ? _c.Zones.Buildings[p.Location] : home;
        if (at == null || p.Activity == Activity.Hospital) return;
        p.Condition = Condition.Emergency;
        p.Log(_c.Clock.Day, "Taken ill suddenly – 999 call");
        Start(IncidentType.Medical, at.Id, p.Id);
    }

    void OnTimer(int kind, int a, int b)
    {
        switch (kind)
        {
            case TimerIncident: Start((IncidentType)a, b, -1); break;
            case TimerScene: SceneDone(a); break;
            case TimerFireTick: FireTick(a); break;
            case TimerRetry: Dispatch(Active.FirstOrDefault(i => i.Id == a)); break;
        }
    }

    /// <summary>Raises an incident now (used by scenarios and the automated test).</summary>
    public Incident Raise(IncidentType type, int building)
    {
        if (type != IncidentType.Medical) return Start(type, building, -1);
        // a 999 call needs a patient: someone who lives there
        var b = _c.Zones.Buildings[building];
        foreach (var hid in b.Households)
            foreach (var m in _c.Pop.Households[hid].Members)
            {
                var p = _c.Pop.Persons[m];
                if (!p.Alive || !p.Available) continue;
                p.Condition = Condition.Emergency;
                p.Log(_c.Clock.Day, "Taken ill suddenly – 999 call");
                return Start(type, building, p.Id);
            }
        return null;
    }

    Incident Start(IncidentType type, int building, int patient)
    {
        var b = _c.Zones.Buildings[building];
        if (!b.Alive) return null;
        var inc = new Incident { Id = _next++, Type = type, Building = building, Patient = patient, Time = _c.Clock.Seconds };
        Active.Add(inc); Log.Add(inc);
        switch (type)
        {
            case IncidentType.Fire:
                Fires++;
                b.Damage = 0.01f;
                _c.News($"Fire reported at {_c.Describe(b)}");
                _c.Services.After(60, TimerFireTick, inc.Id);
                break;
            case IncidentType.Crime: Crimes++; break;
            case IncidentType.Medical: MedicalCalls++; break;
        }
        Dispatch(inc);
        return inc;
    }

    void Dispatch(Incident inc)
    {
        if (inc == null || inc.Done) return;
        var target = _c.Zones.Buildings[inc.Building];
        Building best = null; double bt = double.MaxValue;
        foreach (var st in _c.Services.Built(StationFor(inc.Type)))
        {
            if (_c.Services.UnitsAvailable(st) <= 0) continue;
            var r = _c.Router.Route(st.Seg, st.CentreS, target.Seg, target.CentreS, out double t);
            if (r == null) t = Vector2.Distance(st.Centre, target.Centre) / 8;
            if (t < bt) { bt = t; best = st; }
        }
        if (best == null)
        {
            // nobody free (or no station at all): try again in a minute
            if (_c.Services.Built(StationFor(inc.Type)).Any()) _c.Services.After(60, TimerRetry, inc.Id);
            else NoService(inc);
            return;
        }
        _c.Services.State(best).UnitsOut++;
        _c.Services.State(best).Incidents++;
        inc.Responder = best.Id;
        inc.Outcome = "Crew on the way";
        _c.Services.Send(best, target, KindFor(inc.Type), true, t => { t.Incident = inc.Id; t.Stage = 0; }, _c.Rng.Range(60, 150) * (1.6 - _c.Services.Staffing(best) * 0.6));
    }

    /// <summary>No station of the right kind exists.</summary>
    void NoService(Incident inc)
    {
        switch (inc.Type)
        {
            case IncidentType.Crime: Finish(inc, "No police came; the case went unsolved"); break;
            case IncidentType.Medical:
                // a relative drives them to A&E, if there is one
                var p = _c.Pop.Persons[inc.Patient];
                var h = _c.Services.Nearest(ServiceType.Hospital, _c.Zones.Buildings[inc.Building].Centre);
                if (h != null && _c.Rng.Chance(0.75)) { _c.Health.Admit(p, h, _c.Rng.Range(2, 6), "brought in by family"); Finish(inc, "Driven to A&E by family"); }
                else { MedicalDeaths++; Finish(inc, "Died before reaching help"); _c.DeathCare.Die(p, inc.Building, "a sudden illness"); }
                break;
            case IncidentType.Fire: break; // burns until it goes out on its own (FireTick)
        }
    }

    void OnTrip(ServiceTrip t, bool ok)
    {
        if (t.Incident < 0) return;
        var inc = Log.LastOrDefault(i => i.Id == t.Incident);
        var sv = _c.Services;
        var stationB = _c.Zones.Buildings[t.Base];
        if (t.Stage == 0)
        {
            // arrived at the scene
            if (inc == null || inc.Done) { ReturnToBase(t); return; }
            inc.Arrived = _c.Clock.Seconds;
            double resp = inc.Arrived - inc.Time;
            _respSum[(int)inc.Type] += resp; _respN[(int)inc.Type]++;
            var st = sv.State(stationB); st.ResponseTotal += resp; st.ResponseCount++;
            inc.Outcome = $"Crew on scene after {resp / 60:F0} min";
            t.Stage = 1;
            double onScene = inc.Type switch { IncidentType.Fire => 900, IncidentType.Crime => 1200, _ => 600 };
            _scene[inc.Id] = t;
            sv.After(onScene, TimerScene, inc.Id);
        }
        else if (t.Stage == 2)
        {
            // ambulance reached hospital with the patient
            if (inc != null && inc.Patient >= 0)
            {
                var p = _c.Pop.Persons[inc.Patient];
                if (p.Alive) _c.Health.Admit(p, _c.Zones.Buildings[t.To], _c.Rng.Range(2, 6), "emergency");
            }
            ReturnToBase(t);
        }
        else if (t.Stage == 3)
        {
            sv.State(stationB).UnitsOut = Math.Max(0, sv.State(stationB).UnitsOut - 1);
        }
    }

    readonly Dictionary<int, ServiceTrip> _scene = new();

    void SceneDone(int incId)
    {
        var inc = Log.LastOrDefault(i => i.Id == incId);
        if (inc == null || !_scene.Remove(incId, out var t)) return;
        var b = _c.Zones.Buildings[inc.Building];
        double resp = inc.Arrived - inc.Time;
        switch (inc.Type)
        {
            case IncidentType.Fire:
                Finish(inc, inc.Lost ? "Crew arrived too late; building lost" : $"Fire put out; {b.Damage * 100:F0}% damage");
                b.Damage = 0;
                _c.Zones.Version++;
                break;
            case IncidentType.Crime:
            {
                double chance = resp < 600 ? 0.6 : resp < 1200 ? 0.4 : 0.2;
                chance *= _c.Services.Quality(_c.Zones.Buildings[t.Base]);
                bool solved = _c.Rng.Chance(chance);
                if (solved) CrimesSolved++;
                Finish(inc, solved ? "Suspect arrested" : "Report taken; unsolved");
                foreach (var hid in b.Households)
                    foreach (var m in _c.Pop.Households[hid].Members) { var p = _c.Pop.Persons[m]; if (p.Alive) { p.CrimeVictimDays = 30; p.Log(_c.Clock.Day, "Home was burgled"); } }
                break;
            }
            case IncidentType.Medical:
            {
                if (inc.Patient < 0) { Finish(inc, "Nobody needed treatment"); break; }
                var p = _c.Pop.Persons[inc.Patient];
                double die = 0.05 + 0.012 * resp / 60;
                if (!p.Alive) { Finish(inc, "Patient had already died"); break; }
                if (_c.Rng.Chance(Math.Min(0.6, die * (1.6 - p.Health / 100))))
                {
                    MedicalDeaths++;
                    Finish(inc, "Paramedics could not save them");
                    _c.DeathCare.Die(p, inc.Building, "a sudden illness");
                    break;
                }
                var h = _c.Services.Nearest(ServiceType.Hospital, b.Centre);
                if (h == null) { p.Condition = Condition.Serious; Finish(inc, "Treated at home"); break; }
                Finish(inc, $"Taken to {_c.Describe(h)}");
                p.Location = -1; p.Activity = Activity.Travelling;
                t.Stage = 2;
                _c.Services.Continue(t, b, h, true);
                return;
            }
        }
        ReturnToBase(t, b);
    }

    void ReturnToBase(ServiceTrip t, Building from = null)
    {
        from ??= _c.Zones.Buildings[t.To];
        t.Stage = 3;
        _c.Services.Continue(t, from, _c.Zones.Buildings[t.Base], false);
    }

    void Finish(Incident inc, string outcome)
    {
        inc.Done = true; inc.Outcome = outcome;
        Active.Remove(inc);
    }

    void FireTick(int incId)
    {
        var inc = Log.LastOrDefault(i => i.Id == incId);
        if (inc == null || inc.Done) return;
        var b = _c.Zones.Buildings[inc.Building];
        if (inc.Arrived >= 0) return; // crew is fighting it
        b.Damage += 0.012f;
        bool noStation = !_c.Services.Built(ServiceType.FireStation).Any();
        if (b.Damage >= 0.6f)
        {
            BuildingsLost++;
            inc.Lost = true;
            _c.News($"{_c.Describe(b)} burned down");
            _c.LoseBuilding(b);
            if (noStation || inc.Responder < 0) Finish(inc, "Burned down – no fire crew came");
            return;
        }
        if (noStation && _c.Rng.Chance(0.02)) { Finish(inc, "Burned out on its own"); b.Damage = 0; return; }
        _c.Services.After(60, TimerFireTick, inc.Id);
    }

    public void AfterLoad() { Active.Clear(); _scene.Clear(); }
}
