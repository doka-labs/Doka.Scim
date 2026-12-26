---
id: D-002
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Reference persistence of SCIM resources behind the resource service"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-002 -- Persist resources in the host DbContext

## Context and Problem Statement

The HTTP provider, imports and application-originated writes all act on SCIM
resources through `IScimResourceService`. Something has to store the resources,
their memberships, the change journal and the delivery state. It has to commit
them together with the application's own effects, such as a local account that
follows a provisioned User. Where does the provider keep its resources, and
which implementation of the resource service does the repository treat as the
reference?

## Decision Drivers

- A SCIM write and the application's own changes for that write commit or
  roll back together.
- The application keeps control of its database, its connection and its
  migrations.
- Search, uniqueness and membership rules run in the database instead of
  loading candidates into memory.
- Several relational engines are supported without a second implementation of
  the resource rules.

## Considered Options

- EF Core store in the host's own DbContext
- Separate database owned by the provider
- Resource service contract only, without shipped persistence

## Decision Outcome

Chosen option: "EF Core store in the host's own DbContext", because the SCIM
tables then live in the application's context and transaction. Mappings
therefore commit with the SCIM write. One store implementation serves every
supported engine through its EF Core provider.

### Consequences

- Good, because `IScimResourceMapping` runs in the same unit of work as the SCIM
  change. `AddScimSharedTransactionMapping` enlists a second context on the same
  connection and transaction.
- Good, because the EF store translates every search filter into the database
  query instead of filtering candidates in memory.
- Good, because the adapters for MariaDB and MySQL, PostgreSQL, SQLite and SQL
  Server only configure the provider; the resource rules stay in one store.
- Bad, because the host has to generate and apply the migrations for the SCIM
  model. They need the same table prefix at design time and at runtime.
- Bad, because a host that brings its own `IScimResourceService` has to
  implement the capability contracts itself to get the same Bulk and transaction
  behavior. The EF store already provides them, for example
  `IScimBulkCycleStore`, `IScimHostUnitOfWork` and `IScimBulkResourceIsolation`.

### Confirmation

- The store specification suite in
  `tests/Doka.EntityFrameworkCore.Scim.Specification` runs against each adapter
  through the adapter test projects. On 2026-12-10 the SQLite project
  (`Doka.EntityFrameworkCore.Scim.Sqlite.Tests`) passed with 933 tests. The
  MariaDB project (`Doka.EntityFrameworkCore.Scim.MySql.Tests`) ran 1043 tests
  against MariaDB 12.3.4. One cursor scale test failed with a database time
  limit on a heavily loaded machine; PostgreSQL and SQL Server were not run that
  day.
- Performed 2026-12-23: CI run 51197360004 of commit 59fd6609884f on Linux x64
  ran the suite on SQLite, MariaDB, MySQL, PostgreSQL and SQL Server. The jobs
  for MariaDB, which include `MySqlCursorScaleTests`, passed.
- A negative case: a write is refused while the host holds an open transaction
  or unsaved changes on the request's context. This is described in [Bulk
  operations and admission](../reference/bulk-and-admission.md).

## Pros and Cons of the Options

### EF Core store in the host's own DbContext

- Good, because the application's effects and the SCIM change share one commit.
- Good, because the host keeps its connection, provider choice and migration
  process.
- Bad, because the SCIM model is part of the host's migrations and compiled
  model and has to be regenerated when the store's schema changes.

### Separate database owned by the provider

- Good, because the provider could manage its own schema and upgrades.
- Bad, because the application's effects would need a distributed commit or an
  outbox to stay consistent with the SCIM change.
- Bad, because the host would operate a second database for the same tenant
  data.

### Resource service contract only, without shipped persistence

- Good, because the provider would not depend on EF Core.
- Bad, because every host would re-implement search translation, uniqueness,
  memberships and the journal, and these rules would diverge between hosts.

## More Information

Registration and adapter usage are described in the
[README](../../README.md#quick-start) and in the package guide
[src/Doka.EntityFrameworkCore.Scim/README.md](../../src/Doka.EntityFrameworkCore.Scim/README.md).
[Extension points](../reference/extension-points.md) describes the behavior of
the HTTP provider on top of the store. It includes the capabilities a custom
resource service has to implement.

### Re-evaluation Triggers

- A supported engine cannot express a store rule through its EF Core provider.
- Hosts need SCIM persistence outside a relational EF Core context.

### Decision History

- 2026-12-10: Decision recorded with status proposed.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The confirmation names the run on all five engines.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/ScimStoreExtensions.cs](../../src/Doka.EntityFrameworkCore.Scim/ScimStoreExtensions.cs)
- [src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimStore.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimStore.cs)
- [src/Doka.Scim.Protocol/Provisioning/IScimResourceService.cs](../../src/Doka.Scim.Protocol/Provisioning/IScimResourceService.cs)
- [src/Doka.EntityFrameworkCore.Scim.MySql/ScimMySqlExtensions.cs](../../src/Doka.EntityFrameworkCore.Scim.MySql/ScimMySqlExtensions.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/EfScimStoreSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/EfScimStoreSpecification.cs)

### Sources

- No external sources; repository evidence only.
