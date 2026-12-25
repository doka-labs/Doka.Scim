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
  `AcceptBasicAuthentication` as well when Okta connects with HTTP Basic. Every
  HTTP 401 of a SCIM route then names Basic next to the host's challenges.

Several channels that write the same field need a rank per field; see
[D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md).

### Match the caller of the service

`ScimChannelCallerMatch.ByIssuer(issuer, claimType, claimValue)` compares one
claim of the validated token. Which claim identifies the service depends on who
issues the token:

| Token or credentials | Issuer | Claim | Caller match |
| --- | --- | --- | --- |
| Token of your own authorization server, which Entra and Okta obtain for the connection | your server | the client claim of your server, such as `client_id` or `azp` | `ByIssuer` |
| Okta-issued token, only when Okta is your authorization server | `https://{yourOktaDomain}/oauth2/{authorizationServerId}` | `cid`, the client ID | `ByIssuer` |
| Entra-issued v1.0 token | `https://sts.windows.net/{tenantId}/` | `appid`, the ID of the calling application | `ByIssuer` |
| Entra-issued v2.0 token | `https://login.microsoftonline.com/{tenantId}/v2.0` | `azp`, the ID of the calling application | `ByIssuer` |
| HTTP Basic of an Okta connection | - | the claim your Basic handler adds for the account | `ByScheme` |

Check these points before you choose:

- Entra sends a token of its own when the secret token of the connection stays
  empty. Microsoft documents this for tests and advises against it in
  production. All custom applications then share one audience, so the audience
  does not identify a customer. The issuer names the tenant. [Entra SCIM
  tutorial](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups),
  [Entra access token
  claims](https://learn.microsoft.com/en-us/entra/identity-platform/access-token-claims-reference)
- An Okta provisioning connection authenticates with OAuth 2.0 against the
  authorization server of your application, with Basic, or with a header value.
  It does not present an Okta-issued token on its own. [Okta SCIM
  preparation](https://developer.okta.com/docs/guides/scim-provisioning-integration-prepare/main/),
  [Okta access
  tokens](https://developer.okta.com/docs/api/openapi/okta-oauth/guides/overview/)

### Behavior that a profile changes

Without a profile, the provider follows the RFCs. A profile changes only the
behavior below, and only for its channel:

| Behavior | `Default` | `Entra` | `Okta` |
| --- | --- | --- | --- |
| Email, `ims`, `type` and reference values | [normal form](../reference/attribute-values.md) | stored as sent | normal form |
| `password` in a create request | stored under the password rules | stored under the password rules | [ignored](../reference/attribute-values.md#password-in-an-okta-create-request) |
| `"True"` or `"False"` for `active` in a PATCH | 400 `invalidValue` | read as a boolean | 400 `invalidValue` |
| `manager` in a PATCH as a plain identifier, a list or without the schema URN | 400 | accepted | 400 |
| PATCH `remove` of `members` with a `value` list | removes all members | removes the listed members | removes all members |
| Filter `emails[type eq "work"].value eq "..."` | 400 `invalidFilter` | accepted | 400 `invalidFilter` |
| GET filter that compares `userName` or an email with `eq` | [403 `sensitive`](../reference/search.md) | accepted | accepted |
| HTTP Basic through `AcceptBasicAuthentication` | the host start fails | the host start fails | accepted |
| Unique group names, one work email per user | not checked | [checked after the activation](entra-profile.md#check-the-enforced-rules) | not checked |

[D-004](../decisions/D-004-select-client-conventions-per-connection.md) and
[D-027](../decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
give the reasons.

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
