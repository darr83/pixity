using Millbrook.Zoning;

namespace Millbrook.Economy;

/// <summary>Kinds of work, each with its own wage that drifts with supply and demand.</summary>
public enum Occupation : byte { Retail, Hospitality, Office, Professional, Manual, Logistics, PublicService, Care }

public enum BusinessKind : byte
{
    // high street
    CornerShop, Bakery, Cafe, Pub, Takeaway, Salon, Pharmacy, Hardware, Florist, Clothes,
    // offices
    Accountants, Software, Insurance, Solicitors, Recruitment, Design, CallCentre,
    // industry
    FoodFactory, Textiles, Engineering, Furniture, Printing,
    Distribution,
}

public enum Sector : byte { Shop, Hospitality, Office, Factory, Warehouse }

/// <summary>One row per kind of business: what it sells, who it employs, how it's named.</summary>
public sealed class BusinessInfo
{
    public BusinessKind Kind;
    public string Name;
    public Sector Sector;
    public Occupation Occupation;
    public float Spend;          // £ per customer visit
    public float GoodsPerVisit;  // crates of stock used per visit
    public bool Evening;         // trades in the evening (pubs, takeaways)
    public string[] Names;

    public static readonly BusinessInfo[] All =
    {
        new() { Kind = BusinessKind.CornerShop, Name = "Newsagent",     Sector = Sector.Shop,        Occupation = Occupation.Retail,      Spend = 14, GoodsPerVisit = 0.075f, Names = new[] { "Patel's News", "Kwik Stop", "Daily Needs", "Corner Mart", "Moor Lane Stores" } },
        new() { Kind = BusinessKind.Bakery,     Name = "Bakery",        Sector = Sector.Shop,        Occupation = Occupation.Retail,      Spend = 9,  GoodsPerVisit = 0.045f, Names = new[] { "Brookside Bakery", "Crusty Cob", "Greenhalgh's Bakers", "The Oven Door" } },
        new() { Kind = BusinessKind.Cafe,       Name = "Café",          Sector = Sector.Hospitality, Occupation = Occupation.Hospitality, Spend = 11, GoodsPerVisit = 0.035f, Names = new[] { "Mill Café", "The Teapot", "Bean & Brew", "Canal Side Café", "Rosie's Kitchen" } },
        new() { Kind = BusinessKind.Pub,        Name = "Pub",           Sector = Sector.Hospitality, Occupation = Occupation.Hospitality, Spend = 19, GoodsPerVisit = 0.06f, Evening = true, Names = new[] { "The Red Lion", "The Weavers Arms", "The Packhorse", "The Rose & Crown", "The Navigation" } },
        new() { Kind = BusinessKind.Takeaway,   Name = "Takeaway",      Sector = Sector.Hospitality, Occupation = Occupation.Hospitality, Spend = 13, GoodsPerVisit = 0.05f, Evening = true, Names = new[] { "Valley Chippy", "Golden Dragon", "Spice of Pennine", "Mario's Pizza", "Kebab King" } },
        new() { Kind = BusinessKind.Salon,      Name = "Hair salon",    Sector = Sector.Shop,        Occupation = Occupation.Retail,      Spend = 24, GoodsPerVisit = 0.015f, Names = new[] { "Hair by Gemma", "Curl Up & Dye", "Fringe Benefits", "The Barber's Chair" } },
        new() { Kind = BusinessKind.Pharmacy,   Name = "Pharmacy",      Sector = Sector.Shop,        Occupation = Occupation.Retail,      Spend = 16, GoodsPerVisit = 0.06f, Names = new[] { "Pennine Pharmacy", "Well Chemist", "Valley Pharmacy" } },
        new() { Kind = BusinessKind.Hardware,   Name = "Hardware shop", Sector = Sector.Shop,        Occupation = Occupation.Retail,      Spend = 22, GoodsPerVisit = 0.11f, Names = new[] { "Corner Hardware", "Nuts & Bolts", "Ashworth DIY" } },
        new() { Kind = BusinessKind.Florist,    Name = "Florist",       Sector = Sector.Shop,        Occupation = Occupation.Retail,      Spend = 20, GoodsPerVisit = 0.09f, Names = new[] { "Bloom Florist", "Petals", "The Flower Cart" } },
        new() { Kind = BusinessKind.Clothes,    Name = "Clothes shop",  Sector = Sector.Shop,        Occupation = Occupation.Retail,      Spend = 30, GoodsPerVisit = 0.14f, Names = new[] { "Threads", "Mill Outlet", "Kids & Co", "Second Look" } },

        new() { Kind = BusinessKind.Accountants, Name = "Accountants",  Sector = Sector.Office, Occupation = Occupation.Professional, Names = new[] { "Holt & Partners", "Pennine Accounts", "Ledger Lane" } },
        new() { Kind = BusinessKind.Software,    Name = "Software firm",Sector = Sector.Office, Occupation = Occupation.Professional, Names = new[] { "Brookbyte", "Millcode", "Pixel Moor" } },
        new() { Kind = BusinessKind.Insurance,   Name = "Insurers",     Sector = Sector.Office, Occupation = Occupation.Office,       Names = new[] { "Northern Shield", "Valley Mutual", "Ashworth Insurance" } },
        new() { Kind = BusinessKind.Solicitors,  Name = "Solicitors",   Sector = Sector.Office, Occupation = Occupation.Professional, Names = new[] { "Pickup & Shaw", "Entwistle Law", "Haworth Legal" } },
        new() { Kind = BusinessKind.Recruitment, Name = "Recruiters",   Sector = Sector.Office, Occupation = Occupation.Office,       Names = new[] { "Jobs North", "Pennine People", "Talent Mill" } },
        new() { Kind = BusinessKind.Design,      Name = "Design studio",Sector = Sector.Office, Occupation = Occupation.Professional, Names = new[] { "Studio Clough", "Weave Design", "Canal Creative" } },
        new() { Kind = BusinessKind.CallCentre,  Name = "Call centre",  Sector = Sector.Office, Occupation = Occupation.Office,       Names = new[] { "Connect North", "VoiceWorks", "Pennine Contact" } },

        new() { Kind = BusinessKind.FoodFactory, Name = "Food factory",  Sector = Sector.Factory, Occupation = Occupation.Manual, Names = new[] { "Millbrook Foods", "Valley Pies", "Pennine Dairies" } },
        new() { Kind = BusinessKind.Textiles,    Name = "Textile mill",  Sector = Sector.Factory, Occupation = Occupation.Manual, Names = new[] { "Brook Mill Textiles", "Weavers Ltd", "Cotton Row Fabrics" } },
        new() { Kind = BusinessKind.Engineering, Name = "Engineering works", Sector = Sector.Factory, Occupation = Occupation.Manual, Names = new[] { "Sutcliffe Engineering", "Moor Precision", "Fletcher Fabrication" } },
        new() { Kind = BusinessKind.Furniture,   Name = "Furniture maker", Sector = Sector.Factory, Occupation = Occupation.Manual, Names = new[] { "Oakbrook Furniture", "Hollins Joinery" } },
        new() { Kind = BusinessKind.Printing,    Name = "Printers",      Sector = Sector.Factory, Occupation = Occupation.Manual, Names = new[] { "Mill Press", "Pennine Print" } },
        new() { Kind = BusinessKind.Distribution, Name = "Distribution centre", Sector = Sector.Warehouse, Occupation = Occupation.Logistics, Names = new[] { "Northway Logistics", "Valley Distribution", "Pennine Freight" } },
    };

