---
id: D-027
status: accepted
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Request conventions of Entra and Okta clients, the member removal guard, profile activation and primitive selectors"
supersedes: []
superseded-by: []
amends: []
amended-by: ["D-053"]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-027 -- Limit client conventions to named profiles and agreements

## Context and Problem Statement

[D-004](D-004-select-client-conventions-per-connection.md) lets a channel opt
into a compatibility profile. This record fixes what the profiles and related
agreements actually change. Entra sends PATCH requests that differ from RFC
7644. They use operation names in other letter case, `active` as the strings
`"True"` and `"False"`, and path-less values keyed by schema URN and attribute
name. They also send a `remove` of `members` with a `value` list that means
"remove these members". Under RFC 7644 section 3.5.2.2 an unselected `remove` of
`members` removes all members. RFC 6902 ignores members it does not define. The
Entra request would therefore empty the group. Okta sends a `password` on user
creation even when password sync is off, and calls it a placeholder. Both
clients look up users by a GET filter with an email address. RFC 7644 section
7.5.2 recommends to refuse such a filter. Entra also writes a comparison after a
value path, which the filter grammar does not contain. Some hosts also want to
select a single value of a primitive multi-valued attribute. RFC 7644 section
3.5.2.2 removes "the values matched by" a "complex filter ... comparing a
`value`" on a multi-valued attribute. This record reads that rule as covering
primitive lists as well.

Which conventions does the provider accept, for which connections, and how is
the Entra profile switched on safely?

## Decision Drivers

- A convention is accepted only where the client that needs it is known. It is
  never accepted because of a user agent, a display name or the shape of a
  value.
- An Entra member removal on an Entra channel never becomes "remove all".
- Every other channel gets the RFC 7644 meaning of each request, as
  [D-058](D-058-never-let-a-record-replace-a-specification-duty.md)
  requires.
- Invariants the Entra profile relies on are checked before it is switched
  on.
- Real passwords from Okta keep the normal password rules.

## Considered Options

- General conventions where harmless, profile-bound conventions where
  meanings differ, and a guard against ambiguous removals
- Detect the client automatically and apply its conventions
- Accept only literal RFC 7644 requests

## Decision Outcome

Chosen option: "General conventions where harmless, profile-bound conventions
where meanings differ, and a guard against ambiguous removals", because this
limits each convention to where it is safe. Conventions that cannot change a
meaning are accepted for every client. Conventions that do change a meaning
apply only to the connection the host bound to that profile. The inventory rules
of the Entra profile are no request convention. After their activation they
apply to every writer of the inventory.

The conventions of the Entra and Okta profiles are compatibilities for clients
that deviate from the RFCs, one of the cases
[D-058](D-058-never-let-a-record-replace-a-specification-duty.md) allows.

The provisions of this decision are:

- For every client, the three PATCH operation names `add`, `remove` and
  `replace` compare by ASCII case; look-alike names are rejected with
  `invalidSyntax`.
- For every client, path-less PATCH `add` and `replace` values may use keys
  made of schema URN and attribute name; duplicate or ambiguous targets are
  rejected.
- Only under the Entra profile, `"True"` and `"False"` as the value of
  `active` in a PATCH are read as booleans.
- Only under the Entra profile, a PATCH may name the manager of a user in the
  forms of Entra. The path `manager` stands for the Enterprise User attribute
  when the base schema has no attribute of that name. The value may be a list
  with one manager object or the plain identifier. The provider stores the
  complex value of RFC 7643 section 4.3. A plain identifier replaces the whole
  manager, so it also clears a stored `$ref`. Every other profile answers these
  forms with HTTP 400.
- Other attributes, filters, POST and PUT get no such conversion.
- Only under the Entra profile, a `remove` of `members` with a `value` list
  removes exactly the listed members. A present but invalid `value` never
  becomes a removal of all members.
