---
id: D-011
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Isolation level of provider units per engine and how decisions stay correct below serializable"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-011 -- Run MariaDB and MySQL units at repeatable read with explicit locks

## Context and Problem Statement

Provider units ran at serializable on every engine. The Graph write path that
maintains memberships requires repeatable read on MariaDB and MySQL and rejects
serializable there. It accepts serializable on SQLite, PostgreSQL and SQL
Server. Many reads of the provider decide on rows that a concurrent unit can
change. Below serializable they need their own protection.

At which isolation do provider units run on each engine, and how do decisions
stay correct where the engine does not serialize them?

## Decision Drivers

- Results on MariaDB and MySQL match those of the serializable engines.
- The Graph write path can take part in provider units.
- Locks stay narrow enough that independent inventories rarely wait on each
  other.
- Host code that runs inside a unit knows which reads protect a decision.

## Considered Options

- Repeatable read on MariaDB and MySQL with explicit locks before each decision
- Serializable on every engine
- Read committed on MariaDB and MySQL with explicit locks before each decision

## Decision Outcome

Chosen option: "Repeatable read on MariaDB and MySQL with explicit locks before
each decision", because it is the isolation the Graph write path requires. The
explicit locks keep the results of all engines equal.

### Consequences

- Good, because memberships can use the Graph write path on every engine.
- Good, because each protected decision names the row it depends on and a race
  test shows the protection.
- Bad, because every new decision on MariaDB and MySQL needs a lock before its
  first ordinary read. A lock statement must not contain a subquery, because it
  would read the snapshot.
- Bad, because host code that runs inside a unit reads a snapshot on MariaDB and
  MySQL and has to lock what it relies on itself.
- Neutral, because with `innodb_snapshot_isolation` on, the default of MariaDB
  11.8 and 12.3, a stale locking read ends the unit with a serialization
  failure. The provider reports it as a busy conflict.

### Confirmation

- Performed 2026-12-15: one race test per protected group on MariaDB 10.11,
  MariaDB 12.3 and MySQL 8.4, each run three times. Each counter-probe without
  the protection failed three times; MariaDB 10.11 is part of the matrix because
  its `innodb_snapshot_isolation` is off and a missing lock there loses an
  update silently instead of failing.
- Performed 2026-12-15: full regression on SQLite, PostgreSQL, MariaDB 10.11,
  MariaDB 12.3 and MySQL 8.4 without failures.
- Performed 2026-12-18: the full MySQL test project against MySQL 9.7.4, 4823
  cases without failure. Of these, 367 cases are skipped by their own condition.
  They cover MariaDB, PostgreSQL or SQLite only.
- Performed 2026-12-23: CI run 51197360004 of commit 59fd6609884f on Linux x64
  covered SQLite and all configured MariaDB, MySQL and PostgreSQL versions. It
  also covered SQL Server 2019, 2022 and 2025 in ten pairs of database and EF
  compatibility levels.
- Each SQL Server pair passed at least 3470 cases without a failure in the final
  results. The 14 or 15 skipped cases per pair name their reason, such as
  behavior only PostgreSQL shows.
- Four host cases of concurrent group replacements are skipped on SQL Server,
  because it runs the two replacements one after the other. The overlapping
  rename cases are skipped too; they are qualified on SQLite, MariaDB and MySQL.
- In the first attempt of that run one SQL Server 2022 test failed: the server
  could not create the test database. The repeated job passed; the cause is not
  known.

## Pros and Cons of the Options

### Repeatable read on MariaDB and MySQL with explicit locks before each decision

- Good, because it matches the isolation Graph requires on these engines.
- Good, because ordinary reads do not take shared locks and block fewer writers.
- Bad, because correctness depends on each decision locking first.

### Serializable on every engine

- Good, because the engine protects every decision without extra code.
- Bad, because the Graph write path rejects serializable on MariaDB and MySQL.
- Bad, because serializable on InnoDB turns every read into a shared lock and
  produces more deadlocks between writers.

### Read committed on MariaDB and MySQL with explicit locks before each decision

Read committed is the default isolation of PostgreSQL and SQL Server and avoids
the gap locks InnoDB takes at repeatable read.

- Good, because InnoDB takes no gap locks for ordinary locking reads, so
  concurrent inserts into neighboring key ranges block less and deadlock less
  often.
- Good, because the same explicit locking discipline would apply as on the
  other engines' defaults.
- Bad, because the Graph write path requires repeatable read on MariaDB and
  MySQL and rejects other levels there.
- Bad, because two reads of the same rows in one unit can see different
  committed states. Every decision that reads more than once therefore needs its
  own lock as well.

## More Information

Units the provider opens run at repeatable read on MariaDB and MySQL and at
serializable on SQLite, PostgreSQL and SQL Server. On MariaDB and MySQL each
decision locks the rows it depends on before the first ordinary read of the
unit. The snapshot starts at that read. Rows without a natural owner, such as
the order of a feed or the parallelism of a delivery target, are locked in
another way. The lock uses rows of `ScimCoordinationLocks` that an upsert
creates on demand. Errors keep their meaning. A stale revision of a resource is
HTTP 412. Any other stale token or a serialization or deadlock conflict is the
busy conflict of
[D-010](D-010-run-provider-units-through-the-host-execution-strategy.md).

[Isolation](../reference/transactions.md#isolation) describes what host code
inside a unit reads and how it locks the rows its own checks depend on.

### Re-evaluation Triggers

- Graph accepts serializable on MariaDB and MySQL or requires another isolation.
- A protected decision cannot name a row to lock before its first read.
- Lock waits between independent inventories become frequent in production.

### Decision History

- 2026-12-14: Decision recorded with status proposed.
- 2026-12-14: The owner made Graph a required part of the provider and
  confirmed locking the target row first.
- 2026-12-15: Implemented; formal acceptance of this
  record is pending.
- 2026-12-17: Status changed from proposed to accepted.
- 2026-12-17: Accepted by Dominic Kalkbrenner in the review of the decision records.
- 2026-12-18: Full test project passed on MySQL 9.7.4.
- 2026-12-23: The CI matrix including SQL Server on Linux x64 confirms the
  decision; no check is pending.
- 2026-12-23: Status changed from accepted to implemented.
- 2026-12-24: References that a reader could not open are replaced or
  removed: a former guide, an inventory and a commit id.

### Implementation References

- [Row locking helpers](../../src/Doka.EntityFrameworkCore.Scim/Engines/ScimRowLocking.cs)
- [Coordination locks](../../src/Doka.EntityFrameworkCore.Scim/Engines/ScimCoordinationLock.cs)
- [Error mapping of a unit](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimStore.Transaction.cs)
- [Transactions: isolation](../reference/transactions.md#isolation)

### Sources

- [MariaDB innodb_snapshot_isolation](https://mariadb.com/kb/en/innodb-system-variables/#innodb_snapshot_isolation) (primary source; retrieved 2026-12-15)
- [MySQL 8.4 consistent nonlocking reads](https://dev.mysql.com/doc/refman/8.4/en/innodb-consistent-read.html) (primary source; retrieved 2026-12-15)
