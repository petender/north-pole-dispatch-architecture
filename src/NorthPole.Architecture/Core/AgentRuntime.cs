using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.AI.Projects.Agents;
using Azure.Identity;
using Microsoft.Extensions.Options;
using OpenAI.Responses;

namespace SantaWorkshop;

public interface IAgentRuntime
{
    Task<string> EnableAsync(Elf elf, CancellationToken cancellationToken);
    Task<AgentRun> RunAsync(Elf elf, Fulfillment transaction, Action<ToolTrace> onTool, CancellationToken cancellationToken);
}

public sealed class PresenterAccess(IOptions<WorkshopOptions> options, IWebHostEnvironment environment)
{
    public bool LocalUnlocked => environment.IsDevelopment() && string.IsNullOrEmpty(options.Value.PresenterPassword);

    public bool Verify(string password)
    {
        if (string.IsNullOrEmpty(options.Value.PresenterPassword)) return LocalUnlocked;
        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(password)),
            SHA256.HashData(Encoding.UTF8.GetBytes(options.Value.PresenterPassword)));
    }
}

public sealed class ModelBudget(IOptions<WorkshopOptions> options)
{
    private int calls;
    public void Consume()
    {
        if (Interlocked.Increment(ref calls) > options.Value.MaxModelCalls)
            throw new InvalidOperationException("Workshop model-call budget exhausted. Stop and review costs before restarting the web host.");
    }
}

public sealed class FoundryRuntime(IOptions<WorkshopOptions> options, ModelBudget budget) : IAgentRuntime
{
    private readonly AIProjectClient project = new(new Uri(options.Value.ProjectEndpoint), new DefaultAzureCredential());
    private readonly Dictionary<Elf, ProjectsAgentVersion> versions = [];
    private readonly SemaphoreSlim enableLock = new(1, 1);

    public async Task<string> EnableAsync(Elf elf, CancellationToken cancellationToken)
    {
        await enableLock.WaitAsync(cancellationToken);
        try
        {
            if (versions.TryGetValue(elf, out var existing)) return existing.Version;
            var spec = AgentCatalog.Get(elf);
            var definition = options.Value.UseCompletedLessons
                ? spec.CreateDefinition(options.Value.ModelDeployment)
                : AgentLessons.Get(elf, options.Value.ModelDeployment)
                    ?? throw new InvalidOperationException($"Implement {elf} in AgentLessons.cs and redeploy before enabling.");
            ProjectsAgentVersion version = await project.AgentAdministrationClient.CreateAgentVersionAsync(
                spec.Name, new(definition), cancellationToken: cancellationToken);
            versions.Add(elf, version);
            return version.Version;
        }
        finally { enableLock.Release(); }
    }

    public async Task<AgentRun> RunAsync(Elf elf, Fulfillment transaction, Action<ToolTrace> onTool, CancellationToken cancellationToken)
    {
        ProjectsAgentVersion version;
        await enableLock.WaitAsync(cancellationToken);
        try
        {
            version = versions.TryGetValue(elf, out var enabled) ? enabled
                : throw new InvalidOperationException("Create this agent version before invoking it.");
        }
        finally { enableLock.Release(); }
        var client = project.ProjectOpenAIClient.GetProjectResponsesClientForAgent(new AgentReference(version.Name, version.Version));
        var context = JsonSerializer.Serialize(new
        {
            trustedOrder = new { transaction.Id, transaction.Letter.ChildName, transaction.Letter.HouseId },
            untrustedLetter = transaction.Letter.Text,
            catalogue = WorkshopData.Toys.Select(t => new { t.Id, t.Name, t.WeightKg, stock = transaction.Stock[t.Id] }),
            transaction.Wishlist, transaction.Reserved, transaction.Gifts, transaction.Loaded
        });
        var request = new CreateResponseOptions();
        request.InputItems.Add(ResponseItem.CreateUserMessageItem(context));
        request.ToolChoice = ResponseToolChoice.CreateRequiredChoice();
        var traces = new List<ToolTrace>();
        for (var turn = 0; turn < 4; turn++)
        {
            budget.Consume();
            ResponseResult response = await client.CreateResponseAsync(request, cancellationToken);
            if (response.Status != ResponseStatus.Completed)
                throw new InvalidOperationException($"Foundry response did not complete: {response.Status}.");
            var calls = response.OutputItems.OfType<FunctionCallResponseItem>().ToArray();
            if (calls.Length == 0)
            {
                if (traces.Count == 0) throw new InvalidOperationException("Agent provided narration without calling its required tool.");
                return new(response.GetOutputText(), response.Id, traces);
            }
            request = new CreateResponseOptions { PreviousResponseId = response.Id, ToolChoice = ResponseToolChoice.CreateNoneChoice() };
            foreach (var call in calls)
            {
                if (call.FunctionName != AgentCatalog.Get(elf).FunctionName)
                    throw new InvalidOperationException($"Unexpected function: {call.FunctionName}.");
                var args = call.FunctionArguments.ToString();
                var prior = traces.SingleOrDefault(t => t.Name == call.FunctionName);
                if (prior is not null && prior.Arguments != args)
                    throw new InvalidOperationException("Agent attempted a conflicting duplicate tool call.");
                var result = prior?.Result ?? WorkshopTools.Execute(elf, args, transaction);
                if (prior is null)
                {
                    var trace = new ToolTrace(call.FunctionName, args, result);
                    traces.Add(trace);
                    onTool(trace);
                }
                request.InputItems.Add(ResponseItem.CreateFunctionCallOutputItem(call.CallId, result));
            }
        }
        throw new InvalidOperationException("Agent exceeded the four-turn tool loop limit.");
    }
}

public sealed class SimulationRuntime : IAgentRuntime
{
    public Task<string> EnableAsync(Elf elf, CancellationToken cancellationToken) => Task.FromResult("simulation");
    public async Task<AgentRun> RunAsync(Elf elf, Fulfillment transaction, Action<ToolTrace> onTool, CancellationToken cancellationToken)
    {
        await Task.Delay(850, cancellationToken);
        var arguments = elf switch
        {
            Elf.Mailroom => JsonSerializer.Serialize(new
            {
                skuIds = WorkshopData.Toys.Where(t => t.Keywords.Any(k => transaction.Letter.Text.Contains(k, StringComparison.OrdinalIgnoreCase))).Select(t => t.Id),
                unavailableWishes = Array.Empty<string>()
            }),
            Elf.Delivery => JsonSerializer.Serialize(new { houseId = transaction.Letter.HouseId }),
            _ => "{}"
        };
        var result = WorkshopTools.Execute(elf, arguments, transaction);
        var trace = new ToolTrace(AgentCatalog.Get(elf).FunctionName, arguments, result);
        onTool(trace);
        await Task.Delay(650, cancellationToken);
        return new($"SIMULATION: {AgentCatalog.Get(elf).Mission} C# guardrails passed; handoff ready.", null, [trace]);
    }
}
