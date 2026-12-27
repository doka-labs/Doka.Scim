# Configuration

This reference lists the settings of the Doka.Scim packages. It covers every
option type (`*Options`), the service capabilities, the channel configuration
and the per-request access settings. It also covers the registration parameters
and the configuration keys of the samples. Each entry has its type, default,
allowed range, check and effect. Configuration objects that a host builds for
one feature, such as policies, grants and agreements, are listed at the end.
Each entry links the guide that describes its members. The guides linked per
section explain the behavior in context.

## How options are registered

The provider reads an option type as an instance the host registers in the
service collection, before or after `AddScimProvider()`; the last
registration applies:

```csharp
builder.Services.AddSingleton(new ScimBulkOptions { MaxOperations = 200 });
```

Without a registration the defaults below apply. "Checked at startup" means a
`Map...` entry point (or `WithScimRequestTargetLimit()`) stops the host with an
error naming the option, the value and the range. See [Option
values](startup-checks.md#option-values). Time limits checked at startup accept
at most 4294967294 milliseconds, the longest delay a .NET timer accepts. Option
types passed to a registration method or constructor are checked there.

## ScimAdmissionOptions

Namespace `Doka.Scim.Protocol.Admission`. Bounds how many logical operations run
at once per host, or per installation with `AddScimSharedAdmission<TContext>()`.
Checked at startup, except when the host registers its own
`IScimAdmissionCoordinator`. Guide: [Bulk operations and
admission](bulk-and-admission.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Capacity` | `int` | 32 | positive | Permits that may be occupied at once; a full host answers new work with HTTP 503. |
| `AllowWaiting` | `bool` | false | - | Lets a request wait for a permit instead of failing at once. |
| `QueueCapacity` | `int?` | null (equals `Capacity`) | positive or null | Maximum waiting callers. |
| `MaximumWait` | `TimeSpan` | 1 second | more than zero, timer limit | Longest wait before the controlled overload response. |
| `NewestFirst` | `bool` | false | - | Serves the most recent waiter first; a full queue rejects the newcomer. |

## ScimAsyncOptions

Namespace `Doka.Scim.Protocol.Async`. Asynchronous requests (RFC 9967). Takes
effect once an `IScimAsyncAuthority` is registered. Checked by
`ScimProviderDiagnostics.Inspect`, when the worker starts, and by the entry
points while an `IScimAsyncAuthority` is registered. Guides:
[Bulk and asynchronous requests](../architecture/bulk-and-async.md),
[Asynchronous requests and security events](async-and-events.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Enabled` | `bool` | true | - | False runs every new request synchronously and publishes `asyncRequest` as `none`; accepted operations still complete. |
| `Mode` | `ScimAsyncMode` | `Request` | `Request`, `LongRunning`, `None` | Host default response mode for bindings without an explicit `ScimServiceCapabilities.AsyncRequest`. |
| `LongThreshold` | `TimeSpan` | 5 seconds | zero or more | Waiting interval in long mode, measured from request reception. |
| `WaitWithoutPreference` | `TimeSpan` | zero | zero or more | Waiting interval for an asynchronous preference without a wait. |
| `MaximumWait` | `TimeSpan` | 30 seconds | more than zero | Longest requested synchronous wait after acceptance. |
| `SensitiveInputLifetime` | `TimeSpan` | 24 hours | more than zero | Lifetime of a separately protected sensitive request body. |
| `RetryLifetime` | `TimeSpan` | 24 hours | more than zero | Time from acceptance in which the worker repeats an attempt that failed with HTTP 500 or 503, or waits for the original reference catalog. Later parts of a Bulk request wait at most this long for a part without a grant. |
| `RetryDelay` | `TimeSpan` | 5 seconds | more than zero | Window for the wait after the first attempt without a result. Each further attempt doubles it; the wait is a random time between half of the window and the whole window. |
| `MaximumRetryDelay` | `TimeSpan` | 5 minutes | at least `RetryDelay` | Longest window for the wait between two attempts. |
| `ResultLifetime` | `TimeSpan` | 7 days | more than zero | Retention of completed results from their completion. |
| `HistoryLifetime` | `TimeSpan` | 90 days | more than zero | Retention of data-minimized terminal evidence. |
| `UseResourceLocation` | `bool` | false | - | Uses the permanent resource URI as the acceptance `Location` when allowed. |
| `ConcealPending` | `bool` | false | - | Answers a pending result with HTTP 404 instead of 202. |
| `ConcealRemoved` | `bool` | false | - | Answers a removed result with HTTP 404 instead of 410. |
| `IncludeSuccessBody` | `bool` | true | - | Includes the authorized resource in a successful completion event. |
| `WorkerInterval` | `TimeSpan` | 1 second | more than zero | Interval of the worker for pending work and retention. |

## ScimBulkOptions

Namespace `Doka.Scim.Protocol.Bulk`. Checked at startup. Guide:
[Bulk operations and admission](bulk-and-admission.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `MaxOperations` | `int` | 1000 | positive | Maximum declared operations of one Bulk request. |
| `MaxPayloadBytes` | `int` | 10485760 | positive | Maximum bytes at each content-coding stage of a Bulk request. |
| `ForceSerial` | `bool` | false | - | Dispatches operations serially even when isolation could be proven. |
| `ReserveSerialRequest` | `bool` | false | - | Holds one permit for the whole serial request. |
| `IncludeSuccessResponses` | `bool` | true | - | Includes successful resource representations in the BulkResponse. |

A binding's `ScimServiceCapabilities` can narrow both limits per caller.

## ScimDeliveryOptions

Namespace `Doka.EntityFrameworkCore.Scim`. Delivery policy of one target
recipient, passed to `AddScimTargetDelivery`, `AddScimDurableAccountProjection`,
`AddScimDeviceDeletePolicy`, `AddScimSharedDeviceDeletePolicy`,
`AddScimFdoOwner` or `EfScimDeliveryDispatcher`, and checked there. An
invalid policy throws `ArgumentOutOfRangeException`. Guide:
[Events and deliveries](../architecture/events-and-deliveries.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Attempts` | `int` | 5 | at least 1 | Started attempts for the same intent, including the first. |
| `Budget` | `TimeSpan` | 2 minutes | more than zero | Budget from the start of the first attempt. |
| `Lease` | `TimeSpan` | 30 seconds | more than zero | Lease of a claimed attempt; an expired lease leaves the outcome unknown. |
| `Backoff` | `TimeSpan` | 1 second | more than zero | Initial retry delay; exponential with bounded jitter. |
| `MaximumBackoff` | `TimeSpan` | 30 seconds | at least `Backoff` | Largest retry delay before a receiver's minimum. |
| `Parallelism` | `int` | 1 | at least 1 | Concurrently claimed operations in the target inventory. |
| `PayloadRetention` | `TimeSpan` | zero | zero or more | Additional retention of approved values after confirmed completion. |
| `HistoryRetention` | `TimeSpan` | 90 days | more than zero | Retention of completed evidence. |
| `PolicyRevision` | `string` | `"1"` | not blank | Version of the host's delivery and incident policy. |
| `AutomaticRecovery` | `bool` | true | - | Recovers access-sensitive blockers once the receiver proves its capabilities. |
| `AutomaticRepairMethod` | `ScimRepairMethod` | `Reconcile` | `Reconcile`, `Redeliver` | Preferred automatic repair when both are permitted. |
| `InitialNoticeDelay` | `TimeSpan` | zero | zero or more | Delay of the first incident notice. |
| `NotifyEachAffectedEffect` | `bool` | false | - | Issues a correlated notice per additional blocked effect of an incident. |
| `Escalation` | `TimeSpan` | 5 minutes | more than zero | Time from detection to the first high-priority notice. |
| `Reminder` | `TimeSpan` | 15 minutes | more than zero | Reminder cadence after the first escalation. |
| `ManualClearance` | `bool` | false | - | Requires a host acknowledgement before the all-clear notice. |
| `MaximumAge` | `TimeSpan?` | null | more than zero or null | Maximum age of ordinary work, counted from the creation of the message; retries and restarts do not extend it. Expiry requests reconciliation. |
| `RetiredPayloadRetention` | `TimeSpan` | zero | zero or more | Payload retention after a proven supersession or cancellation. |
| `RetiredHistoryRetention` | `TimeSpan` | 90 days | more than zero | Metadata retention after such a proof. |

## ScimDeliveryWorkerOptions

Namespace `Doka.AspNetCore.Scim.Delivery`. Registered by `AddScimProvider()`
and `AddScimDeliveryWorker()`. Guide:
[Asynchronous requests and security events](async-and-events.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Enabled` | `bool` | true | - | False stops dispatching in this process; writes still record their deliveries for another process. |

`AddScimDeliveryWorker(idleInterval)` takes the poll interval when no work is
due, 1 second by default and more than zero.

## ScimHelpOptions

Namespace `Doka.Scim.Protocol.Discovery`. Read when `MapScimDiscovery` or
`MapScimProvider` maps the routes. Guide:
[Generated help page](discovery.md#generated-help-page).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Enabled` | `bool` | true | - | False maps no help page and links none; a `documentation` reference of the host is still published. |

## ScimOperationBudgetOptions

Namespace `Doka.Scim.Protocol.Provisioning`. Checked at startup. Guide:
[Processing time](request-limits.md#processing-time).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Read` | `TimeSpan` | 30 seconds | more than zero, timer limit | Processing time of a read or search; exhaustion answers HTTP 503. |
| `Write` | `TimeSpan` | 30 seconds | more than zero, timer limit | Processing time of a write attempt including its mappings. |

## ScimPutValidatorOptions

Namespace `Doka.AspNetCore.Scim.Conditions`. Guide:
[Validators after a PUT](conditional-requests.md#validators-after-a-put).

| Property | Type | Default | Allowed range | Checked | Effect |
| --- | --- | --- | --- | --- | --- |
| `Rule` | `ScimPutValidatorRule` | `Rfc7644EntityTagHeader` | a defined value | on assignment | `Rfc7644EntityTagHeader` sends `ETag` after every successful PUT, as RFC 7644 section 3.14 requires; `Rfc9110UntransformedOnly` sends it only with proof that the stored representation equals the received bytes, as RFC 9110 section 9.3.4 requires. The two RFCs contradict each other here; see D-037. `Last-Modified` needs that proof under both values. |

## ScimRequestBodyOptions

Namespace `Doka.AspNetCore.Scim.Provisioning`. Guide:
[Request limits](request-limits.md).

| Property | Type | Default | Allowed range | Checked | Effect |
| --- | --- | --- | --- | --- | --- |
| `MaximumJsonDepth` | `int` | 64 | positive | on assignment | Simultaneously open JSON objects and arrays; deeper bodies receive HTTP 400. |
| `MaximumPatchOperations` | `int` | 100 | positive | on assignment | Operations of one PATCH, also inside Bulk. |
| `PatchPathLimits` | `ScimFilterLimits` | see [ScimFilterLimits](#scimfilterlimits) | not null | on assignment | Depth, condition and byte limits of each PATCH path. |
| `MaximumReceptionTime` | `TimeSpan` | 300 seconds | more than zero, timer limit | at startup | Time from the first body read through complete decoding. |

## ScimRequestTargetOptions

Namespace `Doka.AspNetCore.Scim.Hosting`. Checked at startup.

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `MaximumBytes` | `int` | 8000 | positive | Maximum raw request target including the query; a longer one receives HTTP 414. |

## ScimRestChannelOptions

Namespace `Doka.Scim.Protocol.Rest`. Passed to `MapScimRest` and checked by
its constructor. Guide: [REST channel](../guides/rest-channel.md).

| Member | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Prefix` | `string` | required | one path segment of letters, digits, `-`, `_` or `.` | Route prefix of `/{prefix}/users`, `/{prefix}/users/{key}`, `/{prefix}/groups` and `/{prefix}/groups/{key}`. |
| `Users` | `ScimRestResource?` | required argument | User base schema, or null | The user collection. |
| `Groups` | `ScimRestResource?` | required argument | Group base schema, or null; member keys need `Users` | The group collection. At least one of `Users` and `Groups` is set. |
| `IdempotencyRetention` | `TimeSpan` | 24 hours | more than zero | How long a write stays replayable under its idempotency key, counted from its first use. |
| `ProblemTypeBase` | `Uri` | the REST channel guide of the project | absolute URI | Base of the `type` of each problem with a `code`; the code follows it directly, so it ends with `/` or `#`. |

`ScimRestResource(map, keyField, keyAttribute, memberKeysField)` names the
record format, the key field of the record and the SCIM attribute the key
resolves through. For groups it also names the field with the member keys.

`ScimImportField(sourcePath, target, convert, convertBack)` maps one field
of the record format:

| Argument | Type | Default | Effect |
| --- | --- | --- | --- |
| `sourcePath` | `IEnumerable<string>` | required | Customer path as property names or zero-based list positions. A list request names the field by this path joined with `.`. |
| `target` | `ScimFilterPath` | required | SCIM attribute or sub-attribute the field writes. |
| `convert` | `Func<JsonElement, JsonElement>?` | null | Converts the customer value to the SCIM value on a write and in a list filter. |
| `convertBack` | `Func<JsonElement, JsonElement>?` | null | Converts the stored SCIM value back for a returned REST record. A field with `convert` and without `convertBack` is absent from returned records. |

List parameters of `/{prefix}/users` and `/{prefix}/groups`:

| Parameter | Effect |
| --- | --- |
| mapped field path | Equality on the field, as SCIM `eq`; several are joined with `and`. Needs the read grant on the attribute. |
| `modifiedSince` | Records with `meta.lastModified` after this date and time. |
| `sortBy` | Mapped single-valued field that is not complex; sorts by the stored SCIM value. |
| `sortOrder` | `ascending` or `descending`; needs `sortBy`. |
| `count` | Largest number of records on a page. |
| `cursor` | `nextCursor` of the previous page (RFC 9865). |

Any other parameter, a repeated parameter or an unfit value receives HTTP
400. Guide: [List records](../guides/rest-channel.md#list-records).

## ScimSearchOptions

Namespace `Doka.Scim.Protocol.Search`. Part of the `ScimSearchGrant` a host
access resolver returns for a request, so it cannot be checked at startup. A
value outside its range answers the search with HTTP 503 and logs event 4014.
`ScimSearchHosting.ValidateAsync` checks a configured binding before requests
arrive. Guides: [Search and
pagination](../architecture/search-and-pagination.md), [Search
bindings](startup-checks.md#search-bindings).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `DefaultMethod` | `ScimPaginationMethod?` | null | null, or a method the options allow | Method when the request names neither cursor nor startIndex. |
| `AllowCursor` | `bool` | true | not false together with `AllowOffset` | Cursor pagination. |
| `AllowPreviousCursor` | `bool` | true | - | Emits `previousCursor` on eligible pages. |
| `AllowOffset` | `bool` | true | not false together with `AllowCursor` | Index pagination. |
| `PageByteTarget` | `int?` | 10485760 | positive or null | Soft byte target of a serialized page; null disables it. |
| `AllowFilter` | `bool` | true | - | Accepts the `filter` parameter. |
| `AllowSort` | `bool` | true | - | Accepts `sortBy` and `sortOrder`. |
| `DefaultSortBy` | `string?` | null (resource id) | a valid attribute path | Default primary sort attribute. |
| `DefaultSortDescending` | `bool` | false | - | Default direction without a path or direction. |
| `FilterLimits` | `ScimFilterLimits` | see [ScimFilterLimits](#scimfilterlimits) | not null | Complexity budget of a filter. |
| `BodyPrecedenceFields` | `IReadOnlySet<string>` | empty | - | Fields eligible for a negotiated body override. |
| `DefaultPageSize` | `int` | 100 | positive | Page size when `count` is absent. |
| `MaximumMatchingResources` | `long?` | null | positive or null | Limit of the complete filtered result; a wider query receives `tooMany`. |
| `MaximumPageSize` | `int` | 1000 | at least `DefaultPageSize` | Largest accepted page. |
| `CursorLifetime` | `TimeSpan` | 15 minutes | more than zero, fits the UTC range (checked on assignment) | Lifetime of each new cursor. |
| `AllowIdenticalDuplicates` | `bool` | false | - | Accepts equal repeated URL parameters. |
| `MixedMethodPreference` | `ScimPaginationMethod?` | null | `Cursor`, `Offset` or null | Method when both are requested. |
| `RequireCursorTotal` | `bool` | false | - | Requires a total on cursor pages, also a qualified estimate. |

## ScimSearchRateOptions

Namespace `Doka.Scim.Protocol.Search`. Every search applies the search rate;
without a registration the defaults below apply. Pass a policy to
`AddScimSearchRate`, which checks it; an invalid policy throws
`InvalidOperationException`. Guide:
[Limit the rate of SCIM searches](../guides/search-rate.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Installation` | `string` | `"default"` | not blank | Logical installation sharing the coordination store. |
| `PolicyRevision` | `long` | 1 | positive | Generation of the temporal policy; increase it on every change. |
| `Instance` | `string?` | null | required for instance budgets, instance queues and emergency | Durable identity of this host. |
| `InstanceBudgets` | `bool` | false | - | Independent budgets per instance. |
| `InstanceQueue` | `bool` | false | - | Waiting positions per instance. |
| `Acquisition` | `ScimSearchRateAcquisition` | `Atomic` | `Atomic`, `ClientFirst`, `InstallationFirst`, `InstallationOnly`, `ClientOnly` | Which budgets apply and in which order. |
| `Client` | `ScimSearchRateBudget` | 10, 5 per second | see [ScimSearchRateBudget](#scimsearchratebudget) | Budget per client, shared across channels, directions and types. |
| `Aggregate` | `ScimSearchRateBudget` | 100, 50 per second | see below | Budget of the installation. |
| `AllowWaiting` | `bool` | false | - | Queues a request on proven exhaustion. |
| `QueueCapacity` | `int` | 50 | positive | Waiting requests per queue domain. |
| `MaximumWait` | `TimeSpan` | 1 second | more than zero, timer limit | Longest wait after the first queue entry. |
| `NewestFirst` | `bool` | false | - | Serves the most recent waiter first. |
| `MaximumWeight` | `int` | 1 | positive, 1 without `Weight`, within the capacity of each required budget | Largest cost the weight policy emits. |
| `Weight` | `Func<...>?` | null (cost 1) | - | Cost of a request before protected work. |
| `GatewayAdmission` | `Func<...>?` | null | - | External admission that attests prior trusted admission. |
| `Emergency` | `ScimSearchRateEmergency?` | null | needs `Instance` | Failover for a proven coordination outage. |
| `CorrectBeforeExecution` | `Func<...>?` | null | - | Authorizes refunding a debit after a proven provider failure. |
| `CanComparePassword` | `Func<ScimProvisioningScope, bool>?` | null | - | Grants `User.password` equality comparisons. No store delivers them yet; a granted comparison is charged and answered with HTTP 400 `invalidFilter`. |
| `CandidateClient` | `ScimSearchRateBudget` | 100, 10 per minute | see below | Password candidate budget per client. |
| `CandidateAggregate` | `ScimSearchRateBudget` | 100, 100 per minute | see below | Password candidate budget of the installation. |
| `CandidateOrder` | `ScimPasswordBudgetOrder` | `Atomic` | `Atomic`, `SearchFirst`, `CandidatesFirst` | Order across search and candidate budgets; a gateway needs `SearchFirst`. |

## ScimSetTransportOptions

Namespace `Doka.Scim.Protocol.Events`. Security Event Tokens. Checked by
`ScimProviderDiagnostics.Inspect`, when the workers start, by
`MapScimProvider` while an `IScimAsyncAuthority` or `IScimSetFeedAuthority`
is registered, and by `MapScimSetDelivery` while an `IScimSetFeedAuthority`
is registered. Guide: [Publish Security Event Tokens](../guides/set-push.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Enabled` | `bool` | true | - | False switches publication, reception, polling, push and recovery off; retention still runs. |
| `MaximumBytes` | `int` | 10485760 | positive | Maximum compact SET or poll document. |
| `MaximumItems` | `int` | 100 | positive, below `int.MaxValue` | Items of a poll that names `maxEvents`. A poll without it is limited by `MaximumBytes` only. |
| `PollTimeout` | `TimeSpan` | 30 seconds | zero or more | Longest long poll. |
| `ReceiverHold` | `TimeSpan` | zero | zero or more; positive needs `ReceiverHoldPolicy` | How long a [received original](../guides/set-push.md#read-a-stored-original-or-its-evidence) stays after its processing proved that it is no longer needed. |
| `ReceiverHoldPolicy` | `string?` | null | required when `ReceiverHold` is positive | Names the investigation or recovery policy. |
| `HistoryLifetime` | `TimeSpan` | 90 days | more than zero | Retention of terminal diagnostics. |
| `RecoveryWindow` | `TimeSpan` | 7 days | zero or more | Recovery time after the first valid acknowledgment. |

### ScimPushPolicy

Namespace `Doka.Scim.Protocol.Events`. `ScimSetFeedGrant.PushPolicy` binds it to
a feed. Its constructor takes the stable identities of the installation and the
receiver group, and the revision of the shared limits. Every host of an
installation needs the same values. Guide: [Publish
directly](../guides/set-push.md#publish-directly).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `ReceiverLimit` | `int` | 4 | positive | Simultaneous attempts to the receiver group. |
| `InstallationLimit` | `int` | 32 | positive | Simultaneous attempts of the installation. |
| `AttemptTimeout` | `TimeSpan` | 30 seconds | more than zero, timer limit | Longest attempt, including the check of the answer. |
| `InitialWindow` | `TimeSpan` | 2 seconds | more than zero | Retry window after the first failure. |
| `MaximumWindow` | `TimeSpan` | 5 minutes | at least `InitialWindow` | Longest retry window. |
| `GrowthFactor` | `decimal` | 2 | more than 1 | Growth of the window with each failure. |
| `JitterMinimum`, `JitterMaximum` | `decimal` | 0.5, 1 | more than 0 up to 1, ascending | Part of the window that is drawn as the delay. |
| `HonorRetryAfter` | `bool` | true | - | Waits at least as long as the receiver asks. |
| `MaximumAttempts` | `int?` | null | positive or null | Attempts before the delivery stops. |
| `RetryBudget` | `TimeSpan?` | null | more than zero or null | Time since the first attempt before the delivery stops. |
| `ReplayUnknownOutcome` | `bool` | false | - | Repeats after an unknown outcome; the receiver must ignore duplicates. |
| `SerializeFeed` | `bool` | false | - | Sends an event only after every earlier event of the feed is acknowledged. |
| `PreviousInstallations`, `PreviousReceiverGroups` | `IReadOnlyList<string>` | empty | - | Earlier identities whose running attempts still count. |

### ScimSetEventPolicy

Namespace `Doka.Scim.Protocol.Async`. The policy states which Security Event
Tokens a feed accepts and which subject identifiers it sends. A token that
breaks the policy is refused as a whole. Guide: [Publish Security Event
Tokens](../guides/set-push.md).

| Property | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `MaximumPatchOperations` | `int` | 100 | positive | Operations in one Full PATCH event. |
| `PatchPathLimits` | `ScimFilterLimits` | [defaults](#scimfilterlimits) | not null | Limits of each path in a Full PATCH or Notice event. |
| `AdditionalNoticeNames` | `ImmutableArray<string>` | empty | ASCII letters, digits, `_`, `-` and `$`, with at least one letter or digit | Further attribute names agreed for Notice events; compared exactly. |
| `Clock` | `TimeProvider` | system clock | - | Clock that checks `exp` and `nbf`. |
| `ClockSkew` | `TimeSpan` | 5 minutes | zero or more; a negative value refuses every token | Tolerated clock difference for `exp` and `nbf`. |
| `RequiresTransaction` | `bool` | false | - | Requires `txn` on every event. An `asyncresp` event always needs it. |
| `AllowsSubjectIdentifier` | `Func<string, JsonElement, bool>?` | null | - | Confirms that a further subject identifier is unique on the server or globally. |
| `SelectOutboundIdentifiers` | `Func<string, JsonObject?>?` | null | - | Returns the further identifiers the receiver may read. Without it, a subject carries only `format` and `uri`. |
| `SingleAudienceIssuer` | `bool` | false | - | Accepts tokens without `aud` from an issuer that serves only this receiver. |
| `ForbidExpiration` | `bool` | false | - | Refuses tokens with `exp`, for a deployment whose ID token check could accept a SET. |
| `PermitsEvent` | `Func<string, bool>` | permits all | - | Decides which known event URIs the feed may carry. |
| `CanIgnoreSupplement` | `Func<string, JsonElement, bool>?` | null | - | Lets the feed ignore a named unknown event URI beside a valid known event. Without it, a token with an unknown URI is refused. |

## Value types used by the options

### ScimFilterLimits

Namespace `Doka.Scim.Protocol.Filters`. `ScimFilterLimits(maximumDepth: 32,
maximumConditions: 100, maximumUtf8Bytes: 65536)`: open groups or value
paths, atomic conditions and decoded UTF-8 bytes of one filter or PATCH path.
Each value must be positive; the constructor checks it.

### ScimSearchRateBudget

Namespace `Doka.Scim.Protocol.Search`.
`ScimSearchRateBudget(Capacity, Replenishment, Period)`: a budget with its
capacity and the tokens replenished per period. `Algorithm` selects
`TokenBucket` (default), `DiscreteTokenBucket`, `FixedWindow` or
`SlidingWindow`; window algorithms grant `Capacity` per `Period`.
`InitialCredit` (null, full) sets the first credit of a new token bucket and
`Segments` (4) the segments of a sliding window. `AddScimSearchRate` checks each
budget. Capacity, replenishment and period must be positive. The initial credit
applies only to token buckets and lies between zero and the capacity. A sliding
window has at most 10000 segments, which divide the period evenly.

## Service capabilities

`ScimServiceCapabilities` (namespace `Doka.Scim.Protocol.Discovery`) describes
what a caller's service context executes and what `/ServiceProviderConfig`
publishes. Set it as `ScimChannelsBuilder.Capabilities` or return it from a
discovery resolver. An omitted argument never switches a function off. The
constructor checks its arguments. Guide: [Functions switched off for a
caller](discovery.md#functions-switched-off-for-a-caller).

| Parameter | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `authenticationSchemes` | `IEnumerable<ScimAuthenticationScheme>` | required | not empty, complete | Published authentication schemes. |
| `patch` | `bool` | true | - | False switches PATCH off. |
| `filter` | `bool` | true | - | False switches explicit filters off. |
| `sort` | `bool` | true | - | False switches explicit sorting off. |
| `changePassword` | `bool` | true | - | False switches User password assignment off. |
| `etag` | `bool` | true | - | False when the described separate service issues no entity tags; served resource routes keep theirs. |
| `maxPageSize` | `int` | 1000 | positive | Service-level upper bound of a search page. |
| `bulkMaxOperations` | `int?` | null (host or product limit 1000) | zero or positive; zero not beside a positive other limit | Zero switches Bulk off. |
| `bulkMaxPayloadSize` | `int?` | null (host or product limit 10485760) | zero or positive; zero not beside a positive other limit | Zero switches Bulk off. |
| `pagination` | `ScimPaginationCapabilities?` | null (derived from the search grants) | consistent with `maxPageSize` | Pagination support and published details. |
| `asyncRequest` | `string?` | null (host default) | `none`, `request`, `long`, case-insensitive | Asynchronous mode of this binding. |
| `eventUris` | `IEnumerable<string>?` | none | valid event URIs | Security events this binding delivers. |
| `documentation` | `Uri?` | null (the generated help page) | `http` or `https`, relative to the service root | Published `documentationUri`; replaces the link to the generated help page. |

The init property `Me` (default true) set to false switches the `/Me` alias
off for the context; such a request receives HTTP 501.

`ScimAuthenticationScheme(Type, Name, Description, Specification, Documentation,
Primary)` publishes one scheme; `Specification` and `Documentation` become
`specUri` and `documentationUri`. `ScimPaginationCapabilities(Cursor, Index,
DefaultPaginationMethod, DefaultPageSize, MaxPageSize, CursorTimeoutSeconds)`
publishes the RFC 9865 pagination details; a null detail is omitted.

## Channels

`AddScimChannels(catalog, configure)` (namespace `Doka.Scim.Protocol.Channels`)
registers the channels. Every SCIM, REST and file operation runs as exactly one
channel. The host start fails with an `OptionsValidationException` in these
cases. Names and values: an unknown resource type or field path, a duplicate
channel id, a blank `TenantId`, or an undefined value of `Kind`, `Operations` or
`CompatibilityProfile`. Grants: a write grant on a `readOnly` attribute, or a
grant per type value on an attribute without a `type` sub-attribute. Channels:
an identical caller match of two channels, or a channel without operations. A
channel with `Create` also fails when its write grants cover the required
attributes of none of its resource types. Fields: a field several channels write
without a rank for each. Feeds: a SET feed bound to an unknown channel or to two
channels of one tenant.

A host whose `AddScimChannels` calls add no channel starts, but no caller maps
to a channel and a file run fails before its first record.
`ScimProviderDiagnostics.Inspect` reports the missing or empty registration
under `channels`. An `IScimChannelResolver` only selects a configured channel.
The `ScimChannel` constructor rejects a blank `Id` with an `ArgumentException`.

Guides:
[D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md),
[D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md),
[D-056](../decisions/D-056-version-each-resource-per-channel.md).

### ScimChannelsBuilder

| Member | Type | Default | Effect |
| --- | --- | --- | --- |
| `ServiceBase` | `Uri?` | null | Public HTTPS base address of the mounted endpoints. Without it and without a host resolver, operations have no address and discovery has no view. |
| `Capabilities` | `ScimServiceCapabilities?` | null | Descriptor discovery publishes when no host discovery resolver supplies one. |
| `Add(channel)` | method | - | Adds one channel. |
| `AddFeed(feedId, channelId)` | method | - | Binds a SET feed to the channel whose fields it may carry. |

### ScimChannel

| Member | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `Id` | `string` | required | not blank, unique | Channel id; also the actor of an operation without a host resolver. |
| `Kind` | `ScimChannelKind` | required | `Scim`, `Rest`, `File` | Transport the channel serves; a request of another kind receives HTTP 403. |
| `Operations` | `ScimChannelOperations` | required | not `None`; flags `Read`, `Create`, `Replace`, `Patch`, `Delete`, `Bulk` | Allowed operations; another operation receives HTTP 403. |
| `CallerMatches` | `ImmutableArray<ScimChannelCallerMatch>` | required | unique across channels | Maps a caller to the channel. |
| `Grants` | `ImmutableArray<ScimChannelResourceGrant>` | required | known types and paths | Field grants per resource type. |
| `TenantId` | `string?` | null (default tenant) | null or not blank | Inventory the channel works on. |
| `RequireIfMatch` | `bool` | false | - | Requires `If-Match` on PUT, PATCH and DELETE; a missing one receives HTTP 428. |
| `RejectUnknownMembers` | `bool` | false | - | Rejects members no schema defines instead of ignoring them. |
| `CompatibilityProfile` | `ScimCompatibilityProfile` | `Default` | `Default`, `Entra`, `Okta` | Client profile; see [Activate the Entra profile of a connection](../guides/entra-profile.md). |
| `AcceptBasicAuthentication` | `bool` | false | only with the `Okta` profile | Accepts HTTP Basic from the channel's callers. |

`ScimChannelCallerMatch.ByIssuer(issuer, claimType, claimValue)` matches a claim
from the named token issuer;
`ScimChannelCallerMatch.ByScheme(authenticationScheme, claimType, claimValue)`
matches a claim of a caller authenticated by the named scheme. An
`IScimChannelResolver` maps a caller when no match applies.

`ScimChannelResourceGrant(resourceType, read, write, ranks)` grants the field
paths a channel may read and write on one resource type, such as
`name.givenName` or `emails[type eq "work"]`. `ranks` maps a written field to
its rank. A higher rank always overwrites. A lower rank writes only an empty
field or one written by an equal or lower rank.

### File channels

`ScimFileChannel(channelId, users, removal, groups, maximumRemovalShare,
safeguardMinimum, maximumFieldRemovalShare, fieldSafeguardMinimum)` (namespace
`Doka.Scim.Protocol.Importing`) defines a file channel run; the constructor
checks it. Guide:
[Feed users and groups from CSV or JSON files](../guides/file-channel.md).

| Parameter | Type | Default | Allowed range | Effect |
| --- | --- | --- | --- | --- |
| `channelId` | `string` | required | a configured `File` channel | Channel the records run as. |
| `users` | `ScimFileResource` | required | User base schema | User record format and key. |
| `removal` | `ScimSourceRemoval` | required | `Deactivate`, `Delete` | What a complete run of a main source does with an unlisted User. |
| `groups` | `ScimFileResource?` | null | Group base schema | Group record format, key and member keys. |
| `maximumRemovalShare` | `double?` | 0.2 | more than 0 and at most 1, or null | Share of a kind a complete run may remove or clear; null disables the safeguard. |
| `safeguardMinimum` | `int` | 100 | zero or more | Size of a kind from which the share applies. |
| `maximumFieldRemovalShare` | `double` | 0.2 | more than 0 and less than 1 | Share of the values of one field a complete run of an extra source may clear. |
| `fieldSafeguardMinimum` | `int` | 100 | zero or more | Number of resources with a value of the field from which that share applies. |

`ScimFileRunHost.FieldRemovalRelease` allows the field removals of one blocked
plan ([Clear a field for many
resources](../guides/file-channel.md#clear-a-field-for-many-resources)).

`ScimFileResource(map, keyField, keyAttribute, memberKeysField)` names the
record format, the key field, the SCIM attribute the key resolves through
(`externalId` by default) and, for groups, the member keys.

## Per-request access settings

A host `IScimProvisioningAccessResolver` returns a `ScimProvisioningAccess`
per operation. Besides the scope and the grants, it can set:

| Property | Type | Default | Effect |
| --- | --- | --- | --- |
| `RequireIfMatch` | `bool` | false | Requires `If-Match` for this operation, as `ScimChannel.RequireIfMatch` does for a channel. |
| `RejectUnknownMembers` | `bool` | false | Rejects undefined members for this operation. |
| `PreferNoContentForPatch` | `bool` | false | Answers a successful PATCH with HTTP 204 when the projection permits it. |
| `LogicalWrite` | `ScimLogicalWriteIdentity?` | null | Retry identity that lets a proven repeat of a conditional write return its original success; see [Repeats of a conditional write](conditional-requests.md#repeats-of-a-conditional-write). |
| `StrictWritePreconditions` | `bool` | false | Answers HTTP 412 even when the evidence proves the same write. |
| `RepresentationLastModified` | `Func<...>?` | null | Trusted modification time for date preconditions and for `Last-Modified`, which a PUT response does not carry. |
| `PrivateResponseCache` | `ScimPrivateResponseCache?` | null | Field agreement for private revalidation; see [Allow private caching of resource responses](../guides/private-caching.md). |
| `ProtectedWriteCommitment` | `Func<...>?` | null | Keyed commitment for comparisons involving protected data; see [Protected values](conditional-requests.md#protected-values). |
| `AllowDirectBulkCredentials` | `bool` | false | Lets synchronous Bulk return native credentials directly to this recipient. |

The scope of the access can disclose a denial. A
`ScimProvisioningScope` with `discloseObjectDenial: true` answers a read of a
known resource with HTTP 403 when only its specific grant is missing. The default
is false: the caller receives HTTP 404, as for a resource that does not exist.
Set it only for callers that may learn which resources exist in their inventory.

## Registration parameters

| Call | Parameter | Default | Effect |
| --- | --- | --- | --- |
| `MapScimProvider` | `resourceTypes` | `ScimResourceCatalog.Standard` | Mounted resource collections. |
| `MapScimProvider` | `maxBodyBytes` | 10485760 | Body limit outside Bulk and SET; a larger body receives HTTP 413. |
| `MapScimProvider`, `MapScimDiscovery` | `allowAnonymousSchemas`, `allowAnonymousResourceTypes` | false | Serve `/Schemas` and `/ResourceTypes` to anonymous callers. |
| `MapScimSchemas` | `allowAnonymous` | false | Same for a separately mapped `/Schemas`. |
| `UseScimKestrelHosting` | `configure` | none | Overrides Kestrel's native limits; `ScimKestrelLimits` reports the effective values. |
| `AddScimResourceStore<TContext>` | `tablePrefix` | from the adapter | Prefix of every SCIM table. |
| Adapters `UseScimMySql`, `UseScimPostgreSql`, `UseScimSqlite`, `UseScimSqlServer` | `tablePrefix`, server version or compatibility level | MariaDB 12.3, PostgreSQL 18, SQL Server level 150 | See [Configure a database adapter](../guides/database-adapters.md). MariaDB, MySQL, PostgreSQL and SQLite refuse a server older than the configured or supported one; see [Match the connected server](../guides/database-adapters.md#match-the-connected-server). |
| `UseScimTextOrder` on the context options | `order` | `ScimTextOrder.CodePoint` | Order of `caseExact: true` strings and references in sorting and `gt`, `ge`, `lt`, `le`: `CodePoint` (`A B C a b`) or `UnicodeCollation` (UTS #10, `a A b B C`). See [Select the order of case-exact strings](../guides/database-adapters.md#select-the-order-of-case-exact-strings). |

The account projection takes a `ScimAccountPolicy` (namespace
`Doka.Scim.Protocol.Accounts`) with the home tenant, target, generation, leading
source and group rights. Settings of links and rights are `LinkedTenants`,
`LeadingTenant` (null), `Takeover`, `WithdrawnRights` (`Withdraw`), `Retention`
(null) and `AutomaticallyRelink` (false). Settings of the status are
`NewAccountActive` (false), `ExistingAccountActive` (null),
`RemovedActiveStatus` (null) and `LostLeaderStatus` (false). Settings of pauses
are `PauseWhenInactive` (true), `RetainPauseWhenMissing` (true) and
`IncludeWhenMissing` (true). Settings of the end of a link are
`DeleteOwnedAccountOnLastSource` (false), `TransferWithdrawnRightsOnDetach`
(false), `DetachMarker`, `DeletionMarker` and `ReleaseDeletionOriginToTarget`
(false). Host callbacks are `HandoverStatus`, `AggregateStatus` and
`AggregateRights`. `DeleteOwnedAccountOnLastSource` and
`TransferWithdrawnRightsOnDetach` need a host that implements
`IScimAccountOwnershipHost<TContext>`; the host start fails without it. A
durable projection leaves both to its receiver. The guide [Link users of
separate tenants to an application account](../guides/account-links.md) and
[Accounts, imports and file
channels](../architecture/accounts-and-file-channels.md#account-status) describe
them.

## Feature configuration objects

These objects configure one feature. The linked guide describes their
members, defaults and checks.

| Type | Namespace | Purpose | Guide |
| --- | --- | --- | --- |
| `ScimSearchGrant` | `Doka.Scim.Protocol.Search` | Search inventory, policy revision, `ScimSearchOptions`, field profiles, `Consistency` and `CursorEstimator` of a caller. | [Authorized inventory](search.md#authorized-inventory) |
| `ScimSearchRateEmergency` | `Doka.Scim.Protocol.Search` | Instance budgets and recovery proof for a shared-store outage of the search rate. | [Limit the rate of SCIM searches](../guides/search-rate.md) |
| `ScimPrivateResponseCache` | `Doka.Scim.Protocol.Conditions` | Field agreement for private revalidation of read responses. | [Allow private caching of resource responses](../guides/private-caching.md) |
| `ScimLogicalWriteIdentity` | `Doka.Scim.Protocol.Provisioning` | Operation, client incarnation and authorization revision of a logical write. | [Identity of a logical write](conditional-requests.md#identity-of-a-logical-write) |
| `ScimProvisioningScope` | `Doka.Scim.Protocol.Provisioning` | Tenant, source, actor and policies of one operation. | [Apply SCIM operations without the HTTP provider](../guides/without-http-provider.md) |
| `ScimPutRule` | `Doka.Scim.Protocol.Resources` | Omission rule for a named optional attribute on PUT of one client. | [Keep values a client omits from a PUT](../guides/put-rules.md) |
| `ScimDuplicateAgreement` | `Doka.Scim.Protocol.Provisioning` | Choice among duplicate JSON members for one client, method and route. | [Duplicate JSON members](../guides/json-duplicate-agreements.md) |
| `ScimMemberAgreement` | `Doka.Scim.Protocol.Provisioning` | Mapping of members outside the schema for one client and resource type. | [Client member agreements](../guides/client-member-agreements.md) |
| `ScimAccountPolicy`, `ScimGroupRight`, `ScimAccountTakeover`, `ScimAccountInventory` | `Doka.Scim.Protocol.Accounts` | Account projection: tenants, leading source, group rights and takeover. | [Link users of separate tenants to an application account](../guides/account-links.md) |
| `ScimImportMap`, `ScimImportField`, `ScimFileResource` | `Doka.Scim.Protocol.Importing` | Record formats of the file and REST channels. | [Feed users and groups from CSV or JSON files](../guides/file-channel.md) |
| `ScimJournalPolicy` | `Doka.EntityFrameworkCore.Scim` | Audit reads, captured values and retention of the change journal. | [Resource change history](change-journal.md) |
| `ScimDeliveryProfile` | `Doka.EntityFrameworkCore.Scim` | Fields a target recipient receives and its mapping generation. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `ScimPasswordProfile` | `Doka.EntityFrameworkCore.Scim` | Argon2id parameters of new verifiers and accepted historical profiles. | [Password verifiers](password-verifiers.md) |
| `ScimDeviceDeleteTarget` | `Doka.EntityFrameworkCore.Scim` | Service mapping of a Device deletion policy. | [Decide network access when a Device is deleted](../guides/device-deletion.md) |
| `ScimFdoOwnerRoute` | `Doka.EntityFrameworkCore.Scim` | Assignment of an FDO owner to a source inventory. `TransferLifetime` limits the use of an unconfirmed voucher copy to 24 hours by default. `CompletedRetention` keeps the row of an ended transfer without the voucher for 90 days. | [Route FDO vouchers](../guides/endpoint-services.md#route-fdo-vouchers-from-custom-device-collections) |
| `ScimEndpointCertificate` | `Doka.EntityFrameworkCore.Scim` | Anchors, peer name, revocation and name matching of a certificate enrollment. | [Admit EndpointApps at control and telemetry services](../guides/endpoint-services.md) |
| `ScimPushPolicy`, `ScimSetFeedGrant`, `ScimPublicationTarget` | `Doka.Scim.Protocol.Events` | Push installation binding, feed keys and authorization, and publication recipients. | [Publish Security Event Tokens](../guides/set-push.md) |
| `ScimAsyncGrant` | `Doka.Scim.Protocol.Async` | Feed keys and disclosure revision of asynchronous completions. [ScimSetEventPolicy](#scimseteventpolicy) holds the event agreement. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |
| `ScimResourceTypeDefinition`, `ScimSchemaDefinition`, `ScimSchemaExtension`, `ScimAttributeDefinition`, `ScimResourceCatalog` | `Doka.Scim` | Resource types, schemas, extensions and attributes the host mounts. | [Add custom resource types and attributes](../guides/custom-resource-types.md) |

## Configuration keys of the samples

### MariaDB reference host

[samples/Doka.Scim.ReferenceHost](../../samples/Doka.Scim.ReferenceHost/README.md)
binds these keys from the ASP.NET Core configuration:

| Key | Required | Effect |
| --- | --- | --- |
| `ConnectionStrings:Scim` | yes | MariaDB connection string, from a secret provider. |
| `Authentication:Authority` | yes | Absolute HTTPS issuer URL; user information, query and fragment are rejected. |
| `Authentication:Audience` | yes | Expected token audience, not blank. |
| `Scim:ServiceBase` | yes | Public HTTPS service address ending in `/scim/v2`. |
| `Scim:MariaDbVersion` | no | Server version as major.minor or major.minor.patch; MariaDB 12.3 when omitted. |
| `Scim:Rest:Prefix` | no | Mounts the REST channel below this prefix. |
| `Scim:SearchRate` | no | Replaces the `Client` and `Aggregate` search budgets, each with `Capacity`, `Replenishment` and `Period`; an omitted budget keeps its default. |
| `Scim:SecurityEvents:AsyncRequest` | no | `request` or `long` accepts asynchronous writes in that mode; omitted, every write runs synchronously. |
| `Scim:SecurityEvents:Feeds` | no | List of push feed entries; omitted, no security event is published. |
| `Scim:SecurityEvents:SigningKey` | with `AsyncRequest` or a feed | Path of a PEM P-256 private key that signs completion and feed SETs. |
| `Scim:DataProtection:KeyDirectory` | with `AsyncRequest` or a feed | Durable directory of the data protection key ring. |
| `Scim:ConformanceTypes` | no | `TestResource` mounts the TestResource type of scim2/test-suite; `true` also requires the extension `urn:example:scim:schemas:extension:conformance:2.0:Group` with its `costCenter` on Group; for conformance runs only. |
| `Scim:Limits` | no | `BulkMaxOperations` (1000), `BulkMaxPayloadBytes` (10485760), `DefaultPageSize` (100) and `MaxPageSize` (1000), each a positive whole number. The values are published in `/ServiceProviderConfig`, with `filter.maxResults` equal to `MaxPageSize`, and enforced. |
| `Scim:Clients` | yes | List of client entries. |

Each entry of `Scim:SecurityEvents:Feeds` has these keys, all required: `Id`
(feed ID, unique), `Client` (`Subject` of the client whose channel the feed
serves) and `Endpoint` (HTTPS address of the RFC 8935 receiver). `Audience` is
the `aud` of its SETs, and `Token` the bearer token sent to the receiver.

Each entry of `Scim:Clients` has the keys:

| Key | Required | Effect |
| --- | --- | --- |
| `Subject` | yes | Case-sensitive `sub` claim of the client; unique across entries. |
| `Tenant` | yes | Tenant of the client. |
| `Source` | yes | Provisioning source of the client. |
| `Kind` | no | `Scim` (default) or `Rest`. |
| `ResourceTypes` | no | Registered type names the client may use; all mounted types when omitted. |
| `Operations` | yes | `Create`, `Read`, `Search`, `Replace`, `Patch`, `Delete`; an unknown name stops the host. |
| `Read`, `Write` | no | Schema-qualified field grants. |
| `Rank` | when several clients of a tenant write a field | Rank of every field the client writes. |
| `WriteScope` | no | Scope the token must carry for Create, Replace, Patch and Delete. |
| `CompatibilityProfile` | no | `Default` (default), `Entra` or `Okta`. |

### Account sample

[samples/Doka.Scim.Accounts](../../samples/Doka.Scim.Accounts/README.md) reads
these environment variables: `SCIM_DEMO_DATABASE` (connection string of an empty
database) and `SCIM_DEMO_RECIPIENT` (second database of the outbox examples).
`SCIM_DEMO_ENGINE` selects the engine (`mariadb`, `mysql`, `postgresql`,
`sqlserver` or `sqlite` ) for the directory examples, MariaDB when omitted.
`SCIM_DEMO_MARIADB_VERSION` is the server version, MariaDB 12.3 when omitted.
