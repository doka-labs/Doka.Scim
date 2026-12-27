# Publish Security Event Tokens

> How it works: [Events and
> deliveries](../architecture/events-and-deliveries.md) shows in diagrams how a
> change becomes a publication and how push and poll deliver it.

## Bind a feed to a channel

Every feed serves one channel of its tenant. Bind it with
`channels.AddFeed(feedId, channelId)` in `AddScimChannels`; the host start fails
for a feed whose channel is unknown or that two channels of one tenant claim.
Publishing to a feed that no channel of its tenant serves fails with an
`InvalidOperationException`. A committed change reaches the feed only when the
channel may read a changed field, the same rule that advances the channel's
version ([D-056](../decisions/D-056-version-each-resource-per-channel.md)). The
event keeps only the changed paths the channel can read. It releases only the
schemas and fields that both the host's publication target and the channel
grant. A lifecycle event reaches the feed only when the channel may read the
activation.

## Publish directly

When using `ScimPublicationState.Full` directly, pass the trusted scope of
the committed change and the local scope authorized for the receiving feed.
Their tenant and source IDs must match exactly. A mismatch returns `null`
before the recipient's field grants are evaluated. The writer and feed
may use different actor IDs within that inventory.

Supply a committed after-state with the resource ID named by the change.
For PUT and PATCH the before-state must identify that same resource.
The Full builder compares resource IDs case-sensitively and returns
`null` if a required snapshot has a missing, ambiguous or different ID.

The push receiver checks the caller's feed grant before reading the body and
again before verifying and storing the token. If the feed binding or its
disclosure revision changes during the upload, the receiver returns HTTP 409
without recording a receipt. A new delivery uses the current grant. The
Doka.Scim sender classifies a 409 as blocked and retains the original for
authorized recovery.

