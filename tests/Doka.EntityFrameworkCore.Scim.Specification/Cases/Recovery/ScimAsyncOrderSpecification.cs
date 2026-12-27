using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Two workers decide at the same time on an earlier part of a Bulk request and on a later one that passed it.
///     The store must not record both when one decision contradicts the other.
/// </summary>
public abstract class ScimAsyncOrderSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAsyncOrderSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope OrderScope => new("tenant", "source", "actor");

    [Theory]
    [DatabaseLines]
    public async Task FailAsync_PassedPartWritesMeanwhile_NeverRecordsBoth(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var (earlier, later) = await AcceptAsync(host, cancellationToken);

        // Act
        await DecideBothAsync(
            host,
            earlier,
            () => RefuseAsync(host, later, earlier, cancellationToken),
            cancellationToken);

        // Assert
        var (first, second) = await ReadAsync(host, earlier, cancellationToken);
        Assert.False(first == false && second == true, "The later part was refused because of a part that wrote.");
        Assert.False(first is null && second is null, "Neither part was decided.");
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_LaterPartWritesMeanwhile_NeverWritesAfterIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var (earlier, later) = await AcceptAsync(host, cancellationToken);

        // Act
        var overtaken = await DecideBothAsync(
            host,
            earlier,
            () => WriteAsync(host, later, () => Task.CompletedTask, cancellationToken),
            cancellationToken);

        // Assert
        var (first, second) = await ReadAsync(host, earlier, cancellationToken);
        Assert.False(overtaken && first == false, "The earlier part wrote after the later one.");
        Assert.False(first is null && second is null, "Neither part was decided.");
    }

    /// <summary>
    ///     Writes the earlier part and starts the decision on the later one inside that transaction. Tells whether the
    ///     later one was recorded before the earlier part checked the order.
    /// </summary>
    private static async Task<bool> DecideBothAsync(
        ScimAdapterHost host,
        ScimAsyncIntent earlier,
        Func<Task<bool>> decideLater,
        CancellationToken cancellationToken
    )
    {
        await using var observer = new ScimAdapterContext(
            host.CreateOptions<ScimAdapterContext>()
                .Options);

        Task<bool>? decision = null;
        var overtaken = false;
        await WriteAsync(
            host,
            earlier,
            async () =>
            {
                // WHY: Some engines let the other transaction commit here, others let it wait for this one, and the
                // SQLite provider waits synchronously, so the decision needs its own thread.
                decision ??= Task.Run(decideLater, cancellationToken);
                await ScimLockWait.BlockedOrDoneAsync(observer, decision, cancellationToken);
                overtaken = decision.IsCompletedSuccessfully && await decision;
            },
            cancellationToken);

        await (decision ?? throw new InvalidOperationException("The earlier part never reached its commit."));

        return overtaken;
    }

    /// <summary>
    /// Deletes the user of the part, checks the order in the same transaction and tells whether it wrote.
    /// </summary>
    private static async Task<bool> WriteAsync(
        ScimAdapterHost host,
        ScimAsyncIntent part,
        Func<Task> beforeTheCheck,
        CancellationToken cancellationToken
    )
    {
        await using var work = host.CreateScope();
        var store = work.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var resources = work.ServiceProvider.GetRequiredService<IScimResourceService>();
        var slot = part.BatchSlot ?? throw new InvalidOperationException("The part has no slot.");
        try
        {
            await store.ExecuteAsync(
                part,
                async (_, token) =>
                {
                    await beforeTheCheck();
                    var entries = await store.DirectoryAsync(slot.Directory, OrderScope, token);
                    if (entries.Any(entry => entry.Slot.ExecutionOrder > slot.ExecutionOrder
                        && entry.Failed is not null))
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.Conflict,
                            null,
                            "A later part is complete.");
                    }

                    return Terminal(part, ScimHttpStatusCodes.NoContent);
                },
                token => resources.DeleteAsync(OrderScope, ScimIdentityResourceTypes.User, part.SubjectId, null, token),
                cancellationToken);

            return true;
        }
        catch (ScimProtocolException error) when (error.Status is ScimHttpStatusCodes.Conflict
            or ScimHttpStatusCodes.ServiceUnavailable)
        {
            return false;
        }
    }

    /// <summary>Refuses the part because of the passed one and tells whether the refusal was recorded.</summary>
    private static async Task<bool> RefuseAsync(
        ScimAdapterHost host,
        ScimAsyncIntent part,
        ScimAsyncIntent passed,
        CancellationToken cancellationToken
    )
    {
        await using var work = host.CreateScope();

        return await work
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .FailAsync(
                ScimAsyncStates.Accepted(part),
                Terminal(part, ScimHttpStatusCodes.BadRequest),
                [passed.TransactionId],
                cancellationToken);
    }

    private static async Task<(ScimAsyncIntent Earlier, ScimAsyncIntent Later)> AcceptAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        var directory = Guid
            .NewGuid()
            .ToString("N");

        await using var work = host.CreateScope();
        var users = work.ServiceProvider.GetRequiredService<IScimResourceStore>();
        var first = await users.CreateUserAsync(OrderScope, new ScimUserCreate("first"), cancellationToken);
        var second = await users.CreateUserAsync(OrderScope, new ScimUserCreate("second"), cancellationToken);
        var earlier = Part(directory, 0, first.Id);
        var later = Part(directory, 1, second.Id);
        await work
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .AcceptBatchAsync([earlier, later], cancellationToken);

        return (earlier, later);
    }

    private static async Task<(bool? Earlier, bool? Later)> ReadAsync(
        ScimAdapterHost host,
        ScimAsyncIntent part,
        CancellationToken cancellationToken
    )
    {
        await using var work = host.CreateScope();
        var entries = await work
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .DirectoryAsync(
                part.BatchSlot?.Directory ?? throw new InvalidOperationException("The part has no slot."),
                OrderScope,
                cancellationToken);

        return (entries[0].Failed, entries[1].Failed);
    }

    private static ScimAsyncTerminal Terminal(
        ScimAsyncIntent part,
        int status
    ) => new([1], status, null, null) { CollectionKey = part.CollectionKey };

    private static ScimAsyncIntent Part(
        string directory,
        int index,
        string subject
    ) => new(
        ScimSecurityEvents.BulkTransaction(directory, index),
        OrderScope,
        "User",
        "DELETE",
        subject,
        [1],
        BatchSlot: new ScimAsyncBatchSlot(directory, index, index, "https://scim.example/AsyncResults/" + directory))
    {
        CollectionKey = ScimAsyncIntent.CollectionKeyFor(ScimIdentityResourceTypes.User),
    };
}
