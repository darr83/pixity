namespace Millbrook.People;

public enum Activity : byte { Home, Work, Shopping, Leisure, Travelling, School, Doctor, Hospital, Away, Funeral, CareHome }
public enum Purpose : byte { Home, Work, Shop, Leisure, School, Doctor, Hospital, Funeral }
public enum TravelMode : byte { Car, Walk, Lift, Bus, Tram, Taxi, Cycle }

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

    public bool IsChild => Age < 17;
    public bool Available => Alive && Activity is not (Activity.Hospital or Activity.Away or Activity.CareHome);
    public void Log(int day, string text) { (Life ??= new List<LifeEvent>()).Add(new LifeEvent(day, text)); if (Life.Count > 40) Life.RemoveAt(0); }

    /// <summary>About one in eight people (aged 11–70) will cycle when it makes sense.</summary>
    public bool Cyclist => (Traits & 0x0F) < 2 && Age >= 11 && Age <= 70;
    /// <summary>Personal taste, -1..1: some people put up with buses more happily than others.</summary>
    public float TransitTaste => ((Traits >> 4) - 7.5f) / 7.5f;

    public bool IsAdult => Age >= 17;
    public bool IsWorkingAge => Age >= 17 && Age < 67;
    public bool Retired => Age >= 67;
    public string Name => Names.First(First, Female) + " " + Names.Last(Last);
}

public readonly record struct LifeEvent(int Day, string Text);

public sealed class Household
{
    public int Id;
    public bool Alive = true;
    public int Home = -1;
    public readonly List<int> Members = new();
    public bool HasCar;
    public int CarAt = -1;      // building where the car is parked, -1 while in use
    public bool CarCounted;     // the car is taking a space we count (car park, workplace)
    public float Savings;
    public int MovedInDay;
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
