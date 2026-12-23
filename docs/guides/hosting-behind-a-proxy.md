# Host the provider behind a reverse proxy

This guide configures a host whose TLS connections end at a reverse proxy.

## Confirm the protected path

A host that terminates TLS outside the process registers an
`IScimProxyTransportAuthority` that confirms the protected path. In proxy
deployments, bind transport attestations to the trusted forwarding peer.

```csharp
builder.Services.AddSingleton<IScimProxyTransportAuthority, ApplicationProxyAuthority>();
```

Requests the authority does not confirm are refused; see [Transport
security](../reference/client-authentication.md#transport-security).

## Verify the TLS versions of the listener

Configure TLS on the listener that accepts the provisioning client's connection.
RFC 7644 requires server support for TLS 1.2 and permits additional secure
transports. In deployments offering TLS 1.3, verify both versions at that
listener. Behind a reverse proxy the public TLS policy belongs to the proxy.
[RFC 7644 section 7.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.2)

## Identify the client of a mutual TLS connection

With TLS termination at a reverse proxy, the backend peer certificate identifies
the proxy. The host needs a separate trusted binding for the original
provisioning client.

## Set the public service address

Set `ScimChannelsBuilder.ServiceBase` to the public HTTPS address of the mounted
endpoints. [Service address](../reference/routes.md#service-address) describes
what depends on it.

## Align the limits of the proxy

Set the body limit of the proxy to at least the published `bulk.maxPayloadSize`.
The application sees neither that limit nor the proxy's limits for headers and
the request target; see [Request limits](../reference/request-limits.md).

## Verify conditions through a shared cache

When a reverse proxy enables a shared cache, verify that it preserves client
conditions on this route. nginx with `proxy_cache` ordinarily removes
`If-None-Match` on upstream requests. The integration probe enables upstream
forwarding explicitly, then checks the sequence 200, 304 and 200 after a host
grant revision changes. All three are shared-cache misses.

Verify each conditional operation used by your own proxy route, including
mutation preconditions. See the [nginx proxy
module](https://nginx.org/en/docs/http/ngx_http_proxy_module.html#proxy_set_header).
