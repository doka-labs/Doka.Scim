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
| A push receiver misses events; event 1104, 1105 or 1106 | [Pushed event is held](#pushed-event-is-held) |
| A Full event feed misses a change; event 1103 | [Publication is blocked](#publication-is-blocked) |
| An account no longer follows its source user | [Account link is detached](#account-link-is-detached) |
| Requests answer that the capacity is occupied after a crash; event 4018 or 4019 | [Shared capacity stays occupied](#shared-capacity-stays-occupied) |
| Searches answer HTTP 503 after a database problem; event 4010 | [Search budget is unavailable](#search-budget-is-unavailable) |
| A retry on a REST channel answers HTTP 409 after a crash | [REST request has no stored answer](#rest-request-has-no-stored-answer) |
| A file run ended early | [File run was interrupted](#file-run-was-interrupted) |
| Expired journal entries, overrides or security events remain; event 7301, 7302 or 1107 | [Retention work fails](#retention-work-fails) |
| Cursors, device entries or stored answers became unreadable | [Data Protection keys are lost](#data-protection-keys-are-lost) |

A failure that a wrong configuration causes is in
[Troubleshooting](../troubleshooting.md).

## Write outcome is unknown

**Detect.** The client received HTTP 500, or HTTP 503 with the detail
`The provisioning commit could not be confirmed.` A host that observes
`ScimTransactionEvidence` sees `Unknown`.

**Collect evidence.** Read the resource with a fresh context and compare its
version and values with the intended write.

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

**Collect evidence.** Save the counts of the backlog and the log entries. Check
the entry `asyncResults` of `ScimProviderDiagnostics.Inspect`.

**Act.**

1. Remove the cause that the log names, usually an unavailable database.
2. Start at least one host with the worker. Its next scan takes stale operations
   up like waiting ones; no manual release is needed.
3. Do this before `SensitiveInputLifetime` of
   [ScimAsyncOptions](../reference/configuration.md#scimasyncoptions) ends.
   After it, the stored input of an operation is removed even if the operation
   did not run, and the client has to send the request again.
4. Remove the cause before `RetryLifetime` ends as well. After it, the next
   failed attempt is final: the client reads HTTP 500 or 503 as the result and
   has to send the request again. For a planned outage that takes longer, raise
   the value before the worker starts.
5. If the operations belong to a caller that is gone for good, confirm the
   denial through `IScimAsyncAuthority.ConfirmExecutionDenialAsync`, as
   [Worker scans](../reference/async-and-events.md#worker-scans) describes. If a
   resource type was moved, restore its original mount. For a part of a Bulk
   request, do this before `RetryLifetime` ends: after it, the later parts run
   without this one, and it can end with HTTP 409.

**Verify.** `Stale` is zero, `Waiting` falls, and the client can read the
results.

## Target delivery is blocked

**Detect.** The log contains event 1101, or `IScimIncidentSink` received a
notice. `ReadBacklogAsync` of `EfScimDeliveryDispatcher<TContext>` reports
`Blocked` or `Unknown` messages.

**Collect evidence.** Call `InspectAsync` for the message and save its state and
reason. Read the notices of the incident with `ReadNoticesAsync`. Check in the
target application whether the change arrived.

**Act.**

1. Remove the cause in the target application or in its connection. Later
   messages of the same stream wait until the blocked one is settled.
2. With automatic recovery and an `IScimTargetRecovery`, wait for the next run
   of the worker.
3. Otherwise call `RequestRecoveryAsync` with one method: `Reconcile` compares
   and repairs the target, `Redeliver` sends the stored changes again in order,
   and `Cancel` ends the old operation once the target proves that nothing
   remains to be done.
4. If the state is `Unknown` and the target can prove the change, call
   `ReconcileAppliedAsync` instead.
5. With manual clearance, call `ApproveClearanceAsync` after the repair.

The calls return `false` when the state or the grant of the administrator does
not allow them.
[Blocked deliveries and incidents](../architecture/events-and-deliveries.md#blocked-deliveries-and-incidents)
shows the states.

**Verify.** `InspectAsync` reports the message as settled, the backlog has no
`Blocked` or `Unknown` message, and the target shows the current access.

## Pushed event is held

**Detect.** The log contains event 1104, 1105 or 1106.
`IScimPushStore.InspectAsync` reports an `ActiveLease` after its `Deadline`, or
a stopped delivery.

**Collect evidence.** Save the state that `InspectAsync` returns. Event 1106
names the error category of the receiver.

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

**Detect.** `IScimSetStore.BlocksAsync` returns blocks for the feed, or the log
contains event 1103. The write itself succeeded.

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
work.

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

## REST request has no stored answer

**Detect.** A client repeats a creation with its `Idempotency-Key` after a crash
and receives HTTP 409.

**Collect evidence.** Search the record by its key on the REST channel.

**Act.**

1. If the record exists, the creation was stored. Let the client continue with
   the record.
2. If it does not exist and the process of the first request has ended, let the
   client send the creation with a new `Idempotency-Key`. The old key stays held
   until it expires, as
   [Send idempotency keys](../guides/rest-channel.md#send-idempotency-keys)
   describes.

**Verify.** Exactly one record exists for the key of the customer.

## File run was interrupted

**Detect.** The run ended with an exception or with its process, and no complete
report exists.

**Collect evidence.** Keep the file unchanged and save the log of the run.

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

**Detect.** The log contains event 7301 for the journal, event 7302 for expired
status overrides or event 1107 for security events.
`IScimJournal.GetRetentionAsync` reports expired entries that remain.

**Collect evidence.** Save the exception of the log entry and the retention
status.

**Act.**

1. Remove the cause, usually the connection or a missing privilege.
2. Wait for the next pass of the worker. It repeats the work on its own.

**Verify.** `ExpiredEntries` falls to zero, or no further event 7301, 7302 or
1107 appears.

## Data Protection keys are lost

**Detect.** Several of these appear together: every earlier cursor answers
`invalidCursor`, device entries of the journal cannot be read, and repeated REST
requests cannot return their stored answer.

**Collect evidence.** Compare the current key ring with its backup. Save the
time of the first failure.

**Act.**

1. Stop writes, so that no new values are protected with a wrong key ring.
2. Restore the key ring that belongs to the database, and keep the new keys in
   it as well.
3. Restart every replica.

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
