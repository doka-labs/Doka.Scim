# Allow private caching of resource responses

The default resource response sends `Cache-Control: no-store`. A host can opt a
specific authenticated connection into private caching by assigning
`ScimProvisioningAccess.PrivateResponseCache` in its access resolver.

## Assign the cache policy

Pass the current trusted authorization and disclosure generation and an
allowlist predicate over schema IDs and canonical attribute paths. Add any
further HTTP header names that select a representation. The host must advance
the generation when independent object, credential-disclosure or upstream policy
changes alter what this connection may receive. A resolver that cannot supply
that guarantee should leave the property unset. Revalidation cannot erase an
earlier copy already held by the client.

For example, this policy approves the required resource identifiers and the User
login name. The resolver has verified the authentication and grant generation of
the connection. Default projections with other fields retain `no-store`.

```csharp
PrivateResponseCache = new ScimPrivateResponseCache(
    currentGrantGeneration,
    (schema, field) => schema == ScimIdentitySchemas.User.Id
        && field is "schemas" or "id" or "userName",
    "X-Organization")
```

## Check the responses

A direct resource GET, HEAD or 304 whose entire projected document qualifies
sends `private, no-cache, no-transform`. Every reuse requires revalidation.
Authorization, source isolation and field selection run even when the request
supplies an entity tag.

Approved complex fields also require approval of every returned child. Protected
schema fields, including returnable credentials, remain ineligible. Cache keys
vary on Accept, Accept-Encoding, Authorization, Cookie and the additional
configured headers.

Writes, errors, collection results and alias reads retain the default. A
host-supplied Cache-Control header before request dispatch also keeps the
conservative behavior.

See [HTTP caching
directives](https://www.rfc-editor.org/rfc/rfc9111.html#section-5.2.2) and [304
response metadata](https://www.rfc-editor.org/rfc/rfc9110.html#section-15.4.5).

A shared cache in front of the host needs a check of its own; see [Host the
provider behind a reverse
proxy](hosting-behind-a-proxy.md#verify-conditions-through-a-shared-cache).
