# Limitations

## Inventory by responsibility

### Doka.Scim

| Limitation | Effect | Details |
| --- | --- | --- |
| Password equality searches are not implemented | A filter that compares `password` never finds a User. In the query of a GET it receives HTTP 403 `sensitive`. In the body of a POST search it receives HTTP 400 `invalidFilter`, also with the comparison grant. With that grant an exhausted budget gives HTTP 429 instead | [D-032](decisions/D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md) |
| A Bulk request is not one transaction | Each operation commits on its own, except creations that refer to each other; a failure leaves the earlier operations applied | [Bulk](architecture/bulk-and-async.md#bulk) |
| Bulk operations rarely run in parallel | Any resource mapping or durable delivery keeps every Bulk request in request order, and so do the PostgreSQL and SQL Server adapters | [D-005](decisions/D-005-run-bulk-operations-in-request-order-unless-proven-independent.md) |
| A write never joins a transaction of the host | A request that meets an open host transaction, or unsaved changes on its context, fails with HTTP 500 and writes nothing | [Bulk operations and admission](reference/bulk-and-admission.md) |
| Writes outside the store are not supported for SCIM tables | Supported paths are SCIM over HTTP, the REST and file channels, and the public methods of the store. The check in `SaveChanges` refuses other changes to SCIM rows, but it sees only tracked entities. `ExecuteUpdate`, `ExecuteDelete`, raw SQL and other programs bypass it, so versions, journal, events and account rights stay unchanged | [Create application users only through SCIM](guides/without-http-provider.md#create-application-users-only-through-scim) |
| A commit without a confirmed outcome is not repeated | The client receives HTTP 503 for a lock conflict or HTTP 500 for any other failure of the commit, although the write may be stored; the host reconciles | [D-010](decisions/D-010-run-provider-units-through-the-host-execution-strategy.md) |
| Deep index pages cost more | An index page reaches the database as an offset, so its cost grows with `startIndex`. It also counts all matches exactly. Cursor pages avoid the offset, and a `CursorEstimator` avoids their count | [D-008](decisions/D-008-keep-rfc-7644-index-pagination-next-to-cursors.md) |
| A cursor walk is no snapshot | A walk over data that changes meanwhile can miss or repeat a resource | [D-036](decisions/D-036-define-cursor-pagination-rules-left-open-by-rfc-9865.md) |
| The order of case-exact strings is one setting per database | A change rewrites the sort keys of all tenants and ends the cursors issued before | [Select the order of case-exact strings](guides/database-adapters.md#select-the-order-of-case-exact-strings) |
| One password derivation runs at a time by default | Further password writes answer HTTP 503 until the host allows waiting or more derivations | [D-033](decisions/D-033-store-structured-argon2id-verifiers-with-an-optional-host-pepper.md) |
| The password blocklist is fixed per package version | A host that needs current breach data adds its own policy | [D-029](decisions/D-029-check-new-passwords-against-length-and-an-offline-blocklist.md) |
| A Full event feed can have gaps | A change that a Full-only feed cannot represent is blocked until its agreement is corrected; the write itself succeeds. [InspectPublication](guides/set-push.md#check-a-full-only-agreement) lists the attributes concerned | [D-039](decisions/D-039-decouple-scim-writes-from-full-event-representability.md) |
| The result directory of asynchronous Bulk is a Doka profile | A general SCIM client has to be told how to read it; the [profile](reference/async-and-events.md#completion-directory) describes it | [D-018](decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md) |
| A permit of the shared admission budget survives its process | Capacity stays occupied after a crash until an operator proves that the work ended | [Shared capacity stays occupied](runbooks/deployment-and-recovery.md#shared-capacity-stays-occupied) |
| Trimming and native AOT are not qualified | No package declares support for either | [Platform matrix](support-and-qualification.md#platform-matrix) |

### ASP.NET Core and Kestrel

| Limitation | Effect | Details |
| --- | --- | --- |
| HTTP/3 is not qualified | A host that enables it has to verify the limits itself | [Kestrel limits](reference/request-limits.md#kestrel-limits) |
| Request line, header and data-rate limits belong to the listener | They also apply to other applications on the listener, and Kestrel can reject a request without a SCIM error | [Kestrel limits](reference/request-limits.md#kestrel-limits) |
| Protection against slow bodies needs the runtime 10.0.16 | On an earlier runtime a slow HTTP/2 stream can hold its connection open; the provider does not detect this | [D-006](decisions/D-006-rely-on-kestrel-for-slow-request-bodies.md) |

### Database engines

| Limitation | Effect | Details |
| --- | --- | --- |
| Host code in a unit reads a snapshot on MariaDB and MySQL | An ordinary read of a mapping does not keep other writers away; the mapping locks the rows it relies on | [Isolation](reference/transactions.md#isolation) |
| First memberships of different tenants can deadlock on MariaDB and MySQL | A retrying execution strategy of the host repeats the losing write. Without one the client receives HTTP 503, nothing is stored, and the client repeats the request | [Deadlocks on empty inventories](reference/transactions.md#deadlocks-on-empty-inventories-of-mariadb-and-mysql) |
| PostgreSQL can end one of two unrelated creations | The provider repeats it up to four times, and host mappings run again on each attempt | [Configure PostgreSQL](guides/database-adapters.md#configure-postgresql) |
| PostgreSQL needs temporary tables | The application role needs the permission to create them for graph traversals | [Configure PostgreSQL](guides/database-adapters.md#configure-postgresql) |
| SQL Server is tested on x64 only | The container images exist only for that architecture; other hosts have no evidence | [Local verification levels](support-and-qualification.md#local-verification-levels) |
| SQL Server supports the compatibility levels 150, 160 and 170 | Another level is outside the matrix | [Check the compatibility level](guides/database-adapters.md#check-the-compatibility-level) |

### Doka.EntityFrameworkCore.Graph

| Limitation | Effect | Details |
| --- | --- | --- |
| A group write locks the resources of its tenant and source on MariaDB and MySQL | Its duration grows with the size of the tenant, and other writes there wait | [Keep the membership delta to one save](guides/database-adapters.md#keep-the-membership-delta-to-one-save) |
| Triggers or missing privileges make group writes slower | Graph compares the whole membership graph when it cannot prove that the save is the only writer | [Keep the membership delta to one save](guides/database-adapters.md#keep-the-membership-delta-to-one-save) |
| The change journal of Graph is not available on MariaDB and MySQL | Graph does not accept the SCIM model for it; Doka.Scim does not need it | [Leave Graph's change journal off](guides/database-adapters.md#leave-graphs-change-journal-off) |

### Microsoft Entra ID and Okta

| Limitation | Effect | Details |
| --- | --- | --- |
| No test runs against a real tenant | The profiles follow the documented request forms; behavior outside them has no evidence | [D-027](decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md) |
| The Entra profile needs an inventory without conflicts | Its activation is refused until the reported conflicts are corrected | [Activate the Entra profile of a connection](guides/entra-profile.md) |
| The Okta profile ignores a password on creation | A connection that syncs real passwords sets them after the creation | [D-027](decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md) |
| Both clients look up Users by a filter in the URL | Email addresses can appear in the logs of the host and its proxies | [D-061](decisions/D-061-refuse-personal-data-in-get-filters.md) |

### Application

| Limitation | Effect | Details |
| --- | --- | --- |
| The provider cannot verify a TLS proxy | Behind a proxy, every request is refused until the host registers its own check | [Host the provider behind a reverse proxy](guides/hosting-behind-a-proxy.md) |
| Replicas need the same Data Protection keys | Otherwise a cursor or a sealed value of one replica fails on another | [D-034](decisions/D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md) |
| Access records need a consumer of the host | Without one, only the change journal remains | [Audit access to SCIM endpoints](guides/access-audit.md) |
| Incident notices need a sink of the host | Without one, no notice is sent, and a blocked delivery that affects access is visible only in the log and the store | [Blocked deliveries and incidents](architecture/events-and-deliveries.md#blocked-deliveries-and-incidents) |
| Device deletion has no network effect of its own | Without a registered policy the deletion is only recorded as not assessed | [D-045](decisions/D-045-trigger-host-network-policy-on-device-deletion-and-keep-device-logs-minimal.md) |
| Effects outside the database are not rolled back | A mapping can run more than once, so external effects belong after the commit | [Retrying execution strategies](reference/transactions.md#retrying-execution-strategies) |

## Maintenance contract

A limitation is added in the pull request that introduces or discovers it. It is
changed or removed in the pull request that changes or lifts it. When a decision
record names the limitation, the same pull request updates that record. A
limitation of a platform stays until a supported version of the platform lifts
it.

## Primary sources

- [RFC 7644, section 3.4.2.4, pagination](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.4)
- [RFC 7644, section 3.7, Bulk operations](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7)
- [RFC 9865, cursor-based pagination](https://www.rfc-editor.org/rfc/rfc9865.html)
- [EF Core: connection resiliency](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency)
- [ASP.NET Core: Kestrel options](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/options?view=aspnetcore-10.0)
- [MySQL: consistent nonlocking reads](https://dev.mysql.com/doc/refman/8.4/en/innodb-consistent-read.html)
- [PostgreSQL: serialization failure handling](https://www.postgresql.org/docs/current/mvcc-serialization-failure-handling.html)
- [Doka.EntityFrameworkCore.Graph 10.1.0: delta of one save](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/v10.1.0/docs/performance/scalability.md#delta-of-one-save)
