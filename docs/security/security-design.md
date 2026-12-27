# Security design

## Security objectives

1. Only an authenticated caller over a protected connection can read or change
   identities. It can do so only within the tenant, source, channel and fields
   that the host grants it.
2. Neither results nor errors of a search disclose values the caller cannot
   read, and no stored password can be recovered or confirmed through the
   provider.
3. A security event is accepted only from the agreed issuer and sent only to the
   agreed receiver.
4. A single request or client cannot use unlimited time, memory or searches of
   the host.
5. Audit observations show who did what without disclosing the values.
6. A package on nuget.org is the package that the release workflow built from
   the signed tag.

## Assets

- The identities and personal data of every tenant: users, groups, memberships,
  devices and custom resources.
- Credentials: password verifiers, the client tokens of endpoint applications
  and device onboarding secrets.
- The separation of tenants, sources and channels in one database.
- The rights that follow from provisioned data, for example group membership and
  the active state of an account.
- The keys of the host for Data Protection, event signing and the password
  pepper.
- The availability of the application process and its database.
- The integrity of the published packages.

## Trust boundaries

```mermaid
flowchart LR
  accTitle: Trust boundaries of Doka.Scim
  accDescr: Provisioning clients send requests through the authentication and transport checks of the host to the provider; the host configures the provider and passes import files; the provider exchanges security events with peers, stores resources in the application database, seals secrets with the key ring and reports to logs and telemetry; packages reach the host from nuget.org.
  client["SCIM and REST clients"]
  host["Host application: authentication, channels, grants, options"]
  scim["Doka.Scim provider"]
  file["CSV or JSON file"]
  peer["Security event peer"]
  db[("Application database")]
  keys["Data Protection key ring"]
  logs["Logs, audit and telemetry"]
  nuget["nuget.org packages"]
  client -- "B1 provisioning requests" --> host
  host -- "B2 caller identity and transport" --> scim
  host -- "B3 host configuration" --> scim
  peer <-- "B4 security events" --> scim
  file -- "B5 import files" --> scim
  scim <-- "B6 storage and keys" --> db
  scim <-- "B6 storage and keys" --> keys
  scim -- "B7 logs, audit and telemetry" --> logs
  nuget -- "B8 package supply" --> host
```

- **B1 provisioning requests:** paths, headers, filters, cursors and JSON bodies
  of SCIM and REST clients; untrusted, also when the client is authenticated.
- **B2 caller identity and transport:** the principal of the host's
  authentication handler. The TLS handshake of the connection or the
  confirmation of a registered proxy authority belongs here too. All of it is
  trusted, because the host produces it.
- **B3 host configuration:** channels, grants, access resolvers, options and
  registered services; trusted, but checked for contradictions at startup.
- **B4 security events:** tokens received by push or poll, which are untrusted
  until verified, and the receiver address, which the host supplies.
- **B5 import files:** the bytes and rows of a file; untrusted, while the
  mapping of its columns belongs to the host configuration.
- **B6 storage and keys:** rows of the application database, which other code of
  the application can also write. Payloads sealed with the key ring of the
  host belong here too.
- **B7 logs, audit and telemetry:** observations, log entries, activities and
  metrics that leave the provider.
- **B8 package supply:** the packages and dependencies that the application
  restores.

## Threats and controls

### Unauthenticated requests

**Threat.** A request without valid credentials reads or changes identities, or
learns from an error which resources exist.

**Controls.** Protected endpoints challenge an anonymous caller with HTTP 401
before they evaluate a filter or read a body. Bearer tokens must state an
issuer, an audience and an expiry and must not belong to a public client; Basic
credentials are refused unless an Okta channel accepts them
([ScimCallerCredentials.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimCallerCredentials.cs)).
Only `/ServiceProviderConfig` and its help page are public; the host can open
the schema documents as well
([D-046](../decisions/D-046-publish-service-provider-config-anonymously-and-protect-schemas-and-resource-types.md)).

**Residual risk.** The host's authentication handler validates signatures and
credentials; a handler that accepts too much lets the caller through.

