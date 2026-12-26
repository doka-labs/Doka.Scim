using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string EmployeeProjection = "?excludedAttributes=externalId";
    private const int SelectedEmployeeStep = 3;

    private const string DeactivatePatchBody = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"active","value":false}]}
        """;

    private static readonly string s_onlyManagerReference = "?attributes="
        + Uri.EscapeDataString("id,meta," + ScimIdentitySchemas.EnterpriseUser.Id + ":manager.value");

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, int> EmployeeSteps { get; } = new(
        new[] { true, false }.SelectMany(visible => Enumerable
            .Range(0, 5)
            .Select(step => (visible, step))));

    // WHY: The first employee step creates the user, every later step updates it.
    public static TheoryData<bool, int, string> EmployeeStepStatuses { get; } = new()
    {
        { true, 0, "201" },
        { true, 1, "200" },
        { true, 2, "200" },
        { true, 3, "200" },
        { true, 4, "200" },
        { false, 0, "201" },
        { false, 1, "200" },
        { false, 2, "200" },
        { false, 3, "200" },
        { false, 4, "200" },
    };

    // WHY: The completed representation names the manager only for a visible manager and not in the step that
    // selects only the manager reference.
    public static TheoryData<bool, int, string?> EmployeeStepManagerNames { get; } = new()
    {
        { true, 0, "Initial Manager" },
        { true, 1, "Initial Manager" },
        { true, 2, "Initial Manager" },
        { true, 3, null },
        { true, 4, "Initial Manager" },
        { false, 0, null },
        { false, 1, null },
        { false, 2, null },
        { false, 3, null },
        { false, 4, null },
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetUser_ManagerWithOrWithoutDisplayRight_ShowsTheNameOnlyWhenVisible(
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await CreateManagedEmployeeJourneyAsync(visible, cancellationToken);

        // Act
        using var supervisor = await SendAsync(HttpMethod.Get, "Users/" + journey.ManagerId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, supervisor.StatusCode);
        Assert.Equal(visible, (await ReadAsync(supervisor, cancellationToken)).TryGetProperty("displayName", out _));
    }

    [Theory]
    [MemberData(nameof(EmployeeStepStatuses))]
    public async Task GetAsyncResult_EmployeeWriteStep_CompletesWithTheStatusOfItsMethod(
        bool visible,
        int step,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RunEmployeeStepsAsync(visible, step, cancellationToken);

        // Act
        var completion = await CompleteEmployeeStepAsync(journey, step, cancellationToken);

        // Assert
        Assert.Equal(status, completion.Status);
    }

    [Theory]
    [MemberData(nameof(EmployeeStepManagerNames))]
    public async Task GetUser_RightAfterAnEmployeeWriteStep_EqualsTheCompletedRepresentation(
        bool visible,
        int step,
        string? managerName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RunEmployeeStepsAsync(visible, step, cancellationToken);
        var historical = await CompleteEmployeeStepAsync(journey, step, cancellationToken);
        var selection = step == SelectedEmployeeStep
            ? s_onlyManagerReference
            : EmployeeProjection;

        // Act
        using var read = await SendAsync(HttpMethod.Get, journey.Path + selection, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var document = await ReadAsync(read, cancellationToken);
        var historicalManager = historical
            .Response
            .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
            .GetProperty("manager");

        Assert.Equal(
            journey.ManagerId,
            historicalManager
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            managerName,
            historicalManager.TryGetProperty("displayName", out var historicalName)
                ? historicalName.GetString()
                : null);

        Assert.False(historical.Response.TryGetProperty("externalId", out _));
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
                .ToString(),
            historical.Tag);

        Assert.Equal(
            historical.Tag,
            historical
                .Response
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.True(JsonElement.DeepEquals(document, historical.Response));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchUser_DeactivatingCompletion_ClearsActiveUnderANewValidator(
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RunEmployeeStepsAsync(visible, 1, cancellationToken);

        // Act
        var changed = await CompleteEmployeeStepAsync(journey, 1, cancellationToken);

        // Assert
        Assert.False(
            changed
                .Response
                .GetProperty("active")
                .GetBoolean());

        Assert.NotEqual(journey.Steps[0].Tag, changed.Tag);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchUser_RepeatedDeactivatingCompletion_KeepsTheValidator(
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RunEmployeeStepsAsync(visible, 2, cancellationToken);

        // Act
        var noChange = await CompleteEmployeeStepAsync(journey, 2, cancellationToken);

        // Assert
        Assert.Equal(journey.Steps[1].Tag, noChange.Tag);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchUser_CompletionWithAnAttributeSelection_OmitsTheUnselectedUserName(
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RunEmployeeStepsAsync(visible, SelectedEmployeeStep, cancellationToken);

        // Act
        var selected = await CompleteEmployeeStepAsync(journey, SelectedEmployeeStep, cancellationToken);

        // Assert
        Assert.False(selected.Response.TryGetProperty("userName", out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PutUser_ReplacingCompletion_ReactivatesUnderANewValidator(
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RunEmployeeStepsAsync(visible, 4, cancellationToken);

        // Act
        var replaced = await CompleteEmployeeStepAsync(journey, 4, cancellationToken);

        // Assert
        Assert.True(
            replaced
                .Response
                .GetProperty("active")
                .GetBoolean());

        Assert.NotEqual(journey.Steps[2].Tag, replaced.Tag);
    }

    [Theory]
    [InlineData(true, "Renamed Manager")]
    [InlineData(false, null)]
    public async Task GetUser_AfterTheManagerWasRenamed_ShowsTheNewNameAndValidatorOnlyWhenVisible(
        bool visible,
        string? displayName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RenameManagerAfterEveryStepAsync(visible, cancellationToken);

        // Act
        using var latest = await SendAsync(HttpMethod.Get, journey.Path + EmployeeProjection, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, latest.StatusCode);
        var manager = (await ReadAsync(latest, cancellationToken))
            .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
            .GetProperty("manager");

        Assert.Equal(
            displayName,
            manager.TryGetProperty("displayName", out var name)
                ? name.GetString()
                : null);

        Assert.Equal(
            visible,
            Assert
                .IsType<EntityTagHeaderValue>(latest.Headers.ETag, exactMatch: false)
                .ToString()
            != journey.Steps[4].Tag);
    }

    [Theory]
    [MemberData(nameof(EmployeeSteps))]
    public async Task GetAsyncResult_EmployeeCompletionAfterTheManagerWasRenamed_ReturnsTheSameToken(
        bool visible,
        int step
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RenameManagerAfterEveryStepAsync(visible, cancellationToken);

        // Act
        var token = await ResultAsync(journey.Steps[step].Result, cancellationToken);

        // Assert
        Assert.Equal(journey.Steps[step].Jwt, token);
    }

    [Theory]
    [MemberData(nameof(EmployeeSteps))]
    public async Task GetAsyncResult_EmployeeCompletionAfterTheManagerDisplayWasRevoked_Returns404WithoutValidator(
        bool visible,
        int step
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await RenameManagerAfterEveryStepAsync(visible, cancellationToken);
        _authority.DeniedManagerDisplayId = journey.ManagerId;
        _authority.DisclosureRevision = "manager-revoked";

        // Act
        using var refused = await SendAsync(HttpMethod.Get, journey.Steps[step].Result, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Null(refused.Headers.ETag);
        Assert.False(refused.Headers.Contains("Set-Txn"));
    }

    /// <summary>
    /// Creates the manager, withholds its display name unless visible, and prepares the employee body.
    /// </summary>
    private async Task<ManagedEmployeeJourney> CreateManagedEmployeeJourneyAsync(
        bool visible,
        CancellationToken cancellationToken
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName = "supervisor",
                    displayName = "Initial Manager",
                }),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        if ((await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString() is not { } managerId)
        {
            throw new InvalidOperationException("The arranged value is no string.");
        }

        _authority.DeniedManagerDisplayId = visible
            ? null
            : managerId;

        var employee = JsonSerializer.Serialize(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { ScimIdentitySchemas.User.Id, enterprise },
                ["userName"] = "employee",
                ["externalId"] = "projected-away",
                ["active"] = true,
                [enterprise] = new { manager = new { value = managerId } },
            });

        _authority.CanRun = true;

        return new ManagedEmployeeJourney(managerId, employee);
    }

    /// <summary>Creates the journey and completes the employee write steps before the given one.</summary>
    private async Task<ManagedEmployeeJourney> RunEmployeeStepsAsync(
        bool visible,
        int before,
        CancellationToken cancellationToken
    )
    {
        var journey = await CreateManagedEmployeeJourneyAsync(visible, cancellationToken);
        for (var step = 0; step < before; step++)
        {
            await CompleteEmployeeStepAsync(journey, step, cancellationToken);
        }

        return journey;
    }

    private async Task<ManagedEmployeeJourney> RenameManagerAfterEveryStepAsync(
        bool visible,
        CancellationToken cancellationToken
    )
    {
        var journey = await RunEmployeeStepsAsync(visible, 5, cancellationToken);
        using var renamed = await SendAsync(
            HttpMethod.Patch,
            "Users/" + journey.ManagerId,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"displayName","value":"Renamed Manager"}]}
            """,
            cancellationToken);

        if (!renamed.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        return journey;
    }

    /// <summary>
    /// Runs one deferred employee write and records its completion: 0 creates, 1 and 2 deactivate, 3 deactivates with
    /// only the manager reference selected, and 4 replaces the employee.
    /// </summary>
    private async Task<EmployeeCompletion> CompleteEmployeeStepAsync(
        ManagedEmployeeJourney journey,
        int step,
        CancellationToken cancellationToken
    )
    {
        var (method, target, body, selection) = step switch
        {
            0 => (HttpMethod.Post, "Users", journey.Employee, EmployeeProjection),
            SelectedEmployeeStep => (HttpMethod.Patch, journey.Path, DeactivatePatchBody, s_onlyManagerReference),
            4 => (HttpMethod.Put, journey.Path, journey.Employee, EmployeeProjection),
            _ => (HttpMethod.Patch, journey.Path, DeactivatePatchBody, EmployeeProjection),
        };

        using var queued = await SendAsync(
            method,
            target + selection,
            new AsyncSend(body) { Async = true },
            cancellationToken);

        var result = "AsyncResults/"
            + queued
                .Headers
                .GetValues("Set-Txn")
                .Single();

        var jwt = await ResultAsync(result, cancellationToken);
        var completion = ScimSetCodec
            .Verify(jwt, Authority.Issuer, Authority.Audience, _authority.Key)
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        var recorded = new EmployeeCompletion(
            result,
            jwt,
            completion.GetProperty("response"),
            completion
                .GetProperty("version")
                .GetString(),
            completion
                .GetProperty("status")
                .GetString());

        if (step == 0)
        {
            journey.Path = "Users/"
                + recorded
                    .Response
                    .GetProperty("id")
                    .GetString();
        }

        journey.Steps.Add(recorded);

        return recorded;
    }

    private sealed record EmployeeCompletion(
        string Result,
        string Jwt,
        JsonElement Response,
        string? Tag,
        string? Status
    );

    private sealed class ManagedEmployeeJourney
    {
        internal ManagedEmployeeJourney(
            string managerId,
            string employee
        )
        {
            ManagerId = managerId;
            Employee = employee;
        }

        internal string ManagerId { get; }

        internal string Employee { get; }

        internal string Path { get; set; } = string.Empty;

        internal List<EmployeeCompletion> Steps { get; } = [];
    }
}
