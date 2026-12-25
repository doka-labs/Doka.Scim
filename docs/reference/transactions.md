# Transactions and retries

This reference describes the isolation of the provider's transactions, what runs
again after a conflict and what never does.

## Isolation

Units the provider opens itself run at repeatable read on MariaDB and MySQL and
at serializable on SQLite, PostgreSQL and SQL Server. On MariaDB and MySQL the
provider locks the rows each of its own decisions depends on before it decides.
Its results therefore match those of the serializable engines.

Host code that runs inside such a unit, such as resource, membership and create
mappings and `BeforeCommit` checks, reads at the same isolation. On MariaDB and
MySQL its ordinary reads return the snapshot the unit took at its first ordinary
read. They do not keep other writers away until the commit. A host check whose
answer must still hold at the commit locks the host rows it depends on. With the
`Doka.EntityFrameworkCore.MySql` provider it can use `ForUpdate()` or
`ForShare()`. Alternatively it writes a row that the competing host operation
writes as well.

`innodb_snapshot_isolation` is on by default in MariaDB 11.8 and 12.3. A locking
read of a row that another transaction changed after the snapshot then ends the
unit with a serialization failure. The provider reports it like any other
conflict. [MariaDB
innodb_snapshot_isolation](https://mariadb.com/kb/en/innodb-system-variables/#innodb_snapshot_isolation),
[MySQL consistent nonlocking
reads](https://dev.mysql.com/doc/refman/8.4/en/innodb-consistent-read.html)

## Retrying execution strategies

The SCIM context can use a retrying execution strategy, such as one enabled with
`EnableRetryOnFailure`. Every provider unit that opens its own transaction runs
as a whole through that strategy. This covers resource writes, reads that need a
serializable snapshot, searches, fenced deliveries and repairs, and search rate
exchanges. Fenced means that the target refuses an operation older than the
newest one it has applied.

After a failure the strategy classifies as transient, the unit starts again from
the beginning. Host mappings then run again, so effects outside the database
belong after the commit. When the host context already tracked entities and a
mapping ran, the provider cannot prove that the tracked graph returned to its
prior state. It does not start again, and the context requires a new instance.

A fenced delivery or repair that starts again after its commit finds its stored
proof and confirms instead of applying twice. [Connection
resiliency](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency)

A provider unit that joins a transaction of the host never repeats work itself.
The strategy of the host repeats the host's whole unit.

## Repetition without a retrying strategy

When the strategy retries on failure, the provider does not repeat a lost
serialization or deadlock conflict itself; the strategy decides. Without such a
strategy the provider repeats a replayable read or write up to four more times.
It waits between half and all of a window that starts at 20 milliseconds and
doubles with each attempt. When the conflict persists, the request returns HTTP
503 with the detail `The provisioning inventory is busy.` and stores nothing.

The same rule applies to a cleanup statement that commits on its own, such as
the purge of expired results. When its conflict persists, the worker pass or the
request that runs it fails, and a later one repeats the work.

On PostgreSQL a resource creation that such a conflict rolled back counts as
replayable. Serializable isolation there can end one of two creations that share
no resource, because its predicate locks cover whole index pages. Repeating the
creation lets it succeed or meet the winner's conflict. Its host mappings run
again on each attempt. [PostgreSQL serialization failure
handling](https://www.postgresql.org/docs/current/mvcc-serialization-failure-handling.html)

## Deadlocks on empty inventories of MariaDB and MySQL

On MariaDB and MySQL, two units that write the first group memberships of
different tenants or sources at the same time can deadlock. Their still empty
membership ranges share one locked gap of the membership index. The database
ends one of them, which the strategy or the provider repeats like any other
deadlock. Once the inventories have memberships, their ranges no longer share a
gap and the conflict becomes rare. A host that creates many tenants or sources
at the same time should enable a retrying strategy, since the provider's own
repetitions are limited. [Doka.EntityFrameworkCore.Graph: concurrent groups of
different
instances](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/v10.1.0/docs/guides/provider-setup.md#concurrent-groups-of-different-instances-on-mariadb-and-mysql)

## Failures at the commit

A failure at or after the commit of a provider write is never repeated, because
the first attempt may have committed. The strategy receives the original failure
instead of a further attempt.

One case is proven instead. On PostgreSQL the COMMIT of a resource write can
report a serialization failure (SQLSTATE 40001) or a deadlock (40P01). The
provider then asks PostgreSQL for the status of that transaction. The status
`aborted` proves that nothing was stored. The write is recorded as `RolledBack`
and treated like a write rolled back before its commit: the strategy or the
provider repeats it, or the request returns HTTP 503 with the detail `The
provisioning inventory is busy.` Any other commit failure, any other status or a
failed status query keeps the outcome unknown. [PostgreSQL system information
functions](https://www.postgresql.org/docs/current/functions-info.html)

A recognized lock conflict without that proof returns HTTP 503 with the detail `The
provisioning commit could not be confirmed.`; any other failure is reported with
HTTP 500 and no database text. [Unconfirmed
writes](errors.md#unconfirmed-writes) describes how to establish the outcome. A
search rate exchange reports the same case as
`ScimSearchRateUnavailableException` with `OutcomeUnknown` set.
