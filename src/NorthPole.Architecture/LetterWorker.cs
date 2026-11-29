using System.Diagnostics;
using System.Net;
using Azure;
using Azure.Messaging.ServiceBus;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using SantaWorkshop;
using System.ClientModel;
using System.Collections.Concurrent;
using System.Globalization;

namespace NorthPole.Architecture;

public sealed class LetterWorker(CosmosStore store, Messaging messaging, IAgentRuntime runtime,
    IOptions<ArchitectureOptions> options, ILogger<LetterWorker> logger) : BackgroundService
{
    public string WorkerId { get; } = Environment.GetEnvironmentVariable("CONTAINER_APP_REPLICA_NAME") ?? Environment.MachineName;
    public ConcurrentDictionary<Elf, string> Versions { get; } = new();
    public bool Ready { get; private set; }
    public int Active => Volatile.Read(ref active);
    private int active;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var processor = messaging.Client.CreateProcessor(messaging.Queue, new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCalls = 2,
            PrefetchCount = 0,
            MaxAutoLockRenewalDuration = TimeSpan.FromMinutes(3)
        });
        processor.ProcessMessageAsync += ProcessAsync;
        processor.ProcessErrorAsync += error =>
        {
            logger.LogError(error.Exception, "Service Bus processor error {ErrorSource}", error.ErrorSource);
            return Task.CompletedTask;
        };
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!Ready)
                {
                    foreach (var elf in Enum.GetValues<Elf>()) Versions[elf] = await runtime.EnableAsync(elf, stoppingToken);
                    logger.LogInformation("Five Foundry specialists available on {Worker}", WorkerId);
                }
                var control = await store.ControlAsync(stoppingToken);
                processor.UpdateConcurrency(control.Concurrency);
                if (control.Paused && processor.IsProcessing) await processor.StopProcessingAsync(stoppingToken);
                if (!control.Paused && !processor.IsProcessing) await processor.StartProcessingAsync(stoppingToken);
                Ready = true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                Ready = false;
                logger.LogError(ex, "Worker initialization/control failed; retrying without consuming new letters");
            }
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
        if (processor.IsProcessing) await processor.StopProcessingAsync(CancellationToken.None);
    }

    private async Task ProcessAsync(ProcessMessageEventArgs args)
    {
        Interlocked.Increment(ref active);
        OrderDocument? order = null;
        string? etag = null;
        WorkItem? work = null;
        Activity? activity = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(args.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.StageTimeoutSeconds));
        var ct = timeout.Token;
        try
        {
            work = args.Message.Body.ToObjectFromJson<WorkItem>()
                ?? throw new InvalidOperationException("Empty work item.");
            if (work.Stage is < 0 or > 4 || string.IsNullOrWhiteSpace(work.OrderId))
                throw new InvalidOperationException("Invalid work item.");
            ActivityContext.TryParse(work.TraceParent, null, out var parent);
            activity = Telemetry.Source.StartActivity($"elf.{(Elf)work.Stage}", ActivityKind.Consumer, parent);
            activity?.SetTag("order.id", work.OrderId);
            activity?.SetTag("elf.stage", ((Elf)work.Stage).ToString());
            activity?.SetTag("worker.id", WorkerId);
            activity?.SetTag("message.delivery_count", args.Message.DeliveryCount);
            var current = await store.ReadAsync(work.OrderId, ct);
            order = current.Value;
            etag = current.ETag;
            if (order.IsStale(work))
            {
                logger.LogInformation("Duplicate/stale work skipped {OrderId} stage {Stage}", work.OrderId, work.Stage);
                if (order.NextStage == 5)
                {
                    order.AddEvent(((Elf)work.Stage).ToString(), "duplicate.skipped",
                        "Persisted checkpoint rejected repeated domain work; no function was executed.", WorkerId);
                    await store.ReplaceAsync(order, etag, ct);
                }
                await args.CompleteMessageAsync(args.Message, args.CancellationToken);
                return;
            }
            if (work.Generation > order.Generation || work.Stage > order.NextStage)
                throw new DemoTransientException("Work is ahead of the observed checkpoint; retry rather than discard a potentially newer handoff.");
            if (work.Stage != order.NextStage || order.Status is "Blocked" or "DeadLetter")
                throw new InvalidOperationException("Work item does not match the current runnable stage.");
            var elf = (Elf)work.Stage;
            order.Status = "Running";
            order.RunningWorker = WorkerId;
            order.AddEvent(elf.ToString(), "start", $"Agent {AgentCatalog.Get(elf).Name}, version {Versions[elf]}; delivery attempt {args.Message.DeliveryCount}.", WorkerId);
            etag = await store.ReplaceAsync(order, etag, ct);
            if (elf == Elf.Warehouse && order.PoisonWarehouse)
                throw new DemoPoisonException("Injected Warehouse outage. Fix and replay this dead-lettered order.");
            if (elf == Elf.Warehouse && order.TransientWarehouse && !order.TransientFaultConsumed)
            {
                order.TransientFaultConsumed = true;
                throw new DemoTransientException("Injected transient Warehouse fault; pending domain changes discarded.");
            }
            var transaction = order.ToTransaction();
            var result = await runtime.RunAsync(elf, transaction,
                tool => order.AddEvent(elf.ToString(), "tool.pending", $"{tool.Name}({tool.Arguments}) -> {tool.Result}", WorkerId), ct);
            order.Commit(transaction, elf);
            order.AddEvent(elf.ToString(), "commit", result.Narration, WorkerId);
            if (result.ResponseId is not null)
            {
                order.AddEvent(elf.ToString(), "response", result.ResponseId, WorkerId);
                activity?.SetTag("foundry.response_id", result.ResponseId);
            }
            await store.CommitAsync(order, etag, ct);
            logger.LogInformation("Stage committed {OrderId} {Stage} {Worker} {ResponseId}",
                order.Id, elf, WorkerId, result.ResponseId);
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Concurrent checkpoint update");
            logger.LogWarning(ex, "Concurrent order update; message will be retried without overwriting state");
            await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            logger.LogError(ex, "Stage failed {OrderId} stage {Stage}", work?.OrderId, work?.Stage);
            var terminal = !IsTransient(ex) || args.Message.DeliveryCount >= 5;
            if (order is not null && etag is not null)
            {
                // Reread: a commit could have succeeded before message settlement failed.
                var persisted = await store.ReadAsync(order.Id, args.CancellationToken);
                if (work is not null && persisted.Value.IsStale(work))
                {
                    await args.CompleteMessageAsync(args.Message, args.CancellationToken);
                    return;
                }
                if (persisted.ETag != etag) throw;
                var failed = persisted.Value;
                failed.TransientFaultConsumed |= order.TransientFaultConsumed;
                failed.Events.AddRange(order.Events.Skip(failed.Events.Count).Where(e => e.Kind == "tool.pending"));
                failed.Status = terminal ? "DeadLetter" : "Retry";
                failed.Error = ex.Message;
                failed.RunningWorker = null;
                failed.AddEvent(((Elf)failed.NextStage).ToString(), terminal ? "deadletter" : "retry", ex.Message, WorkerId);
                await store.ReplaceAsync(failed, etag, args.CancellationToken);
            }
            if (terminal)
                await args.DeadLetterMessageAsync(args.Message, "StageFailed", ex.Message[..Math.Min(ex.Message.Length, 1024)], args.CancellationToken);
            else
            {
                string? retryAfter = null;
                if (ex is ClientResultException model && model.GetRawResponse() is { } response)
                    response.Headers.TryGetValue("Retry-After", out retryAfter);
                var delay = RetryDelay(args.Message.DeliveryCount, ex is ClientResultException { Status: 429 }, retryAfter);
                logger.LogWarning("Retrying {OrderId} after {DelaySeconds}s; server Retry-After hint: {RetryAfter}",
                    work?.OrderId, delay.TotalSeconds, retryAfter);
                await Task.Delay(delay, args.CancellationToken);
                await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
            }
        }
        finally { activity?.Dispose(); Interlocked.Decrement(ref active); }
    }

    public static TimeSpan RetryDelay(int attempt, bool modelThrottled, string? retryAfter)
    {
        if (!modelThrottled) return TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt)));
        var seconds = 60d;
        if (int.TryParse(retryAfter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var requested) && requested > 0)
            seconds = Math.Max(seconds, requested);
        else if (DateTimeOffset.TryParse(retryAfter, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            seconds = Math.Max(seconds, (date - DateTimeOffset.UtcNow).TotalSeconds);
        return TimeSpan.FromSeconds(Math.Min(90, seconds + Random.Shared.NextDouble() * 3));
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        DemoTransientException => true,
        OperationCanceledException => true,
        HttpRequestException => true,
        ServiceBusException sb => sb.IsTransient,
        CosmosException cosmos => (int)cosmos.StatusCode is 408 or 429 or >= 500,
        RequestFailedException azure => azure.Status is 408 or 429 or >= 500,
        ClientResultException model => model.Status is 408 or 429 or >= 500,
        _ => false
    };
}
