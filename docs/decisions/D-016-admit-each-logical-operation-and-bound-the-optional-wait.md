---
id: D-016
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Unit of the admission budget and the order, size and duration of its optional wait queue"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-016 -- Admit each logical operation and bound the optional wait

## Context and Problem Statement

[D-003](D-003-admit-work-per-host-with-an-optional-shared-budget.md) fixes the
scope of the admission budget and its default of 32 permits per host or per
shared installation. It leaves open what one permit pays for and what happens
when the budget is full. A Bulk request contains many operations, a PATCH can
contain many changes, and a host may prefer a short wait over an immediate
HTTP 503. SCIM itself prescribes no scheduling strategy for this: RFC 7644
limits Bulk dependencies, individual results and `failOnErrors`, but not how a
provider admits the work.

What is the unit of one permit, and how are the order, the size and the
duration of the optional wait queue bounded?

## Decision Drivers

- Work that actually runs at the same time is covered by the budget, including
  independent Bulk operations that run as a pair.
- A long serial Bulk request can be run under one permit when the host wants
  it to occupy only one place.
- The default stays without a queue: a full budget answers immediately.
- An enabled queue is bounded in the number of waiters and in waiting time, so
  waiting never becomes unbounded buffering.
- No request member selects the unit, the queue or its order.

## Considered Options

- One permit per logical operation, an opt-in reservation for a serial Bulk
  request, and an opt-in bounded queue
- One permit per HTTP request
- One permit per PATCH change or Bulk operation item without reservation,
  with a queue always enabled

## Decision Outcome

Chosen option: "One permit per logical operation, an opt-in reservation for a
serial Bulk request, and an opt-in bounded queue", because it counts the work
that actually runs. It gives hosts with long serial Bulk requests a
single-place alternative. It keeps the default answer to a full budget
immediate.

The provisions of this decision are:

- One permit covers one active logical SCIM operation. A whole atomic PATCH is
  one operation regardless of the number of its changes. Each operation of a
  Bulk request takes its own permit while it runs, and the second operation of
  a parallel pair takes a second permit.
- `ScimBulkOptions.ReserveSerialRequest` lets a Bulk request hold a single
  `SerialReservation` permit for its whole serial run instead.
- The queue exists only when the host sets `ScimAdmissionOptions.AllowWaiting`.
  It serves the oldest waiter first; `NewestFirst` serves the most recent
  waiter instead. Neither order displaces a waiter that is already queued; a
  full queue rejects the newcomer.
- Without an own `QueueCapacity` the queue holds as many waiters as the
  budget has permits. An explicit positive value takes precedence and stays
  independent of later capacity changes.
- A waiter waits at most `MaximumWait`, one second by default, measured from
  its entry into the queue. Obtaining a permit ends the wait.
- Every host measures a wait with its own monotonic clock. Clock readings of two
  hosts are never compared. Only durations and signs of life cross hosts.
- `ScimAdmissionSnapshot` shows the effective queue, the oldest wait, work above
  a reduced limit and permits that were not returned.

### Consequences

- Good, because the budget limits the work that really runs. A Bulk request with
  1000 operations does not hold 1000 permits and a pair cannot exceed the
  budget.
- Good, because a host can make a serial Bulk request occupy one place with a
  single option.
- Good, because without `AllowWaiting` a full budget answers with HTTP 503
  immediately and nothing is buffered.
- Good, because waiters and waiting time are bounded even when waiting is
  enabled.
- Bad, because a serial Bulk request without the reservation can lose capacity
  between its operations and report HTTP 503 for a later operation.
- Good, because setting the system time neither extends nor ends a wait.
- Bad, because the shared queue keeps the caller of a stopped host until another
  host has watched its missing signs of life.
- Bad, because `NewestFirst` can leave older waiters until their deadline under
  steady load.

### Confirmation

Checks already performed by the test suites:

