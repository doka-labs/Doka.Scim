using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string MutuallyDependentCreates = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"a","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"first",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:b"}}}},
        {"method":"POST","path":"/Users","bulkId":"b","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"second",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:a"}}}}]}
        """;

    // WHY: Claiming the dependency component and letting it finish is one sequence; the contract is that every
    // member reads active while the component executes and that all settle without a withdrawn claim.
    [Fact]
    public async Task PostBulk_DependencyComponentExecutes_MembersReadActiveAndSettleWithoutARelease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(1, cancellationToken);
        var (claimed, proceed) = observer.PauseAfter(ClaimStatement.Claim, 2);
        _authority.CanRun = true;

        // Act
        var directory = await AcceptAsync("Bulk", MutuallyDependentCreates, cancellationToken);
        await claimed.WaitAsync(cancellationToken);
        var active = await ObserveMembersAsync(directory, cancellationToken);
        proceed.SetResult();
        var statuses = await MemberStatusesAsync(directory, cancellationToken);
        await using var blocking = await HoldPermitAsync(cancellationToken);
        var completed = await ObserveMembersAsync(directory, cancellationToken);

        // Assert
        Assert.Equal(new ScimAsyncBacklog(0, 2, 0), active.Recent);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 2), active.Aged);
        Assert.All(active.Started, started => Assert.NotNull(started));
        Assert.Equal(["201", "201"], statuses);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), completed.Recent);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), completed.Aged);
        Assert.Equal(2, observer.Claims);
        Assert.Equal(0, observer.Releases);
    }

    // WHY: A failed attempt of the dependency component and its retry are one recovery scenario; the contract is
    // that the failure returns every member to waiting and that the next attempt completes all of them once.
    [Fact]
    public async Task PostBulk_DependencyComponentAttemptFails_EveryMemberWaitsAndTheNextAttemptCompletesAll()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(1, cancellationToken);
        observer.FailTheNextCreate();
        var (released, proceed) = observer.PauseAfter(ClaimStatement.Release, 2);
        _authority.CanRun = true;

        // Act
        var directory = await AcceptAsync("Bulk", MutuallyDependentCreates, cancellationToken);
        await released.WaitAsync(cancellationToken);
        (ScimAsyncBacklog Recent, ScimAsyncBacklog Aged, DateTimeOffset?[] Started) afterTheFailure;
        await using (await HoldPermitBehindTheWorkerAsync(proceed, cancellationToken))
        {
            afterTheFailure = await ObserveMembersAsync(directory, cancellationToken);
        }

        var statuses = await MemberStatusesAsync(directory, cancellationToken);
        await using var blocking = await HoldPermitAsync(cancellationToken);
        var completed = await ObserveMembersAsync(directory, cancellationToken);
        var users = await UserNamesAsync(cancellationToken);

        // Assert
        Assert.Equal(new ScimAsyncBacklog(2, 0, 0), afterTheFailure.Recent);
        Assert.Equal(new ScimAsyncBacklog(2, 0, 0), afterTheFailure.Aged);
        Assert.All(afterTheFailure.Started, Assert.Null);
        Assert.Equal(["201", "201"], statuses);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), completed.Recent);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), completed.Aged);
        Assert.Equal(4, observer.Claims);
        Assert.Equal(2, observer.Releases);
        Assert.Equal(["first", "second"], users.Order(StringComparer.Ordinal));
    }

    private async Task<(ScimAsyncBacklog Recent, ScimAsyncBacklog Aged, DateTimeOffset?[] Started)> ObserveMembersAsync(
        string directory,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var started = new DateTimeOffset?[2];
        for (var index = 0; index < started.Length; index++)
        {
            var record = await store.FindResultAsync(
                ScimSecurityEvents.BulkTransaction(directory, index),
                s_original,
                cancellationToken);

            started[index] = record?.Started;
        }

        return (await store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken),
            await store.GetBacklogAsync(DateTimeOffset.MaxValue, cancellationToken), started);
    }

    private async Task<string?[]> MemberStatusesAsync(
        string directory,
        CancellationToken cancellationToken
    )
    {
        var statuses = new string?[2];
        for (var index = 0; index < statuses.Length; index++)
        {
            var claims = await ScimSetCodec.VerifyAsync(
                await ResultAsync($"AsyncResults/{directory}/{index}", cancellationToken),
                Authority.Issuer,
                Authority.Audience,
                _authority.Key);

            statuses[index] = claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString();
        }

        return statuses;
    }
}
