using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines("detach")]
    [DatabaseLines("delete")]
    public async Task DeliverAsync_NewLinkBeforeTheMarkerWasDelivered_LeavesTheAccountUnmarked(
        int databaseLevel,
        int efLevel,
        string end
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Lifecycle());
        var user = await run.UserAsync(Hr, true);
        await EndAsync(run, user, end == "detach");
        await run.UserAsync(Hr, true, "two");

        // Act
        await run.DeliverAsync();

        // Assert
        Assert.Equal(new ScimLabState(true, false, ""), await lab.StateAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_NewLinkBeforeTheOwnedDeletionWasDelivered_RequestsNoDeletion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Lifecycle());
        await run.DeleteAsync(Hr, await run.UserAsync(Hr, true));
        await run.UserAsync(Hr, true, "two");

        // Act
        await run.DeliverAsync();

        // Assert
        Assert.DoesNotContain(
            lab.Recipient.Received,
            item => item
                .Payload
                .GetProperty("requestOwnedDeletion")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_LastSourceDeletedWithoutANewLink_RequestsTheOwnedDeletion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Lifecycle());
        await run.DeleteAsync(Hr, await run.UserAsync(Hr, true));

        // Act
        await run.DeliverAsync();

        // Assert
        Assert.True(
            lab
                .Recipient
                .Received[^1]
                .Payload
                .GetProperty("requestOwnedDeletion")
                .GetBoolean());

        Assert.True((await lab.StateAsync()).Marker);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_NewLinkWhileTheOwnedDeletionIsUnconfirmed_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Lifecycle());
        var user = await run.UserAsync(Hr, true);
        await run.DeliverAsync();
        await run.DeleteAsync(Hr, user);
        lab.Recipient.Interrupted = true;
        RequireProgress(ScimDeliveryProgress.Retrying, await run.DeliverOneAsync());

        // Act
        var error = await Record.ExceptionAsync(() => run.UserAsync(Hr, true, "two"));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    private static ScimAccountPolicy Lifecycle() => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        DetachMarker = ScimAccountDetachMarker.OnFinalDetach,
        DeletionMarker = ScimAccountDeletionMarker.OnFinalDeletion,
        DeleteOwnedAccountOnLastSource = true,
    };
}
