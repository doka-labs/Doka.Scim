---
id: D-053
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Members that a client sends outside the schema: logging, refusal per connection and mapping to attributes for a named client"
supersedes: []
superseded-by: []
amends: ["D-027"]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-053 -- Map undefined client members through named agreements

## Context and Problem Statement

A client sends `ExternalMail` inside an element of `emails`. RFC 7643 defines
only `value`, `display`, `type` and `primary` there. The provider ignored the
member without a trace. The value was therefore lost and nobody noticed. The two
conforming ways are supported and documented in the hosting guide. They are
another element of `emails` with a type of its own and an attribute of an
extension schema. The client's operator declined both.
[D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
limits client conventions to named profiles and agreements, and the duplicate
agreements already qualify one client for one deviation by version.

Does the provider accept such members for a named client, and how does it map
them? How does a host see or refuse members that nobody maps?

## Decision Drivers

- A deviation is accepted only for a client the host names, as D-027
  requires, and never by the shape of a request.
- Every authorization and validation step judges the defined attribute. A member
  name therefore cannot bypass a field grant or the rule that keeps filters on
  personal data out of URLs.
- Responses, the journal and security events stay conforming.
- A value that the provider ignores leaves a trace without the value itself.

## Considered Options

- Named member agreements with logged undefined members
- Only the conforming ways, with undefined members logged
- Undefined members ignored without a trace

## Decision Outcome

Chosen option: "Named member agreements with logged undefined members", because
it serves the client that cannot change what it sends. Every check, response and
record keeps the schema. A lost value becomes visible for every other client.

The design of 2026-12-18 resolved four questions: E1 both target forms, an
attribute and an element of a multi-valued attribute; E2 responses only in the
conforming form, without a way back to the client's member. A way back would
make responses non-conforming. It would double every mapping in filters, the
journal and security events; E3 one client authority for duplicate and member
agreements; E4 undefined members logged once by name, with a refusal per
connection as an option.

The re-evaluation trigger "a client needs to see its own member in responses"
fired on 2026-12-18 (see Decision History), and E2 changed. Responses keep the
conforming form by default, and an agreement can mirror its members in the
responses to its client.

This record is a compatibility for a client that deviates from the RFCs, one
of the cases
[D-058](D-058-never-let-a-record-replace-a-specification-duty.md) allows.

The provisions of this decision are:

- An agreement applies only by explicit opt-in for one named client. The
  agreement names its client in code, not in the channel configuration of
  [D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md).
  Every other client keeps the RFC behavior.
- The agreement deviates from the RFCs in three named points, each only for
  its client:
  - with `MirrorInResponses`, responses to that client carry its members
    instead of the schema attributes;
  - with `MirrorInResponses`, a PUT of that client keeps the other
    sub-attributes of hidden agreed elements;
  - a PATCH that the agreement wrote creates a missing agreed element where
    RFC 7644 section 3.5.2.3 answers `noTarget`.
- `ScimMemberAgreement` maps undefined members of one client in one tenant and
  source to attributes of one resource type, with a version. A member is named
  as event 4030 reports it: `member` at the root or `parent.member` inside a
  complex attribute. The schema URN qualifies a member of an extension. A
  defined attribute cannot be named, and an unqualified name never names a
  member of an extension.
- `ScimMemberTarget.AttributePath` moves the value to a writable single-valued
  simple attribute. `ScimMemberTarget.Element` targets a chosen writable
  sub-attribute, `value` by default, of a list element. The list is a writable
  multi-valued attribute of the base schema or of an extension. Fixed text
  sub-attributes identify the element.
- An agreement whose member or target cannot be used is refused when it is
  created. Two member agreements for one client and resource type stop the host
  while it maps the endpoints that apply them. So do two duplicate agreements
  for one client, method and endpoint. Agreements that become ambiguous only
  after that check, through a scoped or transient registration, refuse the
  client's matching requests with HTTP 503.
- The mapping runs before every authorization and validation step on POST,
  PUT, PATCH, Bulk operations, asynchronous acceptance, filters, `attributes`,
  `excludedAttributes` and `sortBy`. Different values for one member, or a
  target that already holds a different value, return 400 `invalidValue`.
  For an element target `excludedAttributes` and `sortBy` return 400
  `invalidValue`.
- A PATCH `add` or `replace` of an element member becomes a `replace` of the
  receiving sub-attribute of the agreed element. When no element matches, the
  PATCH engine creates it from the identifying values. The other sub-attributes
  of an existing element stay. A `remove` removes the receiving sub-attribute,
  and the element when only its identifying values remain. Creating the element
  deviates from RFC 7644 section 3.5.2.3, which answers a selector without a
  match with `noTarget`. It applies only to operations the agreement wrote. They
  carry an internal mark. The rewrite removes the mark from client operations,
  and the PATCH parser honors it only for a rewritten request. The design of
  2026-12-18 first replaced the whole element; keeping the other sub-attributes
  is better, because several members can share one element.
- A Bulk request is mapped before it is planned, because planning resolves
  every PATCH path; a mapping error fails only its operation.
- In a filter, members of one agreed element joined by `and` become one element
  filter, because they describe that single element. A search cursor is bound to
  the members and targets of an agreement that mapped the search. A changed
  mapping therefore answers the next page with `invalidCursor`.
- `ScimMemberAgreement.MirrorInResponses` shows the client's members in every
  response to that client instead of their targets. This covers single
  resources, write responses, search pages, Bulk responses and asynchronous
  completions. An attribute target becomes its member; an agreed element is
  hidden and its member appears in the element the client sent it in. With each
  write the store records a keyed fingerprint of that element in
  `ScimMemberCarriers` in the transaction of the write. The key is stored in
  `ScimIndexKeyEnvelopes`, wrapped with Data Protection. A member without a
  recorded carrier appears in an element of its own. A PUT of that client, or a
  PATCH replacing such a list, keeps the other sub-attributes of hidden agreed
  elements. A `primary` the client sets elsewhere wins. A carrier that moves
  advances the revision. The first write under a changed agreement removes the
  carriers of members it no longer contains, without a new revision. When the
  fingerprint key is missing while carriers exist, the request answers HTTP 503
  and no new key is made. The mirrored representation has an entity tag of its
  own. The table is always part of the store model, so hosts migrate it with the
  store. A mirroring agreement without an `IScimMemberCarrierStore` stops the
  host when it maps the endpoints. Okta's update, a GET followed by a PUT of the
  changed body, is the reference case. Without mirroring it fails with 400 as
  soon as the member changes.
- A security event publishes an operation that created the agreed element as the
  `add` of the whole element. An operation that removed it is published as the
  `remove` of the element. A recipient therefore applies only RFC 7644
  operations, and a Full feed can represent every such change.
- Asynchronous work stores the mapped request and the fingerprint of the
  agreement. Before it runs, the provider checks that the client and the same
  agreement still hold. Otherwise the run completes with 403.
- `IScimDuplicateAuthority` becomes `IScimClientAgreementAuthority`, which
  identifies the client for both kinds of agreements and receives
  `RecordUse` with the number of mapped members.
- A member that no schema defines and no agreement maps is ignored and logged as
  event 4030 without its value. It is logged once per client, resource type,
  tenant, source and name. `ScimProvisioningAccess.RejectUnknownMembers` refuses
  such a request with 400 `invalidSyntax` for that connection.

### Consequences

- Good, because the client's value reaches a defined attribute and every
  later step sees only that attribute.
- Good, because a lost value now leaves a log entry, and a host can make the
  loss an error for a connection.
- Bad, because without mirroring a client that compares its own representation
  with the response sees the target instead of its member. One that sends the
  read representation back with a changed member gets 400.
- Bad, because mirrored responses to that client do not follow the schema. Its
  PUT keeps sub-attributes of hidden agreed elements. This is a deviation from
  replacement limited to that client and those elements.
- Bad, because an element member cannot be excluded or sorted by, since only
  a whole attribute can.
- Bad, because a PATCH through an agreed member creates a missing element where
  RFC 7644 answers `noTarget`. The deviation is limited to the operations the
  agreement wrote.

### Confirmation

Checks that the test suites perform:

- `ScimMemberAgreementTests` covers the element target on POST, PUT, Bulk, a
  circular Bulk create, and PATCH with and without a path. It covers PATCH from
  a user without the element, PATCH remove, and an add whose element carries
  only the member. It covers a pathless replace of a root member that keeps the
  other emails, and a path with a closing bracket only (400 `invalidPath`). It
  covers conflicting values and targets, a client without an identity, and a
  connection that refuses undefined members. It covers filters in a POST search
  and in a URL; `attributes` on a search and on a single resource, and the
  refusal of `excludedAttributes` and `sortBy`. A search without the read grant
  of the target answers like the same filter on the target. The tests cover a
  write grant that denies the target, two agreements for one client, and one
  recorded use per Bulk request. They cover the attribute target on POST, PATCH,
  filter, sort and attributes, and the refusal of unusable members and targets.
  For members and targets outside the base schema it covers a receiving
  sub-attribute other than `value` on POST, PATCH and filter. It covers an
  element target in an extension on POST, PATCH and filter. A pathless replace
  that carries a different element is covered for it too. It covers a member
  inside an extension object, as a URN-qualified key and inside a complex
  attribute of an extension. Each runs on POST, PATCH with and without a path,
  and filter. It covers the refusal of the unqualified name and two members of
  one name in different schemas. It also covers agreements that become ambiguous
  after the start, for both kinds (503). For the agreed element it covers two
  members of one address that keep each other on replace and remove. It covers
  an element with two identifying values, the creation of a missing extension
  element, and a mark the client sends (400 `noTarget`). It covers a Bulk PATCH
  through a member path and a Bulk operation whose mapping fails alone. It also
  covers a single and a Bulk body deeper than 64 levels under a larger
  configured depth.
- `ScimMemberAgreementTests` also covers `pr`, `ne` and `not` on an element and
  an attribute target. It covers two members of one element joined by `and` that
  must hold for the same element. A cursor continues after a version change and
  is refused after a target change.
- `ScimMemberAgreementTests` covers mirroring: Okta's GET followed by a PUT with
  a changed member returns 400 without mirroring and is accepted with it. The
  tests cover the member in its carrier, and the standard form with another
  entity tag for a client without the agreement. They cover an unchanged PUT
  that changes nothing with the carrier present, lost or next to other
  sub-attributes. They cover the element of its own after another client changed
  the carrier, and a moved carrier that advances the version. They cover a
  `primary` of the client that wins and a root member whose extension target
  disappears. They cover the responses to POST, a filtered PATCH, search, Bulk
  and a circular Bulk create with two carriers. They cover a DELETE of a
  resource with carriers, and one authority call when no agreement mirrors.
  `ScimAsyncJourneyTests` completes mirrored asynchronous requests, also through
  a filtered path. `ScimClientAgreementConflictTests` stops each entry point for
  a mirroring agreement without a carrier store.
- `ScimMemberCarrierSpecification` removes the carrier of a renamed or dropped
  member without a new version. It keeps the carrier of a member that stays
  agreed and answers HTTP 503 when the fingerprint key is lost.
- `ScimPublicationDisclosureTests` publishes the creation of an agreed element
  as an `add`, in the base schema and in an extension. It publishes the removal
  as a `remove` and a change of an existing element as a `replace`. An element
  whose never-returned value stays out of the event is covered too. So is a
  creation after a removal of the whole list in one request.
- `ScimClientAgreementConflictTests` stops `MapScimProvider`,
  `MapScimIdentities`, `MapScimSearch` and `MapScimBulk` for two member
  agreements and for two duplicate agreements of one client. It maps them for
  agreements of different clients.
- `ScimUnknownMemberTests` covers the single log entry without the value and no
  entry for an invalid name. It covers the refusal on POST, PUT, PATCH and Bulk
  for a refusing connection. It covers the acceptance of schema-qualified and
  dotted keys in a pathless PATCH, and of `Schemas` in other letter case. A read
  representation sent back with PUT is accepted too.
- `ScimAsyncJourneyTests` runs a queued request under the agreement. After the
  version or the receiving sub-attribute changed, it completes a queued request
  with 403. The mapped part of a queued Bulk request also completes with 403,
  while the independent part completes. It creates a missing element through a
  queued PATCH. It refuses an undefined member before acceptance on a refusing
  connection.
- Each hook and each correction was removed in turn and the tests that
  depend on it failed in three runs each.

Agreements stay code per named client, as decided on 2026-12-20; the channel
configuration carries no agreement. A client without the agreement keeps the RFC
behavior for each of the three deviations:
`Get_ClientWithoutTheAgreement_SeesTheStandardForm` shows the standard form.
`Put_ClientWithoutTheAgreement_ReplacesTheHiddenElement` sends the PUT of the
mirroring client and replaces the agreed element with its other sub-attributes.
`Patch_ClientWithoutTheAgreementThroughTheMember_Returns400InvalidPathAndCreatesNoElement`
sends the PATCH of the agreement's client. It receives 400 `invalidPath`,
because the member is undefined for it.
`Patch_ClientWithoutTheAgreementOnAUserWithoutTheElement_Returns400NoTarget`
sends the PATCH that the agreement writes for a missing element. It receives 400
`noTarget`. Granting the agreement to every client failed the PUT test and the
`invalidPath` test. Creating the element for every operation failed the
`noTarget` test. Each failed in three runs.

## Pros and Cons of the Options

### Named member agreements with logged undefined members

- Good, because the client's value reaches a defined attribute for the one
  client the host names, as D-027 requires.
- Good, because a lost value becomes visible for every other client.
- Bad, because the mapping has to cover PATCH paths, filters and attribute
  lists, and an element member cannot be excluded or sorted by.

### Only the conforming ways, with undefined members logged

- Good, because the provider needs no mapping at all.
- Bad, because the client's operator declined both conforming ways, so its
  value would still be lost, only with a log entry.

### Undefined members ignored without a trace

- Good, because nothing changes for hosts and clients.
- Bad, because the value is lost and neither the client nor the host notices.

## More Information

An agreement names a member in the attribute notation of RFC 7644, because the
PATCH paths and filters of the same client already use it. The duplicate rules
name a body path instead.

### Re-evaluation Triggers

- A client needs a member mapped to more than one target.
- A client needs its members mirrored in security events.
- RFC 7643 or RFC 7644 is revised to define the handling of undefined members.

### Decision History

- 2026-12-18: Decision recorded with status accepted.
- 2026-12-18: Accepted by Dominic Kalkbrenner with the recommended answers to
  E1 to E4.
- 2026-12-18: Status changed from accepted to implemented.
- 2026-12-18: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-18.
- 2026-12-18: Extended to members of extensions, element targets in extensions
  with a chosen receiving sub-attribute, and a check that stops the host on
  ambiguous agreements. Confirmed by the extended checks under Confirmation.
- 2026-12-18: PATCH of an element member now sets the receiving sub-attribute
  and creates a missing element. Bulk requests are mapped before planning, and
  security events are translated to whole-element operations. Confirmed by the
  extended checks under Confirmation.
- 2026-12-18: Members of one element joined by `and` mapped to one element
  filter, and search cursors bound to the mapping. Confirmed by the extended
  checks under Confirmation.
- 2026-12-18: Re-evaluation trigger fired: a client that reads back and
  compares, such as Okta's GET followed by PUT, needs its own members in
  responses. Dominic Kalkbrenner decided on 2026-12-18 to mirror members per
  agreement. The carrier is stored as a keyed fingerprint in a table that is
  always part of the store model, with the key in `ScimIndexKeyEnvelopes`. A
  member without a carrier is shown in an element of its own. PUT keeps hidden
  sub-attributes, and an explicit `primary` of the client wins. Confirmed by the
  extended checks under Confirmation.
- 2026-12-18: Wording of the decision outcome made project-centered; the
  decision is unchanged.
- 2026-12-20: The record names its three RFC deviations as a client
  compatibility under D-058, each by opt-in for one named client. The opt-in
  moves to the channel configuration of D-054. The selection per channel is
  pending.
- 2026-12-21: Agreements stay code per named client and do not move into the
  channel configuration. The test of a client without the agreement for PUT
  and noTarget stays pending.
- 2026-12-21: The confirmation names the tests of a client without the
  agreement for PUT and `noTarget`; no check is pending.
- 2026-12-24: The record states the choice of the member notation itself instead
  of naming notes outside the repository.
- 2026-12-24: Carriers of members that left the agreement are removed, and a
  missing fingerprint key is no longer replaced.

### Implementation References

- [src/Doka.Scim.Protocol/Provisioning/ScimMemberAgreement.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimMemberAgreement.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimMemberRule.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimMemberRule.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimMemberRewrite.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimMemberRewrite.cs)
- [src/Doka.Scim.Protocol/Patch/ScimPatchApplicator.Lists.cs](../../src/Doka.Scim.Protocol/Patch/ScimPatchApplicator.Lists.cs)
- [src/Doka.Scim.Protocol/Events/ScimPublicationState.AgreedElements.cs](../../src/Doka.Scim.Protocol/Events/ScimPublicationState.AgreedElements.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimMemberRewrite.Mirror.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimMemberRewrite.Mirror.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimMemberCarrierWrite.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimMemberCarrierWrite.cs)
- [src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimStore.MemberCarriers.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimStore.MemberCarriers.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimMemberAgreement.Bulk.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimMemberAgreement.Bulk.cs)
- [src/Doka.AspNetCore.Scim/Hosting/ScimHostPrerequisites.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimHostPrerequisites.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimUnknownMemberNotice.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimUnknownMemberNotice.cs)
- [src/Doka.Scim.Protocol/Resources/ScimUnknownMembers.cs](../../src/Doka.Scim.Protocol/Resources/ScimUnknownMembers.cs)
- [Guide: members that a client sends outside the schema](../guides/client-member-agreements.md)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimMemberAgreementTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimMemberAgreementTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimClientAgreementConflictTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimClientAgreementConflictTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUnknownMemberTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUnknownMemberTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimMemberAgreementTests.Standard.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimMemberAgreementTests.Standard.cs)

