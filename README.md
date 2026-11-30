# North Pole Dispatch: Azure architecture lab

Five Santa-themed Microsoft Foundry agents demonstrate the five Azure
Well-Architected Framework pillars:

| Pillar | Live scenario |
| --- | --- |
| Performance efficiency | Queue ten letters and scale consumers |
| Reliability | Break Wren, inspect the DLQ, recover the same order |
| Security | Validate private Cosmos access and block a prompt attack |
| Operational excellence | Trace a letter and reject duplicate work |
| Cost optimization | Compare worker concurrency with model capacity |

## Deploy and present

Prerequisites: Git, Azure CLI, azd, and a subscription with model quota and
permission to create resources and role assignments.

**Deployment and usage incur Azure consumption costs. This demo has no sign-in:
anyone who can reach its public URL can view and operate it. Use fictional data
in a dedicated lab environment and remove it after the session.**

```powershell
git clone https://github.com/petender/north-pole-dispatch-architecture.git
cd north-pole-dispatch-architecture
az login
azd auth login
azd env new northpole-architecture --location centralus
azd up
```

For an existing local environment, use `azd env select northpole-architecture`
instead of `azd env new`. ACR builds the container remotely.

Open the deployed URL, choose **Guided WAF lab**, and follow the
[step-by-step demo guide](azure-admin.md). There is no token or agent setup.
**Dispatch console** provides the same actions for free-form demonstrations.

## Validate

With .NET 10 and PowerShell 7:

```powershell
dotnet test .\tests\NorthPole.Architecture.Tests
.\scripts\Test-Azure.ps1
```

The Azure check verifies direct API access, queue backlog, ten correct
deliveries, DLQ recovery, retry, duplicate rejection and Prompt Shields.

## Implementation

Foundry prompt agents run behind a C# host on Container Apps. Service Bus carries
work between stages; Cosmos stores order checkpoints and an atomic outbox.
Content Safety screens intake; Application Insights correlates execution.
Cosmos uses a private endpoint and VNet-integrated hosting.

See the [infrastructure](infra/resources.bicep),
[worker](src/NorthPole.Architecture/LetterWorker.cs), and
[outbox store](src/NorthPole.Architecture/CosmosStore.cs).

## Clean up

```powershell
azd down --purge --force --environment northpole-architecture
```
