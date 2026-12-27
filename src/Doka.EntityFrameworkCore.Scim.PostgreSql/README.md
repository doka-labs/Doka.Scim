# Doka.EntityFrameworkCore.Scim.PostgreSql

Doka.EntityFrameworkCore.Scim.PostgreSql configures a host-owned PostgreSQL database for SCIM through an EF Core options builder. Supply the target server version when it differs from the adapter default. It extends [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim).

## Features

- One call that configures PostgreSQL, the SCIM model and the membership graph on the application context.
- A host-owned connection through `UseScimPostgreSqlConnection`.
- The same prefixed SCIM model at runtime and at design time for migrations.
- Profile strings that may contain U+0000, stored as UTF-8 `bytea`.
- A resource creation that fails its commit with a serialization failure or deadlock is repeated once PostgreSQL reports its transaction as aborted.

## Compatibility

| Package | .NET | EF Core | Databases |
| --- | --- | --- | --- |
| 10.x | `net10.0` | 10 | PostgreSQL 15 to 19. Version 18 is the default; the others need their server version |

## Installation

Use a project targeting `net10.0` with an application DbContext and a PostgreSQL database.

```sh
dotnet add package Doka.EntityFrameworkCore.Scim.PostgreSql
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Configure PostgreSQL and include the same prefixed SCIM model at runtime and at design time.

```csharp
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.PostgreSql;
using Microsoft.EntityFrameworkCore;

builder.Services.AddDbContext<ApplicationContext>(options =>
    options.UseScimPostgreSql(connectionString, tablePrefix: "MyApp_"));
builder.Services.AddScimResourceStore<ApplicationContext>();
```

## Examples

### Use an existing connection

Pass a connection the application already owns; the host keeps its lifetime.

```csharp
options.UseScimPostgreSqlConnection(connection, tablePrefix: "MyApp_");
```

### Target another PostgreSQL version

Supply the server version when it differs from the adapter default.

```csharp
options.UseScimPostgreSql(connectionString, tablePrefix: "MyApp_", serverVersion: new Version(17, 0));
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim](https://www.nuget.org/packages/Doka.Scim) | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol) | Parsing and validation of SCIM requests for clients, importers and services. |
| [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim) | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim) | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| [Doka.EntityFrameworkCore.Scim.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql) | Adapter for a host-owned MariaDB or MySQL database. |
| [Doka.EntityFrameworkCore.Scim.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite) | Adapter for a host-owned SQLite database. |
| [Doka.EntityFrameworkCore.Scim.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.SqlServer) | Adapter for a host-owned SQL Server database. |
| [Doka.Scim.Testing](https://www.nuget.org/packages/Doka.Scim.Testing) | Synthetic SCIM requests and an isolated Kestrel test host. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.Scim/blob/main/README.md)
- [Configure a database adapter](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/database-adapters.md)
- [API reference](https://doka-labs.github.io/Doka.Scim/)

## Feedback and support

Report defects and questions in the [issue tracker](https://github.com/doka-labs/Doka.Scim/issues) as described in [SUPPORT.md](https://github.com/doka-labs/Doka.Scim/blob/main/SUPPORT.md).

## License

The package is licensed under `AGPL-3.0-only`. See the [GNU Affero General Public License v3.0 only](https://github.com/doka-labs/Doka.Scim/blob/main/LICENSE). A commercial license is available on request from doka-labs@tuta.com.
