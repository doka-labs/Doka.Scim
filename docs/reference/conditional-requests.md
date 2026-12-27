# Entity tags and conditional requests

This reference describes the entity tags of resource responses, the
preconditions of writes and the evidence that confirms a repeated write.

## Write preconditions

By default, PUT, PATCH and DELETE do not require `If-Match`, so clients that
never send a precondition keep working. Such a client can overwrite a change
made after its last read. A request that does carry `If-Match` is still
evaluated: a version that no longer matches returns HTTP 412 and changes
nothing. The one exception is a repetition the provider can prove already
applied, see [Repeats of a conditional
write](#repeats-of-a-conditional-write). [RFC 7644 section
3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14)

`RequireIfMatch` on the channel, or `ScimProvisioningAccess.RequireIfMatch` for
one operation, requires a version precondition on PUT, PATCH and DELETE of an
existing resource. The request must carry `If-Match` with at least one entity
tag. A missing header or `If-Match: *` alone, which only asks whether the
resource exists, returns HTTP 428 with `Cache-Control: no-store` and no change.
Clients that send no precondition cannot write under this policy. It applies to
individual HTTP operations, not to the `version` of Bulk operations. [RFC 6585
section 3](https://www.rfc-editor.org/rfc/rfc6585#section-3)

### Date preconditions

To use date preconditions, the host can supply `RepresentationLastModified` for
the selected representation. The clock must cover every change affecting the
representation, including changes to disclosed fields and rights. A resource's
modification timestamp alone does not establish that guarantee. See [RFC 9110,
section 13.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1) and [RFC
7644, section 3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14).

GET and HEAD responses then carry the time as `Last-Modified`, as do POST and
PATCH responses with a body. A PUT response does not, see [Validators after a
PUT](#validators-after-a-put). A client reads the resource before it sends a
date precondition that follows a PUT.

## Entity tag of a representation

The HTTP validator combines the revision of an [independent release
policy](#revision-of-a-release-policy) with the authorized projection,
representation media type, trusted service address and committed resource token.
The same discriminator enters SQL filtering and sorting on `meta.version`,
including for object-specific field grants.

A detected policy change while preparing a response prevents a successful
revalidation. Both the standard no-store policy and the opt-in private cache
policy check current authorization first. A signed completion containing a
redacted credential representation uses its own validator when an independently
authorized direct read can contain the credential.

Because the validator belongs to the representation, a conditional request
carries the entity tag of the same representation: `If-Match` with the tag of
another projection receives HTTP 412, and `If-None-Match` with it receives the
representation instead of HTTP 304.
[D-009](../decisions/D-009-version-each-authorized-representation.md) records
why the provider versions each authorized representation instead of each
revision.

The answer to a search on a resource collection, the root or `/.search` carries
no `ETag`. The `meta.version` of an element belongs to that resource and never
matches the list. A GET with it in `If-None-Match` receives the list. A GET with
it in `If-Match` receives HTTP 412.

Individual GET and HEAD requests resolve the object grant again after the
resource read. A changed representation grant yields 503 before conditional
headers are evaluated. A retry selects the fields and ETag for the current
grant. If the object is no longer visible or the direct /Me binding has moved,
the default response is 404. The host resolver must expose current grants and
alias bindings on repeated calls within a request.

## Revision of a release policy

An application that supplies `IScimDeviceCredentialDisclosure` or
`IScimCustomFieldDisclosure` must identify the effective release policy in
`GetRevision(scope)`. The revision is a nonsecret, replica-consistent generation
that covers every object and protected field in the actor's tenant/source scope.
An immutable policy can use a fixed, versioned identifier.

The host advances the generation atomically with any change to the decisions it
covers. The revision and the decisions stay consistent for the entire operation,
including cursor navigation and write preconditions. For example, a host can
load both from one immutable authorization snapshot in request-scoped DI.
Restoring an old database or policy must preserve these generation guarantees.

An alternate `IScimSearchConsistency` still has to reapply current independent
disclosure permissions to stored snapshot bytes. A stamped validator can
identify a changed representation only when the underlying view obeys that
release contract. Protected attribute contents never enter the policy stamp.
[RFC 9110 section
8.8.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-8.8.1) / [RFC 7643
section 3.1](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.1)

## Validators after a PUT

Two binding RFCs contradict each other after a PUT whose stored representation
differs from the received body, for example because the provider canonicalized a
value. [RFC 7644 section
3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14) says: "When
supported, SCIM ETags MUST be specified as an HTTP header". [RFC 9110 section
9.3.4](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.4) restricts
validator fields such as ETag or Last-Modified in a successful response to PUT.
An origin server "MUST NOT send" one unless the representation data "was saved
without any transformation applied to the content".

The contradiction concerns only `ETag`. By default the provider follows the SCIM
rule, and every successful PUT response carries `ETag`. This default is meant
for SCIM clients. A generic HTTP client that takes `ETag` as proof of unchanged
storage could keep its sent body as the current representation. A host with such
clients registers the HTTP rule:

```csharp
builder.Services.AddSingleton(
    new ScimPutValidatorOptions { Rule = ScimPutValidatorRule.Rfc9110UntransformedOnly });
```

No SCIM RFC requires `Last-Modified`, so RFC 9110 decides it under both rules.

| Response to a PUT | `ETag`, default | `ETag`, HTTP rule | `Last-Modified`, both rules |
| --- | --- | --- | --- |
| SCIM resource route | Sent | Not sent | Not sent |
| `ScimRepresentationWriter.WritePutAsync` with identical received and stored bytes | Sent | Sent | Sent when the caller passes a time |
| `ScimRepresentationWriter.WritePutAsync` with different bytes | Sent | Not sent | Not sent |

The SCIM resource routes parse and canonicalize every resource and have no proof
that it was stored unchanged. After a PUT the writer removes a `Last-Modified`
that is already in the response headers, because it can describe the
representation before the write. In every case `meta.version` stays in the body.
[D-037](../decisions/D-037-confirm-proven-repeats-of-conditional-writes.md)
records the decision.

## Repeats of a conditional write

A client that does not know the outcome of a conditional PUT or PATCH can send
the same request with its original precondition again. If that validator still
matches, the provider evaluates the write normally. When it no longer holds, the
provider can answer with the original success. It does so only if the host
identified the write and the stored evidence confirms exactly that write under
the current authorization. A newly intended change uses the current
representation and its validator. [RFC 9110 section
13.1.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.1)

### Identity of a logical write

The provisioning access resolver sets `ScimProvisioningAccess.LogicalWrite` to a
`ScimLogicalWriteIdentity`. It supplies the same identity for the original
request and for its repetition.

- The operation identifier distinguishes independent requests, even if they have
  identical bodies.
- The client incarnation distinguishes renewed or reassigned identities.
- The authorization revision covers effective object, relationship and field
  rights, mapping policy and the response contract.

All three values must be non-blank; an identity with a blank value counts as no
identity. The host can derive this identity from a trusted integration envelope.
A client-supplied retry header alone does not establish it.

### Stored evidence

With a bound identity, a PUT or PATCH that changes the resource under `If-Match`
or `If-Unmodified-Since` stores evidence of that write. So does a Bulk PUT or
PATCH that names a `version`. A date precondition takes part only when the host
supplies `RepresentationLastModified`.

The provider seals the evidence with ASP.NET Core Data Protection in the same
journal row and transaction as the change. Hosts using the standalone routes
register Data Protection; multiple instances serving the same inventory share
its application discriminator and protected key ring.

The journal stores an authenticated encrypted commitment. The commitment binds
the request bytes, conditions, logical identity, source, resource, journal
operation, revision and selected representation. Each Bulk operation is bound to
its original position. A worker also checks the identity captured when it
accepted an asynchronous request.

[ASP.NET Core Data Protection
configuration](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0)

### Answer to a repetition

A repetition is confirmed only if the latest committed change of the resource
verifies. The single request returns HTTP 200 with the same body, or HTTP 204
for a PATCH under `PreferNoContentForPatch` without `attributes`. The Bulk
operation returns the same result with its `version`.

The PUT validator rules of the original response apply as well. The repetition
changes nothing. It adds no journal entry and no delivery message for the
resource. An asynchronously accepted repetition is an operation of its own with
a new transaction, so it can produce another completion.

Without that evidence the repetition is an ordinary failed precondition. The
provider returns HTTP 412 with the detail `A request precondition was not met.`
and no `scimType`. This happens when the host supplied no identity for the
original write or for the repetition, or when the operation identifier differs.
Inside Bulk the operation carries this error as its own result.

A changed request encoding can conservatively yield 412. A purged proof yields
412 as well. A failed If-None-Match remains a failure.

Evidence that exists but cannot be authenticated is neither a success nor a
failed precondition. After the Data Protection key ring that sealed it is lost,
the repetition returns HTTP 503 with the detail `Conditional write evidence
protection is unavailable.` and no `scimType`. Inside Bulk only the affected
operation carries the 503. The resource, the journal and the delivery messages
stay as they were.

### Strict preconditions

`StrictWritePreconditions` on the grant answers 412 even when the evidence
proves the same write. A write committed while the setting is on stores no
evidence, so its repetition stays a 412 after the setting is turned off again.

### Requests that are never confirmed

DELETE is never confirmed. A repeated DELETE of a removed resource returns HTTP
404 as a single request and as a Bulk operation. A DELETE with an obsolete
precondition returns 412 and keeps the resource. Individual POST requests are
not confirmed either: they target a collection or an unbound subject, and they
use their regular creation and uniqueness checks. See [RFC 7644, section
3.6](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.6) and [RFC 9110,
section 13.2.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.2.1).

### Protected values

For requests or selected responses containing protected attributes, the host can
supply `ProtectedWriteCommitment`. Its callback receives a transient SHA-256
digest and returns a deterministic MAC of at least 32 bytes. The MAC uses a
dedicated key held independently of the Data Protection key ring. The journal
only stores the outer encrypted evidence.

A deployment with the journal and the Data Protection keys alone therefore
cannot test candidate secret values against this evidence. Without the host
commitment, a private write proceeds under its normal checks and creates no
confirmation proof for those values. An unavailable or malformed configured
commitment must fail the operation before commit.
