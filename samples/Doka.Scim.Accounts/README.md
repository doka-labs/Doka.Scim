# Provision an application account through SCIM

The executable quickstart uses MariaDB and the Doka MySQL provider. It targets
MariaDB 12.3 LTS unless `SCIM_DEMO_MARIADB_VERSION` names another line.
It migrates an empty database, creates a SCIM group and user, adds the user to
the group, and deactivates the user. It opens new service scopes to check the
persisted application state. With .NET 10 and a local Docker daemon, run this
command from the repository root:

```sh
dotnet test --project tests/Doka.EntityFrameworkCore.Scim.MySql.Tests -c Release --filter-class '*AccountQuickstartTests'
```

[AccountQuickstartTests.cs](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/Accounts/AccountQuickstartTests.cs)
contains the calls and assertions. The test starts its own disposable MariaDB
12.3.4 on loopback. A deployed host supplies its existing database connection.

## Select the MariaDB version

Every context of the sample takes its server version from one place,
[DemoServer.cs](DemoServer.cs). Set `SCIM_DEMO_MARIADB_VERSION` to the
server's major.minor or major.minor.patch version, for example `10.11` or
`11.8.10`. Omitting it selects MariaDB 12.3. The quickstart, the import
commands, the directory examples and the EF design-time factory all read
this setting, so the store and the recipient databases stay on one line.
The quickstart and the import commands use the checked-in migration, which
targets MariaDB. The directory examples create their tables themselves and run
on [every supported engine](#run-the-directory-examples-on-another-engine).

## Import customer JSON and extra fields by CSV

The [customer import example](Imports/README.md) runs a directory file and a
personnel file against MariaDB. The directory JSON file is the main source of
the Users; the personnel CSV file patches their locale.

## Connect your application

Reference `Doka.AspNetCore.Scim`, `Doka.EntityFrameworkCore.Scim`, and
`Doka.EntityFrameworkCore.Scim.MySql` from the same Doka.Scim release.
The adapter supplies `Doka.EntityFrameworkCore.MySql`. In this checkout the
sample uses project references. In your application, add the packages. Until a
stable version exists, each command needs `--prerelease`:

```sh
dotnet add package Doka.AspNetCore.Scim
dotnet add package Doka.EntityFrameworkCore.Scim
dotnet add package Doka.EntityFrameworkCore.Scim.MySql
```

[AccountQuickstart.cs](AccountQuickstart.cs) contains the registration in one
place. The host supplies the database connection, approved group's SCIM id,
tenant, source, application target, and authenticated client binding. The example
links the `directory` source of the home tenant `example` and of the partner
tenant `example-partner` to the same accounts; each tenant links at most one
User to an account.

```csharp
builder.Services.AddQuickstartAccounts(connectionString, approvedReadersGroupId);
builder.Services.AddScimProvider();
// Register host authentication and the channels with AddScimChannels.
var app = builder.Build();
app.UseAuthentication();
app.MapGroup("/scim/v2").MapScimProvider(
    resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);
```

The [reference host](../Doka.Scim.ReferenceHost/README.md) shows the HTTPS issuer,
audience, the channel of each client and its per-schema field grants. For the sample account
handler, map the verified subject to actor `directory-provisioner`, tenant
`example`, source `directory`. Authorize only the desired operations and fields.
The executable scenario calls the same central resource service with a trusted
scope. It checks rejection of an ungranted field and rollback when the application
rejects an unauthorized actor. The scenario in this directory exercises the
transactional application integration. HTTP authentication is exercised in the
reference host tests.

## Decide what the application owns

The registration above grants the reader permission to direct members of the
approved group. For a new installation where a team inside Readers should
also grant its users the reader permission, enable indirect membership during
registration.

```csharp
builder.Services.AddQuickstartAccounts(connectionString, approvedReadersGroupId, includeIndirectReaders: true);
```

The option sets `IncludeIndirect` on this one `ScimGroupRight`. For
example, a user can belong to Readers directly and through Team. Removing
the direct membership withdraws the contribution under the default rule.
With indirect membership enabled, the contribution becomes indirect and
remains effective until the last membership path to Readers is removed.
The host retains its independently assigned `LocalReader` permission.
For an existing installation, change a deployed rule through the mapping
generation procedure in [Account links](../../docs/guides/account-links.md).

* The typed `Text<UserProfile>(user => user.DisplayName, account => account.Name)`
  assigns the display name to a local field. Setting `NameOwnedLocally` hands that
  field to the application. Changes still persist in the SCIM resource.
* A registered converter stores the uppercase language tag in the application's
  `Locale`. The original SCIM representation remains available to permitted callers.
* Both fields form a managed profile that the `directory` source owns. The host
  applies each field effect in `ApplyAsync`, so the fields follow the account link.
* [ApplicationAccountHost.cs](ApplicationAccountHost.cs) implements application
  account creation, link authorization, incarnation checks and effect handling.
  The registered account projection invokes it in the same DbContext and
  transaction as the SCIM mutation. The handler stages EF changes and leaves
  SaveChanges and commit to the provider.
* The account policy binds a particular group id in the directory inventory to
  the application's reader permission. A membership change sets or clears only
  the provider-owned contribution. Deactivation pauses that contribution and
  disables the account. The test grants a local reader permission separately and
  verifies that it survives. The application's security lock is supplied separately
  when computing effective status. The sample refreshes previously tracked,
  unchanged accounts inside the SCIM transaction before using their lock or
  field ownership. This allows administrators to change either setting in a
  separate session while a provisioning context stays open.

## Hand an account to another tenant

A person who moves from `example-partner` to `example` gets a new User in
`example`. The registration hands the application account over without host
code:

```csharp
LinkedTenants = [PartnerTenant],
Takeover = new ScimAccountTakeover(
    new ScimFilterPath(null, "externalId", null),
    [new ScimAccountInventory(PartnerTenant, Source), new ScimAccountInventory(Tenant, Source)]),
```

When the new User arrives with the `externalId` of the linked partner User,
it is linked to the existing account in the same transaction, and the link of
the partner User ends. The application keeps its account id and its local
state, and the account stays active. Run the case with:

```sh
dotnet test --project tests/Doka.EntityFrameworkCore.Scim.MySql.Tests -c Release --filter-method '*HomeUserWithThePartnerUsersExternalId*'
```

The quickstart registers its fields as a
[managed profile](../../docs/guides/account-links.md#assign-profile-ownership-and-local-edits),
which follows the account link, so after the takeover the name comes from
the new User. The [account linking guide](../../docs/guides/account-links.md#take-an-account-over)
describes the matching rules.

## Use the application's migration

[AccountContext.cs](AccountContext.cs) is a normal DbContext with
`DbSet<ScimUser> ScimUsers` and `DbSet<ScimGroup> ScimGroups`. The adapter
adds all SCIM model configuration. The sample's generated migration and snapshot
use `MyApp_`. The SCIM table becomes `MyApp_ScimUsers`. The class, DbSet,
resource type User and HTTP path /Users keep their original names.

Choose the prefix before scaffolding. An empty prefix yields `ScimUsers`,
`ScimProvider_` yields `ScimProvider_ScimUsers`, and `InstanceA_` yields
`InstanceA_ScimUsers`. Each migration contains concrete table names.
Use identical prefix, adapter and database version at design time and runtime.
Scaffold the initial migration once for a new host, then scaffold a new migration
for each upgrade and inspect the SQL before applying it. Changing an existing
prefix requires an explicit data-preserving migration.

The quickstart already includes `InitialAccounts`. To scaffold a subsequent
change in this checkout, use the reference host as the EF design-tools startup
project:

```sh
dotnet ef migrations add AccountChanges --project samples/Doka.Scim.Accounts --startup-project samples/Doka.Scim.ReferenceHost --context AccountContext
dotnet ef migrations script --project samples/Doka.Scim.Accounts --startup-project samples/Doka.Scim.ReferenceHost --context AccountContext --output accounts.sql
dotnet ef database update --project samples/Doka.Scim.Accounts --startup-project samples/Doka.Scim.ReferenceHost --context AccountContext
```

Supply `ConnectionStrings__Scim` via the host's secret configuration before
applying the migration. The executable test applies it to its private test
database. Deployment can instead give the reviewed script to the database owner.

## Select the database adapter

| Host database | Adapter package | Registration |
| --- | --- | --- |
| MariaDB 12.3 LTS | Doka.EntityFrameworkCore.Scim.MySql | `UseScimMySql(connection, prefix)` |
| MariaDB 10.11, 11.4, 11.8 or 12.3 LTS | Doka.EntityFrameworkCore.Scim.MySql | Pass `serverVersion: MySqlServerVersion.MariaDb(new Version(11, 8))` with the deployed line. |
| MySQL 8.4 or 9.7 LTS | Doka.EntityFrameworkCore.Scim.MySql | Pass `serverVersion: MySqlServerVersion.MySql(new Version(9, 7))` with the deployed line. |
| PostgreSQL | Doka.EntityFrameworkCore.Scim.PostgreSql | `UseScimPostgreSql(connection, prefix, serverVersion)` |
| SQLite | Doka.EntityFrameworkCore.Scim.Sqlite | `UseScimSqlite(connection, prefix)` |
| SQL Server | Doka.EntityFrameworkCore.Scim.SqlServer | `UseScimSqlServer(connection, prefix, compatibilityLevel)` |

For an existing host provider, keep the application's original `AddDbContext`,
call `UseScim()` inside its provider callback, for example
`UseMySql(connectionString, serverVersion, mysql => mysql.UseScim())`, and call
`services.AddScimResourceStore<AccountContext>("MyApp_")`. When creating that
context outside DI at design time, apply the same provider configuration and
`options.UseScimStore("MyApp_")`. Generate migrations for the selected
engine. The checked-in migration and executable example target MariaDB.

## Two contexts, a separate recipient, and custom resources

The examples run on MariaDB 12.3 LTS unless `SCIM_DEMO_ENGINE` names another
engine or `SCIM_DEMO_MARIADB_VERSION` another MariaDB line. Supply the connection
string of a pre-created, empty demonstration database through `SCIM_DEMO_DATABASE`.
Each database-backed invocation creates its own tables and requires a fresh database.
The outbox variants also need `SCIM_DEMO_RECIPIENT` for a second empty database.
The automated tests use two independent database servers for that case.

```sh
dotnet run --project samples/Doka.Scim.Accounts -- check-config
dotnet run --project samples/Doka.Scim.Accounts -- shared
dotnet run --project samples/Doka.Scim.Accounts -- outbox
dotnet run --project samples/Doka.Scim.Accounts -- outbox-retry
dotnet run --project samples/Doka.Scim.Accounts -- custom
```

| Example | What it verifies |
| --- | --- |
| `check-config` | Compiles a versioned label converter and proves that an undeclared source field fails during configuration. |
| `shared` | The provider opens the transaction. A second application context uses its physical connection and transaction. A new scope reads the application label after commit. A rejected label rolls back both the SCIM resource and application entry. |
| `outbox` | Only the released extension field enters the durable message. After the source commit a separate recipient context still has zero entries. A fresh delivery scope applies the same compiled converter under a target-local sequence fence and records the result. |
| `outbox-retry` | Drops the first acknowledgement after the recipient commits. Repeating the same message confirms the earlier effect through the durable target receipt. |
| `custom` | Creates a Room with its own base schema and a capacity extension, patches that extension from 4 to 12, and finds the room through an authorized SQL-backed numeric filter and sort. It uses the generic typed store without registering an account mapping. |

### Run the directory examples on another engine

Set `SCIM_DEMO_ENGINE` and pass a connection string of that engine.
[DemoAdapter.cs](Integrations/DemoAdapter.cs) shows the registration of each
engine for the SCIM store, for a separate application context and for a context
on the shared connection.

| `SCIM_DEMO_ENGINE` | Target of the generated SQL |
| --- | --- |
| `mariadb` or omitted | MariaDB 12.3, or the line of `SCIM_DEMO_MARIADB_VERSION` |
| `mysql` | MySQL 9.7 |
| `postgresql` | PostgreSQL 18 |
| `sqlserver` | SQL Server 2025 with EF compatibility level 150 |
| `sqlite` | SQLite, with the native library of the EF Core package |

On SQL Server, two levels exist. The database has a compatibility level that
the server administrator sets, 170 on SQL Server 2025. EF generates its SQL for
a level of its own, and the sample selects 150 for it.

```sh
export SCIM_DEMO_ENGINE=sqlite
export SCIM_DEMO_DATABASE="Data Source=demo.db"
export SCIM_DEMO_RECIPIENT="Data Source=recipient.db"
dotnet run --project samples/Doka.Scim.Accounts -- outbox
```

The examples bind one tenant and source. Version 1 of the directory mapping
owns the local label when the application has no override. The mapping targets
a plain profile object. The receiver checks the target, generation, field release,
and current ownership inside its own transaction before it confirms the effect.
Its demonstration principal is authorized for ordinary provisioning.

[Scoped registration and writes](Integrations/DirectoryExamples.cs) |
[Versioned field mapping](Integrations/IntegrationModels.cs) |
[Independent recipient](Integrations/DirectoryReceiver.cs) |
[Custom resource, PATCH and query](Integrations/DirectoryExamples.Custom.cs) |
[MariaDB integration tests](../../tests/Doka.EntityFrameworkCore.Scim.MySql.Tests/Accounts/DirectoryExamplesTests.cs)

Ctrl+C during a file import returns exit code 130. Each record commits on its
own, so the records written before the interruption stay; run the same file
again, and the records already applied report `Unchanged`.

An unreadable input file returns exit code 1. The diagnostic omits the file
name.
