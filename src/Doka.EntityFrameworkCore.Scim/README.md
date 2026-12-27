# Doka.EntityFrameworkCore.Scim

Doka.EntityFrameworkCore.Scim persists SCIM resources, scoped mappings, history and delivery state in the relational DbContext owned by your application. Application-originated changes use the same scoped resource service as HTTP writes, so a SCIM change and the application's own effects commit together. It extends [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol).

## Features

- Resource storage in the application's own DbContext with a table prefix.
- Transactional mappings that write application effects in the SCIM transaction.
- A change journal and durable delivery to independent targets.
- Nested group membership within each tenant and source.
- The writing channel of each field and a version per channel for resources that several channels write.

## Compatibility

| Package | .NET | EF Core |
| --- | --- | --- |
| 10.x | `net10.0` | 10 |

## Installation

Use a project targeting `net10.0` with an application DbContext on a relational database. Add the adapter package for that database.

```sh
dotnet add package Doka.EntityFrameworkCore.Scim
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Register the SCIM resource service on an existing context with an application table prefix. The context's
database provider callback calls `UseScim()` from the matching adapter package, for example
`UseNpgsql(connectionString, npgsql => npgsql.UseScim())`.

```csharp
using Doka.EntityFrameworkCore.Scim;
using Microsoft.EntityFrameworkCore;

static void AddStore<TContext>(IServiceCollection services) where TContext : DbContext
{
    services.AddScimResourceStore<TContext>("MyApp_");
}
```

## Examples

### Create a resource from the application

Write a User through the same service the HTTP provider uses.

```csharp
static async Task<string> CreateUserAsync(IScimResourceService service, ScimResourceInput input,
    CancellationToken cancellationToken)
{
    var scope = new ScimProvisioningScope("tenant", "hr", "application");
    var created = await service.CreateAsync(scope, ScimIdentityResourceTypes.User, input, cancellationToken);
    return created.Resource.GetProperty("id").GetString()!;
}
```

### Write a second context in the SCIM transaction

Enlist a mapping that writes through another context on the same connection and transaction.

```csharp
services.AddScimSharedTransactionMapping<ApplicationContext, BillingContext, BillingMapping>(
    (_, connection, options) => options.UseSqlite(connection));
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim](https://www.nuget.org/packages/Doka.Scim) | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol) | Parsing and validation of SCIM requests for clients, importers and services. |
| [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim) | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| [Doka.EntityFrameworkCore.Scim.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql) | Adapter for a host-owned MariaDB or MySQL database. |
| [Doka.EntityFrameworkCore.Scim.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql) | Adapter for a host-owned PostgreSQL database. |
| [Doka.EntityFrameworkCore.Scim.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite) | Adapter for a host-owned SQLite database. |
| [Doka.EntityFrameworkCore.Scim.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.SqlServer) | Adapter for a host-owned SQL Server database. |
| [Doka.Scim.Testing](https://www.nuget.org/packages/Doka.Scim.Testing) | Synthetic SCIM requests and an isolated Kestrel test host. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.Scim/blob/main/README.md)
- [Configure a database adapter](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/database-adapters.md)
- [Import customer JSON and a later CSV with extra fields](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/customer-imports.md)
- [Link more than one source to an application account](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/account-links.md)
- [Resume a detached link or a mapping generation](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/administrative-recovery.md)
- [Resource change history](https://github.com/doka-labs/Doka.Scim/blob/main/docs/reference/change-journal.md)
- [API reference](https://doka-labs.github.io/Doka.Scim/)

## Feedback and support

Report defects and questions in the [issue tracker](https://github.com/doka-labs/Doka.Scim/issues) as described in [SUPPORT.md](https://github.com/doka-labs/Doka.Scim/blob/main/SUPPORT.md).

## License

The package is licensed under `AGPL-3.0-only`. See the [GNU Affero General Public License v3.0 only](https://github.com/doka-labs/Doka.Scim/blob/main/LICENSE). A commercial license is available on request from doka-labs@tuta.com.
