using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Bulk;

namespace Doka.Scim.Protocol.Tests.Bulk;

public sealed partial class ScimBulkTests
{
    [Theory]
    [InlineData("https://example.test/scim?source=a")]
    [InlineData("https://example.test/scim?")]
    [InlineData("https://example.test/scim#fragment")]
    [InlineData("https://user@example.test/scim")]
    [InlineData("https://@example.test/scim")]
    [InlineData("https://name:fixture@example.test/scim")]
    [InlineData("ftp://example.test/scim")]
    [InlineData("/scim")]
    public async Task ExecuteAsync_InvalidServiceBase_ThrowsArgumentExceptionNamingServiceBase(
        string address
    )
    {
        // Arrange
        var request = Parse("""{"method":"DELETE","path":"/Users/a"}""");
        var serviceBase = new Uri(address, UriKind.RelativeOrAbsolute);

        // Act
        var error = await Record.ExceptionAsync(() => ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            serviceBase,
            UnexpectedDispatchAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var rejection = Assert.IsType<ArgumentException>(error);
        Assert.Equal("serviceBase", rejection.ParamName);
    }

    [Theory]
    [InlineData("https://example.test:8443/tenants/a%3Fb/scim/v2")]
    [InlineData("https://example.test:8443/tenants/a%3Fb/scim/v2/")]
    public async Task ExecuteAsync_EscapedIdUnderAMountedServicePath_DispatchesTheDecodedIdAndReportsTheEscapedLocation(
        string address
    )
    {
        // Arrange
        var serviceBase = new Uri(address);
        var deletion = Parse("""{"method":"DELETE","path":"/Users/id%3Fpart"}""");
        var dispatched = new Dispatched(UnknownResource);

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            deletion,
            s_types,
            serviceBase,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["id?part"], dispatched.Commands.Select(command => command.ResourceId));
        var result = Assert.IsType<JsonNode>(
            Assert
                .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
            exactMatch: false);

        Assert.Equal("404", (string?)result["status"]);
        Assert.Equal(MountedPrefix + "/Users/id%3Fpart", (string?)result["location"]);
    }

