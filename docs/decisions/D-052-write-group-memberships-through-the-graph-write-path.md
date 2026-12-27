---
id: D-052
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How the EF store registers Doka.EntityFrameworkCore.Graph and derives nested group affiliations when memberships change"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-052 -- Write group memberships through the Graph write path

## Context and Problem Statement

Nested group membership is stored as direct edges between a group and its
members, and as derived affiliations. The affiliations say which groups a user
or group belongs to directly or indirectly. The store used
Doka.EntityFrameworkCore.Graph only for its model and for reads. It derived the
affiliations of a write with its own projection. It read the descendants of each
changed group and the ancestors of each changed member, and compared them with
the stored rows. Graph also offers a write path that saves the changed edges as
a mutation group and returns the net reachability delta of that change. On
MariaDB and MySQL this write path requires repeatable read, which
[D-011](D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md)
established for provider units.

Two decisions preceded this record. Graph has been a required part of the
provider since 2026-12-14, and `UseScim()` registers it on every adapter. Since
2026-12-15 the remaining cost of a small membership change is accepted.

How does the store register Graph, and how does it derive affiliations when
memberships change?

## Decision Drivers

- One implementation of nested reachability, maintained and tested where
  graphs are the product.
- The affiliations of a write follow exactly from the edges that changed.
- Membership writes keep the locking order, the per-engine isolation and the
  output format of the store.
- Small membership changes stay fast, and large changes do not get slower.

## Considered Options

- Graph as a required part, registered by `UseScim()`, with memberships saved through its write path
- Graph for model and reads only, with the store's own affiliation projection

## Decision Outcome

Chosen option: "Graph as a required part, registered by `UseScim()`, with
memberships saved through its write path", because it removes the second
reachability implementation from the store. It derives every affiliation change
from Graph's net delta.

The provisions of this decision are:

- Graph is a required part of every database adapter. `UseScim()` inside the
  native provider callback registers Graph and the engine rules of the
  adapter; the adapter shortcuts call it themselves.
- A membership write that adds or removes edges saves them in one Graph mutation
  group inside the provider unit. It requests the structural reachability delta,
  including cyclic self pairs, and the direct changes. The store creates,
  deletes or updates the affiliation rows, the dependent journal views and the
  change set from that delta. A rename without a topology change writes no Graph
  group.
- The save hands Graph the edge changes of that save, so Graph derives the
  delta from them instead of comparing the whole graph instance. Graph falls
  back to the full comparison when it cannot prove that the save is the only
  writer; the database adapter guide names the prerequisites.
- The check of the authorized write set runs through Graph's save-command hook.
  It runs once per save attempt after every save interceptor, and before each
  command batch for the entries of that batch. An approved entry that leaves its
  state during the save is rejected, because its command is already fixed.
- The locking order, the isolation of each engine and the output format of
  membership writes stay as they were.
