using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string EntraBinding = "entra";
    private const string ReboundBinding = "rebound";

    [Fact]
    public async Task PatchGroup_AsyncMemberRemovalCarryingAValueWithoutAnEntraBinding_IgnoresTheValueAndAccepts()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEntraProfilesAsync(cancellationToken);
        var (path, member) = await CreateGroupWithAMemberAsync(cancellationToken);

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Patch,
            path,
            new AsyncSend(MemberRemoval(member)) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.True(accepted.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PatchGroup_AsyncMemberRemovalCarryingAValueUnderItsEntraBinding_RemovesTheMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, member) = await ArrangeEntraBoundGroupAsync(cancellationToken);

        // Act
        var txn = await AcceptMemberRemovalAsync(path, member, cancellationToken);
        _authority.CanRun = true;
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);
        var group = await ReadGroupWithoutEntraBindingAsync(path, cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        Assert.False(group.TryGetProperty("members", out _));
    }

    // WHY: The binding changes between acceptance and execution; that order is the contract under test.
    [Fact]
    public async Task PatchGroup_AsyncMemberRemovalCarryingAValueAfterTheBindingChanged_CompletesWith403WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, member) = await ArrangeEntraBoundGroupAsync(cancellationToken);

        // Act
        var txn = await AcceptMemberRemovalAsync(path, member, cancellationToken);

        // WHY: The caller keeps its Entra channel; only the active connection the binding names changes.
        _authority.GroupProvisioningScope = (scope, _) => scope.WithEntraConnection(ReboundBinding);
        _authority.CanRun = true;
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);
        var group = await ReadGroupWithoutEntraBindingAsync(path, cancellationToken);

        // Assert
        Assert.Equal(
            "403",
            completion
                .GetProperty("status")
                .GetString());

        ScimTestExchange.AssertError(
            completion.GetProperty("response"),
            "403",
            null,
            "The original provisioning context is unavailable.");

        Assert.Equal(
            member,
            Assert
                .Single(
                    group
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    private async Task<(string Path, string Member)> ArrangeEntraBoundGroupAsync(
        CancellationToken cancellationToken
    )
    {
        await RestartWithEntraProfilesAsync(cancellationToken);
        await ActivateEntraBindingAsync(EntraBinding, 0, cancellationToken);
        await ActivateEntraBindingAsync(ReboundBinding, 1, cancellationToken);
        var group = await CreateGroupWithAMemberAsync(cancellationToken);
        _authority.GroupProvisioningScope = (scope, _) => scope.WithEntraConnection(EntraBinding);
        _authority.Profile = ScimCompatibilityProfile.Entra;

        return group;
    }

    private async Task<string> AcceptMemberRemovalAsync(
        string path,
        string member,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Patch,
            path,
            new AsyncSend(MemberRemoval(member)) { Async = true },
            cancellationToken);

        if (accepted.StatusCode != HttpStatusCode.Accepted)
        {
            throw new InvalidOperationException("The member removal was not accepted.");
        }

        return accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }

    private async Task<JsonElement> ReadGroupWithoutEntraBindingAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        _authority.GroupProvisioningScope = null;
        _authority.Profile = ScimCompatibilityProfile.Default;
        using var read = await SendAsync(HttpMethod.Get, path, cancellationToken);

        return await ReadAsync(read, cancellationToken);
    }

    private static string MemberRemoval(
        string member
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_patchSchemas,
            Operations = new[]
            {
                new
                {
                    op = "remove",
                    path = "members",
                    value = new[] { new { value = member } },
                },
            },
        });

    private async Task RestartWithEntraProfilesAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder
                    => builder.Services.AddSingleton<IScimEntraProfileAuthority, EntraAdministration>(),
            },
            cancellationToken);
    }

    private async Task ActivateEntraBindingAsync(
        string binding,
        long expectedRevision,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var change = await di
            .ServiceProvider
            .GetRequiredService<EfScimEntraProfiles<Host>>()
            .ChangeAsync(
                new ScimProvisioningScope("tenant", "source", "administrator"),
                binding,
                expectedRevision,
                true,
                cancellationToken);

        Assert.True(change.Accepted);
    }

    private async Task<(string Path, string Member)> CreateGroupWithAMemberAsync(
        CancellationToken cancellationToken
    )
    {
        var member = await CreateUserAsync("removed-member", cancellationToken);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Groups",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.Group.Id },
                    displayName = "entra-removal",
                    members = new[] { new { value = member } },
                }),
            cancellationToken);

        var group = await ReadAsync(created, cancellationToken);

        return ("Groups/"
            + group
                .GetProperty("id")
                .GetString(), member);
    }

    private sealed class EntraAdministration : IScimEntraProfileAuthority
    {
        public bool CanManage(
            ScimProvisioningScope administrator,
            string connectionId
        ) => administrator.ActorId == "administrator";

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimEntraConflict rule,
            string resourceId
        ) => administrator.ActorId == "administrator";

        public string DescribeWriteConflict(
            ScimEntraConflict rule
        ) => "The value conflicts with the Entra profile.";
    }
}
