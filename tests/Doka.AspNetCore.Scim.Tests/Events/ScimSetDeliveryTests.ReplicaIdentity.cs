using Doka.Scim.Protocol.Async;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task Create_ClientSuppliedId_AssignsAnotherId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        var original = await CreateWithClientIdAsync(host, cancellationToken);

        // Assert
        Assert.NotEqual("from-client", Text(original.Resource, "id"));
    }

    [Fact]
    public async Task Deliver_CreatedUserOnTheFullOnlyFeed_PublishesItsIdAsSubjectWithoutTheWithheldTitle()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await CreateWithClientIdAsync(host, cancellationToken);
        var grant = await host.GrantAsync("full-only", ScimSetFeedOperation.Recover, cancellationToken);

        // Act
        var page = await host.Sets.DeliverAsync(grant.Feed, 1, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        var compact = page.Items.Count == 1
            ? await host.Feeds.RecoverAsync(host.Actor, "full-only", false, page.Items[0].Id, cancellationToken)
            : null;

        var claims = await ClaimsAsync(
            compact,
            grant.VerificationKey,
            new ScimSetEventPolicy { RequiresTransaction = true });

        // Assert
        Assert.Single(page.Items);
        Assert.IsType<string>(compact);
        var entry = Assert.Single(
            claims
                .GetProperty("events")
                .EnumerateObject());

        Assert.Equal(CreateFullEvent, entry.Name);
        var data = entry.Value.GetProperty("data");
        var replicaId = Assert.IsType<string>(Text(data, "id"));
        Assert.Equal("/Users/" + replicaId, SubjectUri(claims));
        Assert.False(data.TryGetProperty("title", out _));
    }

    [Fact]
    public async Task Create_ReplicaAllocatingTheVerifiedPublisherId_StoresTheResourceUnderThatIdInItsOwnScopeOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.User;
        var original = await CreateWithClientIdAsync(host, cancellationToken);
        var originalId = Text(original.Resource, "id");
        var grant = await host.GrantAsync("full-only", ScimSetFeedOperation.Recover, cancellationToken);
        var page = await host.Sets.DeliverAsync(grant.Feed, 1, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        var compact = await host.OriginalAsync(
            "full-only",
            page.Items.Single()
                .Id,
            cancellationToken);

        var claims = await ClaimsAsync(
            compact,
            grant.VerificationKey,
            new ScimSetEventPolicy { RequiresTransaction = true });

        var data = claims
            .GetProperty("events")
            .GetProperty(CreateFullEvent)
            .GetProperty("data");

        var replicaId = ResourceId(data);
        var destination = new ScimProvisioningScope("replica", "trusted-publisher", "receiver");
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var replica = ReplicaProvider(connection, destination, replicaId);
        await using (var schema = replica.CreateAsyncScope())
        {
            await schema
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        // Act
        await using (var write = replica.CreateAsyncScope())
        {
            var input = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(data), type);
            await write
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(destination, type, input, cancellationToken);
        }

        await using var read = replica.CreateAsyncScope();
        var resources = read.ServiceProvider.GetRequiredService<IScimResourceService>();
        var copy = await resources.GetAsync(destination, type, replicaId, cancellationToken);
        var elsewhere = await resources.GetAsync(s_source, type, replicaId, cancellationToken);

        // Assert
        Assert.NotNull(copy);
        Assert.Equal(originalId, Text(copy.Resource, "id"));
        Assert.Equal("member", Text(copy.Resource, "userName"));
        Assert.False(copy.Resource.TryGetProperty("title", out _));
        Assert.Null(elsewhere);
    }

    private static ServiceProvider ReplicaProvider(
        SqliteConnection connection,
        ScimProvisioningScope destination,
        string replicaId
    )
    {
        var services = new ServiceCollection();
        services.AddDbContext<Host>(options => options
            .UseSqlite(connection, provider => provider.UseScim())
            .UseScimStore());

        services.AddScimResourceStore<Host>();
        services.AddScoped(_ => new ScimResourceIdAllocator((tenant, source, resourceType)
            => (tenant, source, resourceType)
            == (destination.TenantId, destination.SourceId, ScimIdentityResourceTypes.User.Name)
                ? replicaId
                : throw new InvalidOperationException()));

        return services.BuildServiceProvider();
    }

    private static Task<ScimResourceSnapshot> CreateWithClientIdAsync(
        SetHost host,
        CancellationToken cancellationToken
    ) => host.Resources.CreateAsync(
        s_source,
        ScimIdentityResourceTypes.User,
        UserInput(
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"id":"from-client","userName":"member",
            "title":"withheld"}
            """),
        cancellationToken);
}
