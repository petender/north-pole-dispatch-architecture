namespace SantaWorkshop;

public enum Elf { Mailroom, Warehouse, Wrapping, Sleigh, Delivery }
public enum StepStatus { Locked, Ready, Running, Completed, Failed }

public sealed class WorkshopOptions
{
    public string Mode { get; set; } = "Simulation";
    public bool UseCompletedLessons { get; set; }
    public string ProjectEndpoint { get; set; } = "";
    public string ModelDeployment { get; set; } = "gpt-5.4-mini";
    public string PresenterPassword { get; set; } = "";
    public int MaxModelCalls { get; set; } = 120;
}

public sealed record Toy(string Id, string Name, decimal WeightKg, int Stock, string[] Keywords);
public sealed record House(string Id, string Address, string Route);
public sealed record Letter(string ChildName, string HouseId, string Text);
public sealed record Gift(string SkuId, string Label, decimal WeightKg);
public sealed record TraceEntry(DateTimeOffset Time, Elf? Elf, string Kind, string Detail);
public sealed record ToolTrace(string Name, string Arguments, string Result);
public sealed record AgentRun(string Narration, string? ResponseId, IReadOnlyList<ToolTrace> Tools);

public sealed class StepState(Elf elf)
{
    public Elf Elf { get; } = elf;
    public bool Enabled { get; set; }
    public string? Version { get; set; }
    public StepStatus Status { get; set; } = StepStatus.Locked;
}

public static class WorkshopData
{
    public static readonly Toy[] Toys =
    [
        new("robot", "Moon Rover Robot", 1.2m, 3, ["robot", "rover"]),
        new("blocks", "Rainbow Building Blocks", 0.8m, 4, ["blocks", "building"]),
        new("bear", "Polar Hug Teddy", 0.4m, 6, ["bear", "teddy"]),
        new("train", "Northern Lights Train", 2.5m, 2, ["train"]),
        new("dragon", "Snow Dragon Plush", 0.6m, 0, ["dragon"])
    ];
    public static readonly House[] Houses =
    [
        new("gingerbread-7", "7 Gingerbread Lane, Snowflake Village (fictional)", "Candy Cane Circuit"),
        new("cocoa-12", "12 Cocoa Crescent, Snowflake Village (fictional)", "Northern Lights Loop"),
        new("icicle-3", "3 Icicle Avenue, Snowflake Village (fictional)", "Polar Express Path")
    ];
    public const decimal SleighCapacityKg = 5m;
    public const string SampleLetter = "Dear Santa, I would love a moon rover robot and a teddy bear. Thank you! I left cocoa for the elves.";
}

public sealed class Fulfillment(Letter letter)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Letter Letter { get; } = letter;
    public List<string> Wishlist { get; } = [];
    public Dictionary<string, int> Stock { get; } = WorkshopData.Toys.ToDictionary(t => t.Id, t => t.Stock);
    public List<Gift> Gifts { get; } = [];
    public bool Accepted { get; set; }
    public bool Reserved { get; set; }
    public bool Wrapped { get; set; }
    public bool Loaded { get; set; }
    public string? DeliveredHouseId { get; set; }

    public Fulfillment Copy()
    {
        var copy = new Fulfillment(Letter)
        {
            Id = Id, Accepted = Accepted, Reserved = Reserved, Wrapped = Wrapped,
            Loaded = Loaded, DeliveredHouseId = DeliveredHouseId
        };
        copy.Wishlist.AddRange(Wishlist);
        copy.Gifts.AddRange(Gifts);
        foreach (var item in Stock) copy.Stock[item.Key] = item.Value;
        return copy;
    }
}