- On MariaDB and MySQL, concurrent first memberships of different inventories
  can deadlock in Graph's write path. A retrying execution strategy of the host
  repeats the losing write. Without one the write returns HTTP 503 and stores
  nothing; the provider does not repeat it. [Transactions and
  retries](../reference/transactions.md#deadlocks-on-empty-inventories-of-mariadb-and-mysql)
  recommends such a strategy for hosts that create many inventories at the same
  time.

### Consequences

- Good, because the store no longer reads descendants and ancestors to
  project affiliations itself.
- Good, because membership writes became faster at every measured size. Measured
  on 2026-12-17 against the previous write path with three alternating rounds
  (median). A PUT with 2000 members took 1.59 s instead of 17.8 s on MariaDB
  12.3, and 1.09 s instead of 96.0 s on SQLite. A small membership cycle took 67
  ms instead of 153 ms on MariaDB and 19 ms instead of 86 ms on SQLite.
- Bad, because first memberships of different inventories can now abort each
  other on MariaDB and MySQL. The host strategy or the client has to repeat the
  losing write.
- Bad, because a defect in Graph's write path affects SCIM memberships, and
  Graph releases have to be verified against the SCIM suites.

### Confirmation

Checks already performed by the test suites:

- The membership specifications, including nested additions, removals,
  deletions, renames and concurrent writes, pass on SQLite, PostgreSQL, MariaDB
  and MySQL. The SQL Server suite runs on Linux x64 only.
- `MySqlFirstMembershipRaceTests` holds the first membership write of one new
  inventory before it saves and lets the second one wait on it. It requires both
  groups and their members to be saved under `EnableRetryOnFailure`.
- `MySqlMembershipDeadlockTests` ends the membership insert of a new group with
  the deadlock error of the server. Without a retrying strategy the creation
  returns HTTP 503 after one attempt and stores no group. With one the second
  attempt stores it.
- `ScimMembershipSpecification` rejects a directly edited tracked edge and
  keeps the stored edge.
- `ScimMembershipSpecification.SaveDelta` requires that a group write sends no
  check of every stored edge against its nodes. Only the full comparison sends
  such checks. The test runs on SQLite, PostgreSQL and MariaDB.
- `ScimStoreIntegrationSpecification.Commands` rejects changes to approved rows
  between command batches and a retried attempt without an approved row. It
  rejects a nested save and a replaced batch preparer. It keeps the number of
  complete checks independent of the number of commands.

## Pros and Cons of the Options

### Graph as a required part, registered by `UseScim()`, with memberships saved through its write path

- Good, because reachability is computed in one place.
- Bad, because the store depends on the behavior of Graph's write path on
  each engine.

### Graph for model and reads only, with the store's own affiliation projection

- Good, because writes would not depend on Graph's write path.
- Bad, because the store would keep a second reachability implementation
  that has to agree with Graph's reads.

## More Information

Graph 10.0.1 documents the deadlock of concurrent first mutation groups of
different instances on MariaDB and MySQL. It makes its reads and writes
independent of the session's `max_sort_length`. Graph 10.1.0 adds the delta of
one save and the save-command hook. It rejects a save whose batch preparer or
executor is replaced while such a hook is registered.

### Re-evaluation Triggers

- Graph removes the shared gap lock between instances without edges.
- A small membership cycle takes clearly longer than the measured 67 ms on
  MariaDB or 19 ms on SQLite under the same conditions.
- Graph's change journal becomes part of the SCIM configuration.

### Decision History

- 2026-12-16: Decision recorded with status accepted.
- 2026-12-16: Recorded together with the switch to Graph 10.0.1.
- 2026-12-17: Amended for Graph 10.1.0 with the delta of one save and the
  write-set check through the save-command hook.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-18: Wording of the context made project-centered; the decision is
  unchanged.
- 2026-12-24: The trigger names the measured cost. A commit id, a former
  guide and an estimate without a source are removed.
- 2026-12-26: The record states that only the host strategy repeats a deadlock
  of first memberships. The earlier text said it was repeated like every other
  deadlock. Behavior is unchanged.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/Memberships/ScimMembershipGraph.cs](../../src/Doka.EntityFrameworkCore.Scim/Memberships/ScimMembershipGraph.cs)
- [src/Doka.EntityFrameworkCore.Scim/Memberships/ScimMembershipRepository.Staging.cs](../../src/Doka.EntityFrameworkCore.Scim/Memberships/ScimMembershipRepository.Staging.cs)
- [src/Doka.EntityFrameworkCore.Scim.MySql/ScimMySqlOptionsBuilderExtensions.cs](../../src/Doka.EntityFrameworkCore.Scim.MySql/ScimMySqlOptionsBuilderExtensions.cs)
- [src/Doka.EntityFrameworkCore.Scim/ScimReservationCommandInterceptor.cs](../../src/Doka.EntityFrameworkCore.Scim/ScimReservationCommandInterceptor.cs)
- [src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimCreateSession.Validation.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimCreateSession.Validation.cs)
- [Database adapter guide: membership delta](../guides/database-adapters.md#keep-the-membership-delta-to-one-save)
- [tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlFirstMembershipRaceTests.cs](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlFirstMembershipRaceTests.cs)
- [tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlMembershipDeadlockTests.cs](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlMembershipDeadlockTests.cs)
- [Retrying execution strategies](../reference/transactions.md#retrying-execution-strategies)

### Sources

- [Doka.EntityFrameworkCore.Graph 10.0.1](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph/10.0.1) (primary source; retrieved 2026-12-16). Release with the sort length fix.
- [Doka.EntityFrameworkCore.Graph provider setup: concurrent groups of different instances on MariaDB and MySQL](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/v10.0.1/docs/guides/provider-setup.md#concurrent-groups-of-different-instances-on-mariadb-and-mysql) (primary source; retrieved 2026-12-16). Deadlock of first edges and the repetition of the unit.
- [Doka.EntityFrameworkCore.Graph 10.1.0](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph/10.1.0) (primary source; retrieved 2026-12-17). Delta of one save and save-command hook.
- [Doka.EntityFrameworkCore.Graph scalability: delta of one save](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/v10.1.0/docs/performance/scalability.md#delta-of-one-save) (primary source; retrieved 2026-12-17). Prerequisites and fallback of the delta.
