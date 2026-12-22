# Architecture

This page explains how the parts of Doka.Scim fit together and what happens
inside the provider when a SCIM request arrives. The RFCs describe the
protocol; this page describes the implementation: which package does what,
which decisions the host makes, in which order a write is checked, locked,
stored and answered, and which background services continue the work after
the response. SCIM over HTTP, the REST channel and file channels are adapters
of one pipeline in `Doka.Scim.Protocol`, so every channel passes the same field
rights, ranks, versions, validation, preconditions and events
([D-057](decisions/D-057-run-every-channel-through-one-scim-pipeline-without-http.md)). Topic pages go deeper:

- [Search and pagination](architecture/search-and-pagination.md)
- [Bulk and asynchronous requests](architecture/bulk-and-async.md)
- [Events and deliveries](architecture/events-and-deliveries.md)
- [Accounts, imports and file channels](architecture/accounts-and-file-channels.md)
- [Device and EndpointApp services](architecture/device-services.md)

The reasons behind the design are recorded in the
[architecture decisions](decisions/README.md).

## Packages

```mermaid
flowchart LR
    accTitle: Shipped packages
    accDescr: Each shipped package and the packages it depends on directly. The protocol builds on the core, the ASP.NET Core endpoints on the protocol, the store on the protocol and the membership graph, and the engine adapters on the store, the graph and the EF Core provider of their engine.
    core["Doka.Scim<br/>schemas and resource descriptors"]
    protocol["Doka.Scim.Protocol<br/>parsing, validation, Bulk planning, SET codec"]
    http["Doka.AspNetCore.Scim<br/>endpoints, admission, async, push and poll"]
    testing["Doka.Scim.Testing<br/>loopback test host"]
    store["Doka.EntityFrameworkCore.Scim<br/>store, journal, accounts, deliveries"]
    adapters["Engine adapters<br/>MySql, PostgreSql, Sqlite, SqlServer"]
    graphlib["Doka.EntityFrameworkCore.Graph<br/>membership graph"]
    efcore["EF Core provider<br/>of each engine"]

    protocol --> core
    http --> protocol
    testing --> http
    store --> protocol
    store --> graphlib
    adapters --> store
    adapters --> graphlib
    adapters --> efcore
```

The HTTP package does not reference the EF store. It works against
`IScimResourceService` and the other store contracts of the protocol package;
`AddScimResourceStore<TContext>()` registers the EF store as their
implementation. A host can therefore run the HTTP provider on its own store, or
use the EF store without HTTP, as described in
[Apply SCIM operations without the HTTP provider](guides/without-http-provider.md).

## Host and provider

The provider is a library inside the host application. It never decides who a
caller is or what the caller may see; it enforces what the host tells it.

```mermaid
flowchart TB
    accTitle: Host and provider responsibilities
    accDescr: The host authenticates callers and owns channels, optional access resolution, the DbContext, Data Protection keys and optional contracts. The provider endpoints validate and admit requests, map callers to channels, run store units inside the host DbContext and call the optional contracts from units and background workers.
    subgraph host["Host application"]
        auth["Authentication middleware"]
        channels["AddScimChannels<br/>channels, operations, field grants, ranks"]
        access["Optional IScimProvisioningAccessResolver<br/>object access, narrower grants"]
        ctx["DbContext, migrations,<br/>connection and execution strategy"]
        dp["Data Protection keys"]
        optional["Optional contracts<br/>audit, shared admission, account binding,<br/>delivery receivers, feeds, incident sink"]
    end
    subgraph provider["Doka.Scim"]
        endpoints["SCIM endpoints"]
        rules["Validation, grants, admission,<br/>preconditions, budgets"]
        unit["Store unit in the host DbContext"]
        workers["Background workers"]
    end
    auth --> endpoints
    endpoints --> rules
    rules -->|maps the caller to| channels
    rules -->|asks| access
    rules --> unit
    unit -->|runs inside| ctx
    rules -->|protects cursors and secrets with| dp
    workers -->|call| optional
    unit -->|calls mappings of| optional
```

