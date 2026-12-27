# Architecture

This page explains how the parts of Doka.Scim fit together and what happens
inside the provider when a request arrives. The RFCs describe the protocol; this
page describes the implementation. SCIM over HTTP, the REST channel and file
channels are adapters of one pipeline in `Doka.Scim.Protocol`. Every channel
therefore passes the same field rights, ranks, versions, validation,
preconditions and events
([D-057](decisions/D-057-run-every-channel-through-one-scim-pipeline-without-http.md)).

Topic pages go deeper:

- [Search and pagination](architecture/search-and-pagination.md)
- [Bulk and asynchronous requests](architecture/bulk-and-async.md)
- [Events and deliveries](architecture/events-and-deliveries.md)
- [Accounts, imports and file channels](architecture/accounts-and-file-channels.md)
- [Device and EndpointApp services](architecture/device-services.md)

## System context

```mermaid
flowchart LR
  accTitle: System context
  accDescr: The shipped packages and the registry packages each takes directly.
  pkg_Doka_AspNetCore_Scim["Doka.AspNetCore.Scim"]
  pkg_Doka_EntityFrameworkCore_Scim["Doka.EntityFrameworkCore.Scim"]
  pkg_Doka_EntityFrameworkCore_Scim_MySql["Doka.EntityFrameworkCore.Scim.MySql"]
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql["Doka.EntityFrameworkCore.Scim.PostgreSql"]
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer["Doka.EntityFrameworkCore.Scim.SqlServer"]
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite["Doka.EntityFrameworkCore.Scim.Sqlite"]
  pkg_Doka_Scim["Doka.Scim"]
  pkg_Doka_Scim_Protocol["Doka.Scim.Protocol"]
  pkg_Doka_Scim_Testing["Doka.Scim.Testing"]
  reg_BouncyCastle_Cryptography(["BouncyCastle.Cryptography"])
  reg_Doka_EntityFrameworkCore_Graph(["Doka.EntityFrameworkCore.Graph"])
  reg_Doka_EntityFrameworkCore_Graph_MySql(["Doka.EntityFrameworkCore.Graph.MySql"])
  reg_Doka_EntityFrameworkCore_Graph_Postgres(["Doka.EntityFrameworkCore.Graph.Postgres"])
  reg_Doka_EntityFrameworkCore_Graph_SqlServer(["Doka.EntityFrameworkCore.Graph.SqlServer"])
  reg_Doka_EntityFrameworkCore_Graph_Sqlite(["Doka.EntityFrameworkCore.Graph.Sqlite"])
  reg_Doka_EntityFrameworkCore_MySql(["Doka.EntityFrameworkCore.MySql"])
  reg_Doka_Tabular(["Doka.Tabular"])
  reg_Microsoft_AspNetCore_DataProtection_Abstractions(["Microsoft.AspNetCore.DataProtection.Abstractions"])
  reg_Microsoft_Bcl_Cryptography(["Microsoft.Bcl.Cryptography"])
  reg_Microsoft_EntityFrameworkCore_Relational(["Microsoft.EntityFrameworkCore.Relational"])
  reg_Microsoft_EntityFrameworkCore_SqlServer(["Microsoft.EntityFrameworkCore.SqlServer"])
  reg_Microsoft_EntityFrameworkCore_Sqlite(["Microsoft.EntityFrameworkCore.Sqlite"])
  reg_Microsoft_Extensions_DependencyInjection_Abstractions(["Microsoft.Extensions.DependencyInjection.Abstractions"])
  reg_Microsoft_Extensions_Logging_Abstractions(["Microsoft.Extensions.Logging.Abstractions"])
  reg_Microsoft_Extensions_Options(["Microsoft.Extensions.Options"])
  reg_Microsoft_IdentityModel_JsonWebTokens(["Microsoft.IdentityModel.JsonWebTokens"])
  reg_Npgsql_EntityFrameworkCore_PostgreSQL(["Npgsql.EntityFrameworkCore.PostgreSQL"])
  pkg_Doka_EntityFrameworkCore_Scim --> reg_BouncyCastle_Cryptography
  pkg_Doka_EntityFrameworkCore_Scim --> reg_Doka_EntityFrameworkCore_Graph
  pkg_Doka_EntityFrameworkCore_Scim --> reg_Doka_Tabular
  pkg_Doka_EntityFrameworkCore_Scim --> reg_Microsoft_EntityFrameworkCore_Relational
  pkg_Doka_EntityFrameworkCore_Scim_MySql --> reg_Doka_EntityFrameworkCore_Graph_MySql
  pkg_Doka_EntityFrameworkCore_Scim_MySql --> reg_Doka_EntityFrameworkCore_MySql
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql --> reg_Doka_EntityFrameworkCore_Graph_Postgres
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql --> reg_Npgsql_EntityFrameworkCore_PostgreSQL
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer --> reg_Doka_EntityFrameworkCore_Graph_SqlServer
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer --> reg_Microsoft_EntityFrameworkCore_SqlServer
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite --> reg_Doka_EntityFrameworkCore_Graph_Sqlite
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite --> reg_Microsoft_EntityFrameworkCore_Sqlite
  pkg_Doka_Scim_Protocol --> reg_Microsoft_AspNetCore_DataProtection_Abstractions
  pkg_Doka_Scim_Protocol --> reg_Microsoft_Bcl_Cryptography
  pkg_Doka_Scim_Protocol --> reg_Microsoft_Extensions_DependencyInjection_Abstractions
  pkg_Doka_Scim_Protocol --> reg_Microsoft_Extensions_Logging_Abstractions
  pkg_Doka_Scim_Protocol --> reg_Microsoft_Extensions_Options
  pkg_Doka_Scim_Protocol --> reg_Microsoft_IdentityModel_JsonWebTokens
```

## Shipped packages

| Package | Responsibility |
| --- | --- |
| `Doka.Scim` | Schemas, resource types, resource descriptors and the string rules for comparison and credentials. |
| `Doka.Scim.Protocol` | The pipeline of every channel: parsing, validation, grants, search, Bulk planning, asynchronous execution, and file and REST channels. It also holds the Security Event Token codec and the store contracts. |
| `Doka.AspNetCore.Scim` | The HTTP endpoints, request limits, transport checks and background workers. |
| `Doka.EntityFrameworkCore.Scim` | The store in the DbContext of the application: resources, journal, memberships, accounts, events, deliveries and device credentials. |
| `Doka.EntityFrameworkCore.Scim.MySql` | Registration of the store on MariaDB and MySQL. |
| `Doka.EntityFrameworkCore.Scim.PostgreSql` | Registration of the store on PostgreSQL. |
| `Doka.EntityFrameworkCore.Scim.Sqlite` | Registration of the store on SQLite. |
| `Doka.EntityFrameworkCore.Scim.SqlServer` | Registration of the store on SQL Server. |
| `Doka.Scim.Testing` | A loopback test host and request helpers for application tests. |

## Runtime composition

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
| Tenant and rights | Declares the channels with `AddScimChannels`: per channel the caller match, tenant, operations, field grants and ranks. An optional `IScimProvisioningAccessResolver` decides object access and may only narrow a channel's rights ([D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)). | Maps every request to exactly one channel, refuses an operation the channel does not list with 403. It authorizes before the write, again before the commit, and again before the response is released. |
| Storage | Owns the DbContext, its migrations, connection and execution strategy. | Adds its tables to the host model and runs each change as one unit in that context. |
| Transport | Terminates TLS or vouches for a proxy through `IScimProxyTransportAuthority`. | `UseScimTransportSecurity()` admits only TLS 1.2 or 1.3, or what the proxy authority confirms. |
| Keys | Configures ASP.NET Core Data Protection. | Protects cursors, async results and other short-lived secrets with it. |
| Effects beyond SCIM | Implements receivers, feeds, account binding, audit and incident contracts. | Stages the effects in the same commit and delivers them durably in the background. |

The application registers the parts and the service container owns them:

- `AddScimProvider` registers the protections, options and feature states as
  singletons, the feed services per scope, and every background worker.
- `AddScimResourceStore<TContext>` registers `EfScimStore<TContext>`,
  `EfScimIdentitySearch<TContext>` and the stores for asynchronous requests,
  events, cursors and REST idempotency keys per scope. They work on the
  DbContext of that scope.
- The engine adapters register the store on the EF options of that context.
  The application owns the context, its connection and its migrations.
- `MapScimProvider` maps the endpoints. It works against `IScimResourceService`
  and the other store contracts of `Doka.Scim.Protocol`, so a host can run the
  HTTP provider on its own store. A host can also use the EF store without
  HTTP, see
  [Apply SCIM operations without the HTTP provider](guides/without-http-provider.md).

