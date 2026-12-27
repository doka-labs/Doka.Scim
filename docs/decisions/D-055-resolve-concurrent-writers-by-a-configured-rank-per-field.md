---
id: D-055
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which value a field keeps when several channels of a tenant may write it"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-055 -- Resolve concurrent writers by a configured rank per field

## Context and Problem Statement

Under [D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
several channels of a tenant may write the same field of one user. Channels
that synchronize on a schedule send their values again and again. If the last
writer always won, a field that SCIM sets to `100` and a nightly file sets to
`200` would change every night. RFC 7644 prescribes no rule for this case. It
offers `If-Match` so that a client does not overwrite a newer state by
mistake. Which value does a field keep when several channels may write it?

## Decision Drivers

- A field has one value, and the value does not flip between scheduled
  sources.
- The rule is visible in the configuration, not hidden in a default.
- One channel per field needs no extra configuration.
- The library stores no second copy of values next to the SCIM resource.

## Considered Options

- Rank per field, last writer within a rank
- The last writer always wins

## Decision Outcome

Chosen option: "Rank per field, last writer within a rank", because it keeps
scheduled sources stable and still covers equal writers.

The provisions of this decision are:

- A field with one writing channel needs no rank.
- A field with several writing channels needs a rank for each of them. The
  start fails when a rank is missing. Equal ranks are a valid choice.
- A higher rank always overwrites.
- A lower rank writes only when the field is empty or its current value comes
  from an equal or lower rank.
- Within one rank the last writer wins.
- A refused write of a lower rank receives 403 over SCIM, 409 over REST and a
  report entry in a file run. An equal value of a lower rank is accepted and
  changes neither the stored value nor its origin. Equality is defined in
  [D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md).
- A channel of an equal or higher rank that sends a field becomes its origin,
  also with an equal value. A PATCH sends only the type values and
  sub-attributes its operations address. The addresses follow the state each
  operation finds. A PUT sends every field of its body.
- A write that runs as no channel ends the origin of each field it changes.
- When a higher rank clears a field, the field stays empty until a channel
  writes it again.
- A field is defined as in
  [D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md).
  A multi-valued attribute with a `type` sub-attribute has one rank and one
  origin per type value. Its elements without a type share one rank. A
  multi-valued attribute without that sub-attribute has one rank for all its
  elements.
- The library stores for each field the channel that wrote the current value.
  It stores no values of other channels.

### Consequences

- Good, because scheduled sources no longer overwrite each other in turns.
- Good, because "fill only when empty" is a lower rank and needs no extra
  rule.
- Good, because equal ranks give the plain last-writer behavior.
- Bad, because each SCIM resource carries the writing channel per field.
- Bad, because a lower-ranked SCIM client that resends whole resources gets
  403 for each differing value. The main SCIM channel therefore needs the
  highest rank.

### Confirmation

Checks performed by the test suites:

- `ScimChannelRankSpecification` shows a higher rank overwriting and a lower
  rank filling an empty field. It refuses a lower rank on a higher rank's
  field.
- The same class refuses a lower rank on PATCH and PUT with 403. It accepts
  an equal value and lets the last writer win within one rank.
- `ScimChannelEqualValueSpecification` keeps the value and origin of a higher
  rank against an equal value in another spelling.
- `ScimChannelTypeValueSpecification.Submission` and `ScimChannelSubmissionTests`
  move the origin of exactly the type values that a PATCH addresses.
- `ScimFileChannelSpecification.Origins` ends the origin of a field after a write
  without a channel.
- `ScimChannelRankSpecification.Clearing` keeps a field empty after a higher
  rank cleared it and accepts a later write of a lower rank.
- `ScimChannelRankSpecification.Fields` covers sub-attributes, extension
  attributes and type values.
- `ScimChannelRankTests` fails the start for a field with several writers
  and a missing rank, and starts with equal ranks.
- `ScimRestEndpointTests.Ranks` answers the refusal with 409 over REST and
  with 403 over SCIM HTTP, and keeps the value.
- `ScimFileChannelSpecification.Removals` reports a refused record of a file
  run as `Denied` and keeps the value.

## Pros and Cons of the Options

### Rank per field, last writer within a rank

- Good, because the outcome depends on the configuration, not on timing.
- Good, because identity providers use the same principle for several
  sources.
- Bad, because the configuration and the storage grow by a rank and an origin.

### The last writer always wins

- Good, because no configuration and no origin are needed.
- Bad, because scheduled sources flip a value on every run.

## More Information

Okta prioritizes profile sources and takes each attribute from the highest
source or from a fixed override. Microsoft Entra Connect resolves several
sources of one attribute by rule precedence. The SCIM refusal uses 403,
because RFC 7644 defines 409 only for version conflicts and duplicates. A
silent drop would break the PUT rule that provided values replace existing
ones.

### Re-evaluation Triggers

- A customer needs a rank per element beyond its type, such as per value.
- A host needs a rule beyond rank and last writer, such as a time window.

### Decision History

- 2026-12-20: Decision recorded with status proposed.
- 2026-12-20: Status changed from proposed to accepted.
- 2026-12-20: Acceptance given by Dominic Kalkbrenner after review of the draft,
  with rank and origin per type value of a multi-valued attribute.
- 2026-12-21: The confirmation and the implementation references name the code
  and its tests. REST answers the refusal with 409 through a typed refusal.
  A test of the file run report entry is pending.
- 2026-12-21: A test now shows the report entry of a file run for a refused
  record.
- 2026-12-21: Status changed from accepted to implemented.
- 2026-12-21: Implementation confirmed by the checks under Confirmation in the
  test suites run on 2026-12-21.
- 2026-12-24: The granularity of ranks stands among the provisions, and D-054
  alone defines a field.
- 2026-12-26: The record states that an accepted equal value of a lower rank
  changes neither the stored value nor its origin.
- 2026-12-26: The record states when a sent value moves the origin. A PATCH of
  one type value moved the origin of the whole list before.

### Implementation References

- [src/Doka.Scim.Protocol/Provisioning/ScimChannelWriteRules.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimChannelWriteRules.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimChannelRankRefusal.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimChannelRankRefusal.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelRankRule.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelRankRule.cs)
- [src/Doka.Scim.Protocol/Rest/ScimRestProblem.cs](../../src/Doka.Scim.Protocol/Rest/ScimRestProblem.cs)
- [src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimFieldOriginRecord.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimFieldOriginRecord.cs)
- [src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimChannelState.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimChannelState.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimChannelRankSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimChannelRankSpecification.cs)
- [tests/Doka.Scim.Protocol.Tests/Channels/ScimChannelRankTests.cs](../../tests/Doka.Scim.Protocol.Tests/Channels/ScimChannelRankTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Ranks.cs](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Ranks.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Imports/ScimFileChannelSpecification.Removals.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Imports/ScimFileChannelSpecification.Removals.cs)

### Sources

- [Okta: Prioritize profile sources](https://help.okta.com/en-us/Content/Topics/users-groups-profiles/usgp-prioritize-profile-source.htm) (primary source; retrieved 2026-12-19). Attribute-level sourcing by source priority.
- [Okta: Define the attribute profile source](https://help.okta.com/en-us/content/topics/users-groups-profiles/usgp-define-attribute-profile-source.htm) (primary source; retrieved 2026-12-19). Per-attribute override of the source.
- [Microsoft Entra Connect: Understanding Declarative Provisioning](https://learn.microsoft.com/en-us/entra/identity/hybrid/connect/concept-azure-ad-connect-sync-declarative-provisioning) (primary source; retrieved 2026-12-19). Precedence decides which rule contributes an attribute.
- [RFC 7644 section 3.5.1](https://www.rfc-editor.org/rfc/rfc7644#section-3.5.1) (primary source; retrieved 2026-12-19). Provided values replace existing values.
- [RFC 7644 section 3.12](https://www.rfc-editor.org/rfc/rfc7644#section-3.12) (primary source; retrieved 2026-12-19). Meanings of 403 and 409.
- [RFC 7644 section 3.14](https://www.rfc-editor.org/rfc/rfc7644#section-3.14) (primary source; retrieved 2026-12-19). `If-Match` prevents overwriting a newer state.
