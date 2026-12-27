# Bulk and asynchronous requests

This page explains how the provider runs a Bulk request and how it accepts,
executes and answers an asynchronous request under RFC 9967.
[D-005](../decisions/D-005-run-bulk-operations-in-request-order-unless-proven-independent.md)
records the ordering rules of Bulk, and
[D-016](../decisions/D-016-admit-each-logical-operation-and-bound-the-optional-wait.md)
the admission per operation.
[D-017](../decisions/D-017-return-permitted-success-bodies-by-default.md) covers
success bodies, and
[D-018](../decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md)
the result directory of asynchronous Bulk requests.

## Bulk

A Bulk request runs each operation through the same dispatcher, grants and
store unit as a single request. Each operation commits on its own; a Bulk
request is not one transaction. Only creations that refer to each other share
one commit, and they succeed or fail together.

```mermaid
flowchart TB
    accTitle: Bulk request
    accDescr: A Bulk request is authorized and parsed, optionally accepted for asynchronous execution, and otherwise walked in request order. Cycles, parallel pairs and single operations record their results until the walk or failOnErrors ends it.
    request(["POST /Bulk"]) --> access{"Authenticated and<br/>Bulk granted?"}
    access -->|no| denied(["401, 403, 404 or 501"])
    access -->|yes| parse["Read body within the Bulk byte limit,<br/>parse operations, failOnErrors"]
    parse --> tooLarge{"Over the<br/>operation limit?"}
    tooLarge -->|yes| limit(["413"])
    tooLarge -->|no| async{"Accepted for<br/>asynchronous execution?"}
    async -->|yes| accepted(["202 with result directory"])
    async -->|no| prepare["Prepare every operation:<br/>path, type, bulkId references"]
    prepare --> cycles["Find cycles among bulkId references"]
    cycles --> walk["Walk operations in request order"]
    walk --> threshold{"Errors reached<br/>failOnErrors?"}
    threshold -->|yes| skip["Remaining operations: 424"]
    threshold -->|no| deps["Run the producers of its bulkId references first"]
    deps --> kind{"Operation kind"}
    kind -->|"part of a cycle"| cycle["Run the cycle atomically,<br/>409 when not supported"]
    kind -->|"independent pair allowed"| pair["Run two operations in parallel scopes"]
    kind -->|single| single["Dispatch one operation"]
    cycle --> result["Record status at the original index"]
    pair --> result
    single --> result
    result --> more{"More operations?"}
    more -->|yes| walk
    more -->|no| release["Reauthorize and write BulkResponse in request order"]
    skip --> release
    release --> ok(["200"])
```

- **Order.** Operations run in request order. A `bulkId` reference pulls its
  producer forward; a reference to an unknown producer, or to one that already
  failed, fails with `invalidValue`.
