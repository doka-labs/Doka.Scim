# Set up a first SCIM endpoint

This tutorial builds a small ASP.NET Core application that receives SCIM Users
from one provisioning client and stores them in SQLite. It covers only the parts
every host needs. At the end, a request with curl creates a User and a second
one finds it.

You need the .NET 10 SDK, curl and the EF Core command-line tools
(`dotnet tool install --global dotnet-ef --version "10.0.*"`). The tokens of the
client come from `dotnet user-jwts`, which is part of the SDK and serves
development only.

Run the steps in this order.

## Create the project and add the packages

```sh
dotnet new web --name ScimHost --framework net10.0
cd ScimHost
dotnet add package Doka.AspNetCore.Scim
dotnet add package Doka.EntityFrameworkCore.Scim.Sqlite
dotnet add package Microsoft.AspNetCore.Authentication.JwtBearer --version "10.0.*"
dotnet add package Microsoft.EntityFrameworkCore.Design --version "10.0.*"
```

Until a stable version exists, the two commands for the Doka packages need
`--prerelease`. `Doka.AspNetCore.Scim` serves the SCIM endpoints. The SQLite
adapter brings the EF store and the membership graph.

## Write the host

Replace `Program.cs` with the following. Each part is explained below.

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

// The application's own context; the adapter adds the SCIM tables with the prefix.
builder.Services.AddDbContext<ApplicationContext>(options =>
    options.UseScimSqlite("Data Source=scim.db", tablePrefix: "MyApp_"));
builder.Services.AddScimResourceStore<ApplicationContext>();

// The host authenticates the provisioning client.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

// The provider and the channel of the one client.
builder.Services.AddScimProvider();
builder.Services.AddScimChannels(ScimResourceCatalog.Standard, channels =>
{
    channels.ServiceBase = new Uri("https://localhost:5001/scim/v2/");
    channels.Capabilities = new ScimServiceCapabilities(
        [new ScimAuthenticationScheme("oauthbearertoken", "OAuth Bearer Token", "Bearer token of the development issuer.")]);
    channels.Add(new ScimChannel(
        "hr",
        ScimChannelKind.Scim,
        ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace
            | ScimChannelOperations.Patch | ScimChannelOperations.Delete,
        [ScimChannelCallerMatch.ByIssuer("dotnet-user-jwts", "azp", "hr-client")],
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

public sealed class ApplicationContext : DbContext
{
    public ApplicationContext(DbContextOptions<ApplicationContext> options)
        : base(options)
    {
    }
}
```

**Database.** `UseScimSqlite` configures SQLite, the SCIM model and the
membership graph on the application's own context. `AddScimResourceStore`
registers the EF store as the resource service. Use the same adapter and
table prefix at design time and at runtime.

**Authentication.** The host authenticates every request; the provider reads the
caller from `HttpContext.User`. A bearer token must carry `iss`, `aud` and an
unexpired `exp`. `AddJwtBearer` reads the accepted issuer, audience and key from
the configuration, which `dotnet user-jwts` writes in a later step.

**Channel.** A channel is one configured client. The caller match maps a token
whose issuer is `dotnet-user-jwts` and whose `azp` claim is `hr-client` to
the channel `hr`. The channel lists the operations the client may run and, per
resource type, the fields it may read and write. A field the channel does not
list does not exist for this client. `ServiceBase` is the public address of the
mounted endpoints, and `Capabilities` names the authentication scheme that
`/ServiceProviderConfig` publishes to this client. An anonymous caller has no
channel. Without an `IScimDiscoveryAccessResolver`, which this host does not
register, it receives HTTP 404 there; see
[Discovery](../reference/discovery.md#access). The host start fails for an
unknown resource type or field path; see
[Configuration](../reference/configuration.md#channels) and
[D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md).

**Provider.** `AddScimProvider` registers data protection, the background
workers and the optional capabilities; `MapScimProvider` maps discovery,
resources, search and Bulk below `/scim/v2`. Every SCIM route requires TLS.
`UseScimTransportSecurity` answers a request without it with HTTP 403 before
authentication.

## Create the database

Generate the migration with the SCIM tables and apply it:

```sh
dotnet ef migrations add InitialScim --context ApplicationContext
dotnet ef database update --context ApplicationContext
```

The project now contains `scim.db` with the SCIM tables.

## Issue a token for the client

Create the token and keep it in a variable:

```sh
TOKEN=$(dotnet user-jwts create --name hr-client --audience scim --claim azp=hr-client --valid-for 8h --output token)
```

The command adds the issuer `dotnet-user-jwts` and the audience `scim` to
`appsettings.Development.json` and stores the signing key in the user secrets of
the project.

## Start the host

Trust the development certificate and start the host on HTTPS:

```sh
dotnet dev-certs https --trust
dotnet run --urls https://localhost:5001
```

The log shows `Application started. Press Ctrl+C to shut down.`

## Send the first request

Create a User from a second terminal, in which you set `TOKEN` to the same
token:

```sh
curl --request POST https://localhost:5001/scim/v2/Users \
  --header "Authorization: Bearer $TOKEN" \
  --header "Content-Type: application/scim+json" \
  --data '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada","displayName":"Ada Lovelace"}'
```

The response is HTTP 201 with the stored User, its `id`, `meta.version` and a
`Location` header. Read it back with a filter:

```sh
curl "https://localhost:5001/scim/v2/Users?filter=userName%20eq%20%22ada%22" \
  --header "Authorization: Bearer $TOKEN"
```

The answer is a list with `"totalResults":1` and the User. A request without a
token receives HTTP 401 and a token that matches no
channel HTTP 403. A field the channel cannot see is ignored like an unknown
attribute; a different value for a field it may only read receives HTTP 403.

## Next steps

- [Authenticate clients and select their
  tenant](../guides/clients-and-tenants.md) connects Microsoft Entra ID, Okta
  and further clients.
- [Configure a database adapter](../guides/database-adapters.md) covers MariaDB,
  MySQL, PostgreSQL and SQL Server and the review of migrations.
- [Host the provider behind a reverse
  proxy](../guides/hosting-behind-a-proxy.md) applies when TLS ends outside the
  application.
- [Link users of separate tenants to an application account](../guides/account-links.md)
  turns SCIM Users into the application's own accounts.
- [Feed users and groups from CSV or JSON files](../guides/file-channel.md) and the
  [REST channel](../guides/rest-channel.md) add clients that do not speak SCIM.
- [Extension points](../reference/extension-points.md) and the
  [feature matrix](../reference/features.md) list what else the host can register.
