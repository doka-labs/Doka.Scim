# Troubleshooting

This page lists failures whose cause is the configuration, the environment or
the operation of the host. Errors in the data of one request, such as a
malformed filter or a wrong version, are answered to the client and are not
listed. States that a crash or an outage leaves behind are in
[Deployment and recovery](runbooks/deployment-and-recovery.md).

[Request limits](reference/request-limits.md) and
[Search bindings](reference/startup-checks.md#search-bindings)
describe the checks that a host can run itself.

## The host stops while SCIM is mapped

**Symptom.** Mapping the SCIM endpoints throws an `InvalidOperationException`.
Its message names a missing registration, for example `AddScimProvider()`,
`AddScimResourceStore<TContext>()` or `AddScimChannels`.

**Cause.** A mapped feature lacks a service that it needs. The exception
carries a `ScimFeatureDiagnostic` in its `Data`, with the feature, the reason
and the remedy.

**Fix.**

1. Add the registration that the message names, before the application is
   built.
2. Start the host again.

## The host stops with an invalid channel configuration

**Symptom.** The start fails with an `OptionsValidationException` for the
channel configuration.

**Cause.** A channel or a feed of `AddScimChannels` is invalid, for example a
feed that names an unknown channel. The exception lists every error found.

**Fix.**

1. Correct every error of the list. [Channels](reference/configuration.md#channels)
   describes the settings.
2. Start the host again.

## The host stops with an option out of range

**Symptom.** The start fails with an `ArgumentOutOfRangeException` that names an
option.

**Cause.** The value lies outside the range that the provider accepts.

**Fix.**

1. Look up the range in
   [Option values](reference/startup-checks.md#option-values).
2. Correct the value and start the host again.

## The EF Core model lacks the SCIM store

**Symptom.** The first use of the database context throws an
`InvalidOperationException` that asks for `UseScim()`, or that names disagreeing
prefixes or missing store services.

**Cause.** The database provider is configured without the SCIM adapter, or the
prefix differs between two places. A third cause is an internal EF service
provider of the host that lacks the store services.

**Fix.**

1. Call `UseScim()` inside the callback of the database provider, as
   [Configure a database adapter](guides/database-adapters.md) shows for each
   database.
2. Use one prefix for the whole context.
3. For an internal EF service provider of your own, make the registration that
   the message names.

## The compiled EF Core model does not match

**Symptom.** An `InvalidOperationException` states that the SCIM model belongs
to another prefix or database provider or misses a configured table. The message
can also name a model that was built for a different or unverified SQL Server
target.

**Cause.** The compiled model was generated before the package, the prefix, the
provider or the compatibility level changed.

**Fix.**

1. Generate the compiled model again with the current configuration, as
   [Use a compiled EF model](guides/database-adapters.md#use-a-compiled-ef-model)
   describes.
2. Check with [Generate the migration](guides/database-adapters.md#generate-the-migration)
   whether the change also needs a migration.

## The SQL Server compatibility level is unknown or differs

**Symptom.** An `InvalidOperationException` states that EF does not report which
SQL Server compatibility level it generates SQL for, or that the SCIM adapter
was configured for another level than EF uses.

**Cause.** The context uses an EF Core version the adapter does not support, or
a later `UseSqlServer` call changed the level.

**Fix.**

1. For an unknown level, use the EF Core version the adapter package depends on.
2. For a different level, pass the level EF shall use to `UseScimSqlServer`, as
   [Configure SQL Server](guides/database-adapters.md#configure-sql-server)
   describes.

## Every request answers that TLS is required

**Symptom.** Every SCIM request answers HTTP 403 with the detail
`This service requires a connection secured with TLS.`

The push and poll routes of security events answer HTTP 404 instead, unless
`UseScimTransportSecurity()` runs before them and answers HTTP 403.

**Cause.** The connection to the host is not secured with TLS 1.2 or 1.3. This
is usual behind a proxy that ends TLS.

**Fix.**

1. Without a proxy, serve the endpoints over HTTPS.
2. Behind a proxy, register an `IScimProxyTransportAuthority` that accepts only
   requests of the trusted proxy.
   [Host the provider behind a reverse proxy](guides/hosting-behind-a-proxy.md)
   describes the contract.

## The caller has no channel

**Symptom.** Requests of one client answer HTTP 403. The detail says that the
caller is not mapped to exactly one channel or that its channel serves another
kind of input. The log contains event 4040, 4041 or 4042.

**Cause.** The authenticated caller matches several channels (4040), no channel
(4041) or a channel of another kind (4042). An example is a REST channel on a
SCIM endpoint. When `AddScimChannels` adds no channel, every authenticated SCIM
or REST operation is refused with event 4041.

**Fix.**

1. Compare the claims of the caller with the channel configuration.
   `ScimProviderDiagnostics.Inspect` reports `channels` when none is configured.
2. Change the matches so that the caller fits exactly one channel of the right
   kind. [ScimChannel](reference/configuration.md#scimchannel) lists the
   settings.

## A resource type answers that its access is unavailable

**Symptom.** Requests for one resource type answer HTTP 503 with the detail
`The configured access to this resource type is unavailable.` The log contains
event 1603.

**Cause.** The access of the caller can read the resource type but not an
extension that the type requires.

**Fix.**

1. Read the resource type and the extension from the log event.
2. Grant read access to the extension wherever the type is readable.

## Searches answer that the operation is unavailable

**Symptom.** Searches answer HTTP 503 with the detail
`The configured search operation is unavailable.` The log contains event 4012,
4014 or 4015.

**Cause.** The search grant of the host does not fit the service. No pagination
method is common to both (4012), an option lies outside its range (4014), or the
default pagination method is disabled (4015).

**Fix.**

1. Read the cause from the log event.
2. Correct the search grant or the pagination settings of the service.
3. Run `ScimSearchHosting.ValidateAsync` for a principal of the client.
   [Search bindings](reference/startup-checks.md#search-bindings)
   describes what it covers.

## Searches answer that the rate policy is inconsistent

**Symptom.** Searches answer HTTP 503 with a detail that ends with
`rate policy is inconsistent.`

**Cause.** The replicas share one ledger but not one policy: this replica has
an older `PolicyRevision` than the ledger, or different limits under the same
revision.

**Fix.**

1. Give every replica the same limits.
2. Increase `PolicyRevision` with each change of the limits.
   [Set the budgets](guides/search-rate.md#set-the-budgets) describes both.

## Searches answer HTTP 429

**Symptom.** Searches answer HTTP 429 with the detail
`The search request rate limit is exhausted.`

**Cause.** The client or the installation used its search budget.

**Fix.**

1. Let the client wait before it searches again.
2. If the load is expected, raise the budget as
   [Set the budgets](guides/search-rate.md#set-the-budgets) describes.

## Requests answer that the capacity is occupied

**Symptom.** Requests answer HTTP 503 with the detail
`The configured SCIM operation capacity is occupied.`

**Cause.** As many operations run and wait as the admission options allow.

**Fix.**

1. With shared admission, first check for permits of an ended process:
   [Shared capacity stays occupied](runbooks/deployment-and-recovery.md#shared-capacity-stays-occupied).
2. Look for slow operations with
   [the traces and metrics of the store](reference/telemetry.md).
3. Raise the limits of
   [ScimAdmissionOptions](reference/configuration.md#scimadmissionoptions) only
   if the database can carry the load, and restart the host. The options are
   read once.

## Password writes answer that the capacity is occupied

**Symptom.** Writes that set a password answer HTTP 503 with the detail
`Credential processing capacity is currently occupied.`

**Cause.** More passwords arrive at once than the host derives. By default one
derivation runs and no other waits.

**Fix.**

1. Register a `ScimKdfCapacity` with more parallel derivations or a waiting
   queue. [Password verifiers](reference/password-verifiers.md)
   describes the memory that each derivation needs.
2. Restart the host.

## Writes answer that protection is unavailable

**Symptom.** Writes answer HTTP 503 with the detail
`Journal protection is unavailable.`,
`Conditional write evidence protection is unavailable.` or
`The operational index key of stored values is missing and must be restored.`

**Cause.** The host has no usable ASP.NET Core Data Protection, for example
because it uses the store without `AddScimProvider()`. The last detail means
that a row of `ScimIndexKeyEnvelopes` is gone while stored values depend on it.

**Fix.**

1. Register Data Protection and persist its keys where every replica reads them.
2. If the keys were lost, continue with
   [Data Protection keys are lost](runbooks/deployment-and-recovery.md#data-protection-keys-are-lost).
3. For a missing index key,
   [restore its row](guides/protect-stored-data.md#keep-the-operational-index-keys).

## A cursor fails on another replica

**Symptom.** A search with a cursor answers HTTP 400 `invalidCursor`, although
the cursor has just been issued.

**Cause.** The replicas do not share their Data Protection keys or use different
application names, so one cannot read the cursor of another.

**Fix.**

1. Persist the keys in one place that all replicas read.
2. Set the same application name on every replica.
3. Let the client start its walk again. Cursors of the old keys stay invalid.

## Requests answer that the text order differs

**Symptom.** Requests answer HTTP 503 with the detail
`The configured text order differs from the order of the stored sort keys.`

**Cause.** The order of case-exact strings was changed, but the stored sort keys
still have the previous order.

**Fix.**

1. Stop the hosts that use the previous setting.
2. Rebuild the keys as
   [Select the order of case-exact strings](guides/database-adapters.md#select-the-order-of-case-exact-strings)
   describes.

## Writes fail inside a host transaction

**Symptom.** A write answers HTTP 500, and the detail says that a SCIM write or
a Bulk request cannot run inside a host transaction.

**Cause.** Host code, for example a middleware, opened a transaction or left
unsaved changes on the context of the SCIM store.

**Fix.**

1. End the transaction or save the changes before the SCIM endpoint runs.
2. Move work that belongs to the write into a mapping, which runs in the
   transaction of the provider.

## Large requests fail below the SCIM limit

**Symptom.** The log contains event 4016 at the start, and the server rejects
request bodies that the SCIM options allow.

**Cause.** The body limit of the server is lower than the limit of the SCIM
options.

**Fix.**

1. Raise the body limit of the server, or lower the limit of
   [ScimRequestBodyOptions](reference/configuration.md#scimrequestbodyoptions).
2. Start the host again and check that event 4016 is absent.

## Asynchronous requests or events are never processed

**Symptom.** A worker does nothing. The log contains event 4020 once, with a
reason and a remedy, or event 4013 when discovery is read. The retention of
stored events logs no event while it is idle;
[Workers](reference/async-and-events.md#workers) lists what it needs.

**Cause.** The worker misses a contract of the host, or its option is disabled.
Event 4013 means that discovery announces asynchronous requests that the host
does not accept.

**Fix.**

1. Call `ScimProviderDiagnostics.Inspect(app.Services)` and read the entry of
   the feature.
2. Apply its remedy.
   [Asynchronous requests and security events](reference/async-and-events.md)
   lists the contracts of each worker.
3. Start the host again.

## An error answer names no subject location

**Symptom.** The log contains event 4021. An error answer to a request through
`/Me` or a subject alias has no `location` of the bound resource.

**Cause.** The check whether the caller may learn the location failed, for
example because the database was not reachable. The answer keeps its own error.

**Fix.**

1. Read the exception of the log event and restore the service it names.
2. Repeat the request.

## Access records are missing

**Symptom.** The log contains event 1600, and the audit store has no record of a
request, a push, a file operation or a local call.

**Cause.** The access consumer of the host threw an exception. The access kept
its own result.

**Fix.**

1. Take the correlation ID from the log event.
2. Correct the consumer. [Audit access to SCIM endpoints](guides/access-audit.md)
   describes what it receives.
