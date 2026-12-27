# Doka.EntityFrameworkCore.Scim.Sqlite

Doka.EntityFrameworkCore.Scim.Sqlite configures a host-owned SQLite database for SCIM through an EF Core options builder. Supply a SQLite connection string for the database owned by your application. It extends [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim).

## Features

- One call that configures SQLite, the SCIM model and the membership graph on the application context.
- A host-owned connection through `UseScimSqliteConnection`.
- The same prefixed SCIM model at runtime and at design time for migrations.
- File and shared in-memory databases.

## Compatibility

| Package | .NET | EF Core | Databases |
| --- | --- | --- | --- |
| 10.x | `net10.0` | 10 | SQLite, file and in-memory |

## Installation

Use a project targeting `net10.0` with an application DbContext and a SQLite database file or shared in-memory database.

```sh
dotnet add package Doka.EntityFrameworkCore.Scim.Sqlite
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Configure SQLite and include the same prefixed SCIM model at runtime and at design time.

```csharp
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.Sqlite;
using Microsoft.EntityFrameworkCore;

builder.Services.AddDbContext<ApplicationContext>(options =>
    options.UseScimSqlite(connectionString, tablePrefix: "MyApp_"));
builder.Services.AddScimResourceStore<ApplicationContext>();
```

## Examples

### Use an existing connection

Pass a connection the application already owns; the host keeps its lifetime.

```csharp
options.UseScimSqliteConnection(connection, tablePrefix: "MyApp_");
```

### Share an in-memory database

Keep one connection open for the lifetime of a named in-memory database with a shared cache.

```csharp
var connection = new SqliteConnection("Data Source=scim;Mode=Memory;Cache=Shared");
connection.Open();
options.UseScimSqliteConnection(connection, tablePrefix: "MyApp_");
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim](https://www.nuget.org/packages/Doka.Scim) | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol) | Parsing and validation of SCIM requests for clients, importers and services. |
| [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim) | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim) | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| [Doka.EntityFrameworkCore.Scim.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql) | Adapter for a host-owned MariaDB or MySQL database. |
| [Doka.EntityFrameworkCore.Scim.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql) | Adapter for a host-owned PostgreSQL database. |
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
