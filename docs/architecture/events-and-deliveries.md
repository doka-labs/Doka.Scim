# Events and deliveries

A committed SCIM change can cause work outside the provider: Security Event
Tokens (SETs) for receiving feeds under RFC 9967, and effects such as account
changes, device withdrawals or FDO voucher transfers for target applications.
This page explains how the provider stages that work inside the write, and how
background workers deliver it afterwards. The decisions behind it are
[D-012](../decisions/D-012-assign-the-set-feed-order-after-the-publication-commits.md)
(feed order),
[D-028](../decisions/D-028-sign-and-verify-security-events-with-strict-profiles.md)
(signing),
[D-038](../decisions/D-038-recover-blocked-security-relevant-deliveries-and-escalate.md)
(blocked deliveries),
[D-039](../decisions/D-039-decouple-scim-writes-from-full-event-representability.md)
(unrepresentable changes) and
[D-048](../decisions/D-048-publish-full-events-as-processed-and-signal-lifecycle-only-from-confirmed-effects.md)
(event content). The guide
[Publish Security Event Tokens](../guides/set-push.md) shows the setup.

## Staged in the write, sent after the commit

```mermaid
flowchart LR
    accTitle: Effects staged in the write
    accDescr: One store transaction writes the change, its journal entry, the delivery messages and the Security Event Token rows. Workers and the poll endpoint hand them to the receivers after the commit.
    subgraph unit["One store transaction"]
        change["Resource change"] --> journal["Journal entry"]
        journal --> mappings["Mappings"]
        mappings --> delivery["ScimDeliveryMessages<br/>per target stream"]
        journal --> preparers["Publication preparers"]
        preparers --> sets["ScimSecurityEventDeliveries<br/>per subscribed feed"]
    end
    delivery --> dworker["ScimDeliveryWorker"]
    sets --> push["ScimPushWorker"]
    sets --> poll["Poll endpoint"]
    dworker --> targets(["Target receivers"])
    push --> receivers(["Push receivers"])
    poll --> pollers(["Polling receivers"])
```

Nothing is sent while the request runs. If the transaction rolls back, no
message exists. If it commits, every message exists durably, and the workers
pick it up after the commit, also after a restart. A committed message is not
yet a delivered effect: the receiver can reject it for good, the outcome of an
attempt can stay unknown, or the delivery can be blocked. Only the receiver's
confirmation proves the effect.

## Build a publication

For every feed the host subscribes through `IScimPublicationSubscriptions`, the
committed-event preparer decides what to publish. Each feed serves one
channel bound with `AddFeed`; the feed receives a change only when that
channel may read a changed field, and only with the paths and fields the
channel can read
([D-056](../decisions/D-056-version-each-resource-per-channel.md)).

```mermaid
flowchart TB
    accTitle: Publication for one feed
    accDescr: A change is narrowed to what the channel of the feed may read. It becomes a delete, full or notice event, which is signed and stored. A change the feed cannot represent fails the write or stores a blocked publication.
    change(["Committed change for one feed"]) --> channel{"Channel of the feed may<br/>read a changed field?"}
    channel -->|no| skip(["Nothing for this feed"])
    channel -->|"yes, narrowed to its read grants"| lifecycle{"Confirmed lifecycle effect,<br/>or active changed with coupling?"}
    lifecycle -->|yes| lc["Add prov:activate or prov:deactivate"]
    lifecycle -->|no| kind
    lc --> kind{"Change kind"}
    kind -->|DELETE| del["prov:delete"]
    kind -->|"create, replace, patch"| mode{"Feed mode"}
    mode -->|"Full or FullWithNoticeFallback"| full{"Full event representable<br/>for this recipient?"}
    full -->|yes| fullEvent["Full event with the processed content"]
    full -->|"no, fallback agreed"| notice["Notice event"]
    full -->|"no, Full only"| blocked{"RequireRepresentableBeforeCommit?"}
    mode -->|Notice| notice
    notice -->|"no path the feed may name"| blocked
    blocked -->|yes| reject(["Write fails with 409"])
    blocked -->|no| block["Blocked publication:<br/>no token, reason unrepresentable"]
    del --> seal
    fullEvent --> seal["Sign, verify, optionally encrypt,<br/>protect with Data Protection"]
    notice --> seal
    seal --> row["SET row with stage counter<br/>group additions wait for the member's created event"]
    block --> row
```

A blocked publication keeps its place in the feed. When the host later agrees
a corrected rule through `IScimPublicationCorrectionAuthority`, the
`ScimPublicationRecoveryWorker` replaces it with a signed event that keeps the
original creation time, stage, order and prerequisites.

## Feed order

