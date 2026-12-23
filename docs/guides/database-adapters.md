# Configure a database adapter

Each database adapter configures the SCIM model, the membership graph and the
database-specific settings on the application's own EF Core context. Configure
the same adapter and table prefix at runtime and at design time, so that the
host migrations contain the SCIM tables the application uses.

## Configure MariaDB and MySQL

The adapter targets MariaDB 12.3 unless a server version is passed. For another
MariaDB version or for MySQL, pass the server version to the same
adapter when generating migrations and when starting the application. This
example targets MySQL 9.7.4. Use the deployed version for a MySQL 8.4 host as
well.

```csharp
static void ConfigureMySql(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimMySql(connectionString, tablePrefix: "MyApp_");
}

static void ConfigureMySqlServer(DbContextOptionsBuilder options, string connectionString)
{
    options.UseScimMySql(connectionString, tablePrefix: "MyApp_",
        serverVersion: Doka.EntityFrameworkCore.MySql.MySqlServerVersion.MySql(new Version(9, 7, 4)));
}
```

### Keep the utf8mb4 character set

The adapter declares `utf8mb4` as the character set of every SCIM table. The
store therefore works in a database whose default character set is another one,
for example `latin1`. The tables take the collation the server uses for
`utf8mb4`. Host tables keep the default of the database. A host table with a
string foreign key to a SCIM table needs the character set and collation of the
column it references. Declare `HasCharSet("utf8mb4")` on that entity.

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
in SQL. With the default ID ordering, a cursor page uses an index on the
inventory and the first 128 bytes of the ID sort key. It then compares complete
keys to resolve ties. The prefix is a virtual generated column, so every row
carries it without a database plugin or server configuration change.

MariaDB 12.3.4 tests used two sets of 20,000 users, one with UUID-shaped IDs
and one with sequential IDs sharing a customer prefix. On both sets the
prefix lookup examined 102 rows for a page of 100 at position 18,000. This
measures reaching the page only; the exact total that an HTTP page also
requests is a separate count over all matches.
When many sort keys share all 128 indexed bytes, the database must compare
additional parts of the keys. The amount of work then depends on the
distribution of those keys.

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
commit of a creation can report a serialization failure or a deadlock while a
fresh read finds none of the identity reservations the creation wrote. The
provider then records the creation as rolled back and repeats it like any other
replayable unit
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

## Configure SQL Server

New configurations default to EF SQL compatibility level 150. An existing host
level of 150, 160 or 170 is preserved when the level argument is omitted.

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
insufficient evidence. The probe performs a read on demand. Database level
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
database adapter, graph services and SCIM model with the configured prefix.

### Keep the membership delta to one save

A group write hands Graph the edge changes of its save. Graph derives the change
of the transitive memberships from these edges alone. The walk therefore does
not read the other memberships of the tenant and source. The write still grows
with the tenant: on MariaDB, Graph locks the range of the tenant and source in
the resource table with a count over all its resources before it writes. On
MariaDB 12.3 with about 10,000 resources in one tenant, this lock took about 120
to 160 ms of every group write. A PUT of a group with 10 members took about 220
ms instead of about 46 ms in a tenant with 60 resources. Graph must prove that
the save is the only writer of the membership tables. Without that proof it
falls back to a comparison of the whole graph instance. The result is exact
either way; only the cost differs, so the fallback shows only in the duration of
group writes.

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
change history](../reference/change-journal.md). Its documentation (Scalability,
sections "Delta of one save" and "When to enable capture") recommends the
journal for frequent, local structural deltas that are not one save. For the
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
`tests/PackageConsumer/graph_type_identity.py` generates both with such
same-name host types. It compares the access type in the snapshot, migration
target and selected compiled model. It then applies the migration and reads a
nested group membership through the same model the application uses. Pass
`--model-only` to check the three generated type identities and pending model
changes without opening a database. This also works for the SQL Server adapter
on a machine without a SQL Server instance.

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
