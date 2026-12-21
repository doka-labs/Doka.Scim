namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipPatchSpecification<TServer>
{
    // WHY: A graph read that loses a serialization conflict reports the failed cleanup of its workspace beside the
    // conflict, so the store has to find the conflict among the aggregated failures to answer with a retryable busy.
    // Graph sends its own commands past the EF interceptors on some engines, so a tagged EF read of the same unit
    // fails here.
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ReadFailsWithAnAggregatedSerializationConflict_Returns503AndKeepsTheMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var aborted =
            new ScimAggregatedConflict(command => command.Contains(PriorProjection, StringComparison.Ordinal))
            {
                Armed = false,
            };

        var options = database
            .UseScim(new DbContextOptionsBuilder())
            .AddInterceptors(aborted)
            .Options;

        await using var db = new DbContext(options);
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var store = CreateStore(db);
        var scope = ScimMembershipPatchValues.Directory;
        var user = await CreateUserAsync(store, scope, "member", cancellationToken);
        var group = await GroupAsync(store, scope, "parent", [user], cancellationToken);
        aborted.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => store.PatchAsync(
            scope,
            ScimMembershipPatchValues.Groups,
            group,
            Patch("""[{"op":"remove","path":"members"}]"""),
            null,
            cancellationToken));

        // Assert
        aborted.Armed = false;
        var rejected = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        await using var reader = new DbContext(options);
        var member = await CreateStore(reader)
            .GetAsync(scope, ScimMembershipPatchValues.Users, user, cancellationToken);

        Assert.NotNull(member);
        Assert.Equal(
            (1, 503, "The provisioning inventory is busy.", true),
            (aborted.Failures, rejected.Status, rejected.Message, member.Resource.TryGetProperty("groups", out _)));
    }
}
