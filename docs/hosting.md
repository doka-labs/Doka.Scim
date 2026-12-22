# Doka.AspNetCore.Scim

## Schema, resource type and capability discovery

When mounting the full provider, `MapScimProvider` checks the registration
of `IScimResourceService` and of the channels configured with
`AddScimChannels` before adding its endpoints. A missing registration raises
a startup error naming the service and its remedy. The channels authorize
every operation and discovery; a registered `IScimProvisioningAccessResolver`
or `IScimDiscoveryAccessResolver` is optional and may only narrow them
([D-054](decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)). Settings of a single
operation that a channel does not carry, such as a `ScimSearchGrant` with its
search options, `ScimProvisioningAccess.LogicalWrite` or
`ScimProvisioningAccess.PrivateResponseCache`, come from that resolver; where
this page names the resolver for them, a host without one keeps the defaults. A request
whose caller matches more than one channel, matches none, or maps to a
channel of another kind receives HTTP 403, and the provider logs warning
event 4040, 4041 or 4042 with the channel ids but no caller data.
It also checks the host's authentication: the endpoints read the caller from
`HttpContext.User` and challenge anonymous callers through the host's scheme,
so `MapScimProvider` requires the authentication services, at least one
registered scheme, and a default challenge scheme when several schemes are
registered. Every entry point also runs that default challenge once against a
synthetic request while it maps, and refuses to start unless the challenge
answers with HTTP 401 and a `WWW-Authenticate` header: RFC 7644 section 2
requires the provider to name its HTTP authentication schemes there, which a
scheme that redirects to a login page, such as a cookie scheme, cannot do.
[RFC 7644 section 2](https://www.rfc-editor.org/rfc/rfc7644.html#section-2)
On every SCIM endpoint the provider also checks the credentials an authenticated
request presents. A bearer token must carry `iss`, `aud` and an `exp` claim that
lies in the future, allowing five minutes of clock skew, and a token whose issuer
states that no client authentication took place, as Microsoft Entra does with
`appidacr` or `azpacr` set to `0`, is refused. HTTP Basic authentication is
refused unless the caller's channel uses the Okta profile and sets
`AcceptBasicAuthentication`, since Okta offers Basic authentication for its SCIM
connections. A refused request gets the host's challenge with HTTP 401 and a
SCIM error.
[RFC 7644 sections 2, 2.1 and 7.4](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.4),
[RFC 7521 section 5.2](https://www.rfc-editor.org/rfc/rfc7521.html#section-5.2)
The provider does not know which scheme the host uses; the host
names the schemes it accepts in `ScimServiceCapabilities` for
`/ServiceProviderConfig`. A descriptor that names only those schemes leaves
every function active: PATCH, Bulk, filtering, sorting, User password
assignment and entity tags. The host switches a function off explicitly, as
described under "Disabled operations on an active endpoint".
`authenticationSchemes` is a required member of the document and only the
host knows its schemes, so without a descriptor, neither set as
`ScimChannelsBuilder.Capabilities` nor returned by a discovery resolver,
`/ServiceProviderConfig` gets HTTP 404 with a SCIM error while the resource
operations stay active.
[RFC 7643 section 5](https://www.rfc-editor.org/rfc/rfc7643.html#section-5),
[RFC 7644 section 4](https://www.rfc-editor.org/rfc/rfc7644.html#section-4).

The same descriptor carries the links to documentation for the people who
connect a client. Pass `documentation` to `ScimServiceCapabilities` to publish
`documentationUri`, and `Specification` and `Documentation` of each
`ScimAuthenticationScheme` to publish its `specUri` and `documentationUri`.
Relative references resolve against the service root; only `http` and
`https` targets are accepted, and a field appears only when it is set and the
caller may read it. Without a `documentation` value, `documentationUri` points
to the help page the provider generates, described below.
[RFC 7643 section 5](https://www.rfc-editor.org/rfc/rfc7643.html#section-5)

This check inspects registrations without constructing a scoped store or
opening the application's database. Synchronous routes can start without
SET delivery or asynchronous result retrieval.

`MapScimProvider` also requires that the host called `AddScimProvider()`.
That call registers ASP.NET Core data protection with the services that
seal device credentials, write-only custom attributes, voucher transfers
and operational index keys, the hosted workers for target delivery,
journal retention and expiring status overrides, and asynchronous execution
and security event handling as described below. A host without it would
answer requests while no worker runs and writes of sealed values fail, so
the missing call is a startup error. The entry points that map a single
feature do not require `AddScimProvider()`; a host that composes them
registers what it needs, for example `AddScimDeliveryWorker()` and
`AddScimJournalMaintenance()`, and data protection for cursors and sealed
values. Asynchronous requests and security events need `AddScimProvider()`
on every host, because it registers their workers.
[ASP.NET Core data protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/introduction?view=aspnetcore-10.0)

The host owns the data protection key ring. The provider seals device
credentials, write-only custom attributes, operational index keys and
voucher transfers at rest with it, and also search cursors, accepted
asynchronous requests, SET delivery state and conditional write evidence.
A key ring that does not outlive the process, or that the nodes of an
installation do not share, makes these values unreadable after a restart or
on another node. `AddScimProvider()` calls `AddDataProtection()` and keeps
the ASP.NET Core defaults, under which keys are lost with the process when
no user profile, Azure App Service storage or IIS registry location is
available. Configure persistence and protection of the keys explicitly, for
example with `PersistKeysToFileSystem` on a durable volume or an external
key store. The provider does not verify this at startup, because the
effective default location is not exposed to an application; only the
protection of operational index keys rejects an
`EphemeralDataProtectionProvider`.
[Data protection key management defaults](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings?view=aspnetcore-10.0)
and [configuring data protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0)

### Generated help page

`MapScimDiscovery`, and with it `MapScimProvider`, serves a human-readable
HTML page at `ServiceProviderConfig/help` below the service root, for example
`https://scim.example/scim/v2/ServiceProviderConfig/help`, and links it as
`documentationUri` wherever the host sets no `documentation` reference of its
own. A resource type route may not overlap the reserved
`/ServiceProviderConfig` route, so no resource collection can take this path.

The page is built per request from the same discovery documents the caller
would get from `/ServiceProviderConfig`, `/ResourceTypes` and `/Schemas`,
with the same resolver, channel and field grants, so it cannot show more or
other than discovery does:

- the service root, the authentication schemes and their links;
- the capabilities and limits: PATCH, Bulk with its operation and byte
  limits, filtering with its page bound, sorting, password change, entity
  tags, index and cursor pagination with their defaults, the asynchronous
  request mode and the security event identifiers;
- the resource types with endpoint, base schema and extensions;
- every schema with its attributes and sub-attributes and their type,
  multiValued, required, caseExact, mutability, returned, uniqueness,
  canonicalValues, referenceTypes and description;
- the provider's own rules, each read from the code that applies it: the
  members of a SCIM error from the error writer, and for a caller with a
  channel its compatibility profile and, where the channel sets them, the
  status and `scimType` of a rejected unknown member and the methods and
  status of a required `If-Match`.

The page accepts anonymous requests like `/ServiceProviderConfig`. An
anonymous caller sees what its own discovery shows: the schemas and resource
types only when the mapping opens them with `allowAnonymousSchemas` or
`allowAnonymousResourceTypes`, otherwise a note to sign in. A caller that may
read none of the three documents gets HTTP 404 with a SCIM error. The page
answers `GET` and `HEAD`, names `GET, HEAD, OPTIONS` for `OPTIONS` and with
HTTP 405 for other methods, carries `Cache-Control: no-store` and no entity
tag, and evaluates request conditions like the discovery documents. It is
sent as `text/html; charset=utf-8` with a content security policy that runs
no script; only HTML is offered.

Only the host knows how a client obtains a token, whom to contact and what an
attribute means for the application. Register an `IScimHelpContent` to add
such sections per caller; each `ScimHelpSection` is a title and plain text,
shown before the generated parts with every character encoded. To link a page
of your own instead, set `documentation`. To switch the generated page off,
register `new ScimHelpOptions { Enabled = false }`; the route is then not
mapped and `documentationUri` appears only when the host sets it.

### Asynchronous requests and security events

`AddScimProvider()` also registers asynchronous execution and every part of
security event handling. Each capability becomes active once the host
registers the contracts it cannot run without; no further call switches it
on. The host switches it off through its options.

| Capability | Feature ID | Required host contracts | Switched off by |
|---|---|---|---|
| Asynchronous requests (RFC 9967) | `asyncResults` | `IScimAsyncAuthority` | `ScimAsyncOptions.Enabled = false` |
| Publication of committed changes | `setPublication` | `IScimPublicationSubscriptions` | `ScimSetTransportOptions.Enabled = false` |
| Push reception and polling (RFC 8935, RFC 8936) | `setDelivery` | `IScimSetFeedAuthority` | `ScimSetTransportOptions.Enabled = false` |
| Push delivery | `setPush` | `IScimSetFeedAuthority`, `IScimPushFeedDirectory` | `ScimSetTransportOptions.Enabled = false` |
| Recovery of blocked historical changes | `setRecovery` | `IScimSetFeedAuthority`, `IScimPublicationCorrectionAuthority` | `ScimSetTransportOptions.Enabled = false` |

Register the contracts like any other service, for example
`builder.Services.AddScoped<IScimAsyncAuthority, CompletionAuthority>()`.
Configure a capability or switch it off by registering an options instance,
before or after `AddScimProvider()`, for example
`builder.Services.AddSingleton(new ScimAsyncOptions { Enabled = false })`.
With asynchronous requests switched off, new requests run synchronously and
discovery publishes `asyncRequest` as `none`; the worker still completes the
operations accepted earlier, and their results stay retrievable. With
security events switched off, no change is published, `MapScimProvider` maps
no push and poll routes, and push delivery and recovery stop. Routes mapped
on their own with `MapScimSetDelivery` stay mapped and answer HTTP 404.
Retention keeps removing stored tokens.

| Worker | New work | Work accepted or stored earlier | Idle without a contract or switched off |
|---|---|---|---|
| `ScimAsyncWorker` | Only while `ScimAsyncOptions.Enabled` is true | Completes it and purges it while the `IScimAsyncAuthority` is registered, also when switched off | Without the authority: no query, event 4020 once |
| `ScimPushWorker` | Pushes while the feed authority and the push directory are registered and security events are on | - | No query, event 4020 once |
| `ScimPublicationRecoveryWorker` | Recovers while the feed authority and the correction authority are registered and security events are on | - | No query, event 4020 once |
| `ScimSetRetention` | - | Removes stored tokens while subscriptions or a feed authority are registered, also when switched off | Without both: no query and no event; tokens stored earlier are then no longer removed |
| `ScimDeliveryWorker` | Dispatches the registered delivery targets while `ScimDeliveryWorkerOptions.Enabled` is true | Delivers the deliveries recorded earlier once a process with the worker enabled runs | Switched off: no query, event 4020 once |

The delivery worker that `AddScimProvider()` and `AddScimDeliveryWorker()`
register dispatches the delivery targets in every process by default; its
feature ID is `deliveryWorker`. An installation that dispatches in a
separate process, for example because only that process may reach the
target systems or holds their credentials, switches it off in the other
processes with
`builder.Services.AddSingleton(new ScimDeliveryWorkerOptions { Enabled = false })`.
Writes there still record their deliveries; the dispatching process calls
`AddScimDeliveryWorker()` with the same delivery registrations and store.
Several processes with the worker enabled do not deliver twice, because a
dispatcher claims a delivery before it sends it.

Before removing the subscriptions and the feed authority for good, let
retention remove the stored tokens, or remove them yourself.
`ScimProviderDiagnostics.Inspect(app.Services)` returns one
`ScimFeatureDiagnostic` per capability with the feature ID, the state
`Active`, `ExplicitlyDisabled` or `MissingPrerequisite`, the reason and the
remedy. It resolves no host contract.

Once an `IScimAsyncAuthority` is registered, the startup check of
`MapScimProvider` also covers `ScimAsyncOptions`, `IScimAsyncStore`,
`TimeProvider` and `IDataProtectionProvider`. Once an
`IScimSetFeedAuthority` is registered and security events are not switched
off, it covers the SET stores and the services `AddScimProvider()`
registers for them. Register the durable stores with
`AddScimResourceStore<TContext>()`. Result retrieval needs these
dependencies even when the current binding executes new writes
synchronously.

### Entry points for a single feature

The entry points that map a single feature run the same kind of check for
the services their own handlers resolve, and for nothing else. The startup
error names the entry point, the missing service and its remedy. Every entry
point first requires the host's authentication services, at least one
authentication scheme and, with several schemes, a default challenge scheme.
The table lists what each entry point requires in addition.

| Entry point | Additional required registrations |
|---|---|
| `MapScimIdentities` | `IScimResourceService`, the channels of `AddScimChannels` |
| `MapScimSearch` | the channels of `AddScimChannels` |
| `MapScimDiscovery`, `MapScimSchemas` | the channels of `AddScimChannels` |
| `MapScimBulk` | `IScimResourceService`, the channels of `AddScimChannels` |
| `MapScimRest` | `IScimResourceService`, `IScimIdempotencyStore`, `IDataProtectionProvider`, the channels of `AddScimChannels` |
| `MapScimAsyncResults` | none while no `IScimAsyncAuthority` is registered |
| `MapScimSetDelivery` | none while no `IScimSetFeedAuthority` is registered |

Once the host registers an `IScimAsyncAuthority`, `MapScimIdentities`,
`MapScimBulk` and `MapScimAsyncResults` also require `ScimAsyncOptions`,
which `AddScimProvider()` registers, `IScimAsyncStore`, `TimeProvider` and
`IDataProtectionProvider`, and `MapScimAsyncResults` requires the channels
for results that carry credentials.
Without the authority the result routes challenge an unauthenticated caller
with HTTP 401, answer an authenticated caller with HTTP 404, and writes
execute synchronously. `MapScimSetDelivery` checks the feed binding and its
stores once an `IScimSetFeedAuthority` is registered and security events are
not switched off, and answers HTTP 404 otherwise. Search executors, quota storage and cursor
services depend on the grant the channel and the host resolver return for a request; check
them for a binding with `ScimSearchHosting.ValidateAsync`, described under
"Check configured search bindings".

Register the host authentication scheme and the channels. A scoped
`IScimDiscoveryAccessResolver` is optional: without it, an authenticated
caller discovers what its channel grants once `ScimChannelsBuilder.ServiceBase`
is set, and an anonymous caller gets no discovery view. Map the discovery endpoints on the public SCIM base path.

```csharp
builder.Services.AddScoped<IScimDiscoveryAccessResolver, TenantDiscoveryAccessResolver>();
// The application registers its authentication scheme and channels before building the host.
var app = builder.Build();
app.UseAuthentication();
app.MapGroup("/scim/v2").MapScimDiscovery();
```

The host resolver maps the authenticated principal and requested discovery endpoint to one authorized tenant and provisioning source. A view of another tenant than the caller's channel counts as no view. It returns a `ScimDiscoveryAccess` with that scope's trusted external base URI, visible schemas, canonical attribute-path grants, installed resource types, and externally shareable capability snapshot. Return null if the mapping is ambiguous or unauthorized.

A host serving several tenants can expose a tenant in a route prefix, a
configured subdomain, or a request header. The host resolves that selector
against the authenticated caller's allowed tenant and source bindings. For
example, a caller granted north and south can select either inventory.
Reject a selection outside those grants and resolve competing selectors
according to an explicit host policy. Supply the selected binding's
configured public base URI to provisioning and discovery so that resource
locations and advertised capabilities refer to the same binding.
[RFC 7644 section 6.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-6.1)

Configure the external service base and SET peer endpoints with a host and
no userinfo component. A SCIM client generating an HTTP or HTTPS URI must
omit the userinfo and its separating `@`, including when the userinfo
would be empty. Pass credentials through the connection's authentication
mechanism. An `@` inside a resource path is valid URI data.
[RFC 7644 section 7.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.1)
and [RFC 9110 section 4.2.4](https://www.rfc-editor.org/rfc/rfc9110.html#section-4.2.4).

For direct mutual TLS, configure the SCIM listener to require a client
certificate. The host validates the TLS peer and maps the accepted
credential to an application principal before the SCIM endpoint executes.
The caller match of a channel then maps that principal to its channel with
the channel's tenant and field permissions. With TLS termination at a reverse proxy, the backend peer
certificate identifies the proxy. The host needs a separate trusted
binding for the original provisioning client. [RFC 7644 section 2](https://www.rfc-editor.org/rfc/rfc7644.html#section-2)

By default, the schema and resource type endpoints require authentication. The service configuration endpoint always accepts anonymous requests, because RFC 7643 section 5 asks for public authentication schemes. An anonymous caller has no channel, so the endpoint calls the host's discovery resolver; without one it answers HTTP 404. Supply a valid public scope for that endpoint. The other endpoints have independent `allowAnonymousSchemas` and `allowAnonymousResourceTypes` options. Host-level authorization also applies.

Register only resource types actually exposed by the host. A hidden optional extension is omitted from its resource type. A hidden required extension makes the whole resource type ineligible for that caller. Hierarchical field grants apply to both the parent and its members. An explicitly visible attribute descriptor may advertise a write-only field such as the User password.

For an application-owned extension, choose a stable absolute schema URI in a
namespace your organization controls. For example, an organization controlling
`directory.example` could use `https://directory.example/schemas/payroll`.
Use that exact identifier in the resource's `schemas` array and as the JSON
property containing the extension. A qualified attribute appends a colon and
its name, such as `https://directory.example/schemas/payroll:costCenter`.
For discovery, follow the schema's advertised location or encode the entire
identifier as one segment after `/Schemas/`.

Registering a descriptor with the host exposes it in that SCIM deployment.
Assigning a new identifier under `urn:ietf:params:scim` follows a separate
IETF registration process. The `core` namespace is reserved for SCIM
specifications. New core and API schema registrations require designated
expert review and publication in an RFC. [RFC 7643 sections 10.2.1 and 10.3.1](https://www.rfc-editor.org/rfc/rfc7643.html#section-10.2.1)

For a custom Device collection, use `ScimDeviceSchemas.Device` as its
base and select the supported Device extensions. The six standard containers
are optional. The four BLE pairing methods belong inside the BLE container.
Resource type construction checks this placement for the registered RFC 9944
identifiers. The publisher of a new Device extension is responsible for its
IANA registration. Type construction performs no online registry lookup.
[RFC 9944 section 7](https://www.rfc-editor.org/rfc/rfc9944.html#section-7)

Resource type names are case-exact. For example, a host can register `Badge` at `/Badges` and `badge` at `/Passes`, even when both use the same schema. Supply the intended resource type in each grant. Their collection routes must still be distinct under ASP.NET Core routing, and each type has its own discovery ID. [RFC 7643, corrected section 6](https://www.rfc-editor.org/rfc/inline-errata/rfc7643.html#section-6)

For custom resource types, construct an immutable `ScimResourceCatalog` with
the actual base and extension descriptors. Pass `catalog.ResourceTypes` to
`MapScimProvider` and grant the same descriptor instances in `ScimDiscoveryAccess`.

A `ScimDiscoveryAccess` without resource types publishes the catalog that
`MapScimProvider` mounted, so `/ResourceTypes`, `/Schemas` and Bulk work after
the normal registration. Pass resource types only to narrow that catalog for a
caller. An access that carries a schema registry and no resource types
publishes the mounted types that this registry fully describes. Entry points
that map a single feature, such as `MapScimDiscovery` or `MapScimBulk`, mount
no catalog and still need the resource types in the access.

`MapScimProvider` owns its route group. A path below it that neither the
provider nor the host maps returns status 404 with a SCIM error, after the same
authentication as an unknown resource. Host routes and host fallbacks in the
group keep precedence. Mount the provider below its own path, such as
`/scim/v2`. A provider mounted at the application root answers every otherwise
unmatched path of the application, and middleware that acts only when no
endpoint matched, such as static files, no longer runs for those paths.

To issue a value such as a service-owned employee key, declare the custom
attribute as `readOnly` in the registered schema. Register an
`IScimReadOnlyAttributeGenerator<TContext>` in the host's dependency
injection container for that store context. Its `GenerateAsync` method
receives the reserved resource ID, the current tenant and source, and the
active transaction's context. Match the resource type and source before
assigning values. Return an empty dictionary for other resources.

The dictionary uses JSON Pointers into the new resource. For example,
`/urn:example:employee/employeeKey` assigns a field of an extension and
`/serial` assigns a field of a custom base schema. Use the spelling
declared in the schema. A required read-only field needs an assigned value
for creation to succeed. Its ordinary searchable value and uniqueness
claim are committed with the resource. The transaction can retry, so any
external delivery belongs after commit.

On PUT and PATCH the provider preserves generated read-only values for retained list
entries. A newly added entry can receive its own required or optional value. For
example, a generator can supply `/badges/2/serial` for the third badge
in the current resource. The index identifies the entry in this write.
On a later reorder the provider uses the entry's matching identity to
preserve its existing serial.

For PATCH `replace`, the path determines which address fields a successful
operation changes. `addresses[type eq "work"].locality` changes the
city on each matching address. `addresses[type eq "work"]` replaces each
matching address with the supplied record. Include `"type":"work"` in the
new record to keep that classification. Omitting an assigned writable
street clears it and requires permission to change that field. A denied
clear rolls back the complete PATCH. Unselected addresses retain their
values. [RFC 7644 section 3.5.2.3](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.3)

For children of an encrypted complex attribute, implement
`GeneratePrivateChildrenAsync` when the generator needs the current list
positions. Its `targets` argument supplies the eligible JSON Pointers for
this resource in the current transaction. The host can return an assignment
for each target while the provider keeps the private parent and its sibling
values inside protected storage.

The unified route group intersects these grants with its mounted catalog for
discovery and Bulk, including asynchronous Bulk acceptance. A caller that can
discover an optional extension may still have restricted access to its values.
Bind `ScimProvisioningScope.ReferenceTypes` to the stable source catalog when
custom resource endpoints participate in typed reference comparisons. Keep
that catalog constant across callers; field and object authorization remain
per request. [SCIM resource types and extensions](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.2)

Create `ScimServiceCapabilities` from the authentication methods of that scope and add only what differs from the defaults: an explicit `false` for a function the scope must not execute, and limits that are narrower than the host's. An omitted argument never switches a function off. `filter.maxResults` uses the effective maximum page size; when no collection is searchable for the caller it is the descriptor's `maxPageSize`, 1000 by default, so the member is always a positive integer. For authenticated discovery with a resource catalog and a search resolver, the provider derives pagination support and uniform details from the executable search grants. With the standard search settings this reports cursor and index support, cursor as the default method, 100 resources by default, a maximum of 1,000, and a 900-second cursor lifetime. An explicit pagination descriptor can omit individual optional details by setting them to null. For anonymous discovery the host supplies the capability descriptor appropriate to the public audience. Authenticated discovery publishes `cursorTimeout` when all visible search grants support cursors and share the same lifetime, exactly expressible as a positive 32-bit count of whole seconds. A missing field leaves the configured expiration and current access checks in force. Cursor issuance preserves fractional seconds and longer representable lifetimes. If the UTC deadline exceeds the supported timestamp range, discovery omits the timeout and a search requiring a new cursor returns HTTP 503. Pass supported SET event URIs and the active asynchronous request mode when those services are configured. All published authentication metadata must be safe for its audience. [RFC 9865 section 4](https://www.rfc-editor.org/rfc/rfc9865.html#section-4)

For a Bulk request, `POST /Bulk?attributes=id,displayName` selects the fields
of each successful resource representation. Use `excludedAttributes` to omit
fields from the default representation. The same selection applies to an
asynchronous completion after a host restart. Each result retains its operation
status and Bulk metadata, and failures carry the SCIM error representation.

`ScimBulkOptions.IncludeSuccessResponses` controls resource bodies in a
BulkResponse, including a BulkResponse returned within the client's wait
interval. `ScimAsyncOptions.IncludeSuccessBody` controls resource bodies
in signed completion events for both individual and Bulk writes. Both
default to true. For example, a host can return compact Bulk responses
while supplying the authorized resource to its completion-event receiver.

An accepted write belongs to the original tenant, source, resource type,
endpoint and base schema. Moving a type from `/Users` to `/People` while
keeping its name leaves the original command pending. The new mount cannot
execute it or read its completion. Restoring the original mount allows the
worker to resume after it rechecks the caller's current authorization.

The worker also binds the effective reference catalog. For example, a queued
`POST /Sites` with a member at `nested/Teams/<id>` stays pending if the Group
collection moves, even while the Site endpoint itself continues to serve
requests. A change before commit rolls back the write. Restoring the original
catalog lets the worker complete the operation once. The binding covers all
registered target collections. Changing another type's name, endpoint or
base schema can therefore also hold an outstanding request. Reordering
the same registrations preserves the binding.
If the write grant and the async authority already specify different catalogs
when the client submits the request, the provider uses the synchronous write
path. It returns the normal write result without allocating a pending job.

The catalog is stored inside the protected request envelope and uses the EF
source-key format. Every accepted command also records its collection, which
the worker compares with the current grant before it runs the write.

The worker reads pending writes in acceptance order, with the transaction ID
as a tie-breaker. Each scan captures the last pending key before it starts.
Writes with a later key enter a subsequent scan. The worker revisits older,
previously unavailable operations after reaching the bound. The configured write
budget covers each execution attempt, including restoration of the caller.
Host authority implementations must honor the supplied cancellation token.
For a custom `IScimAsyncStore`, implement `FindPendingEndAsync` and
`ReadPendingWindowAsync` using the same ordering and inclusive upper bound.

Each scan first looks for the end of the pending work, which reads no request
data, and takes a permit only when there is some. A scan that finds nothing
occupies no capacity and never shows as a `Worker` permit. Once the caller and
its access are restored and the execution is about to start, the worker records
the time as a claim on the stored operation; the members of a Bulk dependency
component are claimed together. An operation that cannot be executed in a scan,
for example because its caller cannot be restored, is not claimed and costs no
write. `ScimAsyncRecord.Started` is null while an operation only waits and
carries the claim while a worker executes it; for a completed operation it is
the start of the execution that produced the result, written with the terminal
state. An attempt that ends without a terminal state withdraws its claim, so the
operation reads as waiting again. A worker that stops inside an attempt leaves
its claim behind. `IScimAsyncStore.GetBacklogAsync(activeSince)`
counts the pending operations of the store as `Waiting`, `Active` (claimed at
or after `activeSince`) and `Stale` (claimed before it). Pass the current time
minus `ScimOperationBudgetOptions.Write`: no attempt outlasts its write budget,
so an older claim belongs to a worker that stopped. The claim is a diagnostic
mark and reserves nothing. A claimed operation stays in the pending scan of
every worker and is recovered as before, two hosts can still attempt the same
operation at the same time, and only the commit of the terminal state decides
which attempt takes effect. The claim does not name the worker or host that
recorded it, and the counts carry no tenant, source or request data. Pending
results keep their HTTP 202, or 404 under `ConcealPending`, whether claimed or
not. A custom `IScimAsyncStore` implements `ClaimAsync`, `ReleaseClaimAsync`
and `GetBacklogAsync` with these meanings.

For a host with an `IScimAsyncAuthority` registered, the authorized connection's `ScimServiceCapabilities.AsyncRequest` selects the response mode for both individual writes and Bulk. Without an explicit binding mode, `ScimAsyncOptions.Mode` supplies the host default. Discovery accepts the three mode names case-insensitively and publishes their lowercase spelling. Under `request`, a write without an asynchronous preference completes synchronously. Under `long`, the provider can return an accepted operation once the waiting interval measured from HTTP reception is exhausted. Under `none`, writes complete synchronously even with an explicit asynchronous preference. Existing accepted work retains its completion and delivery contracts. [RFC 9967 section 4](https://www.rfc-editor.org/rfc/rfc9967.html#section-4)

When following a search cursor, preserve the spelling and values of any
custom URL parameters. For example, `x=a&X=b` and `x=a&x=b` identify
different queries.

For an authenticated connection with an explicit resource catalog, search discovery reflects the collections that connection can actually search. If none qualify, the response reports both pagination methods as unavailable and omits the page-size and cursor defaults.

GET and HEAD return the same discovery status and representation metadata. OPTIONS lists supported methods. Discovery lists ignore pagination and sorting parameters. A supplied filter receives HTTP 403. Responses use `Cache-Control: no-store`.

Discovery ignores `attributes` and `excludedAttributes`, also when both are
supplied, and always returns the caller's authorized document.
[RFC 7644 section 4](https://www.rfc-editor.org/rfc/rfc7644.html#section-4)

A published attribute descriptor states `uniqueness` only for string, reference, decimal and integer
attributes; boolean, dateTime, binary and complex attributes have no uniqueness and carry none.
[RFC 7643 section 2.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-2.3)

[SCIM service provider discovery](https://www.rfc-editor.org/rfc/rfc7644.html#section-4)

## Extension schema URNs and regional values in requests

A schema URN is the prefix of an attribute name. On its own it names no
attribute. An entry in `attributes` or `excludedAttributes` that consists only
of an extension schema URN therefore selects and removes nothing; the other
entries of the list apply. Name the attribute, as in
`excludedAttributes=urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department`.
A PATCH operation whose `path` is only an extension schema URN returns
`invalidPath`. To write extension attributes without a path, use the URN
followed by the attribute name as the key of the operation value.
[RFC 7644 section 3.10](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.10)

Email values are canonicalized as RFC 7643 section 4.1.2 asks: an ASCII domain
part is stored and returned in lower case, so `BJensen@Mail.EXAMPLE.com` becomes
`BJensen@mail.example.com`. The local part keeps its spelling because RFC 5321
treats it as case-sensitive. A value without `@`, with an empty domain or with a
non-ASCII domain stays as submitted. A connection with the Entra compatibility
profile keeps email values exactly as sent, because Microsoft asks SCIM
applications not to transform data received from Entra ID; an existing value
also keeps its spelling when a later PATCH changes another attribute.
[RFC 7643 section 4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2)
[Microsoft Entra SCIM guidance](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups)

Instant messaging addresses in `ims` are stored and returned without
whitespace and in lower case, so ` Ada.L@Chat.Example ` becomes
`ada.l@chat.example`. The Entra compatibility profile keeps them as sent, for
the same reason as email values.
[RFC 7643 section 4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2)

A `type` value that matches a declared canonical value in another case is
stored and returned in the declared spelling, so `WORK` becomes `work`; a type
outside the canonical values stays as sent. A reference value, such as
`profileUrl` or `photos.value`, is stored with its scheme and host in lower
case, so `HTTPS://Example.COM/Profiles/Ada` becomes
`https://example.com/Profiles/Ada`; the path, query and fragment keep their
spelling. The Entra compatibility profile keeps both as sent.
[RFC 7643 section 2.4](https://www.rfc-editor.org/rfc/rfc7643.html#section-2.4)
[RFC 3986 section 6.2.2.1](https://www.rfc-editor.org/rfc/rfc3986.html#section-6.2.2.1)

A connection with the Okta compatibility profile ignores a `password` in a
request that creates a user, in a single POST, a Bulk operation and an
asynchronous request alike, and stores no password for the new user. Okta
sends this value in every create request, also when password sync is not
enabled, as a placeholder whose value is not relevant. A later PATCH or PUT
that sets `password` is stored as on any other connection, which is how a
channel that syncs real passwords sets them.
[Okta SCIM 2.0 protocol reference](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/)

A client that needs to send an additional email address, for example an
external one, has two conforming ways. It sends another element of `emails`
with a type of its own, such as `{"value":"ada@partner.example","type":"external"}`;
the provider accepts type values beyond `work`, `home` and `other`, stores
them as sent, and a search or PATCH can select the element with
`emails[type eq "external"]`. Or the host defines an extension schema with
an attribute such as `externalEmail`, adds it to the resource type with
`ScimSchemaExtension`, and the client sends the attribute under the schema
URN. A member that belongs to neither, such as `ExternalMail` inside an
`emails` element, is not part of any schema. It is ignored and its name is
logged once, a connection can refuse it with `RejectUnknownMembers`, and a
member agreement can map it to an attribute for one named client; see
[members that a client sends outside the schema](guides/client-member-agreements.md).
A filter on personal data of a User is accepted only in the body of a POST
search, not in a URL: the values of `emails`, `phoneNumbers` and `ims`, the
sub-attributes of `name` and `addresses` other than `type` and `primary`, and a
`userName` that contains `@`. A GET with such a filter returns HTTP 403 with
`scimType` `sensitive`; see
[D-040](decisions/D-040-share-audit-transport-and-transfer-duties-with-the-host.md).
A channel with the Entra or Okta compatibility profile may compare `userName`
and the value of `emails` with `eq` in a GET filter, because both clients look
up a user that way before they create it. The address is then part of the URL,
so the host removes or protects the query string in its request logs, traces
and proxies. All other personal data stays refused in a URL there as well.
An extension attribute is not known to hold personal data; a host that stores
an address there lets `ScimSearchGrant.RestrictsUriFilter` return true for it,
so the same rule applies.
[RFC 7643 section 4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2),
[RFC 7643 section 3.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.3)

`preferredLanguage`, `locale` and `timezone` are checked for well-formedness.
A value that is absent from the IANA registries is accepted when its form is
valid, so new registry entries need no library update. A registered time
zone name is stored in its registered spelling; language values are stored as
received. A language tag that repeats a variant or a
singleton subtag, such as `de-1901-1901`, returns `invalidValue`. An
unregistered time zone name follows the naming rules of the time zone
database; a single component such as `Newzone` is valid there.
[RFC 5646 sections 2.2.5 and 2.2.6](https://www.rfc-editor.org/rfc/rfc5646.html#section-2.2.5),
[RFC 7643 section 4.1.1](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1),
[time zone naming](https://data.iana.org/time-zones/theory.html#naming)

## Personal data across sources and destinations

Treat core and extension attributes as sensitive. An identifier can identify a
person directly, and a combination such as department, location and job title
can identify someone even when each field alone is shared by many people.
For each connection, agree which fields the sender needs to supply and which
fields each destination may receive. Apply these decisions to the host's write
and read grants. The local account mapping selects fields for the application;
accepted values in the source's SCIM resource retain their own lifecycle.

The deploying organizations determine the security and privacy agreements
for transfers across application, organizational and jurisdictional
boundaries. Scope access to the database, backups and protection keys to
authorized operators. Those controls belong to the organization operating
each store, including a third-party managed database. SCIM endpoint field
grants apply to requests processed by the provider. The provider stores
passwords only as Argon2id verifiers, keeps values that require protected
storage and retained device journal values encrypted, and protects temporary
sensitive input; the database at rest and its backups are protected by the
database operation of the organization. [RFC 7643 section 9.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-9.3) and [RFC 7644 section 7.5](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5)

## Transport and operation limits

The host authenticates the provisioning client independently of any password
it assigns to a User. Choose a client authentication method appropriate to
the deployment, including asymmetric credentials where feasible. Run
`UseScimTransportSecurity()` before authentication. In proxy deployments,
bind transport attestations to the trusted forwarding peer. The operator
controls certificate trust, client registration, key access and rotation.
[RFC 7643 section 9.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-9.2)

`UseScimTransportSecurity()` accepts a request that arrived over a direct
TLS 1.2 or TLS 1.3 handshake or, when the host registers an
`IScimProxyTransportAuthority`, a request that authority confirms. Every
other request is answered before authentication with HTTP 403,
`Cache-Control: no-store` and a SCIM error that names only the requirement.
Running the middleware before authentication refuses such requests before any
credential is read. Every SCIM route, from `MapScimProvider` and from the entry
points that map a single feature, applies the same check even without the
middleware, and none of them can switch it off, because RFC 7644 section 7.2
says service providers MUST require transport-layer security. A host that
terminates TLS outside the process registers an `IScimProxyTransportAuthority`
that confirms the protected path.
[RFC 7644 section 7.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.2)

For browser-based read access, a host can authenticate an HTTPS session cookie
before dispatching to SCIM, as an additional scheme beside the default HTTP
challenge scheme. Issue a nonpersistent Secure, HttpOnly cookie and
bound the lifetime of the protected authentication ticket on the server. The
authenticated principal still needs the schema and field grants for the request.
Cookie-authenticated writes also require the host's antiforgery protection.
[RFC 7644 sections 2 and 7.4](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.4)

Configure TLS on the listener that accepts the provisioning client's connection.
RFC 7644 requires server support for TLS 1.2 and permits additional secure
transports. In deployments offering TLS 1.3, verify both versions at that
listener. Behind a reverse proxy the public TLS policy belongs to the proxy.
[RFC 7644 section 7.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.2)

`MapScimProvider` checks the original escaped request target from the server's `IHttpRequestFeature.RawTarget` before running the selected SCIM endpoint. `ScimRequestTargetOptions.MaximumBytes` defaults to 8000, including the path, query separator and query. A provider-controlled rejection returns HTTP 414 with `Cache-Control: no-store`. When mapping individual endpoints, attach `WithScimRequestTargetLimit()` to their common route group. Upstream rewriting or buffering determines what actually reaches Kestrel. [ASP.NET Core request features](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.http.features.ihttprequestfeature.rawtarget?view=aspnetcore-10.0)

The reference host calls `builder.WebHost.UseScimKestrelHosting()`. Resolve `ScimKestrelLimits` from the host to inspect its effective request-line, header and minimum-rate settings. Kestrel 10 defaults to 32768 total header bytes, 100 header fields, 30 seconds for header reception, and 240 bytes per second with five seconds of grace in each direction. These native limits apply to the listener and therefore cover other applications on the same listener. They may reject an incoming request before application code can format a SCIM error. `MaxRequestLineSize` also counts HTTP/1 request-line overhead or the required HTTP/2 and HTTP/3 pseudoheaders. Set explicit native overrides in code, with `ConfigureKestrel` or the callback to `UseScimKestrelHosting`; the `Kestrel` configuration section configures endpoints and certificates, not these limits. Debugger attachment, HTTP multiplexing, transport buffering, and upstream gateways affect observed timing. [Microsoft Kestrel options](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/options?view=aspnetcore-10.0)

Kestrel applies `MaxRequestHeadersTotalSize` itself while it parses the header section, before any SCIM code runs. The provider adds no second header counter. Kestrel 10 counts as follows:

- HTTP/1.1 counts every header line including its CRLF, but not the empty line that ends the section. Repeated fields count line by line. A request over the budget receives HTTP 431 with an empty body.
- Chunked trailers continue the same budget, and the empty line that ends the header section counts against it. Trailers over the budget also receive HTTP 431; the provider has read the body but has not processed it.
- HTTP/2 counts the decoded name and value bytes of every field, including the pseudo-header fields, without the 32-byte per-field overhead of `SETTINGS_MAX_HEADER_LIST_SIZE`, which Kestrel advertises with the same number. HPACK compression does not shorten the budget: a field repeated from the dynamic table counts at its full decoded size.
- An HTTP/2 header block above the budget receives HTTP 431 on its stream. Above twice the budget, Kestrel closes the connection with `PROTOCOL_ERROR`. HTTP/2 request trailers are only checked against twice the budget and close the connection when they exceed it.
- HTTP/3 is not enabled by default and is not qualified for this provider. A host that enables it has to verify the counting itself.

The budget limits accepted bytes, not memory. Decoding can hold up to twice the budget per HTTP/2 header block, plus the HPACK table (`Http2Limits.HeaderTableSize`, 4096 bytes by default). Each field name and value is also limited by `Http2Limits.MaxRequestHeaderFieldSize`, which defaults to 32 KiB. The limit is server-wide and also applies to other applications on the same listener. Upstream proxies apply their own limits. [Kestrel request limits](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.server.kestrel.core.kestrelserverlimits.maxrequestheaderstotalsize?view=aspnetcore-10.0)

Kestrel also applies `MaxRequestHeaderCount`, which defaults to 100, while it parses the header section. Kestrel 10 counts each received field:

- HTTP/1.1 counts each header line. A repeated name or a second `Cookie` line counts again, while one line with comma-separated values counts once. A request over the limit receives HTTP 431 with an empty body.
- HTTP/2 counts the pseudo-header fields, each cookie crumb, and each field repeated from the HPACK table. A request over the limit receives HTTP 431 on its stream. Above twice the limit, Kestrel closes the connection with `PROTOCOL_ERROR`.
- Trailers continue the same count. On HTTP/1.1 trailers over the limit receive HTTP 431. On HTTP/2 they close the connection above twice the limit. HTTP/2 trailers that arrive before the stream starts processing are included in the request's own check and can turn the response into HTTP 431.

In each case the request either completes or has no effect. The provider counts no header fields itself.

`RequestHeadersTimeout`, 30 seconds by default, bounds how long Kestrel waits for the header section. Kestrel 10 applies it as follows:

- HTTP/1.1 starts the deadline with the first byte of a request and ends it when the header section is complete. Idle time before a request, including between keep-alive requests, falls under `KeepAliveTimeout`. A request whose headers do not arrive in time receives HTTP 408 with an empty body and is not processed. Earlier requests on the same connection keep their results.
- HTTP/2 applies the deadline only while a header block waits for its continuation frames. When it expires, Kestrel aborts the connection instead of answering 408. The client may receive `GOAWAY` with `INTERNAL_ERROR` before the reset, or only the reset.
- The deadline does not continue after the headers. The request body, trailers, database work and the response fall under their own limits, such as `MinRequestBodyDataRate`, `ScimRequestBodyOptions.MaximumReceptionTime` and `ScimOperationBudgetOptions`.
- Kestrel checks deadlines once per second, so a request is cut off after the configured time, not exactly at it. Kestrel does not enforce these deadlines while a debugger is attached.

The deadline applies to every endpoint on the listener. Kestrel takes it from the options set in code, and neither the `Kestrel` configuration section nor its reload changes it; restart the host to apply a new value. The provider starts no header timer of its own.

A request body that arrives slower than Kestrel's `MinRequestBodyDataRate` is cut off before the provider acts on it. HTTP/1.1 answers 408 with a SCIM error body. On HTTP/2, ASP.NET Core 10.0.16 and later reset only the slow stream with `RST_STREAM` and `INTERNAL_ERROR`; other streams on the same connection continue. Earlier ASP.NET Core 10 versions enforced the rate per connection, so a slow stream could hold the connection while faster streams kept it above the rate. Run the provider on the 10.0.16 servicing release or later: ASP.NET Core 10.0.16 fixes CVE-2026-133296, and the .NET runtime 10.0.16 fixes CVE-2026-128145. [CVE-2026-133296](https://github.com/dotnet/announcements/issues/540)

`ScimRequestBodyOptions.MaximumReceptionTime` defaults to 300 seconds from the first provider read through complete content decoding. Each content-coding stage including the original transfer payload must fit its endpoint's byte limit. Incomplete input can yield HTTP 408. Exhausting the processing window after complete reception yields HTTP 503. Atomic mappings share their write's token and deadline. Admission remains occupied while the provider awaits actual work and transaction cleanup.

`ScimOperationBudgetOptions.Read` and `.Write` bound the processing time of one request independently, 30 seconds each by default:

- The budget of a resource or search request starts when the request reaches its SCIM endpoint, before the provider first asks the access resolver and, for `/Me`, before it asks the `IScimMeResolver`. A resolver that does not answer is canceled when the budget is exhausted.
- It covers authorization, validation of the request including a search filter, data access and the creation of the result. A write asks the access resolver again immediately before the change, and access withdrawn in the meantime rejects it.
- It stops while the provider receives the request body and while it waits for admission. These phases have their own limits. The time before and after such a pause adds up to the one budget; no step starts a new one.
- Authentication and routing by the host and writing a complete result to the connection are not measured.
- An exhausted budget returns HTTP 503 without a `scimType`. A write whose commit is confirmed keeps its result even when its cleanup outlasts the budget.
- Bulk has a read budget from request entry through grant resolution, parsing and subject binding; it pauses while the body arrives and while admission waits. Each operation then has a write budget of its own that starts with the authorization preceding its change; creates that refer to each other share one. The access check a planning step runs before a cycle or an error attribution has a read budget of its own.

Some provisioning clients close the connection when a response takes longer than 60 seconds. Keep reception, admission and the budget together below the limit of the clients you serve.

`ScimRequestBodyOptions.MaximumJsonDepth` defaults to 64 simultaneously open objects and arrays across the decoded SCIM request. Register a `ScimRequestBodyOptions` instance with a positive integer to change the limit. The outer object counts as one. Resource writes, PATCH, Bulk and POST search share this limit, including unknown fields and nested operation envelopes. An application parsing search requests through the protocol package can pass the same limit to `ScimSearchRequest.ParseBody`. Exceeding the limit returns a SCIM HTTP 400 response without a `scimType`. The provider checks the entire Bulk before its first mutation. Accepted asynchronous operations retain the depth used at admission across host restarts. Separate hosting, byte and operation-count limits still apply.

`ScimRequestBodyOptions.MaximumPatchOperations` defaults to 100 and accepts positive integers. It applies to each PATCH, including each PATCH inside Bulk. An accepted asynchronous operation retains its PATCH limit across host restarts.

Request bodies outside Bulk are limited to 10,485,760 bytes by default; pass `maxBodyBytes` to `MapScimProvider` to change the limit. It covers resource creation, PUT, PATCH and POST search, including registered resource types. Bulk has its own budget in `ScimBulkOptions.MaxPayloadBytes`, and the push and poll routes of security events have theirs in `ScimSetTransportOptions.MaximumBytes`. All three default to 10,485,760 bytes, and none of them changes the others: a lower `maxBodyBytes` does not lower the limit for Bulk or for security events. A body over the limit returns HTTP 413 with a SCIM error that names the limit and has no `scimType`. A PATCH with more operations than `MaximumPatchOperations` returns HTTP 400 without a `scimType` before any change is made.

The server's own request body limit applies before the provider reads a body, and the provider never raises it. Kestrel, HTTP.sys and IIS default to 30,000,000 bytes, above both SCIM defaults. `/ServiceProviderConfig` publishes as `bulk.maxPayloadSize` the smaller of the Bulk budget and the server limit for `/Bulk`. That server limit is the size-limit metadata on the Bulk route, such as `RequestSizeLimitAttribute`, when present; otherwise it is the server-wide limit the discovery request carries in `IHttpMaxRequestBodySizeFeature`. Size-limit metadata on the discovery route itself cannot be told apart from the server-wide limit. IIS also applies `maxAllowedContentLength`, and a reverse proxy can apply its own limit. The application sees neither, so keep them at or above the published value. A request above the server limit receives the server's HTTP 413 without a SCIM error. A host that calls `UseScimKestrelHosting` logs warning 4016 at startup for each SCIM route that reads a body and whose Kestrel limit, after size-limit metadata, is below the provider's limit for that route. [ASP.NET Core request body size](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.http.features.ihttpmaxrequestbodysizefeature?view=aspnetcore-10.0)

A successful synchronous PATCH returns HTTP 200 with the updated resource. Set `ScimProvisioningAccess.PreferNoContentForPatch` to answer with HTTP 204, no content and no `Content-Length` header instead. A request that names `attributes` still receives HTTP 200 with the selected representation; `excludedAttributes` alone does not. The `ETag` of a 204 response is the one a GET of the same representation returns.

By default, PUT, PATCH and DELETE do not require `If-Match`, so clients that never send a precondition keep working. Such a client can overwrite a change made after its last read. A request that does carry `If-Match` is still evaluated: a version that no longer matches returns HTTP 412 and changes nothing. [RFC 7644 section 3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14) Set `RequireIfMatch` on the channel, or `ScimProvisioningAccess.RequireIfMatch` for one operation, to require a version precondition on PUT, PATCH and DELETE of an existing resource. The request must carry `If-Match` with at least one entity tag; a missing header or `If-Match: *` alone, which only asks whether the resource exists, returns HTTP 428 with `Cache-Control: no-store` and no change. Clients that send no precondition cannot write under this policy. It applies to individual HTTP operations, not to the `version` of Bulk operations. [RFC 6585 section 3](https://www.rfc-editor.org/rfc/rfc6585#section-3)

Set `ScimRequestBodyOptions.PatchPathLimits` to a `ScimFilterLimits` instance
to change the depth, condition count or decoded UTF-8 byte limit of each
complete PATCH path. The defaults are 32 open groups or value paths, 100
atomic conditions and 65,536 bytes. Each path in an individual or Bulk
PATCH receives its own budget. Bulk reference resolution and the write
service use the same limits. Deferred PATCH execution retains the limits
accepted for that request across restarts. To use the same policy for search and PATCH, assign the
same immutable instance to this property and `ScimSearchOptions.FilterLimits`.

### Option values checked at startup

The provider reads its option types as instances the host registers in the
service collection, for example
`builder.Services.AddSingleton(new ScimBulkOptions { MaxOperations = 200 })`.
Every `Map...` entry point and `WithScimRequestTargetLimit()` check the
registered instances before adding endpoints. A value outside its range
stops the host with an error that names the entry point, the option, the
value and the allowed range, instead of failing each request later.

| Option | Allowed range |
|---|---|
| `ScimRequestTargetOptions.MaximumBytes` | a positive number |
| `ScimOperationBudgetOptions.Read`, `.Write` | more than zero and at most 4294967294 milliseconds |
| `ScimRequestBodyOptions.MaximumReceptionTime` | more than zero and at most 4294967294 milliseconds |
| `ScimBulkOptions.MaxOperations`, `.MaxPayloadBytes` | a positive number |
| `ScimAdmissionOptions.Capacity` | a positive number |
| `ScimAdmissionOptions.QueueCapacity` | a positive number or no value |
| `ScimAdmissionOptions.MaximumWait` | more than zero and at most 4294967294 milliseconds |
| `ScimSearchRateOptions` | the rules `AddScimSearchRate` applies |

The upper bound of the time limits is the longest delay a .NET timer
accepts.
[CancellationTokenSource constructor](https://learn.microsoft.com/en-us/dotnet/api/system.threading.cancellationtokensource.-ctor?view=net-10.0)
`ScimAdmissionOptions` is not checked when the host registers its own
`IScimAdmissionCoordinator`, because the built-in coordinator and its
options are then unused. `ScimRequestBodyOptions.MaximumJsonDepth` and
`.MaximumPatchOperations` reject a value that is not positive when the
instance is created. `ScimAsyncOptions` and `ScimSetTransportOptions` are
checked when `ScimProviderDiagnostics.Inspect` runs and when their workers
start. `MapScimProvider` checks both only while an `IScimAsyncAuthority` is
registered, and `ScimSetTransportOptions` also while an
`IScimSetFeedAuthority` is registered; `MapScimSetDelivery` checks
`ScimSetTransportOptions` while an `IScimSetFeedAuthority` is registered.
Without these contracts mapping succeeds with invalid options, and the host
fails when the workers start. An invalid value fails with an
`ArgumentOutOfRangeException` that names the option. To check both before
the host starts, independently of the registered contracts, call
`ScimProviderDiagnostics.Inspect(app.Services)` after building the host.
The delivery worker interval and `ScimSearchRateOptions` passed to `AddScimSearchRate` are
checked by the registration method that takes them.
The check reads the instances through a service scope and constructs none
of the store or resolver services.

Search options are part of the `ScimSearchGrant` the host resolver returns
for a request, so they cannot be checked at startup. A grant whose options
are outside their ranges makes the search answer HTTP 503 with a SCIM error
that names no option, and the provider logs error event 4014 with the
resource type. `ScimSearchHosting.ValidateAsync` reports such a binding
before requests arrive; see "Check configured search bindings".



### PATCH selectors on protected fields

A selector such as `contacts[type eq "work"].label` tests the stored
`contacts.type` and writes `contacts.label`. Grant field read access for
the list and predicate path, and write access for the list and target.
These grants are scoped to the current tenant, source and caller.

When a selector tests a never-returned or write-only field, register
`IScimProtectedPatchSelectorAuthority` to approve comparison for the
specific resource and path. The default denies this comparison. The host
receives the resource identity, schema and path and can make its decision
without handling the filter literal or stored value. A protected parent
and its tested child each need approval. For returnable custom attributes
kept in protected storage, the store checks the existing
`IScimCustomFieldDisclosure` policy. A denied selector returns HTTP 403
and rolls back earlier operations in the same PATCH.

### PATCH selectors: replacement values, queued requests and races

A `replace` on selected records of a complex list, such as
`contacts[type eq "work"]`, stores the submitted object in place of each
selected record. As in POST, PUT and a PATCH of the whole list, members
the schema does not define are ignored. A value left without any defined
member, such as `{}`, and `null` remove the selected records. A defined
member of the wrong type returns HTTP 400 with `invalidValue`.
[RFC 7644 section 3.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.1),
[section 3.5.2.3](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.3)

A value selector such as `tags[value eq "old"]` selects elements of a
multi-valued attribute of simple values for every client. A selector on a
single-valued attribute returns HTTP 400 with `invalidPath`.
[RFC 7644 section 3.5.2.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.2)

Two PATCH, PUT or DELETE requests that change the same resource at the
same time are never merged from one loaded state. The second waits until
the first has committed and then works on the committed state: a PATCH
that selects by value selects from that state, and a request whose
`If-Match` carries the state before the first change returns HTTP 412 and
stores nothing.

### Reconcile an unconfirmed write

Concurrent membership writes can contend for database locks even across tenant or source boundaries. A recognized database conflict during EF commit yields a SCIM 503. A host observing `ScimTransactionEvidence` sees `Unknown` when the commit call did not confirm the outcome. A callback can fail after the database applied the write. Use a fresh context and check the operation's durable evidence before repeating any effect. For a versioned resource, re-read it with current authorization and use its expected version for a further conditional write. A confirmed rollback before commit is recorded as `RolledBack`.

Any other database failure that reaches the provider before the response starts returns a SCIM error with HTTP 500 and no `scimType`; the detail names no database text. A resource request reports that the operation could not be confirmed. Inside Bulk, a failed operation receives this error as its own result and the other operations keep theirs. A failure outside every operation, such as while accepting an asynchronous Bulk request, fails the whole Bulk request the same way. Treat the outcome as unknown and reconcile as described above. [RFC 7644 section 3.12](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12)

Every other exception that reaches a provider endpoint before the response starts, including one from the host's resolvers or resource service, returns HTTP 500 with `Cache-Control: no-store` and a SCIM error whose detail is `The request could not be completed.`; the response names neither the exception type nor its message. The provider logs the failure with event ID 1601 and the exception. A cancellation of the client's own request and the server's rejection of the connection's framing, such as a request body slower than the minimum rate, keep their own handling. [RFC 7644 section 3.12](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12)

A resource type can mark an extension as required. When the provisioning access a host resolver returns can read the resource type but not such an extension schema, every request on that resource type, including a search and a Bulk operation, returns HTTP 503 with the detail `The configured access to this resource type is unavailable.` and no `scimType`, and nothing is written. The provider logs event ID 1603 with the resource type and the extension. Grant read access to the required extension wherever the resource type is readable. [RFC 7643 section 6](https://www.rfc-editor.org/rfc/rfc7643.html#section-6)

A client reconciling the original conditional PATCH can send the same request with its original `If-Match`. If that validator still matches, the provider evaluates the write normally. If it is stale and the host-bound evidence confirms that exact write under current authorization, the default policy can acknowledge success without advancing the resource revision again. An unmatched stale request receives 412. A newly intended change uses the current representation and its validator. [RFC 9110 section 13.1.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.1)

### Retrying execution strategies

The SCIM context can use a retrying execution strategy, such as one enabled with `EnableRetryOnFailure`. Every provider unit that opens its own transaction runs as a whole through that strategy. This covers resource writes, reads that need a serializable snapshot, searches, fenced deliveries and repairs, and search rate exchanges. After a failure the strategy classifies as transient, the unit starts again from the beginning. Host mappings then run again, so effects outside the database belong after the commit. When the host context already tracked entities and a mapping ran, the provider cannot prove that the tracked graph returned to its prior state; it does not start again, and the context requires a new instance. A fenced delivery or repair that starts again after its commit finds its stored proof and confirms instead of applying twice. [Connection resiliency](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency)

When the strategy retries on failure, the provider does not repeat a lost serialization or deadlock conflict itself; the strategy decides. Without such a strategy the provider repeats a replayable read or write up to four more times. It waits between half and all of a window that starts at 20 milliseconds and doubles with each attempt. When the conflict persists, the request returns HTTP 503 with the detail `The provisioning inventory is busy.` and stores nothing. On PostgreSQL a resource creation that such a conflict rolled back counts as replayable: serializable isolation there can end one of two creations that share no resource, because its predicate locks cover whole index pages, and repeating the creation lets it succeed or meet the winner's conflict. Its host mappings run again on each attempt. [PostgreSQL serialization failure handling](https://www.postgresql.org/docs/current/mvcc-serialization-failure-handling.html)

On MariaDB and MySQL, two units that write the first group memberships of different tenants or sources at the same time can deadlock, because their still empty membership ranges share one locked gap of the membership index. The database ends one of them, which the strategy or the provider repeats like any other deadlock. Once the inventories have memberships, their ranges no longer share a gap and the conflict becomes rare. A host that creates many tenants or sources at the same time should enable a retrying strategy, since the provider's own repetitions are limited. [Doka.EntityFrameworkCore.Graph: concurrent groups of different instances](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/v10.0.1/docs/guides/provider-setup.md#concurrent-groups-of-different-instances-on-mariadb-and-mysql)

### Transaction isolation

Units the provider opens itself run at repeatable read on MariaDB and MySQL and at serializable on SQLite, PostgreSQL and SQL Server. On MariaDB and MySQL the provider locks the rows each of its own decisions depends on before it decides, so its results match those of the serializable engines. Host code that runs inside such a unit, such as resource, membership and create mappings and `BeforeCommit` checks, reads at the same isolation. On MariaDB and MySQL its ordinary reads return the snapshot the unit took at its first ordinary read and do not keep other writers away until the commit. A host check whose answer must still hold at the commit locks the host rows it depends on, for example with `ForUpdate()` or `ForShare()` of the `Doka.EntityFrameworkCore.MySql` provider, or writes a row that the competing host operation writes as well. With `innodb_snapshot_isolation` on, the default of MariaDB 11.8 and 12.3, a locking read of a row that another transaction changed after the snapshot ends the unit with a serialization failure, which the provider reports like any other conflict. [MariaDB innodb_snapshot_isolation](https://mariadb.com/kb/en/innodb-system-variables/#innodb_snapshot_isolation) [MySQL consistent nonlocking reads](https://dev.mysql.com/doc/refman/8.4/en/innodb-consistent-read.html)

A failure at or after the commit of a provider write is never repeated, because the first attempt may have committed. The strategy receives the original failure instead of a further attempt. One case is proven instead: when the COMMIT of a resource creation on PostgreSQL reports a serialization failure (SQLSTATE 40001) or a deadlock (40P01) and a fresh read finds none of the identity reservations the creation wrote, nothing was stored. That creation is recorded as `RolledBack` and repeated like a creation rolled back before its commit, by the strategy or by the provider. Any other commit failure, a failed fresh read or a reservation that is found keeps the outcome unknown. A recognized lock conflict there returns HTTP 503 with the detail `The provisioning commit could not be confirmed.`; any other failure is reported as described above, with HTTP 500 and no database text. Reconcile the outcome as described above. A search rate exchange reports the same case as `ScimSearchRateUnavailableException` with `OutcomeUnknown` set.

A provider unit that joins a transaction of the host never repeats work itself. The strategy of the host repeats the host's whole unit.

### Confirm a repeated conditional write

The acknowledgment above needs the host. Set `ScimProvisioningAccess.LogicalWrite` in the provisioning access resolver to a `ScimLogicalWriteIdentity` with an operation identifier, a client incarnation and an authorization revision. All three values must be non-blank; an identity with a blank value counts as no identity. Supply the same identity for the original request and for its repetition. What each value has to cover is described under [Confirmation of a conditional write](journal.md#confirmation-of-a-conditional-write).

With a bound identity, a PUT or PATCH that changes the resource under `If-Match` or `If-Unmodified-Since`, or a Bulk PUT or PATCH that names a `version`, stores evidence of that write. A date precondition takes part only when the host supplies `RepresentationLastModified`. When the same request arrives again under the same identity and its precondition no longer holds, the provider answers with the original success instead of 412: the single request returns HTTP 200 with the same body, or HTTP 204 for a PATCH under `PreferNoContentForPatch` without `attributes`, and the Bulk operation returns the same result with its `version`. The PUT validator rules of the original response apply as well. The repetition changes nothing. It adds no journal entry and no delivery message.

Without that evidence the repetition is an ordinary failed precondition. The provider returns HTTP 412 with the detail `A request precondition was not met.` and no `scimType` when the host supplied no identity for the original write or for the repetition, or when the operation identifier differs. Inside Bulk the operation carries this error as its own result.

Set `StrictWritePreconditions` on the grant to answer 412 even when the evidence proves the same write. A write committed while the setting is on stores no evidence, so its repetition stays a 412 after the setting is turned off again.

DELETE is never confirmed. A repeated DELETE of a removed resource returns HTTP 404 as a single request and as a Bulk operation, and a DELETE with an obsolete precondition returns 412 and keeps the resource.

Evidence that exists but cannot be authenticated is neither a success nor a failed precondition. After the Data Protection key ring that sealed it is lost, the repetition returns HTTP 503 with the detail `Conditional write evidence protection is unavailable.` and no `scimType`. Inside Bulk only the affected operation carries the 503. The resource, the journal and the delivery messages stay as they were.

## Bulk dispatch and admission

A PATCH inside a Bulk request can select a group member by a temporary
reference such as `members[$ref eq "bulkId:newUser"]`. The planner resolves
the referenced create before applying the selector. It substitutes the
resource location for a reference field and the resource ID for
`members.value`. A text field keeps its literal value.

`MapScimProvider` maps `POST /Bulk`. The caller's trusted `ScimDiscoveryAccess` supplies the transaction scope, provisionable resource types and external address. Every operation obtains its ordinary provisioning grant and uses the same resource service as its corresponding single-resource request. Bulk is active without further registration and accepts 1000 operations and 10485760 bytes per request. A registered `ScimBulkOptions` changes these limits for the host. A connection's `ScimServiceCapabilities` can lower them with `bulkMaxOperations` and `bulkMaxPayloadSize`; the lower value of host and connection is enforced and published in `bulk.maxOperations` and `bulk.maxPayloadSize`. A request with one operation or one byte more returns HTTP 413. Passing zero for either limit is the one switch that turns Bulk off for that connection: `POST /Bulk` returns HTTP 501 and discovery publishes `bulk.supported: false` with zero limits. Combining a zero limit with a positive one is rejected when the descriptor is created. [RFC 7644 section 3.7.4](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7.4) The success body comes from the operation's authorized response projection. `IncludeSuccessResponses` controls optional success bodies.

When create operations refer to each other, the Bulk planner reserves their final IDs and resolves their typed references together. With the EF store, only the mutually dependent creates share a database commit. A failed component rolls back its resource writes, membership changes and journal entries. Independent operations keep their individual results and follow `failOnErrors`. Once the error threshold is reached, every remaining operation is reported in the response with HTTP 424, no `scimType` and the detail "The Bulk error threshold was reached before this operation." and is not run. RFC 7644 section 3.7 describes failing the remaining operations, while the example in section 3.7.3 returns only the error and the results before it; the provider reports the remaining operations so that every operation of the request has a result. [RFC 7644 section 3.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7) The async worker uses the same component and its originally reserved subject IDs. Custom resource services supporting circular creation implement `IScimBulkCycleStore`. [RFC 7644 section 3.7.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7.1)

`ScimAdmissionOptions` defaults to 32 simultaneous logical operations per running host. A full host rejects new work with HTTP 503. The budget belongs to the running host, not to a route group, tenant, provisioning source, client or service scope: every resource read, search, write, Bulk request, `/Me` request and discovery request of that host draws on the same permits, and mapping or registering the provider more than once adds none. Registering the resource store for a further context adds none either; each provider service is registered once, so the store registered first keeps serving the provider. A second host has a budget of its own. The host reads `ScimAdmissionOptions` when it first needs a permit and keeps those limits until it stops; replacing the registered options afterwards changes nothing, so restart the host to apply new limits. No header, query parameter or body member of a request selects a budget or the Bulk reservation unit. Discovery counts like any read: `/Schemas`, `/ResourceTypes` and `/ServiceProviderConfig`, with or without an item and for anonymous and authenticated callers alike, hold one permit while the provider asks the access resolvers and builds the document, and return it before the response is written. A full host answers them with the same HTTP 503, and `AllowWaiting` queues them like other requests. A discovery request that is challenged for authentication is answered before admission. Enabling `AllowWaiting` uses a FIFO queue with capacity equal to the active capacity and at most one second of waiting by default. `NewestFirst` changes the next waiter on release. Full queues reject newcomers. `ScimBulkOptions.ReserveSerialRequest` selects one reservation for the whole serial request. `ForceSerial` disables parallel dispatch. Automatic pair execution requires both a scoped writer independence proof and an active `IScimBulkHostIsolation` guard covering external authorization and effects through completion. The built-in EF proof covers existing Users' `displayName` PATCHes on mapping-free writers with separate contexts and connections. Under the guard it checks both users' manager assignments in the request inventory. A manager and employee run in request order, as do pairs whose stored reference lacks a proven local target. The host guard must keep both manager assignments stable through both commits.

Pairs run only where independence is proven. A writer with any `IScimResourceMapping`, `IScimMembershipMapping` or `IScimCreateMapping` keeps every Bulk request serial. This includes a mapping registered with `AddScimSharedTransactionMapping` and durable delivery registered with `AddScimTargetDelivery`, and it also applies to resource types the mapping does not serve, because the built-in proof cannot know the effects of host code. A replaced `IScimUserNamePreparation`, contexts that share one connection, and a writer with tracked rows or an open transaction keep the request serial as well. The built-in proof grants pairs only with the SQLite adapter and the MariaDB and MySQL adapter, where two overlapping writes to one inventory never end each other: SQLite lets the second wait for the first, and MariaDB and MySQL write the disjoint rows of the two users and let the second wait at an existing compatibility fence row. With PostgreSQL one of two overlapping writes to one inventory loses its commit, and SQL Server is not qualified, so with these adapters every Bulk request runs in request order. A host that needs pairs with such writers registers its own `IScimResourceService` that implements `IScimBulkResourceIsolation`. The provider asks the service of the request through `CanExecuteScopedPairAsync` and passes the services of the two dispatch scopes; true runs the pair, false keeps request order. Answer true only for effects the host has actually checked for both operations under its `IScimBulkHostIsolation` guard. With shared admission, the second operation of a pair takes a `Request` permit from the shared ledger and returns it with the pair; without a free second permit both operations run in request order. A `/Me` operation, a source with an active Entra compatibility binding and several tenants or sources on one host follow the same rules, and a pair only reaches resources of its caller's inventory. A Bulk request that was accepted for asynchronous completion never runs pairs: the worker executes its operations one after the other in dependency order, and each completion stays bound to its original zero-based index.

A Bulk request never joins a transaction of the host, because each operation commits in a unit of work of its own. A request that arrives while the host holds a transaction on the context of the request or an ambient `TransactionScope` is refused before its first operation with HTTP 500, no `scimType` and the detail "A Bulk request cannot run inside a host transaction."; nothing is written and no permit is taken. A single create, replace, patch or delete request is refused the same way when the host holds such a transaction or has unsaved changes on the context of the request; its detail is "A SCIM write cannot run inside a host transaction or beside unsaved host changes." Reads are not refused. A custom resource service reports this state by implementing `IScimHostUnitOfWork`. Put host work that has to commit together with one operation into an `IScimResourceMapping`.

When the second commit of a pair is lost, or the host stops between the two commits, the committed operation keeps its resource revision and its journal entry and its permit and the host guard are released. The other operation reports its own HTTP 500, or the request ends without a response. To reconcile, repeat the same Bulk request with the original `version` values and the same `ScimLogicalWriteIdentity`, with the operations at their original positions, as described under [Confirming a repeated conditional write](#confirm-a-repeated-conditional-write).

To coordinate several hosts, register `AddScimSharedAdmission<TContext>()` in each host using the same database and table prefix. The EF model seeds the coordination row. Use `EfScimAdmissionCoordinator<TContext>.ConfigureAsync` to change the shared policy. An occupied permit survives process loss. Privileged recovery uses `GetOutstandingAsync` and `RecoverAsync` after the host verifies completion, rollback and cleanup for that exact permit and owner. Keep these operational services within the host's administrative boundary.

A host chooses its admission scope when it is built. With the registration it uses the shared budget for its whole lifetime; without it, it uses its own local budget. A running host does not switch between the two. Work admitted by a host without the registration is counted only in that host's local budget and never appears in the shared ledger. While hosts are being moved to the shared budget, the shared limit therefore covers only the hosts that already carry the registration; stop the remaining hosts or let their work finish before relying on it.

When the coordinator fails while the provider asks it for a permit, the request is rejected with HTTP 503, no `scimType` and the detail "The SCIM operation capacity could not be confirmed.", and the provider logs warning event 4019. This holds for a database failure of the shared coordinator and for any other exception of a coordinator the host registered itself. A cancelled wait stays a cancellation, and a `ScimProtocolException` the coordinator throws, such as its own HTTP 503 for an occupied budget, reaches the client unchanged. Inside Bulk the affected operation receives the error as its own result and the operations before it keep theirs; when the reservation of `ReserveSerialRequest` cannot be obtained, the whole Bulk request is rejected and no operation runs. Reading an asynchronous result is rejected the same way; nothing has started for that read, so the client can read again later. An individual request refused this way did not run and can be repeated as it is. For Bulk the safe repetition depends on where the refusal happened. When the reservation of `ReserveSerialRequest` was refused, no operation ran and the whole request can be repeated. When a single operation was refused, the operations before it may have been applied: inspect each result, keep the successful operations and their `bulkId` references, and resubmit only the outstanding operations. Event 4019 alone does not mean that anything was rolled back. The provider never falls back to a local budget. When a permit cannot be returned after its operation finished, the client still receives the result of that operation, the provider logs warning event 4018, and the permit stays occupied until `RecoverAsync` releases it. While the asynchronous worker cannot obtain a permit, it takes no work, logs the failed scan as an error and tries again at its next `WorkerInterval`; accepted operations stay pending and run after the coordinator answers again.

Waiting in shared mode needs no synchronized clocks. Each host needs only a steady clock of its own, one that advances at the normal rate. A queued caller ends at the deadline its own host stored at entry; changing `MaximumWait` or the order later neither extends nor shortens it. No host judges the deadline of another host's caller by its own wall clock. While a host has queued callers it renews a mark in the coordination row at an interval of one eighth of the wait, at least every second and at most every 50 milliseconds. Another host removes a queued caller only on time it measured itself: after it saw the same mark unchanged for four renewal intervals, which means the caller's host stopped, or after the wait that was left when the mark was written has run out. With the default wait of one second a stopped host's caller therefore leaves the queue 500 milliseconds after another host first looks at it, and never later than four seconds for any configured wait. Until then it keeps its place: under FIFO the callers behind it are not served, and a request that does not wait is rejected with HTTP 503. Each host counts from its own first look, so a host that restarts counts anew; a host that keeps running for the stale time removes the entry. A host whose mark other hosts saw unchanged for four renewal intervals, for example because it could not reach the database that long, loses its queued callers; they receive HTTP 503.

Every permit states its use, a `ScimAdmissionUse`: `Request` for one logical operation of an HTTP request, `Worker` for the execution of accepted asynchronous work, and `SerialReservation` for the single reservation of a Bulk request under `ReserveSerialRequest`. The use labels the permit for diagnosis and never changes its cost; all uses draw on the one budget. `ScimAdmission.GetSnapshot(services)` returns a `ScimAdmissionSnapshot` of the host's built-in budget: its capacity, the occupied permits per use and the number of queued callers. It returns null when the host registered a coordinator other than `ScimLocalAdmission`. `ScimAdmission.GetSnapshot` reads the built-in budget only. In shared mode, `EfScimAdmissionCoordinator<TContext>.GetSnapshotAsync` returns the same `ScimAdmissionSnapshot` for the shared budget of all hosts: the configured capacity, the occupied permits per use and the queued callers whose wait has not ended by the clock of the reading host. `GetOutstandingAsync` lists every occupied permit of all hosts with its owner, acquisition time and use. A custom `IScimAdmissionCoordinator` receives the use as the first argument of `EnterAsync` and `TryEnterAsync`. The snapshots and the list carry no tenant, source, client or request data, and none of them shows accepted asynchronous work that waits for a worker, because such work holds no permit; the asynchronous store counts it.

### Filter evaluation

The EF store translates every search filter into the database query; it does not load candidates to filter them in memory. `ScimFilterEvaluator` applies the same rules to a single resource without EF Core or ASP.NET Core, for example in a host's own component. Both honor `caseExact`, compare `gt`, `ge`, `lt` and `le` by the attribute type, and require all conditions inside a value path such as `emails[type eq "work" and value co "home"]` to hold for the same list element. A comparison operator, including `ne`, selects only resources that have a value for the attribute; to include resources without one, use `not (displayName eq "x")` instead of `displayName ne "x"`. A comparison of a multi-valued complex attribute without a sub-attribute, such as `emails co "example.com"`, compares its `value` sub-attribute, as the example filters in RFC 7644 Figure 2 do; a comparison of a singular complex attribute such as `name eq "x"` is rejected with `invalidFilter`. [RFC 7644 section 3.4.2.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.2)

### Search authorization and continuation

A client binding can use `ScimSearchOptions.BodyPrecedenceFields` to let a
POST search body override specific URL fields. By default a double
specification returns HTTP 400. Even with this option, duplicate projection
lists must name the same set of paths with matching spelling. This preserves
the URL's requested and excluded fields. A client continuing such a search
must repeat the overridden URL parameter as well as the body parameter.
Changing only the losing URL value invalidates the cursor.

A single-valued search parameter that occurs more than once in the URL returns
HTTP 400 without `scimType`. A client binding can set
`ScimSearchOptions.AllowIdenticalDuplicates` to accept repetitions that carry
the same value after one URL decoding, so `count=1&count=%31` counts as one
`count=1`. Values are compared as text before any number or case handling:
`count=1&count=01` and `startIndex=0&startIndex=-1` stay rejected, and the
accepted value still has to pass every normal check. A cursor is bound to the
repeated form it was issued for.

Both exceptions are granted per client binding and never by anything the
request carries. Body precedence applies only to the fields the binding names;
there is no switch for all fields. Whenever a search actually uses one of the
exceptions, the provider logs information event 4017 with the policy revision
of the grant and the names of the affected fields, and never their values.

A `ScimSearchGrant` binds a tenant, source and actor to the authorized object
inventory returned by the host. An empty ID set denies all objects. A null set
grants the whole inventory within that tenant and source. Schema and field
permissions still apply.

A `ScimProvisioningAccess` without a search grant searches the whole inventory
of its tenant and source with the default search options. Search authorization
by the channel and the provisioning resolver, field read grants and the search rate limit apply
unchanged. Such an access carries a fixed authorization revision. The host
therefore cannot end a running cursor by changing a revision, although field
and object rights are evaluated again for every page. A host whose search
policy changes at runtime passes an explicit grant with its own revision. A
cursor issued without a grant ends with `invalidCursor` once the host supplies
a grant, unless that grant allows continuation from the prior revision. Add a `ScimSearchFieldProfile` for disjoint ID sets
whose users have narrower field visibility. The same field policy must govern
the individual GET. For example, a missing grant on `displayName` omits this
field from the resource and excludes that object from requests filtering or
sorting on it. SQL applies this check before counts, ordering and pagination.
Host-supplied alternative views and count estimators receive the same field
variants and must implement their restrictions.

Enterprise User searches can filter and sort by `manager.displayName`.
On the employee search grant, set `ManagerDisplayTargets` to the User IDs
whose resource, identity fields and display name this actor may read in the
current tenant and source. For example, `new ScimManagerDisplayTargets([])`
authorizes no targets and `new ScimManagerDisplayTargets(null)` authorizes
the entire User inventory. Use the same authorization policy for individual
target reads. An omitted grant leaves the point-read callback available for
returning manager names. A filter or sort on the name needs the target set
to apply that policy in SQL before counting and paging. The provider rechecks
the target grant before releasing counts and cursor pages.

Apply `WithSchemaReadPolicy` and `WithReadPolicy` to the authenticated
`ScimProvisioningScope` to set the maximum data this caller may read.
For example, a source may see a user's login and have no access to the
enterprise extension. A broader grant on an individual search still
excludes that extension. Filtering on its employee number returns 403,
including on a count-only search. A count-only search on an allowed
login can still return the matching total.

The compact `IScimResourceStore` methods return null for hidden nullable
profile fields. Their receipt includes the ID, resource type, creation and
modification times, and revision. If the caller lacks access to those
required fields, a lookup hides the resource by default. A compact create
requires those grants through the end of mapping or it rolls back.
When the scope supplies a service base, compact User and Group lookups
check the persisted source binding in the same transaction as the lookup.
A changed base or explicit reference endpoint catalog yields a SCIM 503.
The caller retains ownership of a transaction it supplied.

For a custom collection such as `Group` at `/Teams`, pass the mounted
catalog to the local operation with `scope.WithReferenceCatalog(catalog)`.
`CreateGroupAsync` and `GetGroupAsync` then use the same Group definition
as HTTP. An explicit source reference catalog takes precedence. The same
rule applies to User. Use `IScimResourceService` with the specific type
definition for separately named resource types such as Employee.
If Employee owns `/Users` and the source has no User definition, the
compact User methods return 503 before writing any data.

Set a new nonsecret `PolicyRevision` whenever grants change. Hosts can revoke
all cursors of a trusted actor in a tenant/source via the scoped
`IScimCursorAuthorization.InvalidateAsync`. Call it for rights transitions
between searches, including account retirement or revoke-and-regrant. The host
must coordinate the revocation with publication of the new rights. The shared
cursor store observes policy changes seen during search and persists random
epochs for the actor and each search audience. Returning to an old observed
policy does not restore expired permissions or resurrect previously invalidated
cursors. Restoring an old database backup requires the host to rotate the
affected authorization epochs before reopening access.

Configure the public service base to match the mounted SCIM route, including
an optional version segment such as `/scim/v2`. EF binds the reference base
and endpoint mapping to each source inventory when it is first written.
Changing that binding for an existing inventory can change the meaning of
stored relative references. Resource reads, searches and resource mutations
return a SCIM 503 if the configured binding differs from the persisted one. Restore the
matching host configuration before retrying.

Within a tenant and source, retain the registered collection endpoint for
each resource type already in use. For example, an existing Team at
`/Teams` cannot be read, overwritten or deleted through a new registration
at `/Renamed`. Creation and search also check the endpoint keys of existing
resources of that type. A conflicting registration returns 503. Distinct
resource types can have their own collection paths in the same inventory.

A numeric version segment can also belong to a collection name. With the
mount `/scim/v2` and collections `/Staff` and `/v2/Staff`, the respective
resource URLs are `/scim/v2/Staff/A` and `/scim/v2/v2/Staff/A`. Membership
writes and reference filters resolve the actual mounted collection first.
A version alias can identify a target when the registered route leaves it
unambiguous.

A path whose first segment names another protocol version, such as `/v1/Users`
or `/v3/Groups/1`, and that no registered collection serves, receives HTTP 400
with `scimType` `invalidVers` and the detail "The specified SCIM protocol version
is not supported.". Version 2 is the only supported version. `MapScimProvider`
serves its routes both directly below the mount and behind an additional `/v2`
segment, as section 3.13 allows; a request without the segment runs as version
2.0. A collection registered as `/v2/...` keeps its own path. The entry points
that map a single feature leave the `/v2` segment to the host.
[RFC 7644 section 3.13](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.13)

Individual GET and HEAD requests resolve the object grant again after the
resource read. A changed representation grant yields 503 before conditional
headers are evaluated. A retry selects the fields and ETag for the current
grant. If the object is no longer visible or the direct /Me binding has
moved, the default response is 404. The host resolver must expose current
grants and alias bindings on repeated calls within a request.

Search resolves the host grant again before releasing a page, including a
count-only response. The resolver must observe revocations on repeated calls
within one HTTP request. If the admitted grant disappears or its revision
changes during the database query, the first page returns 503 and a cursor
continuation returns 400 with `invalidCursor`. Both omit the result list,
total and cursor. A client can retry the search under its current grants.

The default invalidates affected cursors. `CanContinuePriorRevision` allows
the host to prove an approved pure rights expansion against a specific prior
revision. `RetainAfterAuthorizationChange` explicitly allows the broader
alternative that also retains positions after a restriction. Every page still
uses the current rights and count. The explicit administrative invalidation
hook overrides both modes. Keep the shared Data Protection key ring available
to every serving instance through cursor expiry. Reference-only mode uses the
same protected continuation and expiry contract.

`ScimSearchOptions` defaults to live keyset pagination, with cursor and offset
available, a 100-resource default (`DefaultPageSize`) and a 1000-resource
maximum (`MaximumPageSize`). An administrator bounds every page of a client
grant with `MaximumPageSize`: a first page that names the `cursor` parameter
with a larger `count` receives `400 invalidCount`; an offset request and a
request without a pagination parameter are capped, also when the default
method serves them by cursor, because RFC 9865 takes effect through the
`cursor` parameter. A continuation repeats the `count` of its first page. `CursorLifetime` bounds how
long each cursor stays valid. There is no separate ceiling on the number of
open cursors.
`ScimSearchOptions.FilterLimits` sets three independent limits per complete
GET or POST filter. The defaults are 32 simultaneously open groups or value
paths, 100 atomic conditions and 65,536 decoded UTF-8 bytes. Repeated
conditions count separately. A value path shares the enclosing filter's
condition budget. A budget rejection returns HTTP 400 and identifies the
effective limit in `detail`, omitting the submitted expression and `scimType`.
After resolving access, GET and POST search check the raw request target
before reading the filter or search body. The limit is the host request
target limit, `ScimRequestTargetOptions.MaximumBytes` (8,000 bytes by
default). `ScimSearchGrant.MaximumRequestTargetBytes` can only lower it for
one binding; a larger value has no effect. A target over the limit receives
HTTP 414. A filter within the
target limit can still exceed its own decoded byte limit and receive HTTP 400.
POST /.search carries long filters in the body without enlarging the URL.
`/.search` below the base path or a collection accepts POST and OPTIONS;
every other method receives HTTP 405 with `Allow: POST, OPTIONS`, in any
letter case of the segment. For that reason `.search` is not an admissible
resource identifier: an identifier generator that returns it, in any letter
case, fails the creation with HTTP 500.
Leave `ScimSearchOptions.DefaultMethod` unset to use whichever pagination
method the service capabilities enable. A default set on purpose must name an
enabled method. If the service capabilities disable it, or it names cursor
pagination while the cursor services are missing, the startup inspection
reports the resource type as a missing prerequisite and its searches answer
HTTP 503 until the default or the capabilities are corrected.
`AllowPreviousCursor` controls reverse navigation, `AllowFilter` and
`AllowSort` control explicit use of the corresponding parameters. Discovery
for an authenticated binding combines those settings with service-level
capabilities. Optional discovery details explicitly omitted by the host stay
absent. For anonymous discovery the host publishes its public configuration.
When computing authenticated search capabilities, discovery checks activation
of an Entra connection only for a matching tenant, source and service base
with a visible resource schema and a usable search grant. An inactive binding
for such a grant yields a SCIM error with status 503. A group grant without
permission to read its resource identity also leaves a root search over
authorized users available.
For each readable type in a root search, resolve the same tenant, source,
actor, service base and Entra connection. Two active Entra connections in
one source still identify separate bindings. Conflicting bindings yield a
SCIM 503 error. If the binding changes before response release, a search
withholds the page and a direct resource read conceals the object.
For a root search, all participating grants bound the raw request target
and encoded continuation size. The smallest applicable limit wins. A new
cursor expires at the shortest applicable lifetime and uses a durable
reference if any participating grant requires one. These rules also apply
when the current page contains resources of just one type.
A separate `MaximumMatchingResources` ceiling rejects genuinely oversized
authorized result sets with `400 tooMany`, before page size or seek can conceal
their size. Leave it unset when all authorized result sizes are acceptable.

`IScimSearchConsistency` selects an explicitly qualified host view by stable
contract ID. The live default issues ordinary relational seeks. For snapshot
semantics the host must retain membership and corresponding resource values
and revisions until expiry, recheck current rights on each page, and document
deletion and cleanup behavior. The position's `ViewState` is carried inside
the protected cursor. Changing the view contract invalidates the continuation.
Return each resource ID at most once within a page, including root search
across resource types. A repeated ID makes the page inconsistent. The HTTP
endpoint returns 503 before publishing that page or its cursors. Identity
comparison is case-sensitive. [SCIM resource identity](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.1)

## Source-owned password verifiers

`AddScimResourceStore<TContext>()` installs the managed Bouncy Castle 2.7.0 Argon2id implementation. Grant the incoming client write access to the User schema's `password` field if it supplies credentials. Assignment uses the configured policy, Unicode preparation and a fresh random salt. The default verifier uses Argon2id version 19, 19 MiB, two passes, one lane, a 16-byte salt and a 32-byte tag. One derivation may run at a time per host service provider. Its slot stays occupied until the cryptographic call returns, including when a request is cancelled.

To use host-qualified cryptography, register `AddScimPasswordProcessing<HostArgon2id>()` on the same service collection. Register `IScimPasswordPepper` when the source uses a host-managed secret. Its `ResolveVersion` must resolve the exact recorded context and key reference across rotations. Keep authorized historical cost profiles in `ScimPasswordProfile.HistoricalProfiles` when changing host-specific parameters. The built-in reader recognizes the 19 MiB/t2/p1 and 64 MiB/t3/p4 profiles with 16-byte salts and 32-byte tags.

Trusted host code can call `ScimCredentialProcessor.VerifyAsync` after obtaining a verifier under current source, object and credential-comparison authority. It checks the stored format and cost profile before allocating KDF work, then compares the full derived tag in fixed time. SCIM response projection keeps the password write-only. Collection password filters have a separate authorization and search-index qualification contract. [SCIM User schema](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1) [Argon2 version 1.3](https://www.rfc-editor.org/rfc/rfc9106.html)

## Temporal search quotas

All ordinary search endpoints consume permits from the host's temporal rate policy. The installation guide describes the default shared budgets, configuration, migration, authorized gateway integration and observable failure behavior. [Search rate limits](guides/search-rate.md)

### Validators after a PUT

Two binding RFCs contradict each other after a PUT whose stored representation
differs from the received body, for example because the provider canonicalized
a value. [RFC 7644 section 3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14)
says: "When supported, SCIM ETags MUST be specified as an HTTP header".
[RFC 9110 section 9.3.4](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.4)
says that an origin server "MUST NOT send a validator field (Section 8.8), such
as an ETag or Last-Modified field, in a successful response to PUT unless the
request's representation data was saved without any transformation applied to
the content".

By default the provider follows the SCIM rule: every successful PUT response
carries `ETag`, and `Last-Modified` where the outcome has one. A host that
follows the HTTP rule registers the option:

```csharp
builder.Services.AddSingleton(
    new ScimPutValidatorOptions { Rule = ScimPutValidatorRule.Rfc9110UntransformedOnly });
```

The response to a transformed PUT then carries neither header; a PUT stored
byte for byte through `ScimRepresentationWriter.WritePutAsync` keeps them. In
both cases `meta.version` stays in the body.
[D-037](decisions/D-037-confirm-proven-repeats-of-conditional-writes.md) records
the decision.

## Private HTTP revalidation

The default resource response sends `Cache-Control: no-store`. A host can opt a
specific authenticated connection into private caching by assigning
`ScimProvisioningAccess.PrivateResponseCache` in its access resolver. Pass the
current trusted authorization and disclosure generation, an allowlist predicate
over schema IDs and canonical attribute paths, and any additional HTTP header
names that select a representation. The host must advance the generation when
independent object, credential-disclosure or upstream policy changes alter
what this connection may receive. A resolver that cannot supply that guarantee
should leave the property unset. Revalidation cannot erase an earlier copy
already held by the client.

For example, this policy approves the required resource identifiers and the
User login name for a connection whose authentication and grant generation the
resolver has verified. Default projections with other fields retain `no-store`.

```csharp
PrivateResponseCache = new ScimPrivateResponseCache(
    currentGrantGeneration,
    (schema, field) => schema == ScimIdentitySchemas.User.Id
        && field is "schemas" or "id" or "userName",
    "X-Organization")
```

A direct resource GET, HEAD or 304 whose entire projected document qualifies
sends `private, no-cache, no-transform`. Every reuse requires revalidation.
Authorization, source isolation and field selection run even when the request
supplies an entity tag. Approved complex fields also require approval of every
returned child. Protected schema fields, including returnable credentials,
remain ineligible. Cache keys vary on Accept, Accept-Encoding, Authorization,
Cookie and the additional configured headers. Writes, errors, collection
results and alias reads retain the default. A host-supplied Cache-Control
header before request dispatch also keeps the conservative behavior.

See [HTTP caching directives](https://www.rfc-editor.org/rfc/rfc9111.html#section-5.2.2)
and [304 response metadata](https://www.rfc-editor.org/rfc/rfc9110.html#section-15.4.5).

When a reverse proxy enables a shared cache, verify that it preserves client
conditions on this route. nginx with `proxy_cache` ordinarily removes
`If-None-Match` on upstream requests. The integration probe enables upstream
forwarding explicitly, then checks the sequence 200, 304 and 200 after a
host grant revision changes. All three are shared-cache misses. Verify each
conditional operation used by your own proxy route, including mutation
preconditions. See the [nginx proxy module](https://nginx.org/en/docs/http/ngx_http_proxy_module.html#proxy_set_header).

## Strong validators with independent disclosure policies

The BLE and DPP device MAC addresses and the BLE identity resolving key are unique within a tenant. The schemas publish `deviceMacAddress` of the BLE and DPP extensions and the BLE `irk` with `uniqueness: server`; the Ethernet MAB address keeps `uniqueness: none`, as RFC 9944 Table 5 defines it. The store claims each assigned value in the resource transaction, across every source and every collection based on the Device schema, and a value another Device of the tenant holds makes the write fail with HTTP 409 and `scimType` `uniqueness`. Addresses compare case-insensitively and per attribute, so a BLE address and an equal DPP address stay independent. Changing or deleting a Device releases its claims. The primary key of the SCIM unique-attribute table enforces each claim on every database engine. [RFC 9944 section 7.1.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-7.1.1) A uniqueness claim grants no right to control a physical device. For an identifier-dependent service, register a `ScimManufacturerTargetMapping<TContext>` as an `IScimResourceMapping<TContext>` (or as the handler of `AddScimSharedTransactionMapping`). Its resolver examines current rights and relevant cross-source assignments. Its effect receives a single verified binding, revision and authorization evidence for this exact device revision and mapping generation. Zero, ambiguous or mismatched bindings return 409 and roll back the source write. An explicitly agreed aggregation must produce one authorized decision with its own evidence. For an external target, stage a durable obligation in the transaction and have the receiver revalidate the historic binding against current authority before applying it.

The IRK is compared by its 16 key bytes. The built-in codec accepts 32 ASCII hex digits; a deployment with another agreed representation registers an `IScimManufacturerIrkCodec`. The store keeps the IRK in protected storage and claims a keyed tag of its bytes. The tag key is an operational index key of the tenant, wrapped by the host key ring that `AddScimProvider` registers; without that registration a write that assigns an IRK returns 503. The key of a tenant is committed before the first write that assigns an IRK, so concurrent first writers compare their IRKs under one key and the loser of an equal IRK receives 409. [RFC 9944 section 7.1.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-7.1.1)

An application that supplies `IScimDeviceCredentialDisclosure` or `IScimCustomFieldDisclosure` must identify the effective release policy in `GetRevision(scope)`. Supply a nonsecret, replica-consistent generation that covers every object and protected field in the actor's tenant/source scope. An immutable policy can use a fixed, versioned identifier. Advance the generation atomically with any change to the decisions it covers. Keep the revision and the decisions consistent for the entire operation, including cursor navigation and write preconditions. For example, a host can load both from one immutable authorization snapshot in request-scoped DI. Restoring an old database or policy must preserve these generation guarantees.

The HTTP validator combines this independent policy stamp with the authorized projection, representation media type, trusted service address and committed resource token. The same discriminator enters SQL filtering and sorting on `meta.version`, including for object-specific field grants. A detected policy change while preparing a response prevents a successful revalidation. Both the standard no-store policy and the opt-in private cache policy check current authorization first. A signed completion containing a redacted credential representation uses its own validator when an independently authorized direct read can contain the credential. Because the validator belongs to the representation, a conditional request carries the entity tag of the same representation: `If-Match` with the tag of another projection receives HTTP 412, and `If-None-Match` with it receives the representation instead of HTTP 304. [D-009](decisions/D-009-version-each-authorized-representation.md) records why the provider versions each authorized representation instead of each revision.

For historical completions, `IScimAsyncAuthority.ResolveAsync` authorizes the
specific operation and subject for the requesting principal. Its
`ScimAsyncGrant.DisclosureRevision` must cover every field in the stored
result, including permission to read a referenced manager's display name.
Change that revision when the effective disclosure policy changes. A
completed SET preserves its signed historical bytes. The result endpoint
rechecks the caller, grant and retention deadline before evaluating HTTP
preconditions. A withdrawn grant returns 404 even when the caller supplies
the previous ETag.

The worker selects completion fields using the intersection of the original
read grant, the asynchronous operation scope and the optional completion
feed scope. This also applies to optional subject identifiers. For membership
attributes, the provider intersects permitted target IDs before removing
unrequested fields from individual entries. Write authorization and the
client's original `If-Match` still use the provisioning context.

Protected results record the completion feed binding or its explicit
absence. If the feed, incarnation, receiver, issuer, audience or disclosure
revision changes, retrieval of the signed original is withheld and the
endpoint returns 404.

For a direct EF search, pass the representation discriminator in
`ScimIdentitySearchRequest.VersionVariant` when the caller uses representation
ETags. Each granted search snapshot then carries its selected `meta.version`.
An employee whose selected representation includes a manager display name has
a validator bound to that name. Equality and inequality filters on a complete
tag resolve each referenced candidate in the search transaction, including
for hosts that authorize managers individually. Sorting, range comparisons
and substring filters use the selected representation tag inside the database
before counting and paging. When the projection permits a manager display
name, supply `ManagerDisplayTargets` on the search grant for these operations.
An unavailable target grant results in HTTP 503. A trusted service base on
the scope supplies `meta.location` for standard and custom endpoints.
Direct callers that omit a discriminator retain the quoted local revision.

An alternate `IScimSearchConsistency` still has to reapply current independent disclosure permissions to stored snapshot bytes. A stamped validator can identify a changed representation only when the underlying view obeys that release contract. Protected attribute contents never enter the policy stamp. [RFC 9110 section 8.8.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-8.8.1) / [RFC 7643 section 3.1](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.1)

## Disabled operations on an active endpoint

Return the same connection-specific `ScimServiceCapabilities` in the
ServiceProviderConfig resolver that your host uses to describe the operation,
or set it once as `ScimChannelsBuilder.Capabilities` when no discovery
resolver is registered.
After authenticating and authorizing the requested resource, Doka.Scim matches
the discovery tenant, source and public service base to the operation grant.
This lets separate connections on a shared host advertise and enforce
different capabilities.

Every function of the descriptor is active unless the host passes an explicit
opt-out:

| Function | Opt-out | Effect |
|---|---|---|
| PATCH | `patch: false` | PATCH returns 501, also as a Bulk operation |
| Bulk | `bulkMaxOperations: 0` or `bulkMaxPayloadSize: 0` | `POST /Bulk` returns 501 |
| Filtering | `filter: false` | a request with `filter` returns 501 |
| Sorting | `sort: false` | a request with `sortBy` or `sortOrder` returns 501 |
| User password assignment | `changePassword: false` | a write that assigns `password` returns 501 |

Discovery publishes `supported: false` for a function that is switched off
and `supported: true` for every other function the connection can execute.

A full `MapScimProvider` mount reports `etag.supported: true` when it serves
resource types. Its item routes issue representation-specific validators and
evaluate conditional reads and writes. An empty mount reports false. Standalone
`MapScimDiscovery` reports true when resource item routes of this library are
mapped below the same route prefix, because those routes issue and evaluate
entity tags. Without such routes the document describes a resource service
the library cannot observe, and the descriptor's `etag` value, true unless the
host passes `etag: false`, is published. Entity tags of served resource routes
cannot be switched off. Discovery field grants govern access to the
description. Resource requests retain their own authorization and HTTP
preconditions. [RFC 7643 section 5](https://www.rfc-editor.org/rfc/rfc7643.html#section-5),
[RFC 7644 section 3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14).

An explicitly disabled PATCH, POST /Bulk, filter, sort or User password
assignment on an authorized resource returns a SCIM error with HTTP 501.
A missing object or authorization grant retains its own response. The
password restriction also applies to pathless PATCH assignments and the
User password inside Bulk operations. Set the descriptor's `Me` property to
false to explicitly disable a visible subject alias. SCIM defines no standard
ServiceProviderConfig member for this alias. Unbound subjects still follow
the host's identity-resolution policy.

Mount only the enabled resource types in `MapScimProvider`. The convenience
mapper includes SET delivery endpoints when an `IScimSetFeedAuthority` is
registered and security events are not switched off, and async result routes
when an `IScimAsyncAuthority` is registered. With a capability
descriptor and no binding-specific async mode, the full provider publishes
the configured host mode under the discovery field grants. It defaults to
`request`. A connection that
declares `asyncRequest: "none"` executes a supported request synchronously
even if another connection uses the worker. On a synchronous full provider,
an authorized discovery declaration of `request` or `long` is published as
`none`. Host diagnostic 4013 identifies the registration mismatch and the
remedy. Independently configured event delivery URIs retain their field
grants. Standalone discovery can describe implementations hosted elsewhere.
[RFC 9967 section 4](https://www.rfc-editor.org/rfc/rfc9967.html#section-4).
Unsupported pagination methods
retain the pagination-specific 400 response.

See [SCIM errors](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12),
[the subject alias](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11),
[ServiceProviderConfig](https://www.rfc-editor.org/rfc/rfc7643.html#section-5)
and [HTTP preferences](https://www.rfc-editor.org/rfc/rfc7240.html#section-2).

## Device and EndpointApp delegations

The SCIM client that creates a Device or EndpointApp is its creator within
the tenant and provisioning source. A host that
allows delegation registers `IScimDeviceGrantAuthority`. Its administrative
service calls `ScimDeviceAdministration<TContext>.ChangeAsync` with the
recipient, allowed methods and expected grant generation. For example, an
administrator can grant read access while the creator grants PATCH. Removing
the creator's grant leaves the administrator's read grant in force. Read,
PUT, PATCH and DELETE are separate rights: deleting a Device or EndpointApp
requires the creator identity or a delegation that includes
`ScimDeviceDelegatedOperations.Delete`.

By default, delegations persist through credential rotation and creator
retirement. Hosts that want automatic suspension on confirmed permanent
retirement register `IScimDeviceCreatorLifecycleAuthority` and deliver a
trusted decision to `ReconcileCreatorAsync`. Bind the decision to the tenant,
source, stable creator identity and its incarnation. Supply the previous and
new revision, an opaque evidence ID and the effective policy generation.
Replaying an accepted decision is idempotent. Correcting a retirement resumes
eligible creator-derived grants. Independent grants, manual pauses and
explicit revocations retain their own effect.

## Self-service and delegated profile access

Bind a self-service identity to its specific resource in the trusted
tenant and source. Apply the same object and field grants on the permanent
resource URL as on the alias. A directory client can have write access to
`active` while the user can update `displayName`. A separately authorized
delegate may have read access to that name. Return no subject binding for
a provisioning client that has no associated profile.

For direct PUT, PATCH and DELETE on an existing subject the provider resolves
the binding and operation grant again after admission and before calling the
store. When accepting a deferred change to an existing subject, it repeats
the same check before saving the operation. The worker checks the subject
again before execution, including the stable subject key even when the
resource ID is unchanged. Before returning the accepted operation's address
or a result completed during the HTTP wait window, the provider checks the
binding again. The create resolver may then identify the resource reserved
for this registration. A different subject key or target hides the address
and result with HTTP 404. Any change already committed by the worker
remains recorded. Return current permissions on each resolver call. A host whose
authorization changes require transactional serialization must coordinate
that policy with its store.
[RFC 7644 section 3.11](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11)
and [section 7.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.7).

For a malformed direct PUT or PATCH, the provider uses
`IScimSubjectRedirectStore` to check the live target and its method-specific
grant before including the permanent Location in the error. The EF store
supplies this check. A custom store without this verifier can still process
direct writes. Its early input errors omit the unverified address. The
original input error remains HTTP 400 when the bound target has been deleted
or the caller's object grant has been withdrawn. HTTP 429 and server errors
after the binding check carry the bound address without the store check. An
input error found before the operation, such as a PUT with `Content-Range`,
resolves the binding once more within an operation budget of its own.

## Permanent subject redirects

Set `ScimMeBinding.RedirectToResource` for a trusted, uniquely bound existing
subject. The active `IScimResourceService` must implement
`IScimSubjectRedirectStore` to verify the current object for the specific HTTP
method before returning its Location. The EF store implements this check.
For custom stores, check tenant, source, resource type, permanent ID and the
applicable object grant without applying the operation. The host rechecks its
subject and access bindings before releasing the redirect. Self-registration
through POST uses direct processing because a new subject has no existing
item URI that accepts a SCIM create.
[RFC 7644 section 3.11](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11).

The redirect answers GET, HEAD, PUT, PATCH and DELETE with HTTP 308 and an
empty body. Its Location is the permanent address of the bound resource
followed by the unchanged query string of the request. The address comes from
the configured service base and the verified binding, never from the request
host. `Cache-Control: no-store` keeps an intermediary from replaying one
subject's destination to another caller. A POST to a redirecting subject, and
a subject without a resource, receive HTTP 404 without a Location.

The redirect applies nothing. Resource, journal, mapping and delivery rows stay
as they were, and the client repeats the request with the same method, body
and preconditions at the Location. A `Prefer: respond-async` request is
redirected the same way: no operation is accepted, and the response carries
neither `Set-Txn` nor `Preference-Applied`.

With direct processing, an asynchronously accepted PUT, PATCH or DELETE of the
bound subject answers HTTP 202 with the permanent resource address as its
Location, an empty body, `Set-Txn` and `Preference-Applied`. An asynchronously
accepted POST of an unbound subject answers the same way with the address its
reserved identifier gives the created resource. The completion
event still reports the outcome; a later read of that address does not.

## PUT omission rules for a named client

A PUT replaces the resource: an optional read-write attribute the body leaves
out is removed. A client that manages only part of a resource would remove
what it never knew. For such a client, return a `ScimPutPolicy` in the
`ScimProvisioningScope` of its provisioning access:

```csharp
var policy = new ScimPutPolicy(
    userType,
    "hr-feed-v3",
    [
        new ScimPutRule(userSchema, "nickName"),
        new ScimPutRule(userSchema, "title", JsonSerializer.SerializeToElement("Staff")),
        new ScimPutRule(enterpriseSchema, "manager.value"),
    ]);

var scope = new ScimProvisioningScope(tenantId, sourceId, clientId, putPolicy: policy);
```

Each `ScimPutRule` names one attribute by schema URN and name, or one
sub-attribute of a single-valued complex attribute as `parent.child`. A rule
without a default keeps the stored value when the body omits the attribute. A
rule with a default stores that default instead. An omitted attribute with no
rule is removed, so the policy never turns a PUT into a PATCH.

The rules apply to the authenticated caller of the operation and to the
tenant, source and resource type of the scope that carries the policy. Decide
this from the authenticated caller. A header, a user agent or a missing
mapping does not show what a client manages. A policy compiled for another
resource type changes nothing.

A value in the body always takes precedence over a rule. This includes
`false`, `0` and an empty string. An explicit `null`, or `[]` for a
multi-valued attribute, clears the stored value and the rule does not restore
it. A default takes precedence over the stored value. One attribute accepts one
rule. A rule for a complex attribute and a rule for one of its sub-attributes
conflict.

The constructor throws `ArgumentException` for a rule that names a required,
read-only, immutable, write-only or unknown attribute, `schemas`, a
sub-attribute of a multi-valued attribute, or an attribute a second rule
already covers. It throws the same exception for a default its attribute would
not accept from a client, including a member the schema does not define. A
default is written like a value the client sends: it needs the caller's write
grant for that attribute and passes the validation of the complete
replacement. Without the grant the PUT fails with HTTP 403 and changes
nothing. A preservation rule needs no write grant because it changes nothing.

Compile the policy when the host starts and reuse the instance. Each
replacement reads the policy from the scope its authorization returned.
Replacing the rules changes no stored resource: the new rules take effect with
the next authorized PUT of each resource. An asynchronously accepted
replacement uses the rules in the scope of the `ScimAsyncGrant` that
authorizes its execution, like the access rights of that grant. Rules replaced
between acceptance and execution therefore apply in their new form.

Give every rule set its own `Generation`. When a committed replacement took at
least one value from a rule, the provider writes log event 1647 in category
`Doka.Scim.Provisioning` at Information level. The entry names the resource
type and ID, tenant, source, actor, the generation and the attributes the rules
supplied. It contains no attribute values. A replacement that supplied every
named attribute itself, cleared it explicitly or failed writes no entry.

## Check configured search bindings

Before starting the listener, pass each configured search client's trusted principal and the mounted resource catalog to
`await ScimSearchHosting.ValidateAsync(app.Services, principal, catalog, cancellationToken)`.
Use `InspectAsync` with the same arguments to obtain feature IDs, states, reasons and remedies for an operator interface.
Both calls resolve the binding through the host's actual search grants and applicable discovery capabilities.
Repeat the check when those settings change. A caller without an explicit search grant is checked with the whole inventory of its tenant and source. A caller whose provisioning access permits no search contributes no claims to check.

The check distinguishes collection and root executors, the native quota coordinator or an explicitly configured gateway,
device authorization revisions, and cursor state, authorization and protection. A granted host consistency implementation
can execute both collection and root searches. An index-only grant requires no cursor storage. When both pagination methods
are enabled and cursor storage is missing, inspection reports the cursor prerequisite separately and index search remains
available. Startup validation still rejects the missing prerequisite for the configured cursor method.
If a collection has no usable method, both its collection and root search report a missing prerequisite.
For an Entra binding the check also reads its current activation in the authorized source. The host's integration tests
establish database connectivity and the behavior of custom implementations. Request processing
checks current access and quota admission independently. See [RFC 7644 section 3.4.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2)
and [RFC 9865 section 4](https://www.rfc-editor.org/rfc/rfc9865.html#section-4).

## Trace and measure the store

Subscribe a .NET metrics listener to the meter `Doka.EntityFrameworkCore.Scim`.
Its `doka.scim.search.duration` histogram reports elapsed seconds per
relational search attempt, including authorization checks, query execution
and materialization. Failed and cancelled attempts are included.
The only tag, `scim.search.scope`, is either `collection` or `root`.
The counter `doka.scim.store.conflicts` counts store units rolled back because a
concurrent unit changed what they decided on; its tag `scim.conflict.kind` is
`serialization` or `stale_token`. The counter `doka.scim.store.repeats` counts
units the provider runs again after such a conflict; its tag `scim.unit` is
`mutation` or `observation`. A host retrying strategy repeats units itself, so
the provider then counts no repeats.

Subscribe a tracer to the activity sources `Doka.EntityFrameworkCore.Scim` and
`Doka.AspNetCore.Scim`, for example with `AddSource` of OpenTelemetry. The store
records each unit as `scim.store.unit`, tagged with `scim.resource_type` where a
resource type applies and with an error status when the unit fails, and each
search as `scim.store.search`. Work a request hands over continues that
request's trace: the provider stores the W3C trace context with delivery
messages, security event deliveries and accepted asynchronous operations, and
records `scim.delivery.deliver`, `scim.set.push` and `scim.async.execute` as its
children. A request continues its caller's trace when the host also traces
incoming and outgoing HTTP. Tags never carry tenants, sources, identifiers or
values. [W3C Trace Context](https://www.w3.org/TR/trace-context/)
