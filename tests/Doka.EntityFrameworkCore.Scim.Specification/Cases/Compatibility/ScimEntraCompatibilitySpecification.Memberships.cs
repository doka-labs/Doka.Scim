using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimEntraLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraCompatibilitySpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Patch_EntraStyleMemberRemovalFromADefaultCaller_IgnoresTheValueAndSucceeds(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeNestedAsync();
        var group = "Groups/" + lab.IdOf("nested");

        // Act
        var reply = await lab.SendAsync(HttpMethod.Patch, group, lab.EntraRemoval());

        // Assert
        Assert.True(reply.Status is HttpStatusCode.OK or HttpStatusCode.NoContent, reply.Status.ToString());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Patch_EntraStyleMemberRemovalFromAnEntraCaller_RemovesTheUser(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeNestedAsync();
        var group = "Groups/" + lab.IdOf("nested");

        // Act
        var reply = await lab.SendAsync(HttpMethod.Patch, group, lab.EntraRemoval(), "entra");

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var member = Assert.Single(
            reply
                .Body
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            lab.IdOf("one"),
            member
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Patch_EntraStyleRemovalOfAnAbsentMember_ChangesNothing(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeNestedAsync();
        var group = "Groups/" + lab.IdOf("nested");
        await lab.SendAsync(HttpMethod.Patch, group, lab.EntraRemoval(), "entra");
        var extended = await lab.SendAsync(HttpMethod.Patch, group, lab.AddSecondGroup(), "entra");

        // Act
        var repeated = await lab.SendAsync(HttpMethod.Patch, group, lab.EntraRemoval(), "entra");

        // Assert
        var members = repeated
            .Body
            .GetProperty("members")
            .EnumerateArray()
            .Select(member => member
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            new[] { lab.IdOf("one"), lab.IdOf("two") }.Order(StringComparer.Ordinal),
            members.Order(StringComparer.Ordinal));

        Assert.True(JsonElement.DeepEquals(extended.Body, repeated.Body));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Patch_MembershipChanges_JournalAndMapOnlyTheAcceptedChanges(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeNestedAsync();
        var group = "Groups/" + lab.IdOf("nested");

        // Act
        // WHY: The no-op removal must follow the accepted changes, so the patches run in order.
        await lab.SendAsync(HttpMethod.Patch, group, lab.EntraRemoval());
        await lab.SendAsync(HttpMethod.Patch, group, lab.EntraRemoval(), "entra");
        await lab.SendAsync(HttpMethod.Patch, group, lab.AddSecondGroup(), "entra");
        await lab.SendAsync(HttpMethod.Patch, group, lab.EntraRemoval(), "entra");

        // Assert
        Assert.Equal((3, 3), await lab.CountWritesAsync(lab.IdOf("nested")));
    }
}
