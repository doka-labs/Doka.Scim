# MariaDB reference host

The host exposes Users, Groups, search, Bulk and discovery at `/scim/v2`. The
provider is mounted at `/scim`, so its own version handling answers a request
for another protocol version, such as `/scim/v99/Users`, with a SCIM error.
It validates OAuth access tokens using the configured issuer's HTTPS metadata and
audience. The authenticated primary identity must supply the principal's
only `sub` claim. The claim name and its string value are case-sensitive.
A subject consisting of digits is valid when supplied as a string. Each configured subject maps to one tenant and source.
Duplicate subjects across client entries prevent startup, including when those entries
select different compatibility profiles. The diagnostic identifies the setting and omits the subject.
Changing request headers or query parameters cannot select another binding. The host
grants resource operations and schema-qualified fields explicitly. Operation
names are case-sensitive. An unknown name in a client's Operations list
stops host construction and the diagnostic identifies that configuration section.

For a configured client, password capability discovery considers the
password field grant, the token's required write scope (if configured),
and whether the binding permits Create, Replace or Patch. A read-only
client with an unused password field grant sees `changePassword.supported`
as false.

The reference host accepts Bearer authentication on protected routes. The token
issuer authenticates the provisioning client before issuing its access token.
Configure that issuer to require a credential appropriate to the client's
privileges, for example an asymmetric client credential for an unattended
provisioning service. A valid token signature alone establishes neither the
client's original authentication method nor the strength of its credential.
The provider refuses HTTP Basic authentication unless the caller's channel uses the
Okta profile and sets `AcceptBasicAuthentication`; the reference host sets it for
no client.
For interactive password authentication, the identity service can throttle
failed attempts, temporarily lock accounts or require further verification.
Apply these controls at the service that actually verifies the credential.
[RFC 7644 sections 2, 7.4 and 7.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-2)

