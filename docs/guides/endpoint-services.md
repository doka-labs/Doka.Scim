# Admit EndpointApps at control and telemetry services

> How it works: [Device and EndpointApp
> services](../architecture/device-services.md#admit-an-endpointapp-connection)
> shows in diagrams how a connection is admitted and how the certificate and
> reverse DNS check works.

SCIM provisions an EndpointApp and its credential configuration. The control or
telemetry service authenticates each actual connection and enforces the current
permissions for the requested device and operation. Installation of that
configuration is a separate lifecycle step. RFC 9944 specifies the two
certificate-name forms, the reverse lookup for a SAN dNSName and prearranged
external authentication. It also specifies validation of both credentials when
both were provisioned. [RFC 9944 section
6.3.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-6.3.1)

## Set network admission and device access

Authenticate each onboarding client and bind its write permission to the
intended tenant and inventory. The network administrator decides which
devices may attach and which destinations and operations each device may
use. For example, a telemetry sensor can be granted access to its collector
while the control service requires a separate grant. The Device record
expresses the intended state. Apply the local admission policy at the gateway
or other enforcement point and handle withdrawal through the
[device deletion mapping](device-deletion.md).

The client administrator may require restrictions on what the network itself can
do. The device must then support finer access controls and additional
authentication at a higher application layer. Apply the deployment's log
encryption to local storage and forwarding connections, including collectors
that receive SCIM activity. Log metadata alone can reveal device inventory. [RFC
9944 sections 8.1 through
8.6](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.1)

## Provision credentials

For token enrollment, Doka.Scim draws 32 bytes from the platform's
cryptographic random number generator for each new EndpointApp. It encodes
those bytes as a case-sensitive Base64 string. Deliver that credential to
the authorized control or telemetry service. The issuer configured for
incoming SCIM requests manages its own access tokens and key material.
[RFC 9944 section 6.2](https://www.rfc-editor.org/rfc/rfc9944.html#section-6.2)

Register `ScimEndpointEnrollmentPolicy` as `IScimEndpointAuthenticationPolicy`,
with a host implementation of `IScimEndpointEnrollmentAuthority`. Its agreement
binds the actor's current authorization, tenant, source, application, intended
subject, role and service. Accepting a payload root requires its exact
authorized SHA-256 fingerprint. The agreement must name an installed out-of-band
trust-anchor capability when the request omits the root. The standard
certificate mode generates no additional token. A dual agreement requires the
certificate and token validation capability of this service. A qualified
agreement can also select prearranged external authentication in the absence of
both credentials.

`certificateInfo.subjectName` is optional. When it is missing or null, the
agreement receives null as the subject and decides whether it accepts the
enrollment. Certificate authentication needs a name to compare: a certificate
is never admitted for a binding without one. Reject such an enrollment in the
agreement unless the service assigns the name when it installs the binding.

An EndpointApp creation returns the issued `clientToken` by default, and every
later read returns it to a caller whose field grant covers it. [RFC 9944 section
6.2](https://www.rfc-editor.org/rfc/rfc9944.html#section-6.2) A registered
`IScimDeviceCredentialDisclosure` narrows this per actor, resource and field.
When it withholds the token and no other route exists, the creation returns 403.
Direct delivery in a synchronous Bulk part also requires
`ScimProvisioningAccess.AllowDirectBulkCredentials`, a versioned disclosure
grant and verified confidential transport. The host can authorize the individual
resource and field through its existing device credential disclosure policy. A
separate application mapping or journal entry has no need for the token.

For delivery in an asynchronous completion, configure
`ScimAsyncGrant.Credentials` for the intended recipient, purpose, field and
transaction. A credential-bearing completion published to a feed requires a
recipient-bound JWE and a versioned feed disclosure grant. For an individual
result without a feed, the host may also qualify its direct confidential
transport. The provider verifies the transport when serving that result. Bind
each JWE key to the actual recipient. Advance the credential grant revision when
that authorization changes and the feed disclosure revision when a feed's
authorization changes. The recipient retrieves the protected completion from the
operation's result location.

For separate token retrieval, implement
`IScimDeviceCredentialDisclosure.HasAgreedTokenRetrieval` for an externally
authenticated, prearranged enrollment whose intended recipient can resolve the
resource location and read the issued token. The check uses the actor, tenant,
source and reserved resource ID before commit. The subsequent GET checks current
object, field and credential grants. The token stays in its sealed
resource-bound storage. When the enrollment requires token delivery and no
authorized route exists, the operation returns 403 and rolls back creation.
Accepted certificate information requires its own enrollment acknowledgment.
[RFC 9944 section
6.3.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-6.3.1)

The authoritative writer owns the sealed case-sensitive token and its assignment
identifier. Control-service state is installed through the existing
same-context, shared-transaction or durable delivery mapping. The installation
must bind the SCIM resource revision, credential revision, endpoint identity and
current device grants. For independently operated services, record target
installation at the receiver. Treat a still-pending installation or revocation
according to the fenced delivery contract.

## Admit a connection

A consuming service supplies `IScimEndpointAccessPolicy` or uses
`ScimInstalledEndpointAccess` for one process. Its synchronous admission
callback executes inside the same lock as installation and withdrawal. On
startup, reload authorized configuration before serving. Replicated or
independent services supply a corresponding authoritative, shared effect fence.
Supply only the grants for the particular service, source, device and operation.
The decision records the selected credential revisions and policy revision. Keep
operational audit data free of tokens, complete certificate payloads and private
keys.

Capture a peer using the authenticated server-side TLS stream, the socket's
observed remote endpoint, and the token received on that stream. For qualified
TLS termination, use `FromTerminatorAsync`; the host adapter verifies the
terminator identity, freshness, replay protection, receiving request and peer.
It also verifies the proof of possession and the digest of the token observed in
that exact request. When NAT prevents attribution of an earlier peer, use the
actual proven address. Read peer and credential material only from the trusted
transport integration.

Keep the peer alive for the authorized request and dispose it when the
transport or receiving request ends. The installed policy checks the peer
again when consuming its one-use decision inside the admission lock.
Disposing a proxy-attested peer before that check prevents admission even
when its attestation deadline is still in the future.

```csharp
var credentials = new EfScimEndpointCredentials<AppDbContext>(db, deviceCredentials, externalAuthenticator);
var evaluator = new ScimEndpointAccessEvaluator(installedPolicy, credentials, qualifiedReverseDns);
using var peer = ScimEndpointPeer.FromTls(serviceRequest, tls, socketPeer, token.Span);
bool admitted = await evaluator.TryUseAsync(serviceRequest, peer, token, cancellationToken);
```

The evaluator binds token, PKI and reverse-DNS evidence to the same selected
EndpointApp. `EfScimEndpointCredentials<TContext>` checks just the protected
token field, exact source, role, assignment and current surviving resource
revision. A separate service can implement the same credential contract against
its authorized installed credentials. The host can wire its prearranged external
mechanism through `IScimEndpointExternalAuthenticator`.

X.509 validation uses the installed custom roots, client-authentication purpose,
the leaf and its chain. Native online revocation validation is the default. A
host-supplied revocation authority must provide positive, time-bounded status
for each non-anchor certificate and its exact issuer. The full signed subject is
compared as an ordered sequence of relative distinguished names (RDNs). The
attribute values inside one RDN have no order. Case-ignore
DirectoryString comparison uses the frozen Unicode 3.2 LDAP preparation profile,
including the verified variation-selector correction. The optional DN matcher
supports additional registered attribute syntaxes. [RFC 5280 sections 6 and
7](https://www.rfc-editor.org/rfc/rfc5280.html#section-7.1) [RFC
4514](https://www.rfc-editor.org/rfc/rfc4514.html) [RFC
4518](https://www.rfc-editor.org/rfc/rfc4518.html) [Verified erratum
860](https://www.rfc-editor.org/errata/eid860)

For a SAN dNSName, the receiver must match the configured name against both the
signed SAN and the qualified reverse lookup for the actual peer. The resolver
adapter reports current positive, NXDOMAIN, NODATA, transient failure or
indeterminate outcome independently of cached positive data. The default honors
proven original expiry. A qualified zero-TTL answer applies to its current probe
only. Explicit finite serve-stale measures time from original expiry and
requires failed refresh, trusted provenance, and matching previous positive
data. A fresh negative answer ends eligibility. Ordinary successful OS lookups
typically lack the provenance and expiry needed by this contract. The production
resolver remains a host integration. Supply `IScimPtrDiagnostics` to observe the
current lookup outcome separately from the fresh, zero-TTL, stale, denied or
unqualified disposition used for the current access. [RFC
8767](https://www.rfc-editor.org/rfc/rfc8767.html) [RFC
9520](https://www.rfc-editor.org/rfc/rfc9520.html)

The default requires one unambiguous binding. A trusted host policy may select a
single binding, or explicitly aggregate a named set. All selected bindings pass
their own authentication checks before any permission is used. A changed policy
during validation invalidates the pending decision. A service access writes no
SCIM resource history.

## Verify the Unicode tables

Run `eng/endpoint-dn/build_tables.py` with the original RFC Editor text files
for RFC 3454 and RFC 4518 and the target table path. The generator verifies both
input hashes and requires CPython's frozen Unicode 3.2 database. The independent
`eng/endpoint-dn/oracle.py` uses that database's normalization implementation to
produce the all-scalar expected digest used by the .NET tests. The table affects
directory-name comparison only.

## Choose resource identifiers

The provider issues lowercase UUIDv4 identifiers by default. Their 122 random
bits come from the secure random source of the operating system, so an identifier
does not reveal others. An identifier still grants no access: every request is
authorized. [Guid.NewGuid
remarks](https://learn.microsoft.com/en-us/dotnet/api/system.guid.newguid?view=net-10.0#remarks)

To use UUIDv7 for new resources, register the allocator alongside the EF store. HTTP, local
writes, bulk references and asynchronous acceptance use the same inventory-aware
policy.

```csharp
services.AddScoped(_ => ScimResourceIdAllocator.FromUuids(
    (tenant, source, resourceType) => Guid.CreateVersion7()));
```

A host can also supply opaque identifiers. The first callback receives the
authenticated tenant, source and resource type. The second explicitly enables
opaque standalone EndpointApps for selected inventories. For example, a host
with an existing application identifier service can register the following
policy.

```csharp
services.AddScoped(provider =>
{
    var identifiers = provider.GetRequiredService<ApplicationIdentifiers>();
    return new ScimResourceIdAllocator(
        (tenant, source, type) => identifiers.Next(tenant, source, type),
        (tenant, source) => tenant == "factory" && source == "local-control");
});
```

Supply a candidate without committing application effects. The allocator can run
during request planning. The store reserves the accepted identifier in the write
transaction. An inadmissible generator value fails the operation. A confirmed
reservation collision returns a conflict. Permanent reservations survive
resource deletion. A policy change applies at the next first allocation.
Previously accepted async operations retain their original subjects through
restart.

A Device application reference requires the actual EndpointApp identifier to be
UUID-formatted. A standalone EndpointApp with a different opaque identifier
remains addressable by its original case-sensitive ID. Use the returned Location
or escape the ID as one URI path segment. An escaped slash (`%2F`), an escaped
literal percent and a space are supported. New allocation rejects these
identifiers: Those with a backslash, control characters or malformed UTF-16, and
empty or whitespace identifiers. It also rejects dot segments, the `.search`
segment in any case, and identifiers containing the reserved case-sensitive
string `bulkId`.

Each assigned enterprise endpoint belongs to one Device of the tenant. The
schemas publish `deviceControlEnterpriseEndpoint` and
`telemetryEnterpriseEndpoint` with `uniqueness: server`. The store claims each
assigned URL in the write transaction across every source and every collection
based on the Device schema. It compares control URLs with control URLs and
telemetry URLs with telemetry URLs, case-exactly. A resolver that returns a URL
another Device holds makes the write fail with HTTP 409 and `scimType`
`uniqueness`; deleting the Device releases its URLs. [RFC 9944 section
7.6.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-7.6.1)

By default, deleting an EndpointApp preserves existing Device references. Register
`IScimEnterpriseReferenceDeletion` to restrict deletion or authorize cleanup.
Restriction covers referencing devices in the same tenant and source, including
host collections based on the Device schema. For cleanup, the host supplies a
write grant for each device and its collection. A grant without a service base
uses the one of the deleting request. Removing the last assigned
application produces a conflict. The store commits the authorized device
changes and the EndpointApp deletion together.

A PUT that leaves out the applications extension ends every reference of the
Device, together with the URLs the server assigned.

## Route FDO vouchers from custom Device collections

The ordinary `ScimFdoOwnerRoute` constructor selects the standard Device
collection. To deliver vouchers from a custom Device collection, pass the
resource type registered by the host to `ScimFdoOwnerRoute.ForCollection`
and register that route with `AddScimFdoOwner`. The type must include the FDO
extension. Route selection checks tenant, source, resource type name, endpoint
path and base schema.

With several SCIM stores in one service container, register each owner against
the same `TContext` as its `EfScimStore<TContext>`. The writer selects its own
owner and stages the handoff in its own transaction. This also holds when two
stores share a tenant and source name, or one context derives from the other. An
absent or ambiguous route returns 503 during the write. A registered owner
receives the actual collection name in the delivery operation and can use it in
its own authorization check.

A voucher copy waits for its owner for 24 hours from the original write;
`transferLifetime` changes this. After that no import starts with the copy. The
delivery worker cleans up in passes of at most 100 transfers for each route, so
many expired copies take several passes.

A transfer ends in one of these ways:

- The owner confirms the import, or an operator proves that the owner holds the
  voucher.
- A repair supersedes or cancels the delivery.
- The voucher is replaced or removed, or the Device is deleted. An import with
  an unknown outcome has to be resolved first.

A delivery can also stop before that. The transfer then stays open until the
voucher is written again or the delivery is resolved. The message names the
reason:

- `transfer-expired`: the copy reached its deadline before the message stopped
  for another reason.
- `budget`, `transient` or `unknown`: the attempts or the time of the delivery
  policy were used up. The default `Budget` is two minutes, so this usually
  comes long before the deadline of the copy.
- `maximum-age`: the message waited longer than `MaximumAge` of the policy.
- `lease-expired`: a worker stopped during an attempt that must not be repeated.
- `permanent` or `authorization`: the owner refused the import or may no longer
  receive the voucher.
- `transfer-unassigned`: a migration found no single route for the transfer.
- `transfer-missing` or `transfer-unreadable`: the copy is gone or cannot be
  opened.
- `mapping-generation`: the message belongs to an earlier generation of the
  mapping.

`InspectAsync` tells you what to do. If `Uncertain` is false, no import with an
unknown outcome came before. Correct the cause and write the voucher again. If
`Uncertain` is true, ask the owner whether it took over the voucher and resolve
the delivery with that evidence before you write a new one. For
`transfer-unassigned`, always resolve the delivery first.

Several collections may use the same tenant, source, owner and mapping. Each
route handles only the transfers it staged and applies its own
`transferLifetime` and `completedRetention`. Only workers of the active delivery
policy clean up. Set a new `PolicyRevision` in the `ScimDeliveryOptions` of the
route when you change `completedRetention`, and activate it with
`ActivatePolicyAsync`.

The transfer row stays 90 days after its end without the
voucher; `completedRetention` changes this. The row of a transfer that did not
end stays until an operator resolves its delivery. [Device and EndpointApp
services](../architecture/device-services.md#fdo-voucher-transfer) lists the
reasons that a stopped transfer names and what helps.
