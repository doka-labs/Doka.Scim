---
id: D-030
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Temporal rate limits on SCIM searches: budgets, scope, algorithm, defaults, charging, waiting and coordination failure"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-030 -- Limit searches with coordinated token buckets

## Context and Problem Statement

RFC 9865 section 5.3 names denial of service through cursor requests as an
availability risk. It recommends rate limiting the volume and cadence of cursor
requests. RFC 6585 defines HTTP 429 for a client that sent too many requests.
Neither says how a provider measures the rate. Open are the scope (per client or
all clients, per process or per installation), the algorithm and the numbers.
Also open are when a request is charged and whether it can wait. The same holds
for the case that the shared accounting is unreachable. The admission budget of
[D-003](D-003-admit-work-per-host-with-an-optional-shared-budget.md) limits
simultaneous work, not work over time.

How does the provider limit searches over time?

## Decision Drivers

- One client cannot use up the search capacity of all others, and all clients
  together cannot overload the installation.
- A limit means the same across all replicas of one installation.
- A failure of the shared accounting never silently lifts the limit.
- Charges are decided before any protected search work and cannot be avoided
  by failing or cancelling a request.
- An existing gateway that already enforces limits can be used instead.

## Considered Options

- Coordinated token buckets per client and for the installation, charged
  before the search, without waiting by default
- In-memory per-process limiters from the framework only
- No temporal limit; rely on the admission budget

## Decision Outcome

Chosen option: "Coordinated token buckets per client and for the installation,
charged before the search, without waiting by default", because it limits each
client and the installation as a whole with the same numbers on every replica.
It refuses work when the limit cannot be proven.

The provisions of this decision are:

- The native ASP.NET Core rate limiting integration of the provider is the
  default. A qualified existing gateway can take over through
  `GatewayAdmission`. It must verify the actual prior admission of the same
  request. An unverifiable gateway admission returns HTTP 503.
- Two budgets apply by default: one for each stable client identity within
  its tenant and source, and one for the installation. Both are coordinated
  across all replicas of one installation; per-instance budgets are an
  explicit alternative.
- New requests need proven coverage of every active budget. When the
  coordination fails, protected searches are refused; a host can qualify a
  finite emergency mode with its own repository and expiry.
- Token bucket is the default algorithm; fixed window and segmented sliding
  window are explicit alternatives. A new bucket starts full; an empty or
  partial start is configurable. Replenishment is proportional to elapsed time
  up to the capacity; discrete replenishment at period boundaries is an
  alternative.
- The defaults are 10 units capacity and 5 units per second for each client. The
  installation has 100 units capacity and 50 units per second. Each value is
  configurable on its own.
- Each logical HTTP search costs one unit in each required budget; positive
  deterministic weights fixed before admission are an explicit alternative.
  The charge happens before protected SCIM work and stays consumed after a
  later failure, error or disconnect. Only a host that proves a failure before
  any search work through `CorrectBeforeExecution` gets the charge back.
- Cursor and offset searches use the same budgets. No method, page direction,
  `count=0` or empty result forms a free class.
- Both budgets are charged atomically by default. `ClientFirst` and
  `InstallationFirst` select ordered partial charging; neither order is implied.
- An exhausted budget returns HTTP 429 with `Cache-Control: no-store` and there
  is no queue by default. Explicit waiting holds up to 50 requests for at most
  one second, oldest first by default and newest first on request. It never
  displaces a waiting request. The queue follows the scope of the budgets by
  default. `InstanceQueue` keeps the queue per instance under shared budgets.
- The store keeps the length of a wait, not its end. Every host measures waits
  with its own monotonic clock and ends foreign positions the same way.
- Credit is earned by the wall clock of the host that serves the search. A host
  whose clock is ahead grants the offset once; a clock set back earns nothing
  until it catches up.
- `ScimSearchHosting.InspectAsync` reports the effective policy as `search.rate`.

### Consequences

- Good, because one client's crawl cannot starve other clients, and the
  installation limit holds however many replicas run.
- Good, because a coordination failure fails closed instead of lifting the
  limit.
