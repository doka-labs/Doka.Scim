---
id: D-038
status: implemented
date: 2026-12-25
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Recovery, notification and escalation of blocked deliveries of access-relevant effects to a separate target"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-038 -- Recover blocked security-relevant deliveries and escalate

## Context and Problem Statement

When account changes are delivered to a separate target, a delivery can be
blocked. The target refuses it, its outcome is unknown, or a parent effect is
still blocked. Some of these effects are access relevant, such as the
deactivation of an account. While such a delivery is blocked, a person may keep
access the source already withdrew. SCIM defines no behavior for deliveries
beyond the provider.

How does the provider recover blocked access-relevant deliveries, and whom
does it tell, when and how often?

## Decision Drivers

- A blocked access-relevant effect never stays unnoticed.
- Recovery that is provably safe happens without waiting for a person.
- Operators receive one incident per fault, not one message per effect, and a
  clear all-clear when it is resolved.
- Hosts that require a person to approve recovery can do so.

## Considered Options

- Safe automatic recovery with immediate incident notice, escalation after
  five minutes and reminders every fifteen minutes
- Manual recovery only, with a single notification
- Automatic retries with backoff and a health signal only

## Decision Outcome

Chosen option: "Safe automatic recovery with immediate incident notice,
escalation after five minutes and reminders every fifteen minutes", because safe
faults resolve without delay. Every blocked access-relevant effect reaches an
operator at once. The provider keeps reminding until it is resolved.

The provisions of this decision are:

- A blocked delivery whose evidence permits it is repaired automatically by
  reconciliation or exact redelivery, reconciliation preferred. A manually
  authorized recovery mode is configurable.
- An incident notice is issued immediately when an access-relevant delivery
  blocks. Further blocked effects of the same fault are bundled into that
  incident by default; a notice per effect is configurable.
- The incident escalates to high priority five minutes after first detection
  and then reminds every fifteen minutes, anchored to the first escalation.
  Both intervals and an initial notice delay are configurable.
- After proven technical recovery the incident is cleared automatically with
  an all-clear notice; the host can require an additional acknowledgement.
- A notice that the incident sink does not confirm is repeated, also after a
  restart, before a later notice of the incident follows. It does not hold the
  delivery or its recovery.
- Every notice names the blocked message, its operation, target and mapping. A
  refused notice is logged with these identifiers, and operators can read its
  attempts and its next attempt.
- An error or a timeout of the receiver, the authorization check, the repair or
  the sink is a recorded outcome. Only the cancellation of the worker itself
  leaves an attempt unrecorded.
- An FDO voucher that was replaced or removed before the owner received it is
  cancelled without a repair. The next effect of the device then follows. This
  also applies when the message has exceeded its maximum age, because the
  cancellation commits before repairs are opened. An attempt with an unknown
  outcome or an open incident keeps the repair.
- Cleanup of finished records runs after the delivery step of each pass. A failed
  cleanup is logged and stays visible as a backlog. It does not stop new claims.

### Consequences

- Good, because an access-relevant delivery that stays blocked is always
  visible to operators within minutes.
- Good, because safe recoveries need no human step.
- Bad, because hosts must run an incident sink that confirms notices, or a
  blocked delivery is visible only in the log and the store.
- Bad, because the fixed defaults may be too frequent or too slow for some
  operations teams and have to be tuned.

### Confirmation

Checks already performed by the target delivery specification, which every
adapter test project runs:

- `ScimTargetDeliverySpecification.Recovery.ManualClearance` opens a
  deactivation incident when the recipient refuses. It escalates five minutes
  after detection and then reminds. It clears the incident and drops the payload
  after an approved clearance.
- `ScimTargetDeliverySpecification.Recovery.RecipientRepair` keeps the account
  active while the deactivation is refused, then idles and clears the incident
  after the repair.
- `ScimTargetDeliverySpecification.HostTimeouts` lets the receiver, the
  authorization check, the repair and the sink time out, and finds a recorded
  outcome for each of them.
- `ScimTargetDeliverySpecification.Cleanup.Failure` fails the cleanup, delivers
  the next message and reads the records that remain due.
- `ScimTargetDeliverySpecification.Recovery.Incidents` and
  `ScimTargetDeliverySpecification.Recovery.NoticeSchedule` check the subject of
  a notice, its attempts and the notice cadence.
- `ScimTargetDeliverySpecification.Recovery.Notices` blocks after offering an
  unconfirmed opening notice. It repeats the same notice after a restart before
  escalating and refuses a clearance without recipient proof. It opens an
  incident for a security-sensitive dependent of a blocked parent.
- `ScimFdoDeliverySpecification.Cleanup` replaces a voucher before its delivery,
  after its expiry and after an unknown import, and reads which voucher the owner
  receives.

## Pros and Cons of the Options

### Safe automatic recovery with immediate incident notice, escalation after five minutes and reminders every fifteen minutes

- Good, because detection, escalation and resolution each have a defined
  time.
- Bad, because operators receive reminders until the fault is resolved.

### Manual recovery only, with a single notification

- Good, because every recovery would be a conscious human decision.
- Bad, because even provably safe faults would wait for a person, and a single
  missed notification would leave access in place indefinitely.

### Automatic retries with backoff and a health signal only

Message delivery systems commonly retry with exponential backoff, park messages
in a dead letter queue after a limit. They report the queue depth through health
checks and metrics.

- Good, because it needs no incident sink, and operators watch the same
  metrics as for every other queue.
- Good, because transient faults resolve without any notice.
- Bad, because an access-relevant block, such as a deactivation that does not
  arrive, looks the same as any other parked message. Nobody is then told that a
  person keeps access the source withdrew.
- Bad, because a blind redelivery after an unknown outcome can apply an effect
  twice or out of order, which reconciliation avoids.

## More Information

Delivery to separate targets is described in
[Link more than one source to an application account](../guides/account-links.md)
and [Resume a detached link or a mapping generation](../guides/administrative-recovery.md).

### Re-evaluation Triggers

- Operators report the reminder cadence as noise or as too slow.
- A supported target offers proof of applied effects that allows more
  automatic recovery.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as a closed decision of
  the project specification before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-23: Effect of an unconfirmed notice corrected; it delays later
  notices of the incident, not the delivery.
- 2026-12-24: Subject of a notice, recorded host timeouts and separate cleanup
  added.
- 2026-12-24: Withdrawn effects that never reached the target end without a
  repair.
- 2026-12-25: The rule for withdrawn effects names the FDO voucher, the only
  effect a source can withdraw. It also covers messages past their maximum age.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/Delivery/ScimDeliveryOptions.cs](../../src/Doka.EntityFrameworkCore.Scim/Delivery/ScimDeliveryOptions.cs)
- [src/Doka.Scim.Protocol/Delivery/IScimIncidentSink.cs](../../src/Doka.Scim.Protocol/Delivery/IScimIncidentSink.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Delivery](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Delivery)

### Sources

- No external sources; repository evidence only.