- `ScimBulkAdmissionHttpTests` shows these cases. A Bulk request without
  reservation holds one permit at a time. A reserved request completes under a
  single entry. Other requests receive HTTP 503 while a reserved Bulk request
  holds the only permit. Missing capacity for two operations counts each
  rejection towards `failOnErrors`.
- `ScimLocalAdmissionBoundaryTests` checks the boundaries: 31 of 32 held permits
  grant the last one. 32 held permits reject with HTTP 503. Many racing callers
  are admitted exactly up to the capacity. The queue accepts exactly its
  effective capacity. A permit returned one tick before the deadline admits the
  waiter. One returned exactly at the deadline rejects it.
- `ScimAdmissionTests` checks that a full queue rejects the newcomer and still
  serves the waiters in the configured order. It also checks that the maximum
  wait ends with HTTP 503 without a lease.
- `ScimAdmissionWaitHttpTests` checks expired and satisfied waits over HTTP.
  This includes a Bulk operation whose wait expires and a reserved Bulk request
  whose wait expires before any operation.
- `ScimAdmissionQueueSpecification` runs the order cases against the shared
  budget on each engine, including a change of the order while callers wait. It
  also covers a system time that is set forward or back during a wait.
- `ScimAdmissionSnapshotTests` checks the snapshot of the host budget.
  `ScimAdmissionTelemetryTests` checks the metrics of waits and held permits.

## Pros and Cons of the Options

### One permit per logical operation, an opt-in reservation for a serial Bulk request, and an opt-in bounded queue

- Good, because the counted unit matches the work that holds database
  connections and processing time.
- Good, because both waiting and the serial reservation are host decisions.
- Bad, because hosts have to understand two Bulk counting modes.

### One permit per HTTP request

- Good, because it is the simplest unit to explain.
- Bad, because a parallel Bulk pair would run two operations under one permit,
  so the budget would no longer bound the work that runs.

### One permit per PATCH change or Bulk operation item without reservation, with a queue always enabled

- Good, because every piece of work would be visible to the budget.
- Bad, because a PATCH with many changes would count many times although it is
  one atomic unit of work.
- Bad, because an always enabled queue would delay every overload answer and
  buffer requests the host never asked to keep.

## More Information

The admission options, the permit uses and the failure responses are described
in [Bulk operations and admission](../reference/bulk-and-admission.md). The
equal number 32 of other limits, such as the outgoing push attempts of a feed,
is a separate limit with a different unit. It is not shared with this budget.

### Re-evaluation Triggers

- Hosts report HTTP 503 for later operations of serial Bulk requests often
  enough that the reservation should become the default.
- A supported deployment needs a queue order that is fair between tenants or
  sources.
- Measurements show that one second of waiting is too short or too long for
  typical provisioning bursts.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as a closed decision of
  the project specification before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: Shared waits use the monotonic clock of the host instead of its
  wall clock. The snapshot shows the queue, the oldest wait, work above a reduced
  limit and unreturned permits.

### Implementation References

- [src/Doka.Scim.Protocol/Admission/ScimAdmissionOptions.cs](../../src/Doka.Scim.Protocol/Admission/ScimAdmissionOptions.cs)
- [src/Doka.Scim.Protocol/Admission/ScimLocalAdmission.cs](../../src/Doka.Scim.Protocol/Admission/ScimLocalAdmission.cs)
- [src/Doka.Scim.Protocol/Bulk/ScimBulkOptions.cs](../../src/Doka.Scim.Protocol/Bulk/ScimBulkOptions.cs)
- [src/Doka.AspNetCore.Scim/Bulk/ScimBulkEndpoints.cs](../../src/Doka.AspNetCore.Scim/Bulk/ScimBulkEndpoints.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Admission](../../tests/Doka.AspNetCore.Scim.Tests/Admission)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission)

### Sources

- [RFC 7644, section 3.7, Bulk Operations](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7) (primary source; retrieved 2026-10-24). Defines Bulk dependencies, results and `failOnErrors` without a scheduling strategy.
