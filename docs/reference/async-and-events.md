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
Several processes with the worker enabled do not deliver twice, because a
dispatcher claims a delivery before it sends it.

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

The worker reads pending writes in acceptance order, with the transaction ID as
a tie-breaker. Each scan captures the last pending key before it starts. Writes
with a later key enter a subsequent scan. The worker revisits older, previously
unavailable operations after reaching the bound.

The configured write budget covers each execution attempt, including restoration
of the caller. Host authority implementations must honor the supplied
cancellation token. For a custom `IScimAsyncStore`, implement
`FindPendingEndAsync` and `ReadPendingWindowAsync` using the same ordering and
inclusive upper bound.

Each scan first looks for the end of the pending work, which reads no request
data, and takes a permit only when there is some. A scan that finds nothing
occupies no capacity and never shows as a `Worker` permit.

A client error (4xx) and HTTP 501 are final and become the result. HTTP 500 and
503 describe the provider and not the request, for example an occupied password
capacity. The operation then stays pending and a later scan executes it again;
until `RetryLifetime` ends, later parts of the same Bulk request wait for it.

RFC 9967 requires a completion event for each operation, so the attempts end.
Once `RetryLifetime` has passed since the acceptance, the failure of the next
attempt becomes the result. Sensitive input expires after
`SensitiveInputLifetime`; the operation then ends with HTTP 409.

An operation without a grant for its original collection is not attempted and
has no end of its own. The grant carries the signing key of the completion
event. `IScimAsyncAuthority` therefore has to answer for every accepted
operation:

| Situation | Answer of the host | Outcome |
|---|---|---|
| The identity records are unavailable for a moment | Throw, or return null from `RestoreAsync` or `ResolveAsync` | The operation stays pending and is looked at again in a later scan |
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

### Claims

The worker restores the caller and its access first. Immediately before the
execution starts, it records the time as a claim on the stored operation. The
members of a Bulk dependency component are claimed together. An operation that
cannot be executed in a scan, for example because its caller cannot be restored,
is not claimed and costs no write.

`ScimAsyncRecord.Started` is null while an operation only waits and carries the
claim while a worker executes it. For a completed operation it is the start of
the execution that produced the result. It is written with the terminal state.
An attempt that ends without a terminal state withdraws its claim, so the
operation reads as waiting again. A worker that stops inside an attempt leaves
its claim behind.

The claim is a diagnostic mark and reserves nothing. A claimed operation stays
in the pending scan of every worker and is recovered as before. Two hosts can
still attempt the same operation at the same time; only the commit of the
terminal state decides which attempt takes effect.

The claim does not name the worker or host that recorded it, and the counts
carry no tenant, source or request data. Pending results keep their HTTP 202, or
404 under `ConcealPending`, whether claimed or not. A custom `IScimAsyncStore`
implements `ClaimAsync`, `ReleaseClaimAsync` and `GetBacklogAsync` with these
meanings.

### Backlog

`IScimAsyncStore.GetBacklogAsync(activeSince)` counts the pending operations of
the store as `Waiting`, `Active` (claimed at or after `activeSince`) and `Stale`
(claimed before it). With the current time minus
`ScimOperationBudgetOptions.Write` as the argument, stale claims belong to
stopped workers: no attempt outlasts its write budget.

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
`urn:uuid:c99bd400-4e88-4fb9-846f-5e322815655f`. The profile defines these
members:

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
