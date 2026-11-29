using Azure.Core;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Microsoft.Extensions.Options;

namespace NorthPole.Architecture;

public sealed class Messaging : IAsyncDisposable
{
    public ServiceBusClient Client { get; }
    public ServiceBusSender Sender { get; }
    public ServiceBusAdministrationClient Administration { get; }
    public string Queue { get; }

    public Messaging(IOptions<ArchitectureOptions> options, TokenCredential credential)
    {
        Queue = options.Value.QueueName;
        Client = new(options.Value.ServiceBusNamespace, credential,
            new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpWebSockets });
        Sender = Client.CreateSender(Queue);
        Administration = new(options.Value.ServiceBusNamespace, credential);
    }

    public Task SendAsync(WorkItem work, string messageId, CancellationToken ct) =>
        Sender.SendMessageAsync(new ServiceBusMessage(BinaryData.FromObjectAsJson(work))
        {
            MessageId = messageId,
            CorrelationId = work.OrderId,
            Subject = $"elf-{work.Stage}",
            ApplicationProperties = { ["traceparent"] = work.TraceParent ?? "" }
        }, ct);

    public async ValueTask DisposeAsync()
    {
        await Sender.DisposeAsync();
        await Client.DisposeAsync();
    }
}

public sealed class OutboxDispatcher(CosmosStore store, Messaging messaging, ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var outbox in await store.PendingAsync(stoppingToken))
                {
                    await messaging.SendAsync(outbox.Work, $"{outbox.Partition}:{outbox.Id}", stoppingToken);
                    await store.MarkSentAsync(outbox, stoppingToken);
                    logger.LogInformation("Outbox published {OrderId} stage {Stage} generation {Generation}",
                        outbox.Partition, outbox.Work.Stage, outbox.Work.Generation);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Outbox dispatch failed; unsent records remain durable for retry"); }
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
    }
}
