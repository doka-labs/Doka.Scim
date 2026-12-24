---
id: D-056
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which writes change the entity tag, meta.version and meta.lastModified that a channel receives"
supersedes: []
superseded-by: []
amends: ["D-009"]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-056 -- Version each resource per channel

## Context and Problem Statement

[D-009](D-009-version-each-authorized-representation.md) binds an entity tag to
the representation a reader receives. Before this decision the store counted one
revision per resource. A write to a field that a channel cannot see therefore
changed the entity tag and `meta.lastModified` of that channel. Under
[D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
a field the configuration does not list does not exist for a channel. Which
writes change the version and the modification time a channel receives?

## Decision Drivers

- A field that does not exist for a channel leaves no trace for that channel.
- A conditional request of a channel fails only when its own view changed.
- `meta.version`, the `ETag` header, sorting and filtering derive from one
  version per channel.
- Events reach a channel only for changes it can see.

## Considered Options

- Version and modification time per channel
- One version and one modification time per resource

## Decision Outcome

Chosen option: "Version and modification time per channel", because only then
does an invisible field stay invisible.

The provisions of this decision are:

- A write raises the version and sets the modification time of every channel
  that may read a changed field. Other channels keep both values. A write of
  the host that names no channel raises the version of every channel.
- The entity tag of a channel derives from its version. `meta.version` equals
  the entity tag.
- `meta.lastModified` of a channel is the time of the last change the channel
  can read. Without such a change it equals `meta.created`.
- Filtering and sorting by `meta.version` and `meta.lastModified` use the
  values of the requesting channel.
- Conditional requests, cursors and events of a channel use its version.

### Consequences

- Good, because the provision of D-009 that a hidden change leaves the
  reader's entity tag unchanged becomes true for every write.
- Good, because a channel sees no modification caused by fields outside its
  configuration.
- Bad, because the store keeps a version row per resource and channel, with a
  migration.
- Bad, because search, cursors, conditional requests and event delivery
  compute per channel.

### Confirmation

Checks performed by the test suites:

- `ScimChannelVersionSpecification` changes the entity tag, `meta.version`
  and `meta.lastModified` of channel B for a write only B can read. It keeps
  these values of channel A.
- The same class reports `meta.lastModified` equal to `meta.created` for a
  channel without a visible change.
- `ScimChannelVersionSpecification.Conditions` accepts `If-Match` of channel A
  after an invisible write and answers 412 after a visible write.
- The same class filters and sorts by `meta.version` and `meta.lastModified`
  with the values of the requesting channel.
- `ScimChannelFeedSpecification` sends no event to the feed of a channel that
  cannot read the change, with the version and time of the channel.

## Pros and Cons of the Options

### Version and modification time per channel

- Good, because it fulfills the invisibility of unlisted fields.
- Good, because conditional requests do not fail for invisible changes.
- Bad, because storage and queries grow by the channel dimension.

### One version and one modification time per resource

- Good, because the store keeps one revision.
- Bad, because a channel learns that an invisible field changed.
- Bad, because a conditional request fails with 412 although the view of the
  channel did not change.

## More Information

RFC 7643 section 3.1 requires `meta.version` to equal the entity tag, and an
entity tag belongs to a representation. That part follows the text directly.
For `meta.lastModified` RFC 7643 says "the details of this resource". This
record reads it as the details the channel can read. The reading rests on RFC
7644 section 2, which leaves the authorization model out of scope. A provider
may therefore show a client only part of a resource. The rule that an
unmodified resource reports `created` holds per channel. Tests prove the
chosen behavior.

### Re-evaluation Triggers

- An erratum or a SCIM update defines `meta.lastModified` across
  authorization views.
- A supported client relies on a resource-wide `meta.lastModified`.

### Decision History

- 2026-12-20: Decision recorded with status proposed.
- 2026-12-20: Status changed from proposed to accepted.
- 2026-12-20: Acceptance given by Dominic Kalkbrenner after review of the draft,
  including the reading of `meta.lastModified` per channel.
- 2026-12-21: The confirmation and the implementation references name the code
  and its tests, including the SET feed of each channel.
- 2026-12-21: Status changed from accepted to implemented.
- 2026-12-21: Implementation confirmed by the checks under Confirmation in the
  test suites run on 2026-12-21.
- 2026-12-24: The context describes the state before the decision in the past
  tense. The provisions name a write without a channel.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimChannelVersionRecord.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimChannelVersionRecord.cs)
- [src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimChannelState.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/ScimChannelState.cs)
- [src/Doka.EntityFrameworkCore.Scim/Queries/ScimSearchVersionCandidates.cs](../../src/Doka.EntityFrameworkCore.Scim/Queries/ScimSearchVersionCandidates.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelRegistry.Feeds.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelRegistry.Feeds.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimChannelVersionSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimChannelVersionSpecification.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimChannelVersionSpecification.Conditions.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimChannelVersionSpecification.Conditions.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Delivery/ScimChannelFeedSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Delivery/ScimChannelFeedSpecification.cs)

### Sources

- [RFC 7643 section 3.1](https://www.rfc-editor.org/rfc/rfc7643#section-3.1) (primary source; retrieved 2026-12-19). Definitions of `meta.lastModified` and `meta.version`.
- [RFC 7644 section 2](https://www.rfc-editor.org/rfc/rfc7644#section-2) (primary source; retrieved 2026-12-19). The authorization model is beyond the scope of the specification.
- [RFC 7644 section 3.14](https://www.rfc-editor.org/rfc/rfc7644#section-3.14) (primary source; retrieved 2026-12-19). Versioning with entity tags.
