using Millbrook.Core;

namespace Millbrook.People;

public enum Activity : byte { Home, Work, Shopping, Leisure, Travelling, School, Doctor, Hospital, Away, Funeral, CareHome, Prison, Street }
public enum Purpose : byte { Home, Work, Shop, Leisure, School, Doctor, Hospital, Funeral }
public enum TravelMode : byte { Car, Walk, Lift, Bus, Tram, Taxi, Cycle, Train }
public enum HouseTenure : byte { Owner, Mortgage, PrivateRent, SocialRent, Temporary, Homeless }
/// <summary>Why someone is out of work (shown on their card and in the unemployment breakdown).</summary>
public enum JobLoss : byte { None, LeftEducation, Closure, Redundancy, Dismissed, ContractEnded, Arrived, Prison, Health, Retired }

public sealed class Person
{
    public int Id;
    public bool Alive = true;
    public ushort First, Last;
    public byte Age;
    public bool Female;
    public int Household = -1;
    public byte Edu;            // 0 none, 1 GCSEs, 2 A-levels, 3 apprenticeship, 4 degree
    public int Job = -1;        // workplace building
    public short ShiftStart;    // minutes after midnight
    public short ShiftLen;      // minutes
    public byte DaysOff;        // bitmask by DayOfWeek
    public float Wage;          // monthly
    public int Location = -1;   // building, or -1 while travelling
    public Activity Activity;
    public int Trip = -1;
    public float CommuteEst = 900; // seconds, learned from real trips
    public int DaysUnemployed;
    public byte Traits;

    // Phase 3: life, school and health
    public bool Dead;
    public int DeathDay = -1;
    public int BirthDay;        // day number the person was born (or arrived, for older sims)
    public int School = -1;     // school building
    public float Attainment;    // 0..100, built up at school
    public float Health = 85;   // 0..100
    public Millbrook.Services.Condition Condition;
    public int ConditionDays;
    public int Gp = -1;         // registered GP surgery
    public bool GpQueued;
    public int Hospital = -1;   // admitted to (building)
    public int DischargeDay = -1;
    public bool WaitingList;
    public int PregnantDue = -1;
    public int ArrivedDay = -1;
    public int AwayUntil = -1;  // at university outside the city
    public float Happiness = 65;
    public int GriefDays;
    public int CrimeVictimDays;
    public List<LifeEvent> Life;

    // Phase 5: work, money and the law
    public float Experience;     // years in work
    public byte Grade;           // promotions, 0..3
    public JobLoss LostJob;      // why they're out of work
    public bool Registered;      // signed on at the Job Centre
    public bool WorksOutside;    // commutes to a job beyond the map edge
    public int RetrainUntil = -1;
    public byte Record;          // convictions
    public int PrisonUntil = -1;
    public int ProbationUntil = -1;
    public int CommunityHours;
    public int GoneDay = int.MinValue; // day they died or left the city (slots are reused after a while)
    public float SinceOffence = 999; // days since last offence

    // Phase 6: sport, events and days out
    public int LastSport = -999;     // day of their last swim, game or run
    public byte SportVisits;         // sessions this month (regulars join clubs)
    public int LastOuting = -999;    // day they last went to an event or a match

    public bool IsChild => Age < 17;
    public bool Available => Alive && Activity is not (Activity.Hospital or Activity.Away or Activity.CareHome or Activity.Prison);
    /// <summary>Adds a line to their life story (the first line, how they came to Millbrook, is always kept).</summary>
    public void Log(int day, string text)
    {
        (Life ??= new List<LifeEvent>(8)).Add(new LifeEvent(day, LifeText.Intern(text)));
        if (Life.Count > 30) Life.RemoveAt(1);
    }

    /// <summary>About one in eight people (aged 11–70) will cycle when it makes sense.</summary>
    public bool Cyclist => (Traits & 0x0F) < 2 && Age >= 11 && Age <= 70;
    /// <summary>Personal taste, -1..1: some people put up with buses more happily than others.</summary>
    public float TransitTaste => ((Traits >> 4) - 7.5f) / 7.5f;

    /// <summary>About one in four people love their sport (keen cyclists among them).</summary>
    public bool Sporty => (Traits & 0x0F) < 4;
    /// <summary>About one in five follow Millbrook Town.</summary>
    public bool Fan => (Rng.HashOf(Id) % 100) < 21;
    public bool IsAdult => Age >= 17;
    public bool Employed => Job >= 0 || WorksOutside;
    public bool InPrison => Activity == Activity.Prison || PrisonUntil >= 0;
    public bool IsWorkingAge => Age >= 17 && Age < 67;
    public bool Retired => Age >= 67;
    public string Name => Names.First(First, Female) + " " + Names.Last(Last);
}

public readonly record struct LifeEvent(int Day, string Text);

/// <summary>Life-story lines repeat a lot ("Promoted at work", "Started work at Valley Pies"):
/// keeping one copy of each saves a great deal of memory in a city that runs for decades.</summary>
public static class LifeText
{
    static readonly Dictionary<string, string> _pool = new();
    public static string Intern(string s)
    {
        lock (_pool)
        {
            if (_pool.TryGetValue(s, out var t)) return t;
            if (_pool.Count < 30_000) _pool[s] = s; // the common lines arrive early; one-off lines aren't kept
            return s;
        }
    }
}

