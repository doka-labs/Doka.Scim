using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipPatchSpecification<TServer>
{
    [Theory]
    [DatabaseLines("tenant", "second-source")]
    [DatabaseLines("second-tenant", "source")]
    public async Task PatchAsync_NestedGroupOfAnotherScopeWithTheSameExternalId_ReturnsInvalidValueWithoutAJournal(
        int databaseLevel,
        int efLevel,
        string otherTenant,
        string otherSource
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var twins = await ArrangeTwinScopesAsync(lab, otherTenant, otherSource, cancellationToken);
        var journal = lab.Db.Set<ScimJournalEntry>();
        var beforeCount = await journal.CountAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.PatchAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            twins.Parent,
            AddMember(twins.OtherChild),
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Equal(beforeCount, await journal.CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines("tenant", "second-source")]
    [DatabaseLines("second-tenant", "source")]
    public async Task DeleteAsync_NestedGroupWhoseExternalIdsMatchAnotherScope_ChangesOnlyItsOwnScope(
        int databaseLevel,
        int efLevel,
        string otherTenant,
        string otherSource
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var twins = await ArrangeTwinScopesAsync(lab, otherTenant, otherSource, cancellationToken);
        var before =
            await lab.Store.GetAsync(twins.Other, ScimMembershipPatchValues.Users, twins.OtherUser, cancellationToken)
            ?? throw new InvalidOperationException("The arranged user of the other scope is missing.");

        var otherCount = await lab
            .Db
            .Set<ScimJournalEntry>()
            .CountAsync(row => row.TenantId == otherTenant && row.SourceId == otherSource, cancellationToken);

        var rejected = await Record.ExceptionAsync(() => lab.Store.PatchAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            twins.Parent,
            AddMember(twins.OtherChild),
            null,
            cancellationToken));

        if (rejected is not ScimProtocolException)
        {
            throw new InvalidOperationException("The arranged cross-scope nesting was not rejected.");
        }

        // Act
        await lab.Store.DeleteAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            twins.Child,
            null,
            cancellationToken);

        // Assert
        await using var reader = lab.NewContext();
        var committed = CreateStore(reader);
        var after = await committed.GetAsync(
            twins.Other,
            ScimMembershipPatchValues.Users,
            twins.OtherUser,
            cancellationToken);

        Assert.NotNull(after);
        Assert.Equal(before.Revision, after.Revision);
        var memberships = await ReadAffiliationsAsync(committed, twins.Other, twins.OtherUser, cancellationToken);
        Assert.Equal(2, memberships.Count);
        Assert.Equal("direct", memberships[twins.OtherChild]);
        Assert.Equal("indirect", memberships[twins.OtherParent]);
        Assert.Equal(
            otherCount,
            await reader
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.TenantId == otherTenant && row.SourceId == otherSource, cancellationToken));

        var changed = await committed.GetAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Users,
            twins.User,
            cancellationToken);

        Assert.NotNull(changed);
        Assert.False(changed.Resource.TryGetProperty("groups", out _));
    }

    private static ImmutableArray<ScimPatchOperation> AddMember(
        string member
    ) => Patch($$"""[{"op":"add","path":"members","value":[{"value":"{{member}}"}]}]""");

    private static async Task<TwinScopes> ArrangeTwinScopesAsync(
        MembershipLab lab,
        string otherTenant,
        string otherSource,
        CancellationToken cancellationToken
    )
    {
        var store = lab.Store;
        var other = new ScimProvisioningScope(otherTenant, otherSource, "directory");
        var user = (await store.CreateUserAsync(
            ScimMembershipPatchValues.Directory,
            new ScimUserCreate("member", "employee-1"),
            cancellationToken)).Id;

        var otherUser = (await store.CreateUserAsync(
            other,
            new ScimUserCreate("member", "employee-1"),
            cancellationToken)).Id;

        var child = await GroupAsync(
            store,
            ScimMembershipPatchValues.Directory,
            "child",
            [user],
            "team-1",
            cancellationToken);

        var parent = await GroupAsync(
            store,
            ScimMembershipPatchValues.Directory,
            "parent",
            [child],
            "division-1",
            cancellationToken);

        var otherChild = await GroupAsync(store, other, "child", [otherUser], "team-1", cancellationToken);
        var otherParent = await GroupAsync(store, other, "parent", [otherChild], "division-1", cancellationToken);

        return new TwinScopes(
            other,
            user,
            otherUser,
            child,
            parent,
            otherChild,
            otherParent);
    }

    /// <summary>The same user, child group and parent group, with equal external ids, in two scopes.</summary>
    private sealed record TwinScopes(
        ScimProvisioningScope Other,
        string User,
        string OtherUser,
        string Child,
        string Parent,
        string OtherChild,
        string OtherParent
    );
}
