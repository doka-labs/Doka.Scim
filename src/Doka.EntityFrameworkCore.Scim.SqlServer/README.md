# Doka.EntityFrameworkCore.Scim.SqlServer

Doka.EntityFrameworkCore.Scim.SqlServer configures a host-owned SQL Server database for SCIM through an EF Core options builder. New configurations default to EF SQL compatibility level 150; an existing host level of 150, 160 or 170 is preserved. It extends [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim).

## Features

- One call that configures SQL Server, the SCIM model and the membership graph on the application context.
- A host-owned connection through `UseScimSqlServerConnection`.
- The same prefixed SCIM model at runtime and at design time for migrations.
- A readiness probe for the server, database and EF compatibility levels.

## Compatibility

| Package | .NET | EF Core | Databases |
| --- | --- | --- | --- |
| 10.x | `net10.0` | 10 | SQL Server 2019, 2022 and 2025 at compatibility level 150, 160 or 170 |

## Installation

Use a project targeting `net10.0` with an application DbContext and a SQL Server database.

```sh
dotnet add package Doka.EntityFrameworkCore.Scim.SqlServer
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Configure SQL Server and include the same prefixed SCIM model at runtime and at design time.

```csharp
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.SqlServer;
using Microsoft.EntityFrameworkCore;

builder.Services.AddDbContext<ApplicationContext>(options =>
    options.UseScimSqlServer(connectionString, tablePrefix: "MyApp_"));
builder.Services.AddScimResourceStore<ApplicationContext>();
```

## Examples

### Use an existing connection

Pass a connection the application already owns; the host keeps its lifetime.

```csharp
options.UseScimSqlServerConnection(connection, tablePrefix: "MyApp_");
```

### Check the compatibility level

Read the server, database and EF generator levels for a readiness check.

```csharp
var compatibility = await context.ReadScimSqlServerCompatibilityAsync(cancellationToken);
var supported = compatibility.IsWithinMatrix;
```

`IsWithinMatrix` is null when the evidence is insufficient; `Failure` then holds
the error of the server or of the refused EF level.

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim](https://www.nuget.org/packages/Doka.Scim) | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol) | Parsing and validation of SCIM requests for clients, importers and services. |
| [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim) | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim) | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| [Doka.EntityFrameworkCore.Scim.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql) | Adapter for a host-owned MariaDB or MySQL database. |
| [Doka.EntityFrameworkCore.Scim.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql) | Adapter for a host-owned PostgreSQL database. |
| [Doka.EntityFrameworkCore.Scim.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite) | Adapter for a host-owned SQLite database. |
| [Doka.Scim.Testing](https://www.nuget.org/packages/Doka.Scim.Testing) | Synthetic SCIM requests and an isolated Kestrel test host. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.Scim/blob/main/README.md)
- [Configure a database adapter](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/database-adapters.md)
- [API reference](https://doka-labs.github.io/Doka.Scim/)

## Feedback and support

Report defects and questions in the [issue tracker](https://github.com/doka-labs/Doka.Scim/issues) as described in [SUPPORT.md](https://github.com/doka-labs/Doka.Scim/blob/main/SUPPORT.md).

## License

The package is licensed under `AGPL-3.0-only`. See the [GNU Affero General Public License v3.0 only](https://github.com/doka-labs/Doka.Scim/blob/main/LICENSE). A commercial license is available on request from doka-labs@tuta.com.
