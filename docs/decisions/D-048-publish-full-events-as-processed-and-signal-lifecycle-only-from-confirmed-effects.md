---
id: D-048
status: implemented
date: 2026-12-27
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Content of Full provisioning events, the trigger of activate and deactivate events, and the receiver's duties before acknowledgment"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-048 -- Publish Full events as processed and signal lifecycle only from confirmed effects

## Context and Problem Statement

RFC 9967 defines Full provisioning events that carry data, and activate and
deactivate events for a subject. Its sections contradict each other on the
content of Full events. Section 2.4 says that `data` carries "the final
representation of the resource (such as would be returned in a SCIM protocol
response)". Section 2.4.3 says that a Full PUT event includes "the SCIM PUT
request body". Figure 6 of section 2.4.2 shows a Full PATCH event whose
`data` is a PatchOp document. The RFC also does not say what exactly an
activate event means for an application.
RFC 8935 and RFC 8936 let a receiver acknowledge events, after which the
publisher may forget them.

What does a Full event contain, and when does the provider publish activate and
deactivate? What must the provider do as a receiver before it acknowledges?

## Decision Drivers

- A Full event describes what actually happened, including normalization,
  and never a rejected or ignored input.
- An activate event is never sent before the application effect it announces
  is confirmed.
- After an acknowledgment, the receiver never depends on the publisher to send
  an event again.
- Received original content is not kept longer than needed unless a purpose
  requires it.

## Considered Options

- Processed Full content, lifecycle events from confirmed effects, durable
  receipt before acknowledgment
- Echo the request in Full events and derive lifecycle events from `active`

## Decision Outcome

Chosen option: "Processed Full content, lifecycle events from confirmed
effects, durable receipt before acknowledgment", because recipients then
receive the state the provider actually committed. Lifecycle events mean what
the recipient agreed, and acknowledgments are safe.

The provisions of this decision are:

- A Full create event carries the final released resource including its
  assigned `id`, as section 2.4 says. A Full PATCH event carries a PatchOp
  document of the operations as processed, in their order and with their
  effective targets, as Figure 6 shows. A group member that the client sent
  without `type` or `$ref` carries the values the provider supplied, as far as
  the recipient may read them. The same holds for the Bluetooth address mode
  `isRandom` that the provider stores by default. A client can send a value that
  equals the stored one in another spelling and that it may not replace. The
  provider keeps the stored spelling, and the document ends with an operation
  that names it. A Full PUT event carries
  the replacement body as section 2.4.3 says, limited to the values that were
  processed. A PATCH or PUT that makes the provider assign a read-only value
  has no Full event. RFC 9967 section 2.2 calls the data the equivalent SCIM
  command. RFC 7644 sections 3.5.1 and 3.5.2 let no such command modify a
  read-only value. For PATCH and PUT this record chooses the event sections
  over the general sentence of section 2.4. Ignored read-only
  input, rejected changes and private application overrides are not
  presented as SCIM changes.
- No event carries the value of an attribute that is `writeOnly` or whose
  `returned` is `never`, such as a password. A PATCH or PUT that sets such a
  value has no Full event. A creation leaves the value out, and a removal names
  only the path. This rule is a choice of Doka.Scim, because RFC 9967 has none.
  It follows from RFC 7643 sections 4.1.1 and 7.
- Outgoing activate and deactivate events are published by default only from a
  confirmed agreed effect of the application or its mapping. The effect is bound
  to the resource, tenant, source, application and link. Coupling them to
  committed `active` transitions is explicitly configurable per recipient
  (`CoupleActive`).
- As a receiver, the provider persists an event durably enough for local
  recovery before it acknowledges it. Original content of received events is
  cleaned up automatically and promptly once it is no longer needed. A host can
  configure a finite additional retention for a named purpose.
- The duties of each role (publisher, receiver, push, poll, JWS, subject and
  linkset bindings) are mapped to tests. The
  [conformance catalog](../conformance/README.md) does this for RFC 9967, RFC
  8935 and RFC 8936.

### Consequences

- Good, because recipients can replay Full events into their own state.
- Good, because lifecycle events never announce access before it exists.
- Good, because a crash after acknowledgment loses nothing.
- Bad, because the provider must keep the processed operations of each PATCH
  to build a Full event.
- Bad, because hosts that want lifecycle events must confirm effects or
  configure the coupling.

### Confirmation

Checks already performed by the test suites:

- `ScimAsyncJourneyTests.EventRegistry` verifies Full create and PUT events
  with version and resource data and Full PATCH events with the patch
  operation.
- `ScimPublicationDisclosureTests.Members` and
  `ScimRestEndpointTests.EventMembers` verify the supplied `type` and `$ref`
  of group members, `ScimSetDeliveryTests.MemberReferences` under a strict
  Full feed. `ScimSuppliedDeviceEventTests` verifies the address mode and the
  read-only value.
- `ScimChannelFeedSpecification.RestoredValues` verifies the kept spelling under
  a strict Full feed. `ScimRestoredFieldsTests` verifies the form of its
  operations.
- `ScimChannelFeedSpecification.Passwords` shows that a password never reaches
  an event. `ScimPublicationDisclosureTests.Replacements` covers unassigned,
  read-only and withheld values in a Full PUT event.
