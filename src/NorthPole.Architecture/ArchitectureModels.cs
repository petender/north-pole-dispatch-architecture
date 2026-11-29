using System.Diagnostics;
using SantaWorkshop;

namespace NorthPole.Architecture;

public sealed class ArchitectureOptions
{
    public string CosmosEndpoint { get; set; } = "";
    public string ServiceBusNamespace { get; set; } = "";
    public string SafetyEndpoint { get; set; } = "";
    public string QueueName { get; set; } = "letters";
    public string AdminToken { get; set; } = "";
    public int StageTimeoutSeconds { get; set; } = 90;
}

public sealed record BatchRequest(int Count = 10, bool PoisonWarehouse = false, bool TransientWarehouse = false);
public sealed record ControlRequest(int Concurrency, bool Paused);
public sealed record SafetyVerdict(bool Allowed, bool PromptAttack, int MaximumSeverity);
public sealed record WorkItem(string OrderId, int Stage, int Generation, string? TraceParent);
public sealed record Versioned<T>(T Value, string ETag);
public sealed record OperationEvent(DateTimeOffset Time, string Stage, string Kind, string Detail, string Worker);

public sealed class ControlDocument
{
    public string Id { get; set; } = "control";
    public string Partition { get; set; } = "control";
    public string Kind { get; set; } = "control";
    public int Concurrency { get; set; } = 2;
    public bool Paused { get; set; }
}

public sealed class OutboxDocument
{
    public string Id { get; set; } = "";
    public string Partition { get; set; } = "";
    public string Kind { get; set; } = "outbox";
    public WorkItem Work { get; set; } = new("", 0, 0, null);
    public bool Sent { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;

    public static OutboxDocument For(OrderDocument order) => new()
    {
        Id = $"work-{order.NextStage}-{order.Generation}",
        Partition = order.Id,
        Work = new(order.Id, order.NextStage, order.Generation, Activity.Current?.Id)
    };
}

public sealed class OrderDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Partition { get; set; } = "";
    public string Kind { get; set; } = "order";
    public string BatchId { get; set; } = "";
    public Letter Letter { get; set; } = new("Alex", "gingerbread-7", WorkshopData.SampleLetter);
    public string Status { get; set; } = "Queued";
    public int NextStage { get; set; }
    public int Generation { get; set; }
    public bool PoisonWarehouse { get; set; }
    public bool TransientWarehouse { get; set; }
    public bool TransientFaultConsumed { get; set; }
    public string? Error { get; set; }
    public string? RunningWorker { get; set; }
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.UtcNow;
    public bool Accepted { get; set; }
    public bool Reserved { get; set; }
    public bool Wrapped { get; set; }
    public bool Loaded { get; set; }
    public string? DeliveredHouseId { get; set; }
    public List<string> Wishlist { get; set; } = [];
    public Dictionary<string, int> Stock { get; set; } = [];
    public List<Gift> Gifts { get; set; } = [];
    public List<OperationEvent> Events { get; set; } = [];

    public bool IsStale(WorkItem work) => work.Generation < Generation ||
        (work.Generation == Generation && work.Stage < NextStage);

    public Fulfillment ToTransaction()
    {
        var state = new Fulfillment(Letter)
        {
            Id = Guid.ParseExact(Id, "N"),
            Accepted = Accepted, Reserved = Reserved, Wrapped = Wrapped,
            Loaded = Loaded, DeliveredHouseId = DeliveredHouseId
        };
        state.Wishlist.AddRange(Wishlist);
        state.Gifts.AddRange(Gifts);
        foreach (var item in Stock) state.Stock[item.Key] = item.Value;
        return state;
    }

    public void Commit(Fulfillment state, Elf elf)
    {
        var complete = elf switch
        {
            Elf.Mailroom => state.Accepted,
            Elf.Warehouse => state.Reserved,
            Elf.Wrapping => state.Wrapped,
            Elf.Sleigh => state.Loaded,
            Elf.Delivery => state.DeliveredHouseId == Letter.HouseId,
            _ => false
        };
        if (!complete) throw new InvalidOperationException("The required typed handoff was not produced.");
        if ((int)elf != NextStage) throw new InvalidOperationException("Stage ordering violation.");
        Accepted = state.Accepted; Reserved = state.Reserved; Wrapped = state.Wrapped;
        Loaded = state.Loaded; DeliveredHouseId = state.DeliveredHouseId;
        Wishlist = [.. state.Wishlist]; Stock = new(state.Stock); Gifts = [.. state.Gifts];
        NextStage++;
        Status = NextStage == 5 ? "Delivered" : "Queued";
        Error = null;
        RunningWorker = null;
        Updated = DateTimeOffset.UtcNow;
    }

    public void AddEvent(string stage, string kind, string detail, string worker)
    {
        Events.Add(new(DateTimeOffset.UtcNow, stage, kind, detail, worker));
        Updated = DateTimeOffset.UtcNow;
    }
}

public sealed class DemoTransientException(string message) : Exception(message);
public sealed class DemoPoisonException(string message) : Exception(message);

public static class Telemetry
{
    public const string SourceName = "NorthPole.Architecture";
    public static readonly ActivitySource Source = new(SourceName);
}
