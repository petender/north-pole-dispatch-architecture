# North Pole Dispatch: the Azure architecture edition

The same five Santa specialists, surrounded by a demonstrable Azure platform:
**Microsoft Foundry, Service Bus, Cosmos DB, Container Apps, Content Safety
and Azure Monitor**.

Start with the [Azure administrator field guide](azure-admin.md). It explains
what runs inside Foundry, what the C# host owns, and how to map this scenario to
Microsoft's Well-Architected AI guidance.

This repository is independent of the
[developer workshop](https://github.com/petender/north-pole-dispatch).
It reuses the five prompt-agent instruction/tool contracts, not that workshop's
live Azure resources. All agents are implemented; there are no learner factories
to fill in for this demonstration.

## Deploy

From this repository's root, with Azure CLI, azd and PowerShell 7:

```powershell
az login
azd auth login
azd env new northpole-architecture --location centralus
azd up
```

Choose your subscription. You need model quota and permission to create the
resources and role assignments. ACR remote builds build the container in Azure.
Provisioning and usage incur Azure charges.

Retrieve the token locally with `azd env get-value ADMIN_TOKEN`; enter it in
the app's presenter-token field. **Do not commit or share the token.**

## Demonstrate

1. Open **Dispatch console** and unlock.
2. Pause consumers, then **Post 10 letters in bulk**. Inspect Service Bus backlog.
3. Resume and **Enable 10 workers / replica**. Inspect concurrent letter stages.
4. Inspect a completed order's persisted tool results and response IDs.
5. **Post letter with Warehouse outage**; inspect the real broker DLQ.
6. **Fix injected outage + replay DLQ**; the same order resumes from Wren.
7. Exercise a transient fault and the duplicate-work probe.
8. Run the actual Azure Prompt Shields probe.
9. Open **Architecture lab** for action cards and official Microsoft references.
10. Inspect Container Apps replicas, Cosmos records and Application Insights.

Five agent names do not mean five servers. Handler concurrency and KEDA replica
scaling are separate. A short batch might finish before KEDA adds replicas;
observe Azure rather than assume scale-out.

The default deployment's observed limit is 50 model requests per minute, while
ten complete letters need at least 100 responses. Allow a few minutes for the
batch; quota-aware retries are visible in the wire. Raising concurrency alone
does not remove this limit. See the guide's capacity-planning section.

## Validate

```powershell
dotnet test .\tests\NorthPole.Architecture.Tests
.\scripts\Test-Azure.ps1
```

The Azure test runs a ten-letter batch, a poison/recovery sequence, a transient
failure, a duplicate-work probe and a Prompt Shields probe. It consumes real
tokens. It verifies persisted stage outcomes, not the wording of model narration.

### Verified Azure run

The deployed Central US lab passed all of the Azure checks above and nine local
regression cases. Each of the ten bulk letters completed five stages, delivered
two gifts weighing 1.6 kg, and retained its exact trusted destination.
The run observed seven simultaneously running orders and two Container Apps
replicas; these are observations, not throughput guarantees.

The actual broker DLQ/replay, transient retry, duplicate checkpoint and blocked
Prompt Shields probe were verified. Application Insights received real SDK
agent spans, correlated application stages and failure telemetry. Cosmos was
reached through its approved private endpoint with public access disabled.

## Architecture boundaries

- Five Foundry prompt agents; application-orchestrated handoffs, not autonomous A2A.
- Cosmos transactional order/outbox writes and ETag checks; dispatcher polls unsent
  records. It does not implement the Cosmos change-feed reference architecture.
- Service Bus PeekLock, duplicate detection and stale stage/generation rejection.
- Real tool side effects remain local fictional domain operations; external systems
  would need their own idempotency and transactional reservation design.
- Per-letter demo stock and 5 kg manifests, not a globally shared toy warehouse.
- Ten letters maximum per batch; 1-10 handlers per replica; 1-3 replicas.
- Cosmos serverless/single region, private endpoint/private DNS and VNet-integrated
  Container Apps; other service endpoints remain public with local key auth off.
- Seven-day Cosmos TTL, 30-day workspace retention.
- Shared presenter token, not production Entra user authorization.
- Model-call budget is per process, not a financial cap.
- Telemetry exports application and preview SDK GenAI spans. Message-content tracing
  is off; fictional tool details still appear in persisted application events.
- The DLQ alert has no notification action group; add your approved on-call routing.

See [the infrastructure](infra/resources.bicep),
[worker](src/NorthPole.Architecture/LetterWorker.cs) and
[outbox implementation](src/NorthPole.Architecture/CosmosStore.cs).

## Clean up

```powershell
azd down
```

Review the confirmation. Delete only this companion's lab environment.
