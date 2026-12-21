namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly string[] s_foreignTenants = ["source-b", "tenant-b"];
    private static readonly string[] s_memberWriteMethods = ["POST", "PUT", "PATCH"];

    private static readonly (string Name, int Groups)[] s_memberFilterTargets =
    [
        ("local", 1),
        ("foreign", 0),
        ("missing", 0),
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> ForeignTenants => new(s_foreignTenants);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> ForeignMemberWrites => new(
        s_foreignTenants.SelectMany(other => s_memberWriteMethods.Select(method => (other, method))));

    // WHY: Only the local member is found; a filter on the member of another tenant matches no group.
    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, int> ForeignMemberFilters => new(
        s_foreignTenants.SelectMany(other
            => s_memberFilterTargets.Select(target => (other, target.Name, target.Groups))));

    [Theory]
    [MemberData(nameof(ForeignMemberWrites))]
    public async Task WriteGroup_ForeignMember_ReturnsTheSameInvalidValueErrorAsAMissingMember(
        string other,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenants = await SeparateTenantGroupsAsync(other, cancellationToken);
        using var unknown = await SendMemberWriteAsync(
            tenants,
            new HttpMethod(method),
            tenants.Missing,
            cancellationToken);

        using var unknownError = await ReadAsync(unknown, cancellationToken);

        // Act
        using var foreign = await SendMemberWriteAsync(
            tenants,
            new HttpMethod(method),
            tenants.Foreign,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        using var foreignError = await ReadAsync(foreign, cancellationToken);
        Assert.Equal(
            "invalidValue",
            foreignError
                .RootElement
                .GetProperty("scimType")
                .GetString());

        Assert.True(JsonElement.DeepEquals(unknownError.RootElement, foreignError.RootElement));
    }

    // WHY: Rollback contract: every refused write with a foreign or missing member must leave the journal, both
    // tenants' groups and the candidate user untouched.
    [Theory]
    [MemberData(nameof(ForeignTenants))]
    public async Task WriteGroup_ForeignOrMissingMember_LeavesBothTenantsUnchanged(
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenants = await SeparateTenantGroupsAsync(other, cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, tenants.Group, MembershipOwner, cancellationToken);
        using var foreignBefore = await SendAsync(HttpMethod.Get, tenants.OtherGroup, other, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        if (foreignBefore.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value foreignBefore.Headers.ETag is missing.");
        }

        var changesBefore = await CountJournalEntriesAsync(cancellationToken);

        // Act
        await AttemptForeignAndMissingMemberWritesAsync(tenants, cancellationToken);

        // Assert
        Assert.Equal(changesBefore, await CountJournalEntriesAsync(cancellationToken));
        using var unchanged = await RevalidateAsync(
            tenants.Group,
            MembershipOwner,
            before.Headers.ETag,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        using var foreignUnchanged = await RevalidateAsync(
            tenants.OtherGroup,
            other,
            foreignBefore.Headers.ETag,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotModified, foreignUnchanged.StatusCode);
        using var groupRead = await SendAsync(HttpMethod.Get, tenants.Group, MembershipOwner, cancellationToken);
        using var groupBody = await ReadAsync(groupRead, cancellationToken);
        Assert.Equal(
            tenants.Local,
            Assert
                .Single(
                    groupBody
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());

        using var groupsRead = await SendAsync(HttpMethod.Get, "Groups", MembershipOwner, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, groupsRead.StatusCode);
        using var groupsBody = await ReadAsync(groupsRead, cancellationToken);
        Assert.Equal(
            tenants.Group,
            "Groups/"
            + Assert
                .Single(
                    groupsBody
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());

        using var candidateRead = await SendAsync(
            HttpMethod.Get,
            "Users/" + tenants.Candidate,
            MembershipOwner,
            cancellationToken);

        using var candidateBody = await ReadAsync(candidateRead, cancellationToken);
        Assert.False(candidateBody.RootElement.TryGetProperty("groups", out _));
    }

    [Theory]
    [MemberData(nameof(ForeignMemberFilters))]
    public async Task GetGroups_MemberValueFilterAfterRefusedWrites_FindsOnlyTheLocalMember(
        string other,
        string target,
        int groups
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenants = await SeparateTenantGroupsAsync(other, cancellationToken);
        await AttemptForeignAndMissingMemberWritesAsync(tenants, cancellationToken);
        var id = target switch
        {
            "local" => tenants.Local,
            "foreign" => tenants.Foreign,
            _ => tenants.Missing,
        };

        var filter = Uri.EscapeDataString("members.value eq " + JsonSerializer.Serialize(id));

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "Groups?filter=" + filter,
            MembershipOwner,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var list = await ReadAsync(response, cancellationToken);
        var found = list
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(resource => "Groups/"
                + resource
                    .GetProperty("id")
                    .GetString())
            .ToArray();

        Assert.Equal(
            Enumerable
                .Repeat(tenants.Group, groups)
                .ToArray(),
            found);
    }

    private async Task<SeparateTenants> SeparateTenantGroupsAsync(
        string other,
        CancellationToken cancellationToken
    )
    {
        var local = await CreateUserAsync(MembershipOwner, "member", cancellationToken);
        var candidate = await CreateUserAsync(MembershipOwner, "candidate", cancellationToken);
        var foreign = await CreateUserAsync(other, "member", cancellationToken);
        var group = await CreateGroupAsync(MembershipOwner, [local], cancellationToken);
        var otherGroup = await CreateGroupAsync(other, [foreign], cancellationToken);
        var missing = Guid
            .NewGuid()
            .ToString("D");

        return new SeparateTenants(local, candidate, foreign, missing, group, otherGroup);
    }

    private async Task AttemptForeignAndMissingMemberWritesAsync(
        SeparateTenants tenants,
        CancellationToken cancellationToken
    )
    {
        foreach (var method in s_memberWriteMethods)
        {
            using var missing = await SendMemberWriteAsync(
                tenants,
                new HttpMethod(method),
                tenants.Missing,
                cancellationToken);

            using var foreign = await SendMemberWriteAsync(
                tenants,
                new HttpMethod(method),
                tenants.Foreign,
                cancellationToken);
        }
    }

    private Task<HttpResponseMessage> SendMemberWriteAsync(
        SeparateTenants tenants,
        HttpMethod method,
        string id,
        CancellationToken cancellationToken
    )
    {
        var members = new[] { tenants.Candidate, id }
            .Select(value => new { value })
            .ToArray();

        var body = method == HttpMethod.Patch
            ? JsonSerializer.Serialize(
                new
                {
                    schemas = s_patchSchemas,
                    Operations = members.Select(member => new
                    {
                        op = "add",
                        path = "members",
                        value = new[] { member },
                    }),
                })
            : JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.Group.Id },
                    displayName = "changed",
                    members,
                });

        return SendAsync(
            method,
            method == HttpMethod.Post
                ? "Groups"
                : tenants.Group,
            MembershipOwner,
            body,
            cancellationToken);
    }

    private sealed record SeparateTenants(
        string Local,
        string Candidate,
        string Foreign,
        string Missing,
        string Group,
        string OtherGroup
    );
}
