namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines("User", "alpha")]
    [DatabaseLines("Group", "inner")]
    public async Task GetAsync_UnderAChangedReferenceCatalog_Returns503(
        int databaseLevel,
        int efLevel,
        string type,
        string role
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        var catalog = new ScimProvisioningScope(
            ScimSearchCaseValues.MembershipLab.Scope.TenantId,
            ScimSearchCaseValues.MembershipLab.Scope.SourceId,
            ScimSearchCaseValues.MembershipLab.Scope.ActorId,
            serviceBase: ScimSearchCaseValues.MembershipLab.Scope.ServiceBase,
            referenceTypes: [ScimIdentityResourceTypes.User]);

        // Act
        var error =
            await Record.ExceptionAsync(() => ReadThroughTheStoreAsync(lab, catalog, type, membership.Ids[role]));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("User", "alpha")]
    [DatabaseLines("Group", "inner")]
    public async Task GetAsync_UnderTheOriginalCatalog_ReturnsTheResource(
        int databaseLevel,
        int efLevel,
        string type,
        string role
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);

        // Act
        var id = await ReadThroughTheStoreAsync(
            lab,
            ScimSearchCaseValues.MembershipLab.Scope,
            type,
            membership.Ids[role]);

        // Assert
        Assert.Equal(membership.Ids[role], id);
    }

    [Theory]
    [DatabaseLines("members.value eq \"{ALPHA}\"")]
    [DatabaseLines("members.$ref eq \"Users/{beta}\"")]
    [DatabaseLines("members.$ref sw \"../v3/Users/\"")]
    [DatabaseLines("members.$ref lt \"https://zzz.example/Devices/X\"")]
    [DatabaseLines("members.$ref gt \"https://aaa.example/Users/x\"")]
    [DatabaseLines("members[display eq \"one\" and type eq null]")]
    [DatabaseLines("members[display eq \"two\" and type eq null]")]
    [DatabaseLines("members.value eq null")]
    [DatabaseLines("members pr")]
    [DatabaseLines("members[not (display pr)]")]
    public async Task SearchAsync_GroupMembershipFilter_SelectsWhatTheEvaluatorSelects(
        int databaseLevel,
        int efLevel,
        string template
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        var filter = Parse(membership.Fill(template));
        var snapshots = await membership.ReadAsync(ScimIdentityResourceTypes.Group, "inner", "outer");

        // Act
        var result = await lab.FindAsync(
            MembershipLab.Request(ScimSearchCaseValues.MembershipLab.Scope, ScimIdentityResourceTypes.Group) with
            {
                Filter = filter,
            });

        // Assert
        var expected = Evaluate(filter, ScimIdentityResourceTypes.Group, snapshots);
        Assert.Equal(
            expected,
            result
                .Resources
                .Select(item => item.Id)
                .Order()
                .ToArray());

        Assert.Equal(expected.Length, result.TotalResults);
    }

    [Theory]
    [DatabaseLines("groups[type eq \"indirect\" and display eq \"outer\"]")]
    [DatabaseLines("groups.value eq \"{inner}\"")]
    [DatabaseLines("groups.$ref eq \"https://scim.example/scim/v9/Groups/{outer}\"")]
    [DatabaseLines("groups.$ref co \"/v2/Groups/\"")]
    [DatabaseLines("groups.$ref gt \"https://scim.example/scim/v9/Groups/00\"")]
    [DatabaseLines("groups[type eq \"direct\" and display eq \"outer\"]")]
    public async Task SearchAsync_UserMembershipFilter_SelectsWhatTheEvaluatorSelects(
        int databaseLevel,
        int efLevel,
        string template
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        var filter = Parse(membership.Fill(template));
        var snapshots = await membership.ReadAsync(ScimIdentityResourceTypes.User, "alpha", "beta");

        // Act
        var result = await lab.FindAsync(
            MembershipLab.Request(ScimSearchCaseValues.MembershipLab.Scope, ScimIdentityResourceTypes.User) with
            {
                Filter = filter,
            });

        // Assert
        var expected = Evaluate(filter, ScimIdentityResourceTypes.User, snapshots);
        Assert.Equal(
            expected,
            result
                .Resources
                .Select(item => item.Id)
                .Order()
                .ToArray());

        Assert.Equal(expected.Length, result.TotalResults);
    }

    [Theory]
    [DatabaseLines(0, "alpha")]
    [DatabaseLines(1, "beta")]
    public async Task SearchAsync_IndirectMembersOfTheOnlyRelatedGroup_PagesBothUsersWithTheIndirectLink(
        int databaseLevel,
        int efLevel,
        int pageIndex,
        string expected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        var request = IndirectUsers(membership);
        var first = await lab.FindAsync(request);
        var requests = new Dictionary<int, ScimIdentitySearchRequest>
        {
            [0] = request,
            [1] = request with { After = first.Next },
        };

        // Act
        var page = await lab.FindAsync(requests[pageIndex]);

        // Assert
        Assert.Equal(2, first.TotalResults);
        Assert.Equal(
            membership.Ids[expected],
            Assert.Single(page.Resources)
                .Id);

        var link = Assert.Single(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("groups")
                .EnumerateArray());

        Assert.Equal(
            membership.Ids["outer"],
            link
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "indirect",
            link
                .GetProperty("type")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_DirectMembershipBeyondTheRelatedGroups_FindsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(IndirectUsers(membership) with { Filter = Parse("groups[type eq \"direct\"]") });

        // Assert
        Assert.Empty(page.Resources);
        Assert.Equal(0, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_GroupUnderAReaderRelatedToOneMember_ShowsOnlyThatMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(membership.Allowed);

        // Assert
        var members = Assert
            .IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false)[0]
            .Resource
            .GetProperty("members");

        Assert.Equal(
            membership.Ids["alpha"],
            Assert
                .Single(members.EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ReferenceOfAnUnrelatedMember_FindsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(
            membership.Allowed with
            {
                Filter = Parse(membership.Fill("members.$ref eq \"Users/{beta}\"")),
            });

        // Assert
        Assert.Equal(0, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberPresenceWithoutReadableDisplays_CountsTheGroupOfTheRelatedMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(
            membership.Allowed with
            {
                Filter = Parse("members pr"),
                CanReadField = (_, path) => path != "members.display",
            });

        // Assert
        Assert.Equal(1, page.TotalResults);
    }

    [Theory]
    [DatabaseLines("Group", "inner", "members", "ScimGroupMembers")]
    [DatabaseLines("User", "alpha", "groups", "ScimGroupAffiliations")]
    public async Task GetAsync_ReaderRelatedToNoResource_OmitsMembershipsWithoutReadingTheirTable(
        int databaseLevel,
        int efLevel,
        string type,
        string role,
        string field,
        string table
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        lab.Observer.Reads.Clear();

        // Act
        var read = await lab.Store.GetAsync(
            membership.Related(),
            ScimSearchCaseValues.Types[type],
            membership.Ids[role],
            lab.Token);

        // Assert
        Assert.NotNull(read);
        Assert.False(read.Resource.TryGetProperty(field, out _));
        Assert.DoesNotContain(lab.Observer.Reads, sql => sql.Contains(table, StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_AbsentMembersForAReaderRelatedToNoResource_FindsTheGroupWithoutMembers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(
            membership.Allowed with
            {
                Scope = membership.Related(),
                Filter = Parse("not (members pr)"),
            });

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.False(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource
                .TryGetProperty("members", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SiteWithARelativeGroupReference_KeepsTheReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);

        // Act
        var site = await membership.CreateSiteAsync();

        // Assert
        Assert.Equal(
            membership.MemberRef,
            site
                .Resource
                .GetProperty("members")[0]
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SiteMemberDisplay_FindsTheSiteWithItsMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateSiteAsync();

        // Act
        var aliases = await lab.FindAsync(membership.AliasRequest);

        // Assert
        Assert.Equal(
            membership.Ids["site"],
            Assert.Single(aliases.Resources)
                .Id);

        Assert.Equal(
            membership.Ids["unit"],
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(aliases.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines("https://scim.example/scim/v9/", 1)]
    [DatabaseLines("https://scim.example/other/v9/", 0)]
    public async Task SearchAsync_SiteMemberByAbsoluteReference_MatchesOnlyBelowTheServiceRoot(
        int databaseLevel,
        int efLevel,
        string root,
        int matches
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateSiteAsync();

        // Act
        var page = await lab.FindAsync(
            membership.AliasRequest with
            {
                Filter = Parse("members.$ref eq " + JsonSerializer.Serialize(root + membership.MemberRef)),
            });

        // Assert
        Assert.Equal(
            Enumerable
                .Repeat(membership.Ids["site"], matches)
                .ToArray(),
            page
                .Resources
                .Select(row => row.Id)
                .ToArray());

        Assert.Equal(matches, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByMemberDisplayWithHiddenReferences_SortsAndLimitsInTheDatabase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();
        lab.Observer.Reads.Clear();

        // Act
        var sorted = await lab.FindAsync(membership.VisibleEdges);

        // Assert
        Assert.Contains(
            lab.Observer.Reads,
            sql => sql.Contains("ScimGroupMembers", StringComparison.Ordinal)
                && sql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)
                && (sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
                    || sql.Contains("FETCH NEXT", StringComparison.OrdinalIgnoreCase)
                    || sql.Contains("TOP(", StringComparison.OrdinalIgnoreCase)));

        Assert.Equal(membership.Ids["hidden-first"], sorted.Resources[0].Id);
    }

    [Theory]
    [DatabaseLines(false, "hidden-first bravo missing-first")]
    [DatabaseLines(true, "missing-first bravo hidden-first")]
    public async Task SearchAsync_SortedByMemberDisplay_OrdersByTheFirstReadableDisplay(
        int databaseLevel,
        int efLevel,
        bool descending,
        string order
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();

        // Act
        var sorted = await lab.FindAsync(membership.VisibleEdges with { Descending = descending });

        // Assert
        Assert.Equal(
            order
                .Split(' ')
                .Select(role => membership.Ids[role])
                .ToArray(),
            sorted
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstPageSortedByMemberDisplay_ReturnsTheGroupWithItsReadableMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();

        // Act
        var page = await lab.FindAsync(membership.VisibleEdges with { Count = 1 });

        // Assert
        Assert.Equal(3, page.TotalResults);
        Assert.Equal(
            membership.Ids["hidden-first"],
            Assert.Single(page.Resources)
                .Id);

        var projected = Assert.Single(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            "Alpha",
            projected
                .GetProperty("display")
                .GetString());

        Assert.NotNull(page.Next);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SecondGroupSortedByMemberDisplayByCursorOrOffset_ReturnsBravo(
        int databaseLevel,
        int efLevel,
        bool byOffset
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();
        var first = await lab.FindAsync(membership.VisibleEdges with { Count = 1 });
        var requests = new Dictionary<bool, ScimIdentitySearchRequest>
        {
            [false] = membership.VisibleEdges with
            {
                Count = 1,
                After = first.Next,
            },
            [true] = membership.VisibleEdges with
            {
                Count = 1,
                StartIndex = 2,
            },
        };

        // Act
        var page = await lab.FindAsync(requests[byOffset]);

        // Assert
        Assert.Equal(
            membership.Ids["bravo"],
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_AbsentReadableDisplay_FindsOnlyTheGroupWhoseFirstMemberLacksIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();

        // Act
        var page = await lab.FindAsync(Negation(membership));

        // Assert
        Assert.Equal(
            membership.Ids["missing-first"],
            Assert.Single(page.Resources)
                .Id);

        Assert.Equal(1, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_AbsentDisplayWithEveryFieldReadable_AlsoFindsTheGroupWithTheHiddenReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();

        // Act
        var page = await lab.FindAsync(Negation(membership) with { CanReadField = (_, _) => true });

        // Assert
        Assert.Equal(2, page.TotalResults);
        Assert.Contains(page.Resources, row => row.Id == membership.Ids["hidden-first"]);
    }

    [Theory]
    [DatabaseLines("members[not (display pr)]", 1)]
    [DatabaseLines("members pr", 0)]
    public async Task SearchAsync_GroupWithAnEmptyDisplay_CountsAsAMemberWithoutDisplay(
        int databaseLevel,
        int efLevel,
        string filter,
        int total
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();

        // Act
        var page = await lab.FindAsync(
            Negation(membership) with
            {
                AllowedIds = [membership.Ids["empty-display"]],
                Filter = Parse(filter),
            });

        // Assert
        Assert.Equal(total, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_OnlyMemberDisplaysReadable_ReturnsEachMemberWithItsDisplayOnly(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        await membership.CreateEdgeGroupsAsync();
        lab.Observer.Reads.Clear();

        // Act
        var page = await lab.FindAsync(
            membership.VisibleEdges with
            {
                SortBy = null,
                AllowedIds = [membership.Ids["hidden-first"], membership.Ids["empty-display"]],
                CanReadField = (_, path)
                    => !path.StartsWith("members.", StringComparison.Ordinal) || path == "members.display",
            });

        // Assert
        var displays = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [membership.Ids["hidden-first"]] = "Alpha",
            [membership.Ids["empty-display"]] = string.Empty,
        };

        Assert.Equal(
            2,
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false)
                .Count);

        Assert.All(
            page.Snapshots,
            snapshot =>
            {
                var member = Assert.Single(
                    snapshot
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray());

                var leaf = Assert.Single(member.EnumerateObject());
                Assert.Equal("display", leaf.Name);
                Assert.Equal(displays[MembershipLab.IdOf(snapshot)], leaf.Value.GetString());
            });

        var snapshotSql = Assert.Single(
            lab.Observer.Reads,
            sql => sql.Contains("ScimGroupMembers", StringComparison.Ordinal));

        Assert.Contains(
            "Display IS NOT NULL",
            snapshotSql
                .Replace("\"", "")
                .Replace("`", "")
                .Replace("]", ""),
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnUnreadableMemberDisplays_Returns403WithoutAnyRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var membership = await MembershipLab.StartAsync(lab);
        lab.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            membership.Allowed with
            {
                Filter = Parse("members[display pr]"),
                CanReadField = (_, path) => path != "members.display",
            }));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Empty(lab.Observer.Reads);
    }

    /// <summary>Reads a user or a group through the typed store and returns its id.</summary>
    private static Task<string?> ReadThroughTheStoreAsync(
        SearchLab lab,
        ScimProvisioningScope scope,
        string type,
        string id
    ) => new Dictionary<string, Func<Task<string?>>>(StringComparer.Ordinal)
    {
        ["User"] = async () => (await lab.Store.GetUserAsync(scope, id, lab.Token))?.Id,
        ["Group"] = async () => (await lab.Store.GetGroupAsync(scope, id, lab.Token))?.Id,
    }[type]();

    private static string?[] Evaluate(
        ScimFilter filter,
        ScimResourceTypeDefinition type,
        List<ScimResourceSnapshot> snapshots
    )
    {
        var matches =
            new ScimFilterEvaluator(serviceBase: ScimSearchCaseValues.MembershipLab.Scope.ServiceBase).Bind(
                filter,
                type);

        return snapshots
            .Where(item => matches(item.Resource))
            .Select(item => item
                .Resource
                .GetProperty("id")
                .GetString())
            .Order()

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>
    /// Gets pages of one user indirectly in the outer group, for a reader related only to that group.
    /// </summary>
    private static ScimIdentitySearchRequest IndirectUsers(
        MembershipLab membership
    ) => MembershipLab.Request(membership.Related("outer"), ScimIdentityResourceTypes.User) with
    {
        Filter = Parse(membership.Fill("groups[value eq \"{outer}\" and type eq \"indirect\"]")),
        SortBy = "userName",
        Count = 1,
    };

    private static ScimIdentitySearchRequest Negation(
        MembershipLab membership
    ) => membership.VisibleEdges with
    {
        Filter = Parse("members[not (display pr)]"),
        SortBy = null,
    };
}
