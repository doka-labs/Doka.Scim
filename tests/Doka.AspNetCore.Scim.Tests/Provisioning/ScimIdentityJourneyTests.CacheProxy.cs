using System.Diagnostics;
using System.IO;
using System.Net.Sockets;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string TemporaryUser = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"temporary","displayName":"first"}""";

    private static readonly Uri s_rewrittenMount = new("http://cache-proof.local/tenants/north/scim/v2/");

    private static readonly Uri s_canonicalMount = new("http://cache-proof.local/scim/v2/");

    private string SharedProxyRoutes => $$"""
        location / {
            proxy_cache scim;
            proxy_cache_valid 200 1m;
            proxy_set_header Authorization "Bearer cache";
            proxy_set_header If-None-Match $http_if_none_match;
            proxy_pass {{App.Urls.Single()}};
            add_header X-Test-Cache-Status $upstream_cache_status always;
        }
        """;

    private string RewrittenPrefixRoutes => $$"""
        location /tenants/north/scim/v2/ {
            proxy_pass {{App.Urls.Single()}}/custom/;
        }
        """;

    private string TemporaryRedirectRoutes => $$"""
        location /scim/v2/ {
            return 307 http://cache-proof.local/temporary$request_uri;
        }
        location /temporary/scim/v2/ {
            proxy_pass {{App.Urls.Single()}}/scim/v2/;
        }
        """;

    [Fact]
    public async Task GetThroughSharedProxy_PrivateRepresentation_IsNotStoredByTheProxy()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateProxyUserAsync(cancellationToken);

        await WithProxyAsync(
            SharedProxyRoutes,
            async client =>
            {
                // Act
                using var first = await client.GetAsync(new Uri(target, UriKind.Relative), cancellationToken);

                // Assert
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
                Assert.True(
                    Assert.IsType<CacheControlHeaderValue>(first.Headers.CacheControl, exactMatch: false)
                        .Private);

                Assert.True(first.Headers.CacheControl.NoCache);
                Assert.Equal("MISS", Assert.Single(first.Headers.GetValues("X-Test-Cache-Status")));
            },
            cancellationToken);
    }

    [Fact]
    public async Task GetThroughSharedProxy_CurrentValidator_RevalidatesAtTheOriginWithoutBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateProxyUserAsync(cancellationToken);

        await WithProxyAsync(
            SharedProxyRoutes,
            async client =>
            {
                using var first = await client.GetAsync(new Uri(target, UriKind.Relative), cancellationToken);
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(target, UriKind.Relative));
                request.Headers.IfNoneMatch.Add(
                    first.Headers.ETag ?? throw new InvalidOperationException("The first read has no validator."));

                // Act
                using var second = await client.SendAsync(request, cancellationToken);

                // Assert
                Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
                Assert.True(
                    Assert.IsType<CacheControlHeaderValue>(second.Headers.CacheControl, exactMatch: false)
                        .Private);

                Assert.Contains("Authorization", second.Headers.Vary);
                Assert.Equal("MISS", Assert.Single(second.Headers.GetValues("X-Test-Cache-Status")));
                Assert.Empty(await second.Content.ReadAsByteArrayAsync(cancellationToken));
            },
            cancellationToken);
    }

    [Fact]
    public async Task GetThroughSharedProxy_ChangedCacheRevision_ReturnsTheBodyUnderANewValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateProxyUserAsync(cancellationToken);

        await WithProxyAsync(
            SharedProxyRoutes,
            async client =>
            {
                using var first = await client.GetAsync(new Uri(target, UriKind.Relative), cancellationToken);
                App.Services.GetRequiredService<Access>()
                    .CacheRevision = "changed";

                using var recheck = new HttpRequestMessage(HttpMethod.Get, new Uri(target, UriKind.Relative));
                recheck.Headers.IfNoneMatch.Add(
                    first.Headers.ETag ?? throw new InvalidOperationException("The first read has no validator."));

                // Act
                using var changed = await client.SendAsync(recheck, cancellationToken);

                // Assert
                Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
                Assert.NotEqual(first.Headers.ETag, changed.Headers.ETag);
                Assert.Equal("MISS", Assert.Single(changed.Headers.GetValues("X-Test-Cache-Status")));
            },
            cancellationToken);
    }

    private async Task<string> CreateProxyUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"proxy"}""",
            cancellationToken);

        using var body = await ReadAsync(created, cancellationToken);

        return "scim/v2/Users/"
            + body
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    [Fact]
    public async Task GetResourceTypeThroughRewrittenPrefix_PublishedDescriptor_UsesThePublicLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseRewrittenMount();
        var descriptorUri = new Uri(s_rewrittenMount, "ResourceTypes/Asset");

        await WithProxyAsync(
            RewrittenPrefixRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");

                // Act
                using var discovery = await client.GetAsync(descriptorUri, cancellationToken);

                // Assert
                Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
                using var descriptor = await ReadAsync(discovery, cancellationToken);
                Assert.Equal(
                    descriptorUri.AbsoluteUri,
                    descriptor
                        .RootElement
                        .GetProperty("meta")
                        .GetProperty("location")
                        .GetString());

                Assert.Equal(
                    "/Assets",
                    descriptor
                        .RootElement
                        .GetProperty("endpoint")
                        .GetString());
            },
            cancellationToken);
    }

    [Fact]
    public async Task PostThroughRewrittenPrefix_DiscoveredCollection_ReturnsThePublicResourceLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseRewrittenMount();
        var collection = new Uri(s_rewrittenMount, "Assets");

        await WithProxyAsync(
            RewrittenPrefixRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
                using var content = new StringContent(
                    """{"schemas":["urn:example:asset"],"label":"reader"}""",
                    Encoding.UTF8,
                    "application/scim+json");

                // Act
                using var created = await client.PostAsync(collection, content, cancellationToken);

                // Assert
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
                using var asset = await ReadAsync(created, cancellationToken);
                var expected = new Uri(
                    collection.AbsoluteUri
                    + "/"
                    + asset
                        .RootElement
                        .GetProperty("id")
                        .GetString());

                Assert.Equal(expected, created.Headers.Location);
                Assert.Equal(
                    expected.AbsoluteUri,
                    asset
                        .RootElement
                        .GetProperty("meta")
                        .GetProperty("location")
                        .GetString());
            },
            cancellationToken);
    }

    [Fact]
    public async Task GetThroughRewrittenPrefix_CreatedLocationForItsTenant_ReturnsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseRewrittenMount();

        await WithProxyAsync(
            RewrittenPrefixRoutes,
            async client =>
            {
                var location = await CreateRewrittenAssetAsync(client, cancellationToken);
                using var read = new HttpRequestMessage(HttpMethod.Get, location);
                read.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");

                // Act
                using var response = await client.SendAsync(read, cancellationToken);

                // Assert
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Contains(
                    "\"label\":\"reader\"",
                    await response.Content.ReadAsStringAsync(cancellationToken),
                    StringComparison.Ordinal);
            },
            cancellationToken);
    }

    [Fact]
    public async Task GetThroughRewrittenPrefix_CreatedLocationForAnotherTenant_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseRewrittenMount();

        await WithProxyAsync(
            RewrittenPrefixRoutes,
            async client =>
            {
                var location = await CreateRewrittenAssetAsync(client, cancellationToken);
                using var read = new HttpRequestMessage(HttpMethod.Get, location);
                read.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "tenant-b");

                // Act
                using var response = await client.SendAsync(read, cancellationToken);

                // Assert
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            },
            cancellationToken);
    }

    private static async Task<Uri> CreateRewrittenAssetAsync(
        HttpClient client,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent(
            """{"schemas":["urn:example:asset"],"label":"reader"}""",
            Encoding.UTF8,
            "application/scim+json");

        using var post = new HttpRequestMessage(HttpMethod.Post, new Uri(s_rewrittenMount, "Assets"));
        post.Content = content;

        post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        using var created = await client.SendAsync(post, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return created.Headers.Location ?? throw new InvalidOperationException("The created asset has no location.");
    }

    private void UseRewrittenMount() => App.Services.GetRequiredService<Access>()
        .ServiceBase = s_rewrittenMount;

    [Fact]
    public async Task PostThroughTemporaryRedirect_NewUser_CreatesOnceAtTheCanonicalLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseCanonicalMount();
        List<RedirectHop> hops = [];

        await WithProxyAsync(
            TemporaryRedirectRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");

                // Act
                var created = await FollowTemporaryRedirectAsync(
                    client,
                    HttpMethod.Post,
                    new Uri(s_canonicalMount, "Users"),
                    TemporaryUser,
                    hops,
                    cancellationToken);

                // Assert
                AssertSingleRedirectHop(hops, 0);
                Assert.Equal(HttpStatusCode.Created, created.Status);
                using var user = JsonDocument.Parse(created.Body);
                Assert.Equal(
                    new Uri(
                        s_canonicalMount,
                        "Users/"
                        + user
                            .RootElement
                            .GetProperty("id")
                            .GetString()),
                    created.Location);
            },
            cancellationToken);
    }

    [Fact]
    public async Task GetThroughTemporaryRedirect_AttributeSelection_ReadsOnceAtTheCanonicalLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseCanonicalMount();
        List<RedirectHop> hops = [];

        await WithProxyAsync(
            TemporaryRedirectRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
                var target = await CreateRedirectedUserAsync(client, cancellationToken);

                // Act
                var read = await FollowTemporaryRedirectAsync(
                    client,
                    HttpMethod.Get,
                    new Uri(target.AbsoluteUri + "?attributes=id,userName"),
                    null,
                    hops,
                    cancellationToken);

                // Assert
                AssertSingleRedirectHop(hops, 1);
                Assert.Equal(HttpStatusCode.OK, read.Status);
                Assert.Contains("\"userName\":\"temporary\"", read.Body, StringComparison.Ordinal);
                Assert.DoesNotContain("displayName", read.Body, StringComparison.Ordinal);
            },
            cancellationToken);
    }

    [Fact]
    public async Task PutThroughTemporaryRedirect_ChangedUser_ReplacesOnceAtTheCanonicalLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseCanonicalMount();
        List<RedirectHop> hops = [];

        await WithProxyAsync(
            TemporaryRedirectRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
                var target = await CreateRedirectedUserAsync(client, cancellationToken);

                // Act
                var replaced = await FollowTemporaryRedirectAsync(
                    client,
                    HttpMethod.Put,
                    target,
                    TemporaryUser.Replace("first", "second", StringComparison.Ordinal),
                    hops,
                    cancellationToken);

                // Assert
                AssertSingleRedirectHop(hops, 1);
                Assert.Equal(HttpStatusCode.OK, replaced.Status);
                Assert.Contains("\"displayName\":\"second\"", replaced.Body, StringComparison.Ordinal);
            },
            cancellationToken);
    }

    [Fact]
    public async Task PatchThroughTemporaryRedirect_ReplaceOperation_PatchesOnceAtTheCanonicalLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseCanonicalMount();
        List<RedirectHop> hops = [];

        await WithProxyAsync(
            TemporaryRedirectRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
                var target = await CreateRedirectedUserAsync(client, cancellationToken);

                // Act
                var patched = await FollowTemporaryRedirectAsync(
                    client,
                    HttpMethod.Patch,
                    target,
                    """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                    + """{"op":"replace","path":"displayName","value":"third"}]}""",
                    hops,
                    cancellationToken);

                // Assert
                AssertSingleRedirectHop(hops, 1);
                Assert.Equal(HttpStatusCode.OK, patched.Status);
                Assert.Contains("\"displayName\":\"third\"", patched.Body, StringComparison.Ordinal);
            },
            cancellationToken);
    }

    [Fact]
    public async Task DeleteThroughTemporaryRedirect_ExistingUser_DeletesOnceAtTheCanonicalLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseCanonicalMount();
        List<RedirectHop> hops = [];

        await WithProxyAsync(
            TemporaryRedirectRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
                var target = await CreateRedirectedUserAsync(client, cancellationToken);

                // Act
                var deleted = await FollowTemporaryRedirectAsync(
                    client,
                    HttpMethod.Delete,
                    target,
                    null,
                    hops,
                    cancellationToken);

                // Assert
                AssertSingleRedirectHop(hops, 1);
                Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
            },
            cancellationToken);
    }

    [Fact]
    public async Task GetThroughTemporaryRedirect_DeletedUser_Returns404AtTheCanonicalLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseCanonicalMount();
        List<RedirectHop> hops = [];

        await WithProxyAsync(
            TemporaryRedirectRoutes,
            async client =>
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
                var target = await CreateRedirectedUserAsync(client, cancellationToken);
                var deleted = await FollowTemporaryRedirectAsync(
                    client,
                    HttpMethod.Delete,
                    target,
                    null,
                    [],
                    cancellationToken);

                RequireOutcome(HttpStatusCode.NoContent, deleted.Status);

                // Act
                var missing = await FollowTemporaryRedirectAsync(
                    client,
                    HttpMethod.Get,
                    target,
                    null,
                    hops,
                    cancellationToken);

                // Assert
                AssertSingleRedirectHop(hops, 2);
                Assert.Equal(HttpStatusCode.NotFound, missing.Status);
            },
            cancellationToken);
    }

    private void UseCanonicalMount() => App.Services.GetRequiredService<Access>()
        .ServiceBase = s_canonicalMount;

    private async Task<Uri> CreateRedirectedUserAsync(
        HttpClient client,
        CancellationToken cancellationToken
    )
    {
        var created = await FollowTemporaryRedirectAsync(
            client,
            HttpMethod.Post,
            new Uri(s_canonicalMount, "Users"),
            TemporaryUser,
            [],
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.Status);
        using var user = JsonDocument.Parse(created.Body);

        return new Uri(
            s_canonicalMount,
            "Users/"
            + user
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    private static void AssertSingleRedirectHop(
        List<RedirectHop> hops,
        int journalEntries
    )
    {
        var hop = Assert.Single(hops);
        Assert.Equal(HttpStatusCode.TemporaryRedirect, hop.Status);
        Assert.Equal(hop.Expected, hop.Location);
        Assert.Equal(journalEntries, hop.JournalEntries);
    }

    private async Task<RedirectOutcome> FollowTemporaryRedirectAsync(
        HttpClient client,
        HttpMethod method,
        Uri original,
        string? body,
        List<RedirectHop> hops,
        CancellationToken cancellationToken
    )
    {
        using var redirected = await SendThroughProxyAsync(client, method, original, body, cancellationToken);
        await using var lifetime = App.Services.CreateAsyncScope();
        var journal = await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        hops.Add(
            new RedirectHop(
                redirected.StatusCode,
                redirected.Headers.Location,
                new Uri(s_canonicalMount, "/temporary" + original.PathAndQuery),
                journal));

        using var final = await SendThroughProxyAsync(
            client,
            method,
            redirected.Headers.Location ?? throw new InvalidOperationException("The redirect has no location."),
            body,
            cancellationToken);

        return new RedirectOutcome(
            final.StatusCode,
            final.Headers.Location,
            await final.Content.ReadAsStringAsync(cancellationToken));
    }

    private static async Task<HttpResponseMessage> SendThroughProxyAsync(
        HttpClient client,
        HttpMethod method,
        Uri address,
        string? body,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, address);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        }

        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task WithProxyAsync(
        string routes,
        Func<HttpClient, Task> probe,
        CancellationToken cancellationToken
    )
    {
        var executable = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator)
            .Select(directory => Path.Combine(directory, "nginx"))
            .FirstOrDefault(File.Exists);

        Assert.SkipWhen(
            OperatingSystem.IsWindows() || executable is null,
            "This probe requires nginx and a Unix domain socket.");

        await using var proxy = await NginxProxy.StartAsync(executable, routes, cancellationToken);
        using var client = proxy.CreateClient();
        await probe(client);
    }

    private sealed record RedirectHop(
        HttpStatusCode Status,
        Uri? Location,
        Uri Expected,
        int JournalEntries
    );

    private sealed record RedirectOutcome(
        HttpStatusCode Status,
        Uri? Location,
        string Body
    );

    /// <summary>An nginx process listening on a Unix domain socket in its own temporary directory.</summary>
    private sealed class NginxProxy : IAsyncDisposable
    {
        private readonly DirectoryInfo _directory;
        private readonly Process _process;
        private readonly string _socketName;

        private NginxProxy(
            DirectoryInfo directory,
            string socketName,
            Process process
        )
        {
            _directory = directory;
            _socketName = socketName;
            _process = process;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_process.HasExited)
            {
                _process.Kill();
            }

            await _process.WaitForExitAsync(CancellationToken.None);
            _process.Dispose();
            _directory.Delete(recursive: true);
        }

        internal static async Task<NginxProxy> StartAsync(
            string executable,
            string routes,
            CancellationToken cancellationToken
        )
        {
            var directory = Directory.CreateDirectory(
                Path.Combine(
                    "/tmp",
                    "scim-cache-"
                    + Guid
                        .NewGuid()
                        .ToString("N")));

            var socketName = Path.Combine(directory.FullName, "http.sock");
            try
            {
                var config = await WriteConfigAsync(directory, socketName, routes, cancellationToken);
                var process = Process.Start(
                        new ProcessStartInfo(executable)
                        {
                            UseShellExecute = false,
                            ArgumentList =
                            {
                                "-p",
                                directory.FullName,
                                "-c",
                                config,
                            },
                        })
                    ?? throw new InvalidOperationException("The test proxy did not start.");

                return new NginxProxy(directory, socketName, process);
            }
            catch
            {
                directory.Delete(recursive: true);
                throw;
            }
        }

        internal HttpClient CreateClient()
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectCallback = (_, callbackCancellationToken) => ConnectAsync(callbackCancellationToken),
            };

            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri("http://cache-proof.local/"),
            };
        }

        private static async Task<string> WriteConfigAsync(
            DirectoryInfo directory,
            string socketName,
            string routes,
            CancellationToken cancellationToken
        )
        {
            var config = Path.Combine(directory.FullName, "nginx.conf");
            await File.WriteAllTextAsync(
                config,
                $$"""
                daemon off;
                master_process off;
                pid {{directory.FullName}}/nginx.pid;
                error_log stderr warn;
                events { worker_connections 32; }
                http {
                    access_log off;
                    proxy_cache_path {{directory.FullName}}/cache keys_zone=scim:1m;
                    server {
                        listen unix:{{socketName}};
                        {{routes}}
                    }
                }
                """,
                cancellationToken);

            return config;
        }

        private async ValueTask<Stream> ConnectAsync(
            CancellationToken cancellationToken
        )
        {
            while (true)
            {
                if (_process.HasExited)
                {
                    throw new IOException("The test proxy exited before accepting a connection.");
                }

                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(_socketName), cancellationToken);

                    return new NetworkStream(socket, ownsSocket: true);
                }

                // WHY: Until nginx listens, a connect fails with ENOENT or ECONNREFUSED. .NET reports ENOENT as
                // AddressNotAvailable on every Unix system (SocketErrorPal.Unix.cs in dotnet/runtime), and the socket
                // file can appear between the failed connect and this filter, so the error code decides.
                catch (SocketException error) when (!File.Exists(_socketName)
                    || error.SocketErrorCode is SocketError.ConnectionRefused or SocketError.AddressNotAvailable)
                {
                    socket.Dispose();
                    await Task.Delay(20, cancellationToken);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        }
    }
}