- `ScimPublicationLifecycleTests` detects unambiguous `active` changes, and
  `ScimCoupledLifecycleSpecification` stages the activation event with the
  commit and keeps only the creation event when the commit is rejected.
- `ScimPushOrderingSpecification.Processing` processes a received item once
  when two processors race; `ScimPushOrderingSpecification.Recovery` returns a
  released original within its retention and nothing after the purge.
- `ScimSetDeliveryTests.ConfirmedEffects` removes both originals of confirmed
  lifecycle events after their acknowledgment.

## Pros and Cons of the Options

### Processed Full content, lifecycle events from confirmed effects, durable receipt before acknowledgment

- Good, because each event is true at the time it is published.
- Bad, because publishing depends on evidence from the application.

### Echo the request in Full events and derive lifecycle events from `active`

- Good, because events would be simple to produce.
- Bad, because an echoed request can contain values that were normalized,
  ignored or rejected, and `active` does not prove that the application
  already granted access.

## More Information

The SET push guide describes the confirmed lifecycle effects in
[Publish committed lifecycle effects](../guides/set-push.md#publish-committed-lifecycle-effects).
Event validation is recorded in
[D-028](D-028-sign-and-verify-security-events-with-strict-profiles.md).

#### Origin of the general sentence

The general sentence of section 2.4 did not start as a rule for every event. In
draft 10 the text on `data` stood only in the section on create events. Draft 11
moved it to section 2.4. The author wrote on 2025-09-29 that the change
clarifies attributes the server generates or normalizes. He did not say that
PATCH and PUT events change their content.

This history supports the chosen reading, but it does not correct the RFC. The
published text stays contradictory, and no erratum resolves it. Whether a Full
PATCH or PUT event must carry the final representation is therefore still
formally open.

### Re-evaluation Triggers

- An erratum to RFC 9967 resolves the contradiction between section 2.4 and
  sections 2.4.2 and 2.4.3, or clarifies the meaning of activate.
- A supported recipient needs the request as sent.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: It records readings of RFC 9967 that the owner accepted as
  decisions of the project specification before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The context names the contradiction between RFC 9967 section 2.4
  and sections 2.4.2 and 2.4.3 on Full event content. Each provision names the
  side it chooses; the earlier text said the RFC is silent. The behavior is
  unchanged.
- 2026-12-24: A Full PATCH event carries the `type` and `$ref` the provider
  supplied for a group member, and the `isRandom` it supplied for a device.
  Such a change had no Full event before. The record names the read-only
  values; their behavior is unchanged.
- 2026-12-24: The record names the conformance catalog instead of a register
  outside the repository.
- 2026-12-24: The record names the handling of values that are never returned
  as a choice of Doka.Scim. Behavior is unchanged.
- 2026-12-24: The record names the drafts and the author's message behind the
  general sentence of section 2.4, their weight, and that the question stays
  formally open. Behavior is unchanged.
- 2026-12-27: A Full PATCH event names the stored spelling of an equal value the
  client may not replace. Such a change had no Full event before.

### Implementation References

- [src/Doka.AspNetCore.Scim/Events/ScimSetRetention.cs](../../src/Doka.AspNetCore.Scim/Events/ScimSetRetention.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.EventRegistry.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.EventRegistry.cs)

### Sources

- [RFC 9967, System for Cross-Domain Identity Management (SCIM) Profile for Security Event Tokens (SETs)](https://www.rfc-editor.org/rfc/rfc9967.html) (primary source; retrieved 2026-10-24). Event data in section 2.2, full and lifecycle events in section 2.4.
- [RFC 7644, System for Cross-domain Identity Management: Protocol](https://www.rfc-editor.org/rfc/rfc7644.html) (primary source; retrieved 2026-12-24). Read-only values in PUT and PATCH, sections 3.5.1 and 3.5.2.
- [RFC 7643, System for Cross-domain Identity Management: Core Schema](https://www.rfc-editor.org/rfc/rfc7643.html) (primary source; retrieved 2026-12-24). The password in section 4.1.1 and the characteristics in section 7.
- [RFC 8935, Push-Based Security Event Token (SET) Delivery Using HTTP](https://www.rfc-editor.org/rfc/rfc8935.html) (primary source; retrieved 2026-12-14). Acknowledgment by the receiver.
- [RFC 8936, Poll-Based Security Event Token (SET) Delivery Using HTTP](https://www.rfc-editor.org/rfc/rfc8936.html) (primary source; retrieved 2026-12-14). Acknowledgment in poll requests.
- [draft-ietf-scim-events-10](https://www.ietf.org/archive/id/draft-ietf-scim-events-10.txt) (primary source; retrieved 2026-12-24). The text on `data` in full mode stands in the section on create events.
- [draft-ietf-scim-events-11](https://www.ietf.org/archive/id/draft-ietf-scim-events-11.txt) (primary source; retrieved 2026-12-24). The same text stands in section 2.4 for all provisioning events.
- [Reply of the author Phil Hunt to the Gen-ART review of draft 10, 2025-09-29](https://mailarchive.ietf.org/arch/msg/scim/ctyZjVUCBEofrPqa2RpRbo4EjOE/) (primary source; retrieved 2026-12-24). The reason for the changed text; not a normative statement.
