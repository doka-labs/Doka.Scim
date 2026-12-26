namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncOperationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_AcceptedPatchOfABoundSubject_CompletesAndKeepsTheBinding(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        const string patch = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"displayName","value":"Bound"}]}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);
        await using var view = host.Provider.CreateAsyncScope();
        var subjects = view.ServiceProvider.GetRequiredService<IScimSubjectCreationStore>();
        var created = await subjects.CreateForSubjectAsync(
            ScimResourceOperationValues.Scope,
            "subject",
            ScimIdentityResourceTypes.User,
            ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(Bob), ScimIdentityResourceTypes.User),
            cancellationToken);

        var id = created
            .Resource
            .GetProperty("id")
            .GetString();

        Assert.NotNull(id);

        // Act
        var accepted = await AcceptAsync(
            channel,
            ScimResourceOperationValues.RespondAsync,
            cancellationToken,
            patch,
            ScimHttpMethods.Patch,
            id);

        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        var result = await ReadResultAsync(
            channel,
            accepted.Accepted?.Transaction,
            ScimHttpMethods.Get,
            cancellationToken);

        await using var fresh = host.Provider.CreateAsyncScope();
        var bound = await fresh
            .ServiceProvider
            .GetRequiredService<IScimSubjectCreationStore>()
            .FindSubjectResourceIdAsync(
                ScimResourceOperationValues.Scope,
                "subject",
                ScimIdentityResourceTypes.User,
                cancellationToken);

        var stored = await fresh
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(ScimResourceOperationValues.Scope, ScimIdentityResourceTypes.User, id, cancellationToken);

        // Assert
        Assert.Equal(ScimResourceOperationAnswer.Accepted, accepted.Answer);
        Assert.Equal(ScimHttpStatusCodes.Ok, result.Status);
        Assert.Equal(id, bound);
        Assert.NotNull(stored);
        Assert.Equal(
            "Bound",
            stored
                .Resource
                .GetProperty("displayName")
                .GetString());
    }
}
