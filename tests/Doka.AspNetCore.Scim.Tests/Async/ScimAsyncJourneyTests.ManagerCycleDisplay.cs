using System.Globalization;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly string[] s_managerCycleBulkSchemas = ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"];
    private static readonly string[] s_managerCycleDisplays = ["First Manager", "Second Manager"];

    public static TheoryData<string?, int> ManagerCycleCases { get; } = new()
    {
        { null, 0 },
        { null, 1 },
        { "cycle-1", 0 },
        { "cycle-1", 1 },
        { "cycle-2", 0 },
        { "cycle-2", 1 },
    };

    // WHY: A completion names the manager of the other user only when that user is not the hidden one.
    public static TheoryData<string?, int, string?> ManagerCycleDisplays { get; } = new()
    {
        { null, 0, "Second Manager" },
        { null, 1, "First Manager" },
        { "cycle-1", 0, "Second Manager" },
        { "cycle-1", 1, null },
        { "cycle-2", 0, null },
        { "cycle-2", 1, "First Manager" },
    };

    [Theory]
    [MemberData(nameof(ManagerCycleCases))]
    public async Task GetBulkChild_ReciprocalManagers_CompletesEachCreateWithItsIdAndVersion(
        string? hidden,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await SubmitManagerCycleAsync(hidden, cancellationToken);

        // Act
        var claims = await ReadManagerCycleCompletionAsync(directory, index, cancellationToken);

        // Assert
        Assert.Equal(
            ScimSecurityEvents.BulkTransaction(directory, index),
            claims
                .GetProperty("txn")
                .GetString());

        var outcome = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            outcome
                .GetProperty("status")
                .GetString());

        var response = outcome.GetProperty("response");
        Assert.Equal(
            ManagerCycleId(index),
            response
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            outcome
                .GetProperty("version")
                .GetString(),
            response
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ManagerCycleCases))]
    public async Task GetBulkChild_ReciprocalManagers_ReferencesTheOtherUserAsManager(
        string? hidden,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await SubmitManagerCycleAsync(hidden, cancellationToken);

        // Act
        var claims = await ReadManagerCycleCompletionAsync(directory, index, cancellationToken);

        // Assert
        Assert.Equal(
            ManagerCycleId(1 - index),
            CompletedManager(claims)
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ManagerCycleDisplays))]
    public async Task GetBulkChild_ReciprocalManagers_ResolvesTheManagerDisplayOnlyFromAnAuthorizedTarget(
        string? hidden,
        int index,
        string? displayName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await SubmitManagerCycleAsync(hidden, cancellationToken);

        // Act
        var claims = await ReadManagerCycleCompletionAsync(directory, index, cancellationToken);

        // Assert
        Assert.Equal(
            displayName,
            CompletedManager(claims)
                .TryGetProperty("displayName", out var name)
                ? name.GetString()
                : null);
    }

    [Theory]
    [MemberData(nameof(ManagerCycleCases))]
    public async Task GetUser_ReciprocalManagerCompleted_ReturnsTheCompletedManager(
        string? hidden,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await SubmitManagerCycleAsync(hidden, cancellationToken);
        var manager = CompletedManager(await ReadManagerCycleCompletionAsync(directory, index, cancellationToken));

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, "Users/" + ManagerCycleId(index), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        var current = await ReadAsync(fetched, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                current
                    .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                    .GetProperty("manager"),
                manager));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task GetUser_ReciprocalManagerCompletedWithBothTargetsAuthorized_HasTheCompletionVersion(
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await SubmitManagerCycleAsync(null, cancellationToken);
        var claims = await ReadManagerCycleCompletionAsync(directory, index, cancellationToken);

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, "Users/" + ManagerCycleId(index), cancellationToken);

        // Assert
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(fetched.Headers.ETag, exactMatch: false)
                .ToString(),
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("version")
                .GetString());
    }

    private static string ManagerCycleId(
        int index
    ) => "cycle-" + (index + 1).ToString(CultureInfo.InvariantCulture);

    private static JsonElement CompletedManager(
        JsonElement claims
    ) => claims
        .GetProperty("events")
        .GetProperty(ScimEventUris.AsyncResponse)
        .GetProperty("response")
        .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
        .GetProperty("manager");

    /// <summary>
    /// Submits two deferred user creations that name each other as manager, with ids issued in order and the display of
    /// the hidden user withheld from manager resolution.
    /// </summary>
    private async Task<string> SubmitManagerCycleAsync(
        string? hidden,
        CancellationToken cancellationToken
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var issued = 0;
        await RestartWithIdsAsync(
            () => new ScimResourceIdAllocator((_, _, _) => "cycle-"
                + Interlocked
                    .Increment(ref issued)
                    .ToString(CultureInfo.InvariantCulture)),
            cancellationToken);

        _authority.DeniedManagerDisplayId = hidden;
        _authority.CanRun = true;
        var operations = s_managerCycleDisplays.Select((display, index) => new
        {
            method = "POST",
            path = "/Users",
            bulkId = index == 0
                ? "first"
                : "second",
            data = new Dictionary<string, object>
            {
                ["schemas"] = new[] { ScimIdentitySchemas.User.Id, enterprise },
                ["userName"] = "user-" + index,
                ["displayName"] = display,
                [enterprise] = new
                {
                    manager = new
                    {
                        value = index == 0
                            ? "bulkId:second"
                            : "bulkId:first",
                    },
                },
            },
        });

        var bulk = JsonSerializer.Serialize(
            new
            {
                schemas = s_managerCycleBulkSchemas,
                Operations = operations,
            });

        using var submitted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(bulk) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, submitted.StatusCode);

        return submitted
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }

    private async Task<JsonElement> ReadManagerCycleCompletionAsync(
        string directory,
        int index,
        CancellationToken cancellationToken
    )
    {
        var jwt = await ResultAsync(
            "AsyncResults/" + directory + "/" + index.ToString(CultureInfo.InvariantCulture),
            cancellationToken);

        return await ScimSetCodec.VerifyAsync(jwt, Authority.Issuer, Authority.Audience, _authority.Key);
    }
}
