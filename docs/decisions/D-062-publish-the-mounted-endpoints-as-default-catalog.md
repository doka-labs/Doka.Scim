---
id: D-062
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which resource types the provider publishes when the host passes no catalog"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-062 -- Publish the mounted endpoints as default catalog

## Context and Problem Statement

RFC 7644 section 4 lets a client discover the resource types and schemas of a
service provider. A host passes the types a caller may see in its
`ScimDiscoveryAccess`. It can also mount the provider without passing any. Which
resource types does the provider publish then?

## Decision Drivers

- Discovery describes the endpoints that really exist.
- The normal registration works without a second list of types.
- A host can still narrow what a caller sees.

## Considered Options

- Publish the catalog of the mounted endpoints
- Require a catalog from the host

## Decision Outcome

Chosen option: "Publish the catalog of the mounted endpoints", because the
provider already knows the endpoints the host mounted.

The provisions of this decision are:

- When the host passes no resource types in the discovery access, the catalog of
  the endpoints that `MapScimProvider` mounted applies. It covers
  `/ResourceTypes`, `/Schemas`, `/ServiceProviderConfig` and Bulk.
- Passed resource types only narrow this catalog for the caller. An empty list
  publishes no type.
- Entry points that map a single feature mount no catalog. There the host passes
  the types.

### Consequences

- Good, because a host that mounts the provider without its own catalog gets
  consistent discovery and Bulk.
- Bad, because a host that wants to hide a mounted type has to pass a catalog.

### Confirmation

Checks already performed by the test suites:

- `ScimMountedCatalogDiscoveryTests` lists the mounted types without a host
  catalog and only the passed types with a narrower one. An empty catalog lists
  no type.
- The same class answers HTTP 404 for a type outside the mounted provider. It
  creates a user through Bulk without a host catalog.

## Pros and Cons of the Options

### Publish the catalog of the mounted endpoints

- Good, because discovery cannot differ from the mounted endpoints by mistake.
- Bad, because the default publishes every mounted type.

### Require a catalog from the host

- Good, because every published type is an explicit choice.
- Bad, because the host repeats its registration, and a forgotten type makes a
  working endpoint undiscoverable.

## More Information

[Discovery](../reference/discovery.md) describes the catalog and its limits.

### Re-evaluation Triggers

- Hosts need mounted types that discovery hides by default.

### Decision History

- 2026-12-24: Decision recorded with status accepted.
- 2026-12-24: Status changed from accepted to implemented.
- 2026-12-24: The rule moved into this record from
  [D-021](D-021-answer-unsupported-methods-paths-and-capabilities-with-scim-errors.md),
  which held it since 2026-12-15. Behavior is unchanged.

### Implementation References

- [src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs](../../src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimMountedCatalogDiscoveryTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimMountedCatalogDiscoveryTests.cs)

### Sources

- [RFC 7644, section 4, Service Provider Configuration Endpoints](https://www.rfc-editor.org/rfc/rfc7644.html#section-4) (primary source; retrieved 2026-10-24). Defines `/ResourceTypes`, `/Schemas` and `/ServiceProviderConfig`.
