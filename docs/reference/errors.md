# Failures and unconfirmed writes

This reference describes the responses to failures that are not caused by the
content of a request. It also describes how a client or host establishes the
outcome of a write. [Transactions and retries](transactions.md) describes which
failures the provider repeats itself.

## Database failures

A database failure other than a recognized conflict returns a SCIM error with
HTTP 500 and no `scimType` when it reaches the provider before the response
starts; the detail names no database text. A resource request reports that the
operation could not be confirmed. Inside Bulk, a failed operation receives this
error as its own result and the other operations keep theirs.

A failure outside every operation, such as while accepting an asynchronous Bulk
request, fails the whole Bulk request the same way. The outcome is unknown; its
reconciliation is described under [Unconfirmed writes](#unconfirmed-writes).
[RFC 7644 section
3.12](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12)

## Other failures

Every other exception that reaches a provider endpoint before the response
starts returns HTTP 500 with `Cache-Control: no-store`. This includes an
exception from the host's resolvers or resource service. The detail of the SCIM
error is `The request could not be completed.`; the response names neither the
exception type nor its message. The provider logs the failure with event ID 1601
and the exception. Two cases keep their own handling: a cancellation of the
client's own request, and the server's rejection of the connection's framing,
such as a request body slower than the minimum rate. [RFC 7644 section
3.12](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12)

## Unreadable required extension

A resource type can mark an extension as required. The provisioning access a
host resolver returns may read the resource type but not such an extension
schema. Every request on that resource type, including a search and a Bulk
operation, then returns HTTP 503 and writes nothing. The detail is `The
configured access to this resource type is unavailable.`, without a `scimType`.
The provider logs event ID 1603 with the resource type and the extension. The
host has to grant read access to the required extension wherever the resource
type is readable. [RFC 7643 section
6](https://www.rfc-editor.org/rfc/rfc7643.html#section-6)

## Unconfirmed writes

Concurrent membership writes can contend for database locks even across tenant
or source boundaries. A recognized database conflict during EF commit yields a
SCIM 503.

A host observing `ScimTransactionEvidence` sees `Unknown` when the commit call
did not confirm the outcome. A callback can fail after the database applied the
write. A confirmed rollback before commit is recorded as `RolledBack`.

A host uses a fresh context and checks the operation's durable evidence before
it repeats any effect. For a versioned resource, it re-reads the resource with
current authorization and uses its expected version for a further conditional
write. A client repeats the original conditional request as described under
[Repeats of a conditional
write](conditional-requests.md#repeats-of-a-conditional-write).
