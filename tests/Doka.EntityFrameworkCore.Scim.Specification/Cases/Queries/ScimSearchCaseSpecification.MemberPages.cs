namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, true, "Alpha", null)]
    [DatabaseLines(true, true, null, null)]
    [DatabaseLines(true, false, "Alpha", "Aaron")]
    public async Task GetAsync_GroupsUnderAMemberReadPolicy_ShowTheFirstReadableMemberDisplay(
        int databaseLevel,
        int efLevel,
        bool allowReference,
        bool allowFirstTarget,
        string? alpha,
        string? unassigned
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var pages = await MemberPageLab.StartAsync(lab, allowReference, allowFirstTarget);

        // Act
        var displays = await pages.ReadFirstDisplaysAsync();

        // Assert
        Assert.Equal(alpha, displays[pages.Ids["alpha"]]);
        Assert.Equal("Bravo", displays[pages.Ids["bravo"]]);
        Assert.Equal(unassigned, displays[pages.Ids["unassigned"]]);
    }

    [Theory]
    [DatabaseLines(false, true, false)]
    [DatabaseLines(false, true, true)]
    [DatabaseLines(true, true, false)]
    [DatabaseLines(true, true, true)]
    [DatabaseLines(true, false, false)]
    [DatabaseLines(true, false, true)]
    public async Task SearchAsync_PagesOfOneSortedByMemberDisplay_ReturnTheGroupsInDisplayOrder(
        int databaseLevel,
        int efLevel,
        bool allowReference,
        bool allowFirstTarget,
        bool descending
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var pages = await MemberPageLab.StartAsync(lab, allowReference, allowFirstTarget);
        var expected = MemberPageLab.Order(await pages.ReadFirstDisplaysAsync(), descending);

        // Act
        var walk = await pages.WalkAsync(descending);

        // Assert
        Assert.Equal(expected, walk.Ids);
        Assert.All(walk.HasNext.SkipLast(1), Assert.True);
    }

    [Theory]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    [DatabaseLines(true, false)]
    public async Task SearchAsync_PagesSortedByMemberDisplay_SortAndLimitInTheDatabase(
        int databaseLevel,
        int efLevel,
        bool allowReference,
        bool allowFirstTarget
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var pages = await MemberPageLab.StartAsync(lab, allowReference, allowFirstTarget);

        // Act
        var walk = await pages.WalkAsync(false);

        // Assert
        Assert.All(walk.Limited, Assert.True);
    }

    private sealed record MemberWalk(
        string[] Ids,
        bool[] HasNext,
        bool[] Limited
    );

    /// <summary>
    /// Three groups whose first member is reachable only by reference, carries a display, or lacks one, read under a
    /// policy that may hide references and may not relate the first target.
    /// </summary>
    private sealed class MemberPageLab
    {
        private readonly bool _allowFirstTarget;
        private readonly bool _allowReference;

        private readonly SearchLab _lab;

        private MemberPageLab(
            SearchLab lab,
            bool allowReference,
            bool allowFirstTarget
        )
        {
            _lab = lab;
            _allowReference = allowReference;
            _allowFirstTarget = allowFirstTarget;
        }

        internal Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);

        private ScimProvisioningScope Authorized => new ScimProvisioningScope(
            ScimSearchCaseValues.MemberPageLab.Scope.TenantId,
            ScimSearchCaseValues.MemberPageLab.Scope.SourceId,
            ScimSearchCaseValues.MemberPageLab.Scope.ActorId,
            serviceBase: ScimSearchCaseValues.MemberPageLab.Scope.ServiceBase,
            relatedIds: Targets()).WithReadPolicy(CanRead);

        internal static async Task<MemberPageLab> StartAsync(
            SearchLab lab,
            bool allowReference,
            bool allowFirstTarget
        )
        {
            var pages = new MemberPageLab(lab, allowReference, allowFirstTarget);
            foreach (var name in new[] { "first", "second", "third" })
            {
                pages.Ids[name] = (await lab.Store.CreateUserAsync(
                    ScimSearchCaseValues.MemberPageLab.Scope,
                    new ScimUserCreate(name),
                    lab.Token)).Id;
            }

            pages.Ids["alpha"] = await pages.GroupAsync(
                "ref only",
                new Dictionary<string, string> { ["$ref"] = "Users/" + pages.Ids["first"] },
                new
                {
                    value = pages.Ids["second"],
                    display = "Alpha",
                });

            pages.Ids["bravo"] = await pages.GroupAsync(
                "control",
                new
                {
                    value = pages.Ids["third"],
                    display = "Bravo",
                });

            pages.Ids["unassigned"] = await pages.GroupAsync(
                "visible without display",
                new { value = pages.Ids["first"] },
                new
                {
                    value = pages.Ids["second"],
                    display = "Aaron",
                });

            return pages;
        }

        /// <summary>Orders the groups by their first readable display: missing displays last, ties by id.</summary>
        internal static string[] Order(
            Dictionary<string, string?> displays,
            bool descending
        ) => ScimSearchCaseValues
            .MemberPageLab
            .Orders[descending](displays)
            .ThenBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => entry.Key)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        /// <summary>Reads the display of the first member of every group under the policy.</summary>
        internal async Task<Dictionary<string, string?>> ReadFirstDisplaysAsync()
        {
            var displays = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var role in new[] { "alpha", "bravo", "unassigned" })
            {
                var row = await _lab.Store.GetAsync(Authorized, ScimIdentityResourceTypes.Group, Ids[role], _lab.Token)
                    ?? throw new InvalidOperationException("The group of the case is missing.");

                var member = row
                    .Resource
                    .GetProperty("members")[0];

                displays[Ids[role]] = member.TryGetProperty("display", out var display)
                    ? display.GetString()
                    : null;
            }

            return displays;
        }

        /// <summary>
        /// Reads the groups one page at a time and records whether each page was cut in the database.
        /// </summary>
        internal async Task<MemberWalk> WalkAsync(
            bool descending
        )
        {
            var request = new ScimIdentitySearchRequest(
                Authorized,
                ScimIdentityResourceTypes.Group,
                null,
                "members.display",
                descending,
                1,
                1,
                false,
                null,
                CanRead,
                [Ids["alpha"], Ids["bravo"], Ids["unassigned"]]);

            List<string> ids = [];
            List<bool> hasNext = [];
            List<bool> limited = [];
            for (var index = 0; index < 3; index++)
            {
                _lab.Observer.Reads.Clear();
                var page = await _lab.FindAsync(request);
                ids.Add(
                    page.Resources.Single()
                        .Id);

                hasNext.Add(page.Next is not null);
                limited.Add(
                    _lab.Observer.Reads.Any(sql => sql.Contains("ScimGroupMembers", StringComparison.Ordinal)
                        && sql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)
                        && _lab.Database.LimitsRows(sql)));

                request = request with { After = page.Next };
            }

            return new MemberWalk([.. ids], [.. hasNext], [.. limited]);
        }

        private bool CanRead(
            string schema,
            string path
        ) => _allowReference || path != "members.$ref";

        private string[] Targets() => _allowFirstTarget
            ? [Ids["first"], Ids["second"], Ids["third"]]
            : [Ids["second"], Ids["third"]];

        private async Task<string> GroupAsync(
            string label,
            params object[] members
        )
        {
            var type = ScimIdentityResourceTypes.Group;
            var body = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    displayName = label,
                    members,
                });

            var row = await _lab.Store.CreateAsync(
                ScimSearchCaseValues.MemberPageLab.Scope,
                type,
                ScimResourceInputValidator.Parse(body, type),
                _lab.Token);

            return MembershipLab.IdOf(row);
        }
    }
}