- Good, because cancelled or failing requests cannot be used to probe without
  cost.
- Bad, because every protected search performs a short accounting exchange
  with the database, which adds latency and writes.
- Bad, because the queue position of a stopped host blocks others until one of
  them has watched it for its whole wait.
- Bad, because the default numbers are product settings; each installation has
  to qualify them against its own clients.

### Confirmation

Checks already performed by the tests in
`tests/Doka.AspNetCore.Scim.Tests/SearchRate`:

- `ScimSearchRateTests.Budgets` and `.Refill` return HTTP 429 beyond the client
  budget, and for a second client while the installation budget is exhausted.
  They return it one millisecond before the next credit and halfway through a
  discrete period. They also return it after a credential rotation that keeps
  the identity.
- `ScimSearchRateTests.Queue` holds waiters up to the queue capacity without
  displacing one. It admits waiters as units are earned and returns HTTP 429 at
  the maximum wait. It releases the slot of a cancelled waiter and keeps
  per-instance queues apart.
- `ScimSearchRateTests.QueueClocks` keeps waits and foreign positions correct
  when the clocks of two hosts differ or a clock is set during a wait.
  `.CreditClocks` checks the credit of hosts with different clocks.
- `ScimSearchRateTests.Failover` and `.Recovery` refuse searches when the
  storage fails without an emergency policy. They use emergency credit only
  under a valid policy. They keep HTTP 503 for an unknown commit outcome and
  accept a gateway admission only when it is attested.
- `ScimSearchRateTests.Revocation` keeps charges after revoked admissions.

## Pros and Cons of the Options

### Coordinated token buckets per client and for the installation, charged before the search, without waiting by default

- Good, because token buckets allow short bursts up to the capacity while
  bounding the long-term rate.
- Good, because the coordination makes the limits independent of replica
  count.
- Bad, because the shared accounting is one more dependency of every search.

### In-memory per-process limiters from the framework only

- Good, because no database exchange would be needed.
- Bad, because a default in-memory limiter cannot enforce a shared quota
  across processes, so the effective limit would grow with every replica.

### No temporal limit; rely on the admission budget

- Good, because there would be nothing to configure.
- Bad, because the admission budget limits simultaneous work only, so a
  client could walk every cursor of the inventory back to back.

## More Information

The options are described in
[Limit the rate of SCIM searches](../guides/search-rate.md). Password
equality searches have additional candidate budgets, recorded in
[D-032](D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md).

### Re-evaluation Triggers

- Measurements show the accounting exchange as a significant share of search
  latency.
- A supported client needs higher defaults to finish a regular full sync.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as seventeen closed
  decisions of the project specification before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The provisions name `CorrectBeforeExecution` and
  `InstanceQueue`. The shared budgets of cursor and offset searches move here
  from D-032. Behavior is unchanged.
- 2026-12-24: Waits use the monotonic clock of each host instead of a stored end
  by wall clock. Ordered charging has no implied order. `search.rate` reports the
  effective policy.

### Implementation References

- [src/Doka.Scim.Protocol/SearchRate/ScimSearchRateOptions.cs](../../src/Doka.Scim.Protocol/SearchRate/ScimSearchRateOptions.cs)
- [tests/Doka.AspNetCore.Scim.Tests/SearchRate](../../tests/Doka.AspNetCore.Scim.Tests/SearchRate)
- [docs/guides/search-rate.md](../guides/search-rate.md)

### Sources

- [RFC 9865, section 5.3, Availability](https://www.rfc-editor.org/rfc/rfc9865.html#section-5.3) (primary source; retrieved 2026-10-24). Recommends rate limiting the volume and cadence of cursor requests following RFC 6585.
- [RFC 6585, section 4, 429 Too Many Requests](https://www.rfc-editor.org/rfc/rfc6585.html#section-4) (primary source; retrieved 2026-12-15). Status for a client that sent too many requests.
- [ASP.NET Core rate limiting middleware](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0) (primary source; retrieved 2026-12-15). Token bucket, fixed and sliding window limiters and partitioned limiters.
