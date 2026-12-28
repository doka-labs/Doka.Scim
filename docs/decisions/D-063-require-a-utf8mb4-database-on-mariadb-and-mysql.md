---
id: D-063
status: implemented
date: 2026-12-28
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Character set of the SCIM tables on MariaDB and MySQL"
supersedes: ["D-041"]
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-063 -- Require a utf8mb4 database on MariaDB and MySQL

## Context and Problem Statement

The store compares text with binary `utf8mb4_bin` collations and stores any
Unicode text from SCIM clients. Both need `utf8mb4` columns on MariaDB and
MySQL. A table takes the default character set of its database unless it
declares one.

[D-041](D-041-declare-utf8mb4-on-every-scim-table-of-mariadb-and-mysql.md)
declared `utf8mb4` on every SCIM table. This declaration has two costs. A host
table with a string foreign key to a SCIM table has to repeat it. The optional
SafeMigrations packages accept no table with it, so a host cannot use them for
the SCIM tables.

Who makes sure that the SCIM tables use `utf8mb4`?

## Decision Drivers

- Every Unicode value a client may send is stored without loss.
- Host tables can reference SCIM tables without extra configuration.
- The SCIM model works with SafeMigrations on every supported database.

## Considered Options

- Require a database with `utf8mb4` as default character set
- The adapter declares `utf8mb4` on every SCIM table

## Decision Outcome

Chosen option: "Require a database with `utf8mb4` as default character set",
because `utf8mb4` is already the default of MariaDB 11.8 and 12.3 and of MySQL
8.4 and 9.7. Only a host on MariaDB 10.11 or 11.4 has to name it, once, when it
creates the database or in the server configuration.

The provisions of this decision are:

- The database of the store on MariaDB and MySQL has `utf8mb4` as its default
  character set. The same applies to a receiver database with the tables of
  `AddScimTargetReceipts`.
- The adapter declares no character set. The SCIM tables take the character set
  and collation of the database.

### Consequences

- Good, because SCIM and host tables share one character set and collation, and
  a foreign key between them needs no declaration.
- Good, because SafeMigrations accepts the SCIM tables.
- Bad, because the store does not work in a database with another default, such
  as `latin1`.

### Confirmation

- `MySqlScimSafeMigrationsTests` creates the SCIM tables with SafeMigrations and
  stores a user in them.
- The MariaDB and MySQL test servers run with `utf8mb4`, and every case of these
  suites uses tables without a character set of their own.

## Pros and Cons of the Options

### Require a database with `utf8mb4` as default character set

- Good, because the model contains no setting that only one provider knows.
- Bad, because a host on MariaDB 10.11 or 11.4 has one more step.

### The adapter declares `utf8mb4` on every SCIM table

- Good, because the store works in a database with any default.
- Bad, because character sets can differ between SCIM and host tables in the
  same database.
- Bad, because SafeMigrations rejects the SCIM tables.

## More Information

The setting is described in
[Database adapters, Create the database with utf8mb4](../guides/database-adapters.md#create-the-database-with-utf8mb4).

### Re-evaluation Triggers

- A host has to run the store in an existing database with another default
  character set.

### Decision History

- 2026-12-28: Decision recorded with status accepted.
- 2026-12-28: Accepted by Dominic Kalkbrenner on 2026-12-28. The default
  character set was read from the server images of MariaDB 10.11, 11.4, 11.8 and
  12.3 and of MySQL 8.4 and 9.7.
- 2026-12-28: Status changed from accepted to implemented.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/ScimModelCustomizer.cs](../../src/Doka.EntityFrameworkCore.Scim/ScimModelCustomizer.cs)
- [tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/Cases/MigrationsCases.cs](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/Cases/MigrationsCases.cs)
- [tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlServer.cs](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlServer.cs)

### Sources

- No external sources; repository evidence only.
