# Startup checks

This reference lists what the `Map...` entry points check before the host starts
and which error they raise. The [feature
matrix](features.md#startup-checks-with-feature-ids) lists the feature IDs of
the checks.

## Checks of MapScimProvider

When mounting the full provider, `MapScimProvider` checks the registration of
`IScimResourceService` and of the channels configured with `AddScimChannels`
before adding its endpoints. A missing registration raises a startup error
naming the service and its remedy.

This check inspects registrations without constructing a scoped store or opening
the application's database. Synchronous routes can start without SET delivery or
asynchronous result retrieval.

`MapScimProvider` also requires that the host called `AddScimProvider()`.
`AddScimProvider()` registers ASP.NET Core data protection with the services
that seal device credentials, write-only custom attributes, voucher transfers
and operational index keys. It registers the hosted workers for target delivery,
journal retention and expiring status overrides. It also registers asynchronous
execution and security event handling; see [Asynchronous requests and security
events](async-and-events.md).

A host without it would answer requests while no worker runs and writes of
sealed values fail, so the missing call is a startup error. [ASP.NET Core data
protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/introduction?view=aspnetcore-10.0)

Once an `IScimAsyncAuthority` is registered, the startup check of
`MapScimProvider` also covers `ScimAsyncOptions`, `IScimAsyncStore`,
`TimeProvider` and `IDataProtectionProvider`. Once an `IScimSetFeedAuthority` is
registered and security events are not switched off, it covers the SET stores
and the services `AddScimProvider()` registers for them.

`AddScimResourceStore<TContext>()` registers the durable stores. Result
retrieval needs these dependencies even when the current binding executes new
writes synchronously.

## Authentication scheme

The endpoints read the caller from `HttpContext.User` and challenge anonymous
callers through the host's scheme. `MapScimProvider` therefore requires the
authentication services and at least one registered scheme. When several schemes
are registered, it also requires a default challenge scheme.

Every entry point also runs that default challenge once against a synthetic
request while it maps. It refuses to start unless the challenge answers with
HTTP 401 and a `WWW-Authenticate` header. RFC 7644 section 2 requires the
provider to name its HTTP authentication schemes there. A scheme that redirects
to a login page, such as a cookie scheme, cannot do that. [RFC 7644 section
2](https://www.rfc-editor.org/rfc/rfc7644.html#section-2)

## Entry points for a single feature

The entry points that map a single feature run the same kind of check for the
services their own handlers resolve, and for nothing else. The startup error
names the entry point, the missing service and its remedy.

Every entry point first requires the host's authentication services, at least
one authentication scheme and, with several schemes, a default challenge scheme.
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
`IScimAsyncStore`, `TimeProvider` and `IDataProtectionProvider`.
`AddScimProvider()` registers `ScimAsyncOptions`. `MapScimAsyncResults`
additionally requires the channels for results that carry credentials.

Without the authority the result routes challenge an unauthenticated caller with
HTTP 401, answer an authenticated caller with HTTP 404, and writes execute
synchronously.

`MapScimSetDelivery` checks the feed binding and its stores once an
`IScimSetFeedAuthority` is registered and security events are not switched off,
and answers HTTP 404 otherwise.

The entry points that map a single feature do not require `AddScimProvider()`. A
host that composes them registers what it needs. Examples are
`AddScimDeliveryWorker()` and `AddScimJournalMaintenance()`, and data protection
for cursors and sealed values. Asynchronous requests and security events need
`AddScimProvider()` on every host, because it registers their workers.

Search executors, quota storage and cursor services depend on the grant the
channel and the host resolver return for a request;
`ScimSearchHosting.ValidateAsync` checks them for a binding, see [Search
bindings](#search-bindings).

## Option values

Every `Map...` entry point and `WithScimRequestTargetLimit()` check the
registered instances before adding endpoints. A value outside its range stops
the host instead of failing each request later. The error names the entry point,
the option, the value and the allowed range. [Configuration](configuration.md)
gives the range of each option.

`ScimAdmissionOptions` is not checked when the host registers its own
`IScimAdmissionCoordinator`, because the built-in coordinator and its options
are then unused. `ScimRequestBodyOptions.MaximumJsonDepth` and
`.MaximumPatchOperations` reject a value that is not positive when the instance
is created.

`ScimAsyncOptions` and `ScimSetTransportOptions` are checked when
`ScimProviderDiagnostics.Inspect` runs and when their workers start.
`MapScimProvider` checks both only while an `IScimAsyncAuthority` is registered,
and `ScimSetTransportOptions` also while an `IScimSetFeedAuthority` is
registered; `MapScimSetDelivery` checks `ScimSetTransportOptions` while an
`IScimSetFeedAuthority` is registered.

Without these contracts mapping succeeds with invalid options, and the host
fails when the workers start. An invalid value fails with an
`ArgumentOutOfRangeException` that names the option.

`ScimProviderDiagnostics.Inspect(app.Services)`, called after building the host,
checks both before the host starts and independently of the registered
contracts.

The delivery worker interval and `ScimSearchRateOptions` passed to
`AddScimSearchRate` are checked by the registration method that takes them. The
check reads the instances through a service scope and constructs none of the
store or resolver services.

Search options are part of the `ScimSearchGrant` the host resolver returns for a
request, so they cannot be checked at startup. A grant whose options are outside
their ranges makes the search answer HTTP 503 with a SCIM error that names no
option. The provider logs error event 4014 with the resource type.
`ScimSearchHosting.ValidateAsync` reports such a binding before requests arrive.

## Search bindings

`ScimSearchHosting.ValidateAsync` and `InspectAsync` check a configured search
client; [Authorize
searches](../guides/search-access.md#check-the-binding-at-startup) shows the
calls. Both calls resolve the binding through the host's actual search grants
and applicable discovery capabilities.

A caller without an explicit search grant is checked with the whole inventory of
its tenant and source. A caller whose provisioning access permits no search
contributes no claims to check.

The check distinguishes collection and root executors, the native quota
coordinator or an explicitly configured gateway, device authorization revisions,
and cursor state, authorization and protection. A granted host consistency
implementation can execute both collection and root searches.

An index-only grant requires no cursor storage. When both pagination methods are
enabled and cursor storage is missing, inspection reports the cursor
prerequisite separately and index search remains available. Startup validation
still rejects the missing prerequisite for the configured cursor method. If a
collection has no usable method, both its collection and root search report a
missing prerequisite.

For an Entra binding the check also reads its current activation in the
authorized source. The host's integration tests establish database connectivity
and the behavior of custom implementations.

Request processing checks current access and quota admission independently. See
[RFC 7644 section
3.4.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2) and [RFC 9865
section 4](https://www.rfc-editor.org/rfc/rfc9865.html#section-4).
