# Doka.Scim

Doka.Scim describes the SCIM 2.0 resources, schemas and attributes of RFC 7643 for .NET. It provides the built-in User, Group and Enterprise User definitions and lets libraries and applications define their own resource types. The other Doka.Scim packages build on these descriptors.

## Features

- Built-in User, Group and Enterprise User resource types and schemas.
- Custom resource types, schemas, schema extensions and attributes.
- Binary attributes with standard Base64 or Base64url wire encoding.
- Resource catalogs that combine the standard collections with custom ones.

## Compatibility

| Package | .NET |
| --- | --- |
| 10.x | `net10.0` |

## Installation

Use a project targeting `net10.0`.

```sh
dotnet add package Doka.Scim
```

Until a stable version exists, the command needs `--prerelease`.

## Getting started

Read the built-in User endpoint and declare a custom binary attribute with its wire encoding.

```csharp
using Doka.Scim;

static string UsersEndpoint()
{
    return ScimIdentityResourceTypes.User.Endpoint;
}

static ScimAttributeDefinition AvatarDigest()
{
    return new ScimAttributeDefinition("avatarDigest", ScimAttributeType.Binary,
        description: "Image digest encoded as Base64url (RFC 4648 section 5).")
    {
        BinaryEncoding = ScimBinaryEncoding.Base64Url
    };
}
```

## Examples

### Define a custom resource type

Declare an Asset resource with a required text label.

```csharp
static ScimResourceTypeDefinition Asset()
{
    var schema = new ScimSchemaDefinition(
        "urn:example:params:scim:schemas:Asset",
        "Asset",
        [new ScimAttributeDefinition("label", ScimAttributeType.Text, required: true)]);
    return new ScimResourceTypeDefinition("Asset", "/Assets", schema);
}
```

### Combine the standard and custom collections

Build a catalog that serves the standard collections next to the Asset type.

```csharp
static ScimResourceCatalog Catalog(ScimResourceTypeDefinition asset)
{
    return new ScimResourceCatalog([.. ScimResourceCatalog.Standard.ResourceTypes, asset]);
}
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Scim.Protocol](https://www.nuget.org/packages/Doka.Scim.Protocol) | Parsing and validation of SCIM requests for clients, importers and services. |
| [Doka.AspNetCore.Scim](https://www.nuget.org/packages/Doka.AspNetCore.Scim) | SCIM provisioning and discovery endpoints below an ASP.NET Core route group. |
| [Doka.EntityFrameworkCore.Scim](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim) | Persistence of resources, mappings, history and delivery state in the application's DbContext. |
| [Doka.EntityFrameworkCore.Scim.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.MySql) | Adapter for a host-owned MariaDB or MySQL database. |
| [Doka.EntityFrameworkCore.Scim.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.PostgreSql) | Adapter for a host-owned PostgreSQL database. |
| [Doka.EntityFrameworkCore.Scim.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.Sqlite) | Adapter for a host-owned SQLite database. |
| [Doka.EntityFrameworkCore.Scim.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Scim.SqlServer) | Adapter for a host-owned SQL Server database. |
| [Doka.Scim.Testing](https://www.nuget.org/packages/Doka.Scim.Testing) | Synthetic SCIM requests and an isolated Kestrel test host. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.Scim/blob/main/README.md)
- [Documentation](https://github.com/doka-labs/Doka.Scim/blob/main/docs/README.md)
- [RFC conformance](https://github.com/doka-labs/Doka.Scim/blob/main/docs/conformance/README.md)
- [API reference](https://doka-labs.github.io/Doka.Scim/)

## Feedback and support

Report defects and questions in the [issue tracker](https://github.com/doka-labs/Doka.Scim/issues) as described in [SUPPORT.md](https://github.com/doka-labs/Doka.Scim/blob/main/SUPPORT.md).

## License

The package is licensed under `AGPL-3.0-only AND Unicode-3.0 AND CC-BY-SA-4.0`: the code under the [GNU Affero General Public License v3.0 only](https://github.com/doka-labs/Doka.Scim/blob/main/LICENSE), with a commercial license available on request from doka-labs@tuta.com, the Unicode data under the Unicode License v3 and the password blocklist data under CC BY-SA 4.0.
