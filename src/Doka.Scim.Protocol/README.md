# Doka.Scim.Protocol

Doka.Scim.Protocol parses and validates SCIM requests for clients, importers and services. It checks resource documents, PATCH requests and filters against the schema definitions before anything is stored. It extends [Doka.Scim](https://www.nuget.org/packages/Doka.Scim).

## Features

- Validation of resource documents against their resource type.
- Parsing and application of PATCH operations, including value selectors.
- Parsing and evaluation of SCIM filters.
- Validation of asynchronous Bulk completion directories.
- Channel configuration for SCIM, REST and file clients, and a file channel that runs CSV and JSON records as SCIM operations.

## Compatibility

| Package | .NET |
| --- | --- |
| 10.x | `net10.0` |

## Installation

Use a project targeting `net10.0`. The package manager also restores its dependencies.

```sh
dotnet add package Doka.Scim.Protocol
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Validate a User creation document and read the supplied user name.

```csharp
using Doka.Scim;
using Doka.Scim.Protocol.Resources;
using System.Text.Json;

static string ReadUserName()
{
    var user = ScimIdentityResourceTypes.User;
    var request = JsonSerializer.SerializeToUtf8Bytes(new
    {
        schemas = new[] { user.BaseSchema.Id }, userName = "example"
    });
    var input = ScimResourceInputValidator.Parse(request, user);
    return input.WritableAttributes.GetProperty("userName").GetString()
        ?? throw new InvalidOperationException("The validator binds userName as a string.");
}
```

## Examples

### Evaluate a filter

Parse a filter and test it against a User document.

```csharp
static bool Matches(JsonElement resource)
{
    if (!ScimFilterParser.TryParse("userName eq \"example\"", out var filter, out _))
    {
        return false;
    }

    var match = new ScimFilterEvaluator().Bind(filter, ScimIdentityResourceTypes.User);
    return match(resource);
}
```

### Apply a PATCH request

Parse PATCH operations and apply them to the current representation.

```csharp
static JsonElement Patch(JsonElement current, ReadOnlyMemory<byte> request)
{
    var user = ScimIdentityResourceTypes.User;
    var operations = ScimPatchParser.Parse(request, user);
    return ScimPatchApplicator.Apply(current, user, operations, new ScimFilterEvaluator()).Resource;
}
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim](https://www.nuget.org/packages/Doka.Scim) | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim) | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim) | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| [Doka.EntityFrameworkCore.Scim.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql) | Adapter for a host-owned MariaDB or MySQL database. |
| [Doka.EntityFrameworkCore.Scim.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql) | Adapter for a host-owned PostgreSQL database. |
| [Doka.EntityFrameworkCore.Scim.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite) | Adapter for a host-owned SQLite database. |
| [Doka.EntityFrameworkCore.Scim.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.SqlServer) | Adapter for a host-owned SQL Server database. |
| [Doka.Scim.Testing](https://www.nuget.org/packages/Doka.Scim.Testing) | Synthetic SCIM requests and an isolated Kestrel test host. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.Scim/blob/main/README.md)
- [Apply SCIM operations without the HTTP provider](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/without-http-provider.md)
- [RFC conformance](https://github.com/doka-labs/Doka.Scim/blob/main/docs/conformance/README.md)
- [API reference](https://doka-labs.github.io/Doka.Scim/)

## Feedback and support

Report defects and questions in the [issue tracker](https://github.com/doka-labs/Doka.Scim/issues) as described in [SUPPORT.md](https://github.com/doka-labs/Doka.Scim/blob/main/SUPPORT.md).

## License

The package is licensed under `AGPL-3.0-only`. See the [GNU Affero General Public License v3.0 only](https://github.com/doka-labs/Doka.Scim/blob/main/LICENSE). A commercial license is available on request from doka-labs@tuta.com.
