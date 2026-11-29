# North Pole Dispatch: an Azure administrator's field guide

**Audience:** cloud administrators, platform engineers, Azure infrastructure teams.

The developer workshop asks, "How do I implement an elf?" This session asks:

> It is Christmas Eve. Thousands of letters arrive, Wren fails, and Santa still
> needs a correct delivery manifest. Which Azure services protect that promise,
> and how do we prove they are working?

We retain the same five specialists: **Pip / Mailroom, Wren / Warehouse,
Tinsel / Wrapping, Dash / Sleigh, Santa / Delivery**. There is no sixth agent.
Only the surrounding architecture changes.

This guide distinguishes **existing developer sample**, **implemented architecture
companion**, and **production recommendations**. Platform guidance comes only
from official Microsoft documentation, linked throughout. Service availability,
preview status, quota and portal navigation should be checked for your tenant.
Documentation was reviewed on **29 November 2026**.

## 1. Two deployments, one story

| | Developer workshop | Architecture companion |
| --- | --- | --- |
| Repository | `petender/north-pole-dispatch` | `north-pole-dispatch-architecture` |
| Main lesson | Agent definitions, tools and typed handoffs | Queueing, durability, elasticity, operations and safety |
| Hosting | Linux App Service | Azure Container Apps |
| Order state | Per-browser circuit, in memory | Cosmos DB |
| Next-stage scheduling | C# host in the browser session | Cosmos outbox -> Service Bus -> worker |
| Parallel letters | Not a production dispatch system | Competing message consumers across replicas |
| Failure demonstration | Stage rollback and manual retry | Transient retry, real broker DLQ, operator replay |
| Monitoring | On-screen activity wire and application logs | Persisted activity plus Azure Monitor/Application Insights |
| Foundry integration | Five prompt agents and Responses API | The same five prompt agents and Responses API |

The companion is an independent repository and azd environment. It does not
change the developer application's behavior. Deleting the developer Azure
environment does not delete its source or screenshots; it can be redeployed.
The companion does **not** depend on the original resource group remaining live.

## 2. What the original azd deployment creates

