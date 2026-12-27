---
id: D-004
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How a configured channel selects the conventions of a client that deviates from the RFCs"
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
Microsoft Entra ID, for example, sends PATCH forms and value spellings that a
strict provider rejects. Microsoft documents some of them as known compliance
issues. How does the provider accept such conventions without weakening the
standard behavior for every other client?

## Decision Drivers

- Standard clients keep the behavior the RFCs describe.
- A convention applies only to the channel that needs it, and only when the
  configuration of that channel selects it.
- Accepted asynchronous work and Bulk operations never switch to another
  convention.

## Considered Options

- Compatibility profile chosen per configured channel
- Lenient parsing for every client
- Separate endpoints per client product

## Decision Outcome

Chosen option: "Compatibility profile chosen per configured channel",
because the channel configuration names the client. Every rule can ask for the
profile of the current channel, while all other channels keep the `Default`
behavior.

The provisions of this decision are:

- Each channel configuration carries one `ScimCompatibilityProfile`: `Default`,
  `Entra` or `Okta`. A channel is a configured client as
  [D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
  defines.
- A profile applies only by explicit opt-in. Without a selection, `Default`
  applies and follows the RFCs.
- The access resolver of the host cannot select or change the profile; it only
  narrows access.
- Accepted asynchronous work keeps the channel that accepted it, also when its
  caller maps to another channel later. When that channel has another profile at
  the run, the work ends with HTTP 403 and without effect.
- An operation of a running Bulk request ends with HTTP 404 and without effect
  when its caller maps to another channel before the commit.

This record does not list the conventions of a profile.
[D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
defines them. It also defines the inventory rules of the Entra profile, which
bind the other channels of an inventory after their activation.
[D-023](D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
defines the values that an `Entra` channel stores as sent.

### Consequences

- Good, because a channel without a profile keeps the standard behavior.
- Good, because the configuration of a channel shows which client conventions
  apply to it.
- Bad, because a host has to know its clients and select the profile for each
  channel.

### Confirmation

Checks already performed by the test suites:

- `ScimChannelProfileTests` serves an Entra channel and a channel without a
  profile on one host. Only the Entra channel gets the Entra conventions. The
  access resolver has no parameter for a profile.
- `ScimAsyncJourneyTests.ProfileChange` runs a single request and a Bulk
  operation under the profile of their acceptance after the caller moved to
  another channel. It ends both with HTTP 403 and without effect after the
  channel itself got another profile.
- `ScimIdentityJourneyTests.BulkChannelChange` ends a Bulk operation with HTTP
  404 and without effect when the caller moved to another channel.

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

The selection for Entra and its activation are described in
[Activate the Entra profile of a connection](../guides/entra-profile.md).

### Re-evaluation Triggers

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
- 2026-12-24: The record keeps only the selection of a profile. The conventions
  of Entra and Okta stand in D-027, the stored values in D-023. Behavior is
  unchanged.
- 2026-12-24: The binding of accepted work names the channel and the answers,
  with tests for a moved caller and a changed channel. Behavior is unchanged.
- 2026-12-26: The record names the reach of the activated inventory rules that
  D-027 defines. Behavior is unchanged.

### Implementation References

- [src/Doka.Scim/ScimCompatibilityProfile.cs](../../src/Doka.Scim/ScimCompatibilityProfile.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannel.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannel.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimProvisioningAccess.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimProvisioningAccess.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelProfileTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelProfileTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.ProfileChange.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.ProfileChange.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.BulkChannelChange.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.BulkChannelChange.cs)

### Sources

- [Known issues with SCIM 2.0 protocol compliance, Microsoft Entra ID](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/application-provisioning-config-problem-scim-compatibility) (primary source; retrieved 2026-12-20). Lists requests of Entra that differ from the SCIM standard.
