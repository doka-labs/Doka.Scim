# Bulk operations and admission

This reference describes the limits and results of `POST /Bulk` and the
admission budget every operation draws on. [Bulk and asynchronous
requests](../architecture/bulk-and-async.md) explains the order of operations
with diagrams.

## Limits of a Bulk request

`MapScimProvider` maps `POST /Bulk`. The caller's trusted `ScimDiscoveryAccess`
supplies the transaction scope, provisionable resource types and external
address. Every operation obtains its ordinary provisioning grant and uses the
same resource service as its corresponding single-resource request.

Bulk is active without further registration and accepts 1000 operations and
10485760 bytes per request. A registered `ScimBulkOptions` changes these limits
for the host.

A connection's `ScimServiceCapabilities` can lower them with `bulkMaxOperations`
and `bulkMaxPayloadSize`; the lower value of host and connection is enforced and
published in `bulk.maxOperations` and `bulk.maxPayloadSize`. A request with one
operation or one byte more returns HTTP 413.

Passing zero for either limit is the one switch that turns Bulk off for that
connection: `POST /Bulk` returns HTTP 501 and discovery publishes
`bulk.supported: false` with zero limits. Combining a zero limit with a positive
one is rejected when the descriptor is created. [RFC 7644 section
3.7.4](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7.4)

## Result bodies

The success body comes from the operation's authorized response projection.
`ScimBulkOptions.IncludeSuccessResponses` controls resource bodies in a
BulkResponse, including a BulkResponse returned within the client's wait
interval. `ScimAsyncOptions.IncludeSuccessBody` controls resource bodies in
signed completion events for both individual and Bulk writes. Both default to
true. For example, a host can return compact Bulk responses while supplying the
authorized resource to its completion-event receiver.

For a Bulk request, `POST /Bulk?attributes=id,displayName` selects the fields of
each successful resource representation. `excludedAttributes` omits fields from
the default representation. The same selection applies to an asynchronous
completion after a host restart. Each result retains its operation status and
Bulk metadata, and failures carry the SCIM error representation.

## References between operations

A PATCH inside a Bulk request can select a group member by a temporary reference
such as `members[$ref eq "bulkId:newUser"]`. The planner resolves the referenced
create before applying the selector. It substitutes the resource location for a
reference field and the resource ID for `members.value`. A text field keeps its
literal value.

When create operations refer to each other, the Bulk planner reserves their
final IDs and resolves their typed references together. With the EF store, only
the mutually dependent creates share a database commit. A failed component rolls
back its resource writes, membership changes and journal entries.

The async worker uses the same component and its originally reserved subject
IDs. Custom resource services supporting circular creation implement
`IScimBulkCycleStore`. [RFC 7644 section
3.7.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7.1)

## Error threshold

Independent operations keep their individual results and follow `failOnErrors`.
Once the error threshold is reached, no remaining operation is run. Each is
reported in the response with HTTP 424, no `scimType` and the detail "The Bulk
error threshold was reached before this operation."

RFC 7644 section 3.7 describes failing the remaining operations, while the
example in section 3.7.3 returns only the error and the results before it; the
provider reports the remaining operations so that every operation of the request
has a result. [RFC 7644 section
3.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7)

## Parallel pairs

`ScimBulkOptions.ForceSerial` disables parallel dispatch. Automatic pair
execution requires both a scoped writer independence proof and an active
`IScimBulkHostIsolation` guard covering external authorization and effects
through completion.

The built-in EF proof covers existing Users' `displayName` PATCHes on
mapping-free writers with separate contexts and connections. Under the guard it
checks both users' manager assignments in the request inventory. A manager and
employee run in request order, as do pairs whose stored reference lacks a proven
local target. The host guard must keep both manager assignments stable through
both commits.

Pairs run only where independence is proven. A writer with any
`IScimResourceMapping`, `IScimMembershipMapping` or `IScimCreateMapping` keeps
every Bulk request serial. This includes a mapping registered with
`AddScimSharedTransactionMapping` and durable delivery registered with
`AddScimTargetDelivery`. It also applies to resource types the mapping does not
serve, because the built-in proof cannot know the effects of host code. A
replaced `IScimUserNamePreparation`, contexts that share one connection, and a
writer with tracked rows or an open transaction keep the request serial as well.