If the client exchanges an assertion for its access token, the authorization
server verifies that assertion and enforces the exchange's replay policy.
The SCIM host receives the resulting access token. A bearer token can be
reused by its holder during its validity window, so keep its lifetime bounded
and protect it on every hop. Limit identifying claims to those needed for the
configured binding. The issuer and its identity provider own disclosure of
claims during the upstream exchange, including consent where applicable.
[OAuth assertion security considerations](https://www.rfc-editor.org/rfc/rfc7521.html#section-8)

Supply the MariaDB connection string in `ConnectionStrings__Scim` via the host
configuration secret provider. Configure Kestrel HTTPS, `Authentication:Authority`,
`Authentication:Audience` and the externally visible `Scim:ServiceBase`.
Set `Scim:MariaDbVersion` to the database server's major.minor or
major.minor.patch version, for example `10.11.20` (`Scim__MariaDbVersion`
as an environment variable). Omitting it selects MariaDB 12.3. The host
and its EF design-time factory use the same setting.
The audience must contain a non-whitespace value. The public HTTPS service
address accepts the mounted path `/scim/v2` with an optional trailing slash.
Invalid bindings fail at host construction. The diagnostic names the setting
and omits the submitted value.
Use an absolute HTTPS issuer URL for the authority. A tenant path and
explicit port are supported, for example `https://identity.example:8443/tenant`.
The host rejects user information, query and fragment components before
configuring metadata discovery. [OpenID Connect Discovery, provider metadata](https://openid.net/specs/openid-connect-discovery-1_0.html#ProviderMetadata)
A client entry under `Scim:Clients` has the following form:

```json
{
  "Subject": "subject-issued-to-the-provisioning-client",
  "Tenant": "example",
  "Source": "corporate-directory",
  "ResourceTypes": ["User"],
  "Operations": ["Create", "Read", "Search", "Replace", "Patch", "Delete"],
  "Read": [
    "urn:ietf:params:scim:schemas:core:2.0:User:schemas",
    "urn:ietf:params:scim:schemas:core:2.0:User:id",
    "urn:ietf:params:scim:schemas:core:2.0:User:userName"
  ],
  "Write": ["urn:ietf:params:scim:schemas:core:2.0:User:userName"],
  "Rank": 2
}
```

When several clients of one tenant write the same field, each of them needs a
`Rank`, which applies to every field the client writes. Without it the host
fails at start. A higher rank keeps the value a lower rank sends; within one
rank the last writer wins.

A client entry with `"Kind": "Rest"` calls the REST channel instead of SCIM.
Set `Scim:Rest:Prefix` to mount it, for example `hr`; the host then serves
users in a customer record format at `/scim/v2/hr/users/{personnelNumber}`:

```json
{"personnelNumber":"4711","login":"rest.user","displayName":"Rest User"}
```

`personnelNumber` resolves through `externalId eq`, `login` maps to
`userName` and `displayName` to `displayName`, as declared in
[ReferenceRest.cs](ReferenceRest.cs). The REST client needs the Search
operation for its key and read and write grants on `externalId`. A SCIM
client calling the REST routes receives 403, and a REST client calling the
SCIM routes receives 403. The [REST channel guide](../../docs/guides/rest-channel.md)
describes the routes, merge patch and problem details.

When the issuer gives one service subject tokens with different write privileges,
set `WriteScope` on that client binding, for example `"WriteScope": "scim.write"`.
The authenticated primary identity must then carry that exact case-sensitive
scope in its space-separated `scope` claim for Create, Replace, Patch and
Delete. Existing operation and field grants still apply. Read and Search use
the binding's local grants. A binding without this setting uses local grants
for all operations. The issuer chooses the scope name. This sample maps
service subjects; deployments accepting delegated user tokens must also
bind the authorized client and user according to their issuer's grant contract.
[RFC 7644 section 2.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-2.1)
and [RFC 6749 section 3.3](https://www.rfc-editor.org/rfc/rfc6749.html#section-3.3).

The example confines the binding's operations to User resources. The optional
`ResourceTypes` list contains registered type names. Omitting it makes the
binding's operations available for every mounted type, including Delete.
A Delete operation applies to the resource itself and needs no attribute
value in its request. Use the list to limit which collections a writer can
delete from. The authenticated discovery catalog follows the same selection.
To provision groups as well, include `Group` and grant its fields separately.
For a client creating groups by name and patching members by ID, grant
Group read access to `id`, `schemas`, `members` and `members.value`,
and Group write access to `displayName`, `members` and `members.value`.
To read the resulting affiliations on Users, include User read access to
`groups`, `groups.value` and `groups.type` alongside User `id` and `schemas`.
Use the registered schema ID in each field grant. The host compares the complete
schema ID and accepts mixed ASCII casing in local attribute paths, including
sub-attributes. A grant on a longer schema ID sharing the same prefix applies
only to that longer ID.

The host's User type retains the Enterprise User extension and adds an optional
Assignment extension in `ReferenceAccess.cs`. To authorize its integer field,
add `urn:example:scim:schemas:extension:assignment:2.0:User:level` to the
client's Read and Write lists. On POST, include the extension URI in
`schemas` and supply its object under that same URI, for example:

```json
{
  "schemas": [
    "urn:ietf:params:scim:schemas:core:2.0:User",
    "urn:example:scim:schemas:extension:assignment:2.0:User"
  ],
  "userName": "custom-user",
  "urn:example:scim:schemas:extension:assignment:2.0:User": { "level": 9 }
}
```

The reference host publishes its public capability fields to anonymous callers and
to clients using the public discovery policy. A client with any explicit
ServiceProviderConfig read grant uses its own list for this endpoint. Include the
required capability fields and their parents in that list.
Authenticated schema discovery describes the resource fields the client can read.
An explicit list of read grants on the Schema metadata type replaces the host's
default description fields for that client.
Authenticated resource type discovery describes types whose base schema and
required extensions the client may see. Explicit ResourceType metadata grants
replace its default description fields independently of the Schema grants.
Each connection's policy revision includes its field and operation grants. It binds
cursors to the authorization configuration under which they were issued.

The reference host accepts provisioning service identities. It has no mapping
from an authenticated end user to their SCIM resource. Authenticated resource
operations on `/Me` therefore return HTTP 501. To enable the alias in an
application, register `IScimMeResolver` and resolve the caller to an authorized
resource in its tenant and source. An authenticated caller without an authorized
binding then receives HTTP 404.

### Self-registration through an application

The reference host allows anonymous capability discovery. Creating or reading
a User requires authentication. A customer-facing registration application
can accept a submission and send a create request with its own service
credential. Give that client a dedicated source, only the Create operation,
and the specific User fields it may submit. The SCIM journal then records
the authenticated component as the actor. The application owns admission,
confirmation of the applicant, and any subsequent activation.
The MariaDB reference-host test demonstrates a quota at the anonymous HTTPS
entry point. Each registration route uses a fixed service identity and its own
quota. The application supplies `active=false` on accepted submissions.
An exhausted quota returns HTTP 429 before the application calls SCIM. The
five-second window in the test is a fixture setting. After the application
confirms the applicant, a separate service identity can activate the user
with PATCH. In the fixture this identity has the Patch operation and write
access to `User.active` in the registration source. The journal records which
service created the user and which service activated it.
[RFC 7644 sections 2.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-2.2)
[and 7.6](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.6).

## Compatibility profiles

A trusted client entry can set `CompatibilityProfile` to `Default`, `Entra` or
`Okta`. Omitting it selects Default. For Entra, explicitly activate the selected
subject in its configured tenant and source after applying the database migrations:

```sh
dotnet run --project samples/Doka.Scim.ReferenceHost -- activate-entra <configured-subject>
```

To inspect the stored approval, use `diagnose-entra <configured-subject>` with
the same local host command. Its JSON reports `ApprovalRequired` or `Active` for
the exact subject, tenant and source. Reading the state preserves its revision.

The activation command checks the current inventory for conflicts
before committing the binding. An Entra client receives HTTP 503 until activation
succeeds. A later write that breaks a rule of the binding receives the error of
that rule, which `ReferenceEntraConflicts.cs` words. The [private Docker provisioning example](Docker/README.md) exercises
the default and activated Entra behavior through HTTPS against MariaDB.

## Database access

The DB account used for provisioning needs access to the SCIM tables and to
any application tables updated by its transactional mappings. Scope runtime
permissions to those tables and operations. Use a separately authorized
identity for schema migrations when the deployment supports that separation.
Apply the same access restrictions to backups containing password verifiers.
The host operator or managed database service owns those grants and backups.
[RFC 7644 section 7.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.7)

## Transport

Expose an HTTPS listener with the host's server certificate. The reference
application checks the negotiated TLS connection before authenticating a client
or serving discovery. A forwarded scheme header alone cannot satisfy that check.
Configure production listeners and firewalls so credentials can only reach a
protected endpoint.

When an upstream service terminates TLS, register an
`IScimProxyTransportAuthority` for the actual deployment. Its decision covers
the upstream TLS policy, the authenticated forwarding peer, the protected
backend path and the provenance of any forwarded facts. It must reject direct
access that bypasses the intended edge. Apply this policy even when the backend
itself runs HTTPS. The [loopback proxy test](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimProxyTransportTests.cs)
uses a one-hop TLS terminator, a pinned backend client certificate and a
freshly generated origin-scheme header. It checks both direct backend bypass
and a forged header sent to the edge over cleartext.

The application owns the `ReferenceContext` and its migrations. The runtime and
design-time factory use the same MariaDB adapter and `Reference_` table prefix.
Inspect the generated migration SQL before applying it to the host database:

```sh
dotnet ef migrations script --context ReferenceContext --project samples/Doka.Scim.ReferenceHost
dotnet ef database update --context ReferenceContext --project samples/Doka.Scim.ReferenceHost
dotnet run --project samples/Doka.Scim.ReferenceHost
```

With the runtime database configuration, run
`dotnet run --project samples/Doka.Scim.ReferenceHost -- diagnose-store`.
The command issues read-only checks and prints one JSON object. Exit code 0
means the configured database accepted a connection and its applied migration
IDs match the migrations shipped in this host. Exit code 1 means the check
found an operational issue. A failed connection reports `reachable: false`
and `Unchecked`. With a working connection, `Pending` reports missing
migrations, `UnrecognizedHistory` reports IDs outside this host version,
and `UnreadableHistory` indicates a failed history read. Check the host
version and migration history before applying any schema changes. A
`Current` result describes migration history. Delivery confirmation is
tracked separately for each application target.

For a lookup by an email-form user name, send the filter in the body of
`POST /scim/v2/Users/.search`. The reference host rejects that filter on
GET with HTTP 403 and SCIM error type `sensitive`. Requesting only the
`id` attribute lets the caller identify an authorized match without
returning the email address. A host with sensitive custom fields can
classify their filter operands through `ScimSearchGrant.RestrictsUriFilter`.
[RFC 7644 section 7.5.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5.2)

A search on Enterprise User `manager.displayName` uses the caller's
configured User read access in the same tenant and source. Reading the
manager name requires access to the User resource type, the `Read`
operation and the User fields `schemas`, `id` and `displayName`. The
employee's Enterprise `manager` and `manager.displayName` field grants
also apply. These rules cover filtered pages and count-only requests.

The sample filters informational ASP.NET Core hosting request logs because
their structured fields and formatted messages include raw query strings.
See [access auditing](../../docs/guides/access-audit.md) for deployment responsibilities
and the [private Docker example](Docker/README.md) for a local provisioning run.

## Search rate

Without further settings a client may send 10 searches at once and 5 more
per second, and the installation 100 at once and 50 more per second; a search
beyond the budget receives HTTP 429. The optional `Scim:SearchRate` section
replaces the `Client` and `Aggregate` budgets, each with `Capacity`,
`Replenishment` and `Period`, for example:

```json
{"Client": {"Capacity": 1000, "Replenishment": 1000, "Period": "00:00:01"}}
```

An omitted budget keeps its default. [ReferenceSearchRate.cs](ReferenceSearchRate.cs)
registers the policy with `AddScimSearchRate`.

## Bulk and page limits

The optional `Scim:Limits` section sets `BulkMaxOperations` (1000),
`BulkMaxPayloadBytes` (10485760), `DefaultPageSize` (100) and `MaxPageSize`
(1000). Discovery publishes the same values, with `filter.maxResults` equal to
`MaxPageSize`, and the provider enforces them; see
[ReferenceLimits.cs](ReferenceLimits.cs).

## Asynchronous requests and security events

Without further settings the host completes every write synchronously and
discovery advertises no `securityEvents`. The optional `Scim:SecurityEvents`
section switches on both capabilities of
[RFC 9967](https://www.rfc-editor.org/rfc/rfc9967.html):

```json
{
  "SigningKey": "/config/set-signing.pem",
  "AsyncRequest": "request",
  "Feeds": [{
    "Id": "directory-events",
    "Client": "subject-issued-to-the-provisioning-client",
    "Endpoint": "https://receiver.example/events",
    "Audience": "https://receiver.example/events",
    "Token": "token-the-receiver-expects"
  }]
}
```

`AsyncRequest` (`request` or `long`) registers the host's asynchronous
authority. A write with `Prefer: respond-async` is then accepted with 202,
`Set-Txn` and a `Location` below `/AsyncResults`; the client that sent it
fetches the signed completion there. A client of another tenant receives 404,
an anonymous caller 401. Each feed serves the channel of one configured
client: changes in that client's tenant and source are pushed as notices of
the changed attributes ([RFC 8935](https://www.rfc-editor.org/rfc/rfc8935.html))
to `Endpoint` with the bearer token. Discovery publishes the effective
`asyncRequest` mode. It lists the event types the feeds deliver to anonymous
callers and to each client whose channel a feed serves. The push and poll
routes below `/Events` answer every HTTP caller with 404; only the host's own
worker publishes.

`SigningKey` names a PEM P-256 private key that signs the completion and feed
SETs. The section also requires `Scim:DataProtection:KeyDirectory`, a durable
directory for the data protection key ring, because accepted requests and
stored SETs are sealed with it. The host trusts the receiver's certificate
through the platform's certificate store. A client with its own
ServiceProviderConfig read list must include `securityEvents` and
`securityEvents.asyncRequest` once asynchronous requests are on; without
them the host cannot describe the active mode to that client and answers its
ServiceProviderConfig request with 404. The
[external tester run](../../eng/external-testers/README.md) and the
[playground](../Doka.Scim.Playground/README.md) use this section in their
extended profile.

## Types with a required extension

`Scim:ConformanceTypes` set to `TestResource` mounts only the `TestResource`
type; set to `true` it mounts two types whose schema extension
is required ([RFC 7643 section 6](https://www.rfc-editor.org/rfc/rfc7643.html#section-6)):
Group with the extension `urn:example:scim:schemas:extension:conformance:2.0:Group`
and its required `costCenter`, and the `TestResource` type that
scim2/test-suite expects at `/TestResources`, described in
[ReferenceConformanceTypes.cs](ReferenceConformanceTypes.cs). A POST without
the required extension returns 400. The setting serves conformance runs; a
client creating groups must then send the extension.

## Search checks at startup

Before the HTTP listener starts, the reference host checks each configured
client whose operations include `Search`. It evaluates the client's configured
tenant, source, field grants and resource types through the same access
resolver used for requests. The check runs locally and issues no search. A
missing dependency for a granted search prevents startup. Its
`InvalidOperationException.Data[typeof(ScimFeatureDiagnostic)]` entry supplies
the feature, state, reason and remedy. A binding limited to reads or writes
requires no search executor. Incoming requests still authenticate with JWT and
apply the current compatibility profile and authorization.

An Entra search binding requires a registered profile verifier at startup.
The host can serve other authorized clients while that connection awaits
activation. Requests on the pending Entra connection receive HTTP 503.
The local activation command takes effect on the running host.

## Password search diagnostics

With the ordinary host configuration, run
`dotnet run --project samples/Doka.Scim.ReferenceHost -- diagnose-password-search`.
The command prints JSON and exits before starting the HTTP listener. The
`missing` array contains stable prerequisite names. Each entry also appears
in `diagnostics` with its reason and the action needed to resolve it.
`CandidateAdmission` means the host needs a scoped authorization and rate policy
via `AddScimSearchRate`. `ConfidentialComparisonIndex` means the EF store
requires a qualified confidential index implementation. The current store
reports this reason even with admission configured. The command performs no
credential lookup and evaluates no individual access grant.

`ComparisonAuthorization` means the HTTP host has no
`ScimSearchRateOptions.CanComparePassword` policy. A registered coordinator
alone cannot authorize an HTTP comparison. The command checks whether the
policy is configured without invoking it.

`CandidateQuotaStorage` identifies a missing `IScimSearchRateStorage`
registration. A gateway can admit an ordinary search while the provider
still needs this storage to charge password comparisons.
`GatewayCandidateOrder` identifies a gateway configured with a budget order
other than `SearchFirst`. Native admission supports the other budget orders.

For an authenticated binding, `ScimSearchHosting.InspectAsync` also reports
`search.collection.<type>.password.eq` when filtering and the dedicated
comparison grant apply to that User-based resource type. Until such an index
exists, the host answers a password filter in a search body with HTTP 400
`invalidFilter`, and one in a query string with HTTP 403. A missing comparison
index leaves ordinary collection search available and allows the host's
ordinary search validation to pass.
