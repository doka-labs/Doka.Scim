---
id: D-012
status: implemented
date: 2026-12-25
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "When outgoing security event items receive their feed order and which of them a poll page returns"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-012 -- Assign the SET feed order after the publication commits

## Context and Problem Statement

Every outgoing security event item of a feed carries a dispatch order that the
serial push and the order proof of a feed rely on. Publishers numbered their
items inside their own unit under a lock on the highest item of the feed. At
repeatable read on MariaDB and MySQL
([D-011](D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md))
a second publisher of the same feed then waited for the first. Its own write was
nevertheless independent. It could also end as a deadlock or snapshot conflict
with HTTP 503.

When does an item receive its feed order, and which order does it get?

## Decision Drivers

- A publisher never waits for or fails because of another publisher of the
  same feed.
- Orders are unique, without gaps, and follow the order in which publications
  happened; the revisions of one resource keep their revision order.
- A worker or an order proof only reads numbered items.

## Considered Options

- Number committed items in a separate sequencing unit
- Number items while publishing under a feed lock

## Decision Outcome

Chosen option: "Number committed items in a separate sequencing unit", because
publishers no longer contend for the feed and the order is still unique and
stable.

The provisions of this decision are:

- A publication stores its items without an order. A separate unit numbers the
  committed items before a push lease, a poll page or an order proof.
- A publisher looks for its item before its unit, not inside it. The primary key
  decides between two publishers of the same item, and the loser takes the
  stored row for its own.
- A unit that loses a conflict to another unit is repeated a limited number of
  times. This covers the publications that also decide on the deletion row of a
  subject or on the sequence of an application effect.
- A poll page follows the feed order and returns only items a push lease could
  take.
- A page orders only the events its receiver can see. An event of another
  disclosure revision, or one the receiver cannot open, neither joins the page
  nor holds later events of its subject back.
- A required event outside the receiver's sequence does not hold the dependent
  event, because that receiver can never acknowledge it.
- A poll without `maxEvents` has no item limit. RFC 8936 section 2.2 says that
  no limit is placed when the member is omitted, without a BCP 14 keyword. The
  byte limit of the host still ends a page, so one answer stays bounded.
  `moreAvailable` then reports the remaining events.
- `moreAvailable` reports a further eligible event beyond the page. Held and
  unseen events do not count.
- A poll without `maxEvents` names no limit of the recipient. The byte limit of
  the server still ends the page, and `moreAvailable` announces the rest.
- One sequencing unit numbers a limited batch. Further units follow until every
  committed item has its order.
- A poll error the receiver reports in `setErrs` counts as an attempt, as a
  failed push attempt does.

### Consequences

- Good, because publishers of one feed commit independently.
- Good, because the order of a feed is assigned once, under one coordination
  row. This happens before a push worker, a poll page or an order proof reads
  the feed.
- Bad, because an item is not numbered until a worker, a poll or a proof
  sequences the feed. A reader must therefore not expect a number right after
  publishing.
- Bad, because publications of different processes that share a creation time
  are concurrent. Their mutual order follows the unrelated stages of the
  processes, then the item key, and carries no meaning.

### Confirmation

- Performed 2026-12-15: a second publisher of the feed finishes while the first
  is uncommitted. Publications committed out of their publication order are
  numbered in publication order. A later revision published at an earlier time
  is numbered after the earlier revision. Push class 40 of 40 on SQLite, MariaDB
  10.11, MariaDB 12.3 and MySQL 8.4. Counter-probes: numbering while publishing
  under the feed lock, sequencing by descending time and dropping the revision
  order each fail three times.
- Performed 2026-12-15: eight writes at the same host clock time are published
  in the order of the writes. With a stage per unit instead of per process the
  test fails three times.
- Performed 2026-12-21: a poll page holds back an event whose prerequisite is
  not acknowledged. It also holds back the later event of a subject behind an
  unacknowledged event or a blocked publication. It returns the earlier revision
  of a resource first when the later revision carries the earlier time
  (`ScimPushOrderingSpecification.PollOrdering`). A receiver error reported in a
  poll is resumed with repair evidence and polled again, also a second time. An
  event a push attempt stopped is left to the push resume. Run on SQLite,
  MariaDB 12.3 and PostgreSQL. Counter-probes: polling fails three times each
  without the shared eligibility and without the prerequisite, subject or
  blocked-publication hold. It also fails three times each without sequencing
  and in creation order instead of feed order. The same holds without counting a
  reported error as an attempt, and without the poll resume or its push-outcome
  refusal.
- Performed 2026-12-22: an event of an older disclosure revision or one the
  receiver cannot open does not hold back a later event of its subject. A hidden
  event between two visible ones still leaves the later one behind the first. A
  prerequisite the receiver can see still holds
  (`ScimPushOrderingSpecification.PollVisibility`). `moreAvailable` is true for
  a further eligible event beyond `maxEvents` and false when only held or unseen
  events remain. A reported poll error counts as an attempt
  (`ResumeAsync_SecondReportedErrorOfOnePolledEvent_ResumesItAgain`). Run on
  SQLite, MariaDB 12.3 and PostgreSQL. Counter-probes: ordering against other
  disclosure revisions, holding behind unseen events, reading on without
  revisiting passed events, and signalling no further event each fail three
  times.
- Performed 2026-12-22: a dependent event whose prerequisite the receiver cannot
  open, or whose prerequisite exists only in an older disclosure revision, is
  handed out. A prerequisite that is not published yet still holds it
  (`ScimPushOrderingSpecification.PollVisibility`). Run on SQLite, MariaDB 12.3
  and PostgreSQL. Counter-probe: releasing every prerequisite of a receiver view
  fails three times.