    public static BusinessInfo Get(BusinessKind k) => All[(int)k];

    public static readonly BusinessKind[] HighStreet =
    {
        BusinessKind.CornerShop, BusinessKind.CornerShop, BusinessKind.Bakery, BusinessKind.Cafe, BusinessKind.Cafe, BusinessKind.Pub,
        BusinessKind.Takeaway, BusinessKind.Takeaway, BusinessKind.Salon, BusinessKind.Pharmacy, BusinessKind.Hardware, BusinessKind.Florist, BusinessKind.Clothes,
    };
    public static readonly BusinessKind[] OfficeKinds = { BusinessKind.Accountants, BusinessKind.Software, BusinessKind.Insurance, BusinessKind.Solicitors, BusinessKind.Recruitment, BusinessKind.Design };
    public static readonly BusinessKind[] FactoryKinds = { BusinessKind.FoodFactory, BusinessKind.Textiles, BusinessKind.Engineering, BusinessKind.Furniture, BusinessKind.Printing };

    /// <summary>Base monthly wage for each occupation (before the market index, grade and experience).</summary>
    public static readonly float[] BaseWage = { 1550, 1460, 2100, 3000, 1900, 1850, 2250, 1620 };
    public static readonly string[] OccupationNames = { "Retail", "Hospitality", "Office", "Professional", "Manual", "Logistics", "Public service", "Care" };
}

/// <summary>A firm or shop trading from one building: staff, stock, customers, cash and reputation.</summary>
public sealed class Business
{
    public int Id;
    public int Building;
    public BusinessKind Kind;
    public string Name;
    public bool Open = true;
    public int OpenedDay, ClosedDay = -1;
    public float Cash;
    public float Stock;              // crates (shops: to sell; factories: made; warehouses: held)
    public float OnOrder;            // crates on their way
    public float Reputation = 0.6f;  // 0..1
    public float Price = 1;          // shops: price level (1 = normal)
    // this month
    public float Revenue, Wages, Rent, Rates, Goods, Energy;
    public int Customers, StockOuts;
    public float Made, Sold, Exported;
    // history
    public int LossMonths;
    public float LastProfit, LastRevenue;
    public int LastCustomers;
    public readonly List<float> Profits = new();

    public BusinessInfo Info => BusinessInfo.Get(Kind);
    public Sector Sector => Info.Sector;
    public float Costs => Wages + Rent + Rates + Goods + Energy;
}
