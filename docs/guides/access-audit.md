# Audit access to SCIM endpoints

Register a trusted `IScimAccessAudit` consumer to observe every access that the
provider serves, sends or executes. `Origin` says where an access was observed:

| Origin | One observation for |
| --- | --- |
| `Request` | Each request to an endpoint of `MapScimProvider` or of the individual resource, search, discovery, schema, Bulk, asynchronous result and SET route registrations |
| `Delivery` | Each push attempt (`Push`) and each poll that this provider sends to a source (`Collect`) |
| `File` | Each SCIM operation of a file channel run |
| `Local` | Each call of the host to `IScimResourceService` or to the identity search in its own process |

An access inside another one is not observed again. A write that the
asynchronous worker executes later belongs to the request that was accepted,
and the change journal records its effect. A local call carries no HTTP
identity, so `Authenticated` is false; actor, tenant and source come from the
scope of the call. `HttpStatus` is set only where a response was prepared or
received. A push that found no event sends nothing and is not observed.

The consumer receives a server timestamp, an operation category, the observed
HTTP outcome and a server-issued correlation ID. It also receives the
authentication state and the available trusted actor, tenant and source. An
unidentified caller produces no invented identity or inventory. A concealed or
nonexistent resource is reported as unavailable. The observation omits raw
request targets, filter expressions, credentials, resource IDs, attribute
values and response bodies.

A search across resource types records the trusted actor, tenant and source once
the accessible types agree on the read context. A later search configuration
failure retains this attribution. Conflicting contexts leave these fields empty.

Discovery and Bulk record the tenant and source supplied by the discovery grant.
This grant contains no actor identifier, so the actor field stays empty. An
asynchronous result lookup records the execution authority's identification of
the caller. Query parameters cannot supply these identities.

Collection and root queries report the operation category `Search` for GET and
HEAD, as do requests to a mapped `/.search` endpoint. A GET for an individual
resource reports `Get`. A POST creating a resource on the same collection
reports `Post`. The category comes from the registered endpoint and HTTP method,
so the consumer can count searches without collecting query strings or attribute
values.

Single-resource writes can carry a separate local resource effect. Committed
identifies a completed resource mutation. NoChange identifies an authorized
write that changed nothing in the resource. The revision a channel sees is no
sign of that, because it stays the same when only fields change that the channel
cannot read. A completed database rollback can be
reported even when HTTP returns an error. Cancellation or an exception while
commit is in progress leaves the transaction result unknown unless the
transaction owner supplies positive evidence. ResponsePrepared means the
provider prepared an HTTP response. Accepted records an asynchronous acceptance.
Neither value establishes a later effect at a remote recipient.

Host middleware can set a trusted `ScimRequestCorrelation` feature before
routing or observe the provider-issued correlation during a callback. Generate
this value on the trusted server. Forwarded query parameters, bearer tokens and
unvalidated request identifiers are unsuitable correlation sources.

An authorized synchronous POST, PUT or PATCH can commit just as the
application withdraws a field grant. Before releasing the resource or its
ETag, the provider checks the response authorization again. A changed
projection can therefore produce HTTP 503 with a committed resource effect
in the audit. A changed subject binding on `/Me` can produce HTTP 404.
Use the journal and the caller's current authorized view to reconcile the
write before issuing another create.

The host owns the consumer's credentials, authorization, encrypted transport
and persistence, retention and incident handling. The provider awaits the
consumer. A failed consumer does not change the access. It produces log event
1600, which contains only the correlation ID. Replacing a successful write
response after an audit sink failure would obscure the actual committed state.
A deployment that must decline certain requests during audit outages needs an
admission policy at the trusted host boundary. Test that policy against its
actual storage and failure modes.

Authentication middleware, the reverse proxy and external control or telemetry
services own the decisions they make before or outside the provider. Correlate
their separately authorized evidence where appropriate. The [resource change
journal](../reference/change-journal.md) records committed resource revisions
within the database transaction and has its own field-release and retention
policy.

ASP.NET Core's Hosting.Diagnostics informational request-start and request-finish
events include the query string. A rejected SCIM query can therefore reach
host logs before provider auditing protects its own fields. The reference host
sets Microsoft.AspNetCore.Hosting.Diagnostics to Warning. Hosts collecting
request logs at a proxy, through HTTP logging middleware or through a telemetry
exporter must verify redaction at each configured sink.
