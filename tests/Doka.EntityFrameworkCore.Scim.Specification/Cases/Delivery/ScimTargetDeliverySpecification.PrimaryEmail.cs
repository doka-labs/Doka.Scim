using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PrimaryEmailMovedToTheOtherAddress_CommitsTheSecondRevisionWithTwoIntents(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var emails = await PrimaryEmailSelections.StartAsync(rig, TestCancellationToken);

        // Act
        await emails.MovePrimaryAsync(TestCancellationToken);

        // Assert
        var snapshot = await rig
            .Sandbox
            .Store(rig.Db, emails.Profile)
            .GetAsync(Scope, emails.Type, emails.Id, TestCancellationToken);

        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot.Revision);
        Assert.Equal(
            2,
            await rig
                .Db
                .Set<ScimDeliveryMessage>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PrimaryEmailMoved_KeepsThePrivateLoginAndLabelOutOfEveryPayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var emails = await PrimaryEmailSelections.StartAsync(rig, TestCancellationToken);

        // Act
        await emails.MovePrimaryAsync(TestCancellationToken);

        // Assert
        var jobs = await rig
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .ToListAsync(TestCancellationToken);

        Assert.All(
            jobs,
            job =>
            {
                var payload = Assert.IsType<string>(job.Payload);
                Assert.DoesNotContain("private-login", payload, StringComparison.Ordinal);
                Assert.DoesNotContain("private-label", payload, StringComparison.Ordinal);
            });
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RecipientUnavailableForBothSelections_RetriesWithoutAnAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var emails = await PrimaryEmailSelections.StartAsync(rig, TestCancellationToken);
        await emails.MovePrimaryAsync(TestCancellationToken);
        await using var sender = rig.Sandbox.Open();

        // Act
        var progress = await emails
            .Dispatcher(sender, new UnavailableTarget(emails.FencedTarget))
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Retrying, progress);
        Assert.Equal(0, await rig.CountAccountsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RestartAfterTheOutage_DeliversTheFirstSelectionFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var emails = await PrimaryEmailSelections.StartAsync(rig, TestCancellationToken);
        await emails.ArrangeOutageAsync(TestCancellationToken);
        await using var restart = rig.Sandbox.Open();
        var worker = emails.Dispatcher(restart, emails.FencedTarget);

        // Act
        var progress = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var account = await rig.ReadAccountAsync(TestCancellationToken);
        Assert.Equal((emails.Id, 1L, "work@example.test"), (account.Id, account.Revision, account.PreferredEmail));
        Assert.Equal("local-only", account.Note);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecondPassAfterTheOutage_DeliversTheSecondSelection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var emails = await PrimaryEmailSelections.StartAsync(rig, TestCancellationToken);
        await emails.ArrangeOutageAsync(TestCancellationToken);
        await using var restart = rig.Sandbox.Open();
        var worker = emails.Dispatcher(restart, emails.FencedTarget);
        await worker.DispatchAsync(TestCancellationToken);

        // Act
        var progress = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var account = await rig.ReadAccountAsync(TestCancellationToken);
        Assert.Equal((emails.Id, 2L, "home@example.test"), (account.Id, account.Revision, account.PreferredEmail));
        Assert.Equal("local-only", account.Note);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_BothSelectionsDelivered_IsIdleAndDropsThePayloads(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var emails = await PrimaryEmailSelections.StartAsync(rig, TestCancellationToken);
        await emails.ArrangeOutageAsync(TestCancellationToken);
        await using var restart = rig.Sandbox.Open();
        var worker = emails.Dispatcher(restart, emails.FencedTarget);
        await worker.DispatchAsync(TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);

        // Act
        var progress = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.All(
            await rig
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken),
            job =>
            {
                Assert.Equal(ScimDeliveryState.Confirmed, job.State);
                Assert.Null(job.Payload);
            });
    }

    /// <summary>
    /// A user with a private login and a private email label whose primary email moves from the work address to the
    /// home address; the recipient receives only the preferred address.
    /// </summary>
    private sealed class PrimaryEmailSelections
    {
        private readonly RecoveryRig _rig;
        private string? _id;

        private PrimaryEmailSelections(
            RecoveryRig rig
        )
        {
            _rig = rig;
            FencedTarget = new EfScimFencedTarget<TargetDb>(rig.Targets, new TargetProjection());
            Profile = new ScimDeliveryProfile(
                "tenant",
                "idp",
                "app",
                "preferred-email",
                1,
                Type,
                [new ScimFilterPath(null, "emails", "value"), new ScimFilterPath(null, "emails", "primary")]);
        }

        internal ScimResourceTypeDefinition Type { get; } = ScimIdentityResourceTypes.User;

        internal ScimDeliveryProfile Profile { get; }

        internal EfScimFencedTarget<TargetDb> FencedTarget { get; }

        internal string Id => _id ?? throw new InvalidOperationException("The user was not created.");

        internal static async Task<PrimaryEmailSelections> StartAsync(
            RecoveryRig rig,
            CancellationToken cancellationToken
        )
        {
            var emails = new PrimaryEmailSelections(rig);
            await using var writer = rig.Sandbox.Open();
            var input = ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"private-login",
                     "emails":[{"value":"work@example.test","primary":true},{"value":"home@example.test",
                     "display":"private-label"}]}
                    """u8.ToArray(),
                emails.Type);

            var created = await rig
                .Sandbox
                .Store(writer, emails.Profile)
                .CreateAsync(Scope, emails.Type, input, cancellationToken);

            emails._id = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created user has no id.");

            return emails;
        }

        /// <summary>Makes the home address the primary email.</summary>
        internal async Task MovePrimaryAsync(
            CancellationToken cancellationToken
        )
        {
            await using var writer = _rig.Sandbox.Open();
            var patch = ScimPatchParser.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                     "Operations":[{"op":"replace","path":"emails[value eq \"home@example.test\"].primary",
                     "value":true}]}
                    """u8.ToArray(),
                Type);

            await _rig
                .Sandbox
                .Store(writer, Profile)
                .PatchAsync(Scope, Type, Id, patch, null, cancellationToken);
        }

        internal EfScimDeliveryDispatcher<TestDb> Dispatcher(
            TestDb db,
            IScimTargetReceiver receiver
        ) => new(_rig.Sandbox.Store(db, Profile), Profile, receiver, _rig.Sandbox.Clock, new ScimDeliveryOptions());

        /// <summary>Moves the primary email, lets an unavailable recipient retry and passes the retry delay.</summary>
        internal async Task ArrangeOutageAsync(
            CancellationToken cancellationToken
        )
        {
            await MovePrimaryAsync(cancellationToken);
            await using (var sender = _rig.Sandbox.Open())
            {
                await Dispatcher(sender, new UnavailableTarget(FencedTarget))
                    .DispatchAsync(cancellationToken);
            }

            _rig.Sandbox.Clock.Advance(TimeSpan.FromSeconds(10));
        }
    }
}
