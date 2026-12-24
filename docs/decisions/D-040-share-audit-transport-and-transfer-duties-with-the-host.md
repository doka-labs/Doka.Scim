---
id: D-040
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Division of responsibility between provider and host for access audit, TLS and proxies, transfers across organizational boundaries, user authorization, relying party caches and the protection of persisted data"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-040 -- Share audit, transport and transfer duties with the host

## Context and Problem Statement

RFC 7644 section 7.2 says that service providers MUST require a
transport-layer security mechanism and MUST support TLS 1.2. It leaves the
TLS endpoint, proxies and audit to the deployment. RFC 7643 section 9.3 and
RFC 7644 section 7.5 point out the privacy risks of identity data and of
sending it to other parties. RFC 7642 is informational: its section 3.5 says
the user must authorize a directory to transfer data to a relying party and to
notify it, and its section 3.4 says relying parties must be aware of changes
to their cached copy and that a maximum caching period should be set. It names
no mechanism, duration or responsible party.

The provider is a library inside a host application: it sees requests, writes
and outgoing deliveries, but not the TLS configuration of a proxy, the storage
of audit records, the consent model of the host or the caches of remote
recipients.

What does the provider do itself, and what remains with the host? The question
covers access audit, transport security, transfers across organizational or
regional boundaries and user authorization of transfers. It also covers caching
periods and persisted data.

## Decision Drivers

- Every decision is enforced where the information to enforce it exists.
- Committed SCIM changes are recorded in the same transaction as the change.
- Audit data is minimal: no attribute values, filter values or secrets.
- Both direct TLS termination and proxies are supported without the provider
  trusting forwarded facts the host did not qualify.
- The provider requires a secure transport by default, because RFC 7644
  section 7.2 addresses that duty to the service provider.
- No consent mechanism or consent duty is invented for enterprise
  provisioning, and every transfer is still checked against current grants.
- Cache periods belong to the party that holds the cache.

## Considered Options

- Provider-enforced decisions with host contracts for storage, transport and
  consent
- Provider-owned audit and consent tables in the EF store
- Framework logging and forwarded headers only

## Decision Outcome

Chosen option: "Provider-enforced decisions with host contracts for storage,
transport and consent", because only the host knows its TLS endpoint, its
audit storage, its consent model and the agreements between organizations,
while the provider is the only place that sees every SCIM decision.

The provisions of this decision are:

- Committed SCIM changes are recorded in the transactional EF journal. In
  addition the provider emits structured, data-minimal observations of reads,
  searches, writes, deliveries, rejections, errors, no-ops and rollbacks to an
  `IScimAccessAudit` consumer of the host; protected storage, retention and
  evaluation of these observations follow the host's own contract.
- Every endpoint that `MapScimProvider` maps requires a qualified secure
  transport by default, without a further host step. A qualified transport is
  a direct TLS connection or a proxy that the scoped proxy authority of the
  host positively verified. A request over any other transport receives
  HTTP 403 with a SCIM error before authentication and SCIM processing. No
  option turns this requirement off.
- Both direct TLS termination and operation behind a proxy are supported. The
  actual TLS endpoint is responsible for its server configuration, each TLS
  client verifies the server identity, and the host qualifies the backend path
  and which forwarded security facts it trusts. With a proxy, the original
  client needs its own trusted binding, since the backend peer certificate
  identifies the proxy.
- For transfers across application, organizational and regional boundaries,
  the host determines the applicable rules and trusted context, the provider
  enforces them on its controlled reception, response, mapping and delivery
  paths, and operators and external recipients are responsible for their own
  storage, processing and forwarding.
- For user-mediated relying party scenarios, the host supplies the applicable
  individual user authorization or proven delegation through its grants. The
  provider checks data transfer and notification separately against current
  host, object and attribute rights; Notice metadata, Full data and later
  reads are authorized independently. The provider adds no grant store,
  consent user interface or authorization server, and imposes no consent duty
  on enterprise provisioning.
- RFC 7643 section 9.3 asks for appropriate protection of persisted data
  against unauthorized parties, including administrators and parties with
  access to backups, and leaves the mechanism open. The provider protects
  passwords as
  [D-033](D-033-store-structured-argon2id-verifiers-with-an-optional-host-pepper.md)
  decides and the journal of Device and EndpointApp resources as
  [D-045](D-045-trigger-host-network-policy-on-device-deletion-and-keep-device-logs-minimal.md)
  decides. It keeps values that require protected storage encrypted. Temporary
  sensitive input uses the protector of
  [D-034](D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md).
  The database at rest and its backups are protected by the database
  operation of the host.
- Provider inventory, publisher delivery, receiver application and relying
  party caching are separate responsibilities. The maximum cache period, its
  anchor and its refresh and error rules belong to the actual host or relying
  party; the provider defines no universal cache duration.

### Consequences

- Good, because every committed change has a journal entry in its own
  transaction, and every request has an audit observation with a correlation
  ID.
- Good, because audit observations carry no attribute or filter values.
- Good, because hosts can terminate TLS where they already do and integrate
  the consent model they already have.
- Good, because every disclosure is still checked against current grants.
- Bad, because the host must provide and protect an audit consumer to keep
  access records beyond the journal.
- Bad, because the provider cannot verify the TLS configuration of a proxy or
  the agreements behind a transfer; misconfiguration there stays the host's
  responsibility.
- Bad, because a host behind a proxy must configure the proxy authority
  before any SCIM request succeeds.
- Bad, because a deployment that needs user consent must model it in its host
  grants, and the provider cannot guarantee how long a recipient keeps data.

### Confirmation

Checks already performed by the test suites:

