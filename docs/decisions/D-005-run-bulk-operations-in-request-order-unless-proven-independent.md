---
id: D-005
status: implemented
date: 2026-12-27
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Execution order and parallelism of the operations of a Bulk request"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-005 -- Run Bulk operations in request order unless proven independent

## Context and Problem Statement

A Bulk request carries many operations. RFC 7644 section 3.7 allows a provider
to optimize their sequence only under two conditions. The client's intent is
preserved, and the stateful result is the same as for non-optimized processing.
Running two operations at the same time can shorten a request. Two writers that
touch the same inventory, the same manager assignment or host effects outside
the store can interfere, however. When may the provider run Bulk operations in
parallel?

## Decision Drivers

- The result of a Bulk request equals the result of its operations in request
  order.
- Host code whose effects the provider cannot see never runs in parallel by
  assumption.
- Parallel execution relies on database behavior that is actually qualified
  per engine.
- Asynchronously accepted Bulk work keeps a deterministic order across restarts.

## Considered Options

- Request order by default, pairs only with a proof of independence
- Parallel dispatch of all operations without dependencies
- Strict request order without any parallel execution

## Decision Outcome

Chosen option: "Request order by default, pairs only with a proof of
independence", because this keeps the stateful result of ordered processing
that RFC 7644 section 3.7 demands. Two operations may still run together where
the store proves that they are independent and where the database queues the
second writer. Pairs also need an active `IScimBulkHostIsolation` guard of the
host. Without it every Bulk request runs in order.

### Consequences

- Good, because a writer whose effects could overlap keeps the whole request
  serial. This holds for any `IScimResourceMapping`, `IScimMembershipMapping` or
  `IScimCreateMapping`, for durable delivery and for a replaced
  `IScimUserNamePreparation`. It also holds for a shared connection, tracked
  rows or an open transaction.
- Good, because pairs run only on engines where two overlapping writes to one
  inventory never end each other. The SQLite adapter lets the second wait for
  the first. The MariaDB and MySQL adapter writes the disjoint rows of the two
  users under repeatable read. The second waits at an existing compatibility
  fence row. With PostgreSQL one of the writes loses its commit and SQL Server
  is not qualified, so both run every Bulk request in order.
- Good, because a host can extend the proof for its own resource service by
  implementing `IScimBulkResourceIsolation`, and can switch pairs off with
  `ScimBulkOptions.ForceSerial`.
- Good, because asynchronously accepted Bulk requests never run pairs; the
  worker executes them in dependency order. Before each commit it reads the
  state of the other operations under lock. An operation that was given up after
  its retry lifetime therefore never takes effect after a later one, also when
  the clocks of the hosts differ. It ends with HTTP 409.
- Bad, because a host that registers any mapping or durable delivery gains no
  parallelism from Bulk requests.
- Good, because a lost commit of a pair leaves a result that request order can
  also produce: one operation committed, the other failed. RFC 7644 section 3.7
  tells the provider to disregard partial failures. A request with
  `failOnErrors` runs no pairs, so no operation runs past its error limit.
- Bad, because the client has to reconcile the operation whose commit was lost.
  [Lost commit of a
  pair](../reference/bulk-and-admission.md#lost-commit-of-a-pair) describes the
  repeated request.

### Confirmation

- The serial choice and the host isolation are covered by
  `ScimBulkJourneyTests.SerialChoice.cs`, `ScimBulkJourneyTests.PairWriters.cs`
  and the further `ScimBulkJourneyTests.Pair*.cs` files in
  `tests/Doka.AspNetCore.Scim.Tests/Bulk`.
- The store proof per engine is covered by the Bulk isolation specification in
  `tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission`, which the
  adapter test projects run. The PostgreSQL and SQL Server projects confirm the
  serial fallback on their engines when they are run.
- The order of asynchronously accepted operations on hosts with different clocks
  is covered by `ScimAsyncRetrySpecification.Order.cs` and
  `ScimAsyncOrderSpecification.cs` in
  `tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Recovery`, which the
  adapter test projects run.

## Pros and Cons of the Options

### Request order by default, pairs only with a proof of independence

- Good, because the default can never produce a result that ordered
  processing would not produce.
- Good, because the proof is tied to the engine behavior it relies on.
- Bad, because the proof and the host guard are additional contracts that a
  custom resource service has to implement to benefit.

### Parallel dispatch of all operations without dependencies

- Good, because large Bulk requests would finish sooner.
- Bad, because operations without a `bulkId` reference can still conflict
  through the inventory, manager assignments or host effects.
- Bad, because the outcome would depend on the engine's concurrency behavior,
  which differs between the supported databases.

### Strict request order without any parallel execution

- Good, because it is the simplest model to reason about.
- Bad, because hosts whose writers are provably independent would gain nothing
  from the capacity they have.

## More Information

[Bulk operations and admission](../reference/bulk-and-admission.md) describes
the dispatch rules and the admission of the second operation of a pair. It also
describes the reconciliation of a lost commit. The RFC statements and their
tests are listed in the conformance view for [RFC 7644 section
3.7](../conformance/rfc7644.md#section-3-7).

### Re-evaluation Triggers

- PostgreSQL or SQL Server is qualified so that two overlapping writes to one
  inventory never end each other.
- The store gains a proof for further operation kinds than the `displayName`
  PATCH of existing Users.

### Decision History

- 2026-12-10: Decision recorded with status proposed.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-14: Rationale for the MariaDB and MySQL adapter corrected to its repeatable read isolation; the decision is unchanged.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The outcome names the host guard that every pair needs.
  Behavior is unchanged.
- 2026-12-24: The consequences explain why a lost commit of a pair equals a
  result of request order. Behavior is unchanged.
- 2026-12-27: The worker checks the order of an asynchronous Bulk request
  against the stored state before every commit. Until now it did so only once
  its own clock had reached the end of the retry lifetime.

### Implementation References

- [src/Doka.Scim.Protocol/Bulk/ScimBulkOptions.cs](../../src/Doka.Scim.Protocol/Bulk/ScimBulkOptions.cs)
- [src/Doka.Scim.Protocol/Admission/IScimBulkHostIsolation.cs](../../src/Doka.Scim.Protocol/Admission/IScimBulkHostIsolation.cs)
- [src/Doka.Scim.Protocol/Bulk/IScimBulkResourceIsolation.cs](../../src/Doka.Scim.Protocol/Bulk/IScimBulkResourceIsolation.cs)
- [src/Doka.EntityFrameworkCore.Scim/Admission/EfScimStore.Isolation.cs](../../src/Doka.EntityFrameworkCore.Scim/Admission/EfScimStore.Isolation.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Bulk](../../tests/Doka.AspNetCore.Scim.Tests/Bulk)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission/ScimBulkIsolationSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission/ScimBulkIsolationSpecification.cs)

### Sources

- [RFC 7644, System for Cross-domain Identity Management: Protocol, section 3.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7) (primary source; retrieved 2026-12-10). Allows an optimized sequence only if the client's intent and the stateful result of non-optimized processing are preserved.
