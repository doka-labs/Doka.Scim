# Limit the rate of SCIM searches

The HTTP search routes parse the request to determine which budgets apply before
running the database search. A SCIM error during input parsing goes through
ordinary search admission. For password comparisons, the provider checks the
transport and comparison grant before acquiring the applicable budgets. GET,
HEAD and POST, root and resource-type routes, cursor and offset pages,
count-only requests and retries share the same active ledgers. The caller's
channel, narrowed by a registered access resolver, supplies the tenant, source
and stable client identity. Credential rotation must preserve that identity.

`AddScimResourceStore<TContext>` provides the installation coordinator on the
application's migrated database. All replicas of one logical installation use
the same SCIM table prefix, `Installation` value and policy generation. The host
can register a policy at startup with the following code.

```csharp
builder.Services.AddScimSearchRate(new ScimSearchRateOptions
{
    Installation = "employee-directory",
    PolicyRevision = 1,
    Client = new(10, 5, TimeSpan.FromSeconds(1)),
    Aggregate = new(100, 50, TimeSpan.FromSeconds(1)),
});
```

The example shows the default capacities and replenishment rates. A new client
can use ten immediately available units. Five more units are earned per second,
up to capacity. All clients together start with one hundred units and earn fifty
per second. These are product settings. Evaluate throughput, coordination
latency, queue behavior, client impact and failure handling on the target
installation. The SQL coordinator serializes the short accounting exchanges at a
database-owned row and reads the affected budget partitions. Deployments must
sustain the corresponding database writes. [RFC 9865 section
5.3](https://www.rfc-editor.org/rfc/rfc9865.html#section-5.3)

## Set the budgets

- `Acquisition` defaults to atomic debit of the installation and client ledgers.
  `ClientOnly` and `InstallationOnly` select one budget. `ClientFirst` and
  `InstallationFirst` retain the first debit on failure of the second, including
  when a waiting request times out. A polling waiter carries the originally
  charged portion forward.
- `InstanceBudgets` and a stable, unique `Instance` identify independent
  per-instance quotas in the coordinated repository. A restarted process uses
  its previous identity. For a common quota, direct every entry route and every
  participating replica to the same coordinator.
- `TokenBucket` computes fractional replenishment by elapsed ticks before each
  decision. `DiscreteTokenBucket` makes replenishment available at period
  boundaries. `InitialCredit` selects an empty or partially filled new bucket.
  The default is full. `FixedWindow` enforces `Capacity` per UTC-aligned period.
  `SlidingWindow` accounts for a rolling set of equally sized time segments.
  Both window options use `Period` and `Capacity`.
- A trusted, deterministic `Weight` can assign positive permit costs before any
  search begins. Set `MaximumWeight` to the greatest possible cost and ensure
  every active budget can cover it. Validate the complete classification,
  including equivalent GET and POST forms. Use previously established server
  information for weights. Ordinary requests cost one permit.
- An explicit `AllowWaiting` grants up to `QueueCapacity` waiting positions,
  default fifty, for at most `MaximumWait`, default one second. The first
  admission into the queue fixes the wait, which each host measures with its own
  monotonic clock. A position whose host stopped is removed after another host
  has watched it for its whole wait. The operation time limit of the request
  also ends a wait. `NewestFirst` changes
  the default FIFO selection. Full queues protect existing waiting positions.
  Head-of-line blocking can occur with mixed costs. `InstanceQueue` permits
  per-instance waiting order while keeping shared token budgets. Waiting and
  polling precede acquisition of active-work capacity.
- `PolicyRevision` is a strictly increasing host configuration generation for
  changes to the temporal contract. Existing credit is carried across compatible
  changes and clamped to the new capacity. Changes of budget scope start
  previously active budget domains conservatively. All serving hosts must
  receive the new policy and agree on its scope and limits. Retire old hosts and
  qualify the transition, including existing queues.
- Credit is earned by the wall clock of the replica that serves the search, so
  keep the clocks of all replicas synchronized. A replica whose clock is ahead
  grants the credit of the difference once; the others earn nothing until their
  clocks catch up. The periods of a discrete bucket start at the last instant
  that earned credit.
- A confirmed exhausted rate budget produces a SCIM 429 response with
  `Cache-Control: no-store`. Active-work capacity has its own admission step and
  503 response. An external retry is a new timed request. Acquired credit
  remains consumed after a client error, disconnect or failed search.
  `CorrectBeforeExecution` can approve a narrowly evidenced provider-side
  failure at the later active-work acquisition step. The host must recognize
  that specific pre-execution cause and enforce an independent limit on
  corrected failures. A request can receive at most one such correction in its
  original budget and policy generation. [RFC 6585 section
  4](https://www.rfc-editor.org/rfc/rfc6585.html#section-4)

## Handle coordination failures and delegate enforcement

A missing, corrupt or unverifiable accounting dependency prevents protected
search work. Failure to acknowledge a possibly committed exchange must preserve
the unknown outcome. Restore the authoritative budget state and the migration
seed when recovering the database. Prevent stale backup restoration from
reintroducing a previously spent reserve. Budget cells hold opaque digests and
accounting state. They remain available across process restarts. A host prunes
ended waiting positions when it accesses the queue.

`ScimSearchHosting.InspectAsync` returns the effective policy in the row
`search.rate`. It names the installation, the policy revision, the charging
order, the budgets with their algorithms and scope, and the queue.

A host can explicitly qualify a finite emergency contract. It needs a distinct
persistent instance repository, bounded client and aggregate policies, and an
absolute expiration. It also needs a trusted callback verifying return to the
shared coordinator. Register an independent host context and its migrated
schema, call `AddScimSearchRateStorage<EmergencyContext>("emergency-search")`,
and resolve its `IScimSearchRateStorage` through the keyed service in
`ScimSearchRateEmergency.Storage`. This repository must remain independent of
the relevant shared failure. The emergency transition is only eligible on a
known coordination fault with proven non-acquisition. A durable marker preserves
emergency operation across restarts. Existing substitute credit survives
repeated outages. Emergency entry and recovery emit host events 4010 and 4011.
Instance substitutes can consume permits independently while the shared service
is degraded. Qualify the resulting aggregate exposure for all participating
instances.

A host can choose `GatewayAdmission` when its existing gateway enforces the
contract on every protected route. The callback must verify actual prior
admission using a trusted integration, including the original actor, tenant,
source, route, policy and request. A freely supplied header is insufficient.
Verified gateway admission avoids a second native charge. Failure to verify
coverage receives SCIM 503. Gateway-originated errors follow the gateway's own
response policy. Configure routing and authentication to close direct paths that
bypass this integration.

`Weight`, `GatewayAdmission` and `ScimSearchRateEmergency.MayReturnToShared`
receive the `ScimOperationContext` of the search, so every channel uses the same
callbacks. Over HTTP, `GetHttpContext()` on that context returns the request;
other channels return null.

The native path consumes a framework `PartitionedRateLimiter` with an
asynchronous installation-backed exchange. A default framework in-memory limiter
cannot by itself enforce a shared quota across multiple processes. The product
uses separate ledgers and queues for temporal limits and simultaneous active
work. [ASP.NET Core rate
limiting](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0)

## Budget password equality candidates

The comparison budget belongs to the calling provisioning client. A 429
indicates that this client or its installation exhausted an allowance. It does
not identify a failed login by a particular user. Keep end-user login counters
and temporary account locks in the identity service that verifies the login.
Changing a provisioned user's `active` field in response to a SCIM search would
affect the wrong principal. A host that offers interactive password login can
select temporary delays, lockout or additional human verification according to
its login policy. [RFC 7644 section
7.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.7)

The built-in provider recognizes string equality on the core User password
before evaluating the filter. Configure
`ScimSearchRateOptions.CanComparePassword` with a trusted host decision for the
current authenticated actor, tenant and source. Reading users or assigning
passwords grants no comparison authority. Send sensitive literals in a POST
SearchRequest body. Configure reverse proxies and host request logging to
exclude raw request targets and bodies on these routes.

`CandidateClient` defaults to 100 units of capacity with 10 units per minute of
replenishment. `CandidateAggregate` defaults to 100 units of capacity with 100
units per minute for the installation. Every syntactic occurrence consumes a
unit, including repeated candidates and occurrences under negation. Each HTTP
call also consumes its applicable ordinary search weight. Local EF search uses
the same candidate coordinator and omits the HTTP search charge. Register the
trusted policy through `AddScimSearchRate` on the service collection used to
resolve the EF search service.

After the quota coordinator confirms the debit, admission rechecks the
comparison grant. HTTP admission also resolves the current search grants for
the requested collections. A grant withdrawn during acquisition yields 403
for an HTTP search, 400 for a local search, and an audit denial. The
committed debit remains consumed.

The `CandidateOrder` option defaults to `ScimPasswordBudgetOrder.Atomic`. A
refusal for insufficient credit leaves other participating balances intact.
`SearchFirst` and `CandidatesFirst` retain the first successful charge when the
other budget refuses. Event 1645 records tenant, source, actor, number of
occurrences and the admission outcome. Admission status 200 denotes a charged
attempt. The current EF search implementation supports no password comparison,
because the production password equality index is still pending. It answers 400
with `invalidFilter` after a successful admission and also to a caller without
the comparison grant. Configuring the comparison grant or increasing the quota
alone cannot enable a successful lookup. A depleted budget returns 429. A query
rejected by the sensitive-URI policy returns 403. The gateway callback attests
general search admission. Explicit `SearchFirst` gateway integration retains the
previously attested charge and checks the same native candidate ledger. Atomic
or candidate-first gateway operation needs stronger coordination than an
attestation of prior admission and fails closed. Existing emergency search
reserves do not grant candidate credit.
