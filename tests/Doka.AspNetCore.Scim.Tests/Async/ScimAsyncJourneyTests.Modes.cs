using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string InheritedConfigPath = "/membership-worker/ServiceProviderConfig";

    [Theory]
    [InlineData(false, "respond-async=unsupported, RESPOND-ASYNC", false, HttpStatusCode.Created)]
    [InlineData(true, "respond-async=unsupported, RESPOND-ASYNC", false, HttpStatusCode.OK)]
    [InlineData(false, "respond-async=\"\"", true, HttpStatusCode.Accepted)]
    [InlineData(true, "respond-async=\"\"", true, HttpStatusCode.Accepted)]
    [InlineData(false, "respond-async, respond-async=unsupported", true, HttpStatusCode.Accepted)]
    [InlineData(true, "respond-async, respond-async=unsupported", true, HttpStatusCode.Accepted)]
    public async Task Post_RequestModeWithSeveralAsyncPreferences_HonorsOnlyTheFirst(
        bool bulk,
        string preference,
        bool deferred,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = bulk
            ? "Bulk"
            : "Users";

        var body = bulk
            ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"preference"}}]}"""
            : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"preference"}""";

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative));
        request.Headers.Add("X-Actor", "mode-request");
        request.Headers.Add("Prefer", preference);
        request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");

        // Act
        using var response = await Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(deferred, response.Headers.Contains("Set-Txn"));
        Assert.Equal(deferred, response.Headers.Contains("Preference-Applied"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_LongModeWithOnlyAWaitPreference_AcknowledgesTheAppliedWait(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = bulk
            ? "Bulk"
            : "Users";

        var data = bulk
            ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"wait-only"}}]}"""
            : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"wait-only"}""";

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative));
        request.Headers.Add("X-Actor", "mode-long");
        request.Headers.Add("Prefer", "wait=0");
        request.Headers.Add("Accept", "text/plain");
        request.Content = new StringContent(data, Encoding.UTF8, "application/scim+json");

        // Act
        using var accepted = await Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal("wait=0", Assert.Single(accepted.Headers.GetValues("Preference-Applied")));
        var txn = Assert.Single(accepted.Headers.GetValues("Set-Txn"));
        Assert.EndsWith(
            "/AsyncResults/"
            + txn
            + (bulk
                ? "/0"
                : ""),
            accepted.Headers.Location?.AbsoluteUri,
            StringComparison.Ordinal);

        Assert.Empty(await accepted.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_RespondAsyncWithANonScimAcceptHeader_AcceptsWithoutAContentType(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = bulk
            ? "Bulk"
            : "Users";

        var data = bulk
            ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"plain-accept"}}]}"""
            : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"plain-accept"}""";

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative));
        request.Headers.Add("X-Actor", "mode-request");
        request.Headers.Add("Prefer", "respond-async");
        request.Headers.Add("Accept", "text/plain");
        request.Content = new StringContent(data, Encoding.UTF8, "application/scim+json");

        // Act
        using var accepted = await Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal("respond-async", Assert.Single(accepted.Headers.GetValues("Preference-Applied")));
        var txn = Assert.Single(accepted.Headers.GetValues("Set-Txn"));
        Assert.EndsWith(
            "/AsyncResults/"
            + txn
            + (bulk
                ? "/0"
                : ""),
            accepted.Headers.Location?.AbsoluteUri,
            StringComparison.Ordinal);

        Assert.Null(accepted.Content.Headers.ContentType);
        Assert.Empty(await accepted.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData(ScimAsyncMode.Request, "request")]
    [InlineData(ScimAsyncMode.LongRunning, "long")]
    [InlineData(ScimAsyncMode.None, "none")]
    public async Task GetServiceProviderConfig_FullProviderInheritsHostMode_PublishesTheHostMode(
        ScimAsyncMode hostMode,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithHostModeAsync(hostMode, cancellationToken);

        // Act
        using var visible = await SendAsync(
            HttpMethod.Get,
            InheritedConfigPath,
            new AsyncSend { Actor = "inherited" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        Assert.Equal(expected, await AsyncRequestModeAsync(visible, cancellationToken));
    }

    [Theory]
    [InlineData(ScimAsyncMode.Request)]
    [InlineData(ScimAsyncMode.LongRunning)]
    public async Task GetServiceProviderConfig_ActorWithoutModeFieldGrant_ReturnsTheConfigurationWithoutTheMode(
        ScimAsyncMode hostMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithHostModeAsync(hostMode, cancellationToken);

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Get,
            InheritedConfigPath,
            new AsyncSend { Actor = "hidden-mode" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, hidden.StatusCode);
        using var redacted = JsonDocument.Parse(await hidden.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.False(
            redacted.RootElement.TryGetProperty("securityEvents", out var events)
            && events.TryGetProperty("asyncRequest", out _));
    }

    [Fact]
    public async Task GetServiceProviderConfig_ActorWithoutModeFieldGrantAndNoHostMode_OmitsTheSecurityEvents()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithHostModeAsync(ScimAsyncMode.None, cancellationToken);

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Get,
            InheritedConfigPath,
            new AsyncSend { Actor = "hidden-mode" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, hidden.StatusCode);
        using var redacted = JsonDocument.Parse(await hidden.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.False(redacted.RootElement.TryGetProperty("securityEvents", out _));
    }

    [Theory]
    [InlineData(ScimAsyncMode.Request, HttpStatusCode.Accepted, true)]
    [InlineData(ScimAsyncMode.LongRunning, HttpStatusCode.Accepted, true)]
    [InlineData(ScimAsyncMode.None, HttpStatusCode.Created, false)]
    public async Task PostSite_FullProviderInheritsHostMode_ExecutesInTheInheritedMode(
        ScimAsyncMode hostMode,
        HttpStatusCode status,
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithHostModeAsync(hostMode, cancellationToken);

        // Act
        using var create = await SendAsync(
            HttpMethod.Post,
            "/membership-worker/Sites",
            new AsyncSend(
                """{"schemas":"""
                + """["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Inherited mode"}""")
            {
                Async = true,
                Actor = "inherited",
                Wait = 0,
            },
            cancellationToken);

        // Assert
        Assert.Equal(status, create.StatusCode);
        Assert.Equal(deferred, create.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [InlineData(ScimAsyncMode.Request)]
    [InlineData(ScimAsyncMode.LongRunning)]
    [InlineData(ScimAsyncMode.None)]
    public async Task GetServiceProviderConfig_ExplicitBindingMode_OverridesTheHostMode(
        ScimAsyncMode hostMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithHostModeAsync(hostMode, cancellationToken);

        // Act
        using var explicitMode = await SendAsync(
            HttpMethod.Get,
            InheritedConfigPath,
            new AsyncSend { Actor = "mode-none" },
            cancellationToken);

        // Assert
        Assert.Equal("none", await AsyncRequestModeAsync(explicitMode, cancellationToken));
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Created)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task Post_ModeChangesAfterAcceptance_AffectsOnlyNewRequestsAndCompletesTheAcceptedTransaction(
        bool bulk,
        HttpStatusCode completed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string actor = "mode-long";
        var data = bulk
            ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}}]}"""
            : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}""";

        var path = bulk
            ? "Bulk"
            : "Users";

        // Act
        // WHY: The sequence accept, switch the mode off, send a new request, release the worker is the contract: the
        // mode change must affect only the request sent after it while the transaction accepted before it completes.
        using var accepted = await SendAsync(
            HttpMethod.Post,
            path,
            new AsyncSend(data)
            {
                Async = true,
                Actor = actor,
            },
            cancellationToken);

        _authority.StopNewAsync = true;
        using var synchronous = await SendAsync(
            HttpMethod.Post,
            path,
            new AsyncSend(data.Replace("first", "second", StringComparison.Ordinal))
            {
                Async = true,
                Actor = actor,
            },
            cancellationToken);

        _authority.CanRun = true;
        var transaction = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var target = "AsyncResults/"
            + transaction
            + (bulk
                ? "/0"
                : "");

        await ResultAsync(target, actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(completed, synchronous.StatusCode);

        Assert.False(synchronous.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [InlineData(ScimAsyncMode.Request)]
    [InlineData(ScimAsyncMode.LongRunning)]
    [InlineData(ScimAsyncMode.None)]
    public async Task GetServiceProviderConfig_EachBindingInTheSameHost_PublishesItsOwnMode(
        ScimAsyncMode global
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithHostModeAsync(global, cancellationToken);
        string[] modes = ["request", "long", "none"];
        var published = new List<(HttpStatusCode Status, string? Mode)>();

        // Act
        foreach (var mode in modes)
        {
            using var discovery = await SendAsync(
                HttpMethod.Get,
                "ServiceProviderConfig",
                new AsyncSend { Actor = "mode-" + mode },
                cancellationToken);

            published.Add((discovery.StatusCode, await AsyncRequestModeAsync(discovery, cancellationToken)));
        }

        // Assert
        Assert.Equal(
            modes
                .Select(mode => (HttpStatusCode.OK, (string?)mode))
                .ToList(),
            published);
    }

    [Theory]
    [InlineData(false, ScimAsyncMode.Request)]
    [InlineData(true, ScimAsyncMode.Request)]
    [InlineData(false, ScimAsyncMode.LongRunning)]
    [InlineData(true, ScimAsyncMode.LongRunning)]
    [InlineData(false, ScimAsyncMode.None)]
    [InlineData(true, ScimAsyncMode.None)]
    public async Task Post_EachBindingInTheSameHost_ExecutesInItsOwnMode(
        bool bulk,
        ScimAsyncMode global
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        await RestartWithHostModeAsync(global, cancellationToken, clock);
        var path = bulk
            ? "Bulk"
            : "Users";

        var data = bulk
            ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"example"}}]}"""
            : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"example"}""";

        var synchronous = bulk
            ? HttpStatusCode.OK
            : HttpStatusCode.Created;

        // Act
        // WHY: The long-mode request stays outstanding while the other bindings execute; only their concurrency in one
        // host shows that each binding keeps its own mode instead of the mode of the request in flight.
        var outstanding = SendAsync(
            HttpMethod.Post,
            path,
            new AsyncSend(data) { Actor = "mode-long" },
            cancellationToken);

        ModeOutcome request;
        ModeOutcome none;
        ModeOutcome requested;
        bool outstandingBeforeItsWait;
        ModeOutcome elapsed;
        try
        {
            await WaitForActorOperationAsync("mode-long", cancellationToken);
            clock.Advance(TimeSpan.FromSeconds(4));
            request = ModeOutcome.Of(
                await SendAsync(
                    HttpMethod.Post,
                    path,
                    new AsyncSend(data) { Actor = "mode-request" },
                    cancellationToken));

            none = ModeOutcome.Of(
                await SendAsync(
                    HttpMethod.Post,
                    path,
                    new AsyncSend(data)
                    {
                        Async = true,
                        Actor = "mode-none",
                    },
                    cancellationToken));

            requested = ModeOutcome.Of(
                await SendAsync(
                    HttpMethod.Post,
                    path,
                    new AsyncSend(data.Replace("example", "explicit", StringComparison.Ordinal))
                    {
                        Async = true,
                        Actor = "mode-request",
                    },
                    cancellationToken));

            outstandingBeforeItsWait = outstanding.IsCompleted;
            clock.Advance(TimeSpan.FromSeconds(1));
            elapsed = ModeOutcome.Of(await outstanding);
        }
        finally
        {
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        // Assert
        Assert.Equal(new ModeOutcome(synchronous, false, false), request);
        Assert.Equal(new ModeOutcome(synchronous, false, false), none);
        Assert.Equal(HttpStatusCode.Accepted, requested.Status);
        Assert.True(requested.PreferenceApplied);
        Assert.False(outstandingBeforeItsWait);
        Assert.Equal(new ModeOutcome(HttpStatusCode.Accepted, true, false), elapsed);
    }

    private async Task RestartWithHostModeAsync(
        ScimAsyncMode hostMode,
        CancellationToken cancellationToken,
        TimeProvider? clock = null
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                HostMode = hostMode,
                Clock = clock,
            },
            cancellationToken);
    }

    private static async Task<string?> AsyncRequestModeAsync(
        HttpResponseMessage discovery,
        CancellationToken cancellationToken
    )
    {
        using var metadata = JsonDocument.Parse(await discovery.Content.ReadAsByteArrayAsync(cancellationToken));

        return metadata
            .RootElement
            .GetProperty("securityEvents")
            .GetProperty("asyncRequest")
            .GetString();
    }

    private async Task WaitForActorOperationAsync(
        string actor,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        while (!await db
            .Set<ScimAsyncOperation>()
            .AnyAsync(row => EF.Property<string>(row, "Actor") == actor, cancellationToken))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }
    }

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private readonly record struct ModeOutcome(
        HttpStatusCode Status,
        bool Transaction,
        bool PreferenceApplied
    )
    {
        internal static ModeOutcome Of(
            HttpResponseMessage response
        )
        {
            using (response)
            {
                return new ModeOutcome(
                    response.StatusCode,
                    response.Headers.Contains("Set-Txn"),
                    response.Headers.Contains("Preference-Applied"));
            }
        }
    }

    private sealed class RequestClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        internal void Advance(
            TimeSpan interval
        ) => Interlocked.Add(ref _ticks, interval.Ticks);
    }
}