### Sources

- [RFC 7643 section 2](https://www.rfc-editor.org/rfc/rfc7643#section-2) (primary source; retrieved 2026-12-18). Attributes and schemas of a resource.
- [RFC 7643 section 4.1.2](https://www.rfc-editor.org/rfc/rfc7643#section-4.1.2) (primary source; retrieved 2026-12-18). Sub-attributes of `emails`.
- [Okta and SCIM Version 2.0](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20) (primary source; retrieved 2026-12-18). Okta reads a user with GET, changes the attributes and sends the body with PUT.
- [RFC 7644 section 3.5.2.3](https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2.3) (primary source; retrieved 2026-12-18). A replace whose filter matches no value returns `noTarget`.
- [RFC 7644 section 3.10](https://www.rfc-editor.org/rfc/rfc7644#section-3.10) (primary source; retrieved 2026-12-18). Unqualified attribute names resolve in the core schema, extended attributes are fully qualified.
- [RFC 7644 section 3.3](https://www.rfc-editor.org/rfc/rfc7644#section-3.3) (primary source; retrieved 2026-12-18). The server is free to alter or ignore POSTed content.
- [RFC 7644 section 3.12](https://www.rfc-editor.org/rfc/rfc7644#section-3.12) (primary source; retrieved 2026-12-18). Error types `invalidSyntax`, `invalidValue` and `invalidFilter`.
