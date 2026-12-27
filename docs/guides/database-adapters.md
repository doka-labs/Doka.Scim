# Configure a database adapter

Each database adapter configures the SCIM model, the membership graph and the
database-specific settings on the application's own EF Core context. Configure
the same adapter and table prefix at runtime and at design time, so that the
host migrations contain the SCIM tables the application uses.

## Configure MariaDB and MySQL

The adapter targets MariaDB 12.3 unless a server version is passed. For MySQL
9.7, pass `ScimMySqlServers.MySql`. For another version of either server, pass
the version of the deployed server, for example `MySqlServerVersion.MySql(new
Version(8, 4))`. Pass the same value when generating migrations and when
starting the application.

```csharp
static void ConfigureMySql(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimMySql(connectionString, tablePrefix: "MyApp_");
}

static void ConfigureMySqlServer(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimMySql(connectionString, tablePrefix: "MyApp_",
        serverVersion: ScimMySqlServers.MySql);
}
```

### Match the connected server

Each adapter compares the database server with its configuration when a
connection opens. A connection that the host has already opened is checked
before its first command. The context fails with an `InvalidOperationException`
that names both versions in these cases:

| Adapter | Refused server |
| --- | --- |
| MariaDB and MySQL | The other product, a release line older than the configured one, MariaDB before 10.11, MySQL before 8.4 |
| PostgreSQL | A major version older than the configured one, PostgreSQL before 15 |
| SQLite | A library before 3.46.1, a build without the JSON functions |

