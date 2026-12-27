---
id: D-010
status: implemented
date: 2026-12-27
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How provider units that open their own transaction behave under a retrying execution strategy of the host"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-010 -- Run provider units through the host execution strategy

## Context and Problem Statement

The SCIM store persists in the host's own `DbContext` ([D-002](D-002-persist-resources-in-the-host-dbcontext.md)).
Twelve provider units opened their own transaction without the execution
strategy of that context. A host that enables a retrying strategy, as is
common with `EnableRetryOnFailure` on SQL Server and PostgreSQL, could not
create a single user: EF Core rejects a user-initiated transaction under such a
strategy. The provider also repeated some serialization and deadlock conflicts
itself, which a retrying strategy classifies as transient as well.

How do provider units behave when the host context uses a retrying execution
strategy?

## Decision Drivers

- A host must be able to use a retrying execution strategy without losing any
  provider operation.
- A unit started again must not apply an effect twice, and an unknown commit
  outcome must not be repeated as if nothing had happened.
- A provider unit that joins a host transaction must not retry work the host
  owns.
- Only one layer decides about retries, so attempts do not multiply.

## Considered Options

- Run every owned unit through the strategy and make it restartable
- Reject retrying strategies at registration

## Decision Outcome

Chosen option: "Run every owned unit through the strategy and make it
restartable", because hosts keep their resiliency settings and shared
transactions with host data stay possible.

### Consequences

- Good, because a host with `EnableRetryOnFailure` provisions normally and a
  transient failure before the commit starts the whole unit again.
- Good, because the provider repeats nothing itself under such a strategy, so
  attempts do not multiply.
- Bad, because every owned unit has to reset its session and tracker state per
  attempt. Host mappings run again on each attempt. Therefore, host effects
  outside the database belong after the commit.
- Bad, because a failure at or after the commit is never repeated. It reaches
  the caller as an unconfirmed outcome that the host reconciles. The exception
  is a resource store unit on PostgreSQL whose rollback is proven as described
  below.
- Bad, because every committing resource store unit on PostgreSQL sends one more
  small query. It also uses a transaction ID when it changed nothing.

### Confirmation

- Performed 2026-12-14 on MariaDB, with counter-probes. The cases cover create
  under a retrying strategy, restart before the commit, commit failure without a
  second attempt, and search (16 cases). Without the strategy 16 of 16 fail.
  Further cases cover observation retries; search rate exchange; fenced delivery
  before and after the commit; asynchronous execution; shared transaction with a
  host context.
- Performed 2026-12-15: a membership unit of two new inventories under the MySQL
  provider's `EnableRetryOnFailure` saves both groups after a deadlock. The runs
  used MariaDB 10.11 and 12.3 and MySQL 8.4, three runs each. Without the
  strategy 8 of 9 runs end with HTTP 503.
- Performed 2026-12-23: CI run 51197360004 of commit 59fd6609884f on Linux x64
  covered SQLite and all configured MariaDB, MySQL and PostgreSQL versions. It
  also covered SQL Server 2019, 2022 and 2025 in ten pairs of database and EF
  compatibility levels.
- The retry cases listed above for a host strategy passed on every SQL Server
  pair. The first membership race under `EnableRetryOnFailure` stays a MariaDB
  and MySQL case.
- In the first attempt of that run one SQL Server 2022 test failed: the server
  could not create the test database. The repeated job passed; the cause is not
  known.
- Performed 2026-12-25 on PostgreSQL 18: a conflict at the commit is injected
  into a creation, a replayable change and a change that is not replayable. The
  first two are stored once on the second attempt. The third ends as
  `RolledBack` without a second attempt, and its context stays usable. A
  failure after the commit and any other commit failure stay unconfirmed.

## Pros and Cons of the Options

### Run every owned unit through the strategy and make it restartable

- Good, because the host keeps its resiliency settings for SCIM and its own
  data alike.
- Good, because a unit that joins a host transaction leaves strategy and retry
  with the host.
- Bad, because each unit needs a restart contract and a commit outcome check.

### Reject retrying strategies at registration

- Good, because the provider keeps full control over its own repetition.
- Bad, because it falls short of hosts that require connection resiliency.
- Bad, because it excludes shared transactions with host data.

## More Information

An owned unit runs through `CreateExecutionStrategy().ExecuteAsync(...)`. Each
attempt starts a fresh session. A failure before the commit that the strategy
classifies as transient starts the unit again; host mappings run again. A unit
whose outcome is unknown quarantines the session: it accepts no further work.
Examples are a failure at or after the commit, a failed rollback, and a host
mapping that ran while the host had already tracked entities; `verifySucceeded`
then rethrows the original failure instead of starting again.

When the strategy retries on failure, the provider's own conflict loops stay out
of the way. Without such a strategy the provider repeats a replayable unit up to
four more times. It waits with a randomized backoff window that starts at 20
milliseconds and doubles per attempt.