The original [resources template](https://github.com/petender/north-pole-dispatch/blob/main/infra/resources.bicep) is the source of truth.

| Azure resource | Santa interpretation | Actual responsibility |
| --- | --- | --- |
| Dedicated resource group | The workshop boundary | Resource lifecycle, tags, cost grouping and RBAC scope |
| Foundry account, `AIServices`, S0 | Santa's AI facility | Foundry resource boundary and child model/project resources |
| Foundry project | The workshop's agent workspace | Project endpoint and agent administration |
| `santa-model` model deployment | Shared reasoning capacity | `gpt-5.4-mini`, GlobalStandard, pinned model version |
| Linux App Service plan, B1 | The workshop's C# computer | Hosts the application process; not five separate agent servers |
| App Service web app | The animated wish desk | Blazor UI, orchestration and execution of custom C# functions |
| Managed identities | Machine credentials | App, Foundry account and project identities |
| Role assignments | Authorized access badges | App and learner access to Foundry |

The original template does **not** create Service Bus, Cosmos DB, Azure AI Search,
a storage account, private endpoints, Application Insights or an agent mesh.
The five agent versions are created later through the SDK, not as five ARM
resources during baseline provisioning.

`WORKSHOP_COMPLETED_LESSONS` chooses completed reference definitions or learner
factories. It does not change the Azure architecture or turn application
orchestration into a Foundry-managed workflow.

**Administrator checkpoint:** Open the resource group in Azure portal and compare
the deployed resource types with the template before interpreting the UI.

Microsoft background:
[Foundry agents overview](https://learn.microsoft.com/azure/foundry/agents/overview),
[SDKs and endpoints](https://learn.microsoft.com/azure/foundry/how-to/develop/sdk-overview).

## 3. What actually happens inside Foundry

### 3.1 Creating an agent is not running an agent

When the developer app enables Pip:

1. The C# server authenticates to the Foundry project with `DefaultAzureCredential`.
2. It submits a versioned definition named `santa-mailroom`.
3. That definition selects `santa-model`, contains Pip's instructions and declares
   the strict JSON schema for `submit_wishlist`.
4. Foundry returns the agent name and version. The application caches the version.
5. No letter has been processed yet.

The other four definitions follow the same pattern. Agent names are persistent
logical identities; versions identify definitions. Neither is a VM, pod or
dedicated model deployment.

In the companion, each application replica initializes its required versions.
This can create additional versions under the **same five names** after scaling
or restarting. A production release should publish and pin versions through a
deployment pipeline rather than use replica startup as its release mechanism.

### 3.2 Running Pip: the request/response boundary

```mermaid
sequenceDiagram
    participant Host as C# host / worker
    participant Foundry as Foundry prompt-agent runtime
    participant Model as Shared model deployment
    participant Tool as Local C# function
    participant State as Order state
    Host->>Foundry: Responses request, Pip name + version
    Note over Host,Foundry: Trusted house/order + quoted untrusted letter
    Foundry->>Model: Instructions + context + function schema
    Model-->>Foundry: Function request: submit_wishlist
    Foundry-->>Host: FunctionCallResponseItem
    Host->>Tool: Validate and execute on pending transaction
    Tool-->>Host: Typed result serialized as JSON
    Host->>Foundry: Function output + previous response ID
    Foundry->>Model: Continue with tool result
    Model-->>Foundry: Short handoff narration
    Foundry-->>Host: Completed response + response ID
    Host->>State: Verify required artifact, commit checkpoint
```

The custom function is **executed by our C# host**, not by a magical warehouse
inside Foundry. Foundry carries the function request/result through the Responses
conversation. It does not independently reserve a physical toy.

The normal path makes **two model responses per stage**: one to request the
function and one to narrate after its result. The sample requires a function
first and disables additional function selection for the continuation.
The host also checks completion and typed domain invariants.

The `previous_response_id` links the continuation **within this stage**. It is not
the application's next-agent scheduler and is not the order's durable checkpoint.

Microsoft reference:
[Function calling with Foundry agents](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/function-calling).

### 3.3 What "handover to Wren" means here

Pip does not autonomously discover Wren, send an A2A message or transfer a shared
conversation. The host:

1. Verifies Pip produced an accepted wishlist.
2. Commits that typed artifact.
3. Selects Warehouse as the next stage.
4. Builds a new trusted context for Wren.
5. Invokes Wren's own name/version.

In the original app, those steps occur in its session orchestration.
In the companion, the commit atomically creates a next-stage **outbox record**;
Service Bus carries the corresponding work item to a consumer.

**The on-screen wire is application/tool logging, not proof of native
agent-to-agent messaging.** This explicit ownership is valuable for an
administrator: we can identify who retries, who checkpoints, and who holds the
credentials for each side effect.

Microsoft distinguishes prompt agents, hosted agents and direct Responses usage.
Hosted-agent hosting/scaling and managed tools are useful alternatives, but
they are **not what these repositories deploy**.
See the [agent types overview](https://learn.microsoft.com/azure/foundry/agents/overview)
and [AI application design guidance](https://learn.microsoft.com/azure/well-architected/ai/application-design).

### 3.4 Where to look in the Foundry portal

1. Open [Microsoft Foundry](https://ai.azure.com/), select the correct subscription,
   resource and `santa-workshop` project.
2. Inspect **Agents** and the five specialist names. Inspect a version's model,
   instructions and tools.
3. Inspect the `santa-model` deployment and its capacity/quota.
4. Use **Traces** when Application Insights is connected to that project.
   The companion template creates that connection with project managed identity.
   If your own deployment lacks it, connect the existing Application Insights
   resource rather than create a second telemetry destination.
5. Correlate the response ID in the UI with SDK/application traces and diagnostics.

Portal labels differ between Foundry experiences. The official
[tracing setup guide](https://learn.microsoft.com/azure/foundry/observability/how-to/trace-agent-setup)
documents the connection paths. Creating an Application Insights resource alone
does not automatically connect it to a Foundry project.

## 4. The implemented Azure architecture companion

```mermaid
flowchart TD
    Browser[Presenter browser] --> API[Container Apps HTTPS API]
    API --> Safety[Azure AI Content Safety: Prompt Shields + text harms]
    Safety -->|Accepted| Cosmos[(Cosmos DB: orders and outbox)]
    Cosmos --> Dispatcher[Outbox dispatcher]
    Dispatcher --> Bus[Service Bus letters queue]
    Bus --> Consumers[Competing C# workers]
    Consumers <--> Agents[Foundry: five prompt agents / shared model]
    Consumers --> Functions[Validated local C# functions]
    Functions -->|Atomic checkpoint + next outbox| Cosmos
    Consumers -->|Permanent or exhausted failure| DLQ[Service Bus dead-letter subqueue]
    Operator[Operator fix and replay] --> DLQ
    Operator --> Cosmos
    Bus -. Backlog / KEDA .-> Replicas[Container Apps replicas: 1-3]
    API --> Monitor[Azure Monitor / Application Insights]
    Consumers --> Monitor
```

### Resources and demonstration purpose

| Resource | Implemented configuration | Demonstrate |
| --- | --- | --- |
| Foundry account/project/model | New independent resource; same five specialist contracts | Agent versions, model capacity, execution boundary |
| Container Apps environment and app | Consumption compute, HTTPS ingress, non-root container, 1-3 replicas | Replica elasticity and worker location |
| User-assigned managed identity | Used by app SDK clients and KEDA | Passwordless service access |
| Azure Container Registry | Basic; admin account disabled; remote image builds | Build/release artifact and managed identity pull |
| Service Bus namespace and queue | Standard; PeekLock; duplicate detection; max delivery count 5 | Backpressure, competing consumers, retries and DLQ |
| Cosmos DB for NoSQL | Serverless; partition per order; session consistency | Durable progress, optimistic concurrency and atomic outbox |
| VNet, Cosmos private endpoint and private DNS | VNet-integrated Container Apps; Cosmos public access disabled | Policy-compliant private data path, independent of identity |
| Content Safety resource | Prompt Shields and text harm analysis, managed identity | Real input-screening decisions |
| Log Analytics and Application Insights | Application logs, dependencies and OpenTelemetry spans | Correlation across request, stage and worker |
| Foundry Application Insights connection | Project managed identity; app/project telemetry publisher roles; local ingestion auth disabled | Agent traces and app telemetry use the same destination |
| Azure Monitor metric alert | Dead-letter count greater than zero | An actual alert condition; attach an action group for notifications |

The demo deliberately limits a bulk action to **ten letters** and handler
concurrency to **1-10 per replica**. KEDA uses queue backlog to scale between
one and three replicas. The minimum replica keeps the console and dispatcher
available; this combined app does **not** scale to zero.

The live subscription's Azure Policy automatically disabled Cosmos public
access. Rather than exempt the resource or override policy, the companion was
adapted to use a dedicated VNet, private endpoint and private DNS. That is a useful
admin lesson: correct RBAC alone cannot repair a network-path 403. The Container
Apps environment must be VNet-integrated; a private endpoint without a reachable
route and working DNS is not sufficient.

**Important honesty:** The lab polls unsent outbox records every few seconds.
It implements atomic order/outbox writes, but is not the full change-feed
implementation in Microsoft's reference article. Cross-partition polling and
the recent-100 dashboard are workshop conveniences, not a production reporting
architecture.

Microsoft references:
[Competing Consumers](https://learn.microsoft.com/azure/architecture/patterns/competing-consumers),
[Container Apps scaling](https://learn.microsoft.com/azure/container-apps/scale-app),
[Cosmos transactional outbox](https://learn.microsoft.com/azure/architecture/databases/guide/transactional-out-box-cosmos).

## 5. Deploy the companion, without modifying the developer app

Use the **companion repository root**, not the original developer repository
and not a directory inside `src`.

Prerequisites: Azure CLI, azd, .NET 10 SDK, PowerShell 7, Git; permission to
provision resources and assign roles. Remote builds use ACR, so a local Docker
engine is not required when ACR Tasks is available.

```powershell
git clone https://github.com/petender/north-pole-dispatch-architecture.git
cd north-pole-dispatch-architecture
az login
azd auth login
azd env new northpole-architecture --location centralus
azd up
```

Select the intended subscription. The preprovision hook creates a random
presenter token in the ignored local azd environment. Retrieve it **locally**:

```powershell
azd env get-value ADMIN_TOKEN
```

Do not paste the token into a blog, commit, screenshot, chat or public URL.
Enter it in the app's presenter-token field. It protects both API reads and
billable write actions. It is a teaching gate, not production user identity.

If provisioning or deployment fails:

- Check resource providers, RBAC assignment permission and role propagation.
- Check the model's regional/deployment-type quota separately from app CPU quota.
- ACR remote builds need ACR Tasks eligibility; do not assume every subscription
  supports it.
- Changing infrastructure requires `azd provision`; changing application source
  requires `azd deploy web`.

Microsoft:
[azd remote builds](https://learn.microsoft.com/azure/developer/azure-developer-cli/remote-builds).

## 6. An engaging 25-minute administrator demo

Keep the operations console and Azure portal side by side.

| Minute | Console action | Azure evidence | Teaching point |
| --- | --- | --- | --- |
| 0-3 | Unlock; show five ready specialists | Resource group, Foundry Agents/model | Five definitions are not five servers |
| 3-6 | Pause consumers; post ten letters | Service Bus active messages; Cosmos order/outbox | Intake survives without immediate processing |
| 6-9 | Resume; enable ten workers per replica | Concurrent running letters; Container Apps replicas/scale rules | Worker concurrency and replica scaling are separate |
| 9-12 | Inspect a delivered letter | Cosmos checkpoint and Foundry response IDs | Durable typed handoffs, not just narration |
| 12-16 | Post a Warehouse-outage letter | Broker DLQ and metric alert | One failed order does not erase Pip or stop others |
| 16-19 | Fix injected outage + replay DLQ | Same order ID; new generation; Wren resumes | Recovery is a controlled state transition |
| 19-21 | Post one transient-fault letter | Retry event and later completion | Backoff and redelivery, not infinite retry |
| 21-23 | Run Prompt Shields probe | Actual classifier verdict and blocked/probe record | Screening is measurable, not infallible |
| 23-25 | Send duplicate work probe; open traces | No repeated domain stage; correlated logs | At-least-once delivery requires idempotent effects |

Wait until consumers actually pause before posting the backlog. Pausing drains
active handlers; it does not cancel a function halfway through execution.
KEDA checks periodically, so a short burst may complete before extra replicas
appear. Do not label a concurrency change as observed replica scale-out unless
the Azure replica count actually increases.

The outage and transient-fault controls inject **application failures**. They
do not bring down Microsoft's Foundry service.

## 7. Thousands of letters: what scales, and what does not?

### Capacity model

For `L` letters, five stages and a normal two-response tool cycle:

```text
Normal model responses >= L * 5 * 2
1,000 letters           >= 10,000 responses, before retries

Maximum active handlers = replicas * concurrency_per_replica
Average token demand     = responses_per_minute * average_tokens_per_response
```

These are planning equations, not measured throughput guarantees. Tool payloads,
prompt size, model reasoning, response length, network latency, SDK retries and
content screening affect actual demand.

**Ten Pip workers** means ten workers can concurrently invoke Pip's definition
for different orders. It does not mean ten independent model quotas. All five
specialists share `santa-model`. More replicas can therefore increase 429 errors.

The default lab deployment has capacity 50. In the demonstrated region, its
management-plane rate limits were **50 requests and 50,000 tokens per minute**.
A ten-letter batch needs at least 100 responses: it cannot all finish within
one minute at that request limit. Inspect your deployment's actual limits rather
than assume capacity units always map to the same RPM across models.

Model 429 retries wait at least 60 seconds, consider `Retry-After`, add jitter,
and cap the wait at 90 seconds within the lock-renewal budget. Other transient
failures use 2-30-second backoff. Five failed deliveries still enter the DLQ:
this is bounded recovery, not distributed quota admission or unlimited retries.
See [Microsoft's quota and rate-limit guidance](https://learn.microsoft.com/azure/foundry/openai/quotas-limits).

Measure:

- End-to-end letter latency and oldest queued-message age.
- Completion rate, retry rate and DLQ growth.
- Per-stage latency, including model and tool time.
- Model request/token demand and throttling.
- Cosmos request units and 429s; Service Bus throughput; replica CPU/memory.

Use admission control and a distributed token/request budget before expanding
worker concurrency. Reserve headroom for retries. Consider deployment capacity
or provisioned throughput only after measuring the workload and checking model
support, cost and quota.

### Where the lab deliberately stops

- The UI shows the **most recent 100 orders**, not subscription-wide totals.
- A ten-letter batch contains independent per-order transactions; the whole batch
  is not one distributed transaction. A partial API failure can leave some orders
  accepted; inspect persisted intake before resubmitting.
- Each letter has its own **demo stock** and 5 kg manifest. This proves queue and
  handoff mechanics, not shared global warehouse inventory or fleet optimization.
- Real inventory requires durable SKU-level concurrency and reservation semantics;
  no LLM or per-order checkpoint alone guarantees global stock correctness.
- Serverless Cosmos and Standard Service Bus suit this small lab. Revisit capacity,
  availability and networking tiers before production.
- The model-call guard is **per process**, resets on restart, and does not count
  all HTTP retries. It is not a subscription spending cap.

Microsoft:
[AI application design](https://learn.microsoft.com/azure/well-architected/ai/application-design),
[AI workload testing](https://learn.microsoft.com/azure/well-architected/ai/test),
[Service Bus Well-Architected guidance](https://learn.microsoft.com/azure/well-architected/service-guides/azure-service-bus).

## 8. Failure handling: protect letters, not hopeful narration

### The checkpoint/outbox transaction

An order and its next work record share one Cosmos logical partition.
The worker writes the updated order and next-stage outbox in a transactional
batch, with an ETag condition on the order.

If the write fails, neither checkpoint nor next outbox commits. If the dispatcher
sends to Service Bus and crashes before marking the outbox sent, it can resend
the same stable message ID. Broker duplicate detection helps within its configured
window; the worker also checks persisted stage/generation.

The work message contains an order ID, stage, generation and trace context—not
the whole letter as a queue payload.

### Failure matrix

| Failure | What happens | Administrator response |
| --- | --- | --- |
| Model/network timeout or transient 429/5xx | Pending stage is discarded; bounded backoff and message redelivery | Check dependency latency/quota; lower concurrency or restore capacity |
| Warehouse domain blocker / injected poison | Terminal stage status and broker dead letter | Investigate; fix underlying data/service condition; replay deliberately |
| Worker crashes during a stage | PeekLock eventually expires; another consumer can retry | Check container logs and replica health; retained checkpoint is the recovery boundary |
| Cosmos ETag conflict | Do not overwrite another worker's state | Re-read/retry; investigate unexpected duplicate producers if frequent |
| Cosmos unavailable during commit | Message is not successfully completed | Restore dependency; allow redelivery; check checkpoint before manual action |
| Broker send fails after checkpoint | Durable unsent outbox remains | Restore Service Bus/RBAC; dispatcher retries; alert on old outbox records |
| Commit succeeds but message completion fails | Redelivery sees completed/stale work | Skip duplicate domain work and settle message |
| Content Safety unavailable at intake | API fails; no successful safety bypass | Restore safety dependency; do not quietly turn screening off |
| Malformed DLQ message | Automatic demo replay reports an error | Inspect in Service Bus Explorer; do not blindly replay every payload |

Service Bus delivery is **at least once**, not an exactly-once external-shipment
guarantee. The local domain tools can be recomputed on a copy, but a real warehouse,
payment or dispatch API needs its own idempotency key and durable side-effect
protocol. Inference itself may repeat and incur additional cost.

Microsoft:
[Locks and settlement](https://learn.microsoft.com/azure/service-bus-messaging/message-transfers-locks-settlement),
[Dead-letter queues](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-dead-letter-queues),
[Transactional outbox](https://learn.microsoft.com/azure/architecture/databases/guide/transactional-out-box-cosmos).

## 9. Observe, investigate, repair

### Three views, three purposes

1. **Application wire:** teaching-oriented persisted events, tool arguments/results,
   stage commits, response IDs and worker names.
2. **Azure Monitor/Application Insights:** application spans, dependency calls,
   structured logs, failures and durations.
3. **Foundry project traces/evaluations:** agent-oriented inspection, after the
   telemetry resource is connected to that project.

The companion explicitly enables the .NET SDK's **preview GenAI tracing** and
exports its application activity source plus `Azure.AI.Projects.*` sources.
GenAI message-content recording remains disabled. The fictional tool data is
still deliberately present in Cosmos and the on-screen wire—turning off telemetry
content recording does not remove application logging or persisted data.

The companion's Foundry project connection uses `ProjectManagedIdentity`.
The project and application identities have **Monitoring Metrics Publisher**
on the same Application Insights resource, whose local authentication is
disabled. The application exporter also uses a token credential. A connection
string identifies the destination; it is not used as an authorization bypass.
See [Microsoft's Entra trace-ingestion guide](https://learn.microsoft.com/en-us/azure/foundry/observability/how-to/trace-ingestion-entra-authentication).

Microsoft:
[.NET agent SDK tracing](https://learn.microsoft.com/dotnet/api/overview/azure/ai.projects.agents-readme?view=azure-dotnet),
[Foundry tracing setup](https://learn.microsoft.com/azure/foundry/observability/how-to/trace-agent-setup).

### Useful Azure portal steps

1. Service Bus -> `letters` -> **Service Bus Explorer**: inspect active and
   dead-letter messages; inspect reason, delivery count and correlation ID.
2. Cosmos DB -> **Data Explorer** -> `northpole` -> `operations`: from a client
   with access to the lab VNet, filter by order partition and inspect `kind = order`
   and `kind = outbox`. Public-browser data-plane access is intentionally blocked;
   the operations console reaches Cosmos through the VNet-integrated backend.
3. Container Apps -> **Revisions and replicas**: inspect replicas; inspect
   the queue scale rule; open console/system logs.
4. Application Insights -> **Transaction search / Logs**: follow a letter.
5. Azure Monitor -> **Alerts**: inspect `northpole-deadletters`.
   The template deploys the condition but **no notification action group**.
   Attach your approved email/on-call/webhook action group separately.

Example Application Insights KQL:

```kusto
traces
| where timestamp > ago(30m)
| where message contains "Stage committed"
| extend orderId = tostring(customDimensions.OrderId),
         stage = tostring(customDimensions.Stage),
         worker = tostring(customDimensions.Worker)
| project timestamp, orderId, stage, worker, operation_Id, message
| order by timestamp desc
```

```kusto
dependencies
| where timestamp > ago(30m)
| summarize calls=count(), failures=countif(success == false),
            p95=percentile(duration, 95) by target, name
| order by failures desc
```

When querying the workspace rather than the Application Insights resource,
the corresponding tables are `AppTraces` and `AppDependencies`, with
workspace column names. Confirm the actual schema and custom-dimension names
in your telemetry before saving a dashboard.

### A Wren incident runbook

1. Identify the affected **order ID**, current stage, generation and last commit.
2. Inspect the DLQ reason and response/dependency failures.
3. Separate service outage, RBAC/401/403, quota/429, bad input and domain shortage.
4. Restore the actual dependency or correct the data; never repair by inventing
   a green card or editing a receipt.
5. Verify previous stages remain committed.
6. Replay with a new work generation only after the condition is resolved.
7. Confirm one final exact-house receipt and no duplicate reservation/delivery.
8. Review alerting, retry thresholds and the incident's cost impact.

## 10. Security and guardrails: several layers, different jobs

| Layer | Santa application | What it does not prove |
| --- | --- | --- |
| User authorization | Demo presenter token gates APIs | Not Entra sign-in, per-user authorization or production access control |
| Service identity | Managed identity + resource RBAC | A broad permitted identity can still perform harmful allowed operations |
| Network boundary | HTTPS ingress; Cosmos private endpoint/DNS; key-based service auth disabled | Foundry, Service Bus and Content Safety endpoints are still public |
| Input screening | Content Safety Prompt Shields + text harm classification | Not a guarantee that every prompt attack is detected |
| Agent contract | Untrusted letter separated from trusted fields; one strict function schema | Schema correctness is not business-intent correctness |
| Tool validation | Known SKUs, stock, labels, capacity and exact destination | Not a substitute for authorization at real downstream systems |
| Durable orchestration | ETags, checkpoints and stale-work checks | Not exactly-once effects in unrelated external systems |
| Evaluation | Known scenarios, failure tests and adversarial probes | One successful demo is not a production safety assessment |

The companion calls Prompt Shields on the **untrusted letter**, not on the
trusted system instructions. It also screens text harms before normal batch
intake. A detected attack or medium/high content-harm classification blocks
that intake. Safety service errors fail closed.

The probe action shows the **actual returned verdict**. It records `Blocked` or
`ProbeAllowed`, and never queues the probe even if the classifier allows it.
That is intentional: we demonstrate detection without relying on it as our
only control.

### Foundry guardrails versus application screening

Foundry supports model/agent guardrails, but controls and intervention points
have different applicability and preview status. Current Microsoft guidance
identifies agent tool-call/tool-response content-safety controls as preview.
Hosted-agent egress controls do not automatically govern this application's
custom C# tools running in Container Apps.

No custom Foundry guardrail assignment is claimed by this template. Review the
model/agent's effective default configuration in the portal. Assigning a custom
agent guardrail can override the model guardrail rather than simply add to it.
Configure and evaluate the effective policy deliberately.

Microsoft:
[Guardrails and controls](https://learn.microsoft.com/azure/foundry/guardrails/guardrails-overview),
[Prompt Shields](https://learn.microsoft.com/azure/ai-services/content-safety/quickstart-jailbreak),
[Region availability](https://learn.microsoft.com/azure/ai-services/content-safety/region-availability).

### Production hardening priorities

- Replace the shared token with **Microsoft Entra authentication and explicit
  operator roles**; separate read-only observers from replay/scaling operators.
- Split API, dispatcher and workers into independent deployment/identity boundaries.
  The combined lab identity has Service Bus Data Owner because it also reads broker
  runtime properties. Production senders/receivers should get narrower roles.
- Narrow Foundry/project and Cosmos scopes; separate agent-release permissions
  from agent-execution permissions where supported.
- Extend the implemented Cosmos private data path to supported private
  connectivity for other services, and add controlled outbound routes.
  Check the exact agent setup/tool/network support combination.
- Use approved secret storage, rotation, audit records and secure CI/CD identities.
- Do not accept real child information. Define retention, deletion, redaction,
  access review and data-residency requirements before using real data.
- Treat `GlobalStandard` as a deployment type with its own processing-residency
  implications; a resource in Central US does not by itself promise all inference
  remains in Central US.
- Apply policy/evaluation to tool inputs, retrieved content and outputs where
  appropriate; this lab's explicit standalone screening is intake-only.

Microsoft:
[Foundry RBAC](https://learn.microsoft.com/azure/foundry/concepts/rbac-foundry),
[Agent private networking](https://learn.microsoft.com/azure/foundry/agents/how-to/virtual-networks),
[Container Apps VNet integration](https://learn.microsoft.com/en-us/azure/container-apps/vnet-custom),
[Cosmos private endpoints](https://learn.microsoft.com/en-us/azure/cosmos-db/how-to-configure-private-endpoints).

## 11. Use the AI Well-Architected Framework as the session backbone

| Pillar | Santa question | Implemented demonstration | Production next step |
| --- | --- | --- | --- |
| Reliability | Does one failed elf lose a letter? | Checkpoint, retry, outbox and DLQ replay | External idempotency, region failure tests, recovery objectives |
| Security | Can a letter change Santa's rules or house? | Prompt Shields, strict tools, trusted destination, managed identity | Entra authorization, private networking, evaluations and audit |
| Cost optimization | Does scaling consume unlimited cocoa? | Ten-letter batch and bounded handlers | Distributed admission budget, token cost dashboards, spend alerts |
| Operational excellence | Can the on-call team explain a stuck order? | Order ID, response ID, worker, logs and alert condition | Action groups, SLO dashboards, version rollout/rollback and runbooks |
| Performance efficiency | Can we absorb Christmas Eve demand? | Queue-based load leveling and KEDA | Token-aware throughput, partitioning, independent service scaling |

The design is intentionally **sequential within an order** and parallel across
orders. Dynamic routing, fan-out/fan-in, agent-as-orchestrator and hosted-agent
patterns are valid alternatives when the business problem needs them. Do not
add autonomous coordination just to increase the agent count.

Microsoft's AI guidance recommends validating the whole agentic flow, including
tools, safety, failure behavior and token-level performance—not just whether
an LLM response sounds convincing.

Official starting points:

- [Well-Architected AI workload guidance](https://learn.microsoft.com/azure/well-architected/ai/)
- [Application design for AI workloads](https://learn.microsoft.com/azure/well-architected/ai/application-design)
- [Test and evaluate AI workloads](https://learn.microsoft.com/azure/well-architected/ai/test)
- [Dynamic AI agents at scale pattern](https://learn.microsoft.com/azure/architecture/solution-ideas/articles/ai-agents-at-scale)

## 12. Clean up and repeat responsibly

From the **companion repository root**:

```powershell
azd down
```

Review the confirmation and delete only this lab's resources. Do not target a
shared resource group or infer that an `azd down` in another repository selects
the correct environment.

The lab retains Cosmos items for seven days by default and Log Analytics data
for 30 days. Those are workshop settings, not a complete compliance policy or a
backup/disaster-recovery plan. Resource soft-delete behavior can outlast
resource-group deletion; check service-specific recovery/purge requirements.

**Closing message for the audience:** Foundry gives Santa managed agent
capabilities. Azure architecture gives the workload durable letters, controlled
scale, observable failures and recoverable operations. A correct handoff is a
verified state transition—not just an elf saying "Ho ho, done."
