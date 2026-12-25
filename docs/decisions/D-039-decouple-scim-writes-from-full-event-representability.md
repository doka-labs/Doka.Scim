---
id: D-039
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Full and Notice events for changes a feed cannot fully represent, and the resumption of blocked historical publications"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-039 -- Decouple SCIM writes from Full event representability

## Context and Problem Statement

RFC 9967 defines Full events that carry the changed data and Notice events that
only name changed attributes. A feed recipient may not be allowed to see
everything a write changed. Examples are an attribute withheld from subscribers
and a member it does not know. A Full event that leaves those parts out would
misrepresent the change, and one that includes them would disclose data. SCIM
does not say whether such a write should fail or whether a feed may mix Full and
Notice. It also does not say what happens to publications that were blocked when
the agreement with the recipient is corrected later.

How does the provider publish changes a feed cannot fully represent, and how
are blocked historical publications resumed?

## Decision Drivers

- A SCIM client's write never fails because of what a separate feed may
  disclose.
- No event misrepresents or over-discloses a change.
- A recipient that agreed to it can receive as much as can be represented
  safely.
- Publications blocked under an earlier agreement can be delivered once a
  corrected agreement covers them, exactly once and with their original time.

## Considered Options

- Decouple the write, block unrepresentable Full events, allow an agreed Full
  with Notice fallback, and resume corrected history automatically
- Reject writes that a subscribed Full feed cannot represent
- Publish a Notice for every change a Full feed cannot represent

## Decision Outcome

Chosen option: "Decouple the write, block unrepresentable Full events, allow an
agreed Full with Notice fallback, and resume corrected history automatically",
because SCIM writes stay independent of feeds, and no event misrepresents a
change. Corrected agreements recover the missing history without manual work by
default.

The provisions of this decision are:

- A write that a Full-only feed cannot represent succeeds; the feed records a
  publication block for it instead of an event. A host can couple the write
  strictly to the feed, in which case the write fails and the resource stays
  unchanged.
- A feed agreed in advance as `FullWithNoticeFallback` publishes Full for
  changes it can prove completely representable and a Notice for the whole
  operation otherwise.
- The first event for an identified blocked publication is issued automatically
  under two conditions. An authorized new agreement explicitly covers it, and
  all rights, bindings, evidence and representability conditions are proven. A
  correction can require manual release instead. A resumed event keeps the
  original transaction and event time and is issued only once.
- The host can check a Full-only agreement before the first write. The check
  lists the attributes whose change the agreement cannot represent. It needs no
  stored change, so it also covers a changed agreement.
- The recovery reads the grant of the feed again after the correction was
  approved. A block stays when the recovery right was withdrawn or the
  disclosure changed in the meantime.
- Each feed recovers on its own. A feed that fails is logged, and the run
  continues with the next one.
- A committed write that left a block produces a warning with the feed and the
  reason. It contains no value of the resource.

### Consequences

- Good, because provisioning never depends on the state of downstream feeds.
- Good, because recipients see either a faithful Full event, an agreed Notice
  or nothing, never a partial Full.
- Good, because corrected agreements recover history without hand-crafted
  events.
- Bad, because a Full-only feed can have gaps until its agreement is
  corrected. The operator watches the blocks and can check the agreement in
  advance.
- Bad, because a Notice tells the recipient only that something changed, so
  it has to read the resource to learn the new state.

### Confirmation

Checks already performed by the test suites:

- `ScimSetDeliveryTests.Publication` returns a withheld attribute to the writer
  and blocks the Full-only feed as unrepresentable. It publishes a safe Full
  create and a whole-operation Notice on the combined feed. It fails the write
  and keeps the resource under a strict Full feed. It resumes nothing on an
  automatic pass over a correction that requires manual release. It publishes
  the historical Notice once on an automatic pass over an automatic correction.
  It publishes it once with the original transaction and event time on a manual
  pass.
- `ScimPublicationDiagnosticsTests` lists a withheld attribute at the setup of a
  feed and none after a changed agreement releases it.