- **Pairs.** Two neighboring operations run in parallel only under these
  conditions: The writer proves them independent through
  `IScimBulkResourceIsolation`. The host guards its own effects through
  `IScimBulkHostIsolation`. No `failOnErrors` is set, a second admission permit
  is free, and the request is not reserved for serial execution. The EF store
  gives that proof only for mapping-free writers on SQLite, MariaDB and MySQL.
  Otherwise every operation runs alone; see [Parallel
  pairs](../reference/bulk-and-admission.md#parallel-pairs).
- **Admission.** Every operation takes its own admission permit. When none is
  free, that operation fails with its own error and the walk continues. With
  `ReserveSerialRequest` the request holds one permit from start to end instead.
  When none is free, no operation runs.
- **State.** A synchronous Bulk request keeps no state in the database beyond
  what each operation commits. Its results exist only in memory until the
  response is written.

## Asynchronous requests

`AddScimProvider` registers asynchronous processing. It accepts requests once
the host registers an `IScimAsyncAuthority`, unless `ScimAsyncOptions.Enabled`
is false. The mode decides when a request is queued: `Request` queues only when
the client sends `Prefer: respond-async`; `LongRunning` queues every suitable
request, also without that preference; `None` keeps everything synchronous. A
queued request is stored and executed by the worker, never also synchronously.
The endpoint then waits for the result. It waits up to the client's
`Prefer: wait`, capped by `MaximumWait`. For a bare `respond-async` it waits up
to `WaitWithoutPreference`, and up to `LongThreshold` in `LongRunning` without a
preference. A result that is ready within the wait is returned directly,
otherwise the answer is HTTP 202 with the result address.

```mermaid
sequenceDiagram
    accTitle: Asynchronous request
    accDescr: The endpoint stores the accepted request and waits for a limited time. The worker reads the next due item, reauthorizes the original scope, claims the item, signs the completion and commits it with the write. The client reads the result later.
    autonumber
    participant C as SCIM client
    participant E as Provisioning endpoint
    participant Au as Host async authority
    participant St as Async store
    participant W as Async worker
    participant U as Store unit

    C->>E: PATCH /Users/42 with Prefer respond-async
    E->>Au: resolve the authority for this request
    E->>St: store the accepted request (revision 0)
    E->>E: wait within the wait budget
    alt finished within the budget
        E-->>C: original status and body
    else still running
        E-->>C: 202 Accepted, Set-Txn, Location /AsyncResults/{txn}
    end
    loop every WorkerInterval
        W->>St: purge expired sensitive input
        W->>St: read the next due item
        W->>Au: restore and reauthorize the original scope
        W->>St: claim the item if it is still due and unchanged
        alt the attempt settles the item
            W->>U: execute the write
            U->>U: sign the completion SET, optionally encrypt and publish to a feed
            U->>St: commit the write and its completion in one transaction
        else HTTP 500 or 503 within RetryLifetime
            W->>St: set the time of the next attempt
        end
        W->>St: purge results after ResultLifetime, evidence after HistoryLifetime
    end
    C->>E: GET /AsyncResults/{txn}
    E-->>C: 202 while pending, 200 application/secevent+jwt when done, 410 when removed
```

- **Wait budget.** The wait starts with the reception of the request, so the
  time for the acceptance counts. An explicit `wait` preference is capped at
  `MaximumWait`. Without it, `WaitWithoutPreference` applies to
  `respond-async`, and `LongThreshold` to requests the provider queued itself.
- **Reauthorization.** The worker restores the original scope and asks the
  authority again. If access was revoked in the meantime, the stored result
  is HTTP 403 and the write does not run.
- **Failed attempts.** A 4xx or HTTP 501 is the final result. After HTTP 500 or
  503 the item stays pending and is executed again until `RetryLifetime` has
  passed since its acceptance. Then the failure of the next attempt becomes the
  result. The wait between two attempts grows from `RetryDelay` to
  `MaximumRetryDelay`, as [Repeated
  attempts](../reference/async-and-events.md#repeated-attempts) describes.
- **Several hosts.** Each host may run a worker. The claim lets one of them
  attempt an item at a time. The commit of the result is what guarantees that
  the write takes effect once.
- **Sensitive input**, such as a password in the body, is stored in a separate
  column. It is removed after `SensitiveInputLifetime` even when the item has
  not run yet.
- **Concealment.** `ConcealPending` and `ConcealRemoved` answer HTTP 404
  instead of 202 or 410, for hosts that must not reveal that a transaction
  exists.

### Asynchronous Bulk

An asynchronous Bulk request is accepted as a whole. Every operation becomes its
own stored part with its own transaction id, its original index and an execution
order that respects `bulkId` references. The answer names two addresses:

```http
HTTP/1.1 202 Accepted
Set-Txn: 4f1cc2f0a1b24c0c9b7d5e2f6a3b8c9d
Location: https://scim.example/scim/v2/AsyncResults/4f1cc2f0a1b24c0c9b7d5e2f6a3b8c9d/0
Link: <https://scim.example/scim/v2/AsyncResults/4f1cc2f0a1b24c0c9b7d5e2f6a3b8c9d>; rel="linkset"; type="application/linkset+json"
```

| Request | Answer |
| --- | --- |
| `GET` of the `Location`, `/AsyncResults/{txn}/0` | The completion of operation 0: HTTP 202 while it is pending, then HTTP 200 with its event as `application/secevent+jwt` |
| `GET` of the `Link` target, `/AsyncResults/{txn}` | The [completion directory](../reference/async-and-events.md#completion-directory): HTTP 200 with the address of each completion as `application/linkset+json`, also while operations are pending |

[RFC 9967 section
2.5.1.2](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.5.1.2) requires
one completion event per operation. It does not define an address for all of
them, so the directory is an addition of this provider.
[D-018](../decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md)
records this choice.

The worker runs a part only after the earlier parts it depends on have settled.
Parts that refer to each other in a circle are claimed and committed together. A
failed dependency gives the part `invalidValue`. Reaching `failOnErrors` gives
the remaining parts HTTP 424. A part whose caller or
collection the authority no longer grants does not hold the later parts forever.
It holds them until `RetryLifetime` has passed. Then it counts as failed for
them, as [Worker scans](../reference/async-and-events.md#worker-scans)
describes. After a later part has written, it ends with HTTP 409. The commit
checks this against the stored state, so hosts with different clocks keep the
order as well.

### States of an accepted request

```mermaid
stateDiagram-v2
    accTitle: States of an accepted request
    accDescr: An accepted request is claimed and completed, or completed with a rejection without a claim. A failed attempt returns it to the accepted state until its next attempt. Its result is removed after the result lifetime and its evidence after the history lifetime.
    [*] --> Accepted: stored with revision 0
    Accepted --> Claimed: worker claims it
    Accepted --> Completed: rejected before a claim, for example access revoked
    Accepted --> Accepted: no grant, looked at again after the wait
    Claimed --> Accepted: provider failure within RetryLifetime, or due again after a worker stopped
    Claimed --> Completed: write and completion committed, or failure stored
    Completed --> Removed: ResultLifetime elapsed, result dropped
    Removed --> Redacted: HistoryLifetime elapsed, evidence dropped
    Redacted --> [*]
```

A completed item answers its retrieval with the signed completion event. A
removed item still proves that the transaction existed, until its evidence is
redacted as well.

## Tests of the critical transitions

Each row names one test of the normal case and one of the abort case, as class
and method.

| Transition | Normal case | Abort case |
| --- | --- | --- |
| Bulk order and references | `ScimBulkJourneyTests.PostBulk_PutOnTheBulkIdOfAnEarlierCreate_ReplacesTheCreatedUser` | `ScimBulkJourneyTests.PostBulk_FailOnErrorsThreshold_StopsOnlyWhenReachable` |
| Pair of independent operations | `ScimBulkJourneyTests.PostBulk_IndependentPatchesUnderAHostLease_UpdatesBothUsersInSeparateScopes` | `ScimBulkJourneyTests.PostBulk_OneStalePatchAmongTwoLeasedPairs_Returns412AtItsIndexAndEachOtherResultAtItsOwn` |
| Circular creations | `ScimCircularBulkSpecification.CreateCycleAsync_MutualGroups_CreatesEachGroupWithTheOtherAsMember` | `ScimCircularBulkSpecification.CreateCycleAsync_RejectedCycle_LeavesNoReservationMembershipJournalEntryOrInventory` |
| Asynchronous acceptance | `ScimAsyncOperationSpecification.ExecuteAsync_PostThatPrefersAnAsynchronousAnswer_IsAcceptedAndCompletedByTheExecutor` | `ScimAsyncOperationSpecification.ExecuteAsync_PostWhoseAsynchronousGrantIsDenied_RunsNowAndLeavesNoOperation` |
| Execution by the worker | `ScimAsyncJourneyTests.Worker_CoordinatorFails_TakesNoWorkLogsTheScanAndResumesAfterRecovery` | `ScimAsyncOperationSpecification.RunPassAsync_NameTakenAfterTheAcceptance_CompletesWith409WithoutALocation` |
| Asynchronous Bulk | `ScimAsyncOperationSpecification.RunPassAsync_AcceptedBulkRequest_CompletesEachPartOfItsDirectory` | `ScimAsyncJourneyTests.PostBulk_CreateDeniedForTheActor_RejectsThePart` |
| Removal of evidence | `ScimAsyncJourneyTests.Evidence_WorkerPassAfterTheHistoryLifetime_RemovesIt` | `ScimAsyncJourneyTests.Evidence_WorkerPassBeforeTheHistoryLifetime_KeepsIt` |
