# Deployment and recovery

## Before deployment

- A backup of the database exists, together with the Data Protection keys that
  belong to it. A restore of both has been tested.
- The migration was generated with the database adapter and the prefix of the
  target and has been applied. A compiled EF model was generated again.
- The database role has the privileges that the
  [database adapter guide](../guides/database-adapters.md) names. On SQL Server,
  the compatibility level is inside the matrix.
- Every replica reads the same persisted Data Protection keys and uses the same
  application name.
- Every replica has the same admission limits, search budgets and
  `PolicyRevision`.
- The endpoints are reachable only over TLS, or a proxy check is registered.
- `ScimProviderDiagnostics.Inspect(app.Services)` reports no feature that you
  need as idle.
- The recovery contracts of the features in use are registered:
  `IScimTargetRecovery` and `IScimIncidentSink` for target deliveries,
  `IScimPublicationCorrectionAuthority` for Full event feeds.
- The log, the traces and the metrics of the store are collected.

[Operating states](../reference/telemetry.md#operating-states) separates the
checks of store, schema and delivery for monitoring.

## Update the packages

An update can change the tables of the store. The store compares its EF model
with the adapter and the prefix, but not with the tables in the database. Apply
the migration before the first instance with the new packages starts.

1. Back up the database and the Data Protection keys.
2. Update all Doka packages to the same version and build the host.
3. Run `dotnet ef migrations has-pending-model-changes`. If it reports a change,
   scaffold a migration with `dotnet ef migrations add`.
   Give the [new required
   columns](../guides/database-adapters.md#fill-the-new-required-columns) their
   values and [assign stored voucher
   transfers](../guides/database-adapters.md#assign-stored-voucher-transfers-to-their-route).
4. Generate the SQL of the migration and read it. It must not drop a SCIM table.
   - On SQL Server, PostgreSQL, MariaDB and MySQL, use
     `dotnet ef migrations script --idempotent`.
   - On SQLite, EF Core generates no idempotent script. Read the last applied
     migration from the target database with `dotnet ef migrations list`, and
     generate the script from it with
     `dotnet ef migrations script <last applied migration>`. Read the applied
     migration again right before you run the script. If it differs, generate
     the script again. [EF Core: SQLite
     limitations](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/limitations#idempotent-script-limitations)
5. If the host uses a compiled EF model, generate it again.
6. Try the migration on a restored copy of the database.
7. Stop all instances of the old version, apply the migration and start the new
   version. Do not run both versions against the same database, not even for a
   rolling update. An old worker ignores the time of the next attempt and the
   claims of accepted asynchronous requests. Requests accepted before the update
   stay pending and are due at once.

To go back, restore the backup and start the previous version. A change that was
accepted after the backup is lost with this step.

## Incident evidence

Before any change, save:

- the time, the affected tenant, source and channel, and the correlation ID;
- the status and the detail of the failed answers, without request bodies;
- the log entries of the provider with their event IDs;
- the package versions, the database version and the last deployment;
- the state that the inspection call of the matching case returns;
- a database backup, if a step below changes stored state.

Resource data, tokens and passwords do not belong in an incident record.

## Routing table

| Symptom | Case |
| --- | --- |
| A write answered HTTP 500, or 503 with `The provisioning commit could not be confirmed.` | [Write outcome is unknown](#write-outcome-is-unknown) |
| Accepted asynchronous requests get no result; event 1 or 2 | [Asynchronous operations wait](#asynchronous-operations-wait) |
| An application misses changes; event 1101 | [Target delivery is blocked](#target-delivery-is-blocked) |
| No target receives changes, or a message stays claimed; event 1102 | [Target delivery cycle fails](#target-delivery-cycle-fails) |
| Operators get no notice of a blocked delivery; event 1120 | [Target delivery is blocked](#target-delivery-is-blocked) |
| Finished delivery records remain; event 1121 | [Retention work fails](#retention-work-fails) |
| A push receiver misses events; event 1104, 1105 or 1106 | [Pushed event is held](#pushed-event-is-held) |
| A Full event feed misses a change; event 1109 | [Publication is blocked](#publication-is-blocked) |
| An account no longer follows its source user | [Account link is detached](#account-link-is-detached) |
| Requests answer that the capacity is occupied after a crash; event 4018 or 4019 | [Shared capacity stays occupied](#shared-capacity-stays-occupied) |
| Searches answer HTTP 503 after a database problem; event 4010 | [Search budget is unavailable](#search-budget-is-unavailable) |
| A retry on a REST channel answers HTTP 409; event 4032, 4033 or 4034 | [REST request has no receipt](#rest-request-has-no-receipt) |
| A file run ended early | [File run was interrupted](#file-run-was-interrupted) |
| Expired journal entries, overrides, account data or security events remain; event 7301, 7302 or 1107 | [Retention work fails](#retention-work-fails) |
| Cursors or device entries became unreadable | [Data Protection keys are lost](#data-protection-keys-are-lost) |

A failure that a wrong configuration causes is in
[Troubleshooting](../troubleshooting.md).

## Write outcome is unknown

**Detect.** The client received HTTP 500, or HTTP 503 with the detail
`The provisioning commit could not be confirmed.` A host that observes
`ScimTransactionEvidence` sees `Unknown`.

**Collect evidence.** Read the resource with a fresh context and compare its
version and values with the intended write. The detail of an HTTP 500 names a
correlation ID; search the log for it as `CorrelationId` of event ID 1601 or
1604.

**Act.**

1. If the write is stored, stop here.
2. If it is not stored, let the client repeat the request. For a conditional
   write, it sends the original `If-Match`, as
   [Unconfirmed writes](../reference/errors.md#unconfirmed-writes)
   describes.
3. For a Bulk request, check each operation. Each one commits on its own.

**Verify.** The resource has the intended values, and a further conditional
write with its current version succeeds.

## Asynchronous operations wait

**Detect.** `IScimAsyncStore.GetBacklogAsync` reports `Stale` operations, or
`Waiting` grows. The log category
`Doka.AspNetCore.Scim.Async.ScimAsyncWorker` contains event 1 or 2.

**Collect evidence.** Save the counts of the backlog and the log entries. Events
1 and 2 carry a fixed text without the exception, because an exception can
contain protected data. Event 1 says that a scan failed, event 2 that one
operation reached no stored result. Find the cause with these checks:

- Database: open a connection with the SCIM context, as the check of the store
  in [Operating states](../reference/telemetry.md#operating-states) does, and
  read the log of the database for the time of the event.
- Schema: compare the applied migrations with those of the running version.
- Registration: read the entry `asyncResults` of
  `ScimProviderDiagnostics.Inspect`.
- Backlog: read `GetBacklogAsync` twice, some minutes apart. If `Waiting` falls,
  the worker runs again.

**Act.**

1. Remove the cause that these checks show.
2. Start at least one host with the worker. No manual release is needed. A stale
   operation is due again when the write budget and the wait of its claim have
   passed. Other operations return at the time of their next attempt. With the
   defaults, the wait is at most five minutes; `MaximumRetryDelay` limits it.
3. Do this before `SensitiveInputLifetime` of
   [ScimAsyncOptions](../reference/configuration.md#scimasyncoptions) ends.
   After it, the stored input of an operation is removed even if the operation
   did not run. The client has to send the request again.
4. Remove the cause before `RetryLifetime` ends as well. After it, the next
   failed attempt is final: the client reads HTTP 500 or 503 as the result and
   has to send the request again. For a planned outage that takes longer, raise
   the value before the worker starts.
5. If the operations belong to a caller that is gone for good, confirm the
   denial through `IScimAsyncAuthority.ConfirmExecutionDenialAsync`, as [Worker
   scans](../reference/async-and-events.md#worker-scans) describes. If a
   resource type was moved, restore its original mount. For a part of a Bulk
   request, do this before `RetryLifetime` ends. After it, the later parts run
   without this one, and it can end with HTTP 409.

**Verify.** `Stale` is zero, `Waiting` falls, and the client can read the
results.

## Target delivery is blocked

**Detect.** The log contains event 1101 with the message, its operation, the
target and the mapping, or `IScimIncidentSink` received a notice with the same
identifiers. `ReadBacklogAsync` of `EfScimDeliveryDispatcher<TContext>` reports
`Blocked` or `Unknown` messages. Event 1120 reports a notice that the sink did
not accept.

**Collect evidence.** Call `InspectAsync` for the message and save its state,
its reason and its `Transitions`. `InspectStreamAsync` returns the last sequence
and revision that the target confirmed for the object, also after its messages
were cleaned. Read the notices of the incident with `ReadNoticesAsync`; each one
shows its attempts and its next attempt. Check in the target application whether
the change arrived.

**Act.**

1. Remove the cause in the target application or in its connection. Later
   messages of the same stream wait until the blocked one is settled.
2. With automatic recovery and an `IScimTargetRecovery`, wait for the next run
   of the worker.
3. Otherwise call `RequestRecoveryAsync` with one method: `Reconcile` compares
   and repairs the target. `Redeliver` sends the stored changes again in order.
   `Cancel` ends the old operation once the target proves that nothing remains
   to be done. `Redeliver` needs the stored payload. If a repair has already
   retired the message and its payload is gone, the call returns `false`; use
   `Reconcile`.
4. If the state is `Unknown` and the target can prove the change, call
   `ReconcileAppliedAsync` instead.
5. With manual clearance, call `ApproveClearanceAsync` after the repair.
6. After event 1120, restore the incident sink. The worker repeats the notice on
   its own. The delivery and its recovery do not wait for the sink.

In code, resolve the dispatcher from a scope of the host:

```csharp
var status = await dispatcher.InspectAsync(administrator, messageId, authority, cancellationToken);
if (status is { State: "Blocked", IncidentId: { } incidentId })
{
    var notices = await dispatcher.ReadNoticesAsync(administrator, incidentId, authority, cancellationToken);
    var accepted = await dispatcher.RequestRecoveryAsync(
        administrator, messageId, ScimRepairMethod.Reconcile, cancellationToken);
}
```

`administrator` is the `ScimProvisioningScope` of the operator and `authority`
the host's `IScimTargetAdministration`, which grants the inspection.

The calls return `false` when the state or the grant of the administrator does
not allow them.
[Blocked deliveries and incidents](../architecture/events-and-deliveries.md#blocked-deliveries-and-incidents)
shows the states.

**Verify.** `InspectAsync` reports the message as settled, the backlog has no
`Blocked` or `Unknown` message, and the target shows the current access.

## Target delivery cycle fails

**Detect.** The log contains event 1102, or a message stays `Claimed` after its
lease has ended. `ReadBacklogAsync` shows a growing age of the oldest message.

**Collect evidence.** Save the log entry. It names the message, the operation,
the target and the mapping, but no exception, because an exception can contain
protected data. Without a target and a mapping, the worker could not create its
dispatcher. Without a message, it failed before it claimed one. Find the cause
with these checks:

- Registration: resolve `EfScimDeliveryDispatcher<TContext>` from a scope of the
  host. A missing service of the host throws here.
- Database: open a connection with the SCIM context, and read the log of the
  database for the time of the event.
- Backlog: read `ReadBacklogAsync` twice, some minutes apart. If the oldest
  message gets younger, the worker runs again.
- Message: call `InspectAsync` for a message that stays `Claimed`.

**Act.**

1. Remove the cause that these checks show.
2. Keep one worker of the current `PolicyRevision` running. It ends an expired
   lease in its next pass. If the receiver declares a repetition as safe, the
   worker sends the message again. Otherwise the message becomes `Unknown`.
3. Settle an `Unknown` message as
   [Target delivery is blocked](#target-delivery-is-blocked) describes.

**Verify.** Event 1102 does not appear again, no message stays `Claimed` after
its lease, and the age of the oldest message falls.

## Pushed event is held

**Detect.** The log contains event 1104, 1105 or 1106.
`IScimSetInspectionStore.ReadBacklogAsync` reports `Stopped` or `Held` events,
or an `OldestAge` that grows. `ReadCapacityAsync` reports expired slots.

**Collect evidence.** Events 1104 and 1106 name the feed. `ListHeldAsync` lists
its held events with their reason. Save the state that
`IScimPushStore.InspectAsync` returns for each of them. Its `Failure` says why
an attempt ended without an answer, and event 1106 names the error category of
the receiver. [Read a stored original or its
evidence](../guides/set-push.md#read-a-stored-original-or-its-evidence)
describes how to read the history of one event.

**Act.**

1. If a lease outlived its deadline, make sure that the process that sent the
   event has ended. Then call `RecoverAsync` with a proof of this. A passed
   deadline alone is no proof, and until the call the lease occupies capacity of
   the receiver.
2. If the receiver rejected the event, correct the cause that the category
   names, for example the audience or a key. Then call
   `IScimPushStore.ResumeAsync`.
3. If the event waits for an earlier one that exists only outside the feed, call
   `ApplyOrderProofAsync` with the evidence.
4. If a polling receiver reported the error, call `IScimSetStore.ResumeAsync`
   after the correction.

[Publish directly](../guides/set-push.md#publish-directly) describes the
contracts and the repetition after an unknown outcome.

**Verify.** `InspectAsync` shows no expired lease, and the receiver confirms the
event and the later events of the same resource.

## Publication is blocked

**Detect.** The log contains the warning 1109, which names the feed and the
reason, or `IScimSetStore.BlocksAsync` returns blocks for the feed. The write
itself succeeded.

Event 1108 names a feed whose automatic release failed. The other feeds are
still released, and the next run tries the feed again. Event 1103 says that the
run could not read the feeds of the host.

**Collect evidence.** Save the blocks with their reason, resource and agreement.

**Act.**

1. Correct the agreement of the feed so that it can represent the change.
2. Let the registered `IScimPublicationCorrectionAuthority` approve the
   correction. The recovery worker then releases the blocks.
3. For a release by an administrator, call `ScimPublicationRecovery.ResumeAsync`
   with `manual: true`. It returns the number of released blocks.

**Verify.** `BlocksAsync` returns no block for the feed, and the receiver gets
the held events in order.

## Account link is detached

**Detect.** `ScimAccountAdministration<TContext>.InspectAsync` shows the link of
the source user as detached, or `PendingGenerationAsync` lists accounts of an
earlier mapping generation.

**Collect evidence.** Save the state of the link and its revision. Find out who
detached it and why.

**Act.**

1. Confirm with the owner of the account that the source may maintain it again.
2. Preview, accept and advance the decision with
   `EfScimManagementRecovery<TContext>`, as
   [Resume a detached link or a mapping generation](../guides/administrative-recovery.md) shows.
3. After a crash, call `AdvanceAsync` again with the same operation ID and
   target. An accepted decision survives a restart.

**Verify.** `ReadAsync` reports the target as `Confirmed`, and the account has
the expected values and rights.

## Shared capacity stays occupied

**Detect.** The host uses `AddScimSharedAdmission<TContext>()`, requests answer
HTTP 503, and the log contains event 4018 or 4019. `GetSnapshotAsync` of
`EfScimAdmissionCoordinator<TContext>` shows occupied permits without matching
work. Its `Unreturned` counts those whose work ended on the reading host, and
the counter `doka.scim.admission.unreturned` rises.

**Collect evidence.** Save the list of `GetOutstandingAsync` with the ID, the
owner and the time of each permit.

**Act.**

1. If event 4019 appears alone, restore the connection to the coordination
   database. No permit has to be recovered.
2. For each old permit, prove that its process has ended and that its database
   transaction is committed or rolled back.
3. Call `RecoverAsync` with the ID and a callback that checks this proof. Never
   release a permit only because it is old.

Without shared admission, the permits live in the process and end with it.

**Verify.** `GetOutstandingAsync` lists only permits of running work, and
requests succeed.

## Search budget is unavailable

**Detect.** Searches answer HTTP 503, and the detail names the search rate
coordinator or the budget. Event 4010 reports that a configured emergency budget
is in use.

**Collect evidence.** Check whether the coordination database is reachable and
whether the migration with its seed row has been applied.

**Act.**

1. Restore the connection to the database.
2. If rows are missing, restore the ledger together with the database and apply
   the migration.
   [Coordination failure](../guides/search-rate.md#handle-coordination-failures-and-delegate-enforcement)
   explains why an old copy must not be restored alone.

**Verify.** Searches succeed. After an emergency, the log contains event 4011.

## REST request has no receipt

**Detect.** A client repeats a write with its `Idempotency-Key` and receives
HTTP 409 with the code `idempotency-key-outstanding`. One of these states causes
it:

- The first request still runs.
- Its process ended before it answered.
- Its answer is known, but its receipt could not be stored (event 4032) or its
  key could not be released (event 4033).

The events carry the correlation ID of the first request and the type of the
failure.

Event 4034 names a request that ran longer than its key was valid. Another
request may have used the same key meanwhile. The event does not report the
expiry of a key, so its absence proves nothing.

None of these states says whether the first write was stored. A refused request
can leave its key held as well.

**Collect evidence.** Read the record by its key on the REST channel and save
its `ETag`. With access to the
[change journal](../reference/change-journal.md), read the entries of the
resource since the first request. They show the committed changes, the actor and
the time.

**Act.**

1. Stop the repetition. Do not let a client send the write again on its own,
   neither with a new `Idempotency-Key` nor with the old one after it expired.
   Either makes it a new write, which can overwrite a later change.
2. Find out from the entries and from the client whether the first write took
   effect and whether the record changed afterwards. A record with the intended
   values proves neither, because another write can have set them.
3. If the owner of the record decides that the write is still needed, read the
   record again and compare it. Then send the write with a new `Idempotency-Key`
   and the `ETag` of that answer in `If-Match`. The condition protects only
   against changes after this read. On HTTP 412, continue at step 2.
4. Before you repeat a DELETE, compare the SCIM `id` of the record with the
   entries. The customer may have given the key to another record since, and the
   DELETE would remove that one. If the first DELETE took effect, nothing is left
   to do.
5. If the record does not exist, do not turn a PATCH or a DELETE into a
   creation. Only if a creation is intended, send a PUT with
   `If-None-Match: *`, which receives HTTP 412 when the record exists by then,
   or a POST, which receives HTTP 409.

The old key stays held until it expires, as [Send idempotency
keys](../guides/rest-channel.md#send-idempotency-keys) describes.

**Verify.** Exactly one record exists for the key of the customer. It has the
values its owner confirmed, and no later change is lost.

## File run was interrupted

**Detect.** The run ended with an exception or with its process, and no complete
report exists.

**Collect evidence.** Keep the file unchanged and save the log of the run.
The journal entries with the run id name the records that were written. See
[Trace a write to its file record](../guides/file-channel.md#trace-a-write-to-its-file-record).

**Act.**

1. Remove the cause, for example an unavailable database.
2. Run the same file again. Records written before the interruption stay
   stored, and the new run reports them as unchanged.

If the report says that the run was blocked, nothing was written.
[Limit removals with safeguards](../guides/file-channel.md#limit-removals-with-safeguards) describes how to decide about
it.

**Verify.** The [Read the report](../guides/file-channel.md#read-the-report) of the new run is
complete and lists no unexpected failure.

## Retention work fails

**Detect.** The log contains event 7301 for the journal, or event 7302 for
expired status overrides and retained account data. It contains event 1107 for
security events or event 1121 for target deliveries. These calls count what is
due and still stored: `IScimJournal.GetRetentionAsync` for the journal,
`IScimSetInspectionStore.ReadRetentionAsync` for security events,
`IScimAsyncStore.GetRetentionAsync` for asynchronous operations and
`ReadCleanupBacklogAsync` for target deliveries.

**Collect evidence.** Save the log entry and the retention status. Events 7301
and 7302 carry no exception text, because it can contain protected data; use the
database log and the connection check instead.

**Act.**

1. Remove the cause, usually the connection or a missing privilege.
2. Wait for the next pass of the worker. It repeats the work on its own.

**Verify.** The counts of these calls fall to zero within a few passes, and no
further event 7301, 7302, 1107 or 1121 appears.

## Data Protection keys are lost

**Detect.** Several of these appear together: every earlier cursor answers
`invalidCursor`, and device entries of the journal cannot be read.

**Collect evidence.** Compare the current key ring with its backup. Save the
time of the first failure.

**Act.**

1. Stop writes, so that no new values are protected with a wrong key ring.
2. Restore the key ring that belongs to the database, and keep the new keys in
   it as well.
3. Restart every replica.

4. If writes of devices or of clients with mirrored members still answer HTTP
   503, restore the rows of `ScimIndexKeyEnvelopes` from the same backup.

Without the old keys, the values protected with them stay unreadable.
[Record the evidence for device entries](../guides/protect-stored-data.md#record-the-evidence-for-device-entries)
describes how to back the keys up.

**Verify.** A journal entry of a device from before the incident can be read, and
a cursor of one replica works on another.

## Resume criteria

Resume ordinary traffic only when:

- the verification of the matching case has succeeded;
- no delivery, push or publication of the affected tenant is held without a
  known reason;
- reads and conditional writes succeed on every replica;
- the log shows no new event of the incident;
- the cause is understood, or it has been reported as
  [SUPPORT.md](../../SUPPORT.md) describes. A suspected vulnerability goes
  through [SECURITY.md](../../SECURITY.md).