A worker whose capability misses a host contract issues no database query. The
asynchronous, push and recovery workers then log event 4020 once; retention
ends without an event. When the host switches security events off, push and
recovery stop, while retention keeps removing stored tokens. When it switches
asynchronous requests off, the worker keeps completing accepted operations.
`ScimProviderDiagnostics.Inspect` reports the state of each capability, see
[Capabilities reported by the diagnostics](reference/features.md#capabilities-reported-by-the-diagnostics).

| Worker | Runs when | Work |
| --- | --- | --- |
| `ScimDeliveryWorker` | unless `ScimDeliveryWorkerOptions.Enabled` is false | Delivers staged account, device and FDO effects to target receivers, detects blocked deliveries, escalates incidents and runs repairs. |
| `ScimPushWorker` | `IScimSetFeedAuthority` and `IScimPushFeedDirectory` are registered, security events not switched off | Pushes Security Event Tokens to receiving feeds in feed order. |
| `ScimPublicationRecoveryWorker` | `IScimSetFeedAuthority` and `IScimPublicationCorrectionAuthority` are registered, security events not switched off | Releases blocked publications once a corrected agreement covers them. |
| `ScimSetRetention` | `IScimPublicationSubscriptions` or `IScimSetFeedAuthority` is registered, also with security events switched off | Removes acknowledged and processed token content after the retention windows. |
| `ScimAsyncWorker` | `IScimAsyncAuthority` is registered, also with asynchronous requests switched off | Executes accepted asynchronous requests and signs their completion events. |
| `ScimJournalWorker` | always | Removes journal entries after their retention. |
| `ScimAccountMaintenanceWorker` | an account projection is registered | Ends expired local status overrides, projects the account again and removes account data after its configured retention. |

The topic pages show the states these workers move their rows through.

The next diagram is a logical view of the core tables in the context of the
host. Solid lines are foreign keys in the database, all with restrict
behavior. Dashed lines are relationships the provider maintains without a
foreign key, so the database does not protect them against deletion. Every
table name carries the host's table prefix. Tables for admission, search rate,
REST idempotency keys, devices and recovery exist as well.

```mermaid
erDiagram
    accTitle: Core store tables
    accDescr: The journal inventory holds resources. Every resource has exactly one identity reservation. A resource is a user, a group or another type such as Device, EndpointApp or a custom type like Badge. It has attribute values, uniqueness claims, memberships, affiliations, field origins and channel versions. Accounts carry links, rights and events, and delivery streams and security event deliveries order their messages and prerequisites.
    ScimJournalInventories ||--o{ ScimResources : "holds"
    ScimIdentityReservations ||--o| ScimResources : "reserves the key of"
    ScimResources ||--o| ScimUsers : "has, if a User"
    ScimResources ||--o| ScimGroups : "has, if a Group"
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
| `ScimIdentityReservations` | The identity claim of a scoped SCIM identifier. Every stored resource has exactly one. It outlives the resource after a DELETE, so a reservation may have no resource. Journal entries refer to it. |
| `ScimResources` | One row per SCIM resource with its type, identity, version and common attributes. Users and Groups have a further row in `ScimUsers` or `ScimGroups`. Every other type, such as Device, EndpointApp or a custom type like Badge, has none; its attributes are in `ScimAttributeValues`. |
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

## Write request flow

The sequence shows a synchronous POST, PUT, PATCH or DELETE on `/Users`,
`/Groups` or `/Me`.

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

1. The **operation budget** starts and bounds the processing. Body reception
   pauses it, so a slow client does not consume it; the reception deadline and
   the Kestrel data rate bound the body instead.
2. The **clean host unit check** rejects a request with HTTP 500 when the
   DbContext of the host already has an open transaction or unsaved changes.
   The commit of the provider would otherwise include them.
3. The caller is mapped to exactly one channel, and its access is
   **authorized** for the first time.
4. A request accepted for asynchronous execution ends here and continues in the
   [asynchronous request flow](#asynchronous-request-flow).
5. **Admission** limits how many logical operations run at once, per host or
   shared across hosts through `AddScimSharedAdmission<TContext>()`. The permit
   is held until the commit has finished
   ([D-003](decisions/D-003-admit-work-per-host-with-an-optional-shared-budget.md),
   [D-016](decisions/D-016-admit-each-logical-operation-and-bound-the-optional-wait.md)).
6. The request is authorized again just before the store write.
7. The [store unit](#store-unit-flow) checks the **precondition guard** inside
   the transaction, against the locked current revision. It answers HTTP 412,
   or HTTP 428 when the host requires `If-Match`. A repetition that the journal
   proves already applied returns the original success
   ([D-037](decisions/D-037-confirm-proven-repeats-of-conditional-writes.md)).
8. The request is authorized a third time before the response is released. A
   change in between ends the request without disclosing data it no longer
   covers.

| Method | Status | Body | Headers |
| --- | --- | --- | --- |
| POST | 201 | Resource | `Location`, `Content-Location`, `ETag`; `Last-Modified` when the host supplies the time |
| PUT | 200 | Resource | `Content-Location`; `ETag` but no `Last-Modified`, as [Validators after a PUT](reference/conditional-requests.md#validators-after-a-put) describes |
| PATCH | 200, or 204 under `PreferNoContentForPatch` without `attributes` | Resource, none for 204 | `Content-Location`, `ETag`; `Last-Modified` with a body when the host supplies the time |
| DELETE | 204 | None | No validator |

A request through the `/Me` alias also receives `Location`. A repetition that
the provider confirms as the same conditional write returns the original
response under the same rules.

## Store unit flow

Every change runs as one unit in the DbContext of the host. The unit uses the
EF execution strategy of the host, but an attempt whose commit outcome is
unknown is never repeated.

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
    commit -->|"serialization failure or deadlock,<br/>rolled back"| repeat{"Replayable unit, fewer than 4 repeats,<br/>host strategy does not retry?"}
    repeat -->|"yes, after a backoff"| begin
    repeat -->|no| unavailable(["503, store busy"])
    commit -->|"outcome unknown"| quarantine(["Session quarantined, never retried:<br/>503 for a lock conflict, otherwise 500"])
```

1. The unit begins a transaction and takes its row locks in a fixed order. The
   explicit locks are locking reads such as `SELECT ... FOR UPDATE` on MariaDB,
   MySQL and PostgreSQL and `UPDLOCK, HOLDLOCK` on SQL Server; SQLite
   serializes writers through its immediate transaction
   ([D-011](decisions/D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md)).
2. It stages everything the change causes in the same transaction. This covers
   the resource, the journal entry, the membership edges, the account
   projection, the delivery messages and the Security Event Token rows.
3. It commits. Nothing is sent before that, so a rollback never leaves a
   message that was already sent. Background workers pick the staged rows up
   once the commit is visible, which can be before the request has ended.
4. A conflict can end the unit at any statement, not only at the commit; the
   unit is rolled back either way. The provider itself repeats only replayable
   units, at most four times, each time in a new transaction. These are
   consistent reads, some maintenance and delivery units, and on PostgreSQL the
   creation of a resource. A repeated creation runs its host mappings again, so
   an effect outside the database belongs into a delivery. A PUT, PATCH or
   DELETE, and a creation on another engine, answers 503 instead. [Transactions
   and retries](reference/transactions.md#repetition-without-a-retrying-strategy)
   lists the cases.
5. When the execution strategy of the host retries failures itself, it repeats
   the whole unit and the local loop stays out of the way
   ([D-010](decisions/D-010-run-provider-units-through-the-host-execution-strategy.md)).
   Some special paths, such as the Entra compatibility checks, have their own
   bounds.

## Search flow

```mermaid
flowchart LR
    accTitle: Search flow
    accDescr: The search endpoint runs ScimSearchOperation, which charges the search rate, reads and issues cursors, queries EfScimIdentitySearch and checks the access again before the page is released.
    endpoint["ScimSearchEndpoints"] --> operation["ScimSearchOperation"]
    operation --> rate["IScimSearchRateStorage"]
    operation --> cursors["ScimSearchCursors"]
    cursors --> state["IScimCursorStateStore"]
    operation --> search["EfScimIdentitySearch"]
    search --> database[("Database")]
```

1. The caller is mapped to its channel; the grants of every searched type
   narrow the request.
2. The filter, the sort and the page are parsed. Invalid input is rejected and
   still charged to the search budget, so an exhausted budget answers 429 first.
3. The search budgets are charged, then admission is entered.
4. A continuation is checked against the caller, the search and its
   authorization revision before a row is read.
5. The page is checked, a `nextCursor` is issued, and the grants are compared
   again before the response is released.

[Search and pagination](architecture/search-and-pagination.md) shows each step.

## Bulk flow

```mermaid
flowchart LR
    accTitle: Bulk flow
    accDescr: The Bulk endpoint runs ScimBulkOperation, which plans the operations with ScimBulkExecutor. Each operation runs as a ScimResourceOperation with its own store unit, and creations that refer to each other run as one cycle.
    endpoint["ScimBulkEndpoints"] --> operation["ScimBulkOperation"]
    operation --> executor["ScimBulkExecutor"]
    executor --> resource["ScimResourceOperation"]
    resource --> store["EfScimStore"]
    executor -->|"creations that refer to each other"| cycle["IScimBulkCycleExecution"]
    cycle --> store
```

1. The Bulk grant, the body limit and the operation limit are checked.
2. The executor resolves the `bulkId` references and finds cycles among them.
3. The operations run in request order, each with its own authorization,
   admission permit and commit. A Bulk request is not one transaction. Two cases
   differ. Creations that refer to each other share one commit, and
   `ReserveSerialRequest` holds one permit for the whole request.
4. `failOnErrors` ends the walk; the remaining operations answer HTTP 424.
5. The results are authorized again and written in request order.

[Bulk](architecture/bulk-and-async.md#bulk) shows the complete walk.

## Asynchronous request flow

```mermaid
flowchart LR
    accTitle: Asynchronous request flow
    accDescr: An accepted request is stored through ScimAsyncRequests. ScimAsyncWorker executes it later with ScimAsyncExecutor, which commits the write and its completion together. The client reads the result from the async endpoints.
    client(["SCIM client"]) --> requests["ScimAsyncRequests"]
    requests --> store["IScimAsyncStore"]
    worker["ScimAsyncWorker"] --> executor["ScimAsyncExecutor"]
    executor --> store
    executor --> authority["IScimAsyncAuthority"]
    executor --> resources["EfScimStore"]
    client --> results["ScimAsyncEndpoints"]
    results --> store
```

1. The endpoint stores the accepted request and waits within its wait budget.
2. The worker restores the original scope, asks the authority of the host again
   and claims the request. After a failure inside the provider the request waits
   for its next attempt.
3. The write and its signed completion are committed in one transaction.
4. The client receives the result directly when it is ready within the wait,
   and otherwise HTTP 202 with the address of the result.

[Asynchronous requests](architecture/bulk-and-async.md#asynchronous-requests)
shows the sequence and the states.

## Event publication flow

```mermaid
flowchart LR
    accTitle: Event publication flow
    accDescr: The store unit calls ScimCommittedEventPreparer, which stages one row per subscribed feed. ScimPushWorker sends the rows to push receivers, and ScimSetEndpoints hands them to polling receivers.
    unit["EfScimStore"] --> preparer["ScimCommittedEventPreparer"]
    preparer --> rows[("ScimSecurityEventDeliveries")]
    rows --> push["ScimPushWorker"]
    rows --> poll["ScimSetEndpoints"]
    push --> receiver(["Push receiver"])
    poll --> poller(["Polling receiver"])
```

1. The preparer runs inside the store unit and builds one event per subscribed
   feed, narrowed to the fields the channel of the feed may read.
2. The event is signed, protected and stored with the change.
3. After the commit, the feed is numbered and each row waits for its
   prerequisites.
4. The push worker sends the row, or the receiver polls it. The row ends when
   the receiver acknowledges it.

[Events and deliveries](architecture/events-and-deliveries.md) shows the feed
order, both transports and the states of a row.

## Target delivery flow

```mermaid
flowchart LR
    accTitle: Target delivery flow
    accDescr: Mappings in the store unit stage delivery messages. ScimDeliveryWorker claims them per stream and calls the target receiver of the host. A blocked delivery opens a recovery and can notify the incident sink.
    unit["EfScimStore"] --> messages[("ScimDeliveryMessages")]
    messages --> worker["ScimDeliveryWorker"]
    worker --> receiver["IScimTargetReceiver"]
    worker --> recovery["ScimRecoveryRecord"]
    recovery --> sink["IScimIncidentSink"]
```

1. The mappings stage account, device and FDO effects as messages of ordered
   streams, in the transaction of the change.
2. The worker claims the next message of a stream and asks the receiver of the
   host whether it is still authorized.
3. A confirmation advances the stream; a temporary failure is repeated within
   the attempt and time limits.
4. A message that cannot be delivered is blocked or unknown and opens a
   recovery. When access is affected, the incident sink is notified.

[Deliveries to target applications](architecture/events-and-deliveries.md#deliveries-to-target-applications)
shows the sequence and the repair.

## File channel flow

```mermaid
flowchart LR
    accTitle: File channel flow
    accDescr: A job of the host runs ScimFileChannel with the records of a file. The channel resolves each key through ScimSearchOperation, checks the removal safeguards and writes each record through ScimResourceOperation.
    job(["Job of the host"]) --> channel["ScimFileChannel"]
    channel -->|"resolve keys"| search["ScimSearchOperation"]
    channel --> guard{"Removal safeguards"}
    guard -->|passed| resource["ScimResourceOperation"]
    resource --> store["EfScimStore"]
    guard -->|exceeded| report(["Blocked report"])
```

1. Each record is read and its key is resolved through a SCIM search.
2. In complete mode the run plans the removals and the fields to clear, and
   checks the safeguards before it writes anything.
3. Users are written first, then Groups, then the removals.
4. Each write passes the SCIM pipeline; the run reports one result per record
   and per removal.

[File channel](architecture/accounts-and-file-channels.md#file-channel) shows
the rules for main and extra sources.

## REST channel flow

```mermaid
flowchart LR
    accTitle: REST channel flow
    accDescr: The REST endpoint runs ScimRestOperation, which resolves the customer key through ScimSearchOperation and changes the record through ScimResourceOperation. A write with an Idempotency-Key also passes ScimRestIdempotency.
    endpoint["ScimRestEndpoints"] --> operation["ScimRestOperation"]
    operation -->|"resolve the key"| search["ScimSearchOperation"]
    operation -->|"write with a key"| idempotency["ScimRestIdempotency"]
    idempotency --> keys["IScimIdempotencyStore"]
    operation --> resource["ScimResourceOperation"]
    resource --> store["EfScimStore"]
```

1. The key in the path is resolved through a SCIM search with `eq`. One match
   selects the resource; several matches answer HTTP 409. No match creates the
   record on PUT and answers HTTP 404 on GET, PATCH and DELETE.
2. The method is authorized, then the content type and the conditions are
   checked before the body is read.
3. A PUT runs as a SCIM PUT, a merge patch as a SCIM PATCH.
4. A POST needs an `Idempotency-Key`; PUT, PATCH and DELETE accept one. A retry
   receives the recorded status with the current record, and a key reused for
   another request answers HTTP 422. The stored receipt holds no record.
5. Failures are answered as problem details with a stable `code`.

[Serve customer records through the REST channel](guides/rest-channel.md)
describes the configuration.

## Discovery flow

```mermaid
flowchart LR
    accTitle: Discovery flow
    accDescr: The discovery endpoints run ScimDiscoveryOperation, which enters admission, asks the channel or the optional host resolver for the visible catalog and builds the document.
    endpoint["ScimDiscoveryEndpointExtensions"] --> operation["ScimDiscoveryOperation"]
    operation --> admission["ScimAdmissionGuard"]
    operation --> channel["ScimChannelDiscoveryResolver"]
    operation --> resolver["IScimDiscoveryAccessResolver"]
    operation --> document(["Document of the caller"])
```

1. The endpoint admits the caller. `/ServiceProviderConfig` accepts anonymous
   requests; `/Schemas` and `/ResourceTypes` need authentication by default.
2. The operation takes an admission permit and resolves what the caller may
   see. Without a view the answer is HTTP 404.
3. A supplied filter is rejected with HTTP 403.
4. The document is built from the visible schemas, resource types and
   capabilities. The permit is returned before the conditions are evaluated.

[Discovery](reference/discovery.md) lists the documents and their access rules.

## Device service access flow

```mermaid
flowchart LR
    accTitle: Device service access flow
    accDescr: A control or telemetry service asks ScimEndpointAccessEvaluator about a peer. The evaluator uses the access policy of the host, the stored credentials, reverse DNS and an external authenticator.
    service(["Control or telemetry service"]) --> evaluator["ScimEndpointAccessEvaluator"]
    evaluator --> policy["IScimEndpointAccessPolicy"]
    evaluator --> credentials["IScimEndpointCredentials"]
    evaluator --> dns["IScimEndpointReverseDns"]
    evaluator --> external["IScimEndpointExternalAuthenticator"]
```

1. The service builds the peer from its TLS connection or from a TLS terminator
   it trusts, and asks for one permission.
2. The policy of the host selects the bindings; every selected binding is
   authenticated with the method it was provisioned with.
3. The decision is checked again under a lock and used once.

[Admit an EndpointApp connection](architecture/device-services.md#admit-an-endpointapp-connection)
shows the checks.

## Tests of the request flows

Each row names one test of the normal case and one of the abort case, as class
and method.

| Transition | Normal case | Abort case |
| --- | --- | --- |
| Write request | `ReferenceHostTests.PostUsers_PasswordAssignment_Returns201WithoutThePassword` | `ReferenceHostTests.PostUsers_Anonymous_Returns401WithoutLocation` |
| Store unit | `EfScimStoreSpecification.CreateGroupAsync_HostMapping_CommitsTheHostRowWithTheGroup` | `EfScimStoreSpecification.CreateGroupAsync_CommitConflict_Returns503WithAnUnknownOutcome` |
| REST request | `ScimRestEndpointTests.Post_NewKeyWithAnIdempotencyKey_CreatesTheUser` | `ScimRestEndpointTests.Post_SameKeyWithADifferentBody_Returns422ProblemAndKeepsTheFirstUser` |
| Discovery | `ReferenceHostTests.GetServiceProviderConfig_Anonymous_Returns200` | `ReferenceHostTests.GetServiceProviderConfig_ClientThatCannotReadIt_Returns404WithoutLocationOrETag` |

These pages have the tables of the other flows: [Search and
pagination](architecture/search-and-pagination.md#tests-of-the-critical-transitions),
[Bulk and asynchronous
requests](architecture/bulk-and-async.md#tests-of-the-critical-transitions),
[Events and
deliveries](architecture/events-and-deliveries.md#tests-of-the-critical-transitions),
[Accounts, imports and file
channels](architecture/accounts-and-file-channels.md#tests-of-the-critical-transitions)
and [Device and EndpointApp
services](architecture/device-services.md#tests-of-the-critical-transitions).

## Cross-cutting boundaries

### Security and privacy

The host authenticates callers and declares their rights. The provider enforces
them on every channel. It protects cursors, results and stored secrets with the
Data Protection keys of the host. The [security
design](security/security-design.md) describes the boundaries.

### Diagnostics

`ScimTelemetry` and `ScimHostTelemetry` publish metrics and activities without
tenants, sources, identifiers or values, and handed-over work continues the
trace of its request. [Telemetry](reference/telemetry.md) lists them.

### Trimming and deployment

No package declares support for trimming or native AOT. `ScimCsvSource` is
marked as requiring dynamic and unreferenced code, because it maps records by
reflection. The [limitations](limitations.md#dokascim) state what is not
qualified.

## Verification architecture

### Source responsibilities

#### Doka.Scim

```mermaid
flowchart LR
  accTitle: Areas of Doka.Scim
  accDescr: The areas of Doka.Scim and which area depends on which.
  area__root_["(root)"]
  area_Collation["Collation"]
  area_Credentials["Credentials"]
  area_Devices["Devices"]
  area_Discovery["Discovery"]
  area_Precis["Precis"]
  area_Properties["Properties"]
  area_Resources["Resources"]
  area__root_ --> area_Devices
  area__root_ --> area_Discovery
  area__root_ --> area_Resources
  area_Collation --> area_Precis
  area_Credentials --> area_Collation
  area_Credentials --> area_Precis
  area_Devices --> area__root_
  area_Devices --> area_Precis
  area_Devices --> area_Resources
  area_Discovery --> area__root_
  area_Resources --> area__root_
  area_Resources --> area_Devices
  area_Resources --> area_Discovery
```

| Area | Uses |
| --- | --- |
| `(root)` | `Devices`, `Discovery`, `Resources` |
| `Collation` | `Precis` |
| `Credentials` | `Collation`, `Precis` |
| `Devices` | `(root)`, `Precis`, `Resources` |
| `Discovery` | `(root)` |
| `Precis` | - |
| `Properties` | - |
| `Resources` | `(root)`, `Devices`, `Discovery` |

| Area | Decisions |
| --- | --- |
| `(root)` | [D-004](decisions/D-004-select-client-conventions-per-connection.md) |
| `Collation` | - |
| `Credentials` | [D-029](decisions/D-029-check-new-passwords-against-length-and-an-offline-blocklist.md), [D-043](decisions/D-043-normalize-with-pinned-unicode-data-and-a-bounded-host-route.md) |
| `Devices` | [D-025](decisions/D-025-read-ambiguous-rfc-9944-device-attribute-rules.md) |
| `Discovery` | [D-022](decisions/D-022-resolve-conflicting-characteristics-of-the-core-schemas.md) |
| `Precis` | - |
| `Properties` | - |
| `Resources` | [D-022](decisions/D-022-resolve-conflicting-characteristics-of-the-core-schemas.md), [D-050](decisions/D-050-compare-member-and-group-identifiers-case-exactly.md) |

It is the base of the other packages and depends on no transport and no store.

#### Doka.Scim.Protocol

```mermaid
flowchart LR
  accTitle: Areas of Doka.Scim.Protocol
  accDescr: The areas of Doka.Scim.Protocol and which area depends on which.
  area__root_["(root)"]
  area_Accounts["Accounts"]
  area_Admission["Admission"]
  area_Async["Async"]
  area_Auditing["Auditing"]
  area_Bulk["Bulk"]
  area_Channels["Channels"]
  area_Conditions["Conditions"]
  area_Credentials["Credentials"]
  area_Delivery["Delivery"]
  area_Discovery["Discovery"]
  area_Events["Events"]
  area_Filters["Filters"]
  area_Imports["Imports"]
  area_Mapping["Mapping"]
  area_Patch["Patch"]
  area_Projection["Projection"]
  area_Properties["Properties"]
  area_Provisioning["Provisioning"]
  area_Resources["Resources"]
  area_Rest["Rest"]
  area_Search["Search"]
  area_SearchRate["SearchRate"]
  area__root_ --> area_Admission
  area_Accounts --> area_Filters
  area_Accounts --> area_Mapping
  area_Admission --> area__root_
  area_Admission --> area_Bulk
  area_Admission --> area_Provisioning
  area_Async --> area__root_
  area_Async --> area_Admission
  area_Async --> area_Auditing
  area_Async --> area_Bulk
  area_Async --> area_Channels
  area_Async --> area_Conditions
  area_Async --> area_Discovery
  area_Async --> area_Events
  area_Async --> area_Filters
  area_Async --> area_Patch
  area_Async --> area_Projection
  area_Async --> area_Provisioning
  area_Async --> area_Resources
  area_Auditing --> area__root_
  area_Auditing --> area_Provisioning
  area_Bulk --> area__root_
  area_Bulk --> area_Conditions
  area_Bulk --> area_Discovery
  area_Bulk --> area_Filters
  area_Bulk --> area_Patch
  area_Bulk --> area_Provisioning
  area_Bulk --> area_Resources
  area_Channels --> area__root_
  area_Channels --> area_Discovery
  area_Channels --> area_Events
  area_Channels --> area_Filters
  area_Channels --> area_Provisioning
  area_Channels --> area_Resources
  area_Conditions --> area__root_
  area_Conditions --> area_Provisioning
  area_Credentials --> area_Delivery
  area_Delivery --> area_Provisioning
  area_Discovery --> area__root_
  area_Discovery --> area_Admission
  area_Discovery --> area_Async
  area_Discovery --> area_Bulk
  area_Discovery --> area_Channels
  area_Discovery --> area_Conditions
  area_Discovery --> area_Provisioning
  area_Discovery --> area_Search
  area_Events --> area__root_
  area_Events --> area_Async
  area_Events --> area_Auditing
  area_Events --> area_Channels
  area_Events --> area_Filters
  area_Events --> area_Patch
  area_Events --> area_Projection
  area_Events --> area_Provisioning
  area_Events --> area_Resources
  area_Filters --> area__root_
  area_Filters --> area_Resources
  area_Imports --> area__root_
  area_Imports --> area_Admission
  area_Imports --> area_Auditing
  area_Imports --> area_Channels
  area_Imports --> area_Conditions
  area_Imports --> area_Filters
  area_Imports --> area_Patch
  area_Imports --> area_Provisioning
  area_Imports --> area_Resources
  area_Imports --> area_Rest
  area_Imports --> area_Search
  area_Imports --> area_SearchRate
  area_Mapping --> area__root_
  area_Mapping --> area_Filters
  area_Patch --> area__root_
  area_Patch --> area_Filters
  area_Patch --> area_Provisioning
  area_Patch --> area_Resources
  area_Projection --> area__root_
  area_Projection --> area_Filters
  area_Projection --> area_Provisioning
  area_Projection --> area_Resources
  area_Provisioning --> area__root_
  area_Provisioning --> area_Admission
  area_Provisioning --> area_Async
  area_Provisioning --> area_Bulk
  area_Provisioning --> area_Channels
  area_Provisioning --> area_Conditions
  area_Provisioning --> area_Discovery
  area_Provisioning --> area_Filters
  area_Provisioning --> area_Patch
  area_Provisioning --> area_Projection
  area_Provisioning --> area_Resources
  area_Provisioning --> area_Search
  area_Resources --> area__root_
  area_Resources --> area_Bulk
  area_Resources --> area_Filters
  area_Resources --> area_Patch
  area_Resources --> area_Provisioning
  area_Rest --> area__root_
  area_Rest --> area_Admission
  area_Rest --> area_Channels
  area_Rest --> area_Conditions
  area_Rest --> area_Filters
  area_Rest --> area_Imports
  area_Rest --> area_Provisioning
  area_Rest --> area_Resources
  area_Rest --> area_SearchRate
  area_Search --> area__root_
  area_Search --> area_Admission
  area_Search --> area_Channels
  area_Search --> area_Conditions
  area_Search --> area_Discovery
  area_Search --> area_Filters
  area_Search --> area_Projection
  area_Search --> area_Provisioning
  area_Search --> area_Resources
  area_Search --> area_SearchRate
  area_SearchRate --> area__root_
  area_SearchRate --> area_Admission
  area_SearchRate --> area_Filters
  area_SearchRate --> area_Provisioning
```

| Area | Uses |
| --- | --- |
| `(root)` | `Admission` |
| `Accounts` | `Filters`, `Mapping` |
| `Admission` | `(root)`, `Bulk`, `Provisioning` |
| `Async` | `(root)`, `Admission`, `Auditing`, `Bulk`, `Channels`, `Conditions`, `Discovery`, `Events`, `Filters`, `Patch`, `Projection`, `Provisioning`, `Resources` |
| `Auditing` | `(root)`, `Provisioning` |
| `Bulk` | `(root)`, `Conditions`, `Discovery`, `Filters`, `Patch`, `Provisioning`, `Resources` |
| `Channels` | `(root)`, `Discovery`, `Events`, `Filters`, `Provisioning`, `Resources` |
| `Conditions` | `(root)`, `Provisioning` |
| `Credentials` | `Delivery` |
| `Delivery` | `Provisioning` |
| `Discovery` | `(root)`, `Admission`, `Async`, `Bulk`, `Channels`, `Conditions`, `Provisioning`, `Search` |
| `Events` | `(root)`, `Async`, `Auditing`, `Channels`, `Filters`, `Patch`, `Projection`, `Provisioning`, `Resources` |
| `Filters` | `(root)`, `Resources` |
| `Imports` | `(root)`, `Admission`, `Auditing`, `Channels`, `Conditions`, `Filters`, `Patch`, `Provisioning`, `Resources`, `Rest`, `Search`, `SearchRate` |
| `Mapping` | `(root)`, `Filters` |
| `Patch` | `(root)`, `Filters`, `Provisioning`, `Resources` |
| `Projection` | `(root)`, `Filters`, `Provisioning`, `Resources` |
| `Properties` | - |
| `Provisioning` | `(root)`, `Admission`, `Async`, `Bulk`, `Channels`, `Conditions`, `Discovery`, `Filters`, `Patch`, `Projection`, `Resources`, `Search` |
| `Resources` | `(root)`, `Bulk`, `Filters`, `Patch`, `Provisioning` |
| `Rest` | `(root)`, `Admission`, `Channels`, `Conditions`, `Filters`, `Imports`, `Provisioning`, `Resources`, `SearchRate` |
| `Search` | `(root)`, `Admission`, `Channels`, `Conditions`, `Discovery`, `Filters`, `Projection`, `Provisioning`, `Resources`, `SearchRate` |
| `SearchRate` | `(root)`, `Admission`, `Filters`, `Provisioning` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Accounts` | [D-019](decisions/D-019-keep-account-status-rights-and-overrides-under-explicit-defaults.md) |
| `Admission` | [D-003](decisions/D-003-admit-work-per-host-with-an-optional-shared-budget.md), [D-005](decisions/D-005-run-bulk-operations-in-request-order-unless-proven-independent.md), [D-013](decisions/D-013-publish-telemetry-through-net-sources-and-continue-handed-over-traces.md), [D-016](decisions/D-016-admit-each-logical-operation-and-bound-the-optional-wait.md) |
| `Async` | [D-017](decisions/D-017-return-permitted-success-bodies-by-default.md), [D-018](decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md), [D-028](decisions/D-028-sign-and-verify-security-events-with-strict-profiles.md), [D-044](decisions/D-044-read-ambiguous-rfc-7644-rules-for-filters-patch-preconditions-and-bulk.md) |
| `Auditing` | - |
| `Bulk` | [D-005](decisions/D-005-run-bulk-operations-in-request-order-unless-proven-independent.md), [D-016](decisions/D-016-admit-each-logical-operation-and-bound-the-optional-wait.md), [D-017](decisions/D-017-return-permitted-success-bodies-by-default.md), [D-044](decisions/D-044-read-ambiguous-rfc-7644-rules-for-filters-patch-preconditions-and-bulk.md) |
| `Channels` | [D-004](decisions/D-004-select-client-conventions-per-connection.md), [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md), [D-055](decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md), [D-056](decisions/D-056-version-each-resource-per-channel.md) |
| `Conditions` | - |
| `Credentials` | [D-035](decisions/D-035-keep-protected-password-search-state-in-the-ef-store.md) |
| `Delivery` | [D-038](decisions/D-038-recover-blocked-security-relevant-deliveries-and-escalate.md) |
| `Discovery` | [D-021](decisions/D-021-answer-unsupported-methods-paths-and-capabilities-with-scim-errors.md), [D-046](decisions/D-046-publish-service-provider-config-anonymously-and-protect-schemas-and-resource-types.md), [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md) |
| `Events` | [D-028](decisions/D-028-sign-and-verify-security-events-with-strict-profiles.md), [D-039](decisions/D-039-decouple-scim-writes-from-full-event-representability.md), [D-053](decisions/D-053-map-undefined-client-members-through-named-agreements.md) |
| `Filters` | - |
| `Imports` | [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md), [D-057](decisions/D-057-run-every-channel-through-one-scim-pipeline-without-http.md) |
| `Mapping` | - |
| `Patch` | [D-025](decisions/D-025-read-ambiguous-rfc-9944-device-attribute-rules.md), [D-027](decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md), [D-053](decisions/D-053-map-undefined-client-members-through-named-agreements.md) |
| `Projection` | - |
| `Properties` | - |
| `Provisioning` | [D-002](decisions/D-002-persist-resources-in-the-host-dbcontext.md), [D-004](decisions/D-004-select-client-conventions-per-connection.md), [D-023](decisions/D-023-validate-references-lists-and-language-values-by-their-own-rules.md), [D-037](decisions/D-037-confirm-proven-repeats-of-conditional-writes.md), [D-047](decisions/D-047-process-me-requests-directly-with-a-host-bound-subject.md), [D-053](decisions/D-053-map-undefined-client-members-through-named-agreements.md), [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md), [D-055](decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md), [D-057](decisions/D-057-run-every-channel-through-one-scim-pipeline-without-http.md) |
| `Resources` | [D-023](decisions/D-023-validate-references-lists-and-language-values-by-their-own-rules.md), [D-053](decisions/D-053-map-undefined-client-members-through-named-agreements.md) |
| `Rest` | [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md), [D-055](decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md) |
| `Search` | [D-008](decisions/D-008-keep-rfc-7644-index-pagination-next-to-cursors.md), [D-027](decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md), [D-034](decisions/D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md), [D-036](decisions/D-036-define-cursor-pagination-rules-left-open-by-rfc-9865.md), [D-042](decisions/D-042-search-the-whole-inventory-when-the-host-passes-no-search-grant.md), [D-061](decisions/D-061-refuse-personal-data-in-get-filters.md) |
| `SearchRate` | [D-030](decisions/D-030-limit-searches-with-coordinated-token-buckets.md), [D-032](decisions/D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md) |

It builds on `Doka.Scim`. Its areas refer to each other because one operation
passes most of them. The operations of `Provisioning`, `Search`, `Bulk`, `Rest`,
`Imports` and `Async` depend on no transport.

#### Doka.AspNetCore.Scim

```mermaid
flowchart LR
  accTitle: Areas of Doka.AspNetCore.Scim
  accDescr: The areas of Doka.AspNetCore.Scim and which area depends on which.
  area__root_["(root)"]
  area_Accounts["Accounts"]
  area_Admission["Admission"]
  area_Async["Async"]
  area_Bulk["Bulk"]
  area_Conditions["Conditions"]
  area_Credentials["Credentials"]
  area_Delivery["Delivery"]
  area_Events["Events"]
  area_Hosting["Hosting"]
  area_Journal["Journal"]
  area_Provisioning["Provisioning"]
  area_Rest["Rest"]
  area_Search["Search"]
  area_SearchRate["SearchRate"]
  area_Telemetry["Telemetry"]
  area_Transport["Transport"]
  area__root_ --> area_Accounts
  area__root_ --> area_Admission
  area__root_ --> area_Async
  area__root_ --> area_Bulk
  area__root_ --> area_Conditions
  area__root_ --> area_Credentials
  area__root_ --> area_Delivery
  area__root_ --> area_Events
  area__root_ --> area_Hosting
  area__root_ --> area_Journal
  area__root_ --> area_Provisioning
  area__root_ --> area_Rest
  area__root_ --> area_Search
  area_Admission --> area_Provisioning
  area_Async --> area__root_
  area_Async --> area_Admission
  area_Async --> area_Conditions
  area_Async --> area_Hosting
  area_Async --> area_Provisioning
  area_Async --> area_Telemetry
  area_Bulk --> area__root_
  area_Bulk --> area_Admission
  area_Bulk --> area_Async
  area_Bulk --> area_Hosting
  area_Bulk --> area_Provisioning
  area_Bulk --> area_Transport
  area_Conditions --> area__root_
  area_Delivery --> area_Hosting
  area_Events --> area__root_
  area_Events --> area_Hosting
  area_Events --> area_Provisioning
  area_Events --> area_Telemetry
  area_Hosting --> area__root_
  area_Hosting --> area_Delivery
  area_Hosting --> area_Events
  area_Hosting --> area_Provisioning
  area_Provisioning --> area__root_
  area_Provisioning --> area_Admission
  area_Provisioning --> area_Async
  area_Provisioning --> area_Conditions
  area_Provisioning --> area_Hosting
  area_Provisioning --> area_Search
  area_Provisioning --> area_Transport
  area_Rest --> area__root_
  area_Rest --> area_Admission
  area_Rest --> area_Conditions
  area_Rest --> area_Hosting
  area_Rest --> area_Provisioning
  area_Rest --> area_Search
  area_Rest --> area_SearchRate
  area_Rest --> area_Transport
  area_Search --> area__root_
  area_Search --> area_Admission
  area_Search --> area_Conditions
  area_Search --> area_Hosting
  area_Search --> area_Provisioning
  area_Search --> area_SearchRate
  area_Search --> area_Transport
  area_SearchRate --> area_Search
```

| Area | Uses |
| --- | --- |
| `(root)` | `Accounts`, `Admission`, `Async`, `Bulk`, `Conditions`, `Credentials`, `Delivery`, `Events`, `Hosting`, `Journal`, `Provisioning`, `Rest`, `Search` |
| `Accounts` | - |
| `Admission` | `Provisioning` |
| `Async` | `(root)`, `Admission`, `Conditions`, `Hosting`, `Provisioning`, `Telemetry` |
| `Bulk` | `(root)`, `Admission`, `Async`, `Hosting`, `Provisioning`, `Transport` |
| `Conditions` | `(root)` |
| `Credentials` | - |
| `Delivery` | `Hosting` |
| `Events` | `(root)`, `Hosting`, `Provisioning`, `Telemetry` |
| `Hosting` | `(root)`, `Delivery`, `Events`, `Provisioning` |
| `Journal` | - |
| `Provisioning` | `(root)`, `Admission`, `Async`, `Conditions`, `Hosting`, `Search`, `Transport` |
| `Rest` | `(root)`, `Admission`, `Conditions`, `Hosting`, `Provisioning`, `Search`, `SearchRate`, `Transport` |
| `Search` | `(root)`, `Admission`, `Conditions`, `Hosting`, `Provisioning`, `SearchRate`, `Transport` |
| `SearchRate` | `Search` |
| `Telemetry` | - |
| `Transport` | - |

| Area | Decisions |
| --- | --- |
| `(root)` | [D-020](decisions/D-020-accept-both-json-media-types-and-read-every-body-as-utf-8.md), [D-021](decisions/D-021-answer-unsupported-methods-paths-and-capabilities-with-scim-errors.md), [D-046](decisions/D-046-publish-service-provider-config-anonymously-and-protect-schemas-and-resource-types.md), [D-062](decisions/D-062-publish-the-mounted-endpoints-as-default-catalog.md) |
| `Accounts` | - |
| `Admission` | - |
| `Async` | - |
| `Bulk` | [D-016](decisions/D-016-admit-each-logical-operation-and-bound-the-optional-wait.md), [D-017](decisions/D-017-return-permitted-success-bodies-by-default.md) |
| `Conditions` | [D-037](decisions/D-037-confirm-proven-repeats-of-conditional-writes.md) |
| `Credentials` | [D-035](decisions/D-035-keep-protected-password-search-state-in-the-ef-store.md) |
| `Delivery` | - |
| `Events` | [D-048](decisions/D-048-publish-full-events-as-processed-and-signal-lifecycle-only-from-confirmed-effects.md) |
| `Hosting` | [D-006](decisions/D-006-rely-on-kestrel-for-slow-request-bodies.md), [D-021](decisions/D-021-answer-unsupported-methods-paths-and-capabilities-with-scim-errors.md), [D-040](decisions/D-040-share-audit-transport-and-transfer-duties-with-the-host.md), [D-053](decisions/D-053-map-undefined-client-members-through-named-agreements.md) |
| `Journal` | - |
| `Provisioning` | [D-047](decisions/D-047-process-me-requests-directly-with-a-host-bound-subject.md), [D-057](decisions/D-057-run-every-channel-through-one-scim-pipeline-without-http.md) |
| `Rest` | - |
| `Search` | - |
| `SearchRate` | - |
| `Telemetry` | [D-013](decisions/D-013-publish-telemetry-through-net-sources-and-continue-handed-over-traces.md) |
| `Transport` | - |

It builds on `Doka.Scim.Protocol` and turns HTTP requests into its operations.
It reaches a store only through the contracts of that package.

#### Doka.EntityFrameworkCore.Scim

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Scim
  accDescr: The areas of Doka.EntityFrameworkCore.Scim and which area depends on which.
  area__root_["(root)"]
  area_Accounts["Accounts"]
  area_Admission["Admission"]
  area_Async["Async"]
  area_Attributes["Attributes"]
  area_Collation["Collation"]
  area_Compatibility["Compatibility"]
  area_Credentials["Credentials"]
  area_Cursors["Cursors"]
  area_Delivery["Delivery"]
  area_Devices["Devices"]
  area_EndpointServices["EndpointServices"]
  area_Engines["Engines"]
  area_Events["Events"]
  area_Imports["Imports"]
  area_Journal["Journal"]
  area_Mappings["Mappings"]
  area_Memberships["Memberships"]
  area_Profiles["Profiles"]
  area_Properties["Properties"]
  area_Provisioning["Provisioning"]
  area_Queries["Queries"]
  area_Recovery["Recovery"]
  area_Rest["Rest"]
  area_SearchRate["SearchRate"]
  area_Telemetry["Telemetry"]
  area__root_ --> area_Accounts
  area__root_ --> area_Admission
  area__root_ --> area_Async
  area__root_ --> area_Collation
  area__root_ --> area_Compatibility
  area__root_ --> area_Credentials
  area__root_ --> area_Cursors
  area__root_ --> area_Delivery
  area__root_ --> area_Devices
  area__root_ --> area_Engines
  area__root_ --> area_Events
  area__root_ --> area_Journal
  area__root_ --> area_Memberships
  area__root_ --> area_Provisioning
  area__root_ --> area_Queries
  area__root_ --> area_Recovery
  area__root_ --> area_Rest
  area__root_ --> area_SearchRate
  area_Accounts --> area__root_
  area_Accounts --> area_Credentials
  area_Accounts --> area_Delivery
  area_Accounts --> area_Engines
  area_Accounts --> area_Journal
  area_Accounts --> area_Mappings
  area_Accounts --> area_Memberships
  area_Accounts --> area_Profiles
  area_Accounts --> area_Provisioning
  area_Accounts --> area_Queries
  area_Accounts --> area_Recovery
  area_Admission --> area__root_
  area_Admission --> area_Accounts
  area_Admission --> area_Attributes
  area_Admission --> area_Provisioning
  area_Admission --> area_Queries
  area_Async --> area__root_
  area_Async --> area_Accounts
  area_Async --> area_Engines
  area_Async --> area_Events
  area_Async --> area_Provisioning
  area_Async --> area_Telemetry
  area_Attributes --> area__root_
  area_Attributes --> area_Collation
  area_Attributes --> area_Credentials
  area_Attributes --> area_Devices
  area_Attributes --> area_Engines
  area_Attributes --> area_Journal
  area_Attributes --> area_Provisioning
  area_Attributes --> area_Queries
  area_Collation --> area__root_
  area_Collation --> area_Attributes
  area_Collation --> area_Compatibility
  area_Collation --> area_Engines
  area_Collation --> area_Memberships
  area_Collation --> area_Provisioning
  area_Collation --> area_Queries
  area_Collation --> area_Telemetry
  area_Compatibility --> area__root_
  area_Compatibility --> area_Accounts
  area_Compatibility --> area_Attributes
  area_Compatibility --> area_Engines
  area_Compatibility --> area_Journal
  area_Compatibility --> area_Memberships
  area_Compatibility --> area_Provisioning
  area_Compatibility --> area_Queries
  area_Credentials --> area__root_
  area_Credentials --> area_Accounts
  area_Credentials --> area_Async
  area_Credentials --> area_Attributes
  area_Credentials --> area_Delivery
  area_Credentials --> area_Devices
  area_Credentials --> area_Mappings
  area_Credentials --> area_Memberships
  area_Credentials --> area_Provisioning
  area_Credentials --> area_Queries
  area_Cursors --> area__root_
  area_Cursors --> area_Provisioning
  area_Delivery --> area__root_
  area_Delivery --> area_Accounts
  area_Delivery --> area_Engines
  area_Delivery --> area_Mappings
  area_Delivery --> area_Profiles
  area_Delivery --> area_Provisioning
  area_Delivery --> area_Queries
  area_Delivery --> area_Recovery
  area_Delivery --> area_Telemetry
  area_Devices --> area__root_
  area_Devices --> area_Accounts
  area_Devices --> area_Attributes
  area_Devices --> area_Compatibility
  area_Devices --> area_Credentials
  area_Devices --> area_Delivery
  area_Devices --> area_Engines
  area_Devices --> area_Journal
  area_Devices --> area_Mappings
  area_Devices --> area_Provisioning
  area_Devices --> area_Queries
  area_EndpointServices --> area__root_
  area_EndpointServices --> area_Attributes
  area_EndpointServices --> area_Credentials
  area_EndpointServices --> area_Provisioning
  area_Engines --> area__root_
  area_Events --> area__root_
  area_Events --> area_Accounts
  area_Events --> area_Engines
  area_Events --> area_Memberships
  area_Events --> area_Provisioning
  area_Events --> area_Telemetry
  area_Journal --> area__root_
  area_Journal --> area_Accounts
  area_Journal --> area_Provisioning
  area_Journal --> area_Queries
  area_Mappings --> area__root_
  area_Mappings --> area_Accounts
  area_Mappings --> area_Profiles
  area_Mappings --> area_Provisioning
  area_Mappings --> area_Queries
  area_Memberships --> area__root_
  area_Memberships --> area_Collation
  area_Memberships --> area_Journal
  area_Memberships --> area_Provisioning
  area_Memberships --> area_Queries
  area_Profiles --> area__root_
  area_Profiles --> area_Accounts
  area_Profiles --> area_Attributes
  area_Profiles --> area_Credentials
  area_Profiles --> area_Mappings
  area_Profiles --> area_Provisioning
  area_Profiles --> area_Queries
  area_Provisioning --> area__root_
  area_Provisioning --> area_Accounts
  area_Provisioning --> area_Async
  area_Provisioning --> area_Attributes
  area_Provisioning --> area_Collation
  area_Provisioning --> area_Compatibility
  area_Provisioning --> area_Credentials
  area_Provisioning --> area_Delivery
  area_Provisioning --> area_Devices
  area_Provisioning --> area_Engines
  area_Provisioning --> area_Events
  area_Provisioning --> area_Journal
  area_Provisioning --> area_Mappings
  area_Provisioning --> area_Memberships
  area_Provisioning --> area_Queries
  area_Provisioning --> area_Recovery
  area_Provisioning --> area_Rest
  area_Provisioning --> area_Telemetry
  area_Queries --> area__root_
  area_Queries --> area_Attributes
  area_Queries --> area_Collation
  area_Queries --> area_Compatibility
  area_Queries --> area_Credentials
  area_Queries --> area_Devices
  area_Queries --> area_Engines
  area_Queries --> area_Memberships
  area_Queries --> area_Provisioning
  area_Queries --> area_Telemetry
  area_Recovery --> area__root_
  area_Recovery --> area_Accounts
  area_Recovery --> area_Provisioning
  area_Rest --> area__root_
  area_Rest --> area_Provisioning
  area_SearchRate --> area__root_
  area_SearchRate --> area_Provisioning
  area_Telemetry --> area__root_
```

| Area | Uses |
| --- | --- |
| `(root)` | `Accounts`, `Admission`, `Async`, `Collation`, `Compatibility`, `Credentials`, `Cursors`, `Delivery`, `Devices`, `Engines`, `Events`, `Journal`, `Memberships`, `Provisioning`, `Queries`, `Recovery`, `Rest`, `SearchRate` |
| `Accounts` | `(root)`, `Credentials`, `Delivery`, `Engines`, `Journal`, `Mappings`, `Memberships`, `Profiles`, `Provisioning`, `Queries`, `Recovery` |
| `Admission` | `(root)`, `Accounts`, `Attributes`, `Provisioning`, `Queries` |
| `Async` | `(root)`, `Accounts`, `Engines`, `Events`, `Provisioning`, `Telemetry` |
| `Attributes` | `(root)`, `Collation`, `Credentials`, `Devices`, `Engines`, `Journal`, `Provisioning`, `Queries` |
| `Collation` | `(root)`, `Attributes`, `Compatibility`, `Engines`, `Memberships`, `Provisioning`, `Queries`, `Telemetry` |
| `Compatibility` | `(root)`, `Accounts`, `Attributes`, `Engines`, `Journal`, `Memberships`, `Provisioning`, `Queries` |
| `Credentials` | `(root)`, `Accounts`, `Async`, `Attributes`, `Delivery`, `Devices`, `Mappings`, `Memberships`, `Provisioning`, `Queries` |
| `Cursors` | `(root)`, `Provisioning` |
| `Delivery` | `(root)`, `Accounts`, `Engines`, `Mappings`, `Profiles`, `Provisioning`, `Queries`, `Recovery`, `Telemetry` |
| `Devices` | `(root)`, `Accounts`, `Attributes`, `Compatibility`, `Credentials`, `Delivery`, `Engines`, `Journal`, `Mappings`, `Provisioning`, `Queries` |
| `EndpointServices` | `(root)`, `Attributes`, `Credentials`, `Provisioning` |
| `Engines` | `(root)` |
| `Events` | `(root)`, `Accounts`, `Engines`, `Memberships`, `Provisioning`, `Telemetry` |
| `Imports` | - |
| `Journal` | `(root)`, `Accounts`, `Provisioning`, `Queries` |
| `Mappings` | `(root)`, `Accounts`, `Profiles`, `Provisioning`, `Queries` |
| `Memberships` | `(root)`, `Collation`, `Journal`, `Provisioning`, `Queries` |
| `Profiles` | `(root)`, `Accounts`, `Attributes`, `Credentials`, `Mappings`, `Provisioning`, `Queries` |
| `Properties` | - |
| `Provisioning` | `(root)`, `Accounts`, `Async`, `Attributes`, `Collation`, `Compatibility`, `Credentials`, `Delivery`, `Devices`, `Engines`, `Events`, `Journal`, `Mappings`, `Memberships`, `Queries`, `Recovery`, `Rest`, `Telemetry` |
| `Queries` | `(root)`, `Attributes`, `Collation`, `Compatibility`, `Credentials`, `Devices`, `Engines`, `Memberships`, `Provisioning`, `Telemetry` |
| `Recovery` | `(root)`, `Accounts`, `Provisioning` |
| `Rest` | `(root)`, `Provisioning` |
| `SearchRate` | `(root)`, `Provisioning` |
| `Telemetry` | `(root)` |

| Area | Decisions |
| --- | --- |
| `(root)` | [D-002](decisions/D-002-persist-resources-in-the-host-dbcontext.md), [D-041](decisions/D-041-declare-utf8mb4-on-every-scim-table-of-mariadb-and-mysql.md), [D-052](decisions/D-052-write-group-memberships-through-the-graph-write-path.md) |
| `Accounts` | [D-019](decisions/D-019-keep-account-status-rights-and-overrides-under-explicit-defaults.md), [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md) |
| `Admission` | [D-003](decisions/D-003-admit-work-per-host-with-an-optional-shared-budget.md), [D-005](decisions/D-005-run-bulk-operations-in-request-order-unless-proven-independent.md) |
| `Async` | - |
| `Attributes` | - |
| `Collation` | - |
| `Compatibility` | [D-027](decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md) |
| `Credentials` | [D-014](decisions/D-014-derive-argon2id-password-verifiers-with-bouncycastle.md), [D-029](decisions/D-029-check-new-passwords-against-length-and-an-offline-blocklist.md), [D-033](decisions/D-033-store-structured-argon2id-verifiers-with-an-optional-host-pepper.md) |
| `Cursors` | [D-034](decisions/D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md) |
| `Delivery` | [D-038](decisions/D-038-recover-blocked-security-relevant-deliveries-and-escalate.md), [D-041](decisions/D-041-declare-utf8mb4-on-every-scim-table-of-mariadb-and-mysql.md) |
| `Devices` | - |
| `EndpointServices` | [D-026](decisions/D-026-bind-device-service-access-to-one-authorized-enrollment.md) |
| `Engines` | [D-011](decisions/D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md) |
| `Events` | [D-012](decisions/D-012-assign-the-set-feed-order-after-the-publication-commits.md) |
| `Imports` | - |
| `Journal` | - |
| `Mappings` | - |
| `Memberships` | [D-052](decisions/D-052-write-group-memberships-through-the-graph-write-path.md) |
| `Profiles` | - |
| `Properties` | - |
| `Provisioning` | [D-002](decisions/D-002-persist-resources-in-the-host-dbcontext.md), [D-008](decisions/D-008-keep-rfc-7644-index-pagination-next-to-cursors.md), [D-010](decisions/D-010-run-provider-units-through-the-host-execution-strategy.md), [D-011](decisions/D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md), [D-052](decisions/D-052-write-group-memberships-through-the-graph-write-path.md), [D-053](decisions/D-053-map-undefined-client-members-through-named-agreements.md), [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md), [D-055](decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md), [D-056](decisions/D-056-version-each-resource-per-channel.md) |
| `Queries` | [D-008](decisions/D-008-keep-rfc-7644-index-pagination-next-to-cursors.md), [D-009](decisions/D-009-version-each-authorized-representation.md), [D-056](decisions/D-056-version-each-resource-per-channel.md) |
| `Recovery` | - |
| `Rest` | [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md) |
| `SearchRate` | - |
| `Telemetry` | [D-013](decisions/D-013-publish-telemetry-through-net-sources-and-continue-handed-over-traces.md) |

It builds on `Doka.Scim.Protocol` and on Doka.EntityFrameworkCore.Graph, which
holds the group memberships. `Provisioning` runs the store unit; the other
areas add their rows to it. `Engines` holds the differences between the
database engines.

#### Doka.EntityFrameworkCore.Scim.MySql

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Scim.MySql
  accDescr: The areas of Doka.EntityFrameworkCore.Scim.MySql and which area depends on which.
  area__root_["(root)"]
  area_Properties["Properties"]
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Properties` | - |

| Area | Decisions |
| --- | --- |
| `(root)` | [D-002](decisions/D-002-persist-resources-in-the-host-dbcontext.md), [D-052](decisions/D-052-write-group-memberships-through-the-graph-write-path.md) |
| `Properties` | - |

It registers the store on the EF provider and the membership graph of MariaDB
and MySQL.

#### Doka.EntityFrameworkCore.Scim.PostgreSql

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Scim.PostgreSql
  accDescr: The areas of Doka.EntityFrameworkCore.Scim.PostgreSql and which area depends on which.
  area__root_["(root)"]
  area_Properties["Properties"]
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Properties` | - |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Properties` | - |

It registers the store on the EF provider and the membership graph of
PostgreSQL.

#### Doka.EntityFrameworkCore.Scim.Sqlite

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Scim.Sqlite
  accDescr: The areas of Doka.EntityFrameworkCore.Scim.Sqlite and which area depends on which.
  area__root_["(root)"]
  area_Properties["Properties"]
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Properties` | - |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Properties` | - |

It registers the store on the EF provider and the membership graph of SQLite.

#### Doka.EntityFrameworkCore.Scim.SqlServer

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.Scim.SqlServer
  accDescr: The areas of Doka.EntityFrameworkCore.Scim.SqlServer and which area depends on which.
  area__root_["(root)"]
```

| Area | Uses |
| --- | --- |
| `(root)` | - |

| Area | Decisions |
| --- | --- |
| `(root)` | - |

It registers the store on the EF provider and the membership graph of SQL
Server.

#### Doka.Scim.Testing

```mermaid
flowchart LR
  accTitle: Areas of Doka.Scim.Testing
  accDescr: The areas of Doka.Scim.Testing and which area depends on which.
  area__root_["(root)"]
```

| Area | Uses |
| --- | --- |
| `(root)` | - |

| Area | Decisions |
| --- | --- |
| `(root)` | - |

It starts an application on a loopback port and creates synthetic requests. It
is meant for tests only.

### Test responsibilities and fixture ownership

```mermaid
flowchart LR
  accTitle: Verification
  accDescr: The packages that verify shipped packages, and the shipped packages their code depends on.
  pkg_Doka_AspNetCore_Scim["Doka.AspNetCore.Scim"]
  pkg_Doka_AspNetCore_Scim_Tests["Doka.AspNetCore.Scim.Tests"]
  pkg_Doka_EntityFrameworkCore_Scim["Doka.EntityFrameworkCore.Scim"]
  pkg_Doka_EntityFrameworkCore_Scim_MySql["Doka.EntityFrameworkCore.Scim.MySql"]
  pkg_Doka_EntityFrameworkCore_Scim_MySql_Tests["Doka.EntityFrameworkCore.Scim.MySql.Tests"]
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql["Doka.EntityFrameworkCore.Scim.PostgreSql"]
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql_Tests["Doka.EntityFrameworkCore.Scim.PostgreSql.Tests"]
  pkg_Doka_EntityFrameworkCore_Scim_Specification["Doka.EntityFrameworkCore.Scim.Specification"]
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer["Doka.EntityFrameworkCore.Scim.SqlServer"]
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer_Tests["Doka.EntityFrameworkCore.Scim.SqlServer.Tests"]
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite["Doka.EntityFrameworkCore.Scim.Sqlite"]
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite_Tests["Doka.EntityFrameworkCore.Scim.Sqlite.Tests"]
  pkg_Doka_EntityFrameworkCore_Scim_Tests["Doka.EntityFrameworkCore.Scim.Tests"]
  pkg_Doka_Scim["Doka.Scim"]
  pkg_Doka_Scim_Accounts["Doka.Scim.Accounts"]
  pkg_Doka_Scim_Benchmarks["Doka.Scim.Benchmarks"]
  pkg_Doka_Scim_Conformance_Tests["Doka.Scim.Conformance.Tests"]
  pkg_Doka_Scim_Protocol["Doka.Scim.Protocol"]
  pkg_Doka_Scim_Protocol_Tests["Doka.Scim.Protocol.Tests"]
  pkg_Doka_Scim_ReferenceHost["Doka.Scim.ReferenceHost"]
  pkg_Doka_Scim_Testing["Doka.Scim.Testing"]
  pkg_Doka_Scim_Tests["Doka.Scim.Tests"]
  pkg_Doka_AspNetCore_Scim_Tests --> pkg_Doka_AspNetCore_Scim
  pkg_Doka_AspNetCore_Scim_Tests --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_AspNetCore_Scim_Tests --> pkg_Doka_EntityFrameworkCore_Scim_Sqlite
  pkg_Doka_AspNetCore_Scim_Tests --> pkg_Doka_Scim
  pkg_Doka_AspNetCore_Scim_Tests --> pkg_Doka_Scim_Protocol
  pkg_Doka_AspNetCore_Scim_Tests --> pkg_Doka_Scim_Testing
  pkg_Doka_EntityFrameworkCore_Scim_MySql_Tests --> pkg_Doka_AspNetCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_MySql_Tests --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_MySql_Tests --> pkg_Doka_EntityFrameworkCore_Scim_MySql
  pkg_Doka_EntityFrameworkCore_Scim_MySql_Tests --> pkg_Doka_EntityFrameworkCore_Scim_Sqlite
  pkg_Doka_EntityFrameworkCore_Scim_MySql_Tests --> pkg_Doka_Scim
  pkg_Doka_EntityFrameworkCore_Scim_MySql_Tests --> pkg_Doka_Scim_Protocol
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql_Tests --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql_Tests --> pkg_Doka_EntityFrameworkCore_Scim_PostgreSql
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql_Tests --> pkg_Doka_Scim
  pkg_Doka_EntityFrameworkCore_Scim_PostgreSql_Tests --> pkg_Doka_Scim_Protocol
  pkg_Doka_EntityFrameworkCore_Scim_Specification --> pkg_Doka_AspNetCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_Specification --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_Specification --> pkg_Doka_Scim
  pkg_Doka_EntityFrameworkCore_Scim_Specification --> pkg_Doka_Scim_Protocol
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer_Tests --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer_Tests --> pkg_Doka_EntityFrameworkCore_Scim_SqlServer
  pkg_Doka_EntityFrameworkCore_Scim_SqlServer_Tests --> pkg_Doka_Scim_Protocol
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite_Tests --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite_Tests --> pkg_Doka_EntityFrameworkCore_Scim_Sqlite
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite_Tests --> pkg_Doka_Scim
  pkg_Doka_EntityFrameworkCore_Scim_Sqlite_Tests --> pkg_Doka_Scim_Protocol
  pkg_Doka_EntityFrameworkCore_Scim_Tests --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_EntityFrameworkCore_Scim_Tests --> pkg_Doka_Scim
  pkg_Doka_EntityFrameworkCore_Scim_Tests --> pkg_Doka_Scim_Protocol
  pkg_Doka_Scim_Accounts --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_Scim_Accounts --> pkg_Doka_EntityFrameworkCore_Scim_MySql
  pkg_Doka_Scim_Accounts --> pkg_Doka_EntityFrameworkCore_Scim_PostgreSql
  pkg_Doka_Scim_Accounts --> pkg_Doka_EntityFrameworkCore_Scim_SqlServer
  pkg_Doka_Scim_Accounts --> pkg_Doka_EntityFrameworkCore_Scim_Sqlite
  pkg_Doka_Scim_Accounts --> pkg_Doka_Scim
  pkg_Doka_Scim_Accounts --> pkg_Doka_Scim_Protocol
  pkg_Doka_Scim_Benchmarks --> pkg_Doka_Scim_Protocol
  pkg_Doka_Scim_Protocol_Tests --> pkg_Doka_Scim
  pkg_Doka_Scim_Protocol_Tests --> pkg_Doka_Scim_Protocol
  pkg_Doka_Scim_ReferenceHost --> pkg_Doka_AspNetCore_Scim
  pkg_Doka_Scim_ReferenceHost --> pkg_Doka_EntityFrameworkCore_Scim
  pkg_Doka_Scim_ReferenceHost --> pkg_Doka_EntityFrameworkCore_Scim_MySql
  pkg_Doka_Scim_ReferenceHost --> pkg_Doka_Scim
  pkg_Doka_Scim_ReferenceHost --> pkg_Doka_Scim_Protocol
  pkg_Doka_Scim_Tests --> pkg_Doka_Scim
```

| Project | Verifies | Owns |
| --- | --- | --- |
| `Doka.Scim.Tests` | Schemas, descriptors and string rules | - |
| `Doka.Scim.Protocol.Tests` | The pipeline without a transport or a database | - |
| `Doka.AspNetCore.Scim.Tests` | The HTTP endpoints on SQLite, and `Doka.Scim.Testing` | The HTTP hosts of its cases |
| `Doka.EntityFrameworkCore.Scim.Tests` | The parts of the store that do not depend on an engine | - |
| `Doka.EntityFrameworkCore.Scim.Specification` | The store cases that every engine runs | `ScimAdapterHost`, `ScimTestDatabase` and the shared cases |
| `Doka.EntityFrameworkCore.Scim.MySql.Tests` | The shared cases on MariaDB and MySQL, and the reference host | `MySqlServer`, `MySqlDatabasePool` |
| `Doka.EntityFrameworkCore.Scim.PostgreSql.Tests` | The shared cases on PostgreSQL | `PostgreSqlServer` |
| `Doka.EntityFrameworkCore.Scim.Sqlite.Tests` | The shared cases on SQLite | `SqliteServer` |
| `Doka.EntityFrameworkCore.Scim.SqlServer.Tests` | The shared cases on SQL Server | `SqlServerServer` |
| `Doka.Scim.Conformance.Tests` | The statement catalog against the test inventory | - |

`tests/Shared/Database` owns the container start and the image selection of the
MySQL, PostgreSQL and SQL Server projects. `eng/package-consumer` qualifies the
packed packages in a separate host with its own package cache and database.

## Architectural invariants

1. `Doka.Scim` does not use `Doka.Scim.Protocol`.
2. `Doka.Scim.Protocol` does not use `Doka.AspNetCore.Scim`.
3. `Doka.Scim.Protocol` does not use `Doka.EntityFrameworkCore.Scim`.
4. `Doka.AspNetCore.Scim` does not use `Doka.EntityFrameworkCore.Scim`.
5. `Doka.EntityFrameworkCore.Scim` does not use `Doka.AspNetCore.Scim`.
6. `Doka.EntityFrameworkCore.Scim` does not use `Doka.EntityFrameworkCore.Scim.MySql`.
7. `Doka.EntityFrameworkCore.Scim` does not use `Doka.EntityFrameworkCore.Scim.PostgreSql`.
8. `Doka.EntityFrameworkCore.Scim` does not use `Doka.EntityFrameworkCore.Scim.Sqlite`.
9. `Doka.EntityFrameworkCore.Scim` does not use `Doka.EntityFrameworkCore.Scim.SqlServer`.
10. `Doka.Scim.Protocol/Filters` does not use `Doka.Scim.Protocol/Provisioning`.
11. `Doka.EntityFrameworkCore.Scim/Engines` does not use `Doka.EntityFrameworkCore.Scim/Provisioning`.
12. Every channel changes resources through the operations of
    `Doka.Scim.Protocol`; no channel writes to the store on its own path.
13. A change and everything it causes are committed in one transaction, and
    nothing is sent before that commit.
14. An attempt whose commit outcome is unknown is never repeated.
15. The provider never joins an open transaction or unsaved changes of the host.

## Related documentation

- [Architecture decisions](decisions/README.md): the reasons behind the design.
- [D-002](decisions/D-002-persist-resources-in-the-host-dbcontext.md): the
  store in the DbContext of the host.
- [D-052](decisions/D-052-write-group-memberships-through-the-graph-write-path.md):
  group memberships in the graph.
- [D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md):
  channels as configured clients.
- [Transactions](reference/transactions.md): isolation and repetition per
  engine.
- [Extension points](reference/extension-points.md): the contracts a host can
  implement.
- [Test the application against an isolated host](guides/testing.md) and the
  other guides in the [documentation index](README.md).
