using System.Globalization;
using Doka.AspNetCore.Scim.Search;
using Doka.Scim.Protocol.Bulk;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimHostBodyLimitTests
{
    private const int DefaultBodyBytes = 10485760;
    private const int DiagnosticEvent = 4016;
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";

    private static readonly ScimServiceCapabilities s_capabilities = new(
        [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer")]);

    [Theory]
    [InlineData(10485759L, 10485759)]
    [InlineData(10485760L, 10485760)]
    [InlineData(10485761L, 10485760)]
    [InlineData(1000L, 1000)]
    [InlineData(null, 10485760)]
    public async Task GetServiceProviderConfig_ServerBodyLimit_PublishesTheSmallerOfItAndTheBulkBudget(
        long? serverBytes,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = serverBytes,
                Capabilities = s_capabilities,
            },
            cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(expected, PublishedBulkBytes(configuration));
    }

    [Theory]
    [InlineData(30000000L, 2000L, 2000)]
    [InlineData(30000000L, 10485759L, 10485759)]
    [InlineData(30000000L, 10485761L, 10485760)]
    [InlineData(1000L, 20000000L, 10485760)]
    [InlineData(1000L, null, 10485760)]
    public async Task GetServiceProviderConfig_SizeLimitOnTheBulkRoute_PublishesTheSmallerOfItAndTheBulkBudget(
        long? serverBytes,
        long? bulkRouteBytes,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = serverBytes,
                EndpointConvention = OnBulkRoute(bulkRouteBytes),
                Capabilities = s_capabilities,
            },
            cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(expected, PublishedBulkBytes(configuration));
    }

    [Fact]
    public async Task PostBulk_BodyOfExactlyThePublishedServerLimit_IsProcessed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
                Capabilities = s_capabilities,
            },
            cancellationToken);

        var published = PublishedBulkBytes(
            await host.ReadAsync(HttpMethod.Get, "/ServiceProviderConfig", HttpStatusCode.OK, cancellationToken));

        var body = BulkCreate("bulk-user")
            .PadRight(published);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, body);
        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        Assert.Equal(1000, published);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            1,
            users
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PostBulk_BodyOneByteOverThePublishedServerLimit_IsRejectedByTheServerWithoutWriting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
                Capabilities = s_capabilities,
            },
            cancellationToken);

        var published = PublishedBulkBytes(
            await host.ReadAsync(HttpMethod.Get, "/ServiceProviderConfig", HttpStatusCode.OK, cancellationToken));

        var body = BulkCreate("bulk-user")
            .PadRight(published + 1);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, body);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        Assert.Equal(1000, published);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(content);
        Assert.Equal(
            0,
            users
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData(10485759L)]
    [InlineData(1000L)]
    public async Task Start_ServerBodyLimitBelowTheScimLimits_WarnsForEveryRouteThatReadsABody(
        long serverBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = serverBytes,
                Log = log,
            },
            cancellationToken);

        // Assert
        var routes = Warnings(log)
            .Select(entry => entry.Message)
            .ToArray();

        Assert.Contains(Warning(serverBytes, "/scim/v2/Bulk"), routes);
        Assert.Contains(Warning(serverBytes, "/scim/v2/Users/"), routes);
        Assert.Contains(Warning(serverBytes, "/scim/v2/Users/{id}"), routes);
        Assert.Contains(Warning(serverBytes, "/scim/v2/Users/.search"), routes);
        Assert.Contains(Warning(serverBytes, "/scim/v2/.search"), routes);
        Assert.Contains(Warning(serverBytes, "/scim/v2/Me"), routes);
        Assert.All(Warnings(log), entry => Assert.Equal(LogLevel.Warning, entry.Level));
    }

    [Fact]
    public async Task Start_ServerBodyLimitBelowTheSearchLimit_WarnsForTheRoutesOfAStandaloneSearchMapping()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
                Mapping = ScimTestMapping.Discovery,
                Log = log,
            },
            cancellationToken,
            group => group.MapScimSearch());

        // Assert
        var routes = Warnings(log)
            .Select(entry => entry.Message)
            .ToArray();

        Assert.Contains(Warning(1000, "/scim/v2/.search"), routes);
        Assert.Contains(Warning(1000, "/scim/v2/Users/.search"), routes);
        Assert.Contains(Warning(1000, "/scim/v2/Groups/.search"), routes);
    }

    [Fact]
    public async Task Start_ServerBodyLimitBelowTheEventLimit_WarnsForThePushAndPollRoutes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
                ConfigureServices = services => services.AddScoped<IScimSetFeedAuthority, NoFeeds>(),
                Log = log,
            },
            cancellationToken);

        // Assert
        var routes = Warnings(log)
            .Select(entry => entry.Message)
            .ToArray();

        Assert.Contains(Warning(1000, "/scim/v2/Events/{feedId}/Push"), routes);
        Assert.Contains(Warning(1000, "/scim/v2/Events/{feedId}/Poll"), routes);
    }

    [Fact]
    public async Task Start_EventLimitAtTheServerBodyLimit_DoesNotWarnForThePushAndPollRoutes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
                ConfigureServices = services =>
                {
                    services.AddScoped<IScimSetFeedAuthority, NoFeeds>();
                    services.AddSingleton(new ScimSetTransportOptions { MaximumBytes = 1000 });
                },
                Log = log,
            },
            cancellationToken);

        // Assert
        Assert.DoesNotContain(Warnings(log), entry => entry.Message.Contains("/Events/", StringComparison.Ordinal));
        Assert.Contains(Warnings(log), entry => entry.Message == Warning(1000, "/scim/v2/Users/{id}"));
    }

    [Fact]
    public async Task Start_RegisteredBulkBudgetAboveTheDefaultServerLimit_WarnsWithThatBudget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = _ => { },
                BulkOptions = new ScimBulkOptions { MaxPayloadBytes = 40000000 },
                Log = log,
            },
            cancellationToken);

        // Assert
        // WHY: The provider serves its routes with and without the version segment, so both Bulk routes warn.
        Assert.Equal(
            [Warning(30000000, "/scim/v2/Bulk", 40000000), Warning(30000000, "/scim/v2/v2/Bulk", 40000000)],
            Warnings(log)
                .Select(entry => entry.Message)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Start_RegisteredBulkBudgetAtTheServerLimit_DoesNotWarnForBulk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
                BulkOptions = new ScimBulkOptions { MaxPayloadBytes = 1000 },
                Log = log,
            },
            cancellationToken);

        // Assert
        Assert.DoesNotContain(Warnings(log), entry => entry.Message.Contains("/Bulk", StringComparison.Ordinal));
        Assert.Contains(Warnings(log), entry => entry.Message == Warning(1000, "/scim/v2/Users/{id}"));
    }

    [Fact]
    public async Task Start_UnlimitedSizeLimitOnTheBulkRoute_WarnsOnlyForTheOtherRoutes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
                EndpointConvention = OnBulkRoute(null),
                Log = log,
            },
            cancellationToken);

        // Assert
        var routes = Warnings(log)
            .Select(entry => entry.Message)
            .ToArray();

        Assert.DoesNotContain(routes, message => message.Contains("/Bulk", StringComparison.Ordinal));
        Assert.Contains(Warning(1000, "/scim/v2/Users/{id}"), routes);
    }

    [Theory]
    [InlineData(10485760L)]
    [InlineData(null)]
    public async Task Start_ServerBodyLimitAtOrAboveTheScimLimits_DoesNotWarn(
        long? serverBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = limits => limits.MaxRequestBodySize = serverBytes,
                Log = log,
            },
            cancellationToken);

        // Assert
        Assert.Empty(Warnings(log));
    }

    [Fact]
    public async Task Start_DefaultKestrelLimits_DoesNotWarn()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();

        // Act
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                KestrelLimits = _ => { },
                Log = log,
            },
            cancellationToken);

        // Assert
        Assert.Empty(Warnings(log));
    }

    private static int PublishedBulkBytes(
        JsonElement configuration
    ) => configuration
        .GetProperty("bulk")
        .GetProperty("maxPayloadSize")
        .GetInt32();

    private static ScimTestLog.Entry[] Warnings(
        ScimTestLog log
    ) => log
        .Entries
        .Where(entry => entry.EventId == DiagnosticEvent)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string Warning(
        long serverBytes,
        string route,
        int scimBytes = DefaultBodyBytes
    ) => string.Create(
            CultureInfo.InvariantCulture,
            $"The server accepts at most {serverBytes} request body bytes on {route}, ")
        + string.Create(CultureInfo.InvariantCulture, $"fewer than the {scimBytes} bytes the SCIM provider allows. ")
        + "The server rejects larger requests without a SCIM error.";

    private static Action<EndpointBuilder> OnBulkRoute(
        long? bytes
    ) => builder =>
    {
        if (builder is RouteEndpointBuilder { RoutePattern.RawText: { } route }
            && route.EndsWith("/Bulk", StringComparison.Ordinal))
        {
            builder.Metadata.Add(new SizeLimit(bytes));
        }
    };

    private static string BulkCreate(
        string userName
    ) => $$$"""
        {"schemas":["{{{BulkSchema}}}"],"Operations":[{"method":"POST","path":"/Users","bulkId":"one",
        "data":{"schemas":["{{{UserSchema}}}"],"userName":"{{{userName}}}"}}]}
        """;

    [UsedImplicitly]
    private sealed class NoFeeds : IScimSetFeedAuthority
    {
        public Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimSetFeedGrant?>(null);
    }

    private sealed class SizeLimit : IRequestSizeLimitMetadata
    {
        internal SizeLimit(
            long? bytes
        )
        {
            MaxRequestBodySize = bytes;
        }

        public long? MaxRequestBodySize { get; }
    }
}
