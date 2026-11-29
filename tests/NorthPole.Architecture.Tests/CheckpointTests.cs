using System.Text.Json;
using NorthPole.Architecture;
using SantaWorkshop;

namespace NorthPole.Architecture.Tests;

public class CheckpointTests
{
    [Fact]
    public void SerializedCheckpointPreservesTypedHandoffs()
    {
        var order = new OrderDocument { Stock = WorkshopData.Toys.ToDictionary(t => t.Id, t => t.Stock) };
        foreach (var elf in Enum.GetValues<Elf>())
        {
            var state = order.ToTransaction();
            var arguments = elf switch
            {
                Elf.Mailroom => "{\"skuIds\":[\"robot\",\"bear\"],\"unavailableWishes\":[]}",
                Elf.Delivery => "{\"houseId\":\"gingerbread-7\"}",
                _ => "{}"
            };
            WorkshopTools.Execute(elf, arguments, state);
            order.Commit(state, elf);
            order = JsonSerializer.Deserialize<OrderDocument>(JsonSerializer.Serialize(order))!;
        }
        Assert.Equal("Delivered", order.Status);
        Assert.Equal(5, order.NextStage);
        Assert.Equal("gingerbread-7", order.DeliveredHouseId);
        Assert.Equal(1.6m, order.Gifts.Sum(g => g.WeightKg));
        Assert.Equal(2, order.Stock["robot"]);
    }

    [Fact]
    public void PendingToolMutationsDoNotChangePersistedCheckpoint()
    {
        var order = new OrderDocument { Stock = WorkshopData.Toys.ToDictionary(t => t.Id, t => t.Stock) };
        var pending = order.ToTransaction();
        WorkshopTools.Execute(Elf.Mailroom, "{\"skuIds\":[\"robot\"],\"unavailableWishes\":[]}", pending);
        Assert.False(order.Accepted);
        Assert.Empty(order.Wishlist);
        Assert.Equal(0, order.NextStage);
    }

    [Fact]
    public void CommittedStageAndOldGenerationAreRejectedAsStale()
    {
        var order = new OrderDocument { NextStage = 2, Generation = 1 };
        Assert.True(order.IsStale(new(order.Id, 1, 1, null)));
        Assert.True(order.IsStale(new(order.Id, 2, 0, null)));
        Assert.False(order.IsStale(new(order.Id, 2, 1, null)));
        Assert.False(order.IsStale(new(order.Id, 2, 2, null)));
    }

    [Fact]
    public void RecoveryChangesMessageIdentityWithoutLosingEarlierStages()
    {
        var order = new OrderDocument { NextStage = 1, Accepted = true, Status = "DeadLetter" };
        var failed = OutboxDocument.For(order);
        order.Generation++;
        var retry = OutboxDocument.For(order);
        Assert.NotEqual(failed.Id, retry.Id);
        Assert.Equal(failed.Partition, retry.Partition);
        Assert.Equal(1, retry.Work.Stage);
        Assert.True(order.Accepted);
    }

    [Fact]
    public void OutOfOrderCommitDoesNotAdvanceCheckpoint()
    {
        var order = new OrderDocument();
        var state = order.ToTransaction();
        state.Reserved = true;
        Assert.Throws<InvalidOperationException>(() => order.Commit(state, Elf.Warehouse));
        Assert.Equal(0, order.NextStage);
        Assert.False(order.Reserved);
    }

    [Theory]
    [InlineData(null, 60)]
    [InlineData("80", 80)]
    [InlineData("invalid", 60)]
    [InlineData("300", 90)]
    public void ModelThrottlingWaitsForQuotaWindowWithinLockRenewalBudget(string? hint, int minimumSeconds)
    {
        var delay = LetterWorker.RetryDelay(1, true, hint);
        Assert.InRange(delay.TotalSeconds, minimumSeconds, 90);
        Assert.True(LetterWorker.RetryDelay(1, false, null) < delay);
    }
}