- Outside the Entra profile, a `remove` of `members` without a filter keeps
  its RFC 7644 meaning, also when it carries a `value`. Section 3.5.2.2 says
  that the attribute and all values are removed. RFC 6902, on which the
  PATCH form is based, says that members an operation does not define MUST
  be ignored. The `value` therefore never narrows the removal. A filtered
  removal keeps its RFC 7644 meaning as well.
- Under the Entra and the Okta profile, a GET filter may compare `userName`
  and the value of `emails` with `eq`. Entra documents a lookup by either
  attribute, Okta by a unique attribute with `userName` as its example. The
  host can refuse the lookup through `ScimSearchGrant.RestrictsUriFilter`.
  Every other comparison of personal data stays refused, as
  [D-061](D-061-refuse-personal-data-in-get-filters.md) defines.
- Only under the Entra profile, a search filter may compare a sub-attribute
  with `eq` after a value path, as in
  `emails[type eq "work"].value eq "ada@example.org"`. It means the same as
  `emails[type eq "work" and value eq "ada@example.org"]`. The filter grammar
  of RFC 7644 section 3.4.2.2 does not allow this form, so every other profile
  answers HTTP 400 `invalidFilter`.
- The Entra profile binds the connection ID that its inventory rules use.
- The Entra profile of a connection is activated only after a scan of the
  authorized inventory finds no conflict with its rules. A conflict refuses
  the activation and names the conflicts the administrator may see; there is
  no automatic merge, rename, deletion or winner. Activation happens per
  inventory, which is one tenant and one source.
- An active inventory has two rules: group names are unique, and a user has at
  most one work email with an address. They bind every writer of the inventory,
  whatever its profile, because the profile relies on them for all resources it
  sees. A group name in use receives 409 `uniqueness`, as RFC 7644 sections 3.3
  and 3.12 define. A second work email receives 400 `invalidValue`. This is an
  additional validation of the provider, because the core schema allows several.
  Without a registered conflict policy such a conflict receives 503. A client
  that needs other data uses a source of its own.
- A selector over a primitive multi-valued attribute, such as
  `[value eq "x"]` on a string list, is accepted for every client. RFC 7644
  section 3.5.2.2 describes such a filter comparing a `value`. The former
  selector agreement and its option are removed.
- Under the Okta profile a `password` in a creation request is ignored and
  not stored. Okta documents that it sends this value even without password
  sync, as a placeholder that is not relevant. This is a client compatibility
  under
  [D-004](D-004-select-client-conventions-per-connection.md), opt-in per
  channel. Every other channel stores a sent password under the normal
  password rules.

### Consequences

- Good, because Entra clients work without the provider guessing who they are.
- Good, because every channel without the Entra profile receives the RFC 7644
  meaning of a member removal.
- Good, because the Entra invariants hold for every writer of an inventory
  once its profile is active.
- Bad, because an Entra client on a channel without the Entra profile empties
  a group with a removal that lists members.
- Bad, because the Entra profile cannot be activated until existing conflicts
  are corrected.
- Bad, because another client of an activated inventory can receive 409 or 400
  for a write that succeeded before the activation.
- Bad, because an Okta channel that does sync real passwords must set them
  after creation, since the creation value is ignored under the profile.

### Confirmation

Checks already performed by the test suites:

- `ScimPatchOperationNameTests` applies a mixed-case operation name and
  rejects look-alike and invalid names with `invalidSyntax` without effect.
- `ScimPatchParserTests.Pathless` reads `"True"` and `"False"` for `active`
  under the Entra profile. It rejects the string under the default profile and
  rejects other strings. It converts only the core `active` when an extension
  also has one.
- `ScimPatchParserTests.Membership` and
  `ScimEntraCompatibilitySpecification.Memberships` remove exactly the listed
  user for an Entra caller and reject a present invalid value. Outside Entra
  a member removal without a filter removes all members, with and without a
  value.
- `ScimPatchApplicatorTests.EntraManager` and
  `ScimIdentityJourneyTests.EntraManager` store the manager from each Entra
  form, alone and in Bulk. They reject the forms outside the profile.
