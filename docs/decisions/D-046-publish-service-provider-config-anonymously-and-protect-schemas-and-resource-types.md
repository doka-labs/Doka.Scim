---
id: D-046
status: implemented
date: 2026-12-21
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Default authentication of the discovery endpoints and the context an anonymous discovery request describes"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-046 -- Publish ServiceProviderConfig anonymously and protect schemas and resource types

## Context and Problem Statement

RFC 7644 section 4 defines `/ServiceProviderConfig`, `/Schemas` and
`/ResourceTypes`. RFC 7643 section 5 says that the service provider SHOULD,
with the appropriate security considerations, make `authenticationSchemes`
publicly accessible without prior authentication. Section 2.2 of RFC 7644 says
that some deployments MAY accept anonymous requests. Neither RFC says whether
`/Schemas` and `/ResourceTypes` need authentication. Schemas and resource
types can reveal extensions and attributes a host only offers to certain
callers. An anonymous request still needs a tenant and source context to
describe.

Which discovery endpoints require authentication by default, and which
context does an anonymous request describe?

## Decision Drivers

- Clients can learn the authentication schemes before they authenticate.
- Schema details that depend on the caller are not disclosed anonymously.
- An anonymous description never borrows the context of another tenant.
- The host can open `/Schemas` and `/ResourceTypes`, where the RFCs leave the
  choice, but cannot close the public `authenticationSchemes`.

## Considered Options

- Public ServiceProviderConfig, and authenticated Schemas and ResourceTypes
  that the host can open
- All discovery endpoints public
- All discovery endpoints authenticated

## Decision Outcome

Chosen option: "Public ServiceProviderConfig, and authenticated Schemas and
ResourceTypes that the host can open", because clients can then discover how
to authenticate. Caller-dependent schema details stay protected unless the
host opens them where the RFCs leave the choice.

The provisions of this decision are:

- `/ServiceProviderConfig` accepts anonymous requests, as RFC 7643 section 5
  asks for its `authenticationSchemes`. The provider still calls the access
  resolver, which must supply a trusted public context. No option requires
  authentication for it; the former `protectServiceProviderConfig` option is
  removed.
- `/Schemas` and `/ResourceTypes`, including single items, require the host's
  authentication and authorization by default; `allowAnonymousSchemas` and
  `allowAnonymousResourceTypes` open them individually.
- An anonymous request describes exactly the trusted public context the host
  assigns, such as a fixed single tenant or an approved route. Client input
  never selects another tenant, and there is no silent fallback. Its
  `/ServiceProviderConfig` is complete for that context.
- An anonymous request to a protected endpoint receives HTTP 401 with the
  challenge. This happens before any filter or other parameter is evaluated. The
  response is not cached.
- The generated help page at `ServiceProviderConfig/help` accepts anonymous
  requests like `/ServiceProviderConfig`. It shows an anonymous caller what that
  caller's own discovery shows. This is the configuration of the trusted public
  context. Schemas and resource types appear only where `allowAnonymousSchemas`
  and `allowAnonymousResourceTypes` open them.

### Consequences

- Good, because clients can bootstrap authentication from the public
  configuration.
- Good, because schema and resource type details follow the caller's grants.
- Bad, because a host whose clients expect public schemas has to open them
  explicitly.

### Confirmation

Checks already performed by the test suites:

- `SchemaDiscoveryTests.Configuration` describes only the configured public
  context to an anonymous caller.
- `SchemaDiscoveryTests.ResourceTypes` and `.Schemas` return HTTP 401 with
  `no-store` to an anonymous caller on a protected endpoint. They challenge
  before processing a filter. They return HTTP 404 for an anonymous route
  without an authorized catalog.
- `ReferenceHostTests.ProvisioningAccess` returns the configuration to an
  anonymous caller.
- `ScimHelpPageTests` shows an anonymous caller the configuration and no
  schema or resource type on a mapping that keeps them protected.

- `SchemaDiscoveryTests.ResourceTypes` returns `authenticationSchemes` with
  HTTP 200 to an anonymous request, also where the host opens `/Schemas` and
  `/ResourceTypes`. No mapping option protects `/ServiceProviderConfig`.

## Pros and Cons of the Options

### Public ServiceProviderConfig, and authenticated Schemas and ResourceTypes that the host can open

- Good, because clients can read the authentication schemes before they
  authenticate, while the rest is protected by default.
- Bad, because the defaults differ between discovery endpoints.

### All discovery endpoints public

- Good, because every client could read the full schema without credentials.
- Bad, because caller-dependent extensions and attributes would be disclosed
  to anyone.

### All discovery endpoints authenticated

- Good, because nothing would be disclosed anonymously.
- Bad, because clients could not learn the authentication schemes before
  authenticating.

## More Information

The responses to discovery query parameters are recorded in
[D-021](D-021-answer-unsupported-methods-paths-and-capabilities-with-scim-errors.md).
The options are described in [Access](../reference/discovery.md#access).

### Re-evaluation Triggers

- A supported client needs anonymous schema discovery by default.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as a decision of the
  project specification before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The context quotes RFC 7643 section 5, which asks for public
  authenticationSchemes; the earlier text said no RFC addresses discovery
  authentication.
- 2026-12-20: The option that required authentication for /ServiceProviderConfig
  is removed, and the option title says that the host can open the other two
  endpoints. The code change and its test are pending.
- 2026-12-21: The option protectServiceProviderConfig is removed, and the
  anonymous answer has its test.
- 2026-12-21: The generated help page answers anonymous callers with what
  their own discovery shows; provision, confirmation and references added.

### Implementation References

- [src/Doka.AspNetCore.Scim/ScimDiscoveryEndpointExtensions.cs](../../src/Doka.AspNetCore.Scim/ScimDiscoveryEndpointExtensions.cs)
- [src/Doka.Scim.Protocol/Discovery/ScimDiscoveryOperation.cs](../../src/Doka.Scim.Protocol/Discovery/ScimDiscoveryOperation.cs)
- [tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.Configuration.cs](../../tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.Configuration.cs)
- [src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs](../../src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs)
- [tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.ResourceTypes.cs](../../tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.ResourceTypes.cs)
- [src/Doka.AspNetCore.Scim/ScimDiscoveryEndpointExtensions.Help.cs](../../src/Doka.AspNetCore.Scim/ScimDiscoveryEndpointExtensions.Help.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimHelpPageTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimHelpPageTests.cs)

### Sources

- [RFC 7644, section 4, Service Provider Configuration Endpoints](https://www.rfc-editor.org/rfc/rfc7644.html#section-4) (primary source; retrieved 2026-10-24). The three discovery endpoints.
- [RFC 7644, section 2.2, Anonymous Requests](https://www.rfc-editor.org/rfc/rfc7644.html#section-2.2) (primary source; retrieved 2026-10-24). Deployments MAY accept anonymous requests.
- [RFC 7643, section 5, Service Provider Configuration Schema](https://www.rfc-editor.org/rfc/rfc7643.html#section-5) (primary source; retrieved 2026-10-24). `authenticationSchemes` SHOULD be publicly accessible without prior authentication.