### Plaintext or spoofed transport

**Threat.** Credentials and personal data travel unprotected, or a client forges
the header by which a proxy reports TLS.

**Controls.** Every SCIM route accepts only a TLS 1.2 or 1.3 handshake of its
own connection or the confirmation of a registered
`IScimProxyTransportAuthority`. Forwarded headers alone do not count, and no
route can switch the check off ([transport
limits](../reference/request-limits.md),
[ScimTransportSecurity.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimTransportSecurity.cs)).

**Residual risk.** A proxy authority that trusts a header from any peer confirms
a forged path.

### Access across tenants, sources and channels

**Threat.** A client names or guesses a resource of another tenant or source, or
sends its request to a channel with wider rights.

**Controls.** The channel follows from the authenticated caller; a caller that
matches none or several is rejected with HTTP 403
([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).
Every store operation carries the tenant and source of the channel, and a
foreign resource is reported as not found.

**Residual risk.** A wrong assignment of a client to a channel in the host
configuration.

### Reads and writes beyond the grants

**Threat.** A client sets a field it must not control, for example a role, or
reads personal data its task does not need.

**Controls.** Every operation is checked against the field and operation grants
of the channel and of the host's access resolver. The host cannot widen a
channel ([per-request
access](../reference/configuration.md#per-request-access-settings)). The same
grants shape responses, PATCH selectors, references and discovery ([PATCH
selectors](../reference/resource-writes.md#selectors-on-protected-fields)).

**Residual risk.** Without an explicit field restriction, a grant covers what
the host gave the client; the provider does not judge whether that is too much.

### Search as an oracle

**Threat.** A client finds hidden values by asking many filters, or tests
passwords with `password eq` until one matches.

**Controls.** A filter or sort on a field outside the grants is rejected or
finds nothing, as if the field were empty. Password comparisons need their own
grant, have their own budget and are refused in a URL; the built-in store
answers none of them
([D-032](../decisions/D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md)).
Every search consumes a shared rate budget ([search rate
limits](../guides/search-rate.md)).

**Residual risk.** A client can enumerate every field it may read, only slowed
down by the budget.

### SQL injection through request values

**Threat.** A filter value, key or attribute from a client becomes part of the
SQL text and changes the statement.

**Controls.** Filters are parsed into typed conditions and translated by EF
Core, which sends their values as parameters. The few statements the store
writes itself take table and column names from the EF Core model. They quote
them with the database provider and pass every value as a parameter
([EfScimSearchRateStorage.cs](../../src/Doka.EntityFrameworkCore.Scim/SearchRate/EfScimSearchRateStorage.cs)).

**Residual risk.** Raw SQL that the application adds to its own model or queries
is its responsibility.

### Disclosure of stored credentials

**Threat.** Someone with a copy of the database, or a client with read access,
obtains passwords or device secrets.

**Controls.** Passwords are stored as Argon2id verifiers with a random salt,
optionally strengthened by a pepper of the host
([D-033](../decisions/D-033-store-structured-argon2id-verifiers-with-an-optional-host-pepper.md)),
and never returned. Protected device credentials, waiting requests with secrets
and large cursor states are sealed with Data Protection
([D-034](../decisions/D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md)).

**Residual risk.** Weak passwords can still be guessed offline when no pepper is
used, and whoever holds the database and the key ring can open sealed values.
The client token of an endpoint application is returned to every caller whose
grants cover it.

### Tampered or replayed cursors

**Threat.** A client edits a pagination cursor or uses the cursor of another
client to continue a search with other rights.

**Controls.** A cursor is sealed with Data Protection and bound to tenant,
source, caller and search. It expires after 15 minutes by default. The current
grants are checked again on every page ([search
authorization](../reference/search.md#authorized-inventory)).

**Residual risk.** A client can repeat its own valid cursor until it expires.

### Forged security events

**Threat.** An attacker sends an invented or altered event, or one meant for
another receiver, so that accounts are changed or disabled.

**Controls.** The expected algorithm and key come from the configuration, never
from the token. Signature, issuer, audience, times and the complete set of
events are checked before anything is stored
([D-028](../decisions/D-028-sign-and-verify-security-events-with-strict-profiles.md),
[ScimSetCodec.Verification.cs](../../src/Doka.Scim.Protocol/Async/ScimSetCodec.Verification.cs)).

**Residual risk.** A stolen signing key of the issuer produces valid events
until the host removes the key.

### Security events sent to a wrong target

**Threat.** Identity data is pushed to an attacker or used to reach an internal
service, because the target address can be influenced.

**Controls.** The address comes only from the feed grant of the host, never from
a request. It must be an absolute HTTPS address without user information; the
client follows no redirect, keeps no cookies and checks the certificate
([ScimSetTransmission.cs](../../src/Doka.Scim.Protocol/Events/ScimSetTransmission.cs),
[ScimProviderExtensions.cs](../../src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs)).

**Residual risk.** The provider does not block internal addresses that the host
configures; an application that lets customers enter the address has to check
it.

### Exhaustion of the host

**Threat.** Large, deeply nested, slow or numerous requests occupy memory,
connections, the password derivation or the database.

**Controls.** Limits apply by default to the request target, body size and
reception time, JSON depth, and PATCH and Bulk operations. They also apply to
filters, page sizes, parallel work and search rate
([configuration](../reference/configuration.md)). Only one password derivation
runs at a time per host process, and slow bodies are cut off by Kestrel
([D-006](../decisions/D-006-rely-on-kestrel-for-slow-request-bodies.md)).

**Residual risk.** Many clients together can still fill the admission capacity;
the provider then answers HTTP 503. Limits on connections and addresses belong
to the host or its proxy.

### Disclosure through logs and telemetry

**Threat.** Personal data, filters or secrets appear in logs that more people
can read than the identities themselves.

**Controls.** Audit observations name operation, outcome, tenant, source and
actor, but no attribute or filter value ([access
audit](../guides/access-audit.md)). Activity tags and metric dimensions come
from fixed vocabularies
([ScimTelemetry.cs](../../src/Doka.EntityFrameworkCore.Scim/Telemetry/ScimTelemetry.cs)).
Clients receive a generic text for an unhandled failure.

**Residual risk.** The log entry of an unhandled failure contains the exception
of the database or host. ASP.NET Core logs request addresses, including filters,
unless the host turns that off.

### Colliding or look-alike identifiers

**Threat.** Two spellings of one user name create two accounts, or a similar
name is mistaken for another account.

**Controls.** User names are compared and kept unique by the PRECIS profile
UsernameCaseMapped, and other case-insensitive strings by Unicode canonical
caseless matching. The provider computes the keys itself on every database
([D-031](../decisions/D-031-compare-strings-by-unicode-rules-and-user-names-by-precis.md)).
Text with unpaired surrogates is rejected.

**Residual risk.** Characters of different scripts that look the same stay
different names and are not reported.

### Hostile or incomplete import files

**Threat.** A manipulated file sets fields it must not control, or a truncated
file removes most accounts.

**Controls.** A file runs as a configured channel with that channel's grants. A
JSON file with invalid UTF-8 or duplicate properties is rejected. A complete run
that would remove or clear too much writes nothing ([Limit removals with
safeguards](../guides/file-channel.md#limit-removals-with-safeguards)). The
limit is more than 20 percent of a kind with at least 100 resources. The same
limit applies to each field that an extra source would clear. A release for such
a field applies to one reviewed plan only.

**Residual risk.** Below these numbers a faulty complete file does remove
resources and clear fields, and the size of a file is not limited.

### Tampered packages

**Threat.** A package on nuget.org differs from the reviewed source.

**Controls.** Releases come only from an SSH-signed tag on a qualified commit.
They have build provenance and SBOM attestations, Trusted Publishing and an
immutable GitHub release ([release process](../release-process.md), [release
verification](release-verification.md)).

**Residual risk.** A compromised signing key or GitHub account of the
maintainer; the [publication
runbook](../operations/release-publication.md#signing-key-compromised) describes
the response.

## Abuse cases

- A client without credentials asks for `/Schemas` with a filter to learn from
  the error which attributes exist ([unauthenticated
  requests](#unauthenticated-requests)).
- A client calls the application port behind the proxy directly and sends
  `X-Forwarded-Proto: https` ([transport](#plaintext-or-spoofed-transport)).
- The client of one customer requests the `id` of a user of another customer
  ([access across tenants](#access-across-tenants-sources-and-channels)).
- A client that may change display names sends a PATCH for `roles`
  ([grants](#reads-and-writes-beyond-the-grants)).
- A client narrows down a hidden cost center with `sw` filters and `count=0`
  ([search as an oracle](#search-as-an-oracle)).
- A client sends an `externalId` with quotes and a second SQL statement ([SQL
  injection](#sql-injection-through-request-values)).
- A stolen backup is searched for passwords ([stored
  credentials](#disclosure-of-stored-credentials)).
- A client changes one character of a cursor to skip its filter
  ([cursors](#tampered-or-replayed-cursors)).
- An attacker posts a self-signed event that deactivates an administrator
  ([forged events](#forged-security-events)).
- A receiver answers a push with a redirect to an internal address ([wrong
  target](#security-events-sent-to-a-wrong-target)).
- A small compressed Bulk body unpacks to many megabytes
  ([exhaustion](#exhaustion-of-the-host)).
- An operator searches the audit log for the filters of a colleague
  ([logs](#disclosure-through-logs-and-telemetry)).
- A second account is created with a full-width spelling of an existing user
  name ([identifiers](#colliding-or-look-alike-identifiers)).
- An export breaks off after 50 of 5000 users and is run as complete ([import
  files](#hostile-or-incomplete-import-files)).
- A package with a changed assembly is offered under the same version
  ([packages](#tampered-packages)).

## Assurance cases

### Requests are secured and authenticated first

**Claim.** The provider processes a request only over TLS 1.2 or 1.3 or a path
that the host confirms. It serves only an authenticated caller, except for the
public discovery documents.

**Argument.** One guard wraps every SCIM and REST endpoint and checks transport
and credentials before the endpoint runs. The security event endpoints make the
same transport check themselves and answer HTTP 404. Protected endpoints then
challenge an anonymous caller before they read its input.

**Evidence.**
[ScimEndpointGuard.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimEndpointGuard.cs);
`Send_PlainHttpToHostWithTransportSecurity_Returns403WithScimErrorBeforeAuthentication`
in
[ScimTransportSecurityTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimTransportSecurityTests.cs);
`PostSet_ReportedHandshakeBelowVersion12_Returns404` in
[ScimSetDeliveryTests.Transport.cs](../../tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetDeliveryTests.Transport.cs);
`GetSchemas_AnonymousCallerWithFilter_Returns401ChallengeBeforeFilterProcessing`
in
[SchemaDiscoveryTests.Schemas.cs](../../tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.Schemas.cs);
`GetUsers_BearerTokenWithoutADeterminableLifetimeIssuerAudienceOrClientAuthentication_Returns401`
in
[ScimCallerCredentialsTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimCallerCredentialsTests.cs).

**Assumptions.** The authentication handler of the host validates credentials,
and a registered proxy authority confirms only paths it can prove.

### Callers stay in their tenant, source and channel

**Claim.** The tenant, source and channel of an operation come from the host's
configuration for the caller, never from a value in the request.

**Argument.** The channel registry matches the authenticated principal and
accepts only a single match. The store receives tenant and source from that
channel and applies them to every read and write.

**Evidence.**
[ScimChannelRegistry.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelRegistry.cs);
`ExecuteAsync_CallerMatchingTwoChannels_RejectsWith403AndLogsTheConflict` in
[ScimChannelOperationSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Channels/ScimChannelOperationSpecification.cs);
`GetUser_ClientReadsTheUserOfTheOtherSource_Returns404` in
[ScimTwoSourceAccountTests.Inventories.cs](../../tests/Doka.AspNetCore.Scim.Tests/Scenarios/ScimTwoSourceAccountTests.Inventories.cs);
`ReadMe_OtherTenant_Returns404WithoutLocationOrValidator` in
[ScimIdentityJourneyTests.MeRedirect.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.MeRedirect.cs).

**Assumptions.** The host assigns each client to the right channel.

### Operations stay within their grants

**Claim.** A caller reads, searches and changes only the resources and fields
that both its channel and the host grant.

**Argument.** The grants of the channel and of the host's resolver are combined
so that each can only restrict the other. Writes, projections, filters and
sorting use the combined grant.

**Evidence.**
`ExecuteAsync_HostWideningAFieldTheChannelCannotWrite_StillRejectsItsChangeWith403`
in
[ScimChannelOperationSpecification.Fields.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Channels/ScimChannelOperationSpecification.Fields.cs);
`SearchAsync_FilterOnAnUnreadableFieldOrSchema_Returns403WithoutCounting` in
[ScimSearchCaseSpecification.Limits.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Queries/ScimSearchCaseSpecification.Limits.cs);
`List_ScopeRestrictedFilterOrSortOnAnUnreadableField_IsForbiddenWithoutATotal`
in
[ScimSearchHttpTests.Scopes.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchHttpTests.Scopes.cs);
`Search_FilterOnAHiddenField_FindsNothingWithout403` in
[ScimChannelFieldTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelFieldTests.cs).

**Assumptions.** The grants of the host express what the client may do.

### Request values stay out of the SQL text

**Claim.** Request values reach the database only as command parameters.

**Argument.** EF Core translates the typed filter conditions and parameterizes
their values. The statements that the store writes itself contain only fixed
text and quoted names of the EF Core model, with positional parameters for all
values.

**Evidence.**
[EfScimSearchRateStorage.cs](../../src/Doka.EntityFrameworkCore.Scim/SearchRate/EfScimSearchRateStorage.cs)
and
[EfScimCursorStateStore.cs](../../src/Doka.EntityFrameworkCore.Scim/Cursors/EfScimCursorStateStore.cs)
build such statements;
`Get_KeyWithAQuoteAndABackslash_SelectsOnlyTheUserWithThatExactKey` in
[ScimRestEndpointTests.Keys.cs](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Keys.cs).

**Assumptions.** EF Core and the database provider parameterize the values they
translate.

### Passwords stay verifiers

**Claim.** A password is stored only as a salted Argon2id verifier, is never
returned, and cannot be found by a search.

**Argument.** The credential processor derives the verifier before the store
writes anything; `password` is write-only in the schema and is left out of rows,
journal and responses. The built-in store supports no password comparison,
whatever the grant.

**Evidence.**
[ScimCredentialProcessor.cs](../../src/Doka.EntityFrameworkCore.Scim/Credentials/ScimCredentialProcessor.cs);
`CreateAsync_Password_StoresAnArgon2idVerifierAndKeepsThePasswordOutOfRowsAndJournal`
in
[ScimCredentialSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Credentials/ScimCredentialSpecification.cs);
`PostUser_DeferredWithAPassword_PersistsNoCleartextPassword` in
[ScimAsyncJourneyTests.PasswordAtRest.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.PasswordAtRest.cs);
`Patch_PasswordReset_Returns200WithoutTheSecretInTheResponseOrTheLog` in
[ScimPatchResponseTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPatchResponseTests.cs);
`Search_PasswordComparisonUnderTheDefaultPolicy_Returns400` in
[ScimSearchRateTests.Passwords.cs](../../tests/Doka.AspNetCore.Scim.Tests/SearchRate/ScimSearchRateTests.Passwords.cs).

**Assumptions.** The host does not log request bodies, and its own password
processor or store, if it registers one, keeps the same contract.

### Sealed state cannot be altered

**Claim.** A changed pagination cursor or key envelope is rejected, and a cursor
works only for the caller and search it was issued for.

**Argument.** Data Protection authenticates each payload under its own purpose.
The cursor also contains the scope, caller and search it belongs to, which are
compared on use.

**Evidence.**
[ScimSearchCursors.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchCursors.cs);
`ReadAsync_TamperedToken_RejectsTheCursorAsInvalid` in
[ScimSearchCursorTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorTests.cs);
`ReadAsync_CursorStateOfAnotherSource_ReturnsNothing` in
[ScimRootSearchSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Queries/ScimRootSearchSpecification.cs);
`RewrapAsync_TamperedEnvelope_ThrowsAndKeepsTheRevision` in
[ScimIndexKeyEnvelopeSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Credentials/ScimIndexKeyEnvelopeSpecification.cs).

**Assumptions.** The key ring is known only to the instances of the host.

### Security events are accepted only as a whole

**Claim.** A security event token takes effect only after its algorithm,
signature, issuer, audience and events have been checked as a whole.

**Argument.** Verification takes algorithm and key from the configuration, and a
failure of any check rejects the complete token before a receipt is stored. An
unknown event is accepted only when the host has agreed that it can be ignored.

**Evidence.**
[ScimSetCodec.Verification.cs](../../src/Doka.Scim.Protocol/Async/ScimSetCodec.Verification.cs);
`VerifyAsync_AnotherVerificationKey_RejectsWithInvalidKey` in
[ScimSetNumericDateTests.cs](../../tests/Doka.Scim.Protocol.Tests/Events/ScimSetNumericDateTests.cs);
`VerifyAsync_UnknownEventBesideAKnownEvent_RejectsWithBadRequest` in
[ScimSetEnvelopeTests.cs](../../tests/Doka.Scim.Protocol.Tests/Events/ScimSetEnvelopeTests.cs);
`VerifyAsync_TamperedAuthenticationTag_Rejects` in
[ScimSetProfileTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimSetProfileTests.cs);
`PostPush_TokenFailingVerification_Returns400WithAnEnglishSetErrorAndStoresNoReceipt`
in
[ScimSetDeliveryTests.Transport.cs](../../tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetDeliveryTests.Transport.cs).

**Assumptions.** The host configures the genuine keys of the issuer and removes
compromised ones.

### Events go only to the configured receiver

**Claim.** Security events are sent only to the HTTPS endpoint that the host
configured, without following redirects.

**Argument.** The transmission reads the address from the feed grant and rejects
everything but an absolute HTTPS address without user information. The HTTP
client is created without automatic redirects.

**Evidence.**
[ScimSetTransmission.cs](../../src/Doka.Scim.Protocol/Events/ScimSetTransmission.cs);
`Deliver_PeerWithoutTls_ThrowsTrustedPeerRequiredAndLeavesTheEventUnacknowledged`
in
[ScimSetDeliveryTests.Transport.cs](../../tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetDeliveryTests.Transport.cs);
`Collect_UserInfoInTheConfiguredPeer_ThrowsTrustedPeerRequired` in
[ScimSetDeliveryTests.Transport.cs](../../tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetDeliveryTests.Transport.cs).
`Deliver_PeerRedirectsToAnotherAddress_FailsWithoutCallingThatAddress` in the
same file runs the HTTP client that
[ScimProviderExtensions.cs](../../src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs)
configures.

**Assumptions.** The host does not replace the HTTP client of the transmission
with one that follows redirects.

### Request work is bounded by default

**Claim.** Request size, nesting, operation count and search rate are limited by
default.

**Argument.** The limits are defaults of the options and are enforced while a
request is read, before it is processed; compressed bodies are measured after
decompression.

**Evidence.** `Send_BodyOneByteOverTheDefaultLimit_Returns413WithoutWriting` in
[ScimBodyLimitTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimBodyLimitTests.cs);
`Send_TargetOneByteOverTheDefaultLimit_Returns414NoStoreScimErrorWithoutEffect`
in
[ScimRequestTargetLimitTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimRequestTargetLimitTests.cs);
`PostBulk_SmallGzipBodyOverTheDecodedLimit_Returns413NamingTheLimit` in
[ScimBulkJourneyTests.Limits.cs](../../tests/Doka.AspNetCore.Scim.Tests/Bulk/ScimBulkJourneyTests.Limits.cs);
`TryParse_NestingBeyondTheDepthLimit_ReturnsDepthLimit` in
[ScimFilterParserTests.cs](../../tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs);
`Search_PasswordComparisonBeyondTheCandidateBudget_Returns429` in
[ScimSearchRateTests.CandidateBudget.cs](../../tests/Doka.AspNetCore.Scim.Tests/SearchRate/ScimSearchRateTests.CandidateBudget.cs).

**Assumptions.** The host keeps the limits and uses a runtime that cuts off slow
bodies.

### Audit observations carry no values

**Claim.** Audit observations carry no attribute or filter values.

**Argument.** The observation is a fixed type with correlation, time, operation,
outcome, status, tenant, source, actor and effect; it has no member for
submitted data.

**Evidence.**
[ScimAccessObservation.cs](../../src/Doka.Scim.Protocol/Auditing/ScimAccessObservation.cs);
`Get_FilteredCollection_AuditsTheSearchWithoutFilterValues` in
[ScimIdentityJourneyTests.Audit.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.Audit.cs);
`Post_Asset_AuditsACommittedEffectWithoutTheSubmittedValues` in
[ScimIdentityJourneyTests.Audit.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.Audit.cs);
`Get_UnresolvedCallerWithForgedTenant_AuditsAnUnavailableAccessWithoutCallerValues`
in
[ScimIdentityJourneyTests.Audit.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.Audit.cs).

**Assumptions.** The names of tenants, sources and actors that the host chooses
are not secret themselves.

## Secure deployment requirements

- Run ASP.NET Core and .NET 10.0.16 or later, because earlier versions can keep
  a slow HTTP/2 body open; the provider does not check the version.
- Terminate TLS in the application or register an `IScimProxyTransportAuthority`
  that proves the forwarding peer, because a header alone can be forged.
- Validate tokens strictly in the authentication handler, because the provider
  relies on its result.
- Give every client its own channel with only the fields and operations it
  needs, because the provider enforces the grant but cannot judge it.
- Store the Data Protection key ring durably, share it between all instances and
  protect it separately from the database. A lost ring makes sealed values
  unreadable and a stolen one opens them.
- Register a password pepper from a key service when database backups leave your
  control, because it makes offline guessing impossible without the key.
- Check the address before you use one that a customer entered as event
  receiver, because the provider does not block internal networks.
- Limit the size of an import file before reading it, because the reader has no
  limit of its own.
- Set the log category `Microsoft.AspNetCore.Hosting.Diagnostics` to `Warning`
  and exclude queries and bodies from proxy logs, because filters contain
  personal data.
- Restrict access to the application log, because the exception of an unhandled
  failure can contain stored values.
- Encrypt the database and its backups, because ordinary attributes are stored
  in clear text.

| Limit | Default | Recommended for untrusted input |
| --- | --- | --- |
| Request target (`ScimRequestTargetOptions.MaximumBytes`) | 8000 bytes | the default |
| Request body | 10485760 bytes | the largest resource your clients send |
| JSON depth (`MaximumJsonDepth`) | 64 | the default |
| PATCH operations (`MaximumPatchOperations`) | 100 | the default |
| Bulk operations | 1000 | the largest batch your clients need |
| Body reception time (`MaximumReceptionTime`) | 300 seconds | the time your slowest client needs |
| Filter (`ScimFilterLimits`) | depth 32, 100 conditions, 65536 bytes | the default |
| Search results per page | 100, at most 1000 | the default |
| Searches per client | 10 at once, then 5 per second | the default |
| Password comparisons per client | 100 at once, then 10 per minute | no comparison grant |
| Import file | none | the largest file you expect |

## Review triggers

- A new endpoint, channel kind or public discovery document is added.
- A new authentication method or transport proof is accepted.
- A grant, filter rule or response projection changes.
- A stored secret, a Data Protection purpose or a cryptographic algorithm is
  added or changed.
- A new event type, token profile or outbound connection is added.
- A default limit is raised, removed or introduced.
- A file format or an import safeguard changes.
- A log entry, audit member or telemetry tag is added.
- A database adapter or a dependency is added.
