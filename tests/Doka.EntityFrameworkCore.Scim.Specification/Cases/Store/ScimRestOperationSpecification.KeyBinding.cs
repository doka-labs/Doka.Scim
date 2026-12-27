using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Rest;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A REST write reaches the resource its key selects at the time of the write: a key that moved, or that several
/// resources carry since the search, is a conflict and changes neither resource.
/// </summary>
public abstract partial class ScimRestOperationSpecification<TServer>
{
    [Theory]
    [DatabaseLines("PUT", 1)]
    [DatabaseLines("PUT", 2)]
    [DatabaseLines("PATCH", 2)]
    [DatabaseLines("DELETE", 2)]
    public async Task ExecuteAsync_KeyLostBeforeTheWrite_Answers409AndKeepsTheUser(
        int databaseLevel,
        int efLevel,
        string method,
        int authorization
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAsync(host, "ada", "P-1", cancellationToken);
        var intervention = new Intervention(
            Operation(method),
            authorization,

            // WHY: The intervention runs during the awaited call, before the host is disposed.
            // ReSharper disable once AccessToDisposedClosure
            token => ReplaceAsync(host, id, "ada", "P-9", token));

        // Act
        var answer = await ExecuteAsync(
            host,
            method,
            "P-1",
            """{"login":"eve"}""",
            null,
            cancellationToken,
            before: intervention.PassAsync);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Conflict, answer.Status);
        Assert.DoesNotContain(id, Encoding.UTF8.GetString(answer.Body ?? []), StringComparison.Ordinal);
        Assert.Equal([(id, "ada", "P-9")], await UsersAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines("PUT")]
    [DatabaseLines("PATCH")]
    [DatabaseLines("DELETE")]
    public async Task ExecuteAsync_KeyOnASecondUserBeforeTheWrite_Answers409AndKeepsBoth(
        int databaseLevel,
        int efLevel,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await CreateAsync(host, "ada", "P-1", cancellationToken);
        var intervention = new Intervention(
            Operation(method),
            2,

            // WHY: The intervention runs during the awaited call, before the host is disposed.
            // ReSharper disable once AccessToDisposedClosure
            token => CreateAsync(host, "bea", "P-1", token));

        // Act
        var answer = await ExecuteAsync(
            host,
            method,
            "P-1",
            """{"login":"eve"}""",
            null,
            cancellationToken,
            before: intervention.PassAsync);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Conflict, answer.Status);
        Assert.Equal(
            ["ada", "bea"],
            (await UsersAsync(host, cancellationToken))
            .Select(user => user.UserName)
            .Order(StringComparer.Ordinal)
            .ToArray());
    }

    [Theory]
    [DatabaseLines("POST", false, 409)]
    [DatabaseLines("PUT", true, 412)]
    [DatabaseLines("PUT", false, 200)]
    public async Task ExecuteAsync_ScimClientStoresTheKeyBeforeTheCreation_StoresOneUser(
        int databaseLevel,
        int efLevel,
        string method,
        bool absentOnly,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var post = method == ScimHttpMethods.Post;

        // WHY: A POST first resolves its access for the idempotency reservation, before it searches the key.
        var intervention = new Intervention(
            ScimProvisioningOperation.Create,
            post
                ? 2
                : 1,

            // WHY: The intervention runs during the awaited call, before the host is disposed.
            // ReSharper disable once AccessToDisposedClosure
            token => CreateAsync(host, "bea", "P-1", token));

        // Act
        var answer = await ExecuteAsync(
            host,
            method,
            "P-1",
            """{"login":"eve"}""",
            post
                ? "\"k\""
                : null,
            cancellationToken,
            absentOnly
                ? ScimRestOperationValues.AbsentOnly
                : ScimConditionFields.None,
            before: intervention.PassAsync);

        // Assert
        Assert.Equal(status, answer.Status);
        var stored = Assert.Single(await UsersAsync(host, cancellationToken));
        Assert.Equal(
            status == ScimHttpStatusCodes.Ok
                ? "eve"
                : "bea",
            stored.UserName);
    }

    [Theory]
    [DatabaseLines("PUT")]
    [DatabaseLines("PATCH")]
    [DatabaseLines("DELETE")]
    public async Task ExecuteAsync_KeyLostBeforeAConditionalWrite_Answers412AndKeepsTheUser(
        int databaseLevel,
        int efLevel,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAsync(host, "ada", "P-1", cancellationToken);
        var intervention = new Intervention(
            Operation(method),
            2,

            // WHY: The intervention runs during the awaited call, before the host is disposed.
            // ReSharper disable once AccessToDisposedClosure
            token => ReplaceAsync(host, id, "ada", "P-9", token));

        // Act
        var answer = await ExecuteAsync(
            host,
            method,
            "P-1",
            """{"login":"eve"}""",
            null,
            cancellationToken,
            new ScimConditionFields(["*"], null, null, null),
            before: intervention.PassAsync);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.PreconditionFailed, answer.Status);
        Assert.Equal([(id, "ada", "P-9")], await UsersAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines("PUT", false)]
    [DatabaseLines("PATCH", false)]
    [DatabaseLines("PUT", true)]
    public async Task ExecuteAsync_MemberKeyLostBeforeTheGroupIsWritten_Answers409AndKeepsTheMembers(
        int databaseLevel,
        int efLevel,
        string method,
        bool creation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await CreateAsync(host, "ada", "P-1", cancellationToken);
        var second = await CreateAsync(host, "bea", "P-2", cancellationToken);
        if (!creation)
        {
            await WriteGroupAsync(ScimHttpMethods.Put, """{"name":"Staff","people":["P-1"]}""", null);
        }

        var before = await GroupAsync();
        var intervention = new Intervention(
            creation
                ? ScimProvisioningOperation.Create
                : Operation(method),
            2,

            // WHY: The intervention runs during the awaited call, before the host is disposed.
            // ReSharper disable once AccessToDisposedClosure
            token => ReplaceAsync(host, second, "bea", "P-9", token));

        // Act
        var answer = await WriteGroupAsync(
            method,
            """{"name":"Staff","people":["P-1","P-2"]}""",
            intervention.PassAsync);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Conflict, answer.Status);
        Assert.Equal(before, await GroupAsync());

        Task<ScimRestOutcome> WriteGroupAsync(
            string write,
            string body,
            Func<ScimProvisioningOperation, CancellationToken, Task>? step
        ) => ExecuteAsync(
            host,
            write,
            "staff",
            body,
            null,
            cancellationToken,
            before: step,
            resource: ScimRestOperationValues.Groups);

        async Task<(int Status, string Body)> GroupAsync()
        {
            // WHY: The test awaits every read before the host is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var read = await ExecuteAsync(
                host,
                ScimHttpMethods.Get,
                "staff",
                null,
                null,
                cancellationToken,
                resource: ScimRestOperationValues.Groups);

            return (read.Status, read.Status == ScimHttpStatusCodes.Ok
                ? Encoding.UTF8.GetString(read.Body ?? [])
                : string.Empty);
        }
    }

    private static ScimProvisioningOperation Operation(
        string method
    ) => method switch
    {
        ScimHttpMethods.Put => ScimProvisioningOperation.Replace,
        ScimHttpMethods.Patch => ScimProvisioningOperation.Patch,
        _ => ScimProvisioningOperation.Delete,
    };

    private static ScimResourceInput UserInput(
        string userName,
        string externalId
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = userName,
                ["externalId"] = externalId,
            }),
        ScimIdentityResourceTypes.User);

    /// <summary>Creates a User through the store, as a SCIM client of the inventory would.</summary>
    private static async Task<string> CreateAsync(
        ScimAdapterHost host,
        string userName,
        string externalId,
        CancellationToken cancellationToken
    )
    {
        await using var scope = host.CreateScope();
        var created = await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                ScimResourceOperationValues.Scope,
                ScimIdentityResourceTypes.User,
                UserInput(userName, externalId),
                cancellationToken);

        return created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");
    }

    private static async Task ReplaceAsync(
        ScimAdapterHost host,
        string id,
        string userName,
        string externalId,
        CancellationToken cancellationToken
    )
    {
        await using var scope = host.CreateScope();
        await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .ReplaceAsync(
                ScimResourceOperationValues.Scope,
                ScimIdentityResourceTypes.User,
                id,
                UserInput(userName, externalId),
                null,
                cancellationToken);
    }

    private static async Task<(string Id, string? UserName, string? ExternalId)[]> UsersAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var scope = host.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        var service = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        var ids = await context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var users = new List<(string Id, string? UserName, string? ExternalId)>();
        foreach (var id in ids)
        {
            var user = await service.GetAsync(
                    ScimResourceOperationValues.Scope,
                    ScimIdentityResourceTypes.User,
                    id,
                    cancellationToken)
                ?? throw new InvalidOperationException("The listed user is missing.");

            users.Add(
                (id, user
                    .Resource
                    .GetProperty("userName")
                    .GetString(), user
                    .Resource
                    .GetProperty("externalId")
                    .GetString()));
        }

        return users.ToArray();
    }

    /// <summary>
    ///     Runs a step once, before the given authorization of an operation, counted from one. A write resolves its
    ///     access when it starts and again right before it reaches the store.
    /// </summary>
    private sealed class Intervention
    {
        private readonly int _authorization;
        private readonly ScimProvisioningOperation _operation;
        private readonly Func<CancellationToken, Task> _step;
        private int _arrivals;

        internal Intervention(
            ScimProvisioningOperation operation,
            int authorization,
            Func<CancellationToken, Task> step
        )
        {
            _operation = operation;
            _authorization = authorization;
            _step = step;
        }

        internal Task PassAsync(
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => operation == _operation && ++_arrivals == _authorization
            ? _step(cancellationToken)
            : Task.CompletedTask;
    }
}