A newer server is accepted. The SQL Server adapter reports its evidence on
demand instead, see [Check the compatibility
level](#check-the-compatibility-level).

### Keep the utf8mb4 character set

The adapter declares `utf8mb4` as the character set of every SCIM table. The
store therefore works in a database whose default character set is another one,
for example `latin1`. The tables take the collation the server uses for
`utf8mb4`. Host tables keep the default of the database. A host table with a
string foreign key to a SCIM table needs the character set and collation of the
column it references. Declare `HasCharSet("utf8mb4")` on that entity. The two
tables that `AddScimTargetReceipts` adds to a receiver context are SCIM tables
and get the same character set there.

### Supply an existing MySQL connection

If the host supplies an existing `MySqlConnection`, set
`GuidFormat=Binary16` in its connection string before opening it.
Use `options.UseScimMySqlConnection(connection, tablePrefix, serverVersion)`
to register the same graph and SCIM model. The host retains connection ownership.
Use the shared transaction mapping when a second context must join a SCIM write.
The connection-string overload of `UseScimMySql` lets the provider set
the default GUID transport format itself.

### Index user lookups and cursor pages

The host's EF migration creates the indexes used by the adapter. An exact
`userName eq` search uses the scoped user-name key and checks the prepared value
in SQL. A search with `eq` on `id`, `externalId` or `displayName` uses a digest
key of the tenant, source and value in the same way. These indexes exist on
every engine. Other attributes have no index on their value, so `eq` on such an
attribute reads the rows of that attribute in the inventory.

With the default ID ordering, a cursor page uses an index on the inventory and
the first 128 bytes of the ID sort key. It then compares complete keys to
resolve ties. The prefix is a virtual generated column, so every row
carries it without a database plugin or server configuration change. Pages
sorted by `meta.created` or `meta.lastModified` read from an index on the
inventory and that time.

Pages sorted by `externalId` or `displayName` read from an index on the
inventory and the first eight bytes of the sort key. This applies to a search of
one resource type without a filter. Resources without a value follow all others
in ascending order, and a page that reaches them reads the whole inventory.
Values that share the first eight bytes are read together. MariaDB and MySQL
also compare such values with each other to find their order. Many of them in
one inventory therefore slow every sort by that attribute down. The first eight
bytes hold about four letters of a `userName` or `displayName`.

These sorts read every resource the search can see: `userName`, any other
attribute, and the own `meta.lastModified` of a channel.

MariaDB 12.3.4 tests used two sets of 20,000 users, one with UUID-shaped IDs and
one with sequential IDs sharing a customer prefix. On both sets the prefix
lookup examined 102 rows for a page of 100 at position 18,000. This measures
reaching the page only; the exact total that an HTTP page also requests is a
separate count over all matches. The same server with 20,000 users read one row
for `eq` on `id`, `externalId` and `displayName`. Without the digest keys it had
read all 20,000 rows. A page of 100 at position 18,000 sorted by `meta.created`
or `meta.lastModified` read 102 rows instead of 20,000. When many sort keys
share all 128 indexed bytes, the database must compare additional parts of the
keys. The amount of work then depends on the distribution of those keys.

## Configure PostgreSQL

The adapter targets PostgreSQL 18 unless a server version is passed. Supply
the version of the deployed server when it differs, for example 17.

```csharp
static void ConfigurePostgreSql(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimPostgreSql(connectionString, tablePrefix: "MyApp_");
}

static void ConfigurePostgreSql17(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimPostgreSql(connectionString, tablePrefix: "MyApp_", serverVersion: new Version(17, 0));
}
```

For a host-owned connection, call
`options.UseScimPostgreSqlConnection(connection, tablePrefix: "MyApp_")`. The
adapter registers the membership graph and leaves connection disposal to the
host. The PostgreSQL application role needs permission to create temporary
tables in its database for graph traversals.

Units run at serializable isolation. PostgreSQL can end one of two concurrent
resource creations with a serialization failure even when they share no
resource. The cause is that its predicate locks cover whole index pages. The
commit of a resource store unit can report a serialization failure or a
deadlock. The provider then asks PostgreSQL for the status of the transaction.
When it is `aborted`, the unit counts as rolled back, and a creation is repeated
like any other replayable unit
([D-010](../decisions/D-010-run-provider-units-through-the-host-execution-strategy.md)).
Any other commit failure keeps the outcome unknown and is never repeated.

### Store resource profile strings as bytea

The adapter stores `externalId`, `displayName` and `Group.members.display` as
UTF-8 in PostgreSQL `bytea` columns so these strings can contain U+0000. The EF
properties remain strings. SCIM filters and sorting use their comparison keys.

## Configure SQLite

Supply a SQLite connection string for the database owned by your application.
If your application supplies its own SQLite connection, pass it directly to the
adapter with the same SCIM prefix used by your migrations. The host retains
ownership of the connection.

```csharp
static void ConfigureSqlite(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimSqlite(connectionString, tablePrefix: "MyApp_");
}

static void ConfigureSqlite(DbContextOptionsBuilder options, DbConnection connection)
{
    options.UseScimSqliteConnection(connection, tablePrefix: "MyApp_");
}
```

### Share an in-memory database

When using a named in-memory database across contexts, use a shared cache
and keep a connection open for the lifetime of the database. Direct host
queries that execute a multi-step graph traversal require a serializable
transaction with dirty reads disabled.

### Choose the native SQLite library

The adapter uses `Microsoft.EntityFrameworkCore.Sqlite`. That package brings a
native library of its own, `SQLitePCLRaw.lib.e_sqlite3` 2.1.14 with SQLite 3.54.0
at the version this release pins. The host therefore runs the same SQLite on
every platform. `SELECT sqlite_version()` shows the version in use.

You can run another build, such as the SQLite of the operating system. Leave out
the assets of the default bundle and reference the provider of that build:

```xml
<ItemGroup>
  <PackageReference Include="SQLitePCLRaw.bundle_e_sqlite3" Version="2.1.14" ExcludeAssets="all" />
  <PackageReference Include="SQLitePCLRaw.provider.sqlite3" Version="2.1.14" />
</ItemGroup>
```

Select the provider before the first context is created:

```csharp
SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
```

The library must be SQLite 3.46.1 or later with the JSON functions. The check
under [Match the connected server](#match-the-connected-server) refuses another
library and names its version and source id. The test suite covers the default
library only. Run the tests of your host against another build before you deploy
it. See [Custom SQLite versions](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/custom-versions).

## Configure SQL Server

Use SQL Server 2025 for a new setup. It is the reference version of the adapter
and the default target of its tests. SQL Server 2019 and 2022 stay supported at
the levels of the [platform
matrix](../support-and-qualification.md#platform-matrix). The adapter never
changes the level of a database.

New configurations default to EF SQL compatibility level 150. An existing host
level of 150, 160 or 170 is preserved when the level argument is omitted. The
adapter refuses to guess when EF does not report a level.

The SCIM model is bound to the level EF generates SQL for. EF fails to build or
load the model with an `InvalidOperationException` in two cases:

- EF does not report the level, for example after an EF Core update that
  describes its options differently.
- A later `UseSqlServer` call sets another level than the one
  `UseScimSqlServer` recorded. Pass the new level to `UseScimSqlServer`.

```csharp
static void ConfigureSqlServer(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimSqlServer(connectionString, tablePrefix: "MyApp_");
}
```

For a host-owned connection, call
`options.UseScimSqlServerConnection(connection, tablePrefix: "MyApp_")`. The
adapter registers the membership graph and leaves connection disposal to the
host.

### Check the compatibility level

For a readiness check, await
`context.ReadScimSqlServerCompatibilityAsync(cancellationToken)`. It reads the
connected server's product version and engine edition, the current database's
compatibility level, and the effective EF generator level. `IsWithinMatrix` is
true for a supported combination, false for a known mismatch, and null for
insufficient evidence. If the server does not answer, `Failure` holds the error
and the server values are null. `Failure` also holds the error when the SCIM
model refuses the EF level; the probe then does not ask the server, and
`EfLevel` is null if EF does not report a level. The probe performs a read on demand. Database level
changes remain under host administration. See the [Microsoft SQL Server database
catalog](https://learn.microsoft.com/en-us/sql/relational-databases/system-catalog-views/sys-databases-transact-sql).

## Enable group memberships

Each adapter configures the matching Doka.EntityFrameworkCore.Graph package on
the same context at runtime and at design time. Each tenant and provisioning
source has its own directed graph over the SCIM resource and membership tables.
Group writes use the host's SCIM transaction, including transitive membership
changes, dependent resource revisions and journal entries.

Hosts supplying EF's internal service provider can call
`services.AddScimStoreServicesFromOptions(builder.Options)` with the same
configured options before building that provider. This registers the
database adapter, graph services and SCIM model with the configured prefix. It
includes the services the adapter needs on a connection, such as the digest
function on SQLite. A provider without them fails when the context is used.

### Keep the membership delta to one save

A group write hands Graph the edge changes of its save. Graph derives the change
of the transitive memberships from these edges alone. The walk therefore does
not read the other memberships of the tenant and source. The write still grows
with the tenant. On MariaDB, Graph locks the range of the tenant and source in
the resource table before it writes. It does so with a count over all its
resources. On MariaDB 12.3 with about 10,000 resources in one tenant, this lock
took about 120 to 160 ms of every group write. A PUT of a group with 10 members
took about 220 ms instead of about 46 ms in a tenant with 60 resources. Graph
must prove that the save is the only writer of the membership tables. Without
that proof it falls back to a comparison of the whole graph instance. The result
is exact either way; only the cost differs, so the fallback shows only in the
duration of group writes.

The proof needs:

- No trigger on any table of the database, including tables of other
  applications that share it. The SCIM model creates none.
- No cascading or value-setting foreign key on the SCIM resource, membership
  and journal inventory tables. The SCIM model creates none.
- On MariaDB and MySQL, the `TRIGGER` privilege of the application account on
  the schema, for example `GRANT TRIGGER ON app_db.* TO 'app'@'%'`. The
  servers hide triggers from accounts without it. The privilege also lets the
  account create and drop triggers in the schema.
- On SQL Server, the `VIEW DEFINITION` permission of the application account
  on the database, for example `GRANT VIEW DEFINITION TO app_user`, for the
  same reason.

PostgreSQL and SQLite need no additional privilege. See
[Doka.EntityFrameworkCore.Graph: delta of one
save](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/v10.1.0/docs/performance/scalability.md#delta-of-one-save).

### Leave Graph's change journal off

Graph offers an optional change journal of its own, separate from the [resource
change history](../reference/change-journal.md). Its documentation recommends
the journal for frequent, local structural deltas that are not one save. See
Scalability, sections "Delta of one save" and "When to enable capture". For the
delta of one save it states that no journal and no migration is necessary.
Doka.Scim writes every group change as one save, so it does not enable the
journal and needs none.

Do not enable it from the host model. On MariaDB and MySQL, the journal installs
triggers in the database. The delta of one save requires a database without
triggers. Every group write would then take the comparison of the whole graph
instance, and every writer of the graph tables would pay for the triggers. Graph
also does not accept the SCIM model for the journal on these servers:
`PreferChangeJournal()` keeps the model without a journal, and
`UseMariaDbChangeJournal()` rejects it. The journal requires the primary key of
the resource table to consist of the tenant and resource keys.

### Generate the migration

Scaffold the host migration with the adapter and runtime table prefix
configured at design time, before deploying the new model. The migration
creates the membership graph tables together with the SCIM store.

The generated snapshot, migration designer and compiled model name the
membership graph by a string token of its assembly and full type name. They
build without an import of `Doka.EntityFrameworkCore.Scim`, and a host type
named `ScimMembershipGraph` in the migration or compiled-model namespace does
not replace it. The package-consumer check in
`eng/package-consumer/graph_type_identity.py` generates both with such
same-name host types. It compares the access type in the snapshot, migration
target and selected compiled model. It then applies the migration and reads a
nested group membership through the same model the application uses. Pass
`--model-only` to check the three generated type identities and pending model
changes without opening a database. This also works for the SQL Server adapter
on a machine without a SQL Server instance.

## Fill the new required columns

A migration that adds one of these columns to a table with rows has to give the
existing rows a value:

| Table | Column | Value for existing rows |
| --- | --- | --- |
| `ScimDeliveryMessages` | `PayloadState` | 1 where `Payload` holds a value, otherwise 0 |
| `ScimIdempotencyKeys` | `Claim` | empty text |
| `ScimAsyncOperations` | `Attempts` and `NextAttempt` | 0, so accepted requests are due at once |

1. Stop all instances of the host.
2. Set `defaultValue` in each generated `AddColumn` call to `""` or `0`. EF Core
   scaffolds these values for some databases; the MariaDB and MySQL provider
   leaves the choice to you and generates no SQL without it.
3. Add the statement below after the `AddColumn` calls. Without it, the cleanup
   treats the stored values of every existing message as already removed.
4. Remove the defaults again with `AlterColumn` where your database supports it.
   An instance of an earlier build then fails on its first insert instead of
   storing a wrong state.

```sql
UPDATE Directory_ScimDeliveryMessages
SET PayloadState = 1
WHERE Payload IS NOT NULL;
```

The migration `ScheduleAsyncWorkAndIndexCleanup` of the [reference
host](../../samples/Doka.Scim.ReferenceHost/Migrations/) contains all of these
steps for MariaDB, including the voucher transfers below.

## Assign stored voucher transfers to their route

The voucher transfer table has the nullable column `Pipeline`. It names the route
that staged a transfer, including the collection of the Device. No route changes
a transfer without this value. A migration that adds the column to a table with
rows has to fill it.

The migration erases the voucher copy of every transfer without a unique route.
Count these transfers before you upgrade. The statement reads no voucher and
returns only a number:

```sql
SELECT COUNT(*)
FROM Directory_ScimFdoTransfers
WHERE Envelope IS NOT NULL
    AND (
        SELECT COUNT(DISTINCT message.Pipeline)
        FROM Directory_ScimDeliveryMessages message
        WHERE message.OperationId = Directory_ScimFdoTransfers.OperationId
            AND message.Tenant = Directory_ScimFdoTransfers.Tenant
            AND message.Source = Directory_ScimFdoTransfers.Source
            AND message.Target = Directory_ScimFdoTransfers.Owner
            AND message.Mapping = Directory_ScimFdoTransfers.Mapping
            AND message.Generation = Directory_ScimFdoTransfers.Generation
            AND message.ResourceId = Directory_ScimFdoTransfers.ResourceId
    ) <> 1;
```

With the result 0, every open transfer continues after the upgrade. With another
result, either let the previous version finish its deliveries first, or plan to
write that many vouchers again. The number includes copies that have already
expired.

1. Stop all instances of the host. A worker of the earlier build does not write
   the column. Count again, because the number can have changed.
2. Add the statements below to the migration, after the statement that adds the
   column. Use the table names of your migration in place of
   `Directory_ScimFdoTransfers` and `Directory_ScimDeliveryMessages`. PostgreSQL
   needs double quotes around every name with uppercase letters.
3. Apply the migration and start the instances.

```sql
UPDATE Directory_ScimFdoTransfers
SET Pipeline = (
    SELECT CASE WHEN COUNT(DISTINCT message.Pipeline) = 1 THEN MIN(message.Pipeline) END
    FROM Directory_ScimDeliveryMessages message
    WHERE message.OperationId = Directory_ScimFdoTransfers.OperationId
        AND message.Tenant = Directory_ScimFdoTransfers.Tenant
        AND message.Source = Directory_ScimFdoTransfers.Source
        AND message.Target = Directory_ScimFdoTransfers.Owner
        AND message.Mapping = Directory_ScimFdoTransfers.Mapping
        AND message.Generation = Directory_ScimFdoTransfers.Generation
        AND message.ResourceId = Directory_ScimFdoTransfers.ResourceId
)
WHERE Pipeline IS NULL;

UPDATE Directory_ScimFdoTransfers
SET Envelope = NULL, ErasureReason = 'transfer-unassigned', Revision = Revision + 1
WHERE Pipeline IS NULL AND Envelope IS NOT NULL;
```

The first statement copies the route from the delivery message of the same
transfer, if exactly one route matches. The second statement erases the voucher
copy of every other transfer, because no route may use it. An open delivery of
such a transfer is blocked with the reason `transfer-unassigned`. If an earlier
import had an unknown outcome, it stays `Unknown` with the same reason.

Such a transfer does not start again on its own:

1. Find the Devices after the upgrade:

   ```sql
   SELECT Tenant, Source, ResourceId, OperationId
   FROM Directory_ScimFdoTransfers
   WHERE ErasureReason = 'transfer-unassigned';
   ```

2. Ask the owner whether it already holds the voucher of the Device.
3. If a delivery message with this `OperationId` is open, resolve it as [Target
   delivery is
   blocked](../runbooks/deployment-and-recovery.md#target-delivery-is-blocked)
   describes. A new voucher waits behind it until then.
4. If the owner does not hold the voucher, let the SCIM client write it again. The
   same value is enough. The write creates a new transfer with a new deadline.
5. Delete the old row after the review. No worker removes it.

## Change the table prefix

The prefix is part of every table name and of the index and key names that EF
Core derives from it, such as `IX_` and `FK_` names. Names that start with
`DGIX_` or `DGFK_` belong to the membership graph and do not carry it. A new
prefix therefore needs a migration that renames the tables and keeps the rows.

1. Stop all instances of the host. An instance with the old prefix no longer
   finds its tables after the migration.
2. Pass the new prefix at design time and at runtime, and build the host.
3. Scaffold a migration and read it. It must contain `RenameTable` for every
   SCIM table and no `DropTable`.
4. Apply the migration and start the instances.

Resource IDs, versions, account links, the journal, pending operations and
cursors keep their values. The package check of this repository changes the
prefix over stored data in this way on every engine.

## Use a compiled EF model

If the host uses a compiled model, configure its design-time context with
the same SCIM database adapter and table prefix as at runtime. After each
model change, scaffold and apply the host migration and regenerate the
compiled model with `dotnet ef dbcontext optimize` before serving requests.

## Select the order of case-exact strings

RFC 7644 asks for a "case-sensitive Unicode alphabetic sort order" for
`caseExact: true` attributes and names no algorithm. The store offers two
orders for them:

| Order | Example | Definition |
| --- | --- | --- |
| `ScimTextOrder.CodePoint` (default) | `A B C a b` | Unicode code point |
| `ScimTextOrder.UnicodeCollation` | `a A b B C` | Unicode Collation Algorithm (UTS #10), default table |

Select the second order on the context options, next to the adapter:

```csharp
services.AddDbContext<ApplicationContext>(options =>
{
    options.UseScimPostgreSql(connectionString, tablePrefix: "MyApp_");
    options.UseScimTextOrder(ScimTextOrder.UnicodeCollation);
});
```

The order applies to sorting and to the filter operators `gt`, `ge`, `lt` and
`le`, on `caseExact: true` strings and references only. Strings with
`caseExact: false`, such as `userName`, always use the Unicode Collation
Algorithm.

The stored sort keys depend on the order, so it is valid for the whole
database. The database records the order; without a record it is the code point
order. A host configured for another order receives HTTP 503 on searches and
writes instead of wrongly sorted results.

To change the order of a database that already holds resources, stop the hosts
of the previous order and configure the new one. Then call the store once from a
host administration service:

```csharp
long rewritten = await store.RebuildTextOrderAsync(catalog, cancellationToken);
```

`store` is the `EfScimStore<TContext>` of the configured context and `catalog`
declares every stored resource type. The call rewrites the keys of all tenants
in one transaction, so its duration and its locks grow with the database. It
returns the number of rewritten resources, and zero when the order already
matches. Cursors issued in the previous order answer HTTP 400 `invalidCursor`
afterwards.
