---
id: D-012
status: implemented
date: 2026-12-17
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "When and in which order outgoing security event items receive their feed order"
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
repeatable read on MariaDB and MySQL ([D-011](D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md))
a second publisher of the same feed then waited for the first, or ended as a
deadlock or snapshot conflict with HTTP 503, although its own write was
independent.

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

### Consequences

- Good, because publishers of one feed commit independently.
- Good, because the order of a feed is assigned once, under one coordination
  row, before a push worker or an order proof reads the feed.
- Bad, because an item is not numbered until a worker or proof sequences the
  feed, so a reader must not expect a number right after publishing.
- Bad, because publications of different processes that share a creation time
  are concurrent and their mutual order is left to the item key.

### Confirmation

- Performed 2026-12-15: a second publisher of the feed finishes while the first
  is uncommitted; publications committed out of their publication order are
  numbered in publication order; a later revision published at an earlier time
  is numbered after the earlier revision. Push class 40 of 40 on SQLite,
  MariaDB 10.11, MariaDB 12.3 and MySQL 8.4. Counter-probes: numbering while
  publishing under the feed lock, sequencing by descending time and dropping
  the revision order each fail three times.
- Performed 2026-12-15: eight writes at the same host clock time are published
  in the order of the writes; with a stage per unit instead of per process the
  test fails three times.

## Pros and Cons of the Options

### Number committed items in a separate sequencing unit

- Good, because publishing takes no feed-wide lock.
- Good, because sequencing is replayable and only fills missing orders.
- Bad, because an extra unit runs before each push lease and order proof.

### Number items while publishing under a feed lock

- Good, because every item has its order as soon as it commits.
- Bad, because concurrent publishers of one feed wait for each other or fail
  with HTTP 503 on MariaDB and MySQL.

## More Information

A publisher stores its items without a dispatch order and with a stage that
rises with every publication of the process, so the items of one unit keep
their order and a unit that starts after another one sorts behind it. Before
leasing a push attempt or applying an order proof, `SequenceAsync` locks the
order row of the feed in `ScimCoordinationLocks`, reads the committed items
without an order by creation time, stage and key, keeps the revisions of each
resource in revision order among the positions they take, and writes the next
orders. Poll pages read in the same order. A publication that commits after a
sequencing run receives its order in the next run.

### Re-evaluation Triggers

- A consumer needs the feed order of an item immediately after it commits.
- Publications of several processes with the same creation time must keep the
  order of their writes.
- Sequencing becomes a measurable share of the push latency.

### Decision History

- 2026-12-15: Decision recorded with status proposed.
- 2026-12-15: The owner chose this option.
- 2026-12-15: Implemented in commit 75a3bc98ee37; the stage per process was
  added in commit de3f4e5f46ec after publications with the same creation time
  were ordered by key. Formal acceptance of this record is pending.
- 2026-12-17: Status changed from proposed to accepted.
- 2026-12-17: Accepted by Dominic Kalkbrenner in the review of the decision records.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.

### Implementation References

- [Sequencing](../../src/Doka.EntityFrameworkCore.Scim/Events/EfScimSetStore.Sequencing.cs)
- [Publication stage](../../src/Doka.EntityFrameworkCore.Scim/Events/ScimPublicationStage.cs)
- [Staging of outgoing items](../../src/Doka.EntityFrameworkCore.Scim/Events/EfScimSetStore.Publication.cs)
- [SET push guide](../guides/set-push.md)

### Sources

- No external sources; repository evidence only.
