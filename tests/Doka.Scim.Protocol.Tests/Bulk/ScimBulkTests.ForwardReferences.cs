using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Bulk;

namespace Doka.Scim.Protocol.Tests.Bulk;

public sealed partial class ScimBulkTests
{
    private const string IssuedEndpointApp = "61f97828-a01b-482e-8ac3-fcf2e59b69f3";

    private const string CreateThenUnrelatedThenDeleteOfTheCreate = """
        {"method":"POST","path":"/Users","bulkId":"one","data":{}},
        {"method":"DELETE","path":"/Users/unrelated"},
        {"method":"DELETE","path":"/Users/bulkId:one"}
        """;

    [Fact]
    public async Task ExecuteAsync_ReferenceNextToIgnoredNestingAtTheDepthLimit_DispatchesTheIssuedIdAndTheNesting()
    {
        // Arrange
        var request = ScimBulkRequest.Parse(IgnoredNestingMessage(), maxDepth: 74);
        var dispatched = new Dispatched(command => new ScimBulkOutcome(
            201,
            s_root + command.ResourceType.Endpoint,
            command.ResourceType.Name,
            null,
            null));

        // Act
        await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var group = Assert.Single(
            dispatched.Commands,
            command => command.ResourceType == ScimIdentityResourceTypes.Group);

        Assert.Equal("User", FirstMemberValue(group));
        Assert.Equal(
            s_ignoredNesting,
            Assert
                .NotNull(group.Data)
                .GetProperty("ignored")
                .GetRawText());
    }

    [Fact]
    public async Task ExecuteAsync_ForwardReferences_ResolvesOnlyReferenceFieldsAndKeepsTheRequestOrderInTheResult()
    {
        // Arrange
        var req = Parse(
            """
            {"method":"POST","path":"/Groups","bulkId":"group","data":{"displayName":"bulkId:user",
            "members":[{"value":"bulkId:user","$ref":"bulkId:user"}]}},
            {"method":"POST","path":"/Users","bulkId":"user","data":{"userName":"bulkId:group",
            "password":"secret-only-input"}},
            {"method":"PATCH","path":"/Groups/bulkId:group","version":"\"g1\"","data":{"Operations":[{"op":"add",
            "path":"members","value":[{"value":"bulkId:user"}]}]}}
            """);

        var dispatched = new Dispatched(cmd =>
        {
            var id = cmd.ResourceId ?? cmd.ResourceType.Name;

            return new ScimBulkOutcome(
                cmd.Method == "POST"
                    ? 201
                    : 200,
                s_root + cmd.ResourceType.Endpoint + "/" + id,
                id,
                "\"version\"",
                JsonSerializer.SerializeToElement(new { id }));
        });

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            req,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var commands = dispatched.Commands;
        Assert.Equal("User", commands[0].ResourceType.Name);
        Assert.Equal(
            "bulkId:group",
            Assert
                .NotNull(commands[0].Data)
                .GetProperty("userName")
                .GetString());

        var group = Assert.NotNull(commands[1].Data);
        Assert.Equal(
            "bulkId:user",
            group
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            "User",
            group
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "https://example.test/scim/Users/User",
            group
                .GetProperty("members")[0]
                .GetProperty("$ref")
                .GetString());

        Assert.Equal("Group", commands[2].ResourceId);
        Assert.Equal("\"g1\"", commands[2].Version);
        Assert.Equal(
            "User",
            Assert
                .NotNull(commands[2].Data)
                .GetProperty("Operations")[0]
                .GetProperty("value")[0]
                .GetProperty("value")
                .GetString());

        Assert.DoesNotContain("secret-only-input", response.ToJsonString());
        Assert.Equal(
            "group",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                    exactMatch: false)["bulkId"]);

