using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ManagedProfileCreated_DeliversTheEffectiveValueWithoutOrigins(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var receiver = new Receiver();
        await using var first = ProfileServices.Start(
            database,
            ManagedProfile(1, ["hr"]),
            new Host { Automatic = true },
            false,
            db,
            receiver);

        await first.Store.CreateUserAsync(Hr, new ScimUserCreate("one", DisplayName: "first"), TestCancellationToken);

        // Act
        var progress = await first.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var change = receiver
            .Payload
            .GetProperty("profileFields")[0];

        Assert.Equal(
            "first",
            change
                .GetProperty("Effective")
                .GetString());

        Assert.Empty(
            change
                .GetProperty("Origins")
                .EnumerateArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileAsync_ProfileMappingRemoved_ReleasesTheFieldWithoutReplayingItsValue(
        int databaseLevel,
        int efLevel,
        bool overrideHeld
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var receiver = new Receiver();
        var host = new Host { Automatic = true };
        await using var first = ProfileServices.Start(database, ManagedProfile(1, ["hr"]), host, false, db, receiver);
        var user = await ArrangeDeliveredProfileAsync(first, overrideHeld);
        await using var removed = ProfileServices.Start(
            database,
            ManagedProfile(2, [], mappingId: "replacement"),
            host,
            false,
            db,
            receiver);

        var revision = await TargetRevisionAsync(removed.Admin, Hr, user);

        // Act
        await removed.Admin.ReconcileAsync(Hr, "app", Account, revision, TestCancellationToken);

        // Assert
        var state = await removed.Admin.InspectProfileAsync(Hr, "app", Account, "ProfileName", TestCancellationToken);
        Assert.NotNull(state);
        Assert.False(state.Managed);
        Assert.Equal("replacement", state.MappingId);
        Assert.Equal(2, state.Generation);
        var provenance = Assert.Single(state.Origins);
        Assert.Equal("profile", provenance.ProducingMappingId);
        Assert.Equal(1, provenance.ProducingGeneration);
        var job = await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(r => r.Generation == 2, TestCancellationToken);

        Assert.NotNull(job.Payload);
        using var payload = JsonDocument.Parse(job.Payload);
        var release = payload
            .RootElement
            .GetProperty("profileFields")[0];

        Assert.Equal(
            (int)ScimProfileFieldAction.Release,
            release
                .GetProperty("Action")
                .GetInt32());

        Assert.Equal(
            JsonValueKind.Null,
            release.GetProperty("Effective")
                .ValueKind);

        Assert.Empty(
            release
                .GetProperty("Origins")
                .EnumerateArray());

        Assert.False(release.TryGetProperty("MappingId", out _));
        Assert.DoesNotContain("manual", job.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain("first", job.Payload, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines(false, "current")]
    [DatabaseLines(true, "manual")]
    public async Task ReconcileAsync_ProfileResumedAfterItsRemoval_UsesTheCurrentSourceValue(
        int databaseLevel,
        int efLevel,
        bool overrideHeld,
        string effective
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var receiver = new Receiver();
        var host = new Host { Automatic = true };
        await using var first = ProfileServices.Start(database, ManagedProfile(1, ["hr"]), host, false, db, receiver);
        var user = await ArrangeDeliveredProfileAsync(first, overrideHeld);
        await using var removed = ProfileServices.Start(
            database,
            ManagedProfile(2, [], mappingId: "replacement"),
            host,
            false,
            db,
            receiver);

        await ArrangeReleasedProfileAsync(removed, user);
        await using var resumed = ProfileServices.Start(database, ManagedProfile(3, ["hr"]), host, false, db, receiver);
        var revision = await TargetRevisionAsync(resumed.Admin, Hr, user);

        // Act
        await resumed.Admin.ReconcileAsync(Hr, "app", Account, revision, TestCancellationToken);

        // Assert
        var pending = await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(r => r.Generation == 3, TestCancellationToken);

        Assert.NotNull(pending.Payload);
        using var final = JsonDocument.Parse(pending.Payload);
        var effect = final
            .RootElement
            .GetProperty("profileFields")[0];

        Assert.Equal(
            "current",
            effect
                .GetProperty("Desired")
                .GetString());

        Assert.Equal(
            effective,
            effect
                .GetProperty("Effective")
                .GetString());
    }

    /// <summary>Creates the user, delivers its profile and, when asked, delivers a held override as well.</summary>
    private static async Task<string> ArrangeDeliveredProfileAsync(
        ProfileServices first,
        bool overrideHeld
    )
    {
        var user = (await first.Store.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: "first"),
            TestCancellationToken)).Id;

        RequireOutcome(ScimDeliveryProgress.Confirmed, await first.Dispatcher.DispatchAsync(TestCancellationToken));
        if (overrideHeld)
        {
            await first.Admin.SetProfileOverrideAsync(
                Hr,
                "app",
                Account,
                "ProfileName",
                new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("manual")),
                await TargetRevisionAsync(first.Admin, Hr, user),
                TestCancellationToken);

            RequireOutcome(ScimDeliveryProgress.Confirmed, await first.Dispatcher.DispatchAsync(TestCancellationToken));
        }

        return user;
    }

    /// <summary>
    /// Reconciles the generation without the profile mapping, activates its delivery policy, delivers the release and
    /// lets the source change the value afterwards.
    /// </summary>
    private static async Task ArrangeReleasedProfileAsync(
        ProfileServices removed,
        string user
    )
    {
        await removed.Admin.ReconcileAsync(
            Hr,
            "app",
            Account,
            await TargetRevisionAsync(removed.Admin, Hr, user),
            TestCancellationToken);

        var dispatcher = (EfScimDeliveryDispatcher<Db>)removed.Dispatcher;
        var operations = new ScimProvisioningScope("tenant", "account-admin", "admin");
        RequireOutcome(
            true,
            await dispatcher.ActivatePolicyAsync(operations, "1", (_, _, _, _) => true, 1, TestCancellationToken));

        RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));
        await Replace(
            removed.Store,
            Hr,
            ScimIdentityResourceTypes.User,
            user,
            new JsonObject
            {
                ["userName"] = "one",
                ["displayName"] = "current",
            });
    }
}