    [Fact]
    public async Task ExecuteAsync_FailureUnderAnEscapedCustomEndpoint_ReportsTheCanonicalResourceUri()
    {
        // Arrange
        var deletion = Parse("""{"method":"DELETE","path":"/Staff/id%3Fpart"}""");
        var dispatched = new Dispatched(UnknownResource);

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            deletion,
            StaffTypes(),
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            "https://example.test/scim/Staff/id%3Fpart",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                    exactMatch: false)["location"]);
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("a[b]")]
    [InlineData("a|b")]
    [InlineData("m\u00fc%2%34")]
    public async Task ExecuteAsync_TargetSegmentWithInvalidPathSyntax_ReportsInvalidSyntaxWithoutDispatch(
        string segment
    )
    {
        // Arrange
        var request = Parse($$"""{"method":"DELETE","path":"/Users/{{segment}}"}""");

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            UnexpectedDispatchAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            "invalidSyntax",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                            exactMatch: false)["response"],
                    exactMatch: false)["scimType"]);
    }

    [Fact]
    public async Task ExecuteAsync_SubjectWithAnUnknownBulkId_FailsThatPartAsInvalidValueAndRunsTheCreate()
    {
        // Arrange
        var request = WithThrowingAllocator(Parse(UnknownSubjectAfterACreate));
        var dispatched = new Dispatched(_ => new ScimBulkOutcome(
            201,
            s_root + "/Users/created",
            "created",
            null,
            null));

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["POST"], dispatched.Commands.Select(command => command.Method));
        var parts = Assert
            .IsType<JsonNode>(response["Operations"], exactMatch: false)
            .AsArray();

        Assert.Equal(
            "201",
            (string?)Assert
                .IsType<JsonNode>(parts[0], exactMatch: false)["status"]);

        Assert.Equal(
            "400",
            (string?)Assert
                .IsType<JsonNode>(parts[1], exactMatch: false)["status"]);

        Assert.Equal(
            "invalidValue",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(parts[1], exactMatch: false)["response"],
                    exactMatch: false)["scimType"]);
    }

    [Fact]
    public async Task ExecuteAsync_RepresentationFromADocumentDisposedAfterDispatch_ReturnsItAtFullDepth()
    {
        // Arrange
        var request = Parse("""{"method":"POST","path":"/Users","bulkId":"one","data":{}}""");
        var nested = new string('[', 70) + "42" + new string(']', 70);

        // Act
        var response = await ExecuteWithADisposedRepresentationAsync(
            request,
            "{\"nested\":" + nested + "}",
            TestContext.Current.CancellationToken);

        // Assert
        var part = Assert.Single(
            Assert
                .IsType<JsonNode>(response["Operations"], exactMatch: false)
                .AsArray());

        Assert.Equal(
            "201",
            (string?)Assert
                .IsType<JsonNode>(part, exactMatch: false)["status"]);

        Assert.Equal(
            nested,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(part["response"], exactMatch: false)["nested"],
                    exactMatch: false)
                .ToJsonString());
    }

    [Fact]
    public async Task ExecuteAsync_ReadOnlyGroupsOnPostAndPut_RunsBothOperations()
    {
        // Arrange
        var request = Parse(ReadOnlyGroupsOnPostAndPut);
        var dispatched = new Dispatched(command =>
        {
            var id = command.ResourceId ?? "created";

            return new ScimBulkOutcome(
                command.Method == "POST"
                    ? 201
                    : 200,
                s_root + "/Users/" + id,
                id,
                null,
                null);
        });

        // Act
        var result = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            "201",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result["Operations"], exactMatch: false)[0],
                    exactMatch: false)["status"]);

        Assert.Equal(
            "200",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result["Operations"], exactMatch: false)[1],
                    exactMatch: false)["status"]);
    }

    [Fact]
    public async Task ExecuteAsync_FailedCreateAtTheErrorThreshold_SkipsTheDependentAndFailsTheUnrelatedOperation()
    {
        // Arrange
        var req = Parse(
            """
            {"method":"POST","path":"/Users","bulkId":"a","data":{}},
            {"method":"DELETE","path":"/Users/bulkId:a"},
            {"method":"DELETE","path":"/Users/b"}
            """,
            1);

        var calls = 0;
        var admission = new ThresholdAdmission();
        var admissionsAtFailure = 0;

        // Act
        var result = await ScimBulkExecutor.ExecuteAsync(
            req,
            s_types,
            s_root,
            (_, _) =>
            {
                calls++;
                admissionsAtFailure = admission.Attempts;
                throw new ScimProtocolException(409, "uniqueness", "Conflict.");
            },
            execution: admission,
            includeSuccessResponses: true,
            filterLimits: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, calls);
        Assert.True(admissionsAtFailure > 0);
        Assert.Equal(admissionsAtFailure, admission.Attempts);
        var rows = Assert
            .IsType<JsonNode>(result["Operations"], exactMatch: false)
            .AsArray();

        Assert.False(
            Assert
                .IsType<JsonNode>(rows[0], exactMatch: false)
                .AsObject()
                .ContainsKey("location"));

        Assert.Equal(
            "409",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(rows[0], exactMatch: false)["response"],
                    exactMatch: false)["status"]);

        Assert.Equal(
            "uniqueness",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(rows[0], exactMatch: false)["response"],
                    exactMatch: false)["scimType"]);

        Assert.Equal(
            "424",
            (string?)Assert
                .IsType<JsonNode>(rows[2], exactMatch: false)["status"]);

        Assert.Equal(
            "https://example.test/scim/Users/b",
            (string?)Assert
                .IsType<JsonNode>(rows[2], exactMatch: false)["location"]);
    }

    [Fact]
    public async Task ExecuteAsync_GroupsReferencingEachOther_FailsBothAsConflictAndRunsTheUnrelatedOperation()
    {
        // Arrange
        var req = Parse(
            """
            {"method":"POST","path":"/Groups","bulkId":"a","data":{"members":[{"value":"bulkId:b"}]}},
            {"method":"POST","path":"/Groups","bulkId":"b","data":{"members":[{"value":"bulkId:a"}]}},
            {"method":"DELETE","path":"/Users/safe"}
            """);

        var dispatched = new Dispatched(SafeDeleted);

        // Act
        var result = await ScimBulkExecutor.ExecuteAsync(
            req,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["DELETE"], dispatched.Commands.Select(command => command.Method));
        Assert.Equal(
            ["409", "409", "204"],
            Assert
                .IsType<JsonNode>(result["Operations"], exactMatch: false)
                .AsArray()
                .Select(row => (string?)Assert
                    .IsType<JsonNode>(row, exactMatch: false)["status"])
                .ToArray());

        Assert.False(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result["Operations"], exactMatch: false)[2],
                    exactMatch: false)
                .AsObject()
                .ContainsKey("response"));
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateMemberInOneOperation_FailsThatPartWithoutEchoAndRunsTheOther()
    {
        // Arrange
        var req = ScimBulkRequest.Parse(Message(DuplicateMemberAndSafeDelete));
        var dispatched = new Dispatched(SafeDeleted);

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
        Assert.Equal(["DELETE"], dispatched.Commands.Select(command => command.Method));
        Assert.Equal(
            "400",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                    exactMatch: false)["status"]);

        Assert.Null(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                            exactMatch: false)["response"],
                    exactMatch: false)["scimType"]);

        Assert.DoesNotContain("never-echo", response.ToJsonString());
        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[1],
                    exactMatch: false)["status"]);
    }

    [Theory]
    [InlineData("DELETE", "null")]
    [InlineData("DELETE", "23")]
    [InlineData("DELETE", "\"*\"")]
    [InlineData("POST", "\"\\\"rev\\\"\"")]
    public async Task ExecuteAsync_InvalidVersionOnOnePart_FailsThatPartWithoutScimTypeAndRunsTheOther(
        string method,
        string version
    )
    {
        // Arrange
        var target = method == "POST"
            ? "/Users"
            : "/Users/bad";

        var request = Parse(
            $$$"""
            {"method":"{{{method}}}","path":"{{{target}}}","bulkId":"bad","version":{{{version}}},"data":{}},
            {"method":"DELETE","path":"/Users/safe"}
            """);

        var dispatched = new Dispatched(SafeDeleted);

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["safe"], dispatched.Commands.Select(command => command.ResourceId));
        Assert.Equal(
            "400",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                            exactMatch: false)["response"],
                    exactMatch: false)["status"]);

        Assert.Null(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                            exactMatch: false)["response"],
                    exactMatch: false)["scimType"]);

        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[1],
                    exactMatch: false)["status"]);
    }

    private static async Task<JsonObject> ExecuteWithADisposedRepresentationAsync(
        ScimBulkRequest request,
        string representation,
        CancellationToken cancellationToken
    )
    {
        using var document = JsonDocument.Parse(representation, new JsonDocumentOptions { MaxDepth = 72 });
        var root = document.RootElement;

        return await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            (_, _) => Task.FromResult(new ScimBulkOutcome(201, s_root + "/Users/one", "one", null, root)),
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: cancellationToken);
    }
}
