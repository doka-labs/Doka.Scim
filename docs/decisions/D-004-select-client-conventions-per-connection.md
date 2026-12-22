---
id: D-004
status: implemented
date: 2026-12-23
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How client-specific conventions, including the Entra email exception, are enabled"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-004 -- Select client conventions per connection

## Context and Problem Statement

Provisioning clients do not all follow RFC 7643 and RFC 7644 the same way.
Microsoft Entra ID sends PATCH forms and value spellings that a strict
provider rejects. Microsoft documents them as known compliance issues: the
string `"False"` for `active`, and a remove of `members` that lists the
members in `value`. Microsoft also asks SCIM applications to store values in
the form they were sent. RFC 7643 section 4.1.2, on the other hand, asks the
provider to canonicalize email values. How does the provider accept such
conventions without weakening the standard behavior for every other client?

## Decision Drivers

- Standard clients keep the behavior the RFCs describe.
- A convention applies only to the channel that needs it, and only when the
  configuration of that channel selects it.
- Each deviation from the RFCs is named, deviates only for that channel, and
  is proven by tests on both sides.
- Accepted asynchronous work and Bulk operations keep the convention they were
  accepted under.
- Conventions that constrain the stored inventory are activated explicitly and
  only after the existing data satisfies them.

## Considered Options

- Compatibility profile chosen per configured channel
- Lenient parsing for every client
- Separate endpoints per client product

## Decision Outcome

Chosen option: "Compatibility profile chosen per configured channel",
because the channel configuration carries a `ScimCompatibilityProfile` for
each configured client, so every rule can ask for the profile of the current
channel while all other channels keep the `Default` behavior.

This record is a compatibility for a client that deviates from the RFCs, one
of the cases
[D-058](D-058-never-let-a-record-replace-a-specification-duty.md) allows.
The provisions of this decision are:

- The profile is selected per channel by explicit opt-in. A channel is a
  configured client as
  [D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
  defines. The host's access resolver cannot select or change the profile; it
  only narrows access. Without a selection, `Default` applies.
- `Default` follows the RFCs. Values are canonicalized as
  [D-023](D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
  defines, and `active` accepts only a JSON boolean.
- `Entra` deviates in request handling in these named points, each only for
  its channel:
  - email values, `type` values, URL schemes and hosts and phone number
    values are stored exactly as sent, without the canonicalization of
    D-023;
  - a PATCH remove of `members` with a `value` list removes only the listed
    members;
  - `active` also accepts the strings `"True"` and `"False"`;
  - a GET filter may compare `userName` and the value of `emails` with `eq`,
    although RFC 7644 section 7.5.2 recommends to refuse personal data there;
  - a search filter may compare a sub-attribute with `eq` after a value path,
    as in `emails[type eq "work"].value eq "ada@example.org"`. The filter
    grammar of RFC 7644 section 3.4.2.2 does not allow this form. It means the
    same as `emails[type eq "work" and value eq "ada@example.org"]`.
- `Entra` also binds the connection ID that the Entra inventory rules use.
    Those rules constrain data only after explicit activation.
- `Okta` deviates in two named points, only for its channel. A `password` in
  a creation request is ignored and not stored. Okta documents this value as
  a placeholder that it sends even without password sync. A GET filter may
  compare `userName` and the value of `emails` with `eq`, as for `Entra`.
  [D-040](D-040-share-audit-transport-and-transfer-duties-with-the-host.md)
  defines the personal data that stays refused in a URL. The other Okta
  conventions are recorded in
  [D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md).

### Consequences

- Good, because `Default` keeps the standard behavior: email values are
  canonicalized as RFC 7643 section 4.1.2 asks, with an ASCII domain stored in
  lower case and the local part unchanged.
- Good, because `Entra` keeps email and other canonicalized values exactly as
  sent. It accepts the PATCH remove of `members` with a value and the string
  spellings of `active` that Entra ID emits. It binds the connection ID that
  the Entra inventory rules use.
- Good, because the Entra inventory rules for group display names and work
  email addresses are activated per inventory with
  `EfScimEntraProfiles<TContext>.ChangeAsync` only after a scan finds no
  conflict.
- Good, because the profile is part of the binding of accepted asynchronous
  and Bulk work; a changed profile is not applied to work accepted under
  another.
- Bad, because the same email address, type or URL is stored in two
  spellings, depending on the channel that wrote it.
- Bad, because an Okta channel that syncs real passwords must set them after
  creation.

### Confirmation

Checks already performed by the test suites:

- `ScimPatchParserTests.Membership.cs` and
  `ScimPatchApplicatorTests.Members.cs` in
  `tests/Doka.Scim.Protocol.Tests/Patch` show the Entra removal of only the
  listed member. Other profiles keep the RFC meaning of such a removal, as
  [D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
  confirms.
- `ScimPatchParserTests.Pathless.cs` shows the Entra string spellings of
  `active`. `ParseElement_DefaultProfileActiveString_ThrowsInvalidValue`
  shows that `Default` rejects them.
- The email behavior per profile is covered by
  `ScimIdentityJourneyTests.EmailProfiles.cs` and
  `ScimUserAttributeHttpTests.Emails.cs` in
  `tests/Doka.AspNetCore.Scim.Tests/Provisioning`, which the conformance
  catalog lists under RFC 7643 section 4.1.2.
- The Entra inventory rules, their activation race and their Bulk behavior are
  covered by the specification in
  `tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Compatibility`,
  which the adapter test projects run.

- `ScimIdentityJourneyTests.CanonicalValues` canonicalizes `type` and URL
  values except on an Entra connection.
  `ScimResourceInputValidatorTests.PhoneNumbers` and
  `ScimIdentityJourneyTests.CanonicalValues` keep the phone number value as sent
  there.
- `ScimIdentityJourneyTests.OktaPassword` ignores the creation password on an
  Okta connection and stores it on a connection without the profile.
- `ScimIdentityJourneyTests.UriLookup` finds a user by address through GET on
  Entra and Okta connections and refuses it on a connection without a profile.
- `ScimIdentityJourneyTests.UriLookup` and `ScimFilterElementComparisonTests`
  accept the comparison after a value path only for Entra. Other profiles
  answer HTTP 400 `invalidFilter`, and Entra gets no other operator there.

- `ScimChannelProfileTests` serves an Entra channel and a channel without a
  profile on one host. Only the Entra channel keeps the email spelling,
  removes only listed members and accepts `active` as a string. The access
  resolver has no parameter for a profile.

## Pros and Cons of the Options

### Compatibility profile chosen per configured channel

- Good, because the channel configuration, which names the client, decides
  which convention applies.
- Good, because each deviation from the standard is visible at the one place
  that asks for the profile.
- Bad, because hosts have to configure the profile for each channel.

### Lenient parsing for every client

- Good, because no configuration is needed.
- Bad, because standard clients would lose email canonicalization and strict
  validation.
- Bad, because inventory rules of one client would constrain the data of every
  client.

### Separate endpoints per client product

- Good, because each endpoint could follow one client exactly.
- Bad, because resource rules would exist once per endpoint and could diverge.
- Bad, because a host would mount and authorize the provider several times.

## More Information

The `Default` answer to a remove of `members` with a `value` list is part of
[D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md).

The email behavior is described in
[hosting.md](../hosting.md#extension-schema-urns-and-regional-values-in-requests);
the activation and the rule matrix of the Entra profile are described in
[entra-profile.md](../guides/entra-profile.md). The RFC statement and its tests are
listed in the conformance view for
[RFC 7643 section 4.1.2](../conformance/rfc7643.md#section-4-1-2).

### Re-evaluation Triggers

- Microsoft changes its guidance on transforming values received from Entra ID.
- Okta changes its documentation of the placeholder password.
- A further client needs a convention that conflicts with an existing profile.

### Decision History

- 2026-12-10: Decision recorded with status proposed.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The record names the three RFC deviations of the Entra profile as
  a client compatibility under D-058 and adds their tests. The profile is
  selected per channel as D-054 defines; that selection is pending.
- 2026-12-20: The Entra profile also keeps type, URL and phone display values as
  sent, so the canonicalization of D-023 does not apply there. The Okta
  profile ignores the documented placeholder password on creation. Both
  exceptions and their tests are pending.
- 2026-12-21: The Entra exceptions for type, URL and phone display values and
  the Okta exception for the creation password are implemented with tests.
  The profile selection per channel stays pending.
- 2026-12-21: The profile selection per channel has its test with two
  channels on one host.
- 2026-12-21: The channel alone selects the profile. The access resolver's
  profile parameter is removed, and the chosen option names the channel.
- 2026-12-22: D-023 now canonicalizes the phone number value instead of adding
  a `display`; the Entra profile keeps that value as sent.
- 2026-12-23: The Entra and Okta profiles accept the documented user lookup
  with an email address in a GET filter.
- 2026-12-23: The Entra profile accepts the documented comparison after a value
  path in a search filter.

### Implementation References

- [src/Doka.Scim/ScimCompatibilityProfile.cs](../../src/Doka.Scim/ScimCompatibilityProfile.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimProvisioningAccess.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimProvisioningAccess.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimProvisioningFields.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimProvisioningFields.cs)
- [src/Doka.Scim.Protocol/Patch/ScimPatchParser.cs](../../src/Doka.Scim.Protocol/Patch/ScimPatchParser.cs)
- [src/Doka.Scim.Protocol/Resources/ScimIdentityLocale.cs](../../src/Doka.Scim.Protocol/Resources/ScimIdentityLocale.cs)
- [src/Doka.EntityFrameworkCore.Scim/Compatibility/EfScimEntraProfiles.cs](../../src/Doka.EntityFrameworkCore.Scim/Compatibility/EfScimEntraProfiles.cs)
- [src/Doka.EntityFrameworkCore.Scim/Compatibility/ScimEntraRules.cs](../../src/Doka.EntityFrameworkCore.Scim/Compatibility/ScimEntraRules.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Compatibility](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Compatibility)
- [tests/Doka.Scim.Protocol.Tests/Patch](../../tests/Doka.Scim.Protocol.Tests/Patch)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.CanonicalValues.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.CanonicalValues.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.OktaPassword.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.OktaPassword.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchPrivacy.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchPrivacy.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.UriLookup.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.UriLookup.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannel.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannel.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelProfileTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelProfileTests.cs)

### Sources

- [RFC 7643, System for Cross-domain Identity Management: Core Schema, section 4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2) (primary source; retrieved 2026-12-10). States that email values SHOULD be canonicalized by the service provider.
- [Tutorial - Develop a SCIM endpoint for user provisioning to apps from Microsoft Entra ID](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups) (primary source; retrieved 2026-12-10). Asks that values be stored in the format they were sent and that data not be transformed. A GET to `/Users` must allow for `emails[type eq "work"].value eq "user@contoso.com"` when users are matched by email address (retrieved 2026-12-22).
- [Known issues with SCIM 2.0 protocol compliance, Microsoft Entra ID](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/application-provisioning-config-problem-scim-compatibility) (primary source; retrieved 2026-12-20). Without the compliance flag Entra sends `active` as the string `"False"` and removes members by `value` instead of a filter.
- [Okta, SCIM 2.0 protocol reference](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/) (primary source; retrieved 2026-12-20). Okta sends `password` in a create user request even without password sync, as a placeholder whose value is not relevant. It documents the user lookup as a GET with a `userName` filter.
- [RFC 7644, section 7.5.2, Disclosure of Sensitive Information in URIs](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5.2) (primary source; retrieved 2026-12-22). Servers SHOULD answer GET filters with sensitive or confidential personal information with HTTP 403.
