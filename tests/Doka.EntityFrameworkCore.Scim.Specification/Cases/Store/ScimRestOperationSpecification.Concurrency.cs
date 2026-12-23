using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimRestOperationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_TwoPutsOfANewKeyAtOnce_StoreOneRecordAndReplaceIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var gate = new CreateGate(1);

        // Act
        var answers = await Task.WhenAll(
            ExecuteAsync(
                host,
                ScimHttpMethods.Put,
                "P-1",
                """{"login":"ada"}""",
                null,
                cancellationToken,
                gate: gate),
            ExecuteAsync(
                host,
                ScimHttpMethods.Put,
                "P-1",
                """{"login":"bob"}""",
                null,
                cancellationToken,
                gate: gate));

        // Assert
        Assert.Equal(
            [ScimHttpStatusCodes.Ok, ScimHttpStatusCodes.Created],
            answers
                .Select(answer => answer.Status)
                .Order()
                .ToArray());

        var read = await ExecuteAsync(host, ScimHttpMethods.Get, "P-1", null, null, cancellationToken);
        Assert.Equal(ScimHttpStatusCodes.Ok, read.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_TwoPutsOfANewKeyWithIfNoneMatchAtOnce_CreateOneRecordAndAnswer412(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var gate = new CreateGate(1);

        // Act
        var answers = await Task.WhenAll(
            ExecuteAsync(
                host,
                ScimHttpMethods.Put,
                "P-1",
                """{"login":"ada"}""",
                null,
                cancellationToken,
                ScimRestOperationValues.AbsentOnly,
                gate),
            ExecuteAsync(
                host,
                ScimHttpMethods.Put,
                "P-1",
                """{"login":"bob"}""",
                null,
                cancellationToken,
                ScimRestOperationValues.AbsentOnly,
                gate));

        // Assert
        Assert.Equal(
            [ScimHttpStatusCodes.Created, ScimHttpStatusCodes.PreconditionFailed],
            answers
                .Select(answer => answer.Status)
                .Order()
                .ToArray());

        var read = await ExecuteAsync(host, ScimHttpMethods.Get, "P-1", null, null, cancellationToken);
        Assert.Equal(ScimHttpStatusCodes.Ok, read.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_TwoPostsOfANewKeyAtOnce_CreateOneRecordAndAnswer409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // WHY: The first pair of creations holds the idempotency authorizations, the second the creations after the
        // key search of both requests found nothing.
        var gate = new CreateGate(2);

        // Act
        var answers = await Task.WhenAll(
            ExecuteAsync(
                host,
                ScimHttpMethods.Post,
                "P-1",
                """{"login":"ada"}""",
                "\"k-1\"",
                cancellationToken,
                gate: gate),
            ExecuteAsync(
                host,
                ScimHttpMethods.Post,
                "P-1",
                """{"login":"bob"}""",
                "\"k-2\"",
                cancellationToken,
                gate: gate));

        // Assert
        Assert.Equal(
            [ScimHttpStatusCodes.Created, ScimHttpStatusCodes.Conflict],
            answers
                .Select(answer => answer.Status)
                .Order()
                .ToArray());

        var conflict = Assert.Single(answers, answer => answer.Status == ScimHttpStatusCodes.Conflict);
        Assert.Equal(
            "A record with this key exists.",
            JsonNode
                .Parse(conflict.Body)?["detail"]
                ?.GetValue<string>());

        var read = await ExecuteAsync(host, ScimHttpMethods.Get, "P-1", null, null, cancellationToken);
        Assert.Equal(ScimHttpStatusCodes.Ok, read.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_TwoPostsOfANewKeyWithIfNoneMatchAtOnce_CreateOneRecordAndAnswer409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // WHY: The first pair of creations holds the idempotency authorizations, the second the creations after the
        // key search of both requests found nothing.
        var gate = new CreateGate(2);

        // Act
        var answers = await Task.WhenAll(
            ExecuteAsync(
                host,
                ScimHttpMethods.Post,
                "P-1",
                """{"login":"ada"}""",
                "\"k-1\"",
                cancellationToken,
                ScimRestOperationValues.AbsentOnly,
                gate),
            ExecuteAsync(
                host,
                ScimHttpMethods.Post,
                "P-1",
                """{"login":"bob"}""",
                "\"k-2\"",
                cancellationToken,
                ScimRestOperationValues.AbsentOnly,
                gate));

        // Assert
        Assert.Equal(
            [ScimHttpStatusCodes.Created, ScimHttpStatusCodes.Conflict],
            answers
                .Select(answer => answer.Status)
                .Order()
                .ToArray());
    }

    /// <summary>
    ///     Holds the creation authorizations of two requests in pairs until both requests reached them, so that both
    ///     requests run past the same point before either goes on.
    /// </summary>
    private sealed class CreateGate
    {
        private readonly TaskCompletionSource[] _pairs;
        private int _arrivals;

        internal CreateGate(
            int pairs
        )
        {
            _pairs =
            [
                .. Enumerable
                    .Range(0, pairs)
                    .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)),
            ];
        }

        internal Task PassAsync(
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        )
        {
            if (operation != ScimProvisioningOperation.Create)
            {
                return Task.CompletedTask;
            }

            var arrival = Interlocked.Increment(ref _arrivals) - 1;
            if (arrival / 2 >= _pairs.Length)
            {
                return Task.CompletedTask;
            }

            var pair = _pairs[arrival / 2];
            if (arrival % 2 == 1)
            {
                pair.TrySetResult();
            }

            return pair.Task.WaitAsync(cancellationToken);
        }
    }
}
