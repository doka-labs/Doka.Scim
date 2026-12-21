namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdapterSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SameUserAndGroupInTwoSources_AssignsEqualIds(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var local = await CreateMemberPairAsync(host, ScimAdapterValues.Owning, cancellationToken);

        // Act
        var other = await CreateMemberPairAsync(host, ScimAdapterValues.Foreign, cancellationToken);

        // Assert
        Assert.Equal(local, other);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_MemberUser_RemovesTheMembershipAndAdvancesTheGroupRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var local = await CreateMemberPairAsync(host, ScimAdapterValues.Owning, cancellationToken);
        await CreateMemberPairAsync(host, ScimAdapterValues.Foreign, cancellationToken);
        var before = await ReadGroupAsync(host, ScimAdapterValues.Owning, local.Group, cancellationToken);

        // Act
        await DeleteMemberAsync(host, local.User, cancellationToken);

        // Assert
        var after = await ReadGroupAsync(host, ScimAdapterValues.Owning, local.Group, cancellationToken);
        Assert.Equal(before.Revision + 1, after.Revision);
        Assert.False(after.Resource.TryGetProperty("members", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_MemberUserOfOneSource_KeepsTheGroupOfTheOtherSourceUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var local = await CreateMemberPairAsync(host, ScimAdapterValues.Owning, cancellationToken);
        var other = await CreateMemberPairAsync(host, ScimAdapterValues.Foreign, cancellationToken);
        var independent = await ReadGroupAsync(host, ScimAdapterValues.Foreign, other.Group, cancellationToken);

        // Act
        await DeleteMemberAsync(host, local.User, cancellationToken);

        // Assert
        var retained = await ReadGroupAsync(host, ScimAdapterValues.Foreign, other.Group, cancellationToken);
        Assert.Equal(
            "Member\0Label",
            retained
                .Resource
                .GetProperty("members")[0]
                .GetProperty("display")
                .GetString());

        Assert.Equal(independent.Revision, retained.Revision);
        Assert.True(JsonElement.DeepEquals(independent.Resource, retained.Resource));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_MemberUser_JournalsTheUserAndTheGroupInOneOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var local = await CreateMemberPairAsync(host, ScimAdapterValues.Owning, cancellationToken);
        await CreateMemberPairAsync(host, ScimAdapterValues.Foreign, cancellationToken);

        // Act
        await DeleteMemberAsync(host, local.User, cancellationToken);

        // Assert
        await using var reader = host.CreateScope();
        var journal = reader
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimJournalEntry>();

        var deletion = await journal.SingleAsync(
            row => row.TenantId == ScimAdapterValues.Owning.TenantId
                && row.SourceId == ScimAdapterValues.Owning.SourceId
                && row.ResourceId == local.User
                && row.Operation == "delete",
            cancellationToken);

        var related = await journal
            .Where(row => row.OperationId == deletion.OperationId)
            .Select(row => new
            {
                row.SourceId,
                row.TenantId,
                row.ResourceId,
            })
            .ToArrayAsync(cancellationToken);

        Assert.All(
            related,
            row => Assert.Equal(
                (ScimAdapterValues.Owning.TenantId, ScimAdapterValues.Owning.SourceId),
                (row.TenantId, row.SourceId)));

        Assert.Equal(
            new[] { local.User, local.Group }
                .Order(StringComparer.Ordinal)
                .ToArray(),
            related
                .Select(row => row.ResourceId)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberDisplayWithNul_FindsOnlyTheRetainedGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var other = await ArrangeDeletedMemberAsync(host, cancellationToken);
        await using var reader = host.CreateScope();
        var search = MemberSearch(reader);

        // Act
        var match = await search.SearchAsync(
            MemberDisplaySearch(ScimAdapterValues.Foreign, "member\0label"),
            cancellationToken);

        // Assert
        Assert.Equal(1, match.TotalResults);
        Assert.Equal(
            other.Group,
            Assert.Single(match.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberDisplayInTheSourceOfTheDeletedMember_FindsNoGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await ArrangeDeletedMemberAsync(host, cancellationToken);
        await using var reader = host.CreateScope();
        var search = MemberSearch(reader);

        // Act
        var match = await search.SearchAsync(
            MemberDisplaySearch(ScimAdapterValues.Owning, "member\0label"),
            cancellationToken);

        // Assert
        Assert.Equal(0, match.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberDisplayWithoutTheNul_FindsNoGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await ArrangeDeletedMemberAsync(host, cancellationToken);
        await using var reader = host.CreateScope();
        var search = MemberSearch(reader);

        // Act
        var match = await search.SearchAsync(
            MemberDisplaySearch(ScimAdapterValues.Foreign, "memberlabel"),
            cancellationToken);

        // Assert
        Assert.Equal(0, match.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnAnUnreadableMemberDisplay_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await ArrangeDeletedMemberAsync(host, cancellationToken);
        await using var reader = host.CreateScope();
        var search = MemberSearch(reader);
        var restricted = ScimAdapterValues.Foreign.WithReadPolicy((_, path) => path != "members.display");

        // Act
        var error = await Record.ExceptionAsync(() => search.SearchAsync(
            MemberDisplaySearch(restricted, "member\0label"),
            cancellationToken));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, rejection.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_UnreadableMemberDisplayWithoutFilter_OmitsTheDisplay(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await ArrangeDeletedMemberAsync(host, cancellationToken);
        await using var reader = host.CreateScope();
        var search = MemberSearch(reader);
        var restricted = ScimAdapterValues.Foreign.WithReadPolicy((_, path) => path != "members.display");

        // Act
        var page = await search.SearchAsync(
            MemberDisplaySearch(restricted, "member\0label") with { Filter = null },
            cancellationToken);

        // Assert
        var member = Assert.Single(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.True(member.TryGetProperty("value", out _));
        Assert.False(member.TryGetProperty("display", out _));
    }

    private static async Task<MemberPair> CreateMemberPairAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        await using var writer = host.CreateScope();
        var store = writer.ServiceProvider.GetRequiredService<IScimResourceService>();
        var groups = ScimIdentityResourceTypes.Group;
        var user = await store.CreateAsync(
            scope,
            ScimIdentityResourceTypes.User,
            ScimResourceInputValidator.Parse(
                """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member"}"""u8.ToArray(),
                ScimIdentityResourceTypes.User),
            cancellationToken);

        var userId = IdOf(user.Resource);
        var input = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { groups.BaseSchema.Id },
                displayName = "team",
                members = new[]
                {
                    new
                    {
                        value = userId,
                        display = "Member\0Label",
                    },
                },
            });

        var group = await store.CreateAsync(
            scope,
            groups,
            ScimResourceInputValidator.Parse(input, groups),
            cancellationToken);

        return new MemberPair(userId, IdOf(group.Resource));
    }

    private static async Task<ScimResourceSnapshot> ReadGroupAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var reader = host.CreateScope();

        return await reader
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(scope, ScimIdentityResourceTypes.Group, id, cancellationToken)
            ?? throw new InvalidOperationException("The group of the case is missing.");
    }

    private static async Task DeleteMemberAsync(
        ScimAdapterHost host,
        string userId,
        CancellationToken cancellationToken
    )
    {
        await using var writer = host.CreateScope();
        await writer
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .DeleteAsync(ScimAdapterValues.Owning, ScimIdentityResourceTypes.User, userId, null, cancellationToken);
    }

    /// <summary>Creates a member pair in both sources and deletes the user of the owning source.</summary>
    private static async Task<MemberPair> ArrangeDeletedMemberAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        var local = await CreateMemberPairAsync(host, ScimAdapterValues.Owning, cancellationToken);
        var other = await CreateMemberPairAsync(host, ScimAdapterValues.Foreign, cancellationToken);
        await DeleteMemberAsync(host, local.User, cancellationToken);

        return other;
    }

    private static EfScimIdentitySearch<ScimAdapterContext> MemberSearch(
        AsyncServiceScope scope
    ) => new(scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(), new ScimUserNamePreparation());

    private static ScimIdentitySearchRequest MemberDisplaySearch(
        ScimProvisioningScope scope,
        string display
    ) => new(
        scope,
        ScimIdentityResourceTypes.Group,
        ParseFilter("members[display eq " + JsonSerializer.Serialize(display) + "]"),
        null,
        false,
        1,
        2,
        true,
        null,
        (_, _) => true,
        null);

    private static string IdOf(
        JsonElement resource
    ) => resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource of the case has no id.");

    private sealed record MemberPair(
        string User,
        string Group
    );
}
