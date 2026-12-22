# Extension points

This reference lists every public `IScim*` interface of the Doka.Scim
packages, grouped by feature. The column "Who implements it" says whether
the host supplies the contract, whether a registration method of the library
supplies it, or whether only a custom resource store implements it. "Without
an implementation" describes the behavior when nothing is registered.

Register a host implementation in the service collection like any other
service, for example `builder.Services.AddScoped<IScimAsyncAuthority, ApplicationAsyncAuthority>()`.
Most registrations of `AddScimResourceStore` and `AddScimProvider` use
`TryAdd`, so a host registration made before them replaces the default; the
registration methods of mappings, deliveries, accounts, shared admission and
search rate add their services unconditionally. [Configuration](configuration.md) lists the
option types, and the [feature matrix](features.md) shows which contracts
switch a capability on.

## Access, channels and transport

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimProvisioningAccessResolver` | Host, optional | The configured channels alone authorize every operation; a registered resolver decides object access and may only narrow a channel. | [Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery) |
| `IScimDiscoveryAccessResolver` | Host, optional | An authenticated caller discovers what its channel grants once `ServiceBase` is set; an anonymous caller gets no discovery view. | [Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery) |
| `IScimHelpContent` | Host, optional | The generated help page shows only the parts generated from discovery. | [Generated help page](../hosting.md#generated-help-page) |
| `IScimChannelResolver` | Host, optional | Only the caller matches of the channels apply; a caller no match selects receives HTTP 403. | [Configuration](configuration.md#channels) |
| `IScimMeResolver` | Host, optional | Authenticated operations on `/Me` return HTTP 501. | [Register an authenticated subject through /Me](../guides/subject-registration.md) |
| `IScimClientAgreementAuthority` | Host, needed for client agreements | Registered `ScimDuplicateAgreement` and `ScimMemberAgreement` instances apply to no client. | [Duplicate JSON members](../guides/json-duplicate-agreements.md), [client member agreements](../guides/client-member-agreements.md) |
| `IScimProxyTransportAuthority` | Host, optional | Only a direct TLS 1.2 or 1.3 connection is accepted; every other request receives HTTP 403. | [Transport and operation limits](../hosting.md#transport-and-operation-limits) |
| `IScimAccessAudit` | Host, optional | No access observations are recorded. | [Access and security audit](../guides/access-audit.md) |

## Resource store

`AddScimResourceStore<TContext>()` registers the EF store for these
contracts. A host replaces them only with a custom resource store that keeps
the store behavior described in
[D-002](../decisions/D-002-persist-resources-in-the-host-dbcontext.md).

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimResourceService` | `AddScimResourceStore` | Mapping the provider fails at startup. | [Apply SCIM operations without the HTTP provider](../guides/without-http-provider.md) |
| `IScimResourceStore` | `AddScimResourceStore` | Scoped resource operations are unavailable. | [Architecture](../architecture.md) |
| `IScimIdentitySearch` | `AddScimResourceStore` | Collection searches are unavailable. | [Search and pagination](../architecture/search-and-pagination.md) |
| `IScimMultiResourceSearch` | `AddScimResourceStore` | Root searches are unavailable. | [Search and pagination](../architecture/search-and-pagination.md) |
| `IScimSubjectCreationStore` | `AddScimResourceStore`; a custom store implements it on the resource service | `/Me` registrations cannot create a subject. | [Register an authenticated subject through /Me](../guides/subject-registration.md) |
| `IScimSubjectRedirectStore` | A custom store implements it on the resource service; the EF store does | A permanent subject redirect answers HTTP 503, and an early input error on `/Me` omits the bound address. | [Permanent subject redirects](../hosting.md#permanent-subject-redirects) |
| `IScimMemberCarrierStore` | `AddScimResourceStore`; a custom store implements it on the resource service | Mapping fails at startup when a member agreement mirrors responses. | [Client member agreements](../guides/client-member-agreements.md) |
| `IScimRepresentationDisclosure` | `AddScimResourceStore` | No independent release policy is considered for a representation. | [Strong validators with independent disclosure policies](../hosting.md#strong-validators-with-independent-disclosure-policies) |
| `IScimHostUnitOfWork` | The EF store | No check for open host transactions or unsaved changes. | [Architecture](../architecture.md#path-of-a-write-request) |
| `IScimBulkResourceIsolation` | The EF store; a custom store implements it on the resource service | Bulk operations are not dispatched in parallel. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |
| `IScimBulkCycleStore` | A custom store implements it on the resource service; the EF store does | Mutually dependent Bulk creates fail with HTTP 409. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |
| `IScimWriteConfirmation` | Library (`ScimWriteConfirmation`) | The library supplies it; not a host extension. | [Confirm a repeated conditional write](../hosting.md#confirm-a-repeated-conditional-write) |
| `IScimUserNamePreparation` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Doka.AspNetCore.Scim](../hosting.md) |
| `IScimIdempotencyStore` | `AddScimResourceStore` | `MapScimRest` fails at startup. | [REST channel](../guides/rest-channel.md) |
| `IScimDeviceGrantRevision` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Device and EndpointApp services](../architecture/device-services.md) |
| `IScimEntraProfileVerifier` | `AddScimResourceStore` | A search binding of an Entra channel fails the startup check. | [Entra connection activation](../guides/entra-profile.md) |
| `IScimJournal` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Resource change history](../journal.md) |
| `IScimJournalMaintenance` | `AddScimResourceStore` | Journal retention does not run. | [Resource change history](../journal.md) |

## Admission and Bulk

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimAdmissionCoordinator` | Library: local admission per host, or `AddScimSharedAdmission<TContext>()`; host may replace | The local coordinator with `ScimAdmissionOptions` applies. | [Bulk dispatch and admission](../hosting.md#bulk-dispatch-and-admission) |
| `IScimAdmissionLease` | Library; returned by the coordinator | Not a host extension; the library supplies it. | [Bulk dispatch and admission](../hosting.md#bulk-dispatch-and-admission) |
| `IScimBulkHostIsolation` | Host, optional | Bulk does not dispatch operations in parallel. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |
| `IScimBulkExecution` | Library | Not a host extension; the library supplies it. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |
| `IScimBulkCycleExecution` | Library | Not a host extension; the library supplies it. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |

## Search

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimCursorStateStore` | `AddScimResourceStore` | Cursors that do not fit the token are unavailable. | [Search and pagination](../architecture/search-and-pagination.md) |
| `IScimCursorAuthorization` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Search and pagination](../architecture/search-and-pagination.md) |
| `IScimCursorMaintenance` | `AddScimResourceStore` | Expired cursor state is not removed. | [Search and pagination](../architecture/search-and-pagination.md) |
| `IScimSearchRateStorage` | `AddScimResourceStore`, or keyed with `AddScimSearchRateStorage<TContext>(serviceKey)` | Search rate budgets cannot be stored. | [Temporal limits on SCIM searches](../guides/search-rate.md) |
| `IScimPasswordCandidateAdmission` | `AddScimSearchRate` | Password equality searches are refused. | [Temporal limits on SCIM searches](../guides/search-rate.md) |
| `IScimSearchConsistency` | Host, optional, set as `ScimSearchGrant.Consistency` | The store's own search consistency applies. | [Search authorization and continuation](../hosting.md#search-authorization-and-continuation) |
| `IScimSearchTotalEstimator` | Host, optional, set as `ScimSearchGrant.CursorEstimator` | Cursor pages count the total exactly. | [Search and pagination](../architecture/search-and-pagination.md) |

