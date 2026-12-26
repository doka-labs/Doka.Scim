---
id: D-003
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Scope of the admission budget that limits concurrent SCIM work"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-003 -- Admit work per host with an optional shared budget

## Context and Problem Statement

Every resource read, search, write, Bulk request, `/Me` request and discovery
request draws on database connections and processing time. Without a limit a
burst of provisioning traffic can exhaust the host. The provider therefore
admits logical operations through a budget of permits. Which scope does that
budget have, and how do several hosts that serve the same database coordinate?

## Decision Drivers

- A single host is protected without any further registration.
- A deployment with several hosts can enforce one limit across all of them.
- No request member selects or enlarges a budget, so a client cannot escape
  the limit.
- A failure of the coordination never silently lifts the limit.

## Considered Options

- Local budget per running host with opt-in shared admission
- Shared database budget for every host
- Separate budgets per route group, tenant or source

## Decision Outcome

Chosen option: "Local budget per running host with opt-in shared admission",
because a single host is protected by default. A multi-host deployment can
register `AddScimSharedAdmission<TContext>()` for one budget in its database.
The scope is fixed when the host is built.

### Consequences

- Good, because the built-in budget of 32 simultaneous logical operations
  applies to every SCIM request of the host without configuration. Mapping the
  provider more than once adds no permits.
- Good, because shared admission keeps occupied permits across process loss
  and offers `GetOutstandingAsync` and `RecoverAsync` for privileged recovery.
- Good, because a coordinator failure rejects the request with HTTP 503 and
  never falls back to a local budget.
- Good, because lost updates of the shared row are repeated with a growing wait
  and a fixed limit. Beyond the limit the request is rejected with HTTP 503.
- Bad, because while hosts are moved to the shared budget, work admitted by a
  host without the registration is not counted in the shared ledger.
- Bad, because new limits of the local budget take effect only after a restart.
  The host reads `ScimAdmissionOptions` once. The limits of the shared budget
  change at run time through `EfScimAdmissionCoordinator.ConfigureAsync`.

### Confirmation

- The local budget, its queue and its boundaries are covered by the tests in
  `tests/Doka.AspNetCore.Scim.Tests/Admission`, among them
  `ScimLocalAdmissionBoundaryTests` and `ScimAdmissionHttpTests`.
- The shared budget is covered by `ScimSharedBudgetHttpTests` and by the
  admission specification in
  `tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission`. The
  adapter test projects run it against their engines, including the outage case
  in which the coordinator cannot answer.

## Pros and Cons of the Options

### Local budget per running host with opt-in shared admission

- Good, because a single host needs no extra table traffic for admission.
- Good, because the shared budget is available where a deployment needs one
  limit for several hosts.
- Bad, because operators have to know that a host without the registration is
  outside the shared limit.

### Shared database budget for every host

- Good, because every deployment has one limit from the start.
- Bad, because every request of a single-host deployment would pay for a
  database round trip to take and return a permit.
- Bad, because an unreachable coordination row would stop every host even
  where no coordination is needed.

### Separate budgets per route group, tenant or source

- Good, because one busy tenant could not occupy the permits of another.
- Bad, because mapping the provider again or adding tenants would multiply the
  total load the host accepts, which defeats the protection of the host.

## More Information

The admission behavior, the queue options, the permit uses and the failure
responses are described in
[Bulk operations and admission](../reference/bulk-and-admission.md).
Admission does not cover accepted asynchronous work that waits for a worker;
the asynchronous store counts that work.

### Re-evaluation Triggers

- Deployments need fair sharing of permits between tenants or sources on one
  host.
- A supported engine cannot hold the shared coordination row with the
  required consistency.

### Decision History

- 2026-12-10: Decision recorded with status proposed.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: Lost updates of the shared coordination row are no longer repeated
  at once and without a limit. The admission specification covers entry, return
  and the limit. The consequence on new limits separates the local from the
  shared budget.

### Implementation References

- [src/Doka.Scim.Protocol/Admission/IScimAdmissionCoordinator.cs](../../src/Doka.Scim.Protocol/Admission/IScimAdmissionCoordinator.cs)
- [src/Doka.Scim.Protocol/Admission/ScimLocalAdmission.cs](../../src/Doka.Scim.Protocol/Admission/ScimLocalAdmission.cs)
- [src/Doka.EntityFrameworkCore.Scim/Admission/EfScimAdmissionCoordinator.cs](../../src/Doka.EntityFrameworkCore.Scim/Admission/EfScimAdmissionCoordinator.cs)
- [src/Doka.EntityFrameworkCore.Scim/Admission/ScimAdmissionServices.cs](../../src/Doka.EntityFrameworkCore.Scim/Admission/ScimAdmissionServices.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Admission](../../tests/Doka.AspNetCore.Scim.Tests/Admission)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Admission)

### Sources

- No external sources; repository evidence only.
