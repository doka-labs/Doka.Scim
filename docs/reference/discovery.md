# Discovery

This reference describes `/ServiceProviderConfig`, `/ResourceTypes` and
`/Schemas`: who may read them, what they publish and how a function is switched
off for a caller. [SCIM service provider
discovery](https://www.rfc-editor.org/rfc/rfc7644.html#section-4)

## Requests and responses

GET and HEAD return the same discovery status and representation metadata.
OPTIONS lists supported methods. Discovery lists ignore pagination and sorting
parameters. A supplied filter receives HTTP 403. Responses use `Cache-Control:
no-store`.

Discovery ignores `attributes` and `excludedAttributes`, also when both are
supplied, and always returns the caller's authorized document. [RFC 7644 section
4](https://www.rfc-editor.org/rfc/rfc7644.html#section-4)

A published attribute descriptor states `uniqueness` only for string, reference,
decimal and integer attributes. Boolean, dateTime, binary and complex attributes
have no uniqueness and carry none. [RFC 7643 section
2.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-2.3)

## Access

By default, the schema and resource type endpoints require authentication. The
service configuration endpoint always accepts anonymous requests, because RFC
7643 section 5 asks for public authentication schemes.

An anonymous caller has no channel, so the endpoint calls the host's
`IScimDiscoveryAccessResolver`; without one it answers HTTP 404. The resolver
must supply a valid public scope for it. The other endpoints have independent
`allowAnonymousSchemas` and `allowAnonymousResourceTypes` options. Host-level
authorization also applies.

A scoped `IScimDiscoveryAccessResolver` is optional. Without it, an
authenticated caller discovers what its channel grants once
`ScimChannelsBuilder.ServiceBase` is set. An anonymous caller gets no discovery
view. [Authenticate clients and select their
tenant](../guides/clients-and-tenants.md#narrow-discovery-per-caller) shows how
to register the resolver.

`authenticationSchemes` is a required member of `/ServiceProviderConfig`, and
only the host knows its schemes. The descriptor is set as
`ScimChannelsBuilder.Capabilities` or returned by a discovery resolver. Without
one, `/ServiceProviderConfig` gets HTTP 404 with a SCIM error while the resource
operations stay active. [RFC 7643 section
5](https://www.rfc-editor.org/rfc/rfc7643.html#section-5), [RFC 7644 section
4](https://www.rfc-editor.org/rfc/rfc7644.html#section-4).

`ScimProviderDiagnostics.Inspect` reports the access of each endpoint and the
missing settings under the feature IDs that start with
[`discovery.`](features.md#capabilities-reported-by-the-diagnostics).

## Visible schemas and resource types

A hidden optional extension is omitted from its resource type. A hidden required
extension makes the whole resource type ineligible for that caller. Hierarchical
field grants apply to both the parent and its members. An explicitly visible
attribute descriptor may advertise a write-only field such as the User password.

`/Schemas/{id}` finds a schema under every equivalent spelling of its URN: the
prefix `urn` and the namespace in any case, the rest octet by octet. The answer
carries the registered `id`. [RFC 8141 section
3.1](https://www.rfc-editor.org/rfc/rfc8141.html#section-3.1)

A `ScimDiscoveryAccess` without resource types publishes the catalog that
`MapScimProvider` mounted, so `/ResourceTypes`, `/Schemas` and Bulk work after
the normal registration. Resource types in the access only narrow that catalog
for a caller.

An access that carries a schema registry and no resource types publishes the
mounted types that this registry fully describes. Entry points that map a single
feature, such as `MapScimDiscovery` or `MapScimBulk`, mount no catalog and still
need the resource types in the access.

`MapScimProvider` intersects the grants of the caller with the mounted catalog
for discovery and Bulk, including asynchronous Bulk acceptance. A caller that
can discover an optional extension may still have restricted access to its
values.

A schema names a resource type as the target of a reference only when its
definition declares it and the caller's view contains that type. This applies to
`referenceTypes` of every attribute, for example `groups.$ref`, `members.$ref`,
`manager.$ref` and `applications.$ref`, and to the `canonicalValues` of
`members.type`. When no target remains, the descriptor leaves the characteristic
out. The values `external` and `uri` always stay. A schema keeps every declared
target when the view has no resource types, for example with `MapScimDiscovery`
and an access that names none. [RFC 7643 section
7](https://www.rfc-editor.org/rfc/rfc7643.html#section-7)

## Capabilities

The host names the schemes it accepts in `ScimServiceCapabilities`. A descriptor
that names only those schemes leaves every function active: PATCH, Bulk,
filtering, sorting, User password assignment and entity tags.
[Configuration](configuration.md#service-capabilities) lists every argument.

The host returns the same connection-specific `ScimServiceCapabilities` in the
discovery resolver that it uses to describe the operation. When no discovery
resolver is registered, it sets the descriptor once as
`ScimChannelsBuilder.Capabilities`.

After authenticating and authorizing the requested resource, Doka.Scim matches
the discovery tenant, source and public service base to the operation grant.
This lets separate connections on a shared host advertise and enforce different
capabilities.

A descriptor carries the authentication methods of its scope and only what
differs from the defaults. That is an explicit `false` for a function the scope
must not execute, or limits that are narrower than the host's.
`filter.maxResults` uses the effective maximum page size. When no collection is
searchable for the caller it is the descriptor's `maxPageSize`, 1000 by default.
The member is therefore always a positive integer. An omitted argument never
switches a function off.

It names the supported SET event URIs and the active asynchronous request mode
when those services are configured. All published authentication metadata must
be safe for its audience.

### Pagination details

For authenticated discovery with a resource catalog and a search resolver, the
provider derives pagination support and uniform details from the executable
search grants. With the standard search settings this reports cursor and index
support with cursor as the default method. It also reports 100 resources by
default, a maximum of 1,000, and a 900-second cursor lifetime.

An explicit pagination descriptor can omit individual optional details by
setting them to null. For anonymous discovery the host supplies the capability
descriptor appropriate to the public audience.

Authenticated discovery publishes `cursorTimeout` when all visible search grants
support cursors and share the same lifetime. The lifetime must be exactly
expressible as a positive 32-bit count of whole seconds. A missing field leaves
the configured expiration and current access checks in force.

Cursor issuance preserves fractional seconds and longer representable lifetimes.
If the UTC deadline exceeds the supported timestamp range, discovery omits the
timeout and a search requiring a new cursor returns HTTP 503. [RFC 9865 section
4](https://www.rfc-editor.org/rfc/rfc9865.html#section-4)

For an authenticated connection with an explicit resource catalog, search
discovery reflects the collections that connection can actually search. If none
qualify, the response reports both pagination methods as unavailable and omits
the page-size and cursor defaults.

### Entity tags

A full `MapScimProvider` mount reports `etag.supported: true` when it serves
resource types. Its item routes issue representation-specific validators and
evaluate conditional reads and writes. An empty mount reports false.

Standalone `MapScimDiscovery` reports true when resource item routes of this
library are mapped below the same route prefix. Those routes issue and evaluate
entity tags. Without such routes the document describes a resource service the
library cannot observe. The descriptor's `etag` value is then published. It is
true unless the host passes `etag: false`.

Entity tags of served resource routes cannot be switched off. Discovery field
grants govern access to the description. Resource requests retain their own
authorization and HTTP preconditions. [RFC 7643 section
5](https://www.rfc-editor.org/rfc/rfc7643.html#section-5), [RFC 7644 section
3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14).

## Functions switched off for a caller

The [feature matrix](features.md#functions-per-caller) lists the argument that
switches each function off. Discovery publishes `supported: false` for a
function that is switched off and `supported: true` for every other function the
connection can execute. A request that uses a switched-off function on an
authorized resource receives a SCIM error with HTTP 501:

- PATCH, also as a Bulk operation.
- `POST /Bulk`.
- A request with `filter`, or with `sortBy` or `sortOrder`.
- A write that assigns `password` on a User, including a pathless PATCH and a
  write inside a Bulk operation.

A missing object or authorization grant retains its own response. Unsupported
pagination methods retain the pagination-specific 400 response. The [/Me
alias](me-alias.md) has a switch of its own.

[SCIM errors](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12),
[ServiceProviderConfig](https://www.rfc-editor.org/rfc/rfc7643.html#section-5)

## Documentation links

The descriptor carries the links to documentation for the people who connect a
client. `documentation` of `ScimServiceCapabilities` publishes
`documentationUri`. `Specification` and `Documentation` of each
`ScimAuthenticationScheme` publish its `specUri` and `documentationUri`.
Relative references resolve against the service root. Only `http` and `https`
targets are accepted. A field appears only when it is set and the caller may
read it.

Without a `documentation` value, `documentationUri` points to the help page the
provider generates; see [Generated help page](#generated-help-page). [RFC 7643
section 5](https://www.rfc-editor.org/rfc/rfc7643.html#section-5)

## Generated help page

`MapScimDiscovery`, and with it `MapScimProvider`, serves a human-readable HTML
page at `ServiceProviderConfig/help` below the service root. An example is
`https://scim.example/scim/v2/ServiceProviderConfig/help`. The provider links
the page as `documentationUri` wherever the host sets no `documentation`
reference of its own. A resource type route may not overlap the reserved
`/ServiceProviderConfig` route, so no resource collection can take this path.

The page is built per request from the discovery documents the caller would get
from `/ServiceProviderConfig`, `/ResourceTypes` and `/Schemas`. It uses the same
resolver, channel and field grants, so it cannot show more or other than
discovery does:

- the service root, the authentication schemes and their links;
- the capabilities and limits: PATCH, Bulk with its operation and byte limits,
  filtering with its page bound, and sorting;
- password change, entity tags, and index and cursor pagination with their
  defaults;
- the asynchronous request mode and the security event identifiers;
- the resource types with endpoint, base schema and extensions;
- every schema with its attributes and sub-attributes and their type,
  multiValued, required, caseExact, mutability, returned, uniqueness,
  canonicalValues, referenceTypes and description;
- the provider's own rules, each read from the code that applies it. The members
  of a SCIM error come from the error writer. A caller with a channel sees its
  compatibility profile. Where the channel sets them, it also sees the status
  and `scimType` of a rejected unknown member. It sees the methods and status of
  a required `If-Match` as well.

The page accepts anonymous requests like `/ServiceProviderConfig`. An anonymous
caller sees what its own discovery shows. Schemas and resource types appear only
when the mapping opens them with `allowAnonymousSchemas` or
`allowAnonymousResourceTypes`. Otherwise the page shows a note to sign in. A
caller that may read none of the three documents gets HTTP 404 with a SCIM
error.

The page answers `GET` and `HEAD`. It names `GET, HEAD, OPTIONS` for `OPTIONS`
and with HTTP 405 for other methods. It carries `Cache-Control: no-store` and no
entity tag and evaluates request conditions like the discovery documents. It is
sent as `text/html; charset=utf-8` with a content security policy that runs no
script; only HTML is offered.

Only the host knows how a client obtains a token, whom to contact and what an
attribute means for the application. A registered `IScimHelpContent` adds such
sections per caller; each `ScimHelpSection` is a title and plain text, shown
before the generated parts with every character encoded.

A `documentation` value links a page of the host instead. With `new
ScimHelpOptions { Enabled = false }` registered, the route is not mapped and
`documentationUri` appears only when the host sets it.