- Performed 2026-12-24: more items than one batch get one order without gaps,
  and the revisions of a resource keep their order across batches
  (`ScimPushOrderingSpecification.Sequencing`). A poll without `maxEvents`
  above the byte limit returns a page and signals more
  (`ScimSetDeliveryTests.PollWithoutMaximum`).
- Performed 2026-12-25: the first publisher is held at its insert until the
  second one has finished, on PostgreSQL and MariaDB. Before, only MariaDB and
  MySQL held it. On SQLite the publishers run one after the other. Two
  publishers of the same item store it once and both succeed
  (`ScimPushOrderingSpecification.Staging`). Counter-probe: with the read inside
  the unit, one publisher on PostgreSQL ends with HTTP 503. SQL Server runs the
  same cases in CI.

## Pros and Cons of the Options

### Number committed items in a separate sequencing unit

- Good, because publishing takes no feed-wide lock.
- Good, because sequencing is replayable and only fills missing orders.
- Bad, because an extra unit runs before each push lease, poll page and order
  proof.

### Number items while publishing under a feed lock

- Good, because every item has its order as soon as it commits.
- Bad, because concurrent publishers of one feed wait for each other or fail
  with HTTP 503 on MariaDB and MySQL.

## More Information

A publisher stores its items without a dispatch order. It adds a stage that
rises with every publication of the process. The items of one unit therefore
keep their order, and a unit that starts after another one sorts behind it.
Before leasing a push attempt, reading a poll page or applying an order proof,
`SequenceAsync` locks the order row of the feed in `ScimCoordinationLocks`. It
reads the committed items without an order by creation time, stage and key. It
keeps the revisions of each resource in revision order among the positions they
take. Then it writes the next orders. A poll page does not serialize the whole
feed. RFC 8936 section 2.2 says that an omitted `maxEvents` means no limit of
the recipient. The sentence has no BCP 14 keyword, and section 2.2 lets the
transmitter decide which events come first. The rules for `moreAvailable` and
`setErrs` apply RFC 8936 sections 2.2 and 2.3. A publication that commits after
a sequencing run receives its order in the next run.

At serializable isolation, a read that finds no row covers the place where the
row would be. On SQL Server this locks the gap between two index entries. On
PostgreSQL it is a dependency that can end one of the two units. Two different
items can share that place, so the read stands outside the unit. A publication
that announces a deletion, removes a subject from the feed or confirms an
application effect still reads inside its unit. On SQL Server it can therefore
wait briefly for another one.

### Re-evaluation Triggers

- A consumer needs the feed order of an item immediately after it commits.
- Publications of several processes with the same creation time must keep the
  order of their writes.
- Sequencing becomes a measurable share of the push latency.

### Decision History

- 2026-12-15: Decision recorded with status proposed.
- 2026-12-15: The owner chose this option.
- 2026-12-15: Implemented; the stage per process was
  added after publications with the same creation time
  were ordered by key. Formal acceptance of this record is pending.
- 2026-12-17: Status changed from proposed to accepted.
- 2026-12-17: Accepted by Dominic Kalkbrenner in the review of the decision records.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-21: Poll pages had been read by creation time without the push
  eligibility, contrary to the sentence on poll pages. The owner chose the push
  rules for poll; poll pages now share the eligibility and the feed order, and
  the confirmation names the poll tests.
- 2026-12-22: Events a poll receiver cannot see leave its sequence, and
  `moreAvailable` counts only eligible events. The owner accepted that a
  reported poll error counts as an attempt.
- 2026-12-22: A prerequisite that exists only outside the poll receiver's
  sequence no longer holds the dependent event forever; the same rule as for
  invisible events applies.
- 2026-12-24: The rules of a poll page stand among the provisions, and the
  scope names them. The order between processes is described as implemented.
  Behavior is unchanged.
- 2026-12-24: Sequencing works in batches; it loaded every unnumbered item
  before. The record names the reading of a poll without `maxEvents`.
  `ScimSetDeliveryTests.PollWithoutMaximum` covers the byte limit.
- 2026-12-25: The read for an existing item left the serializable unit. It could
  make a publisher wait on SQL Server and end one on PostgreSQL. The test had
  not held the first publisher on these engines and hid this.

### Implementation References

- [Sequencing](../../src/Doka.EntityFrameworkCore.Scim/Events/EfScimSetStore.Sequencing.cs)
- [Eligibility of push and poll](../../src/Doka.EntityFrameworkCore.Scim/Events/EfScimSetStore.Eligibility.cs)
- [Poll pages](../../src/Doka.EntityFrameworkCore.Scim/Events/EfScimSetStore.Pages.cs)
- [Publication stage](../../src/Doka.EntityFrameworkCore.Scim/Events/ScimPublicationStage.cs)
- [Staging of outgoing items](../../src/Doka.EntityFrameworkCore.Scim/Events/EfScimSetStore.Publication.cs)
- [SET push guide](../guides/set-push.md)

### Sources

- [RFC 8936 section 2.2](https://www.rfc-editor.org/rfc/rfc8936#section-2.2) (primary source; retrieved 2026-12-22). "maxEvents" is "the maximum number of unacknowledged SETs to be returned", and "If more than the maximum number of SETs are available, the SET Transmitter determines which to return first".
- [RFC 8936 section 2.3](https://www.rfc-editor.org/rfc/rfc8936#section-2.3) (primary source; retrieved 2026-12-22). "moreAvailable" indicates "if more unacknowledged SETs are available to be returned".