| Concern | Host | Provider |
| --- | --- | --- |
| Identity of the caller | Authenticates the request and sets `HttpContext.User`. | Rejects unauthenticated resource, search, Bulk, result and event requests with the host's challenge and HTTP 401. `/ServiceProviderConfig` is public by default when the discovery resolver releases it; `/Schemas` and `/ResourceTypes` need authentication unless the host allows them anonymously ([D-046](decisions/D-046-publish-service-provider-config-anonymously-and-protect-schemas-and-resource-types.md)). |
| Tenant and rights | Declares the channels with `AddScimChannels`: per channel the caller match, tenant, operations, field grants and ranks. An optional `IScimProvisioningAccessResolver` decides object access and may only narrow a channel's rights ([D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)). | Maps every request to exactly one channel, refuses an operation the channel does not list with 403, and authorizes before the write, again before the commit, and again before the response is released. |
| Storage | Owns the DbContext, its migrations, connection and execution strategy. | Adds its tables to the host model and runs each change as one unit in that context. |
| Transport | Terminates TLS or vouches for a proxy through `IScimProxyTransportAuthority`. | `UseScimTransportSecurity()` admits only TLS 1.2 or 1.3, or what the proxy authority confirms. |
| Keys | Configures ASP.NET Core Data Protection. | Protects cursors, async results and other short-lived secrets with it. |
| Effects beyond SCIM | Implements receivers, feeds, account binding, audit and incident contracts. | Stages the effects in the same commit and delivers them durably in the background. |

## Path of a write request

The sequence shows a synchronous POST, PUT, PATCH or DELETE on `/Users`,
`/Groups` or `/Me`. Square brackets mark host contracts that are only called
when the host registered them.

```mermaid
sequenceDiagram
    accTitle: Synchronous write request
    accDescr: A SCIM client write passes transport security, host authentication, channel and grant resolution and preconditions. An asynchronous request is stored for the worker, a synchronous one passes admission, reauthorization and field grants, runs one store transaction and is authorized again before the response.
    autonumber
    participant C as SCIM client
    participant T as Transport security
    participant H as Host authentication
    participant E as Identity endpoint
    participant R as Channel and host resolver
    participant A as Admission
    participant S as EF store unit
    participant DB as Database

    C->>T: HTTPS request
    T->>T: TLS 1.2 or 1.3, or proxy authority
    T->>H: request
    H->>E: authenticated user
    E->>E: operation budget, clean host unit check
    E->>R: map the caller to its channel, resolve tenant and grants
    R-->>E: access, or none (404)
    E->>E: preconditions, media type, body limits
    alt Prefer respond-async, or a LongRunning binding
        E->>DB: store the accepted operation
        Note over E,DB: The asynchronous worker executes it, never this request.
        alt the worker finishes within the wait
            E-->>C: the result of the operation
        else still running after the wait
            E-->>C: 202 Accepted with Set-Txn and Location
        end
    else synchronous execution
        E->>A: enter (local or shared admission)
        A-->>E: permit, or 503 when occupied
        E->>R: reauthorize before the write
        E->>E: parse and check field grants (Doka.Scim.Protocol)
        E->>S: create, replace, patch or delete with precondition guard
        S->>DB: begin transaction, take row locks
        S->>DB: stage resource, journal, memberships, mappings, publications
        S->>DB: commit
        DB-->>S: committed, rolled back or unknown
        S-->>E: outcome
        E->>R: authorize the response
        E-->>C: 201, 200 or 204, headers per method as listed below
    end
    Note over E: The access audit observation is recorded after the response is written.
```

| Method | Status | Body | Headers |
| --- | --- | --- | --- |
| POST | 201 | Resource | `Location`, `Content-Location`, `ETag` |
| PUT | 200 | Resource | `Content-Location`; `ETag` and `Last-Modified` only when the stored representation equals the received one |
| PATCH | 200, or 204 under `PreferNoContentForPatch` without `attributes` | Resource, none for 204 | `Content-Location`, `ETag` |
| DELETE | 204 | None | No validator |

A request through the `/Me` alias also receives `Location`. A repetition that
the provider confirms as the same conditional write returns the original
response under the same rules, see
[D-037](decisions/D-037-confirm-proven-repeats-of-conditional-writes.md).

What the stages protect:

- The **operation budget** bounds the whole request. Body reception pauses it,
  so a slow client does not consume the processing budget; the reception
  deadline and the Kestrel data rate bound the body instead.
- The **clean host unit check** rejects a request with HTTP 500 when the host's
  DbContext already has an open transaction or unsaved changes, because the
  provider's commit would otherwise include them.
- **Admission** limits how many logical operations run at once, per host or
  shared across hosts through `AddScimSharedAdmission<TContext>()`. The permit
  is held until the commit has finished. See
  [D-003](decisions/D-003-admit-work-per-host-with-an-optional-shared-budget.md)
  and [D-016](decisions/D-016-admit-each-logical-operation-and-bound-the-optional-wait.md).
- **Authorization** is asked three times: before the work, again just before
  the store write, and again before the response is released. A change in
  between ends the request without disclosing data it no longer covers.