Rows are stored without a dispatch order. The order is assigned in a separate
sequencing step that locks the order row of the feed, numbers every committed
row that has no order yet by creation time, stage and key, and keeps the
revisions of each resource in revision order. Sequencing runs before a push
lease is taken and when an order proof is applied; a row that commits later
receives its order in the next run.

## Push delivery

```mermaid
sequenceDiagram
    accTitle: Push delivery
    accDescr: The push worker leases the next eligible row of each feed, reauthorizes the feed and posts the token. The answer of the receiver acknowledges the row, schedules a retry, leaves the outcome unknown or holds the row.
    autonumber
    participant W as ScimPushWorker
    participant D as Host feed directory
    participant S as Push store
    participant R as Push receiver

    loop every 250 ms
        W->>D: active feeds
        W->>S: begin: sequence the feed, lease the next eligible row
        S-->>W: leased token, or nothing eligible
        W->>W: reauthorize the feed binding
        W->>R: POST token
        alt 202 Accepted with an empty body
            R-->>W: accepted
            W->>S: acknowledged
        else 429, 503 or 408
            W->>S: retry after Retry-After or backoff
        else name resolution failed
            W->>S: retry after backoff
        else 500, 502, 504, 202 with a body, timeout or lost connection
            W->>S: outcome unknown, retry only if replay is allowed
        else 400 err or another status
            W->>S: receiver error, held for recovery
        end
    end
```

A row is eligible only when all of these hold:

- it is committed, ordered, not acknowledged, not ended and not leased;
- every prerequisite is satisfied, for example the created event of a member
  that a group event adds;
- no earlier row of the same subject is still unacknowledged, or no earlier
  row of the whole feed when the feed is serialized; a blocked publication
  holds back the later rows of its subject.

Each receiver gets at most `ReceiverLimit` (default 4) parallel lanes, the
installation at most `InstallationLimit` (default 32). A row held by a receiver
error stays held until an authorized recovery resumes it with repair evidence.

## Poll delivery

Receivers can also fetch tokens with `POST /Events/{feedId}/Poll`. A poll
request first applies the acknowledgements and errors it carries, then
returns the next page, waiting up to `PollTimeout` (default 30 seconds) for new
tokens.

```mermaid
sequenceDiagram
    accTitle: Poll delivery
    accDescr: A polling receiver sends its acknowledgements and errors and receives the next eligible tokens in feed order, or waits until tokens exist or the poll timeout ends.
    autonumber
    participant R as Polling receiver
    participant P as Poll endpoint
    participant S as SET store

    R->>P: ack and setErrs of the previous page, maxEvents
    P->>S: mark acknowledged, or receiver error for setErrs
    loop until tokens exist or PollTimeout
        P->>S: sequence the feed, read the eligible rows
    end
    S-->>P: eligible tokens in feed order
    P-->>R: sets
```

A poll page follows the same rules as a push lease. It numbers the committed
rows first, hands out only eligible rows in dispatch order, and therefore keeps
the per-resource revision order of the sequencing step. A poll feed is never
serialized as a whole, so later rows wait only behind earlier rows of their
own subject; a row without a subject waits behind every earlier open row. An
event the poller has received but not yet acknowledged holds back the later
events of its subject until the `ack` arrives. Only the events the receiver
can see form its sequence: an event of an older disclosure revision, or one
the receiver cannot open, is neither handed out nor holds later events of its
subject back. A prerequisite holds as on
push: a group event that adds a member waits for the acknowledged creation of
that member in the same feed, so a feed without user events, such as a group
notice feed, needs an order proof from the host (`ApplyOrderProofAsync`). A
prerequisite that exists only outside the receiver's sequence, as an event of
an older disclosure revision or one the receiver cannot open, can never be
acknowledged by that receiver and holds nothing back; a prerequisite the
receiver can see, or one not published yet, still holds.

`moreAvailable` is true only when a further eligible event exists beyond the
`maxEvents` or byte limit of the page; held and unseen events do not count.

A token that a poller reported in `setErrs` counts as one more attempt and
stays held, together with the later rows of its subject, until the host
resumes it with repair evidence through `IScimSetStore.ResumeAsync`; the next
poll then hands it out again.

## States of a SET row

One row in `ScimSecurityEventDeliveries` is the publication, the feed item and
the push lease at once.

