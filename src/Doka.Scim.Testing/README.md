# Doka.Scim.Testing

Doka.Scim.Testing builds synthetic SCIM requests and runs an application's SCIM registration in an isolated Kestrel test host. Integration tests send authenticated requests and then check the committed application state. It extends [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim).

## Features

- Synthetic User documents with a unique user name.
- Requests with the SCIM media type.
- An isolated loopback Kestrel host with the application's own registrations.
- Status checks that return the response body as JSON.

## Compatibility

| Package | .NET | ASP.NET Core |
| --- | --- | --- |
| 10.x | `net10.0` | 10.0.16 or later |

## Installation

Use a test project targeting `net10.0` with the application's SCIM registration and a separate database or schema per test.

```sh
dotnet add package Doka.Scim.Testing
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Create a User request with the SCIM media type for an authorized integration test client.

```csharp
using Doka.Scim.Testing;

static HttpRequestMessage CreateTestRequest()
{
    var user = ScimTestRequests.User();
    return ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users", UriKind.Relative), user);
}
```

## Examples

### Start an isolated host

Start the application registrations on a fresh loopback port. The host listens without TLS, which every SCIM endpoint refuses, so the test services also register an `IScimProxyTransportAuthority` that accepts the loopback connection.

```csharp
await using var host = await ScimTestHost.StartAsync(
    services => ConfigureApplication(services),
    app => app.MapGroup("/scim/v2").MapScimProvider(),
    cancellationToken);
```

### Send a request and read the result

Send the authenticated request and read the created resource.

```csharp
using var request = CreateTestRequest();
using var response = await host.Client.SendAsync(request, cancellationToken);
var created = await ScimTestRequests.ReadAsync(response, HttpStatusCode.Created, cancellationToken);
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
| [Doka.EntityFrameworkCore.Scim.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite) | Adapter for a host-owned SQLite database. |
| [Doka.EntityFrameworkCore.Scim.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.SqlServer) | Adapter for a host-owned SQL Server database. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.Scim/blob/main/README.md)
- [Test the application against an isolated host](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/testing.md)
- [API reference](https://doka-labs.github.io/Doka.Scim/)

## Feedback and support

Report defects and questions in the [issue tracker](https://github.com/doka-labs/Doka.Scim/issues) as described in [SUPPORT.md](https://github.com/doka-labs/Doka.Scim/blob/main/SUPPORT.md).

## License

The package is licensed under `AGPL-3.0-only`. See the [GNU Affero General Public License v3.0 only](https://github.com/doka-labs/Doka.Scim/blob/main/LICENSE). A commercial license is available on request from doka-labs@tuta.com.
