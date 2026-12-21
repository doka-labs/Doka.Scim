namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimLiveCursorSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimLiveCursorValues.Add)]
    [DatabaseLines(ScimLiveCursorValues.Remove)]
    public async Task Patch_MembershipChange_ChangesTheGroupVersion(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetryLab.StartAsync(database, operation, cancellationToken);
        var before = await lab.Host.RequireAsync(HttpMethod.Get, lab.GroupPath);

        // Act
        await lab.PatchAsync(operation);

        // Assert
        var expected = await lab.Host.RequireAsync(HttpMethod.Get, lab.GroupPath);
        Assert.NotEqual(CursorLab.Version(before), CursorLab.Version(expected));
    }

    [Theory]
    [DatabaseLines(ScimLiveCursorValues.Add)]
    [DatabaseLines(ScimLiveCursorValues.Remove)]
    public async Task Patch_MembershipChange_KeepsTheMemberDirectInTheGroupAndIndirectInTheParent(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetryLab.StartAsync(database, operation, cancellationToken);

        // Act
        await lab.PatchAsync(operation);

        // Assert
        var user = await lab.Host.RequireAsync(HttpMethod.Get, "Users/" + lab.Ids["member"]);
        var affiliations = user
            .GetProperty("groups")
            .EnumerateArray()
            .ToDictionary(
                row => row
                        .GetProperty("value")
                        .GetString()
                    ?? "",
                row => row
                    .GetProperty("type")
                    .GetString(),
                StringComparer.Ordinal);

        Assert.Equal(2, affiliations.Count);
        Assert.Equal("direct", affiliations[lab.Ids["group"]]);
        Assert.Equal("indirect", affiliations[lab.Ids["parent"]]);
    }

    [Theory]
    [DatabaseLines(ScimLiveCursorValues.Add, "removed member")]
    [DatabaseLines(ScimLiveCursorValues.Remove, "member")]
    public async Task Patch_MembershipChange_LeavesTheExpectedMembersInTheGroup(
        int databaseLevel,
        int efLevel,
        string operation,
        string members
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetryLab.StartAsync(database, operation, cancellationToken);

        // Act
        await lab.PatchAsync(operation);

        // Assert
        var group = await lab.Host.RequireAsync(HttpMethod.Get, lab.GroupPath);
        Assert.Equal(
            members
                .Split(' ')
                .Select(role => lab.Ids[role])
                .Order(StringComparer.Ordinal)
                .ToArray(),
            group
                .GetProperty("members")
                .EnumerateArray()
                .Select(row => row
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(ScimLiveCursorValues.Add, true)]
    [DatabaseLines(ScimLiveCursorValues.Remove, false)]
    public async Task Patch_MembershipChange_ShowsGroupsOnTheOtherUserOnlyWhileItIsAssigned(
        int databaseLevel,
        int efLevel,
        string operation,
        bool stillAssigned
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetryLab.StartAsync(database, operation, cancellationToken);

        // Act
        await lab.PatchAsync(operation);

        // Assert
        var other = await lab.Host.RequireAsync(HttpMethod.Get, "Users/" + lab.Ids["removed"]);
        Assert.Equal(stillAssigned, other.TryGetProperty("groups", out var groups) && groups.GetArrayLength() > 0);
    }

    [Theory]
    [DatabaseLines(ScimLiveCursorValues.Add)]
    [DatabaseLines(ScimLiveCursorValues.Remove)]
    public async Task Patch_RetryOfTheMembershipChange_LeavesTheGroupAndBothUsersUnchanged(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetryLab.StartAsync(database, operation, cancellationToken);
        await lab.PatchAsync(operation);
        var before = await lab.ReadViewsAsync();

        // Act
        await lab.PatchAsync(operation);

        // Assert
        var after = await lab.ReadViewsAsync();
        Assert.All(
            Enumerable.Range(0, before.Length),
            index => Assert.True(JsonElement.DeepEquals(before[index], after[index])));
    }

    [Theory]
    [DatabaseLines(ScimLiveCursorValues.Add)]
    [DatabaseLines(ScimLiveCursorValues.Remove)]
    public async Task Patch_RetryOfTheMembershipChange_WritesNoJournalEntryOrMessage(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetryLab.StartAsync(database, operation, cancellationToken);
        await lab.PatchAsync(operation);
        var evidence = await lab.CountEvidenceAsync();

        // Act
        await lab.PatchAsync(operation);

        // Assert
        Assert.Equal(evidence, await lab.CountEvidenceAsync());
    }

    /// <summary>
    /// A user kept in an inner group, a user removed from it, and a parent group that contains the inner group; the
    /// removal case first adds the kept user.
    /// </summary>
    private sealed class RetryLab : IAsyncDisposable
    {
        private RetryLab(
            CursorHost host
        )
        {
            Host = host;
        }

        internal CursorHost Host { get; }

        internal Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);

        internal string GroupPath => "Groups/" + Ids["group"];

        public ValueTask DisposeAsync() => Host.DisposeAsync();

        internal static async Task<RetryLab> StartAsync(
            ScimTestDatabase database,
            string operation,
            CancellationToken cancellationToken
        )
        {
            var lab = new RetryLab(await CursorHost.StartAsync(database, "retry", cancellationToken));
            await lab.CreateAsync();
            foreach (var earlier in ScimLiveCursorValues.RetryLab.Earlier[operation])
            {
                await lab.PatchAsync(earlier);
            }

            return lab;
        }

        internal Task<JsonElement> PatchAsync(
            string operation
        ) => Host.RequireAsync(
            HttpMethod.Patch,
            GroupPath,
            new
            {
                schemas = ScimLiveCursorValues.PatchSchema,
                Operations = new[] { Operation(operation) },
            });

        /// <summary>Reads the group, the kept user and the removed user.</summary>
        internal async Task<JsonElement[]> ReadViewsAsync() =>
        [
            await Host.RequireAsync(HttpMethod.Get, GroupPath),
            await Host.RequireAsync(HttpMethod.Get, "Users/" + Ids["member"]),
            await Host.RequireAsync(HttpMethod.Get, "Users/" + Ids["removed"]),
        ];

        internal async Task<(int Journal, int Messages)> CountEvidenceAsync()
        {
            await using var scope = Host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CursorContext>();

            return (await db
                .Set<ScimJournalEntry>()
                .CountAsync(Host.Token), await db
                .Set<ScimDeliveryMessage>()
                .CountAsync(Host.Token));
        }

        private object Operation(
            string operation
        ) => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [ScimLiveCursorValues.Add] = new
            {
                op = "add",
                path = "members",
                value = new[]
                {
                    new
                    {
                        value = Ids["member"],
                        type = "User",
                    },
                },
            },
            [ScimLiveCursorValues.Remove] = new
            {
                op = "remove",
                path = "members[value eq " + JsonSerializer.Serialize(Ids["removed"]) + "]",
            },
        }[operation];

        private async Task CreateAsync()
        {
            Ids["member"] = await CreateIdAsync(
                "Users",
                new
                {
                    schemas = ScimLiveCursorValues.RetryLab.UserSchema,
                    userName = "retry-kept",
                });

            Ids["removed"] = await CreateIdAsync(
                "Users",
                new
                {
                    schemas = ScimLiveCursorValues.RetryLab.UserSchema,
                    userName = "retry-removed",
                });

            Ids["group"] = await CreateIdAsync(
                "Groups",
                new
                {
                    schemas = ScimLiveCursorValues.RetryLab.GroupSchema,
                    displayName = "retry-inner",
                    members = new[] { new { value = Ids["removed"] } },
                });

            Ids["parent"] = await CreateIdAsync(
                "Groups",
                new
                {
                    schemas = ScimLiveCursorValues.RetryLab.GroupSchema,
                    displayName = "retry-parent",
                    members = new[]
                    {
                        new
                        {
                            value = Ids["group"],
                            type = "Group",
                        },
                    },
                });
        }

        private async Task<string> CreateIdAsync(
            string collection,
            object body
        ) => (await Host.RequireAsync(HttpMethod.Post, collection, body))
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The created resource has no id.");
    }
}
