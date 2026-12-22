# Doka.Scim

[![License: AGPL-3.0-only](https://img.shields.io/badge/license-AGPL--3.0--only-blue.svg)](LICENSE)

Doka.Scim provisions SCIM resources in an application's relational EF Core 10 store.
The HTTP endpoints, imports and local writes use the same resource service.
Hosts own the authenticated tenant, provisioning source, object grants and field grants.

- SCIM 2.0 provider for ASP.NET Core with discovery, resource, search, PATCH and Bulk endpoints.
- Resources, memberships, change history and delivery state stored in the application's own DbContext.
- Database adapters for MariaDB and MySQL, PostgreSQL, SQLite and SQL Server.
- Nested group membership within each tenant and source through Doka.EntityFrameworkCore.Graph.
- Device schema extensions, cursor-based pagination and Security Event Tokens.
- Configured channels for SCIM, REST, CSV and JSON clients with field rights, ranks and versions per channel.
- Compatibility profiles per channel, including Microsoft Entra ID and Okta.
- A testing package that runs application assertions against an isolated loopback host.

## Contents

- [When to consider](#when-to-consider)
- [Status](#status)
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
context, so that a SCIM change and the application's own effects commit
together. The application authenticates the provisioning clients and decides
which tenant, source and fields each client may read and write.

The provider implements RFC 7642, RFC 7643, RFC 7644, RFC 9865, RFC 9944 and
RFC 9967, SET delivery by push and poll (RFC 8935 and RFC 8936), and for the REST
channel JSON Merge Patch, problem details and the Idempotency-Key header. The
[conformance view](docs/conformance/README.md) lists every statement of these
standards with its proof review.

Consider an alternative when the application does not use a relational EF Core
context. The resource service is an interface, and a host can supply its own
`IScimResourceService`, but it then implements the store behavior that the EF
store provides, as described in [D-002](docs/decisions/D-002-persist-resources-in-the-host-dbcontext.md).
HTTP/3 is not qualified for this provider.

## Status

The implementation and its qualification are in progress. Coverage claims apply to
the resource paths, configurations and assertions actually exercised.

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

| Component | Supported |
| --- | --- |
| Target framework | `net10.0` |
| ASP.NET Core runtime | 10.0.16 or later |
| EF Core | 10 |
| MariaDB and MySQL | MariaDB 12.3 by default; pass the server version for another MariaDB or MySQL line |
| PostgreSQL | Version 18.0 by default; pass the server version when it differs |
| SQLite | Through the SQLite adapter |
| SQL Server | EF SQL compatibility level 150, 160 or 170 |

ASP.NET Core 10.0.16 resets a slow HTTP/2 request stream on its own, as
described in [D-006](docs/decisions/D-006-rely-on-kestrel-for-slow-request-bodies.md).

## Installation

Reference the HTTP provider and the adapter for your database from the web
application, for example for MariaDB:

```sh
dotnet add package Doka.AspNetCore.Scim
dotnet add package Doka.EntityFrameworkCore.Scim.MySql
```

## Quick start

For the MariaDB example, reference `Doka.AspNetCore.Scim` and
`Doka.EntityFrameworkCore.Scim.MySql` from the web application.
Configure the database using the application's ordinary AddDbContext call. Register
the SCIM store against that context, declare the channels with their callers,
operations and field grants, and map the endpoints below the application's SCIM prefix.

```csharp
using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Hosting;
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.MySql;
using Doka.Scim;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Provisioning;
using Microsoft.EntityFrameworkCore;

builder.Services.AddDbContext<ApplicationContext>(options =>
    options.UseScimMySql(connectionString, tablePrefix: "MyApp_"));
builder.Services.AddScimResourceStore<ApplicationContext>();
builder.Services.AddScimProvider();
builder.Services.AddScimChannels(ScimResourceCatalog.Standard, channels =>
{
    channels.ServiceBase = new Uri("https://scim.example/scim/v2/");
    channels.Add(new ScimChannel(
        "hr",
        ScimChannelKind.Scim,
        ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Patch,
        [ScimChannelCallerMatch.ByIssuer("https://idp.example", "azp", "hr-client")],
        [new ScimChannelResourceGrant("User", ["userName", "displayName"], ["userName", "displayName"])])
    {
        TenantId = "contoso",
    });
});
// Optional: resolvers that may only narrow the channels, for example per object.
builder.Services.AddSingleton<IScimProvisioningAccessResolver, ApplicationResourceAccess>();
// Register the host's authentication scheme and its validated issuer and audience.

var app = builder.Build();
app.UseScimTransportSecurity();
app.UseAuthentication();
app.MapGroup("/scim/v2").MapScimProvider();
```

The example assumes direct HTTPS termination at Kestrel. When a reverse proxy
terminates TLS, register a trusted `IScimProxyTransportAuthority` that verifies
the forwarding peer and the original connection before authentication.

The [account quickstart](samples/Doka.Scim.Accounts/README.md) shows how a User
becomes a local account, how a Group adds an application right and how deactivation
affects that account. The sample includes a MariaDB migration for the application's
own DbContext.

### Choose the database adapter

The MySql adapter defaults to MariaDB 12.3. Pass the selected MySqlServerVersion for
another MariaDB or MySQL line. Dedicated adapter packages supply UseScimPostgreSql,
UseScimSqlite and UseScimSqlServer. A host that already configured its database
provider calls UseScim() from the matching adapter package inside the provider
callback, for example `UseMySql(connectionString, serverVersion, mysql => mysql.UseScim())`,
and registers AddScimResourceStore with a table prefix. Use the same prefix in the
design-time DbContext when generating application migrations.
[Configure a database adapter](docs/guides/database-adapters.md) describes each adapter.

### Use an existing connection

If your application already owns a database connection, pass it to
`UseScimMySqlConnection`, `UseScimPostgreSqlConnection`,
`UseScimSqliteConnection` or `UseScimSqlServerConnection`. Each adapter
configures Graph and the prefixed SCIM model on that connection. The host
owns its lifetime. For a mapping that writes through a second DbContext,
`AddScimSharedTransactionMapping` enlists that context in the SCIM transaction.

### Enable nested group membership

The database adapters enable Doka.EntityFrameworkCore.Graph for nested group
membership within each tenant and source. [Configure a database adapter](docs/guides/database-adapters.md#enable-group-memberships)
describes the generated migration.

### Generate the application migration

For a host that keeps its context and migrations in the web project, run
`dotnet ef migrations add EnableScim --context ApplicationContext` from
that project after configuring the adapter. Review the generated migration
and apply it through the application's usual deployment process. The
[account example](samples/Doka.Scim.Accounts/README.md#use-the-applications-migration)
also shows the commands for a separate migrations project.

### Serve custom resources

To serve custom resources alongside the standard collections, include both
in the mounted catalog, for example
`MapScimProvider([.. ScimResourceCatalog.Standard.ResourceTypes, asset, badge])`.
The explicit list defines every resource collection for that route group.
When a Badge attribute declares Asset as its reference type, the HTTP provider uses
the mounted Asset collection to resolve that reference during writes, searches and
PATCH. An explicit reference catalog in the host's provisioning scope takes precedence.

### Write resources from the application

Resolve IScimResourceService to perform authorized local writes. Register an
IScimResourceMapping for transactional effects in the same context. Use
AddScimSharedTransactionMapping to enlist a second context on the same connection
and transaction. Durable delivery has separate registration and retry semantics.
[Apply SCIM operations without the HTTP provider](docs/guides/without-http-provider.md)
lists what a direct caller supplies.

### Import and link accounts

A customer without SCIM can deliver its Users and Groups as CSV or JSON files, and a
second system can add fields by file next to SCIM; the [file channel](docs/guides/file-channel.md)
runs every record as a SCIM operation of its configured channel. See
[customer imports](docs/guides/customer-imports.md) for a JSON main source and a CSV extra source.
The [account linking guide](docs/guides/account-links.md) describes how the Users of
separate tenants feed one account, how a new User takes an account over, and field
ownership, local overrides and access grants. The [REST channel](docs/guides/rest-channel.md)
serves customer records in their own format through the same channel rules.
The [access audit](docs/guides/access-audit.md) and [change journal](docs/journal.md)
explain how to trace a request and its committed resource changes.

### Connect Microsoft Entra ID

See [Entra connection activation](docs/guides/entra-profile.md) for the authorized inventory scan, protected diagnostics, and write behavior for a source shared by several provisioning connections.

### Run the reference host and tests

The [MariaDB reference host](samples/Doka.Scim.ReferenceHost/README.md) shows a
concrete JWT, tenant, source and field policy. The [playground](samples/Doka.Scim.Playground/README.md)
starts it with Docker alone, so an external SCIM tester can run against it. The [testing package](src/Doka.Scim.Testing/README.md)
runs application assertions against an isolated loopback host. Database qualification
tests use disposable databases; the SQL Server cases require a native x64 Linux
runner and an accepted Developer EULA.

## Documentation

Start with the tutorial [Set up a first SCIM endpoint](docs/tutorials/first-endpoint.md).
The [documentation overview](docs/README.md) lists every guide, the
[configuration](docs/reference/configuration.md), [extension point](docs/reference/extension-points.md)
and [feature](docs/reference/features.md) references, the provider
reference, the RFC conformance view and the
[architecture decisions](docs/decisions/README.md).

## Community and support

Report defects as described in [SUPPORT.md](SUPPORT.md). The general
[support policy](https://github.com/doka-labs/.github/blob/main/SUPPORT.md),
[contributing guide](https://github.com/doka-labs/.github/blob/main/CONTRIBUTING.md),
[code of conduct](https://github.com/doka-labs/.github/blob/main/CODE_OF_CONDUCT.md),
[security policy](https://github.com/doka-labs/.github/blob/main/SECURITY.md) and
[governance](https://github.com/doka-labs/.github/blob/main/GOVERNANCE.md) apply to
this repository. The maintainer is named in the governance document.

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