A cleanup statement clears or removes rows whose time has passed, and it commits
on its own. SQL Server can end one of two such statements of different hosts as
a deadlock victim. The provider repeats it under the same rules, because it
selects its rows by their state. One lost conflict therefore does not end the
pass of a worker.

The same rules apply to a read that owns its transaction, such as a search. SQL
Server can end it in favor of a concurrent writer, because it takes shared
locks. When the conflict persists, the caller receives HTTP 503. The units that
record the state of a security event delivery are replayable. The host verifiers
they call only read.

A unit that joins a transaction of the host never repeats work itself.

On PostgreSQL the COMMIT of a resource store unit can report a serialization
failure (40001) or deadlock (40P01). The error alone proves no rollback, because
a commit callback can fail with it after the database stored the unit. Each such
unit therefore reads its transaction ID with `pg_current_xact_id()` before the
commit. After such an error the provider asks `pg_xact_status` for the outcome
of that transaction. The status `aborted` proves that nothing was stored.

A unit with a proven rollback is not quarantined. A retrying strategy starts it
again. Without one the provider repeats it if it is replayable; any other unit
returns HTTP 503 for the caller to repeat. Any other commit failure, any other
status and a failed status query keep the outcome unknown and quarantine the
session.

The other owned units do not need this proof. A read stores nothing. A fenced
delivery or repair finds its stored proof when it runs again. A rebuild of the
text order can run again without a further effect. A search rate exchange
reports an unknown outcome.

A resource creation counts as replayable on PostgreSQL. PostgreSQL's predicate
locks cover whole index pages, so two creations without any common resource can
end each other. Host mappings run again on each attempt.

The host execution strategy always covers the complete host unit. No library
below the provider adds a retry of its own.

### Re-evaluation Triggers

- EF Core changes how execution strategies treat user-initiated transactions.
- A provider unit gains an effect outside the database that cannot run after
  the commit.
- A host needs the provider to repeat work inside a transaction the host owns.

### Decision History

- 2026-12-14: Decision recorded with status proposed.
- 2026-12-14: The owner chose this option over rejecting retrying strategies
  and asked for a restartability review of all twelve units before code.
- 2026-12-14: Implemented; formal acceptance of this
  record is pending.
- 2026-12-15: Retry test for concurrent first memberships added.
- 2026-12-17: Status changed from proposed to accepted.
- 2026-12-17: Accepted by Dominic Kalkbrenner in the review of the decision records.
- 2026-12-21: A PostgreSQL serialization failure or deadlock at the commit of a
  creation counts as a rollback when the unit's own reservations are absent. The
  creation is repeated instead of reported as unconfirmed.
- 2026-12-23: The CI matrix including SQL Server on Linux x64 confirms the
  decision; no check is pending.
- 2026-12-23: Status changed from accepted to implemented.
- 2026-12-24: The record states the guideline on retries itself instead of
  naming a record of another repository.
- 2026-12-24: A commit id outside the published history is removed.
- 2026-12-25: On PostgreSQL the status of the transaction proves a rollback at
  the commit for every resource store unit. It replaces the search for identity
  reservations, which covered creations only.
- 2026-12-25: Cleanup statements that commit on their own are repeated after a
  lost lock conflict. Before, a deadlock ended the pass of the worker.
- 2026-12-27: Reads that own their transaction and the units of a security event
  delivery are repeated as well. Before, a search ended with HTTP 500 after a
  deadlock, and the report of a finished delivery was lost.

### Implementation References

- [ScimStoreExecution](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimStoreExecution.cs)
- [ScimConflictBackoff](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimConflictBackoff.cs)
- [ScimCleanup](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimCleanup.cs)
- [Unit transaction and replay loops](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimStore.Transaction.cs)
- [Retrying execution strategies](../reference/transactions.md#retrying-execution-strategies)
- [Concurrent first memberships under EnableRetryOnFailure](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlFirstMembershipRaceTests.cs)
- [Commit failures on PostgreSQL](../../tests/Doka.EntityFrameworkCore.Scim.PostgreSql.Tests/PostgreSqlScimCommitFailureTests.cs)

### Sources

- [MSSQLSERVER_1205](https://learn.microsoft.com/en-us/sql/relational-databases/errors-events/mssqlserver-1205-database-engine-error) (primary source; retrieved 2026-12-25)
- [Connection resiliency](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency) (primary source; retrieved 2026-12-15)
- [PostgreSQL: Serialization Failure Handling](https://www.postgresql.org/docs/current/mvcc-serialization-failure-handling.html) (primary source; retrieved 2026-12-21)
- [PostgreSQL: System Information Functions](https://www.postgresql.org/docs/current/functions-info.html) (primary source; retrieved 2026-12-25)
- [PostgreSQL: Transaction Isolation](https://www.postgresql.org/docs/current/transaction-iso.html) (primary source; retrieved 2026-12-21)