## Asynchronous requests

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimAsyncAuthority` | Host, required for asynchronous requests | Requests run synchronously; the worker logs event 4020 once. | [Asynchronous requests and security events](../hosting.md#asynchronous-requests-and-security-events) |
| `IScimAsyncStore` | `AddScimResourceStore` | Mapping fails at startup once an `IScimAsyncAuthority` is registered. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |
| `IScimAsyncCycleStore` | The EF asynchronous store | Not a host extension; the library supplies it. | [Bulk and asynchronous requests](../architecture/bulk-and-async.md) |

## Security Event Tokens

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimPublicationSubscriptions` | Host, required for publication | No committed change is published. | [Publish Security Event Tokens](../guides/set-push.md) |
| `IScimSetFeedAuthority` | Host, required for reception, polling, push and recovery | Push and poll routes answer HTTP 404. | [Publish Security Event Tokens](../guides/set-push.md) |
| `IScimPushFeedDirectory` | Host, required for push delivery | The push worker stays idle and logs event 4020 once. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimPublicationCorrectionAuthority` | Host, required for recovery | Blocked historical publications stay blocked; the recovery worker logs event 4020 once. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimPublicationPreparer` | `AddScimProvider` registers the committed-event preparer; host may add more | Always registered by `AddScimProvider`; without further preparers only Security Event Tokens are prepared. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimSetStore` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimSetProcessingStore` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimSetTerminationStore` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimPushStore` | `AddScimResourceStore` | Always registered by `AddScimResourceStore`; a custom store supplies its own. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimLifecycleAcceptanceStore` | The EF SET store | Not a host extension; the library supplies it. | [Events and deliveries](../architecture/events-and-deliveries.md) |

## Mappings and accounts

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimResourceMapping<TContext>` | Host, optional; registered by the mapping, delivery, device and account registration methods | No application effect runs with a resource change. | [Apply SCIM operations without the HTTP provider](../guides/without-http-provider.md) |
| `IScimCreateMapping<TContext>` | Host, optional | No application change runs with a creation. | [Architecture](../architecture.md#inside-the-store-unit) |
| `IScimMembershipMapping<TContext>` | Host, optional; registered by `AddScimDurableAccountProjection` | No application change runs with a membership change. | [Accounts, imports and file channels](../architecture/accounts-and-file-channels.md) |
| `IScimReadOnlyAttributeGenerator<TContext>` | Host, optional | A required `readOnly` custom attribute cannot be assigned and creation fails. | [Doka.AspNetCore.Scim](../hosting.md#schema-resource-type-and-capability-discovery) |
| `IScimAccountHost<TContext>` | Host, required for `AddScimAccountProjection` | No account projection. | [Link users of separate tenants to an application account](../guides/account-links.md) |
| `IScimAccountBinding<TContext>` | Host, required for the durable account projection | Required type argument of `AddScimDurableAccountProjection`; without that registration no durable account projection runs. | [Link users of separate tenants to an application account](../guides/account-links.md) |
| `IScimAccountOwnershipHost<TContext>` | Host, optional | A source deletion keeps the local account. | [Link users of separate tenants to an application account](../guides/account-links.md) |
| `IScimAccountDeliveryProof` | Library, for fenced account targets | Not a host extension; the library supplies it. | [Administrative recovery](../guides/administrative-recovery.md) |
| `IScimAccountOverrideMaintenance` | Registered with the account projection | Expired local status overrides are not ended. | [Accounts, imports and file channels](../architecture/accounts-and-file-channels.md#account-status) |
| `IScimProfileManagerAccess` | Host, optional | A profile mapping cannot resolve an employee's manager. | [Link users of separate tenants to an application account](../guides/account-links.md) |

## Delivery and recovery

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimTargetReceiver` | Host, required for a delivery target | Required type argument of `AddScimTargetDelivery`; without that registration no target delivery runs. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimTargetRecovery` | Host, optional | Blocked deliveries need administrative repair. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimTargetAdministration` | Host, optional | No administrative reconciliation of the target. | [Administrative recovery](../guides/administrative-recovery.md) |
| `IScimIncidentSink` | Host, optional | No operator notices are sent. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimFencedTargetProjection<TContext>` | Host, for a fenced target database | Required by the fenced target `EfScimFencedTarget`; without it no fenced target is available. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimDeliveryRegistration` | Delivery registration methods | Registered by the delivery registration methods; without one no target delivery runs. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimDeliveryDispatcher` | Library (`EfScimDeliveryDispatcher`) | Not a host extension; the library supplies it. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimDeliveryBacklogInspector` | Library (`EfScimDeliveryDispatcher`) | Not a host extension; the library supplies it. | [Events and deliveries](../architecture/events-and-deliveries.md) |
| `IScimResumeProjectionSource<TStore>` | Host, for administrative resume | Required by the external resume area; without it no external target area can be resumed. | [Administrative recovery](../guides/administrative-recovery.md) |
| `IScimRecoveryArea<TContext>` | Host; the account projection registers its own | Only the areas registered by the library, such as the account projection, can be recovered. | [Administrative recovery](../guides/administrative-recovery.md) |
| `IScimRecoveryCompensation<TContext>` | Host, optional | Irreversible effects are not remediated. | [Administrative recovery](../guides/administrative-recovery.md) |

## Credentials and protection

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimPasswordCryptography` | `AddScimResourceStore` (managed Argon2id) or `AddScimPasswordProcessing<T>()` | The managed Argon2id implementation of `AddScimResourceStore` applies. | [Source-owned password verifiers](../hosting.md#source-owned-password-verifiers) |
| `IScimPasswordAssignmentPolicy` | `AddScimPasswordProcessing` | The default assignment policy with the offline blocklist applies. | [Source-owned password verifiers](../hosting.md#source-owned-password-verifiers) |
| `IScimPasswordPepper` | Host, optional | Verifiers carry no pepper. | [Source-owned password verifiers](../hosting.md#source-owned-password-verifiers) |
| `IScimPasswordContextGrant` | Host, optional | No context values are released to the assignment policy. | [Source-owned password verifiers](../hosting.md#source-owned-password-verifiers) |
| `IScimPrivateUniquenessAuthority` | Host, optional | Private uniqueness claims are unavailable. | [Custom attribute uniqueness](../guides/custom-attribute-uniqueness.md) |
| `IScimProtectedPatchSelectorAuthority` | Host, optional | A PATCH selector on a never-returned field is denied with HTTP 403. | [PATCH selectors on protected fields](../hosting.md#patch-selectors-on-protected-fields) |
| `IScimCustomFieldDisclosure` | Host, optional | Protected custom fields are not released. | [PATCH selectors on protected fields](../hosting.md#patch-selectors-on-protected-fields) |
| `IScimDeviceCredentialDisclosure` | Host, optional | Returnable device credentials are not disclosed. | [Device and EndpointApp delegations](../hosting.md#device-and-endpointapp-delegations) |
| `IScimDisclosurePolicyRevision` | Host, optional | The credential release policy carries no independent revision stamp. | [Strong validators with independent disclosure policies](../hosting.md#strong-validators-with-independent-disclosure-policies) |
| `IScimCustomAttributeProtection` | `AddScimProvider` (data protection) | Writes of sealed custom attributes fail. | [Doka.AspNetCore.Scim](../hosting.md) |
| `IScimDeviceCredentialProtection` | `AddScimProvider` (data protection) | Writes of device credentials fail. | [Doka.AspNetCore.Scim](../hosting.md) |
| `IScimFdoTransferProtection` | `AddScimProvider` (data protection) | Voucher transfers fail. | [Device and EndpointApp services](../architecture/device-services.md) |
| `IScimIndexKeyProtection` | `AddScimProvider` (data protection) | Operational index keys cannot be protected. | [Doka.AspNetCore.Scim](../hosting.md) |

## Devices and EndpointApp services

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimDeviceGrantAuthority` | Host, optional | Device ownership metadata cannot be administered. | [Device and EndpointApp delegations](../hosting.md#device-and-endpointapp-delegations) |
| `IScimDeviceCreatorLifecycleAuthority` | Host, optional | No permanent retirement or correction of a device creator. | [Device and EndpointApp delegations](../hosting.md#device-and-endpointapp-delegations) |
| `IScimDeviceDeletePolicy<TContext>` | Host, with `AddScimDeviceDeletePolicy` | A Device deletion changes no network access and is journaled as `device-unassessed` once a policy route exists. | [Device deletion and application network access](../guides/device-deletion.md) |
| `IScimDeviceNetworkBackend` | Host, optional | A device delete job ends as a permanent failure; network access is not changed. | [Device deletion and application network access](../guides/device-deletion.md) |
| `IScimEnterpriseEndpointResolver` | Host, optional | A Device that needs an enterprise endpoint assignment receives HTTP 503. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEnterpriseReferenceDeletion` | Host, optional | Deleting an EndpointApp keeps the Device references to it. | [Device deletion and application network access](../guides/device-deletion.md) |
| `IScimManufacturerIrkCodec` | Host, optional | Only the standard IRK representation counts for uniqueness. | [Device and EndpointApp services](../architecture/device-services.md) |
| `IScimFdoOwner` | Host, with `AddScimFdoOwner` | Required type argument of `AddScimFdoOwner`; without that registration no voucher transfer runs. | [Device and EndpointApp services](../architecture/device-services.md) |
| `IScimFdoVoucherProcessor` | `AddScimFdoOwner` | Not a host extension; the library supplies it. | [Device and EndpointApp services](../architecture/device-services.md) |
| `IScimEndpointAccessPolicy` | Consuming service | Required by `ScimEndpointAccessEvaluator`; without it no EndpointApp connection is admitted. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointAuthenticationPolicy` | Consuming service | The authentication of an EndpointApp follows from its stored credential: a certificate or token where one is present. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointCredentials` | Consuming service | Required by `ScimEndpointAccessEvaluator`; without it no token or external authentication is validated. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointDnMatcher` | Consuming service, optional | A distinguished name is compared with the built-in RFC 4514 matching. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointEnrollmentAuthority` | Consuming service, for `ScimEndpointEnrollmentPolicy` | Without it the library's enrollment policy, which implements `IScimEndpointAuthenticationPolicy`, cannot be constructed. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointExternalAuthenticator` | Consuming service, optional | EndpointApps without certificate or token cannot authenticate. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointReverseDns` | Consuming service, optional | The certificate SAN dNSName branch is not evaluated. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointRevocation` | Consuming service | The certificate chain is checked online for revocation. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimEndpointTerminator` | Consuming service, optional; passed to `ScimEndpointPeer.FromTerminatorAsync` | Peer evidence comes only from the direct connection, not from a terminator. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |
| `IScimPtrDiagnostics` | Consuming service, optional | No reverse-lookup diagnostics are recorded. | [EndpointApp credentials at control and telemetry services](../guides/endpoint-services.md) |

## Compatibility profiles

| Interface | Who implements it | Without an implementation | Guide |
| --- | --- | --- | --- |
| `IScimEntraProfileAuthority` | Host, needed for the Entra profile | A write that conflicts with an active rule receives HTTP 503. | [Entra connection activation](../guides/entra-profile.md) |
