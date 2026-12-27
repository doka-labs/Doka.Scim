using System.Security.Claims;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Importing;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.Scim.Protocol.Tests.Channels;

/// <summary>
///     A caller runs only as a configured channel: neither an explicit id nor a resolver replaces an entry.
/// </summary>
public sealed class ScimChannelResolutionTests
{
    private const string Hr = "hr";

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, Hr)]
    [InlineData(Hr, null)]
    [InlineData(Hr, Hr)]
    public void Resolve_RegistrationWithoutAnyChannel_RefusesTheCaller(
        string? channelId,
        string? resolved
    )
    {
        // Arrange
        using var services = Services(true, resolved);
        var registry = services.GetRequiredService<ScimChannelRegistry>();

        // Act
        var error = Record.Exception(() => registry.Resolve(

            // WHY: The callback runs during this call, before the captured value is disposed.
            // ReSharper disable once AccessToDisposedClosure
            services,
            new ClaimsPrincipal(),
            channelId,
            ScimChannelKind.File));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [InlineData(null, Hr)]
    [InlineData(Hr, null)]
    [InlineData(Hr, "unknown")]
    public void Resolve_ConfiguredChannel_ReturnsTheChannelTheIdOrTheResolverNames(
        string? channelId,
        string? resolved
    )
    {
        // Arrange
        using var services = Services(true, resolved, FileChannel());
        var registry = services.GetRequiredService<ScimChannelRegistry>();

        // Act
        var entry = registry.Resolve(services, new ClaimsPrincipal(), channelId, ScimChannelKind.File);

        // Assert
        Assert.Equal(Hr, entry.Channel.Id);
    }

    [Fact]
    public void Resolve_ResolverNamesAnUnconfiguredChannel_RefusesTheCaller()
    {
        // Arrange
        using var services = Services(true, "unknown", FileChannel());
        var registry = services.GetRequiredService<ScimChannelRegistry>();

        // Act
        var error = Record.Exception(() => registry.Resolve(

            // WHY: The callback runs during this call, before the captured value is disposed.
            // ReSharper disable once AccessToDisposedClosure
            services,
            new ClaimsPrincipal(),
            null,
            ScimChannelKind.File));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, Hr)]
    [InlineData(true, null)]
    [InlineData(true, Hr)]
    public async Task RunAsync_NoConfiguredChannel_FailsBeforeTheFirstRecord(
        bool registered,
        string? resolved
    )
    {
        // Arrange
        await using var services = Services(registered, resolved);

        // Act
        var error = await RunAsync(services);

        // Assert
        Assert.Equal(
            "No channel 'hr' is configured.",
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public async Task RunAsync_ConfiguredChannel_RunsTheFile()
    {
        // Arrange
        await using var services = Services(true, null, FileChannel());

        // Act
        var error = await RunAsync(services);

        // Assert
        Assert.Null(error);
    }

    private static ScimChannel FileChannel() => new(
        Hr,
        ScimChannelKind.File,
        ScimChannelOperations.Patch,
        [],
        [new ScimChannelResourceGrant("User", write: ["title"])]);

    private static ServiceProvider Services(
        bool registered,
        string? resolved,
        params ScimChannel[] channels
    )
    {
        var services = new ServiceCollection();
        if (registered)
        {
            services.AddScimChannels(
                ScimChannelTesting.Catalog,
                builder =>
                {
                    foreach (var channel in channels)
                    {
                        builder.Add(channel);
                    }
                });
        }

        if (resolved is not null)
        {
            services.AddSingleton<IScimChannelResolver>(new FixedResolver(resolved));
        }

        return services.BuildServiceProvider();
    }

    /// <summary>Runs a change file without records, so only the channel decides whether the run succeeds.</summary>
    private static ValueTask<Exception?> RunAsync(
        IServiceProvider services
    )
    {
        var channel = new ScimFileChannel(
            Hr,
            new ScimFileResource(
                new ScimImportMap(
                    ScimIdentityResourceTypes.User,
                    [new ScimImportField(["title"], new ScimFilterPath(null, "title", null))]),
                ["number"]),
            ScimSourceRemoval.Deactivate);

        var host = new ScimFileRunHost(
            new ClaimsPrincipal(),
            services,
            ScimChannelTesting.Catalog,
            new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System));

        return Record.ExceptionAsync(() => channel.RunAsync(
            host,
            new ScimSourceSnapshot([], []),
            ScimSourceSyncMode.Changes,
            TestContext.Current.CancellationToken));
    }

    private sealed class FixedResolver : IScimChannelResolver
    {
        private readonly string _channelId;

        public FixedResolver(
            string channelId
        )
        {
            _channelId = channelId;
        }

        public string ResolveChannelId(
            ClaimsPrincipal caller
        ) => _channelId;
    }
}
