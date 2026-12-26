---
id: D-024
status: implemented
date: 2026-12-17
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Meaning of an extension schema URN without an attribute name in PATCH paths and attribute selections"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-024 -- Treat a bare extension schema URN as no attribute

## Context and Problem Statement

RFC 7644 section 3.10 describes a schema URN as a prefix of an attribute name.
An extension attribute is written as the URN, a colon and the attribute name.
Some clients and test tools also send the URN alone. It appears as the `path` of
a PATCH operation to replace the whole extension, or in `attributes` and
`excludedAttributes`. RFC 7644 sections 3.4.2.2, 3.5.2 and 3.10 do not define
this form. Erratum 7122, which touches the PATCH path grammar, is held for
document update.

What does the provider do with an extension schema URN that names no
attribute?

## Decision Drivers

- Every accepted PATCH path names an attribute the grammar of RFC 7644 defines.
- The path-less PATCH form with keys made of URN and attribute name keeps
  working, including on Entra connections.
- An attribute selection never fails because one entry is a bare URN.

## Considered Options

- Reject a bare URN as a PATCH path and let it select nothing in attribute
  lists
- Treat a bare URN as the whole extension object

## Decision Outcome

Chosen option: "Reject a bare URN as a PATCH path and let it select nothing in
attribute lists", because of two effects. The provider then accepts only the
paths RFC 7644 defines. It keeps the defined path-less form for whole
extensions.

The provisions of this decision are:

- A PATCH operation whose `path` is only an extension schema URN returns
  HTTP 400 `invalidPath` and changes nothing.
- The path-less form, whose value keys are the URN followed by the attribute
  name, stays supported under the default and the Entra profile.
- An entry of `attributes` or `excludedAttributes` that consists only of an
  extension schema URN selects and removes nothing; the other entries of the
  list apply.
- Test cases of external tools that expect a bare URN as a PATCH path are not
  applicable.

### Consequences

- Good, because the accepted PATCH grammar is the one RFC 7644 defines, so
  every accepted path names an attribute.
- Good, because clients can still change the extension through the defined
  path-less form.
- Bad, because a client that sends a bare URN as a path receives HTTP 400 and
  has to switch to the path-less form.
- Bad, because a bare URN in an attribute list is ignored without an error,
  so a client does not learn that it had no effect.

### Confirmation

Checks already performed by the test suites:

- `ScimExtensionAttributeRequestTests` writes the extension attribute through a
  path-less value key made of URN and attribute name. It rejects a path that is
  only the extension URN with HTTP 400 `invalidPath` and keeps the user. It
  keeps the extension when `excludedAttributes` lists its bare URN beside
  `emails`. It returns only `userName` when `attributes` lists the bare URN
  beside it.
- `ScimPatchQualifiedValueKeyTests` parses and applies the path-less form under
  the default and the Entra profile and rejects a bare URN path with
  `invalidPath`.

## Pros and Cons of the Options

### Reject a bare URN as a PATCH path and let it select nothing in attribute lists

- Good, because no undefined grammar is accepted.
- Bad, because a client cannot replace the whole extension through a path.

### Treat a bare URN as the whole extension object

- Good, because clients that send the bare URN would work.
- Bad, because it extends the PATCH grammar beyond RFC 7644 on the basis of an
  erratum that is not verified.
- Bad, because the provider would have to define how a bare URN combines with
  filters and value paths, which no source describes.

## More Information

The compatibility profiles per connection are recorded in
[D-004](D-004-select-client-conventions-per-connection.md).

### Re-evaluation Triggers

- Erratum 7122 or a later revision of RFC 7644 defines the bare URN as a path.
- A supported client requires the bare URN as a PATCH path.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner on 2026-12-06 as a closed
  decision of the project specification.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.

### Implementation References

- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimExtensionAttributeRequestTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimExtensionAttributeRequestTests.cs)
- [tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchQualifiedValueKeyTests.cs](../../tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchQualifiedValueKeyTests.cs)

### Sources

- [RFC 7644, section 3.10, Attribute Notation](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.10) (primary source; retrieved 2026-10-24). The schema URN is a prefix of the attribute name.
- [RFC 7644, section 3.5.2, Modifying with PATCH](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2) (primary source; retrieved 2026-10-24). PATCH path grammar and the path-less form.
- [RFC Errata Report 7122](https://www.rfc-editor.org/errata/eid7122) (primary source; retrieved 2026-10-25). Held for document update.
