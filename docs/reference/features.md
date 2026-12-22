# Feature matrix

This reference shows which capabilities of the provider are on by default,
what switches them on or off, and what they need. Capabilities that run
background work report their state through
`ScimProviderDiagnostics.Inspect(app.Services)`, which returns one
`ScimFeatureDiagnostic` per capability with the feature ID, the state
`Active`, `ExplicitlyDisabled` or `MissingPrerequisite`, the reason and the
remedy. An idle worker logs event 4020 once with the same reason and remedy.
[Configuration](configuration.md) lists the options and
[Extension points](extension-points.md) the contracts named below.

## Always on

These parts run on every host that calls `AddScimProvider()` and maps SCIM
routes. They have no switch.

| Capability | Behavior | Guide |
| --- | --- | --- |
| Transport security | Every SCIM route accepts only a direct TLS 1.2 or 1.3 connection or one an `IScimProxyTransportAuthority` confirms, and answers any other with HTTP 403. | [Transport and operation limits](../hosting.md#transport-and-operation-limits) |
| Credential checks | A bearer token needs `iss`, `aud` and an unexpired `exp`; a token without client authentication (`appidacr` or `azpacr` of `0`) is refused; HTTP Basic is refused unless an Okta channel sets `AcceptBasicAuthentication`. | [Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery) |
| Channels | Every operation runs as one configured channel with its operations, field grants, ranks and versions. | [D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md) |
| Data protection | `AddScimProvider()` registers ASP.NET Core data protection for sealed values, cursors and asynchronous requests. | [Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery) |
| Journal retention | `ScimJournalWorker` removes journal entries after their retention. | [Resource change history](../journal.md) |
| Admission | Per host 32 logical operations by default; `ScimAdmissionOptions` changes the limit. | [Bulk dispatch and admission](../hosting.md#bulk-dispatch-and-admission) |
| Search rate limits | Every search draws on a client budget (10, 5 per second) and an installation budget (100, 50 per second) stored through `IScimSearchRateStorage`; `AddScimSearchRate` changes the policy, and an exhausted budget answers HTTP 429. | [Temporal limits on SCIM searches](../guides/search-rate.md) |

## Capabilities reported by the diagnostics

`AddScimProvider()` registers each of these capabilities. It becomes active
once the host registers the contracts it needs; its option switches it off.

| Feature ID | Capability | Default after `AddScimProvider()` | Prerequisites | Switch off | Worker |
| --- | --- | --- | --- | --- | --- |
| `asyncResults` | Asynchronous requests (RFC 9967) | Missing prerequisite | `IScimAsyncAuthority`; `IScimAsyncStore` from `AddScimResourceStore` | `ScimAsyncOptions.Enabled = false`: new requests run synchronously, accepted ones still complete | `ScimAsyncWorker` |
| `deliveryWorker` | Dispatch of the registered delivery targets in this process | Active | `AddScimProvider()` or `AddScimDeliveryWorker()` | `ScimDeliveryWorkerOptions.Enabled = false`: writes still record deliveries for another process | `ScimDeliveryWorker` |
| `setPublication` | Publication of committed changes as Security Event Tokens | Missing prerequisite | `IScimPublicationSubscriptions` | `ScimSetTransportOptions.Enabled = false` | - |
| `setDelivery` | Push reception and polling (RFC 8935, RFC 8936) | Missing prerequisite | `IScimSetFeedAuthority` | `ScimSetTransportOptions.Enabled = false`: `MapScimProvider` maps no push and poll routes | - |
| `setPush` | Push delivery to receiving feeds | Missing prerequisite | `IScimSetFeedAuthority`, `IScimPushFeedDirectory` | `ScimSetTransportOptions.Enabled = false` | `ScimPushWorker` |
| `setRecovery` | Release of blocked historical publications | Missing prerequisite | `IScimSetFeedAuthority`, `IScimPublicationCorrectionAuthority` | `ScimSetTransportOptions.Enabled = false` | `ScimPublicationRecoveryWorker` |

`ScimSetRetention` removes stored tokens while `IScimPublicationSubscriptions`
or `IScimSetFeedAuthority` is registered, also with security events switched
off. See [Asynchronous requests and security events](../hosting.md#asynchronous-requests-and-security-events).

## Functions per caller

`ScimServiceCapabilities` describes what a caller's service context
executes. Every function is on unless the host switches it off for that
context; `/ServiceProviderConfig` publishes the result. See
[Disabled operations on an active endpoint](../hosting.md#disabled-operations-on-an-active-endpoint).

| Function | Default | Switch off |
| --- | --- | --- |
| PATCH | on | `patch: false` |
| Filtering | on | `filter: false` |
| Sorting | on | `sort: false` |
| User password assignment | on | `changePassword: false` |
| Entity tags | on | `etag: false` |
| Bulk | on, 1000 operations and 10485760 bytes | `bulkMaxOperations: 0, bulkMaxPayloadSize: 0` |
| Asynchronous mode | host default `ScimAsyncOptions.Mode` | `asyncRequest: "none"` |
| Cursor and index pagination | both on | `ScimSearchOptions.AllowCursor` or `AllowOffset` false in the search grant |
| Previous cursor | on | `ScimSearchOptions.AllowPreviousCursor = false` |
| Filter and sort parameters on search | on | `ScimSearchOptions.AllowFilter` or `AllowSort` false |
| `/Me` alias | on when an `IScimMeResolver` is registered | `Me = false` on the descriptor |
| [Generated help page](../hosting.md#generated-help-page) at `ServiceProviderConfig/help`, linked as `documentationUri` | on; a `documentation` reference of the host replaces the link | `ScimHelpOptions.Enabled = false` |

## Opt-in capabilities

These capabilities are off until the host registers them.

| Capability | Switch on | Prerequisites | Guide |
| --- | --- | --- | --- |
| Narrower access per object or request | Register `IScimProvisioningAccessResolver` | - | [Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery) |
| Anonymous discovery | Register `IScimDiscoveryAccessResolver`; `allowAnonymousSchemas`, `allowAnonymousResourceTypes` | - | [D-046](../decisions/D-046-publish-service-provider-config-anonymously-and-protect-schemas-and-resource-types.md) |
| REST channel | `MapScimRest` with `ScimRestChannelOptions` | a channel of kind `Rest`, `IScimIdempotencyStore`, data protection | [REST channel](../guides/rest-channel.md) |
| File channel | `ScimFileChannel.RunAsync` | a channel of kind `File` | [Feed users and groups from CSV or JSON files](../guides/file-channel.md) |
| Ranks for concurrent writers | `ranks` of `ScimChannelResourceGrant` | required once two channels of a tenant write a field | [D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md) |
| Entra profile | `CompatibilityProfile = Entra` on the channel, then activation | `IScimEntraProfileAuthority` | [Entra connection activation](../guides/entra-profile.md) |
| Okta profile and HTTP Basic | `CompatibilityProfile = Okta`; `AcceptBasicAuthentication` for Basic | - | [Doka.AspNetCore.Scim](../hosting.md) |
| `/Me` alias | Register `IScimMeResolver` | `IScimSubjectCreationStore` for registrations | [Register an authenticated subject through /Me](../guides/subject-registration.md) |
| Shared admission across hosts | `AddScimSharedAdmission<TContext>()` | the EF store | [Bulk dispatch and admission](../hosting.md#bulk-dispatch-and-admission) |
| Password equality search | Not available: `ScimSearchRateOptions.CanComparePassword` and search rate limits admit and charge the comparison, but no store ships the confidential comparison index it needs, so a comparison in a search body ends with HTTP 400 `invalidFilter` | candidate admission, comparison grant, confidential comparison index | [D-032](../decisions/D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md), [Temporal limits on SCIM searches](../guides/search-rate.md) |
| Account projection | `AddScimAccountProjection` or `AddScimDurableAccountProjection` | `IScimAccountHost` or `IScimAccountBinding` | [Link users of separate tenants to an application account](../guides/account-links.md) |
| Target delivery | `AddScimTargetDelivery` | `IScimTargetReceiver` | [Events and deliveries](../architecture/events-and-deliveries.md) |
| Access audit | Register `IScimAccessAudit` | - | [Access and security audit](../guides/access-audit.md) |
| Own sections on the help page | Register `IScimHelpContent` | - | [Generated help page](../hosting.md#generated-help-page) |
| Proxy TLS termination | Register `IScimProxyTransportAuthority` | - | [Transport and operation limits](../hosting.md#transport-and-operation-limits) |
| Client agreements | Register `ScimDuplicateAgreement` or `ScimMemberAgreement` | `IScimClientAgreementAuthority` | [Client member agreements](../guides/client-member-agreements.md) |
| Repeat confirmation of conditional writes | `ScimProvisioningAccess.LogicalWrite` | host access resolver | [Confirm a repeated conditional write](../hosting.md#confirm-a-repeated-conditional-write) |
| Required `If-Match` | `ScimChannel.RequireIfMatch` | - | [Configuration](configuration.md#scimchannel) |
| Device deletion effects | `AddScimDeviceDeletePolicy` | `IScimDeviceDeletePolicy` | [Device deletion and application network access](../guides/device-deletion.md) |
| FDO voucher transfer | `AddScimFdoOwner` | `IScimFdoOwner` | [Device and EndpointApp services](../architecture/device-services.md) |

## Startup checks with feature IDs

Some checks report a `ScimFeatureDiagnostic` with these feature IDs when a
prerequisite is missing:

| Feature ID | Reported by | Missing prerequisite |
| --- | --- | --- |
| `provider` | the `Map...` entry points | `AddScimProvider()`, `IScimResourceService` or the channels of `AddScimChannels` |
| `restChannel` | `MapScimRest` | `IScimIdempotencyStore` or data protection |
| `memberAgreements` | the `Map...` entry points | `IScimMemberCarrierStore` for a member agreement that mirrors responses |
| `asyncResults` | the `Map...` entry points | `ScimAsyncOptions`, `IScimAsyncStore`, `TimeProvider` or data protection once an `IScimAsyncAuthority` is registered |
| `search.authorization` | `ScimSearchHosting.InspectAsync` and `ValidateAsync` | the channels of `AddScimChannels` |
| `search.collection.<type>` | `ScimSearchHosting.InspectAsync` and `ValidateAsync` | a dependency of the granted search, such as the cursor store or the Entra profile verifier |
| `search.root` | `ScimSearchHosting.InspectAsync` and `ValidateAsync` | a dependency of the root search |
| `search.collection.<type>.password.eq` | `ScimSearchHosting.InspectAsync`, `InspectPasswordEquality` | candidate admission, comparison authorization or a confidential comparison index |

See [Check configured search bindings](../hosting.md#check-configured-search-bindings).