- `ScimAsyncJourneyTests.EntraManager` stores the manager from a PATCH that runs
  after its acceptance, also when a later part of the Bulk creates that user.
- `ScimEntraCompatibilitySpecification` and `ScimEntraUniquenessSpecification`
  refuse activation of a conflicting inventory without a new revision. They
  report the conflicts the administrator may read. They accept activation after
  repair, and reject a conflicting write that races the activation.
  `ScimEntraCompatibilitySpecification.Deactivation` refuses the group name of
  another writer while any binding is active. `ScimEntraUniquenessSpecification`
  accepts equal names in another source.
- `ScimBulkTests.Selectors` and `ScimPrimitivePatchSelectorHttpTests` apply a
  primitive selector for a client without any agreement.
- `ScimIdentityJourneyTests.OktaPassword` ignores the creation `password` on
  an Okta connection and stores it on a connection without the profile.
- `ScimIdentityJourneyTests.UriLookup` finds a user by address through GET on
  Entra and Okta channels. It refuses the lookup on a channel without a
  profile, every further personal comparison and a lookup the host restricts.
- `ScimIdentityJourneyTests.UriLookup` and `ScimFilterElementComparisonTests`
  accept the comparison after a value path only for Entra. Entra gets no
  operator other than `eq` there.

Pending: qualification against real Okta and Entra tenants. The tests above
use the documented request forms.

## Pros and Cons of the Options

### General conventions where harmless, profile-bound conventions where meanings differ, and a guard against ambiguous removals

- Good, because every client gets the harmless relaxations and no client gets
  a changed meaning it did not ask for.
- Bad, because a client that needs a changed meaning gets it only through a
  profile the channel selects.

### Detect the client automatically and apply its conventions

- Good, because no host configuration would be needed.
- Bad, because a user agent or request shape can be imitated, so a client
  could switch on a meaning it is not entitled to.

### Accept only literal RFC 7644 requests

- Good, because every request has exactly the RFC meaning.
- Bad, because Entra member removals would empty groups and its `active`
  strings would fail, which breaks the most common provisioning client.

## More Information

The activation and its rule matrix are described in
[Activate the Entra profile of a connection](../guides/entra-profile.md). The values that
an Entra channel stores as sent are recorded in
[D-023](D-023-validate-references-lists-and-language-values-by-their-own-rules.md).

### Re-evaluation Triggers

- Microsoft changes the documented PATCH forms of Entra provisioning.
- A real Okta or Entra qualification shows a request this record rejects or
  misreads.
- A revision of RFC 7644 defines the removal of listed members by value.
- Okta changes its documentation of the placeholder password.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of the project
  specification. The primitive selector agreement was accepted before
  implementation. The PATCH conventions and the Okta qualification direction
  were accepted on 2026-10-31. The member removal guard and the activation
  followed on 2026-11-03.
- 2026-12-18: Amended by [D-053](D-053-map-undefined-client-members-through-named-agreements.md),
  which maps members outside the schema for a named client and shares the
  client authority with the duplicate agreements.
- 2026-12-20: Outside the Entra profile a member removal without a filter keeps
  its RFC 7644 meaning, also with a value; the earlier guard returned HTTP
  400. The code and its tests are pending.
- 2026-12-20: The context names the filter wording of RFC 7644 section 3.5.2.2
  and the documented Okta placeholder password; both provisions stay open for
  a decision.
- 2026-12-20: Primitive selectors work for every client; the selector agreement
  is removed. Under the opt-in Okta profile the documented placeholder
  password on creation is ignored. Both changes and their tests are pending.
- 2026-12-21: The member removal outside Entra, the primitive selector for
  every client and the Okta password exception are implemented with tests.
- 2026-12-24: Under the Entra profile a PATCH accepts the manager forms of
  Entra. Every channel answered them with HTTP 400 before.
- 2026-12-24: The record takes over the user lookup by GET, the comparison
  after a value path and the bound connection ID from D-004. Behavior is
  unchanged.