- `ScimIdentityJourneyTests.Audit` audits one committed mutation for the
  confirmed inventory, a read without effect under its own correlation, a
  filtered search without filter values, a technical failure with unknown
  effect when the commit is unconfirmed, and only the agreed context for an
  inconsistent root search.
- `ScimIdentityJourneyTests.WriteRelease` audits and journals the committed
  write when authorization changes at the commit.
- `ScimIdentityJourneyTests.CacheProxy` and `.Cache.Validators` publish public
  locations through a rewritten prefix and ignore untrusted forwarded headers
  for validators.
- Disclosure checks per feed and grant are covered by the SET delivery and
  publication tests recorded in
  [D-039](D-039-decouple-scim-writes-from-full-event-representability.md).

No test can confirm the absence of a consent store; the provider's public API
contains none.

- `ScimTransportSecurityTests` returns HTTP 403 with a SCIM error and no
  effect for plain HTTP to each mapped entry point, without any opt-in call.
  A request through a verified proxy succeeds.
- `ScimProxyTransportTests.DirectPeers` serves a direct TLS peer.

## Pros and Cons of the Options

### Provider-enforced decisions with host contracts for storage, transport and consent

- Good, because responsibilities follow the available information.
- Good, because audit records reach the host's existing protected security
  logging instead of a second store.
- Bad, because a secure deployment depends on the host fulfilling its side.

### Provider-owned audit and consent tables in the EF store

Identity servers commonly keep admin events and user consents in their own
database tables next to the identity data.

- Good, because a deployment gets queryable access records and a consent
  record without writing any integration code.
- Good, because audit rows could share the transaction of the change they
  describe.
- Bad, because retention, protection, legal hold and evaluation of access
  records would live in a second store beside the host's security logging,
  and the provider would have to define a retention policy it cannot know.
- Bad, because a consent table would duplicate the consents the host's
  authorization server already holds, and enterprise provisioning has no user
  consent to record.
- Bad, because a cache period recorded by the provider still cannot be
  enforced at a remote recipient.

### Framework logging and forwarded headers only

The provider writes `ILogger` events, relies on the ASP.NET Core forwarded
headers middleware for client address and scheme, and leaves transfer and
consent rules entirely outside the provider.

- Good, because it needs no provider-specific contract and fits any existing
  logging pipeline.
- Bad, because log levels and filters of the host can silently drop access
  records, and log events have no defined shape for denials, no-ops and
  rollbacks.
- Bad, because forwarded headers are trusted per proxy address, not per
  security fact, so a misconfigured proxy list lets a client claim TLS or an
  address it does not have.
- Bad, because transfer rules and grants would not be enforced on the
  provider's own delivery and response paths, which only the provider sees.

## More Information

The audit contract is described in
[Audit access to SCIM endpoints](../guides/access-audit.md), the journal in
[Resource change history](../reference/change-journal.md), TLS in
[Transport and client authentication](../reference/client-authentication.md),
transfers in [Protect stored data and its keys](../guides/protect-stored-data.md)
and SET delivery in [Publish Security Event Tokens](../guides/set-push.md). Telemetry is
recorded in
[D-013](D-013-publish-telemetry-through-net-sources-and-continue-handed-over-traces.md).

### Re-evaluation Triggers

- A supported deployment requires the provider to store audit records or user
  consent itself.
- A standard defines trusted forwarding of client identity through proxies
  that the provider can verify.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of
  the project specification, on audit responsibility, TLS and proxies,
  transfers across boundaries, and the assignment of the RFC 7642 scenario
  duties, before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The provider requires a secure transport on every mapped endpoint
  by default, as RFC 7644 section 7.2 requires of service providers. The
  earlier text left TLS to the host and made the check an opt-in. The default
  check and its tests are pending.
- 2026-12-21: The transport check by default on every entry point is
  implemented with its tests.
- 2026-12-21: The record names how the provider protects persisted data under
  RFC 7643 section 9.3 and that the database at rest and its backups belong
  to the database operation of the host.
- 2026-12-22: The record names which User attributes count as personal data
  in a GET filter under RFC 7644 section 7.5.2, including a user name with
  `@`, and the tests that prove the refusal and the POST alternative.
- 2026-12-23: Channels with the Entra or Okta profile may look up a user by
  `userName` or email value through GET. Tests prove the lookup and its limits.
- 2026-12-24: D-027 alone defines the user lookup of Entra and Okta and names
  its tests. Behavior is unchanged.
- 2026-12-24: [D-061](D-061-refuse-personal-data-in-get-filters.md) alone
  defines personal data in a GET filter. Scope and question name the protection
  of persisted data. Behavior is unchanged.

### Implementation References

- [docs/guides/access-audit.md](../guides/access-audit.md)
- [docs/guides/set-push.md](../guides/set-push.md)
- [Resource change history](../reference/change-journal.md)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.Audit.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.Audit.cs)
- [src/Doka.AspNetCore.Scim/Hosting/ScimTransportSecurity.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimTransportSecurity.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimTransportSecurityTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimTransportSecurityTests.cs)

### Sources

- [RFC 7644, section 7, Security Considerations](https://www.rfc-editor.org/rfc/rfc7644.html#section-7) (primary source; retrieved 2026-10-24). Service providers MUST require transport-layer security in section 7.2, and the privacy of transfers in section 7.5.
- [RFC 7643, section 9.3, Privacy](https://www.rfc-editor.org/rfc/rfc7643.html#section-9.3) (primary source; retrieved 2026-10-24). Privacy of identity data.
- [RFC 7642, System for Cross-domain Identity Management: Definitions, Overview, Concepts, and Requirements](https://www.rfc-editor.org/rfc/rfc7642.html) (primary source; retrieved 2026-10-24). Informational scenarios, user authorization in section 3.5 and cache periods in section 3.4.
