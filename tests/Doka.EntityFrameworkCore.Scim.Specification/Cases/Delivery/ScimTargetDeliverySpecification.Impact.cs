namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_OriginalCreateAfterTheConfirmedDeletion_RestoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var fenced = new EfScimFencedTarget<TargetDb>(rig.Targets, new DeletingProjection());
        var create = Effect("create", sequence: 1);
        await fenced.DeliverAsync(create, JsonSerializer.SerializeToElement(new { }), TestCancellationToken);
        await fenced.DeliverAsync(
            Effect("delete", sequence: 2) with { Deleted = true },
            JsonSerializer.SerializeToElement(new { }),
            TestCancellationToken);

        // Act
        // WHY: A repeated original message and a different message with the old position are the two late forms.
        var repeated = await fenced.DeliverAsync(
            create,
            JsonSerializer.SerializeToElement(new { }),
            TestCancellationToken);

        var older = await fenced.DeliverAsync(
            create with { MessageId = "older" },
            JsonSerializer.SerializeToElement(new { }),
            TestCancellationToken);

        // Assert
        Assert.Equal((ScimTargetOutcome.Confirmed, ScimTargetOutcome.Permanent), (repeated.Outcome, older.Outcome));
        Assert.Equal(0, await rig.CountAccountsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_InactiveAccountBesideAnActiveOne_ClassifiesTheImpactByDefault(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");

        // Act
        await line.CreateUserAsync("bob", active: false);

        // Assert
        Assert.Equal([ScimTargetImpact.Ordinary, ScimTargetImpact.Deactivate], await ReadImpactsAsync(line));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_ReleasedAccount_ClassifiesTheImpactAsRetirement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        var id = await line.CreateUserAsync("alice");

        // Act
        await line.DeleteUserAsync(id);

        // Assert
        Assert.Equal([ScimTargetImpact.Ordinary, ScimTargetImpact.Retire], await ReadImpactsAsync(line));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_GroupMemberRemoved_ClassifiesTheImpactAsRevocation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        var alice = await line.CreateUserAsync("alice");
        line.Profile = new ScimDeliveryProfile(
            "tenant",
            "idp",
            "app",
            "groups",
            1,
            ScimIdentityResourceTypes.Group,
            [new ScimFilterPath(null, "members", "value")],
            (_, _) => []);

        var store = line.Sandbox.Store(line.Db, line.Profile);
        var group = await store.CreateGroupAsync(Scope, new ScimGroupCreate("engineering"), TestCancellationToken);
        await store.ReplaceAsync(
            Scope,
            line.Profile.Type,
            group.Id,
            Group(new { value = alice }),
            null,
            TestCancellationToken);

        // Act
        await store.ReplaceAsync(Scope, line.Profile.Type, group.Id, Group(), null, TestCancellationToken);

        // Assert
        Assert.Equal(
            [
                ScimTargetImpact.Ordinary,
                ScimTargetImpact.Ordinary,
                ScimTargetImpact.Ordinary,
                ScimTargetImpact.Revoke,
            ],
            await ReadImpactsAsync(line));
    }

    /// <summary>Returns the stored impact of every message in the order of its creation.</summary>
    private static async Task<ScimTargetImpact[]> ReadImpactsAsync(
        DeliveryLine line
    ) => await line
        .Db
        .Set<ScimDeliveryMessage>()
        .AsNoTracking()
        .OrderBy(message => message.Impact)
        .Select(message => message.Impact)
        .ToArrayAsync(TestCancellationToken);

    private static ScimResourceInput Group(
        params object[] members
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimIdentitySchemas.Group.Id },
                displayName = "engineering",
                members,
            }),
        ScimIdentityResourceTypes.Group);

    private static ScimTargetOperation Effect(
        string messageId,
        long sequence
    ) => new(
        messageId,
        "tenant",
        "idp",
        "app",
        "User",
        "alice",
        sequence,
        "account",
        1,
        sequence,
        messageId + "-operation",
        false);

    /// <summary>A recipient that creates an account for a live message and removes it for a deletion.</summary>
    private sealed class DeletingProjection : IScimFencedTargetProjection<TargetDb>
    {
        private readonly Guid _incarnation = Guid.NewGuid();

        public Task<bool> CanApplyAsync(
            TargetDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task<bool> IsAuthorizedAsync(
            TargetDb context,
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public async Task ApplyAsync(
            TargetDb context,
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            var account = await context
                .Accounts
                .AsTracking()
                .SingleOrDefaultAsync(item => item.Id == operation.ResourceId, cancellationToken);

            if (operation.Deleted)
            {
                context.Remove(account ?? throw new InvalidOperationException("The account does not exist."));
            }
            else if (account is null)
            {
                context.Add(new TargetAccount { Id = operation.ResourceId });
            }
        }

        public async Task<ScimTargetEvidence?> VerifyAsync(
            TargetDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => new(
            _incarnation,
            operation.ResourceRevision,
            await context.Accounts.AnyAsync(item => item.Id == operation.ResourceId, cancellationToken));

        public Task<bool> AuthorizeRepairAsync(
            TargetDb context,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult(false);

        public Task RepairAsync(
            TargetDb context,
            ScimRepairRequest request,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The recipient authorizes no repair.");

        public Task<ScimTargetEvidence?> VerifyRepairAsync(
            TargetDb context,
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimTargetEvidence?>(null);

        public bool CanManage(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => false;
    }
}
