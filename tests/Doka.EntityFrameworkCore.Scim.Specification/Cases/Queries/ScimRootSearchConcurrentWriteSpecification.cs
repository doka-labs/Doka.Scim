using System.Data;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimRootSearchConcurrentWriteSpecification<TServer> : ScimRootSearchSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    protected ScimRootSearchConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RootSearchInsideAReadCommittedHostTransaction_Throws503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var services = new ServiceCollection();

        // WHY: The options callback runs only while the provider built from these services is alive, and that
        // provider is disposed before database.
        // ReSharper disable once AccessToDisposedClosure
        services.AddDbContext<ScimSearchContext>(options => database
            .UseHost(options)
            .UseScimStore("Root_"));

        services.AddScimResourceStore<ScimSearchContext>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ScimSearchContext>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var subject = new ScimProvisioningScope("tenant", "source", "client");
        var other = new ScimProvisioningScope("tenant", "another", "client");
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceStore>();
        var u = await store.CreateUserAsync(
            subject,
            new ScimUserCreate("alpha", null, "Zulu", true),
            cancellationToken);

        var g = await store.CreateGroupAsync(subject, new ScimGroupCreate("Alpha"), cancellationToken);
        await store.CreateGroupAsync(other, new ScimGroupCreate("Hidden"), cancellationToken);
        if (!ScimFilterParser.TryParse("meta.resourceType eq \"Group\" or active eq true", out var filter, out _))
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        var users = new ScimIdentitySearchRequest(
            subject,
            ScimIdentityResourceTypes.User,
            filter,
            "displayName",
            false,
            1,
            1,
            true,
            null,
            (_, _) => true,
            [u.Id]);

        var groups = users with
        {
            ResourceType = ScimIdentityResourceTypes.Group,
            AllowedIds = [g.Id],
        };

        var service = scope.ServiceProvider.GetRequiredService<IScimMultiResourceSearch>();
        await using var weak = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => service.SearchAsync([users, groups], cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }
}