- The **precondition guard** runs inside the transaction, against the locked
  current revision: HTTP 412, or HTTP 428 when the host requires `If-Match`.
  A repetition that the journal proves already applied returns the original
  success, as recorded in
  [D-037](decisions/D-037-confirm-proven-repeats-of-conditional-writes.md).

## Inside the store unit

Every change runs as one unit in the host's DbContext. The unit uses the
host's EF execution strategy, but an attempt whose commit outcome is unknown is
never repeated.

```mermaid
flowchart TB
    accTitle: Store unit of work
    accDescr: A store call runs under the host execution strategy, begins a transaction, takes row locks in a fixed order, checks the precondition, stages resource, journal, membership, mapping and publication rows and commits. Serialization failures are repeated a bounded number of times and an unknown commit outcome quarantines the session.
    start(["Store call"]) --> strategy["Host execution strategy"]
    strategy --> begin["Begin transaction<br/>MariaDB and MySQL: repeatable read<br/>other engines: serializable"]
    begin --> locks["Take row locks in fixed order:<br/>inventory, Entra binding, membership generation,<br/>catalog witnesses, target resource, accounts"]
    locks --> guard{"Precondition holds?"}
    guard -->|"no, repeat proven"| confirmed(["Original success"])
    guard -->|no| failed(["412 or 428"])
    guard -->|yes| stage["Stage resource rows, attribute values,<br/>uniqueness claims and credentials"]
    stage --> journal["Journal entry"]
    journal --> members["Membership graph save<br/>and affiliation delta"]
    members --> mappings["Resource and membership mappings:<br/>account projection, target deliveries"]
    mappings --> publish["Publication preparers:<br/>SET rows for subscribed feeds"]
    publish --> save["SaveChanges and commit checks"]
    save --> commit{"Commit"}
    commit -->|committed| done(["Outcome: committed"])
    commit -->|"failed before commit"| rollback(["Rolled back, error"])
    commit -->|"serialization failure or deadlock,<br/>rolled back"| repeat{"Replayable stage, fewer than 4 repeats,<br/>host strategy does not retry?"}
    repeat -->|"yes, after a backoff"| begin
    repeat -->|no| unavailable(["503, store busy"])
    commit -->|"outcome unknown"| quarantine(["Session quarantined, 503,<br/>never retried"])
```

A conflict can end a unit at any statement, not only at the commit; the
unit is rolled back either way. Only stages that are idempotent and whose host
callbacks only read are repeated, at most four times after the first attempt,
each time as a new unit. When the host's execution strategy retries failures
itself, it repeats the whole unit and the local loop stays out of the way.
Some special paths, such as the Entra compatibility checks, have their own
bounds. A mapping of the host therefore never sees the same transaction
twice; it sees a fresh unit.

Isolation and locks are recorded in
[D-011](decisions/D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md),
the use of the host execution strategy in
[D-010](decisions/D-010-run-provider-units-through-the-host-execution-strategy.md).
The explicit locks are locking reads such as `SELECT ... FOR UPDATE` on
MariaDB, MySQL and PostgreSQL and `UPDLOCK, HOLDLOCK` on SQL Server; SQLite
serializes writers through its immediate transaction.

Everything a change causes is written in the same transaction as the change:
the journal entry, the membership edges, the account projection, the delivery
messages to target applications and the Security Event Token rows. Nothing is
sent during the request. Background workers pick the staged rows up once the
commit is visible, which can be before the request has ended, so a rollback
never leaves a message that was already sent. Delivery itself can still fail,
stay unknown or be blocked, see
[Events and deliveries](architecture/events-and-deliveries.md).

## Background workers

`AddScimProvider` registers every worker. A worker whose capability misses a
host contract issues no database query. The asynchronous, push and recovery
workers then log event 4020 once; retention ends without an event. Switched
off by the host, push and recovery stop, while the asynchronous worker keeps
completing accepted operations and retention keeps removing stored tokens.
`ScimProviderDiagnostics.Inspect` reports the state of each capability; the
"Asynchronous requests and security events" section of `hosting.md` lists the
details.