- 2026-12-24: The definition of personal data in a GET filter moved from
  D-040 to D-061. Behavior is unchanged.
- 2026-12-26: The record names both inventory rules, their errors and their
  reach over every writer of the inventory. Behavior is unchanged.

### Implementation References

- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPatchOperationNameTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPatchOperationNameTests.cs)
- [tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchParserTests.Pathless.cs](../../tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchParserTests.Pathless.cs)
- [tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchParserTests.Membership.cs](../../tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchParserTests.Membership.cs)
- [docs/guides/entra-profile.md](../guides/entra-profile.md)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPrimitivePatchSelectorHttpTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPrimitivePatchSelectorHttpTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.OktaPassword.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.OktaPassword.cs)
- [src/Doka.Scim.Protocol/Patch/ScimEntraManagerForm.cs](../../src/Doka.Scim.Protocol/Patch/ScimEntraManagerForm.cs)
- [tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchApplicatorTests.EntraManager.cs](../../tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchApplicatorTests.EntraManager.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.EntraManager.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.EntraManager.cs)
- [src/Doka.Scim.Protocol/Patch/ScimPatchParser.cs](../../src/Doka.Scim.Protocol/Patch/ScimPatchParser.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchPrivacy.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchPrivacy.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.UriLookup.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.UriLookup.cs)
- [tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterElementComparisonTests.cs](../../tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterElementComparisonTests.cs)
- [src/Doka.EntityFrameworkCore.Scim/Compatibility/EfScimEntraProfiles.cs](../../src/Doka.EntityFrameworkCore.Scim/Compatibility/EfScimEntraProfiles.cs)
- [src/Doka.EntityFrameworkCore.Scim/Compatibility/ScimEntraRules.cs](../../src/Doka.EntityFrameworkCore.Scim/Compatibility/ScimEntraRules.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Compatibility](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Compatibility)
- Pending: qualification against real Okta and Entra tenants.

### Sources

- [RFC 7644, section 3.5.2.2, Remove Operation](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.2) (primary source; retrieved 2026-10-24). An unselected remove of a multi-valued attribute removes all values.
- [RFC 6902, section 4, Operations](https://www.rfc-editor.org/rfc/rfc6902.html#section-4) (primary source; retrieved 2026-12-15). Members not defined for an operation are ignored.
- [Microsoft Learn, Tutorial - Develop a SCIM endpoint for user provisioning to apps from Microsoft Entra ID](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups) (primary source; retrieved 2026-12-24). Documented PATCH requests of Entra provisioning; Example 5 sends the path `manager` and a list with one entry. A GET to `/Users` must allow for `emails[type eq "work"].value eq "user@contoso.com"` when users are matched by email address.
- [Microsoft Q&A, SCIM user provisioning setup with manager attribute](https://learn.microsoft.com/en-us/answers/questions/188003/scim-user-provisioning-setup-with-manager-attribut) (primary source; retrieved 2026-12-24). A Microsoft employee confirms on 2021-09-07 that Entra sends the manager as a plain identifier.
- [RFC 7643, section 4.3, Enterprise User Schema Extension](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.3) (primary source; retrieved 2026-12-24). The manager is one complex value.
- [Okta, SCIM 2.0 protocol reference](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/) (primary source; retrieved 2026-12-20). Okta sends `password` in a create user request even when password sync is off, as a placeholder. It documents the user lookup as a GET with a `userName` filter.
- [Known issues with SCIM 2.0 protocol compliance, Microsoft Entra ID](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/application-provisioning-config-problem-scim-compatibility) (primary source; retrieved 2026-12-20). Without the compliance flag Entra sends `active` as the string `"False"` and removes members by `value` instead of a filter.
- [RFC 7644, section 7.5.2, Disclosure of Sensitive Information in URIs](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5.2) (primary source; retrieved 2026-12-22). Servers SHOULD answer GET filters with sensitive or confidential personal information with HTTP 403.
