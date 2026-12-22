---
id: D-050
status: implemented
date: 2026-12-22
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Case characteristic of Group.members.value and of groups.value on User, Device and EndpointApp"
supersedes: []
superseded-by: []
amends: ["D-022"]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-050 -- Compare member and group identifiers case exactly

## Context and Problem Statement

`Group.members.value` holds the `id` of a member resource, and
`User.groups.value` holds the `id` of a group. RFC 9944 sections 3.1 and 6.2
give `Device.groups` and `EndpointApp.groups` precisely the form of
`User.groups`. RFC 7643 section 3.1 defines
`id` as `caseExact: true`, but the schema listing in section 8.7.1 prints both
sub-attributes with `caseExact: false`. Errata 9292 and 9293, reported on
2026-11-06 and not yet verified, propose `true` for both. With case-insensitive
comparison, two resources whose identifiers differ only in case, which opaque
identifiers allow, would match the same filter or removal.

Which case characteristic do these sub-attributes have?

## Decision Drivers

- A reference to a resource identifier compares exactly like the identifier.
- Distinct resources are never treated as the same member.
- The same reasoning as in [D-022](D-022-resolve-conflicting-characteristics-of-the-core-schemas.md):
  the general rule wins over the printed listing.

## Considered Options

- `caseExact: true` for both, as errata 9292 and 9293 propose
- Keep the printed `caseExact: false` until the errata are verified

## Decision Outcome

Chosen option: "`caseExact: true` for both, as errata 9292 and 9293
propose", because the values are identifiers that RFC 7643 section 3.1 makes
case exact, and case-insensitive matching could merge distinct resources.

The provisions of this decision are:

- `Group.members.value` and `User.groups.value` are published and compared
  with `caseExact: true`; filters, PATCH selections and removals match a
  member or group only by its exact identifier.
- `Device.groups.value` and `EndpointApp.groups.value` follow
  `User.groups.value`, because RFC 9944 gives their `groups` attribute
  precisely its form; they are published and compared with `caseExact: true`.
- This extends the readings of D-022 and is an adopted reported erratum under
  [D-049](D-049-apply-verified-errata-and-adopt-others-only-by-explicit-decision.md).

### Consequences

- Good, because membership operations can never hit a resource whose
  identifier differs only in case.
- Good, because the characteristic of the reference matches that of `id`.
- Bad, because a client that sends a member identifier in another case no
  longer finds the member.
- Bad, because discovery differs from the printed listing until the errata
  are decided.

### Confirmation

Checks already performed by the test suites:

- `ScimPublicationMemberRemovalTests` keeps a stored member that differs only
  in case from a removed one out of the removal, so the removal stays
  representable.
- The RFC conformance view states the case-exact characteristic of both
  sub-attributes with its reason.
- `ScimAsyncJourneyTests.GetSchema_CoreDeviceAttribute_PublishesGroupAndCertificateCharacteristics`
  publishes `groups.value` of Device and EndpointApp with `caseExact: true`.
- `ScimIdentityJourneyTests.GetDeviceResources_GroupValueFilterInAnotherCase_FindsNoResource`
  finds no Device or EndpointApp for a group identifier in another case, and
  `ScimIdentityJourneyTests.GetDeviceResources_GroupsSubAttributeFilter_FindsTheDeviceAndProjectsOnlyThatSubAttribute`
  finds it for the exact identifier.
- `ScimTextOrderSpecification` finds `members.value` and `groups.value` by an
  identifier with capital letters on the database adapters that run it.

## Pros and Cons of the Options

### `caseExact: true` for both, as errata 9292 and 9293 propose

- Good, because it follows the normative definition of `id`.
- Bad, because it rests on errata that are not yet verified.

### Keep the printed `caseExact: false` until the errata are verified

- Good, because discovery would match the printed listing.
- Bad, because identifiers that differ only in case would be treated as the
  same member.

## More Information

The other schema readings are recorded in D-022.

### Re-evaluation Triggers

- Errata 9292 or 9293 are verified or rejected.

### Decision History

- 2026-12-16: Decision recorded with status accepted.
- 2026-12-16: Dominic Kalkbrenner accepted the adoption of the reported errata
  9292 and 9293.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-21: The scope now covers `groups.value` of Device and EndpointApp,
  which RFC 9944 defines in the form of `User.groups`; the published
  characteristic stays `caseExact: true` and a test proves the case-exact
  filter for both resource types.
- 2026-12-22: Searches on `Group.members.value` and `User.groups.value` compared
  caseless keys and missed identifiers with capital letters. They now compare
  the case-exact keys, as this record requires.

### Implementation References

- [src/Doka.Scim/Resources/ScimIdentitySchemas.cs](../../src/Doka.Scim/Resources/ScimIdentitySchemas.cs)
- [src/Doka.Scim/Resources/ScimCoreAttributes.cs](../../src/Doka.Scim/Resources/ScimCoreAttributes.cs)
- [tests/Doka.Scim.Protocol.Tests/Events/ScimPublicationMemberRemovalTests.cs](../../tests/Doka.Scim.Protocol.Tests/Events/ScimPublicationMemberRemovalTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.DeviceCore.Groups.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.DeviceCore.Groups.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.DeviceCoreSchema.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.DeviceCoreSchema.cs)

### Sources

- [RFC 7643, section 3.1, Common Attributes](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.1) (primary source; retrieved 2026-10-24). `id` has `caseExact` true.
- [RFC 9944, sections 3.1 and 6.2](https://www.rfc-editor.org/rfc/rfc9944.html#section-3.1) (primary source; retrieved 2026-10-24). Device and EndpointApp `groups` have precisely the form of RFC 7643 section 4.1.2.
- [RFC Errata Report 9292](https://www.rfc-editor.org/errata/eid9292) (primary source; retrieved 2026-12-16). `Group.members.value` should be case exact, reported.
- [RFC Errata Report 9293](https://www.rfc-editor.org/errata/eid9293) (primary source; retrieved 2026-12-16). `User.groups.value` should be case exact, reported.
