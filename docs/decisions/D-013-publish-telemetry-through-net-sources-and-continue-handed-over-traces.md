---
id: D-013
status: implemented
date: 2026-12-27
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How the provider publishes traces and metrics and how background work joins the trace of the request that handed it over"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-013 -- Publish telemetry through .NET sources and continue handed-over traces

## Context and Problem Statement

The provider measured only the duration of relational searches. Conflicts and
repeats of store units were invisible. Work that a request hands over to a
background worker ran without the trace of that request. Examples are deliveries
to targets, security event pushes and accepted asynchronous operations. A host
could therefore not follow an operation end to end.

How does the provider publish traces and metrics, and how does handed-over work
keep the trace of its request?

## Decision Drivers

- The provider stays a library: it adds no telemetry exporter and no
  OpenTelemetry dependency.
- A host subscribes with the standard .NET mechanisms and stable names.
- Background work appears in the trace of the request that caused it.
- Tags carry no tenants, sources, identifiers or values.

## Considered Options

- .NET activity sources and meters with a stored W3C trace context
- An OpenTelemetry dependency with provider-owned instrumentation setup

## Decision Outcome

Chosen option: ".NET activity sources and meters with a stored W3C trace
context", because hosts subscribe with the means they already use. The library
also keeps its dependency set.

### Consequences

- Good, because a host enables the provider's traces and metrics with
  `AddSource` and `AddMeter` of the named sources.
- Good, because deliveries, pushes and asynchronous executions are children of
  the request that handed them over.
- Bad, because the source, meter, activity, instrument and tag names become a
  public contract that changes only with a documented migration.
- Bad, because three tables store the trace context of handed-over work.

### Confirmation

- Performed 2026-12-15: counters for a conflict and a repeat. The test also
  covered the failed and repeated unit activities in the caller's trace.
  Delivery, push and asynchronous execution appear in the trace of the request
  that handed them over. With telemetry disabled each of the five tests fails.
- Performed 2026-12-23: CI run 51197360004 of commit 59fd6609884f on Linux x64
  covered SQLite and all configured MariaDB, MySQL and PostgreSQL versions. It
  also covered SQL Server 2019, 2022 and 2025 in ten pairs of database and EF
  compatibility levels.
- The conflict counters, the unit activities and the delivery trace passed on
  every engine of that run. The push and asynchronous execution traces belong
  to the HTTP suite, which runs on SQLite only.
- In the first attempt of that run one SQL Server 2022 test failed: the server
  could not create the test database. The repeated job passed; the cause is not
  known.

## Pros and Cons of the Options

### .NET activity sources and meters with a stored W3C trace context

- Good, because it needs no package beyond the runtime.
- Good, because any exporter a host configures receives the data.
- Bad, because the trace context is stored with the work and adds a column.

### An OpenTelemetry dependency with provider-owned instrumentation setup

- Good, because the provider could configure resource attributes itself.
- Bad, because it adds a third-party dependency to every host and couples the
  provider to its release cadence.

## More Information

Sources and meters:

- Activity source and meter `Doka.EntityFrameworkCore.Scim`: activities
  `scim.store.unit` (tag `scim.resource_type`, error status on failure) and
  `scim.store.search` (tag `scim.search.scope`). Counters:
  `doka.scim.store.conflicts` (tag `scim.conflict.kind`, `serialization` or
  `stale_token`) and `doka.scim.store.repeats` (tag `scim.unit`, `mutation`,
  `observation`, `read` or `cleanup`). Histogram: `doka.scim.search.duration`.
- Activity source `Doka.AspNetCore.Scim`.
- Meter `Doka.Scim.Protocol`: histograms `doka.scim.admission.wait.duration`
  (tags `scim.admission.use` and `scim.admission.outcome`) and
  `doka.scim.admission.active.duration` (tag `scim.admission.use`); counter
  `doka.scim.admission.unreturned` (tag `scim.admission.use`).

Handed-over work stores the W3C trace context of the current activity in a
`TraceParent` column of delivery messages, security event deliveries and
asynchronous operations. It is exposed as `ScimPushAttempt.TraceParent` and
`ScimAsyncIntent.TraceParent`. The workers start `scim.delivery.deliver`,
`scim.set.push` and `scim.async.execute` as children of that context.

### Re-evaluation Triggers

- The OpenTelemetry semantic conventions define names for these operations that
  hosts expect instead of the provider's names.
- A host needs telemetry that the standard .NET sources cannot carry.

### Decision History

- 2026-12-15: Decision recorded with status proposed.
- 2026-12-15: Implemented; formal acceptance of this
  record is pending.
- 2026-12-17: Status changed from proposed to accepted.
- 2026-12-17: Accepted by Dominic Kalkbrenner in the review of the decision records.
- 2026-12-23: The CI matrix including SQL Server on Linux x64 confirms the
  decision; no check is pending.
- 2026-12-23: Status changed from accepted to implemented.
- 2026-12-24: A commit id outside the published history is removed.
- 2026-12-24: The meter `Doka.Scim.Protocol` publishes waits, held permits and
  unreturned permits of the admission budget. `ScimAdmissionTelemetryTests`
  confirms its three instruments and their tags.
- 2026-12-25: The repeats counter also counts cleanup statements, with the unit
  `cleanup`.
- 2026-12-27: The conflicts and repeats counters also count reads that own their
  transaction, with the unit `read`.

### Implementation References

- [Store telemetry](../../src/Doka.EntityFrameworkCore.Scim/Telemetry/ScimTelemetry.cs)
- [Admission telemetry](../../src/Doka.Scim.Protocol/Admission/ScimAdmissionTelemetry.cs)
- [Host telemetry](../../src/Doka.AspNetCore.Scim/Telemetry/ScimHostTelemetry.cs)
- [Metrics and traces of the store](../reference/telemetry.md)

### Sources

- [W3C Trace Context](https://www.w3.org/TR/trace-context/) (primary source; retrieved 2026-12-15)
