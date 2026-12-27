# Doka.EntityFrameworkCore.Scim.MySql

Doka.EntityFrameworkCore.Scim.MySql configures a host-owned MariaDB or MySQL database for SCIM through an EF Core options builder. The adapter defaults to MariaDB; select the actual server version explicitly for MySQL. It extends [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim).

## Features

- One call that configures MariaDB or MySQL, the SCIM model and the membership graph on the application context.
- A host-owned connection through `UseScimMySqlConnection`.
- The same prefixed SCIM model at runtime and at design time for migrations.
- SCIM tables with the `utf8mb4` character set in a database with another default.

## Compatibility

| Package | .NET | EF Core | Databases |
| --- | --- | --- | --- |
| 10.x | `net10.0` | 10 | MariaDB 10.11, 11.4, 11.8 and 12.3; MySQL 8.4 and 9.7. MariaDB 12.3 is the default; the others need their server version |

## Installation

Use a project targeting `net10.0` with an application DbContext and a MariaDB or MySQL database.

```sh
dotnet add package Doka.EntityFrameworkCore.Scim.MySql
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Configure MariaDB or MySQL and include the same prefixed SCIM model at runtime and at design time.

```csharp
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.MySql;
using Microsoft.EntityFrameworkCore;

builder.Services.AddDbContext<ApplicationContext>(options =>
    options.UseScimMySql(connectionString, tablePrefix: "MyApp_"));
builder.Services.AddScimResourceStore<ApplicationContext>();
```

## Examples

### Use an existing connection

Pass a connection the application already owns; the host keeps its lifetime.

```csharp
options.UseScimMySqlConnection(connection, tablePrefix: "MyApp_");
```

### Target a MySQL server

Select MySQL when generating migrations and when starting the application. The selection generates SQL for MySQL 9.7.
Pass the version of the deployed server instead for an older line.

```csharp
options.UseScimMySql(connectionString, tablePrefix: "MyApp_", serverVersion: ScimMySqlServers.MySql);
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim](https://www.nuget.org/packages/Doka.Scim) | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol) | Parsing and validation of SCIM requests for clients, importers and services. |
| [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim) | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim) | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| [Doka.EntityFrameworkCore.Scim.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql) | Adapter for a host-owned PostgreSQL database. |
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
