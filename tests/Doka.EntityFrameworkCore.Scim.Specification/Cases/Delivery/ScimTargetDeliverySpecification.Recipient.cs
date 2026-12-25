using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines("original", "original")]
    [DatabaseLines(null, "local-baseline")]
    public async Task DispatchToRecipientAsync_ProviderOverrideReleased_RestoresTheDesiredValueOrTheLocalBaseline(
        int databaseLevel,
        int efLevel,
        string? original,
        string expected
    )
    {
        // Arrange
        await using var targetDatabase = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var sourceDatabase = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var target = new TargetFactory(targetDatabase);
        var effects = new TargetProjection
        {
            Profile = new ScimProfileMap<TargetAccount>(ScimIdentityResourceTypes.User, "profile", "v1")
                .Text("displayName", row => row.Marker, keepOnRemoval: true)
                .Compile(),
        };

        var receiver = new EfScimFencedTarget<TargetDb>(target, effects);
        var account = new ScimAccountIdentity("local", effects.Incarnation.ToString("D"));
        var key = ScimIdentityReservation.KeyFor("app", account.Key, account.Incarnation);
        await using var targetDb = target.CreateDbContext();

        // Act
        await ScimAccountProjectionSpecification<TServer>.DispatchToRecipientAsync(
            sourceDatabase,
            new ScimManagedProfile<TargetAccount>(
                "tenant",
                "app",
                1,
                effects.Profile,
                [new ScimProfileOwner("Marker", ["hr"])]),
            receiver,
            account,
            async () =>
            {
                targetDb.Accounts.Add(
                    new TargetAccount
                    {
                        Id = key,
                        Note = "local-baseline",
                        Marker = "initial",
                    });

                await targetDb.SaveChangesAsync(TestCancellationToken);
            },
            exerciseOverrideRelease: true,
            original: original);

        // Assert
        var actual = await targetDb
            .Accounts
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(expected, actual.Marker);
        Assert.Equal("local-baseline", actual.Note);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchToRecipientAsync_TypedFieldUnderACurrentLocalOverride_AppliesTheOverrideWithEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var targetDatabase = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var sourceDatabase = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var target = new TargetFactory(targetDatabase);
        var effects = new TargetProjection
        {
            Profile = new ScimProfileMap<TargetAccount>(ScimIdentityResourceTypes.User, "profile", "v1")
                .Text(
                    "displayName",
                    row => row.Marker,
                    localOverride: row => row.Note == "manual"
                        ? new ScimLocalOverride<string?>(true, null)
                        : default)
                .Compile(),
        };

        var receiver = new EfScimFencedTarget<TargetDb>(target, effects);
        var account = new ScimAccountIdentity("local", effects.Incarnation.ToString("D"));
        var key = ScimIdentityReservation.KeyFor("app", account.Key, account.Incarnation);
        await using var targetDb = target.CreateDbContext();

        // Act
        await ScimAccountProjectionSpecification<TServer>.DispatchToRecipientAsync(
            sourceDatabase,
            new ScimManagedProfile<TargetAccount>(
                "tenant",
                "app",
                1,
                effects.Profile,
                [new ScimProfileOwner("Marker", ["hr"])]),
            receiver,
            account,
            async () =>
            {
                targetDb.Accounts.Add(
                    new TargetAccount
                    {
                        Id = key,
                        Note = "manual",
                        Marker = "initial",
                    });

                await targetDb.SaveChangesAsync(TestCancellationToken);
            });

        // Assert
        var actual = await targetDb
            .Accounts
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Null(actual.Marker);
        Assert.Equal("manual", actual.Note);
        Assert.True(actual.Revision > 0);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_AccountProjection_Confirms(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var proof = await RecipientProof.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);

        // Act
        var result = await proof.DeliverAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Confirmed, result.Outcome);
    }

    [Theory]
    [DatabaseLines]
    public async Task ObserveFenceAsync_AfterTheConfirmedProjection_ReportsTheFirstSequence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var proof = await RecipientProof.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await proof.DeliverAsync(TestCancellationToken);

        // Act
        var fence = await proof.FencedTarget.ObserveFenceAsync(proof.Stream, proof.Account, TestCancellationToken);

        // Assert
        Assert.Equal(1, fence);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfirmEffectAsync_CurrentIncarnationAndRevision_ReturnsTheProof(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var proof = await RecipientProof.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await proof.DeliverAsync(TestCancellationToken);

        // Act
        var confirmed = await proof.FencedTarget.ConfirmEffectAsync(
            proof.Operation,
            proof.Account.Incarnation,
            TestCancellationToken);

        // Assert
        Assert.NotNull(confirmed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfirmEffectAsync_AnotherIncarnation_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var proof = await RecipientProof.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await proof.DeliverAsync(TestCancellationToken);

        // Act
        var confirmed = await proof.FencedTarget.ConfirmEffectAsync(
            proof.Operation,
            Guid
                .NewGuid()
                .ToString("D"),
            TestCancellationToken);

        // Assert
        Assert.Null(confirmed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfirmEffectAsync_AnotherResourceRevision_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var proof = await RecipientProof.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await proof.DeliverAsync(TestCancellationToken);

        // Act
        var confirmed = await proof.FencedTarget.ConfirmEffectAsync(
            proof.Operation with { ResourceRevision = 12 },
            proof.Account.Incarnation,
            TestCancellationToken);

        // Assert
        Assert.Null(confirmed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfirmEffectAsync_ApplicationChangedTheAccountRevision_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var proof = await RecipientProof.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await proof.DeliverAsync(TestCancellationToken);
        await using (var mutation = proof.Targets.CreateDbContext())
        {
            (await mutation
                .Accounts
                .AsTracking()
                .SingleAsync(TestCancellationToken)).Revision++;

            await mutation.SaveChangesAsync(TestCancellationToken);
        }

        // Act
        var confirmed = await proof.FencedTarget.ConfirmEffectAsync(
            proof.Operation,
            proof.Account.Incarnation,
            TestCancellationToken);

        // Assert
        Assert.Null(confirmed);
    }

    /// <summary>
    /// A real account recipient behind an account projection route, whose proof depends on the current incarnation
    /// and on an application revision nobody else changed.
    /// </summary>
    private sealed class RecipientProof : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;

        private RecipientProof(
            ScimTestDatabase database
        )
        {
            _database = database;
            Targets = new TargetFactory(database);
            var effects = new TargetProjection();
            FencedTarget = new EfScimFencedTarget<TargetDb>(Targets, effects);
            Account = new ScimAccountIdentity("local-target", effects.Incarnation.ToString("D"));
            var route = new ScimDeliveryRoute(
                "tenant",
                "idp",
                "app",
                "account-projection",
                3,
                "AccountProjection",
                AccountProjection: true);

            var key = ScimIdentityReservation.KeyFor(route.Target, Account.Key, Account.Incarnation);
            Stream = ScimDeliveryProfile.StreamKey(route.DestinationKey(), route.Mapping, route.Kind, key);
            Operation = new ScimTargetOperation(
                Guid
                    .NewGuid()
                    .ToString("N"),
                route.Tenant,
                route.Source,
                route.Target,
                route.Kind,
                key,
                11,
                route.Mapping,
                route.Generation,
                1,
                Guid
                    .NewGuid()
                    .ToString("D"),
                false,
                AccountProjection: true);
        }

        internal TargetFactory Targets { get; }

        internal EfScimFencedTarget<TargetDb> FencedTarget { get; }

        internal ScimAccountIdentity Account { get; }

        internal string Stream { get; }

        internal ScimTargetOperation Operation { get; }

        public async ValueTask DisposeAsync()
        {
            Targets.Dispose();
            await _database.DisposeAsync();
        }

        internal static async Task<RecipientProof> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken
        ) => new(await server.CreateAsync(databaseLevel, efLevel, cancellationToken));

        internal Task<ScimTargetResult> DeliverAsync(
            CancellationToken cancellationToken
        ) => FencedTarget.DeliverAsync(
            Operation,
            JsonSerializer.SerializeToElement(new { effectiveActive = false }),
            cancellationToken);
    }
}
