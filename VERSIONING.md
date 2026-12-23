# Versioning

## Public API

The public API of Doka.Scim is:

- every element listed in `PublicAPI.Shipped.txt` of the projects under `src/`,
  with the behavior its XML documentation describes;
- the SCIM, REST and Security Event Token requests and responses, with their
  status codes and `scimType` values, as the
  [conformance view](docs/conformance/README.md) and the guides describe them;
- the event IDs of the log messages, the feature IDs of
  `ScimFeatureDiagnostic`, and the names of activities, metrics and their tags;
- the database structures that the adapters add to the migrations of the
  application.

Not part of the public API are `internal` types, also those that a package
makes visible to another package of this repository with
`InternalsVisibleTo`, and the texts of errors and log messages. An application
that reacts to an error checks its status, code or type, not its text.

## Semantic versioning

Versions follow [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html):

- a major version changes the public API incompatibly, or moves to the next
  major version of .NET and EF Core;
- a minor version adds to the public API compatibly or deprecates an element;
- a patch version fixes behavior that contradicts the documentation or an
  implemented RFC, without changing the public API.

## Pre-releases

A pre-release carries the suffix `-rc.N`, for example `10.0.0-rc.1`. A
pre-release is not stable: its public API and behavior can change until the
stable version of the same number.

## Breaking changes

Each of these is a breaking change and needs a new major version:

- **Source:** code that compiled no longer compiles, for example a removed
  overload.
- **Binary:** an application built against the earlier version no longer runs
  without a rebuild, for example a changed return type.
- **Behavior:** the same call or request gives another result, for example a
  new status code for a request that was valid before.

Single changes are classified by the
[.NET rules for library changes](https://learn.microsoft.com/dotnet/core/compatibility/library-change-rules).

## Deprecation

An element is deprecated in a minor version with `ObsoleteAttribute` and a
message that names its replacement, listed under `Deprecated` in the
changelog, and removed no earlier than the next major version.

## Public API change detection

`Microsoft.CodeAnalysis.PublicApiAnalyzers` compares every build with
`PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`. A public element missing
from them fails the build, so every change of the public API is visible in a
pull request. Package validation (`EnablePackageValidation`) checks the
assemblies of each package at pack time. Once a stable version is published,
`PackageValidationBaselineVersion` in `src/Directory.Build.props` names it, and
the check also compares each package with that version.

## Package versions

The nine packages are released together with the same version. Their major
version is the major version of .NET and EF Core they target: `10.x` targets
.NET 10 and EF Core 10. `Doka.Scim`, `Doka.Scim.Protocol` and
`Doka.EntityFrameworkCore.Scim` make internals visible to the packages built on
them. Those packages therefore depend on exactly the same version, for example
`[10.0.0]`.
