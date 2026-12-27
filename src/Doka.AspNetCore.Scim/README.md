# Doka.AspNetCore.Scim

Doka.AspNetCore.Scim exposes SCIM provisioning and discovery endpoints below an ASP.NET Core route group. The application supplies authentication, the configured channels with their field grants, and the resource service; optional access resolvers may narrow a channel per request. It extends [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol).

## Features

- Discovery, resource, search, PATCH and Bulk endpoints below one route group.
- Channels that map each caller to a tenant, its operations and its field grants, with optional per-request narrowing by the application.
- HTTPS required on every route, bearer token checks and HTTP Basic only for an Okta channel that opts in.
- Admission limits per host with optional waiting.
- Asynchronous request completion, cursor pagination and Security Event Tokens.

## Compatibility

| Package | .NET | ASP.NET Core |
| --- | --- | --- |
| 10.x | `net10.0` | 10.0.16 or later |

## Installation

Use a project targeting `net10.0` with ASP.NET Core and a registered resource service, for example from `Doka.EntityFrameworkCore.Scim`.

```sh
dotnet add package Doka.AspNetCore.Scim
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Register the provider with its channels and mount it below the SCIM base path.

```csharp
using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Hosting;
using Doka.Scim;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Provisioning;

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

## Examples

### Serve custom resources

Mount the standard collections together with a custom Asset type.

```csharp
app.MapGroup("/scim/v2")
    .MapScimProvider([.. ScimResourceCatalog.Standard.ResourceTypes, asset]);
```

### Terminate TLS at a reverse proxy

Register a trusted authority that verifies the forwarding peer and the original connection.

```csharp
builder.Services.AddSingleton<IScimProxyTransportAuthority, ApplicationProxyAuthority>();
```

### Let requests wait for admission

Queue requests briefly when all permits of the host are in use.

```csharp
builder.Services.AddSingleton(new ScimAdmissionOptions
{
    Capacity = 32,
    AllowWaiting = true,
    MaximumWait = TimeSpan.FromSeconds(1),
});
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim](https://www.nuget.org/packages/Doka.Scim) | Core resource and attribute descriptors for the built-in schemas and custom resource types. |
| [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol) | Parsing and validation of SCIM requests for clients, importers and services. |
| [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim) | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| [Doka.EntityFrameworkCore.Scim.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql) | Adapter for a host-owned MariaDB or MySQL database. |
| [Doka.EntityFrameworkCore.Scim.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql) | Adapter for a host-owned PostgreSQL database. |
| [Doka.EntityFrameworkCore.Scim.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite) | Adapter for a host-owned SQLite database. |
| [Doka.EntityFrameworkCore.Scim.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.SqlServer) | Adapter for a host-owned SQL Server database. |
| [Doka.Scim.Testing](https://www.nuget.org/packages/Doka.Scim.Testing) | Synthetic SCIM requests and an isolated Kestrel test host. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.Scim/blob/main/README.md)
- [Documentation](https://github.com/doka-labs/Doka.Scim/blob/main/docs/README.md)
- [Audit access to SCIM endpoints](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/access-audit.md)
- [Limit the rate of SCIM searches](https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/search-rate.md)
- [API reference](https://doka-labs.github.io/Doka.Scim/)

## Feedback and support

Report defects and questions in the [issue tracker](https://github.com/doka-labs/Doka.Scim/issues) as described in [SUPPORT.md](https://github.com/doka-labs/Doka.Scim/blob/main/SUPPORT.md).

## License

The package is licensed under `AGPL-3.0-only`. See the [GNU Affero General Public License v3.0 only](https://github.com/doka-labs/Doka.Scim/blob/main/LICENSE). A commercial license is available on request from doka-labs@tuta.com.
