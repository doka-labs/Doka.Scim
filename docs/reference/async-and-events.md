# Asynchronous requests and security events

This reference describes the modes, workers and results of asynchronous requests
and the parts of security event handling that `AddScimProvider()` registers.
[Bulk and asynchronous requests](../architecture/bulk-and-async.md) and [Events
and deliveries](../architecture/events-and-deliveries.md) explain both with
diagrams.

## Activation

`AddScimProvider()` also registers asynchronous execution and every part of
security event handling. Each capability becomes active once the host registers
the contracts it cannot run without; no further call switches it on. The host
switches it off through its options. The [feature
matrix](features.md#capabilities-reported-by-the-diagnostics) lists the
contracts, feature IDs and switches.

With asynchronous requests switched off, new requests run synchronously and
discovery publishes `asyncRequest` as `none`. The worker still completes the
operations accepted earlier, and their results stay retrievable.

With security events switched off, no change is published, `MapScimProvider`
maps no push and poll routes, and push delivery and recovery stop. Routes mapped
on their own with `MapScimSetDelivery` stay mapped and answer HTTP 404.
Retention keeps removing stored tokens.

`MapScimProvider` includes SET delivery endpoints when an
`IScimSetFeedAuthority` is registered and security events are not switched off.
It includes async result routes when an `IScimAsyncAuthority` is registered.

## Request modes

For a host with an `IScimAsyncAuthority` registered, the authorized connection's
`ScimServiceCapabilities.AsyncRequest` selects the response mode for both
individual writes and Bulk. Without an explicit binding mode,
`ScimAsyncOptions.Mode` supplies the host default. Discovery accepts the three
mode names case-insensitively and publishes their lowercase spelling.

- Under `request`, a write without an asynchronous preference completes
  synchronously.
- Under `long`, the provider can return an accepted operation once the waiting
  interval measured from HTTP reception is exhausted.
- Under `none`, writes complete synchronously even with an explicit asynchronous
  preference.

Existing accepted work retains its completion and delivery contracts. [RFC 9967
section 4](https://www.rfc-editor.org/rfc/rfc9967.html#section-4)

With a capability descriptor and no binding-specific async mode, the full
provider publishes the configured host mode under the discovery field grants. It
defaults to `request`. A connection that declares `asyncRequest: "none"`
executes a supported request synchronously even if another connection uses the
worker.

On a synchronous full provider, an authorized discovery declaration of `request`
or `long` is published as `none`. Host diagnostic 4013 identifies the
registration mismatch and the remedy.

Independently configured event delivery URIs retain their field grants.
Standalone discovery can describe implementations hosted elsewhere. [RFC 9967
section 4](https://www.rfc-editor.org/rfc/rfc9967.html#section-4).

[HTTP preferences](https://www.rfc-editor.org/rfc/rfc7240.html#section-2)

## Workers

| Worker | New work | Work accepted or stored earlier | Idle without a contract or switched off |
|---|---|---|---|
| `ScimAsyncWorker` | Only while `ScimAsyncOptions.Enabled` is true | Completes it and purges it while the `IScimAsyncAuthority` is registered, also when switched off | Without the authority: no query, event 4020 once |
| `ScimPushWorker` | Pushes while the feed authority and the push directory are registered and security events are on | - | No query, event 4020 once |
| `ScimPublicationRecoveryWorker` | Recovers while the feed authority and the correction authority are registered and security events are on | - | No query, event 4020 once |
| `ScimSetRetention` | - | Removes stored tokens while subscriptions or a feed authority are registered, also when switched off | Without both: no query and no event; tokens stored earlier are then no longer removed |
| `ScimDeliveryWorker` | Dispatches the registered delivery targets while `ScimDeliveryWorkerOptions.Enabled` is true | Delivers the deliveries recorded earlier once a process with the worker enabled runs | Switched off: no query, event 4020 once |

Before removing the subscriptions and the feed authority for good, the host lets
retention remove the stored tokens or removes them itself.

### Delivery worker in a separate process

The delivery worker that `AddScimProvider()` and `AddScimDeliveryWorker()`
register dispatches the delivery targets in every process by default; its
feature ID is `deliveryWorker`.

An installation can dispatch in a separate process, for example because only
that process may reach the target systems or holds their credentials. It then
registers `new ScimDeliveryWorkerOptions { Enabled = false }` in the other
processes. Writes there still record their deliveries; the dispatching process
calls `AddScimDeliveryWorker()` with the same delivery registrations and store.
Several processes with the worker enabled share the work, because a dispatcher
claims a delivery before it sends it. The claim decides which dispatcher may
record the outcome. It does not promise a single effect at the target. A
dispatcher can lose its claim, for example during a long pause, while its
request still runs. After the claim expires, another dispatcher sends again only
when the receiver declares `CanRepeatUnknown`; otherwise the delivery ends as
unknown. A receiver that declares it must deduplicate each operation by its
message ID, which stays the same on every repetition, and separately for each
effect it causes. Every receiver does this for itself. See [Events and
deliveries](../architecture/events-and-deliveries.md).

## Binding of accepted work

An accepted write belongs to the original tenant, source, resource type,
endpoint and base schema. Moving a type from `/Users` to `/People` while keeping
its name leaves the original command pending. The new mount cannot execute it or
read its completion. Restoring the original mount allows the worker to resume
after it rechecks the caller's current authorization. Without it the operation
stays pending and its client receives no completion event. Therefore let the
pending operations of a type finish before you move it.

The worker also binds the effective reference catalog. For example, a queued
`POST /Sites` with a member at `nested/Teams/<id>` stays pending if the Group
collection moves. The Site endpoint itself continues to serve requests. A change
before commit rolls back the write. Restoring the original catalog within
`RetryLifetime` lets the worker complete the operation once. After that time the
operation ends with HTTP 500 and commits nothing.

The binding covers all registered target collections. Changing another type's
name, endpoint or base schema can therefore also hold an outstanding request.
Reordering the same registrations preserves the binding.

If the write grant and the async authority already specify different catalogs
when the client submits the request, the provider uses the synchronous write
path. It returns the normal write result without allocating a pending job.

The catalog is stored inside the protected request envelope and uses the EF
source-key format. Every accepted command also records its collection, which the
worker compares with the current grant before it runs the write.

Accepted work also keeps the channel that accepted it. Changing the
compatibility profile of that channel ends its outstanding work with HTTP 403.
Let the pending operations of a channel finish before you change its profile.
[D-004](../decisions/D-004-select-client-conventions-per-connection.md) records
this rule.

## Worker scans

The worker reads the due writes in acceptance order, with the transaction ID as
a tie-breaker. A write is due once the time of its next attempt has come; an
accepted write is due at once. Each scan captures the last due key before it
starts. Writes with a later key enter a subsequent scan.

A write that is not due, and a part of a Bulk request that waits for an earlier
part, are left out before the scan counts its writes. They never keep a due
write from running, however many of them wait.

Once `RetryLifetime` has passed since its acceptance, a part no longer has to
wait for an earlier one without a grant. Only an attempt tells whether that is
the case, so a second scan looks for these parts. Each of the two scans attempts
at most 32 writes in a pass and continues where it stopped. Many overdue parts
that still have to wait therefore do not hold independent work up, and a backlog
of other work does not put the end of the overdue parts off.

The configured write budget covers each execution attempt, including restoration
of the caller. Host authority implementations must honor the supplied
cancellation token. For a custom `IScimAsyncStore`, implement
`FindPendingEndAsync` and `ReadPendingWindowAsync` using the same ordering,
inclusive upper bound and `ScimAsyncDueFilter`. Its `OnlyWaiting` asks for the
overdue parts of the second scan alone.

Each scan first looks for the end of the due work, which reads no request data,
and takes a permit only when there is some. A scan that finds nothing occupies
no capacity and never shows as a `Worker` permit.

### Repeated attempts

A client error (4xx) and HTTP 501 are final and become the result. HTTP 500 and
503 describe the provider and not the request, for example an occupied password
capacity. The operation then stays pending and is attempted again later; until
`RetryLifetime` ends, later parts of the same Bulk request wait for it.

The wait before the next attempt grows with each attempt. `RetryDelay` is the
first window, each further attempt doubles it, and `MaximumRetryDelay` limits
it. With the defaults the windows are 5, 10, 20, 40, 80, 160 and then 300
seconds. The worker waits a random time between half of the window and the whole
window, so that hosts and operations that failed together do not all return at
once. The next `WorkerInterval` after that time starts the attempt. A
`RetryDelay` below `WorkerInterval` therefore does not lead to more attempts
than one in each scan.

A part that only waits for an earlier one has failed at nothing. It is looked at
again within the first window each time. A part without a grant of its own waits
longer each time, also as a member of a circular reference.

A deadline that comes earlier than the drawn time moves the attempt to the
deadline, because the deadline changes what the attempt does:

- Once `RetryLifetime` has passed since the acceptance, the failure of the next
  attempt becomes the result. RFC 9967 requires a completion event for each
  operation, so the attempts have to end. An attempt after that time can still
  succeed.
- Sensitive input expires after `SensitiveInputLifetime`; the operation then
  ends with HTTP 409.

The number of attempts is not limited and not promised. It depends on the
deadline, the random waits and how long each attempt takes.

An operation without a grant for its original collection is not attempted and
has no end of its own. The worker asks the host again after the same growing
waits, also after `RetryLifetime`. The grant carries the signing key of the
completion event. `IScimAsyncAuthority` therefore has to answer for every
accepted operation:

| Situation | Answer of the host | Outcome |
|---|---|---|
| The identity records are unavailable for a moment | Throw, or return null from `RestoreAsync` or `ResolveAsync` | The operation stays pending and is looked at again after the next wait |
| The caller or its permission is gone for good | Return a grant from `ConfirmExecutionDenialAsync` | The operation ends with HTTP 403 and commits nothing |

The default implementation of `ConfirmExecutionDenialAsync` returns null, which
confirms nothing. A host that revokes access has to implement it; otherwise the
operations of a removed caller stay pending without end.

Later parts of the same Bulk request wait for a part without a grant only until
`RetryLifetime` ends. The same limit holds for a part whose grant the host fails
to answer. After that the worker counts the part as failed, because [RFC 7644
section 3.7](https://www.rfc-editor.org/rfc/rfc7644#section-3.7) requires as
many changes as possible despite partial failures:

| Other part of the Bulk request | Outcome |
|---|---|
| Does not refer to the part without a grant | Is executed |
| Refers to it through `bulkId` | HTTP 400 with `invalidValue` |
| Belongs to the same circular reference | HTTP 409 |
| Comes after the `failOnErrors` threshold, which counts the part | HTTP 424 |

The part itself stays pending. If its grant returns after a later part has
written or ended with HTTP 400 or 424, it ends with HTTP 409 and commits
nothing. It could overwrite the later changes or contradict a result that the
client has already read. If the later parts only ended with another error, for
example HTTP 403, it is executed.

The stored state of the Bulk request decides this and not the clock of a host.
Each part reads the state of the others under lock in the transaction that
commits its write. A host whose clock has not reached the end of `RetryLifetime`
therefore also ends the part with HTTP 409 when another host has already given
it up and completed a later one. The same applies when its last attempt fails
with HTTP 500 or 503 after that.

### Claims

The worker restores the caller and its access first. Immediately before the
execution starts, it claims the stored operation. The claim records the time,
counts the attempt and sets the next attempt to the end of the write budget plus
the next wait. The members of a Bulk dependency component are claimed in one
transaction, all of them or none.

The claim succeeds only while the operation is pending, due and unchanged since
the scan read it. When two hosts read the same operation, one of them claims it
and the other one skips it. An operation that cannot be executed, for example
because its caller cannot be restored, is not claimed. The worker only writes
the time of its next attempt.

`ScimAsyncRecord.Started` is null while an operation only waits and carries the
claim while a worker executes it. For a completed operation it is the start of
the execution that produced the result. It is written with the terminal state.
An attempt that ends without a terminal state withdraws its claim and sets the
time of the next attempt, so the operation reads as waiting again. Only the
attempt that holds the claim can do this or store a failure as the result.

A worker that stops inside an attempt leaves its claim behind. The operation is
due again at the time the claim has set, when no attempt can still be running.
No manual release is needed.

The claim keeps two hosts from doing the same work, but it does not protect the
result. That is the task of the terminal state: the write and its completion
commit in one transaction, and only while the operation is still pending. A slow
attempt whose time has run out can therefore still succeed. The second one then
commits nothing. If the outcome of a commit is unknown, the next attempt finds
the terminal state and does not repeat the write.

The times come from the clock of each host. A host whose clock runs ahead
attempts an operation earlier, and one that runs behind attempts it later. The
result stays correct in both cases, and two parts of a Bulk request never take
effect in reverse order.

The claim does not name the worker or host that recorded it, and the counts
carry no tenant, source or request data. Pending results keep their HTTP 202, or
404 under `ConcealPending`, whether claimed or not. A custom `IScimAsyncStore`
implements `ClaimAsync`, `ReleaseClaimAsync`, `PostponeAsync`, `FailAsync` and
`GetBacklogAsync` with these meanings. It compares the attempt number and the
due time of `ScimAsyncAttempt` with the stored ones in the same statement or
transaction that applies the change.

These waits belong to accepted asynchronous requests. The push of Security Event
Tokens, the delivery to target systems and the repetition of a database conflict
have schedules of their own.

### Backlog

`IScimAsyncStore.GetBacklogAsync(activeSince)` counts the pending operations of
the store as `Waiting`, `Active` (claimed at or after `activeSince`) and `Stale`
(claimed before it). With the current time minus
`ScimOperationBudgetOptions.Write` as the argument, a stale claim is one whose
worker is probably stopped. It is no proof. The budget only cancels the attempt,
and host code that ignores the cancellation can still run and later commit or
release its claim.

### Expired data

`IScimAsyncStore.GetRetentionAsync` counts the stored inputs, results and
evidence whose lifetime ended, with the time when the oldest of each became
due. The worker removes them in its passes. A count that does not fall to zero
after several passes shows that the cleanup fails or falls behind.

The evidence stays for `HistoryLifetime`, 90 days by default. This time starts
with the completion. Reading a result or restarting the host does not renew it.

## Completions

The worker selects completion fields using the intersection of the original read
grant, the asynchronous operation scope and the optional completion feed scope.
This also applies to optional subject identifiers. For membership attributes,
the provider intersects permitted target IDs before removing unrequested fields
from individual entries.

Write authorization and the client's original `If-Match` still use the
provisioning context.

For historical completions, `IScimAsyncAuthority.ResolveAsync` authorizes the
specific operation and subject for the requesting principal. Its
`ScimAsyncGrant.DisclosureRevision` must cover every field in the stored result,
including permission to read a referenced manager's display name. The host
changes that revision when the effective disclosure policy changes.

A completed SET preserves its signed historical bytes. The result endpoint
rechecks the caller, grant and retention deadline before evaluating HTTP
preconditions. A withdrawn grant returns 404 even when the caller supplies the
previous ETag.

Protected results record the completion feed binding or its explicit absence. If
the feed, incarnation, receiver, issuer, audience or disclosure revision
changes, retrieval of the signed original is withheld and the endpoint returns
404.

### Completion directory

`GET /AsyncResults/{txn}` of an accepted Bulk request returns an [RFC 9264
linkset](https://www.rfc-editor.org/rfc/rfc9264.html) as
`application/linkset+json` with the profile
`urn:uuid:c99bd400-4e88-4fb9-846f-5e322815655f`. The `Link` header of the
acceptance names this address, while its `Location` names the completion of
operation 0; [Asynchronous
Bulk](../architecture/bulk-and-async.md#asynchronous-bulk) shows both. The
profile defines these members:

| Member | Content |
| --- | --- |
| `anchor` | The absolute address of the directory itself |
| `item` | One link per operation whose result the caller may read; the order has no meaning |
| `href` | The absolute address of the completion |
| `type` | `application/secevent+jwt`, the media type of the completed result |
| `scim-original-index` | One string: the zero-based position of the operation in the Bulk request |
| `scim-transaction` | One string: the `txn` of this operation, which is the transaction of the request, a colon and the index |

```json
{
  "linkset": [
    {
      "anchor": "https://scim.example/scim/v2/AsyncResults/4f1c",
      "item": [
        {
          "href": "https://scim.example/scim/v2/AsyncResults/4f1c/0",
          "type": "application/secevent+jwt",
          "scim-original-index": ["0"],
          "scim-transaction": ["4f1c:0"]
        }
      ]
    }
  ]
}
```

An operation the caller may not read is missing, and the `linkset` array is
empty when none is visible. A listed completion can still be pending; its own
address then answers HTTP 202. `ScimCompletionDirectory.Read` checks the
document and returns the address of each original index.

### Diagnostic evidence

`IScimAsyncStore.EvidenceAsync` returns a `ScimAsyncEvidence` for one completed
operation, or null. It names the resource type and ID, the method, the times of
acceptance, start and completion, the status, the resource revision and a reason
code. For a Bulk operation it also names the Bulk position. It never contains
request bodies, tokens, secrets or response documents.

The store returns evidence only for the tenant, source and actor of the given
`ScimProvisioningScope`, and only for a completion after `completedAfter`. It
does not check whether the reader may see diagnostics, so the host authorizes
the caller before it passes a scope. The evidence outlives the result: the
worker removes the result after `ScimAsyncOptions.ResultLifetime` and the
evidence after `HistoryLifetime`.