| Worker | Runs when | Work |
| --- | --- | --- |
| `ScimDeliveryWorker` | unless `ScimDeliveryWorkerOptions.Enabled` is false | Delivers staged account, device and FDO effects to target receivers, detects blocked deliveries, escalates incidents and runs repairs. |
| `ScimPushWorker` | `IScimSetFeedAuthority` and `IScimPushFeedDirectory` are registered, security events not switched off | Pushes Security Event Tokens to receiving feeds in feed order. |
| `ScimPublicationRecoveryWorker` | `IScimSetFeedAuthority` and `IScimPublicationCorrectionAuthority` are registered, security events not switched off | Releases blocked publications once a corrected agreement covers them. |
| `ScimSetRetention` | `IScimPublicationSubscriptions` or `IScimSetFeedAuthority` is registered, also with security events switched off | Removes acknowledged and processed token content after the retention windows. |
| `ScimAsyncWorker` | `IScimAsyncAuthority` is registered, also with asynchronous requests switched off | Executes accepted asynchronous requests and signs their completion events. |
| `ScimJournalWorker` | always | Removes journal entries after their retention. |
| `ScimAccountOverrideWorker` | an account projection is registered | Ends expired local status overrides and projects the account again. |

The topic pages show the states these workers move their rows through.

## Data model

The diagram is a logical view of the core tables. Solid lines are foreign
keys in the database, all with restrict behavior; dashed lines are
relationships the provider maintains without a foreign key, so the database
does not protect them against deletion. Every table name carries the host's
table prefix. Tables for admission, search rate, cursors,
REST idempotency keys, devices and recovery exist as well and are described on the topic
pages.

```mermaid
erDiagram
    accTitle: Core store tables
    accDescr: The journal inventory holds resources. Each resource is a user or a group with attribute values, uniqueness claims, memberships, affiliations, field origins and channel versions. Accounts carry links, rights and events, and delivery streams and security event deliveries order their messages and prerequisites.
    ScimJournalInventories ||--o{ ScimResources : "holds"
    ScimIdentityReservations ||--o| ScimResources : "reserves the key of"
    ScimResources ||--o| ScimUsers : "is a"
    ScimResources ||--o| ScimGroups : "is a"
    ScimResources ||--o{ ScimAttributeValues : "stores values in"
    ScimResources ||--o{ ScimUniqueAttributes : "claims"
    ScimJournalInventories ||--o{ ScimGroupMembers : "scopes"
    ScimResources ||--o{ ScimGroupMembers : "group or member of"
    ScimResources ||--o{ ScimGroupAffiliations : "reaches"
    ScimIdentityReservations ||--o{ ScimJournalEntries : "has revisions in"
    ScimAccounts ||--o{ ScimAccountLinks : "linked by"
    ScimAccounts ||--o{ ScimAccountRights : "holds"
    ScimAccountLinks ||--o{ ScimAccountRights : "grants"
    ScimAccounts ||--o{ ScimAccountEvents : "projected as"
    ScimResources ||--o{ ScimFieldOrigins : "records the writer of"
    ScimResources ||--o{ ScimChannelVersions : "is versioned per channel in"
    ScimDeliveryStreams ||..o{ ScimDeliveryMessages : "orders"
    ScimSecurityEventDeliveries ||..o{ ScimSecurityEventPrerequisites : "waits for"
```

| Table | Content |
| --- | --- |
| `ScimJournalInventories` | One row per tenant and source inventory; every resource and membership belongs to one. |
| `ScimIdentityReservations` | The identity claim of a scoped SCIM identifier; it outlives the resource after a DELETE, which is why a resource has at most one and a reservation may have none, and journal entries refer to it. |
| `ScimResources` | One row per SCIM resource with its identity, version and common attributes. |
| `ScimAttributeValues` | Typed values of extension and custom attributes, as a tree per resource. |
| `ScimGroupMembers` | Direct group memberships, the edges of the membership graph. |
| `ScimGroupAffiliations` | Every group a member reaches directly or through nested groups, maintained from the reachability delta of each change. |
| `ScimJournalEntries` | One entry per committed revision of a resource. |
| `ScimFieldOrigins` | The channel that wrote the current value of a field, which the rank check and the complete run of an extra file source read ([D-055](decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)). |
| `ScimChannelVersions` | The version and modification time of a resource as each channel sees it ([D-056](decisions/D-056-version-each-resource-per-channel.md)). |
| `ScimAccounts`, `ScimAccountLinks`, `ScimAccountRights`, `ScimAccountEvents` | Local application accounts, their links to source Users, the rights derived from group memberships, and each projection. |
| `ScimDeliveryStreams`, `ScimDeliveryMessages` | Ordered effects for target applications. |
| `ScimSecurityEventDeliveries`, `ScimSecurityEventPrerequisites` | Security Event Tokens per feed and the events each one has to wait for. |
| `ScimAsyncOperations` | Accepted asynchronous requests and their results. |
| `ScimCursorReferences` | Protected cursor state that is too large for the cursor token. |