```mermaid
stateDiagram-v2
    accTitle: States of a SET row
    accDescr: A row is staged, ordered, leased and acknowledged. A receiver error holds it until it is resumed, a blocked publication waits for a corrected agreement, and a terminated feed ends it.
    [*] --> Staged: committed with the change
    [*] --> BlockedPublication: unrepresentable, no token
    BlockedPublication --> Staged: released under a corrected agreement
    Staged --> Ordered: sequencing assigns the dispatch order
    Ordered --> Leased: push worker takes a lease
    Leased --> Acknowledged: 202 with an empty body from the receiver
    Leased --> Ordered: transient or replayable outcome, retry later
    Leased --> ReceiverError: rejected, blocked or budget exhausted
    ReceiverError --> Ordered: resumed with repair evidence (push or poll)
    Ordered --> Acknowledged: ack in a poll request
    Ordered --> ReceiverError: setErrs in a poll request
    Ordered --> Ended: feed terminated
    Ended --> Acknowledged: late acknowledgement
    Acknowledged --> [*]: content removed after RecoveryWindow
```

## Deliveries to target applications

Account projections, device withdrawals and FDO voucher transfers share one
delivery mechanism. Each target has ordered streams; a message is sent only
after the previous message of its stream is confirmed and the streams it
depends on have reached the required revision.

```mermaid
sequenceDiagram
    accTitle: Delivery to a target application
    accDescr: The delivery worker maintains the recoveries, claims the next message of a stream and calls the target receiver. A confirmation advances the stream, a temporary failure is repeated, and a block opens a recovery and can notify the incident sink.
    autonumber
    participant W as ScimDeliveryWorker
    participant S as Delivery store
    participant T as Host target receiver
    participant I as Host incident sink

    loop per registration, again at once after a confirmation, else every second
        W->>S: maintain recovery: detect blocks, escalate, clean up
        W->>S: claim the next message of a stream (lease 30 s)
        W->>T: is authorized, then deliver
        alt confirmed
            W->>S: advance the confirmed sequence of the stream
        else transient, or unknown but repeatable
            W->>S: back to pending with backoff
        else permanent, or budget exhausted
            W->>S: blocked or unknown, open recovery
            W->>I: incident notice when access is affected
        end
    end
```

A message gets at most `Attempts` started attempts in total, including the
first (default 5), within `Budget` (default 2 minutes from the first attempt).
Whichever limit is reached first, or a permanent rejection, ends the attempts
earlier. An expired claim is sent again only when the receiver
declares that repeating an unknown outcome is safe.

### States of a delivery message

```mermaid
stateDiagram-v2
    accTitle: States of a delivery message
    accDescr: A message is pending, claimed and confirmed. It can become blocked or unknown, and a repair of its range supersedes or cancels it.
    [*] --> Pending: staged in the write
    Pending --> Claimed: worker claims it
    Claimed --> Confirmed: receiver confirms
    Claimed --> Pending: transient, retry with backoff
    Claimed --> Blocked: permanent failure
    Claimed --> Unknown: outcome uncertain and not repeatable
    Pending --> Blocked: prerequisite blocked or maximum age
    Pending --> Unknown: limits reached after an uncertain attempt
    Pending --> Superseded: later message of a repaired range
    Pending --> Cancelled: later message of a cancelled range
    Blocked --> Superseded: repair proved by reconcile or redelivery
    Unknown --> Superseded: repair proved
    Blocked --> Cancelled: repair cancels
    Unknown --> Cancelled: repair cancels
    Unknown --> Confirmed: host verifies it was applied
    Confirmed --> [*]
    Superseded --> [*]
    Cancelled --> [*]
```

### Blocked deliveries and incidents

A blocked message opens a recovery record for its stream. When the blocked
message, or a later one in the same stream, deactivates, revokes or retires
access, the record also opens an incident, because a person may keep access
the source already withdrew.

```mermaid
stateDiagram-v2
    accTitle: States of an incident
    accDescr: A blocked delivery that affects access opens an incident, which escalates until a repair is proved, and is then cleared. A block with ordinary effects only is repaired without an incident.
    [*] --> Detected: delivery blocked
    Detected --> Opened: access-relevant effect involved, notice sent
    Detected --> Repairing: ordinary effects only, after maximum age or authorization
    Opened --> Escalated: 5 minutes after detection
    Escalated --> Escalated: reminder every 15 minutes
    Opened --> Repairing: repair starts
    Escalated --> Repairing: repair starts
    Repairing --> Finished: repair proved
    Finished --> Cleared: all-clear notice, automatic or approved
    Cleared --> [*]
```

Repair of an incident runs automatically by default, preferring reconciliation
over sending the stored payloads again. A block without an incident is repaired
automatically only when the message reached its maximum age or an effect on
access waits for it; otherwise it waits for an administrator. A host can
require manual recovery or manual clearance. Notices go to `IScimIncidentSink`
strictly in order per incident and are retried until the sink accepts them.
Escalations and reminders are checked in each run of the delivery worker.
