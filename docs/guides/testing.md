# Test the application against an isolated host

Use the .NET 10 package `Doka.Scim.Testing` in application integration tests. Start an isolated Kestrel
instance with `ScimTestHost.StartAsync(configureServices, configurePipeline, cancellationToken)`. The host
listens on a loopback port over plain HTTP, without TLS. A pipeline that calls `UseScimTransportSecurity()`
therefore answers every test request with HTTP 403 before authentication; leave that middleware out of the
test pipeline, or test the production TLS path with a host of your own that listens over HTTPS. Supply the application's own
authentication, access resolver, database and SCIM route registrations. Allocate a separate database
or schema per test. The test owns credentials and the lifetime of externally supplied connections.

`ScimTestRequests.User()` creates a synthetic User with a unique userName. Pass it to
`ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users", UriKind.Relative), user)`.
Send the authenticated request through `host.Client` and use
`ScimTestRequests.ReadAsync(response, HttpStatusCode.Created, cancellationToken)` to check the HTTP result.
Open a new scope through `host.Services.CreateAsyncScope()` to assert the committed local account,
field ownership and effective rights. Dispose the host with `await using`.
