---
id: D-009
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "HTTP entity tags and meta.version of SCIM resources"
supersedes: []
superseded-by: []
amends: []
amended-by: ["D-056"]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-009 -- Version each authorized representation

## Context and Problem Statement

RFC 7644 section 3.14 versions resources with HTTP entity tags. Its example
answers a conditional GET with `?attributes=displayName` and the entity tag of
the full resource with 304. It describes `If-Match` on PUT and PATCH as matching
the latest resource. RFC 9110 defines an entity tag as the validator of the
selected representation. The provider releases different representations of one
resource to different readers. Field grants, the projection and the media type
shape what a reader receives. So does the visibility of related resources, such
as the display name of a manager. Does an entity tag identify the resource
revision or the representation a reader received?

## Decision Drivers

- A validator does not reveal that a field the reader may not see has changed.
- Conditional reads and writes give consistent answers for the same
  representation.
- `meta.version` and the `ETag` header carry the same value.

## Considered Options

- One entity tag for each authorized representation
- One entity tag for each resource revision

## Decision Outcome

Chosen option: "One entity tag for each authorized representation", because RFC
9110 binds an entity tag to the selected representation. A validator that
changed with every revision would also let a reader observe changes to fields
and related resources outside the reader's grants.

### Consequences

- Good, because a change to a hidden field or a hidden manager display name
  leaves the reader's entity tag unchanged.
- Good, because `meta.version`, the `ETag` header and sorting by `meta.version`
  use the same value for a reader.
- Bad, because a conditional request must carry the entity tag of the same
  representation: `If-Match` with the tag of another projection receives 412,
  and `If-None-Match` with the tag of another projection receives 200 instead
  of 304. This deviates from the example in RFC 7644 section 3.14.

### Confirmation

- `tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPutVersionTests.cs`
  shows that a projection naming `meta.version` returns the version of that
  projection.
- `tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimGrantedResourceSpecification.ManagerDisplay.cs`
  shows that renaming a hidden manager keeps the reader's version and that a
  visible or hidden manager display yields different versions.

## Pros and Cons of the Options

### One entity tag for each authorized representation

- Good, because the validator discloses nothing beyond the representation.
- Bad, because clients must use the tag of the representation they condition
  on.

### One entity tag for each resource revision

- Good, because it matches the example in RFC 7644 section 3.14.
- Bad, because the tag of any reader changes with changes the reader may not
  see, which exposes them indirectly.

## More Information

The validator is described in
[Revision of a release policy](../reference/conditional-requests.md#revision-of-a-release-policy).

### Re-evaluation Triggers

- A supported client starts sending `If-Match` or `If-None-Match` with the
  entity tag of a different projection than the one it reads or writes.
- RFC 7644 receives an erratum or update that defines the entity tag per
  resource revision as a requirement.

### Decision History

- 2026-12-14: Decision recorded with status proposed.
- 2026-12-14: The record describes the existing validator design, which
  deviates from the example in RFC 7644 section 3.14.
- 2026-12-14: Status changed from proposed to accepted.
- 2026-12-14: Acceptance given by Dominic Kalkbrenner after comparing RFC 7644
  section 3.14 and RFC 9110.
- 2026-12-15: Retrieval dates added to the sources and the RFC 9110 note aligned with its wording; the decision is unchanged.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: Amendment proposed by
  [D-056](D-056-version-each-resource-per-channel.md): the store counts one
  revision per resource. Therefore, a write to a field the reader cannot see
  still changes the reader's entity tag; D-056 versions each resource per
  channel.
- 2026-12-24: The history names the state of D-056: accepted on 2026-12-20 and
  implemented on 2026-12-21. This record is unchanged.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/Queries/ScimVersionValueQuery.cs](../../src/Doka.EntityFrameworkCore.Scim/Queries/ScimVersionValueQuery.cs)
- [Revision of a release policy](../reference/conditional-requests.md#revision-of-a-release-policy)

### Sources

- [RFC 7644, section 3.14, Versioning Resources](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14) (primary source; retrieved 2026-10-24). Entity tags in the header and in meta.version, conditional retrieval example.
- [RFC 9110, section 8.8.3, ETag](https://www.rfc-editor.org/rfc/rfc9110.html#section-8.8.3) (primary source; retrieved 2026-12-15). The ETag field carries the current entity tag of the selected representation, an opaque validator that differentiates representations of the same resource.
