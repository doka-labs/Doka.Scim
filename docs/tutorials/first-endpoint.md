# Set up a first SCIM endpoint

This tutorial builds a small ASP.NET Core application that receives SCIM
Users from one provisioning client and stores them in SQLite. It covers only
the parts every host needs; each step links the guide with the details. At
the end, a request with curl creates a User, and the last section shows how
Microsoft Entra ID and Okta connect to the same endpoint.

You need the .NET 10 SDK, the EF Core command-line tools
(`dotnet tool install --global dotnet-ef`) and an identity provider that
issues OAuth access tokens for the provisioning client.

## 1. Create the project and add the packages

```sh
dotnet new web --name ScimHost
cd ScimHost
dotnet add package Doka.AspNetCore.Scim
dotnet add package Doka.EntityFrameworkCore.Scim.Sqlite
dotnet add package Microsoft.AspNetCore.Authentication.JwtBearer
dotnet add package Microsoft.EntityFrameworkCore.Design
```

`Doka.AspNetCore.Scim` serves the SCIM endpoints. The SQLite adapter brings
the EF store and the membership graph. For MariaDB, MySQL, PostgreSQL or SQL
Server, add the matching adapter instead, see
[Configure a database adapter](../guides/database-adapters.md).

## 2. Write the host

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
    .AddJwtBearer(options =>
    {
        options.Authority = "https://idp.example/";
        options.Audience = "scim";
    });

// The provider and the channel of the one client.
builder.Services.AddScimProvider();
builder.Services.AddScimChannels(ScimResourceCatalog.Standard, channels =>
{
    channels.ServiceBase = new Uri("https://localhost:5001/scim/v2/");
    channels.Capabilities = new ScimServiceCapabilities(
        [new ScimAuthenticationScheme("oauthbearertoken", "OAuth Bearer Token", "Bearer token from the identity provider.")]);
    channels.Add(new ScimChannel(
        "hr",
        ScimChannelKind.Scim,
        ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace
            | ScimChannelOperations.Patch | ScimChannelOperations.Delete,
        [ScimChannelCallerMatch.ByIssuer("https://idp.example/", "azp", "hr-client")],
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

**Authentication.** The host authenticates every request; the provider reads
the caller from `HttpContext.User`. A bearer token must carry `iss`, `aud`
and an unexpired `exp`. Replace the authority and audience with the values of
your identity provider. The endpoint's challenge must answer HTTP 401 with a
`WWW-Authenticate` header, which the JWT bearer scheme does; see
[Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery).

**Channel.** A channel is one configured client. The caller match maps a
token whose issuer is `https://idp.example/` and whose `azp` claim is
`hr-client` to the channel `hr`. The channel lists the operations the client
may run and, per resource type, the fields it may read and write. A field the
channel does not list does not exist for this client. `ServiceBase` is the
public address of the mounted endpoints, and `Capabilities` names the
authentication scheme that `/ServiceProviderConfig` publishes to this client.
The host start fails for an unknown resource type or field path; see
[Configuration](../reference/configuration.md#channels) and
[D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md).

**Provider.** `AddScimProvider` registers data protection, the background
workers and the optional capabilities; `MapScimProvider` maps discovery,
resources, search and Bulk below `/scim/v2`. Every SCIM route requires TLS
and answers a request without it with HTTP 403. `UseScimTransportSecurity`
applies that check before authentication. Behind a reverse proxy that
terminates TLS, register an `IScimProxyTransportAuthority`; see
[Transport and operation limits](../hosting.md#transport-and-operation-limits).

## 3. Create the database

Generate the migration with the SCIM tables and apply it:

```sh
dotnet ef migrations add InitialScim --context ApplicationContext
dotnet ef database update --context ApplicationContext
```

Review the generated migration before you apply it to a shared database.
In a deployment, apply it through the application's usual migration process.

## 4. Send the first request

Trust the development certificate and start the host on HTTPS:

```sh
dotnet dev-certs https --trust
dotnet run --urls https://localhost:5001
```

Request an access token for `hr-client` from your identity provider and
create a User:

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

A request without a token receives HTTP 401 and a token that matches no
channel HTTP 403. A field the channel cannot see is ignored like an unknown
attribute; a different value for a field it may only read receives HTTP 403.

## 5. Connect Microsoft Entra ID and Okta

Give each provisioning service a channel of its own, with its own caller
match and grants, and select its compatibility profile on the channel:

- Microsoft Entra ID: set `CompatibilityProfile = ScimCompatibilityProfile.Entra`
  on the channel and activate the connection after its inventory scan, as
  described in [Entra connection activation](../guides/entra-profile.md).
- Okta: set `CompatibilityProfile = ScimCompatibilityProfile.Okta`. HTTP Basic
  authentication is refused unless such a channel also sets
  `AcceptBasicAuthentication`; see
  [Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery).

Several channels that write the same field need a rank per field; see
[D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md).

## Next steps

- [Link users of separate tenants to an application account](../guides/account-links.md)
  turns SCIM Users into the application's own accounts.
- [Feed users and groups from CSV or JSON files](../guides/file-channel.md) and the
  [REST channel](../guides/rest-channel.md) add clients that do not speak SCIM.
- [Extension points](../reference/extension-points.md) and the
  [feature matrix](../reference/features.md) list what else the host can register.
