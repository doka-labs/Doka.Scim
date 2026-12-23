# Authenticate clients and select their tenant

This guide connects the host's authentication schemes to the channels of its
provisioning clients. [Transport and client
authentication](../reference/client-authentication.md) lists the checks the
provider applies to every request.

## Choose the client authentication

The host authenticates the provisioning client independently of any password it
assigns to a User. Choose a client authentication method appropriate to the
deployment, including asymmetric credentials where feasible.

Run `UseScimTransportSecurity()` before authentication. The operator controls
certificate trust, client registration, key access and rotation. [RFC 7643
section 9.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-9.2)

Name the accepted schemes in `ScimServiceCapabilities`, because the provider
does not know which scheme the host uses.

## Connect Microsoft Entra ID and Okta

Give each provisioning service a channel of its own, with its own caller match
and grants, and select its compatibility profile on the channel:

- For Microsoft Entra ID, set `CompatibilityProfile =
  ScimCompatibilityProfile.Entra` and activate the connection after its
  inventory scan; see [Activate the Entra profile of a
  connection](entra-profile.md).
- For Okta, set `CompatibilityProfile = ScimCompatibilityProfile.Okta`. Set
  `AcceptBasicAuthentication` as well when Okta connects with HTTP Basic.

Several channels that write the same field need a rank per field; see
[D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md).

## Authenticate with mutual TLS

For direct mutual TLS, configure the SCIM listener to require a client
certificate. The host validates the TLS peer and maps the accepted credential to
an application principal before the SCIM endpoint executes. The caller match of
a channel then maps that principal to its channel with the channel's tenant and
field permissions. [RFC 7644 section
2](https://www.rfc-editor.org/rfc/rfc7644.html#section-2)

Behind a proxy the peer certificate identifies the proxy; see [Host the provider
behind a reverse
proxy](hosting-behind-a-proxy.md#identify-the-client-of-a-mutual-tls-connection).

## Accept a browser session for reads

For browser-based read access, a host can authenticate an HTTPS session cookie
before dispatching to SCIM. The cookie scheme is an additional scheme beside the
default HTTP challenge scheme. Issue a nonpersistent Secure, HttpOnly cookie and
bound the lifetime of the protected authentication ticket on the server. The
authenticated principal still needs the schema and field grants for the request.
Cookie-authenticated writes also require the host's antiforgery protection. [RFC
7644 sections 2 and
7.4](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.4)

## Select the tenant of a request

A host serving several tenants can expose a tenant in a route prefix, a
configured subdomain, or a request header. The host resolves that selector
against the authenticated caller's allowed tenant and source bindings. For
example, a caller granted north and south can select either inventory.

Reject a selection outside those grants and resolve competing selectors
according to an explicit host policy. Supply the selected binding's configured
public base URI to provisioning and discovery so that resource locations and
advertised capabilities refer to the same binding. [RFC 7644 section
6.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-6.1)

## Narrow discovery per caller

Register the host authentication scheme and the channels. Register a scoped
`IScimDiscoveryAccessResolver` to narrow what a caller discovers. Map the
discovery endpoints on the public SCIM base path.

```csharp
builder.Services.AddScoped<IScimDiscoveryAccessResolver, TenantDiscoveryAccessResolver>();
// The application registers its authentication scheme and channels before building the host.
var app = builder.Build();
app.UseAuthentication();
app.MapGroup("/scim/v2").MapScimDiscovery();
```

The host resolver maps the authenticated principal and requested discovery
endpoint to one authorized tenant and provisioning source. A view of another
tenant than the caller's channel counts as no view.

It returns a `ScimDiscoveryAccess` with that scope's trusted external base URI,
visible schemas, canonical attribute-path grants, installed resource types, and
externally shareable capability snapshot. Return null if the mapping is
ambiguous or unauthorized.
