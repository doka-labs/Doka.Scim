# Doka.Scim

[![CI](https://github.com/doka-labs/Doka.Scim/actions/workflows/ci.yml/badge.svg)](https://github.com/doka-labs/Doka.Scim/actions/workflows/ci.yml)
[![NuGet Core](https://img.shields.io/nuget/v/Doka.Scim.svg?label=NuGet%20Core)](https://www.nuget.org/packages/Doka.Scim)
[![NuGet Protocol](https://img.shields.io/nuget/v/Doka.Scim.Protocol.svg?label=NuGet%20Protocol)](https://www.nuget.org/packages/Doka.Scim.Protocol)
[![NuGet ASP.NET Core](https://img.shields.io/nuget/v/Doka.AspNetCore.Scim.svg?label=NuGet%20ASP.NET%20Core)](https://www.nuget.org/packages/Doka.AspNetCore.Scim)
[![NuGet EF Core](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Scim.svg?label=NuGet%20EF%20Core)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim)
[![NuGet MySQL / MariaDB](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Scim.MySql.svg?label=NuGet%20MySQL%20%2F%20MariaDB)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql)
[![NuGet PostgreSQL](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Scim.PostgreSql.svg?label=NuGet%20PostgreSQL)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql)
[![NuGet SQLite](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Scim.Sqlite.svg?label=NuGet%20SQLite)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite)
[![NuGet SQL Server](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.Scim.SqlServer.svg?label=NuGet%20SQL%20Server)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.SqlServer)
[![NuGet Testing](https://img.shields.io/nuget/v/Doka.Scim.Testing.svg?label=NuGet%20Testing)](https://www.nuget.org/packages/Doka.Scim.Testing)
[![License: AGPL-3.0-only](https://img.shields.io/badge/license-AGPL--3.0--only-blue.svg)](LICENSE)
[![Line coverage](https://doka-labs.github.io/Doka.Scim/quality/badges/line-coverage.svg)](https://doka-labs.github.io/Doka.Scim/quality/coverage.html)
[![Branch coverage](https://doka-labs.github.io/Doka.Scim/quality/badges/branch-coverage.svg)](https://doka-labs.github.io/Doka.Scim/quality/coverage.html)
[![Quality gate](https://doka-labs.github.io/Doka.Scim/quality/badges/quality-gate.svg)](https://doka-labs.github.io/Doka.Scim/quality/gates.html)

Doka.Scim is a SCIM 2.0 provider library for ASP.NET Core applications that
keep their users and groups in a relational EF Core 10 store. Identity
providers and HR systems create, change and deactivate users through it, and
the application reacts in the same database transaction. The HTTP endpoints,
imports and local writes use the same resource service.

- **SCIM 2.0 endpoints:** discovery, resources, search, PATCH, Bulk and `/Me`
  below one ASP.NET Core route group.
- **Your database:** resources, memberships, change history and delivery state
  live in the application's own DbContext, on MariaDB, MySQL, PostgreSQL,
  SQLite or SQL Server.
- **Channels:** each client has its own operations, field rights, ranks and
  versions, whether it sends SCIM, REST, CSV or JSON.
- **Client profiles:** Microsoft Entra ID and Okta conventions apply only to
  the channels that select them.
- **Accounts and rights:** source users become local accounts, and group
  membership, also nested, becomes application rights.
- **Events and deliveries:** committed changes reach other systems as Security
  Event Tokens or through durable target deliveries.
- **More than users:** custom resource types, custom schema extensions, and the
  Device and EndpointApp resources of RFC 9944.
- **Large results and long work:** cursor pagination (RFC 9865) and
  asynchronous requests (RFC 9967).
- **Testing:** a package that runs the application's own assertions against an
  isolated loopback host.

## Contents

- [When to consider](#when-to-consider)
- [Release lines](#release-lines)
- [Packages](#packages)
- [Prerequisites](#prerequisites)
- [Installation](#installation)
- [Quick start](#quick-start)
- [Documentation](#documentation)
- [Community and support](#community-and-support)
- [License](#license)

## When to consider

Consider Doka.Scim when an application keeps its accounts in a relational
EF Core 10 context and wants to receive SCIM provisioning into that same
context. These points set it apart:

- **One transaction:** a SCIM change, the application's own effects and the
  record of outgoing deliveries commit together or not at all. See
  [Architecture](docs/architecture.md).
- **Rights per client and field:** a field that a channel does not list does
  not exist for that client. When several clients write one field, a
  configured rank decides. See
  [D-055](docs/decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md).
- **One path for every source:** SCIM, REST, CSV and JSON input run the same
  validation, field rights and history. The application writes one mapping. See
  [D-054](docs/decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md).
- **Traceable conformance:** every statement of RFC 7642, 7643, 7644, 9865,
  9944, 9967, 8935 and 8936 is listed with its state and tests in the
  [conformance view](docs/conformance/README.md).
- **External testers:** four SCIM testers of other projects check the reference
  host. Every check that does not pass is listed with its reason and RFC text in
  [External SCIM testers](docs/reference/external-testers.md).
- **Documented client conventions:** behavior that a client needs but the RFCs
  do not allow is an opt-in per channel, not a general relaxation. See
  [Activate the Entra profile of a connection](docs/guides/entra-profile.md).

Consider an alternative in these cases:

- **You want to own all of the endpoint code.** Microsoft publishes
  [SCIM reference code](https://github.com/AzureAD/SCIMReferenceCode) as a
  starting point for an endpoint of your own.
- **Your resources live outside a relational EF Core context.** A host can
  supply its own `IScimResourceService`, but then implements the store
  behavior itself, see
  [D-002](docs/decisions/D-002-persist-resources-in-the-host-dbcontext.md).
- **The AGPL does not fit your product** and a commercial license is not an
  option either, see [License](#license).

These limits matter most when you choose:

- The library needs .NET 10, ASP.NET Core 10 and EF Core 10.
- The application authenticates its clients. The library contains no identity
  provider and issues no tokens.
- HTTP/3 is not qualified.
- Password equality searches are not available.
- On MariaDB and MySQL, the cost of a group write grows with the number of
  resources in its tenant and source.

[Limitations](docs/limitations.md) lists all known limits.

## Release lines

| Doka line | .NET / EF Core | Branch | Maintenance scope |
| --- | --- | --- | --- |
| 10.x | .NET 10 / EF Core 10 | [`main`](https://github.com/doka-labs/Doka.Scim/tree/main) | Only the latest release receives fixes. |

Every version before `10.0.0` is a release candidate, for example `10.0.0-rc.2`.
Its public API and behavior can change until `10.0.0`, as
[Versioning](VERSIONING.md#pre-releases) describes.
[Maintenance](docs/support-and-qualification.md#maintenance) states what is
maintained.

## Packages

| Package | Purpose |
| --- | --- |
| `Doka.Scim` | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| `Doka.Scim.Protocol` | Parsing and validation of SCIM requests for clients, importers and services. |
| `Doka.AspNetCore.Scim` | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| `Doka.EntityFrameworkCore.Scim` | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| `Doka.EntityFrameworkCore.Scim.MySql` | Adapter for a host-owned MariaDB or MySQL database. |
| `Doka.EntityFrameworkCore.Scim.PostgreSql` | Adapter for a host-owned PostgreSQL database. |
| `Doka.EntityFrameworkCore.Scim.Sqlite` | Adapter for a host-owned SQLite database. |
| `Doka.EntityFrameworkCore.Scim.SqlServer` | Adapter for a host-owned SQL Server database. |
| `Doka.Scim.Testing` | Synthetic SCIM requests and an isolated Kestrel test host. |

## Prerequisites

- An ASP.NET Core application targeting `net10.0` on runtime 10.0.16 or later;
  [D-006](docs/decisions/D-006-rely-on-kestrel-for-slow-request-bodies.md)
  gives the reason for that patch.
- EF Core 10 and one of the databases below.
- An authentication scheme of the application for its provisioning clients.
- HTTPS, terminated by Kestrel or by a reverse proxy that the application
  registers as trusted.

### Supported databases

| Database | Supported versions | Adapter package |
| --- | --- | --- |
| MariaDB | 10.11, 11.4, 11.8, 12.3 | `Doka.EntityFrameworkCore.Scim.MySql` |
| MySQL | 8.4, 9.7 | `Doka.EntityFrameworkCore.Scim.MySql` |
| PostgreSQL | 15, 16, 17, 18, 19 | `Doka.EntityFrameworkCore.Scim.PostgreSql` |
| SQLite | the version that `Microsoft.EntityFrameworkCore.Sqlite` 10 brings | `Doka.EntityFrameworkCore.Scim.Sqlite` |
| SQL Server | 2019, 2022, 2025 with compatibility level 150, 160 or 170 | `Doka.EntityFrameworkCore.Scim.SqlServer` |

The [platform matrix](docs/support-and-qualification.md#platform-matrix) lists
the tested patches.

## Installation

Reference the HTTP provider and the adapter of your database from the web
application, for example for SQLite:

```sh
dotnet add package Doka.AspNetCore.Scim
dotnet add package Doka.EntityFrameworkCore.Scim.Sqlite
```

The adapter brings the EF store and the membership graph. Until a stable version
exists, each command needs `--prerelease`.

## Quick start

The host registers its own context with the adapter, authenticates its
clients, declares one channel per client and maps the endpoints. The tutorial
[Set up a first SCIM endpoint](docs/tutorials/first-endpoint.md) walks through
the same host step by step, up to the first request.

```csharp
using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Hosting;
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.Sqlite;
using Doka.Scim;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Discovery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<ApplicationContext>(options =>
    options.UseScimSqlite("Data Source=app.db", tablePrefix: "MyApp_"));
builder.Services.AddScimResourceStore<ApplicationContext>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = "https://idp.example/";
        options.Audience = "scim";
    });

builder.Services.AddScimProvider();
builder.Services.AddScimChannels(ScimResourceCatalog.Standard, channels =>
{
    channels.ServiceBase = new Uri("https://scim.example/scim/v2/");
    channels.Capabilities = new ScimServiceCapabilities(
        [new ScimAuthenticationScheme("oauthbearertoken", "OAuth Bearer Token", "Token of the identity provider.")]);
    channels.Add(new ScimChannel(
        "hr",
        ScimChannelKind.Scim,
        ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Patch,
        [ScimChannelCallerMatch.ByIssuer("https://idp.example/", "azp", "hr-client")],
        [
            new ScimChannelResourceGrant(
                "User",
                ["schemas", "id", "meta", "userName", "displayName", "active"],
                ["userName", "displayName", "active"]),
        ]));
});

var app = builder.Build();
app.UseScimTransportSecurity();
app.UseAuthentication();
app.MapGroup("/scim/v2").MapScimProvider();
app.Run();
```

The context stays an ordinary EF Core context. It holds the application's own
entities, and the adapter adds the SCIM tables with the prefix:

```csharp
public sealed class ApplicationContext : DbContext
{
    public ApplicationContext(DbContextOptions<ApplicationContext> options) : base(options) { }

    public DbSet<Employee> Employees => Set<Employee>();
}

public sealed class Employee
{
    public int Id { get; set; }
    public required string ScimId { get; set; }
    public string? Name { get; set; }
}
```

The complete, runnable projects are the [samples](samples/README.md).

### Generate the application migration

The SCIM tables are part of the application's own migrations:

```sh
dotnet ef migrations add AddScim --context ApplicationContext
dotnet ef database update --context ApplicationContext
```

Use the same adapter and table prefix at design time and at run time. The
[account sample](samples/Doka.Scim.Accounts/README.md#use-the-applications-migration)
also shows a separate migrations project.

### Choose the database adapter

Each adapter has one method for a connection string and one for a connection
that the application owns:

```csharp
options.UseScimMySql(connectionString, tablePrefix: "MyApp_");
options.UseScimPostgreSql(connectionString, tablePrefix: "MyApp_");
options.UseScimSqlServer(connectionString, tablePrefix: "MyApp_");
```

A host that already configures its provider calls `UseScim()` inside the
provider callback instead:

```csharp
options.UseNpgsql(connectionString, npgsql => npgsql.UseScim());
```

[Configure a database adapter](docs/guides/database-adapters.md) describes
server versions, existing connections, compiled models and the membership
graph.

### React to a change in the same transaction

A mapping runs inside the SCIM transaction and writes to the application's own
entities:

```csharp
builder.Services.AddScoped<IScimResourceMapping<ApplicationContext>, EmployeeMapping>();

public sealed class EmployeeMapping : IScimResourceMapping<ApplicationContext>
{
    public async Task StageAsync(
        ApplicationContext context,
        ScimProvisioningScope scope,
        ScimResourceChange change,
        CancellationToken cancellationToken)
    {
        if (change.Type.Name != "User" || change.After is not { } after)
        {
            return;
        }

        var id = after.Resource.GetProperty("id").GetString()!;
        var employee = await context.Employees.SingleOrDefaultAsync(e => e.ScimId == id, cancellationToken);
        if (employee is null)
        {
            employee = new Employee { ScimId = id };
            context.Employees.Add(employee);
        }

        employee.Name = after.Resource.TryGetProperty("displayName", out var name) ? name.GetString() : null;
    }
}
```

`change` also carries the operation, both revisions and the changed attributes.
`Before` is null for a new resource and `After` is null for a deleted one. For
a mapping that writes through a second context, see
[Doka.EntityFrameworkCore.Scim](src/Doka.EntityFrameworkCore.Scim/README.md#examples).

### Link accounts and grant rights

The account projection turns the users of one or more tenants into local
accounts and group membership into application rights:

```csharp
builder.Services.AddScimAccountProjection<ApplicationContext, ApplicationAccountHost>(
    new ScimAccountPolicy(
        "tenant-1",
        "accounts",
        1,
        "scim",
        [new ScimGroupRight("scim", readersGroupId, "readers", "reader")]));
```

[Link users of separate tenants to an application account](docs/guides/account-links.md)
covers takeover, field ownership and local overrides.

### Write resources from the application

Local writes use the same service as the HTTP endpoints and follow the same
rules:

```csharp
var scope = new ScimProvisioningScope("tenant-1", "scim", "application");
var created = await service.CreateAsync(scope, ScimIdentityResourceTypes.User, input, cancellationToken);
```

[Apply SCIM operations without the HTTP provider](docs/guides/without-http-provider.md)
lists what a direct caller supplies.

### Import CSV and JSON files

A customer without SCIM delivers files. Every record runs as a SCIM operation
of a channel of kind `File`:

```csharp
var users = await ScimCsvSource.ReadAsync(format, stream, userMap, SelectUser, cancellationToken);
var snapshot = new ScimSourceSnapshot(users.Rows, []) { UnreadUsers = users.Unread };
var report = await hr.RunAsync(host, snapshot, ScimSourceSyncMode.Complete, cancellationToken);
```

[Feed users and groups from CSV or JSON files](docs/guides/file-channel.md)
describes keys, removals and the safeguard against mass removal.

### Serve customer records over REST

The REST channel serves users and groups in the customer's own field names:

```csharp
var userMap = new ScimImportMap(
    ScimIdentityResourceTypes.User,
    [
        new ScimImportField(["personnelNumber"], new ScimFilterPath(null, "externalId", null)),
        new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
    ]);
var users = new ScimRestResource(userMap, ["personnelNumber"], new ScimFilterPath(null, "externalId", null));

app.MapGroup("/scim/v2").MapScimRest(new ScimRestChannelOptions("crm", users, null));
```

[Serve customer records through the REST channel](docs/guides/rest-channel.md) lists the
routes, lists and conditional requests.

### Connect Microsoft Entra ID and Okta

Give each service a channel of its own and select its profile there:

```csharp
channels.Add(new ScimChannel("entra", ScimChannelKind.Scim, operations, callers, grants)
{
    CompatibilityProfile = ScimCompatibilityProfile.Entra,
});
```

The Entra profile is active only after an inventory scan, see
[Activate the Entra profile of a connection](docs/guides/entra-profile.md).
[Configuration](docs/reference/configuration.md#scimchannel) lists the
settings of a channel, also those for Okta.

### Serve custom resources

Declare the type and mount it next to the standard collections:

```csharp
var asset = new ScimResourceTypeDefinition(
    "Asset",
    "/Assets",
    new ScimSchemaDefinition(
        "urn:example:params:scim:schemas:Asset",
        "Asset",
        [new ScimAttributeDefinition("label", ScimAttributeType.Text, required: true)]));

app.MapGroup("/scim/v2").MapScimProvider([.. ScimResourceCatalog.Standard.ResourceTypes, asset]);
```

The channels need the same catalog and a grant for the new type.
[Enforce uniqueness of custom attributes](docs/guides/custom-attribute-uniqueness.md)
describes unique values.

### Publish changes as security events

A feed belongs to a channel and receives only what that channel may read. The
application decides who subscribes and who may use a feed:

```csharp
channels.AddFeed("hr-events", "hr");

builder.Services.AddSingleton<IScimPublicationSubscriptions, ApplicationSubscriptions>();
builder.Services.AddSingleton<IScimSetFeedAuthority, ApplicationFeeds>();
builder.Services.AddSingleton<IScimPushFeedDirectory, ApplicationFeeds>();
```

[Publish Security Event Tokens](docs/guides/set-push.md) describes push, poll
and recovery.

### Test the application

`Doka.Scim.Testing` starts the application's registrations on a loopback port:

```csharp
await using var host = await ScimTestHost.StartAsync(
    services => ConfigureApplication(services),
    app => app.MapGroup("/scim/v2").MapScimProvider(),
    cancellationToken);
```

[Test the application against an isolated host](docs/guides/testing.md) covers
authentication and transport in tests. The
[playground](samples/Doka.Scim.Playground/README.md) runs a complete server
with Docker alone, for trying an external SCIM client.

## Documentation

- The [documentation index](docs/README.md) lists every tutorial, guide,
  reference and explanation.
- [Configuration](docs/reference/configuration.md) lists every option with its
  default and range.
- The [API reference](https://doka-labs.github.io/Doka.Scim/) lists every public
  type and member.
- The [samples](samples/README.md) are runnable projects for the common tasks.
- The [changelog](CHANGELOG.md) lists the changes of every version.

## Community and support

Use [GitHub Issues](https://github.com/doka-labs/Doka.Scim/issues) for
reproducible defects, feature requests and usage questions. Report suspected
vulnerabilities privately as [SECURITY.md](SECURITY.md) describes.

- [Support](SUPPORT.md) describes the channels and what is maintained.
- [Contributing](CONTRIBUTING.md) covers setup, build, tests and the required
  checks.
- The [roadmap](ROADMAP.md) names the direction and the non-goals.
- The [code of conduct](https://github.com/doka-labs/.github/blob/main/CODE_OF_CONDUCT.md)
  applies to all project spaces.
- The [governance](https://github.com/doka-labs/.github/blob/main/GOVERNANCE.md)
  names the maintainer and how decisions are made.

## License

Copyright (c) 2026 Dominic Kalkbrenner.

Doka.Scim is licensed under the
[GNU Affero General Public License v3.0 only](LICENSE) (`AGPL-3.0-only`). For use
under other terms, a commercial license is available on request from
doka-labs@tuta.com. The `Doka.Scim` package
also contains Unicode data under the Unicode License v3 and password blocklist
data under Creative Commons Attribution-ShareAlike 4.0 International, as stated
in its package license expression. The code of conduct is licensed under
CC BY-SA 4.0.