- `ScimSetDeliveryTests.Entra` blocks the Full-only feed and publishes a
  Notice on the combined feed for a member the recipient does not know.
- `ScimChannelFeedSpecification.Blocked` keeps a refused write, its events and
  its order unchanged. It also covers a change of the mode, a restart before the
  release and a right that is withdrawn during the recovery. Every adapter test
  project runs it.
- `ScimSetDeliveryTests.RecoveryWorker` releases the block of a feed although an
  earlier feed of the run fails.
- `ScimStrictPublicationTests` shows HTTP 409 with a SCIM error and an unchanged
  ETag to the client of a refused write.
- `ScimSetDeliveryTests.Housekeeping` shows the warning after the commit and
  none for a refused write.

## Pros and Cons of the Options

### Decouple the write, block unrepresentable Full events, allow an agreed Full with Notice fallback, and resume corrected history automatically

- Good, because each party keeps its own contract: the SCIM client, the feed
  and its recipient.
- Bad, because blocks and resumption need their own storage and tooling.

### Reject writes that a subscribed Full feed cannot represent

- Good, because a Full feed would never have gaps.
- Bad, because a downstream subscription could prevent legitimate provisioning
  writes, which inverts the responsibility between source and recipient. It
  remains available as the strict coupling option.

### Publish a Notice for every change a Full feed cannot represent

Every Full feed falls back to a Notice event whenever a change contains parts
the recipient may not see, without a prior agreement.

- Good, because writes stay independent of feeds and the feed has no gaps or
  blocks to manage.
- Good, because no data the recipient may not see is disclosed.
- Bad, because a recipient may process only the Full events it agreed on. It
  then silently misses changes, because it receives an event type it did not
  agree to.
- Bad, because the recipient cannot tell a changed agreement from a
  disclosure restriction, and a later correction cannot restore the Full
  history.

## More Information

RFC 9967 contradicts itself on the content of Full events: section 2.4 differs
from sections 2.4.2 and 2.4.3.
[D-048](D-048-publish-full-events-as-processed-and-signal-lifecycle-only-from-confirmed-effects.md)
names the contradiction and chooses the content. This record decides only when a
feed receives a Full event, a Notice or a block.

The SET push and feed contracts are described in the
[SET push guide](../guides/set-push.md). Signing and validation are recorded
in [D-028](D-028-sign-and-verify-security-events-with-strict-profiles.md).

### Re-evaluation Triggers

- A supported recipient requires gap-free Full feeds.
- RFC 9967 or a profile defines partial Full events.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as three closed decisions of the
  project specification before implementation. They cover the Full and Notice
  combination, the decoupling and the resumption of historical publications.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The host can check a Full-only agreement in advance. Before, the
  first blocked publication revealed a withheld attribute.
- 2026-12-24: A failing feed ended the recovery of the remaining feeds; each
  feed now recovers on its own. The recovery reads the grant again before the
  release, and a block is reported as a warning.
- 2026-12-24: The record links D-048 for the contradiction of RFC 9967 on the
  content of Full events.

### Implementation References

- [src/Doka.Scim.Protocol/Events/ScimPublicationCoverage.cs](../../src/Doka.Scim.Protocol/Events/ScimPublicationCoverage.cs)
- [src/Doka.Scim.Protocol/Events/ScimPublicationMode.cs](../../src/Doka.Scim.Protocol/Events/ScimPublicationMode.cs)
- [src/Doka.Scim.Protocol/Events/ScimPublicationCorrection.cs](../../src/Doka.Scim.Protocol/Events/ScimPublicationCorrection.cs)
- [src/Doka.Scim.Protocol/Events/ScimPublicationRecovery.cs](../../src/Doka.Scim.Protocol/Events/ScimPublicationRecovery.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetDeliveryTests.Publication.cs](../../tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetDeliveryTests.Publication.cs)

### Sources

- [RFC 9967, System for Cross-Domain Identity Management (SCIM) Profile for Security Event Tokens (SETs)](https://www.rfc-editor.org/rfc/rfc9967.html) (primary source; retrieved 2026-10-24). Full and Notice provisioning events.