The built-in proof grants pairs only with the SQLite adapter and the MariaDB and
MySQL adapter. With them, two overlapping writes to one inventory never end each
other. SQLite lets the second wait for the first. MariaDB and MySQL write the
disjoint rows of the two users and let the second wait at an existing
compatibility fence row. With PostgreSQL one of two overlapping writes to one
inventory loses its commit, and SQL Server is not qualified. With these adapters
every Bulk request runs in request order.

A host that needs pairs with such writers registers its own
`IScimResourceService` that implements `IScimBulkResourceIsolation`. The
provider asks the service of the request through `CanExecuteScopedPairAsync` and
passes the services of the two dispatch scopes; true runs the pair, false keeps
request order. True is correct only for effects the host has actually checked
for both operations under its `IScimBulkHostIsolation` guard.

With shared admission, the second operation of a pair takes a `Request` permit
from the shared ledger and returns it with the pair; without a free second
permit both operations run in request order.

A `/Me` operation, a source with an active Entra compatibility binding and
several tenants or sources on one host follow the same rules. A pair only
reaches resources of its caller's inventory. A Bulk request that was accepted
for asynchronous completion never runs pairs: the worker executes its operations
one after the other in dependency order, and each completion stays bound to its
original zero-based index.

## Host transactions

A Bulk request never joins a transaction of the host, because each operation
commits in a unit of work of its own. The provider refuses a request that
arrives while the host holds a transaction on the context of the request or an
ambient `TransactionScope`. The response before the first operation is HTTP 500
with no `scimType` and the detail "A Bulk request cannot run inside a host
transaction."; nothing is written and no permit is taken.

A single create, replace, patch or delete request is refused the same way. This
also applies when the host has unsaved changes on the context of the request;
the detail is "A SCIM write cannot run inside a host transaction or beside
unsaved host changes." Reads are not refused. A custom resource service reports
this state by implementing `IScimHostUnitOfWork`. Host work that has to commit
together with one operation belongs into an `IScimResourceMapping`.

## Lost commit of a pair

