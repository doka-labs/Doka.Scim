---
id: D-041
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Character set of the SCIM tables on MariaDB and MySQL"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-041 -- Declare utf8mb4 on every SCIM table of MariaDB and MySQL

## Context and Problem Statement

A MariaDB or MySQL table takes the default character set of its database unless
the table declares one. Measurements on MariaDB 10.11 and 11.4 showed `latin1`
as the default of a new database on these servers. The store compares text with
binary `utf8mb4_bin` collations and stores arbitrary Unicode from SCIM clients.
In a `latin1` table those collations are invalid, and characters outside Latin-1
cannot be stored.

Which character set do the SCIM tables use when the database default is
another one?

## Decision Drivers

- The store works regardless of the database default the host chose.
- Every Unicode value a client may send is stored without loss.
- Host tables keep the choices of their host.

## Considered Options

- The adapter declares `utf8mb4` on every SCIM table
- Require the host to create the database with `utf8mb4` as default

## Decision Outcome

Chosen option: "The adapter declares `utf8mb4` on every SCIM table", because the
store then works in any database without asking the host to change its default.
Host tables stay untouched.

The provisions of this decision are:

- The MariaDB and MySQL adapter declares `utf8mb4` as the character set of
  every SCIM table; the tables take the server's collation for `utf8mb4`.
- The proof and fence tables that `AddScimTargetReceipts` adds to a receiver
  context are SCIM tables under this rule.
- Host tables keep the database default. A host table with a string foreign
  key to a SCIM table declares `utf8mb4` on that entity.

### Consequences

- Good, because the store works in a `latin1` database.
- Good, because the binary collations of the store are valid on every SCIM
  column.
- Bad, because a host foreign key to a SCIM string column needs an explicit
  character set on the host entity.

### Confirmation

- `MySqlLatin1DatabaseTests` creates every SCIM table with `utf8mb4` in a
  database whose default is `latin1`, and does the same for the tables of a
  receiver context.

## Pros and Cons of the Options

### The adapter declares `utf8mb4` on every SCIM table

- Good, because no database-level setting is required.
- Bad, because character sets can differ between SCIM and host tables in the
  same database.

### Require the host to create the database with `utf8mb4` as default

- Good, because all tables would share one character set.
- Bad, because existing host databases with another default could not use the
  store without a migration of the whole database.

## More Information

The setting is described in
[Database adapters, Keep the utf8mb4 character set](../guides/database-adapters.md#keep-the-utf8mb4-character-set).

### Re-evaluation Triggers

- MariaDB or MySQL change the default character set of new databases to
  `utf8mb4` on every supported version.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner on 2026-12-06 as a closed
  decision of the project specification, after measurements on MariaDB 10.11
  and 11.4.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The rule names the tables of a receiver context. They took the
  database default before; the adapter now declares `utf8mb4` on them.
- 2026-12-26: The rule names the method `AddScimTargetReceipts`. It named a
  method that does not exist.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/ScimMySqlCharacterSet.cs](../../src/Doka.EntityFrameworkCore.Scim/ScimMySqlCharacterSet.cs)
- [src/Doka.EntityFrameworkCore.Scim/Delivery/ScimFencedTargetModel.cs](../../src/Doka.EntityFrameworkCore.Scim/Delivery/ScimFencedTargetModel.cs)
- [tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlLatin1DatabaseTests.cs](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/MySqlLatin1DatabaseTests.cs)

### Sources

- No external sources; repository evidence only.