public sealed class Household
{
    public int Id;
    public bool Alive = true;
    public int Home = -1;
    public readonly List<int> Members = new();
    public bool HasCar;
    public int CarAt = -1;      // building where the car is parked, -1 while in use
    public int CarBay = -1;     // road whose marked bay the car is in (not saved: bays empty on loading)
    public bool CarCounted;     // the car is taking a space we count (car park, workplace)
    public float Savings;
    public int MovedInDay;

    // Phase 5: housing and money
    public HouseTenure Tenure;
    public float HousingCost;    // rent or mortgage per month
    public float Price;          // what they paid (owners)
    public float Debt;
    public byte Arrears;         // months behind
    public float Income, Benefits, Costs; // last month
    public float Fares;          // this month's fares, parking and taxis
    public int WaitingSince = -1;// on the social housing waiting list
    public int HomelessSince = -1;
    public int LastMoveCheck;
    public bool Homeless => Tenure is HouseTenure.Homeless or HouseTenure.Temporary;
}

public sealed class Trip
{
    public int Id;
    public int Person;
    public int From, To;
    public Purpose Purpose;
    public TravelMode Mode;
    public double Start;
    public double Due;          // expected arrival (shift start for work)
    public int Vehicle = -1;
    public int SpawnTries;
    public bool Escort;         // a parent drives a young child (car comes back home)
    public bool Ghost;          // the empty car driving back after a school run
    public int Household = -1;

    // Phase 4: a trip is a chain of legs (walk to the car, drive, walk from the car park…)
    public readonly List<Millbrook.Transport.Leg> Legs = new();
    public int LegIdx;
    public int Walker = -1;     // pedestrian id while walking
    public double LegStart;
    public double Fare;
    public double Planned;      // the travel time the choice expected
    public bool Replanned;
}

/// <summary>Fictional, UK-style names built from common first names and surnames.</summary>
public static class Names
{
    static readonly string[] Male = { "Oliver", "Jack", "Harry", "George", "Noah", "Charlie", "Jacob", "Thomas", "Oscar", "William", "James", "Leo", "Alfie", "Joshua", "Freddie", "Archie", "Ethan", "Isaac", "Alexander", "Joseph", "Edward", "Samuel", "Max", "Daniel", "Arthur", "Lucas", "Mohammed", "Logan", "Theo", "Harrison", "Benjamin", "Mason", "Sebastian", "Finley", "Adam", "Dylan", "Zachary", "Riley", "Teddy", "Ravi", "Dan", "Gary", "Paul", "Mark", "Stephen", "Ian", "Kevin", "Darren", "Lee", "Craig", "Neil", "Stuart", "Keith", "Colin", "Graham", "Barry", "Derek", "Trevor", "Ken", "Ali", "Kofi", "Tomasz", "Liam", "Callum", "Rhys", "Owen", "Ewan", "Jamie", "Ryan", "Connor" };
    static readonly string[] Female = { "Olivia", "Amelia", "Isla", "Ava", "Emily", "Isabella", "Mia", "Poppy", "Ella", "Lily", "Grace", "Sophie", "Evie", "Ruby", "Freya", "Chloe", "Daisy", "Phoebe", "Florence", "Alice", "Sienna", "Matilda", "Evelyn", "Harper", "Jessica", "Priya", "Aisha", "Zara", "Amira", "Hannah", "Lucy", "Charlotte", "Holly", "Megan", "Rachel", "Sarah", "Claire", "Emma", "Nicola", "Joanne", "Lisa", "Michelle", "Karen", "Julie", "Tracy", "Dawn", "Susan", "Linda", "Janet", "Margaret", "Pauline", "Brenda", "Sandra", "Gemma", "Kirsty", "Leanne", "Agnieszka", "Fatima", "Niamh", "Siobhan", "Ffion", "Eilidh", "Caitlin", "Bethany", "Jade", "Nadia", "Maeve", "Ruth" };
    static readonly string[] Surnames = { "Smith", "Jones", "Taylor", "Brown", "Williams", "Wilson", "Johnson", "Davies", "Robinson", "Wright", "Thompson", "Evans", "Walker", "White", "Roberts", "Green", "Hall", "Wood", "Jackson", "Clarke", "Patel", "Khan", "Lewis", "James", "Phillips", "Mason", "Mitchell", "Rose", "Davis", "Rodriguez", "Cox", "Alexander", "Morgan", "Moore", "Mills", "King", "Kaur", "Singh", "Shah", "Ahmed", "Hughes", "Edwards", "Turner", "Cooper", "Hill", "Ward", "Morris", "Harrison", "Clark", "Baker", "Carter", "Lee", "Martin", "Allen", "Young", "Scott", "Adams", "Parker", "Bennett", "Bailey", "Kelly", "Price", "Murphy", "Griffiths", "Marshall", "Owen", "Holmes", "Lloyd", "Fletcher", "Barker", "Shaw", "Ali", "Nowak", "Okafor", "Mensah", "O'Brien", "Byrne", "Fraser", "Campbell", "Stewart", "Reid", "Ashworth", "Butterworth", "Pickering", "Sutcliffe", "Haworth", "Entwistle" };

    public static int FirstCount(bool female) => female ? Female.Length : Male.Length;
    public static int LastCount => Surnames.Length;
    public static string First(int i, bool female) => female ? Female[i % Female.Length] : Male[i % Male.Length];
    public static string Last(int i) => Surnames[i % Surnames.Length];
}
