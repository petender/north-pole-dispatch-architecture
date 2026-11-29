using System.Net;
using System.Text.Json;
using Azure.Core;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace NorthPole.Architecture;

public sealed class CosmosStore : IDisposable
{
    private readonly CosmosClient client;
    private readonly Container container;

    public CosmosStore(IOptions<ArchitectureOptions> options, TokenCredential credential)
    {
        client = new(options.Value.CosmosEndpoint, credential, new CosmosClientOptions
        {
            ConnectionMode = ConnectionMode.Gateway,
            UseSystemTextJsonSerializerWithOptions = new(JsonSerializerDefaults.Web)
        });
        container = client.GetContainer("northpole", "operations");
    }

    public async Task CreateAsync(OrderDocument order, CancellationToken ct)
    {
        order.Partition = order.Id;
        using var result = await container.CreateTransactionalBatch(new PartitionKey(order.Id))
            .CreateItem(order).CreateItem(OutboxDocument.For(order)).ExecuteAsync(ct);
        EnsureSuccess(result);
    }

    public async Task CreateBlockedAsync(OrderDocument order, CancellationToken ct)
    {
        order.Partition = order.Id;
        await container.CreateItemAsync(order, new PartitionKey(order.Id), cancellationToken: ct);
    }

    public async Task<Versioned<OrderDocument>> ReadAsync(string id, CancellationToken ct)
    {
        var response = await container.ReadItemAsync<OrderDocument>(id, new PartitionKey(id), cancellationToken: ct);
        return new(response.Resource, response.ETag);
    }

    public async Task<string> ReplaceAsync(OrderDocument order, string etag, CancellationToken ct)
    {
        var response = await container.ReplaceItemAsync(order, order.Id, new PartitionKey(order.Id),
            new ItemRequestOptions { IfMatchEtag = etag }, ct);
        return response.ETag;
    }

    public async Task CommitAsync(OrderDocument order, string etag, CancellationToken ct)
    {
        var batch = container.CreateTransactionalBatch(new PartitionKey(order.Id))
            .ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = etag });
        if (order.NextStage < 5) batch.CreateItem(OutboxDocument.For(order));
        using var result = await batch.ExecuteAsync(ct);
        EnsureSuccess(result);
    }

    public async Task<IReadOnlyList<OutboxDocument>> PendingAsync(CancellationToken ct) =>
        await QueryAsync<OutboxDocument>("SELECT TOP 50 * FROM c WHERE c.kind = 'outbox' AND c.sent = false", ct);

    public async Task MarkSentAsync(OutboxDocument work, CancellationToken ct) =>
        await container.PatchItemAsync<OutboxDocument>(work.Id, new PartitionKey(work.Partition),
            [PatchOperation.Set("/sent", true)], cancellationToken: ct);

    public async Task<IReadOnlyList<OrderDocument>> RecentAsync(CancellationToken ct) =>
        await QueryAsync<OrderDocument>("SELECT TOP 100 * FROM c WHERE c.kind = 'order' ORDER BY c.updated DESC", ct);

    public async Task<ControlDocument> ControlAsync(CancellationToken ct)
    {
        try
        {
            return (await container.ReadItemAsync<ControlDocument>("control", new PartitionKey("control"), cancellationToken: ct)).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            var control = new ControlDocument();
            try { await container.CreateItemAsync(control, new PartitionKey("control"), cancellationToken: ct); }
            catch (CosmosException conflict) when (conflict.StatusCode == HttpStatusCode.Conflict) { return await ControlAsync(ct); }
            return control;
        }
    }

    public async Task SetControlAsync(ControlDocument control, CancellationToken ct) =>
        await container.UpsertItemAsync(control, new PartitionKey("control"), cancellationToken: ct);

    private async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, CancellationToken ct)
    {
        var items = new List<T>();
        using var iterator = container.GetItemQueryIterator<T>(sql);
        while (iterator.HasMoreResults) items.AddRange(await iterator.ReadNextAsync(ct));
        return items;
    }

    private static void EnsureSuccess(TransactionalBatchResponse result)
    {
        if (!result.IsSuccessStatusCode)
            throw new CosmosException($"Atomic order/outbox batch failed: {result.ErrorMessage}",
                result.StatusCode, 0, result.ActivityId, result.RequestCharge);
    }

    public void Dispose() => client.Dispose();
}
