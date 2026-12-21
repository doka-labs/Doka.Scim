# Test the application against an isolated host

Use the .NET 10 package `Doka.Scim.Testing` in application integration tests. Start an isolated Kestrel
instance with `ScimTestHost.StartAsync(configureServices, configurePipeline, cancellationToken)`. The host
listens on a loopback port over plain HTTP, without TLS. Every SCIM endpoint refuses a connection without TLS
with HTTP 403, also when the pipeline does not call `UseScimTransportSecurity()`. Register
an `IScimProxyTransportAuthority` in the test services that accepts the loopback connection, or test the
production TLS path with a host of your own that listens over HTTPS. Supply the application's own
authentication, channels, optional access resolver, database and SCIM route registrations. Allocate a separate database
or schema per test. The test owns credentials and the lifetime of externally supplied connections.

`ScimTestRequests.User()` creates a synthetic User with a unique userName. Pass it to
`ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users", UriKind.Relative), user)`.
Send the authenticated request through `host.Client` and use
`ScimTestRequests.ReadAsync(response, HttpStatusCode.Created, cancellationToken)` to check the HTTP result.
Open a new scope through `host.Services.CreateAsyncScope()` to assert the committed local account,
field ownership and effective rights. Dispose the host with `await using`.
