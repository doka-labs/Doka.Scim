# Transport and client authentication

This reference describes which requests a SCIM endpoint accepts before it
authorizes an operation. [Authenticate clients and select their
tenant](../guides/clients-and-tenants.md) shows how a host sets up its schemes.

## Transport security

`UseScimTransportSecurity()` accepts a request that arrived over a direct TLS
1.2 or TLS 1.3 handshake. When the host registers an
`IScimProxyTransportAuthority`, it also accepts a request that authority
confirms.

The middleware answers every other request before authentication with HTTP 403,
`Cache-Control: no-store` and a SCIM error that names only the requirement.
Running the middleware before authentication refuses such requests before any
credential is read.

Every SCIM route, from `MapScimProvider` and from the entry points that map a
single feature, applies the same check even without the middleware. None of them
can switch it off, because RFC 7644 section 7.2 says service providers MUST
require transport-layer security. [RFC 7644 section
7.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.2)

Without the middleware, the push and poll routes of security events answer an
unprotected connection with HTTP 404 and `Cache-Control: no-store`. All other
SCIM routes answer it with the same HTTP 403 response as the middleware.

## Credentials

On every SCIM endpoint the provider also checks the credentials an authenticated
request presents.

- A bearer token must carry `iss`, `aud` and an `exp` claim that lies in the
  future, allowing five minutes of clock skew. A token whose issuer states that
  no client authentication took place is refused; Microsoft Entra states this
  with `appidacr` or `azpacr` set to `0`.
- HTTP Basic authentication is refused unless the caller's channel uses the Okta
  profile and sets `AcceptBasicAuthentication`, since Okta offers Basic
  authentication for its SCIM connections.

A refused request gets the host's challenge with HTTP 401 and a SCIM error. When
at least one SCIM channel sets `AcceptBasicAuthentication`, every HTTP 401 of a
SCIM route also names `Basic realm="SCIM", charset="UTF-8"` in
`WWW-Authenticate`. The host's own challenges stay, and a host challenge that
already names Basic is not repeated. REST routes accept no Basic authentication
and do not name it. [RFC 7617 section
2](https://www.rfc-editor.org/rfc/rfc7617.html#section-2), [RFC
7644 sections 2, 2.1 and
7.4](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.4), [RFC 7521 section
5.2](https://www.rfc-editor.org/rfc/rfc7521.html#section-5.2)

## Channel of a caller

The channels authorize every operation and discovery; a registered
`IScimProvisioningAccessResolver` or `IScimDiscoveryAccessResolver` is optional
and may only narrow them
([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).
A request whose caller matches more than one channel, matches none, or maps to a
channel of another kind receives HTTP 403. The provider logs warning event 4040,
4041 or 4042 with the channel ids but no caller data.

Settings of a single operation that a channel does not carry come from the
`IScimProvisioningAccessResolver`. Examples are a `ScimSearchGrant` with its
search options, `ScimProvisioningAccess.LogicalWrite` and
`ScimProvisioningAccess.PrivateResponseCache`; a host without one keeps the
defaults.