The second commit of a pair can be lost, or the host can stop between the two
commits. The committed operation then keeps its resource revision and its
journal entry. Its permit and the host guard are released. The other operation
reports its own HTTP 500, or the request ends without a response. To reconcile,
the client repeats the same Bulk request with the original `version` values and
the operations at their original positions. The host supplies the same
`ScimLogicalWriteIdentity`; see [Repeats of a conditional
write](conditional-requests.md#repeats-of-a-conditional-write).

## Admission budget of a host

`ScimAdmissionOptions` defaults to 32 simultaneous logical operations per
running host. A full host rejects new work with HTTP 503.

The budget belongs to the running host, not to a route group, tenant,
provisioning source, client or service scope: every resource read, search,
write, Bulk request, `/Me` request and discovery request of that host draws on
the same permits. Mapping or registering the provider more than once adds none.
Registering the resource store for a further context adds none either; each
provider service is registered once, so the store registered first keeps serving
the provider. A second host has a budget of its own.

The host reads `ScimAdmissionOptions` when it first needs a permit and keeps
those limits until it stops; replacing the registered options afterwards changes
nothing, so restart the host to apply new limits. No header, query parameter or
body member of a request selects a budget or the Bulk reservation unit.

Discovery counts like any read: `/Schemas`, `/ResourceTypes` and
`/ServiceProviderConfig` hold one permit while the provider asks the access
resolvers and builds the document. They return it before the response is
written. This applies with or without an item and to anonymous and authenticated
callers alike. A full host answers them with the same HTTP 503, and
`AllowWaiting` queues them like other requests. A discovery request that is
challenged for authentication is answered before admission.

Enabling `AllowWaiting` uses a FIFO queue with capacity equal to the active
capacity and at most one second of waiting by default. `NewestFirst` changes the
next waiter on release. Full queues reject newcomers.

`ScimBulkOptions.ReserveSerialRequest` selects one reservation for the whole
serial request.

## Shared admission across hosts

`AddScimSharedAdmission<TContext>()`, registered in each host with the same
database and table prefix, coordinates several hosts. The EF model seeds the
coordination row. `EfScimAdmissionCoordinator<TContext>.ConfigureAsync` changes
the shared policy.

An occupied permit survives process loss. Privileged recovery uses
`GetOutstandingAsync` and `RecoverAsync` after the host verifies completion,
rollback and cleanup for that exact permit and owner. These operational services
belong within the host's administrative boundary.

A host chooses its admission scope when it is built. With the registration it
uses the shared budget for its whole lifetime; without it, it uses its own local
budget. A running host does not switch between the two.

Work admitted by a host without the registration is counted only in that host's
local budget and never appears in the shared ledger. While hosts are being moved
to the shared budget, the shared limit therefore covers only the hosts that
already carry the registration; stop the remaining hosts or let their work
finish before relying on it.

### Waits in shared mode

Waiting in shared mode needs no synchronized clocks. Each host needs only a
steady clock of its own, one that advances at the normal rate. A queued caller
ends at the deadline its own host stored at entry; changing `MaximumWait` or the
order later neither extends nor shortens it. No host judges the deadline of
another host's caller by its own wall clock.

While a host has queued callers it renews a mark in the coordination row. The
interval is one eighth of the wait, at least every second and at most every 50
milliseconds. Another host removes a queued caller only on time it measured
itself. One case is that it saw the same mark unchanged for four renewal
intervals, which means the caller's host stopped. The other is that the wait
left when the mark was written has run out. With the default wait of one second
a stopped host's caller therefore leaves the queue 500 milliseconds after
another host first looks at it. For any configured wait it leaves after four
seconds at the latest.

Until then it keeps its place: under FIFO the callers behind it are not served,
and a request that does not wait is rejected with HTTP 503. Each host counts
from its own first look, so a host that restarts counts anew; a host that keeps
running for the stale time removes the entry. A host loses its queued callers
when other hosts saw its mark unchanged for four renewal intervals, for example
because it could not reach the database. These callers receive HTTP 503.

### Coordinator failures

When the coordinator fails while the provider asks it for a permit, the request
is rejected with HTTP 503. The error has no `scimType` and the detail "The SCIM
operation capacity could not be confirmed." The provider logs warning event
4019. This holds for a database failure of the shared coordinator and for any
      other exception of a coordinator the host registered itself. A cancelled
      wait stays a cancellation. A `ScimProtocolException` the coordinator
      throws, such as its own HTTP 503 for an occupied budget, reaches the
      client unchanged.

Inside Bulk the affected operation receives the error as its own result and the
operations before it keep theirs; when the reservation of `ReserveSerialRequest`
cannot be obtained, the whole Bulk request is rejected and no operation runs.
Reading an asynchronous result is rejected the same way; nothing has started for
that read, so the client can read again later.

An individual request refused this way did not run and can be repeated as it is.
For Bulk the safe repetition depends on where the refusal happened. When the
reservation of `ReserveSerialRequest` was refused, no operation ran and the
whole request can be repeated. When a single operation was refused, the
operations before it may have been applied: inspect each result, keep the
successful operations and their `bulkId` references, and resubmit only the
outstanding operations.

Event 4019 alone does not mean that anything was rolled back. The provider never
falls back to a local budget. When a permit cannot be returned after its
operation finished, the client still receives the result of that operation. The
provider logs warning event 4018, and the permit stays occupied until
`RecoverAsync` releases it.

While the asynchronous worker cannot obtain a permit, it takes no work. It logs
the failed scan as an error and tries again at its next `WorkerInterval`;
accepted operations stay pending and run after the coordinator answers again.

## Snapshots of the budget

Every permit states its use, a `ScimAdmissionUse`. `Request` stands for one
logical operation of an HTTP request and `Worker` for the execution of accepted
asynchronous work. `SerialReservation` stands for the single reservation of a
Bulk request under `ReserveSerialRequest`. The use labels the permit for
diagnosis and never changes its cost; all uses draw on the one budget.

`ScimAdmission.GetSnapshot(services)` returns a `ScimAdmissionSnapshot` of the
host's built-in budget: its capacity, the occupied permits per use and the
number of queued callers. It returns null when the host registered a coordinator
other than `ScimLocalAdmission`. `ScimAdmission.GetSnapshot` reads the built-in
budget only.

In shared mode, `EfScimAdmissionCoordinator<TContext>.GetSnapshotAsync` returns
the same `ScimAdmissionSnapshot` for the shared budget of all hosts: the
configured capacity, the occupied permits per use and the queued callers whose
wait has not ended by the clock of the reading host. `GetOutstandingAsync` lists
every occupied permit of all hosts with its owner, acquisition time and use.

A custom `IScimAdmissionCoordinator` receives the use as the first argument of
`EnterAsync` and `TryEnterAsync`. The snapshots and the list carry no tenant,
source, client or request data. None of them shows accepted asynchronous work
that waits for a worker, because such work holds no permit; the asynchronous
store counts it.