        Assert.Equal(
            "201",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                    exactMatch: false)["status"]);
    }

    [Fact]
    public async Task ExecuteAsync_DeviceApplicationValueNamingALaterEndpointApp_DispatchesTheIssuedId()
    {
        // Arrange
        var request = Parse(DeviceReferencingALaterEndpointApp);
        var dispatched = new Dispatched(command => command.Method == "POST"
            ? new ScimBulkOutcome(201, s_root + "/EndpointApps/" + IssuedEndpointApp, IssuedEndpointApp, null, null)
            : new ScimBulkOutcome(200, s_root + "/Devices/sensor", "sensor", null, null));

        // Act
        var result = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_deviceTypes,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var replacement = Assert.Single(dispatched.Commands, command => command.Method != "POST");
        Assert.Equal(IssuedEndpointApp, FirstApplication(replacement));
        Assert.Equal(
            "200",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result["Operations"], exactMatch: false)[0],
                    exactMatch: false)["status"]);
    }

    [Fact]
    public async Task
        ExecuteAsync_DeleteOfAnEarlierCreateWithSuccessResponses_KeepsTheRepresentationButNotItsInputBuffer()
    {
        // Arrange
        var request = Parse(CreateThenUnrelatedThenDeleteOfTheCreate);
        var scenario = new CreateThenPendingDelete();

        // Act
        var pending = ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            scenario.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var completedBeforeTheDelete = pending.IsCompleted;
        GC.Collect();
        var bufferRetained = Assert.IsType<WeakReference>(scenario.InputBuffer, exactMatch: false)
            .IsAlive;

        scenario.FinishDelete();
        var result = await pending;

        // Assert
        Assert.Equal(["created"], scenario.PendingDeleteIds);
        Assert.False(completedBeforeTheDelete);
        Assert.False(bufferRetained);
        var rows = Assert
            .IsType<JsonNode>(result["Operations"], exactMatch: false)
            .AsArray();

        Assert.Equal(3, rows.Count);
        Assert.Equal(
            "201",
            (string?)Assert
                .IsType<JsonNode>(rows[0], exactMatch: false)["status"]);

        Assert.Equal(
            "404",
            (string?)Assert
                .IsType<JsonNode>(rows[1], exactMatch: false)["status"]);

        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(rows[2], exactMatch: false)["status"]);

        Assert.Equal(
            100000,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(rows[0], exactMatch: false)["response"],
                            exactMatch: false)["displayName"],
                    exactMatch: false)
                .GetValue<string>()
                .Length);

        Assert.Equal(
            "404",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(rows[1], exactMatch: false)["response"],
                    exactMatch: false)["status"]);
    }

    [Fact]
    public async Task
        ExecuteAsync_DeleteOfAnEarlierCreateWithoutSuccessResponses_KeepsNeitherRepresentationNorInputBuffer()
    {
        // Arrange
        var request = Parse(CreateThenUnrelatedThenDeleteOfTheCreate);
        var scenario = new CreateThenPendingDelete();

        // Act
        var pending = ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            scenario.RunAsync,
            includeSuccessResponses: false,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var completedBeforeTheDelete = pending.IsCompleted;
        GC.Collect();
        var bufferRetained = Assert.IsType<WeakReference>(scenario.InputBuffer, exactMatch: false)
            .IsAlive;

        scenario.FinishDelete();
        var result = await pending;

        // Assert
        Assert.Equal(["created"], scenario.PendingDeleteIds);
        Assert.False(completedBeforeTheDelete);
        Assert.False(bufferRetained);
        var rows = Assert
            .IsType<JsonNode>(result["Operations"], exactMatch: false)
            .AsArray();

        Assert.Equal(3, rows.Count);
        Assert.Equal(
            "201",
            (string?)Assert
                .IsType<JsonNode>(rows[0], exactMatch: false)["status"]);

        Assert.Equal(
            "404",
            (string?)Assert
                .IsType<JsonNode>(rows[1], exactMatch: false)["status"]);

        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(rows[2], exactMatch: false)["status"]);

        Assert.Null(
            Assert
                .IsType<JsonNode>(rows[0], exactMatch: false)["response"]);

        Assert.Equal(
            "404",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(rows[1], exactMatch: false)["response"],
                    exactMatch: false)["status"]);
    }

    [Fact]
    public async Task ExecuteAsync_ForwardReferenceUnderAnAdmissionGate_EntersTheGateOnlyWhenAnOperationIsReady()
    {
        // Arrange
        var request = Parse(
            """
            {"method":"POST","path":"/Groups","bulkId":"group","data":{"members":[{"value":"bulkId:user"}]}},
            {"method":"POST","path":"/Users","bulkId":"user","data":{}}
            """,
            1);

        var admission = new ThresholdAdmission();
        var attemptsAtDispatch = new List<(string Type, int Attempts)>();
        string? dispatchedMember = null;

        // Act
        var result = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            (command, _) =>
            {
                var user = command.ResourceType == ScimIdentityResourceTypes.User;
                attemptsAtDispatch.Add((command.ResourceType.Name, admission.Attempts));
                if (!user)
                {
                    dispatchedMember = FirstMemberValue(command);
                }

                var id = user
                    ? "person"
                    : "team";

                return Task.FromResult(
                    new ScimBulkOutcome(201, s_root + command.ResourceType.Endpoint + "/" + id, id, null, null));
            },
            execution: admission,
            includeSuccessResponses: true,
            filterLimits: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([("User", 2), ("Group", 3)], attemptsAtDispatch);
        Assert.Equal("person", dispatchedMember);
        var rows = Assert
            .IsType<JsonNode>(result["Operations"], exactMatch: false)
            .AsArray();

        Assert.Equal(
            "group",
            (string?)Assert
                .IsType<JsonNode>(rows[0], exactMatch: false)["bulkId"]);

        Assert.Equal(
            "user",
            (string?)Assert
                .IsType<JsonNode>(rows[1], exactMatch: false)["bulkId"]);

        Assert.All(
            rows,
            row => Assert.Equal(
                "201",
                (string?)Assert
                    .IsType<JsonNode>(row, exactMatch: false)["status"]));

        Assert.Equal(3, admission.Attempts);
    }

    private sealed class CreateThenPendingDelete
    {
        private readonly TaskCompletionSource<ScimBulkOutcome> _finishDelete = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public WeakReference? InputBuffer { get; private set; }

        public List<string?> PendingDeleteIds { get; } = [];

        public Task<ScimBulkOutcome> RunAsync(
            ScimBulkCommand command,
            CancellationToken cancellationToken
        )
        {
            if (command.Method == "POST")
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new { displayName = new string('a', 100000) });
                InputBuffer = new WeakReference(bytes);
                var representation = JsonDocument.Parse(bytes)
                    .RootElement;

                return Task.FromResult(
                    new ScimBulkOutcome(201, s_root + "/Users/created", "created", null, representation));
            }

            if (command.ResourceId == "unrelated")
            {
                throw new ScimProtocolException(404, null, "Missing resource.");
            }

            PendingDeleteIds.Add(command.ResourceId);

            return _finishDelete.Task;
        }

        public void FinishDelete()
            => _finishDelete.SetResult(new ScimBulkOutcome(204, s_root + "/Users/created", "created", null, null));
    }
}