On HTTP 400, a manual sender can catch `ScimSetRejectionException` and inspect
`ErrorCode`. For example, `invalid_audience` points to the recipient audience
binding and `invalid_key` to an unacceptable signing or encryption key. The
background worker reports the registered category in log event 1106. The sender
reads JSON errors within the configured transport size limit. Unknown codes and
malformed responses use the generic HTTP failure. All these 400 responses block
the original delivery pending authorized recovery. Peer descriptions are
excluded from exceptions and worker diagnostics. [RFC 8935 sections 2.3 and
2.4](https://www.rfc-editor.org/rfc/rfc8935.html#section-2.3)

The push worker that `AddScimProvider()` registers starts sending once the host
registers an `IScimPushFeedDirectory` next to its `IScimSetFeedAuthority` and
`ScimSetTransportOptions.Enabled` is true; `ScimProviderDiagnostics.Inspect`
reports it as `setPush`. For a manually triggered send, resolve
`ScimSetTransport` in a fresh service scope and call `SendNextAsync`. Each HTTP
attempt obtains both limits in the shared EF store before opening the
connection. A denied or misconfigured feed does not stop other feeds in the
directory. The worker rotates the first feed between scans and offers a lane to
each eligible feed before offering additional lanes.

Set `ScimSetFeedGrant.PushPolicy` on the trusted grant. The installation ID
identifies the shared capacity ledger. The receiver group ID identifies all
aliases sharing a receiver capacity. Replicas and tenants participating in one
installation must use the same physical coordination store and the same
effective capacity policy. Keep the canonical installation ID, receiver IDs and
limits stable across a rolling binary upgrade. To merge or rename capacity
groups, first stop new admissions on every worker using the old definitions,
including manual senders. Then enable admissions on the new definition with
`PreviousInstallations` and `PreviousReceiverGroups`. Retain those aliases until
every previous physical attempt has verifiably stopped. The new workers count
those attempts immediately. An older worker can only count the identities in its
own policy. Concurrently admitting work against disjoint old and new definitions
would therefore split the capacity ledger. The defaults admit four simultaneous
attempts per receiver group and 32 per installation. Each attempt has a
30-second budget, which `AttemptTimeout` sets and which covers the answer and
its check. `RetryBudget` limits the total time since the first attempt and
`MaximumAttempts` the number of attempts. A delivery that reaches one of them
stops and waits for `ResumeAsync`. An attempt that exceeds its budget or its
deadline ends `SendNextAsync` with a `TimeoutException`. Cancellation through
the caller's token still ends with an `OperationCanceledException`. The attempt
is recorded either way. Use a transport with no uncoordinated retry, redirect or
hedging middleware.

A valid acknowledgment is HTTP 202 with an empty body. For repeatable failures
the two-second regular window doubles to a five-minute cap. The jitter is
sampled once between one half and the full window. The absolute next time
equals the valid Retry-After minimum, or response/failure time when later, plus
that jitter. Policies can set the initial and maximum windows, growth factor,
lower and upper jitter fractions, `HonorRetryAfter`, attempt budget and total
time budget. A malformed Retry-After is recorded as a diagnostic and uses the
regular delay. A valid but unrepresentable wait remains held for clarification.
When the name resolution or the connection fails, no byte of the request left
the host. The attempt is then repeated like any other temporary failure. An
HTTP 502, 504 or lost reply can have an unknown receipt outcome. Repeat after
uncertainty requires the feed's actual deduplication agreement and current
`ReplayUnknownOutcome` permission. A successful HTTP acknowledgment proves
receipt of the SET. [RFC 8935 section
2.2](https://www.rfc-editor.org/rfc/rfc8935.html#section-2.2) [RFC 9110 section
10.2.3](https://www.rfc-editor.org/rfc/rfc9110.html#section-10.2.3)

The store assigns the feed order once a publication has committed, before a
push worker, a poll or an order proof reads the feed. It orders committed
publications by publication time. Publications of one process with the same
time follow the order in which the process staged them. The revisions of one
resource follow the revision order. A publisher does not wait for another
publisher of the feed. On SQL Server, an event that announces a deletion,
removes a subject from the feed or confirms an application effect can wait
briefly for another one. Ordered operations for the same subject wait for earlier
operations. `SerializeFeed` applies this rule to the entire feed. Set it only
for a receiver that needs a total order: one stopped event then holds every
later event of the feed. A change of the setting applies from the next attempt.
When SCIM adds a group member, outgoing group provisioning also waits for a
verified creation receipt for that member in this feed. Other executable
subjects can proceed. `ScimPublicationTarget.Prerequisites` adds exact SET IDs,
required resource creations or an obligation requiring external review. For
individually published signed originals, use
`ScimSetFeedGrant.ResolvePrerequisites` to qualify application-specific
dependencies. The built-in publisher can read membership references in Full
groups and holds manual PATCH/Notice membership changes with insufficient
evidence. These requirements stay in the local coordination store. An
application requiring proof of actual receiver processing must enforce that
condition through its own effect or reconciliation evidence.

Use `IScimPushStore.InspectAsync` to inspect the scoped lease, attempts,
failure time, regular window, selected jitter, receiver deadline and next time.
Its `Failure` says why an attempt ended without an answer: `NotSent`,
`Timeout`, `Canceled` or `NoAnswer`. `RecoverAsync` accepts an expired lease
only when its trusted callback independently proves the exact physical
transport stopped. An expired deadline alone cannot release capacity. A late
acknowledgment from the recorded uncertain attempt cannot release a replacement
worker's lease or restart a terminal delivery. `ResumeAsync` applies after a
proven repair to the identified original and binding. A successful repair keeps
the attempt count and existing earliest retry time. If the receiver cannot
safely deduplicate unknown outcomes, the original stays held.

A poll page applies the same order and prerequisite rules as a push lease,
without `SerializeFeed`. Later events of a subject wait until the poller
acknowledges the earlier one it can see. A group event waits for the
acknowledged creation of its new members in the same feed or for an order proof.
A required event can exist only outside the poller's sequence, for example with
an older disclosure revision or as one the poller cannot open. Such an event
does not hold the dependent event. An event the poller reports in `setErrs`
counts as an attempt and stays held with the later events of its subject. After
a proven repair, `IScimSetStore.ResumeAsync` resumes it with the repair
evidence, and the next poll hands it out again.

`ApplyOrderProofAsync` accepts scoped host evidence for external prerequisites,
preexisting resources or terminal gaps. Only identify satisfied requirements
after verifying the named evidence in the host. A terminal gap requires explicit
reconciliation before later dependent sends.

## Watch a feed

`IScimSetInspectionStore` counts and lists stored events for an operator. Its
results carry no event content. The host authorizes the operator before the
call.

| Question | Call |
| --- | --- |
| How many events does the receiver still miss, and how old is the oldest? | `ReadBacklogAsync` |
| Which events cannot be delivered now, and why? | `ListHeldAsync` |
| Are the slots of the receiver or of the installation used up? | `ReadCapacityAsync` |
| Does the cleanup keep up? | `ReadRetentionAsync` |

`ListHeldAsync` names one of three reasons. `BlockedPublication` needs a
corrected agreement, `StoppedDelivery` needs a repair, and `Predecessor` waits
for an earlier event. Pass the same `serialized` value as the push policy of
the feed; a poll feed passes `false`.

## Read a stored original or its evidence

`ScimSetFeedService.RecoverAsync` returns the signed original of one event, and
`EvidenceAsync` returns what happened to it. Both need a grant for
`ScimSetFeedOperation.Recover` and check it again before they answer. `incoming`
selects the received events instead of the published ones.

| Data | Available until |
| --- | --- |
| Published original | `RecoveryWindow` (7 days) after the first valid acknowledgment |
| Received original | `ReceiverHold` after your processing proved that it is no longer needed |
| Evidence | `HistoryLifetime` (90 days) after the event was closed |

`ReceiverHold` is zero by default, so a received original is removed with the
next cleanup after its processing. A longer hold keeps personal data for a
purpose. It therefore needs `ReceiverHoldPolicy`, which names the investigation
or recovery that requires it. An event that nobody acknowledged or processed
keeps its original.

The evidence contains the subject URI, the transaction, the times of acceptance,
acknowledgment and processing, and the number of attempts. It also contains the
last push result and whether the original is still stored. It contains no token
and no resource value.

## Name changed attributes in a Notice

A Notice may name an attribute, a qualified extension attribute, or a PATCH
value path such as `emails[type eq "work"].value`. Path text and selectors
use the receiving feed's configured limits. A peer that needs an additional
literal name such as `2faStatus` can agree that exact spelling through
`ScimSetEventPolicy.AdditionalNoticeNames`. The agreement applies to that
feed and is checked when constructing, signing, and receiving the event.

## Order group publication

A Group Full payload identifies the group through its schema and resource ID,
including when a feed uses an agreed subject URI alias. Member prerequisites
use the referenced SCIM IDs. A Create Full supplies its assigned ID in
`data.id`. A Create Notice can supply an agreed subject ID. With neither
ID, only a recognized resource collection URI identifies the created
resource for dependency tracking. An arbitrary alias has no such effect.

For a feed using a versioned service base, dependency tracking and subject
identifier disclosure use the registered resource type at that mount. For
example, `/v2/Teams/42` can identify a Group on a custom endpoint. Another
registered type can have its own `members` attribute without acquiring Group
membership dependencies. Configure the feed scope with its service base and
the resource types served there.

## Replicate a Create Full event

A receiving domain can preserve the publisher's assigned resource ID. The SCIM
subject's optional `id` and the Create Full representation's `data.id` can both
be present. Doka.Scim then checks that their values match exactly before signing
and after signature verification. For Full PUT, either ID can be absent. When
both are present the same case-sensitive comparison applies. The subject URI can
be an alias agreed with the publisher. Verify the signed SET against the feed's
issuer, audience and key. Require transaction correlation for the replication
agreement. Bind the event kind and subject URI to the expected collection and ID
in the payload. Apply the authorized fields through the receiving store's normal
writer. In a host that preserves IDs, supply the verified ID through the scoped
`ScimResourceIdAllocator` for that receiving operation and inventory. Keep its
source mapping independent of the client-supplied POST body. Record processing
and handle replay according to the receiving agreement. [RFC 9967 section
2.4.1](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.4.1)

Select a recipient-specific set of fields and identifiers under the existing
data-sharing agreement. Even the subject URI can link activity across events.
A Notice with authorized GET readback lets the source apply current field
permissions when the receiver needs values. Protect the transport with TLS
and agree on payload encryption where intermediaries must be unable to read
the SET. The operator owns the agreement, consent or terms required for the
exchange, peer authentication, key custody and access to retained originals.
[RFC 8417 section 6](https://www.rfc-editor.org/rfc/rfc8417.html#section-6)
[RFC 8935 section 6](https://www.rfc-editor.org/rfc/rfc8935.html#section-6)
[RFC 8936 section 5](https://www.rfc-editor.org/rfc/rfc8936.html#section-5)

Register custom subject collections in the feed scope before selecting
additional identifiers. For an unknown collection, manual publication
emits the SCIM subject format and URI. A supplied signed original carrying
an additional identifier for that collection receives a 403. When field
grants, recipients or purposes change, change the feed's
`DisclosureRevision` so retrieval and delivery enforce the new disclosure
boundary for stored originals.

For registered collections, field grants receive the schema ID, parent
attribute name and child path as declared in the schema. For example, an
identifier selected as `EMPLOYEE.NUMBER` requires access to both `employee`
and `employee.number` when those are the declared names. The identifier
in the signed subject retains the spelling agreed with the receiver.

## Values no event carries

No event carries the value of an attribute that is `writeOnly` or has
`returned` set to `never`, such as a password. A write that sets such a value
has no Full event. A creation leaves the value out, and a removal carries only
the path. An event names the path only where the agreement releases it. RFC
9967 has no rule for these values. Doka.Scim derives this one from the meaning
of both characteristics in [RFC 7643 section
7](https://www.rfc-editor.org/rfc/rfc7643.html#section-7) and of the password
in [section 4.1.1](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1).

A published provisioning event has no `version` member. A receiver that needs
the version of the resource reads the resource. The completion of an
asynchronous request does carry the version.

## Values the provider assigns

A client can add a group member by its `value` alone. The Full PATCH event then
also carries the `type` and `$ref` the provider supplied. When the field grant
of the recipient excludes one of them, the event omits that value. When
`AllowsChangedPath` denies one of them, no Full event is available. [RFC 9967
section 2.4](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.4)

The provider stores the default `false` when a PATCH leaves the Bluetooth
extension without `isRandom`. The Full PATCH event carries this default.

A client can send a value that equals the stored one in another spelling, such
as `ALICE` for the `userName` `alice`. If the client may not replace the value,
the provider keeps the stored spelling. The Full PATCH event then ends with a
`replace` operation that carries the stored value. For a list it carries the
whole list.

A PATCH or PUT can also make the provider assign a read-only value. Assigning
`applications` to a Device, for example, adds `$ref` and
`deviceControlEnterpriseEndpoint`. No Full event is available for such a
change. [D-048](../decisions/D-048-publish-full-events-as-processed-and-signal-lifecycle-only-from-confirmed-effects.md)
gives the reason. A `FullWithNoticeFallback` feed receives a Notice, and a
Full-only feed blocks the publication. With `RequireRepresentableBeforeCommit`
the write fails with status 409. Later changes that assign no read-only value
have a Full event again.

## Check a Full-only agreement

A feed with `ScimPublicationMode.Full` blocks when a client changes an attribute
that its agreement withholds. Check the agreement when you set up the feed, and
again after each change of its grants, its channel or its agreement:

```csharp
var result = ScimProviderDiagnostics.InspectPublication(app.Services, target, ScimIdentityResourceTypes.User);
if (result.State != ScimFeatureState.Active)
{
    app.Logger.LogWarning("{Feature}: {Reason} {Remedy}", result.Feature, result.Reason, result.Remedy);
}
```

`target` is the `ScimPublicationTarget` your `IScimPublicationSubscriptions`
returns. The reason lists every attribute whose change the feed cannot
represent. This includes a password the channel may read, because no event
carries it. Attributes the channel of the feed cannot read do not exist for the
feed and are not listed. The check covers released attributes only. A change
that makes the provider assign a read-only value can still block the feed, see
[Values the provider assigns](#values-the-provider-assigns).

## Reconcile group membership

A Full PATCH event carries a value selector on a multi-valued attribute of
simple values, such as `tags[value eq "old"]`, as the client sent it. The
publisher checks the event by replay against the recipient's view. A
Full-only subscription that cannot represent the change follows its
configured handling for unavailable Full payloads.

For a large group, send the known membership changes in one SCIM PATCH. A Notice
feed can signal the affected attribute paths. A receiver that needs only current
membership can collect the subject URIs from verified Notices. At its next
reconciliation it performs one authorized SCIM GET per distinct group. The
response reflects the caller's current permissions and the group's state at read
time. Use this approach when the application can skip intermediate membership
states. The same readback works after a PUT Notice. [RFC 9967 section
5](https://www.rfc-editor.org/rfc/rfc9967.html#section-5)

## Expose the feed endpoints

Each feed has two endpoints below the SCIM base path. `MapScimProvider` maps
them once an `IScimSetFeedAuthority` is registered and security events are not
switched off; `MapScimSetDelivery` maps them alone.

| Endpoint | Role of the provider | Request |
| --- | --- | --- |
| `POST /Events/{feedId}/Push` | Receives a SET that a peer transmits ([RFC 8935](https://www.rfc-editor.org/rfc/rfc8935.html)) | `application/secevent+jwt` |
| `POST /Events/{feedId}/Poll` | Hands out and acknowledges the SETs this provider publishes ([RFC 8936](https://www.rfc-editor.org/rfc/rfc8936.html)) | `application/json` |

Both RFCs leave the endpoint address to the two parties. The names are chosen
from the view of the peer, which pushes to or polls from the provider. Fixed
path segments match without regard to letter case. `feedId` selects the feed
and with it the tenant, the source and the authorization.

Responses that do not depend on the SET:

| Condition | Response |
| --- | --- |
| The feed service is missing, the transport is not qualified, or the feed is unavailable to the caller | 404 with a SCIM error. The text is the same in all three cases, so it does not reveal whether the feed exists. |
| The caller is not authenticated | 401 with the challenge of the host's authentication scheme and a SCIM error |
| A method other than POST | 405 with `Allow: POST, OPTIONS` and a SCIM error; OPTIONS returns 204 |
| Another content type or content coding | 415 with the expected values in `Accept` or `Accept-Encoding` and a SCIM error that names them |
| A poll request that is not valid | 400 with a SCIM error that names the reason. RFC 8936 section 2.5.1 leaves the body open. |
| A SET that the current disclosure of the feed no longer permits | 403 with a SCIM error |
| A temporary failure of the provider | 503 with a SCIM error |

A SET that cannot be parsed, validated or authenticated returns 400 with
`application/json`, `Content-Language` and the members `err` and `description`
from RFC 8935 section 2.3. The code `authentication_failed` reports that the
transmitter could not be authenticated through the SET. A caller that fails the
HTTP authentication of the host receives 401 instead: RFC 8935 section 3 refers
to the standard HTTP authentication schemes. A transmitter can renew its
credentials on 401, whereas 400 marks the SET itself as rejected.

A received SET has no maximum age. The provider requires a numeric `iat` but
does not compare it with the clock, because a transmitter may deliver an event
late. Only `exp` and `nbf` limit the time in which a SET is valid;
[ScimSetEventPolicy](../reference/configuration.md#scimseteventpolicy) sets the
tolerated clock difference.

A poll request without `maxEvents` sets no limit of its own. The provider then
fills the page up to `MaximumBytes` and sets `moreAvailable` while further
events remain.

## Agree on duplicates and order

A receiver has to expect two things:

- **Duplicates.** The provider repeats an event when an acknowledgment is lost.
  The repeated token has the same `jti`. A receiver stores the `jti` with its
  effect and acknowledges a known one again.
- **A missing predecessor.** The provider holds later events of a subject until
  the earlier one is acknowledged. After an operator ended an event or applied
  an order proof, the receiver gets the later event without the earlier one.
  That event is still a valid SET. The receiver stores it durably, acknowledges
  it, and then reads the resource to reconcile its state.

The answer to the transmitter covers only the receipt of the token:

| Case | Push | Poll |
| --- | --- | --- |
| The SET is valid and stored durably | 202 with an empty body | `jti` in `ack` |
| The SET is valid, but an earlier event is missing | 202 with an empty body | `jti` in `ack`; reconcile separately |
| The SET cannot be parsed, validated or authenticated | 400 with `err` and `description` | `jti` in `setErrs` with `err` and `description` |

`setErrs` must not report a missing predecessor or another failure of the
application: [RFC 8936 section
2](https://www.rfc-editor.org/rfc/rfc8936.html#section-2) limits it to errors
from parsing and validating the SET. An acknowledgment does not state that the
application applied the event. [RFC 8935 section
2.2](https://www.rfc-editor.org/rfc/rfc8935.html#section-2.2) requires the empty
202 answer.

`txn` ties the events of one change together. The provider always sends it. A
received `asyncresp` event always needs it ([RFC 9967 section
2.5.1.3](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.5.1.3)). For
other events [RFC 8417 section
2.2](https://www.rfc-editor.org/rfc/rfc8417.html#section-2.2) leaves it
optional. Set `ScimSetEventPolicy.RequiresTransaction` for a feed that serves
coordinated provisioning or replication, because [RFC 9967 section
2.2](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.2) requires it
there.

## Announce feed membership

When an existing user becomes relevant to a recipient, the host can publish
`ScimSecurityEvents.Transition(ScimEventUris.FeedAdd)` through the authorized
`ScimSetFeedService.PublishAsync` binding. Supply the SCIM subject URI and the
transaction for the membership change. Publish `ScimEventUris.FeedRemove` when
that resource leaves the recipient's feed. A receiver maintaining a subscription
index updates that index. Device or account deactivation requires its own
evidence. [RFC 9967 section
2.3](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.3)

## Publish committed lifecycle effects

When a recipient agreement defines activation by the committed SCIM `active`
value, set `CoupleActive: true` on that recipient's `ScimPublicationTarget` for
the applicable resource types. Assigning a new Boolean value can then produce a
signed activation or deactivation alongside the ordinary resource event.
Removing the attribute produces only the ordinary resource event in this mode. A
confirmed application effect supplied on the same target takes precedence. [RFC
9967 lifecycle
semantics](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.4.5)

For a shared database transaction, a mapping can provide
`ScimPublicationTarget.ConfirmedLifecycle` after staging the agreed application
effect. Bind the agreement to the actual recipient, application, source link and
meaning. Supply the immutable target transition revision on retries. Its
receipt, the domain changes and the SET commit together. Reusing the revision
with the opposite status aborts the transaction. An independent application
records its account transition and historical signal in its own transaction. Its
outbox keeps the original signal until the publisher confirms durable
acceptance.

Bind `ScimSetFeedGrant.ReadConfirmedEffect` to the authenticated grant. Look up
the committed historical signal in the target application and verify the current
permission to disclose it to this feed incarnation and recipient. Include the
exact tenant, source, application, link, SCIM subject URI, mapped operation and
applied status. Include the application effect revision and timestamp and the
resource/link/mapping revisions. Add a contiguous sequence starting at one for
this feed's application/link/subject. Capture each authorized transition before
a later one changes the account. Preserve the stable signal and per-stream
sequence across restarts. A new subscription or a change to the authorized
population needs an explicitly reconciled starting point.

The target dispatcher calls `await
feedService.PublishConfirmedLifecycleAsync(principal, feedId, signalId,
cancellationToken)` in a fresh service scope. Persist the returned SET
identifier in the application's acknowledgment transaction. Retry an uncertain
outcome with the original signal. A missing grant or unconfirmed effect is
rejected. A sequence gap waits for its predecessor; reusing a signal with
changed evidence fails. The publisher commits its acceptance and protected
original in the same store transaction. Replays return the original identifier
even after the delivery and historical token expire. The receipt is correctness
state; retaining or restoring it with the feed prevents replay following
disaster recovery. Only the application effect time, subject and transaction
correlation enter the signed lifecycle SET; source-link and mapping metadata
stay inside the integration. A successful transport acknowledgment proves
receipt by the receiver. [SCIM lifecycle
semantics](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.4.5) [SET
claims](https://www.rfc-editor.org/rfc/rfc8417.html#section-2.2)
