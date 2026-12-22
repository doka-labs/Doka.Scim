using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string MissingDelete = """{"method":"DELETE","path":"/Users/missing"}""";
    private const string MissingDetail = "Resource not found.";
    private const string SkippedDetail = "The Bulk error threshold was reached before this operation.";

    public static TheoryData<int, int?, int[], int[]> DeferredAroundOneFailedPartRows => new()
    {
        { 0, null, [], [1, 2] },
        { 1, null, [], [0, 2] },
        { 2, null, [], [0, 1] },
        { 0, 2, [], [1, 2] },
        { 0, 0, [], [1, 2] },
        { 1, 2, [], [0, 2] },
        { 2, 2, [], [0, 1] },
        { 0, 1, [1, 2], [] },
        { 1, 1, [2], [0] },
        { 2, 1, [], [0, 1] },
    };

    [Theory]
    [MemberData(nameof(DeferredAroundOneFailedPartRows))]
    public async Task PostBulk_DeferredAroundOneFailedPart_BindsEachCompletionToItsOriginalIndex(
        int failedIndex,
        int? failOnErrors,
        int[] skipped,
        int[] created
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var parts = Enumerable
            .Range(0, 3)
            .Select(index => index == failedIndex
                ? MissingDelete
                : IndexedCreate(index))
            .ToArray();

        // Act
        var txn = await AcceptAsync(
            "Bulk",
            "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:BulkRequest\"],"
            + (failOnErrors is null
                ? ""
                : FormattableString.Invariant($"\"failOnErrors\":{failOnErrors},"))
            + "\"Operations\":["
            + string.Join(',', parts)
            + "]}",
            cancellationToken);

        _authority.CanRun = true;
        var completions = new JsonElement[3];
        for (var index = 2; index >= 0; index--)
        {
            completions[index] = await ScimSetCodec.VerifyAsync(
                await ResultAsync(FormattableString.Invariant($"AsyncResults/{txn}/{index}"), cancellationToken),
                Authority.Issuer,
                Authority.Audience,
                _authority.Key);
        }

        var stored = await UserNamesAsync(cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Range(0, completions.Length)
                .Select(index => FormattableString.Invariant($"{txn}:{index}"))
                .ToArray(),
            completions
                .Select(claims => claims
                    .GetProperty("txn")
                    .GetString())
                .ToArray());

        var failed = Completion(completions[failedIndex]);
        AssertCompletion(failed, "DELETE", "404", MissingDetail);
        Assert.False(failed.TryGetProperty("bulkId", out _));
        Assert.All(
            skipped,
            index =>
            {
                var completion = Completion(completions[index]);
                AssertCompletion(completion, "POST", "424", SkippedDetail);
                Assert.Equal("indexed-" + index, Text(completion, "bulkId"));
            });

        Assert.All(
            created,
            index =>
            {
                var completion = Completion(completions[index]);
                AssertCompletion(completion, "POST", "201", null);
                Assert.Equal("indexed-" + index, Text(completion, "bulkId"));
                Assert.Equal("indexed-" + index, Text(completion.GetProperty("response"), "userName"));
            });

        Assert.Equal(
            created
                .Select(index => "indexed-" + index)
                .ToArray(),
            stored.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2)]
    public async Task PostBulk_WaitedAroundAForwardReferenceAndAFailedPart_ReturnsTheOriginalOrder(
        int? failOnErrors
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:BulkRequest\"],"
                + (failOnErrors is null
                    ? ""
                    : FormattableString.Invariant($"\"failOnErrors\":{failOnErrors},"))
                + """
                "Operations":[
                {"method":"PATCH","path":"/Users/bulkId:late",
                "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                "Operations":[{"op":"replace","path":"active","value":false}]}},
                {"method":"DELETE","path":"/Users/missing"},
                {"method":"POST","bulkId":"late","path":"/Users",
                "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"late"}}]}
                """)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        using var document = JsonDocument.Parse(body);
        var rows = document.RootElement.GetProperty("Operations");
        Assert.Equal(3, rows.GetArrayLength());
        AssertCompletion(rows[0], "PATCH", "200", null);
        AssertCompletion(rows[1], "DELETE", "404", MissingDetail);
        AssertCompletion(rows[2], "POST", "201", null);
        Assert.False(
            rows[0]
                .TryGetProperty("bulkId", out _));

        Assert.False(
            rows[1]
                .TryGetProperty("bulkId", out _));

        Assert.Equal(
            "late",
            rows[2]
                .GetProperty("bulkId")
                .GetString());

        Assert.Equal(
            rows[2]
                .GetProperty("location")
                .GetString(),
            rows[0]
                .GetProperty("location")
                .GetString());

        Assert.False(
            rows[0]
                .GetProperty("response")
                .GetProperty("active")
                .GetBoolean());

        Assert.NotEqual(
            rows[2]
                .GetProperty("version")
                .GetString(),
            rows[0]
                .GetProperty("version")
                .GetString());
    }

    private static string IndexedCreate(
        int index
    ) => FormattableString.Invariant(
            $$$"""{"method":"POST","bulkId":"indexed-{{{index}}}","path":"/Users","data":{"schemas":""")
        + FormattableString.Invariant(
            $$$"""["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"indexed-{{{index}}}"}}""");

    private static void AssertCompletion(
        JsonElement completion,
        string method,
        string status,
        string? detail
    )
    {
        Assert.Equal(
            method,
            completion
                .GetProperty("method")
                .GetString());

        Assert.Equal(
            status,
            completion
                .GetProperty("status")
                .GetString());

        if (status is "201" or "200")
        {
            return;
        }

        var failure = completion.GetProperty("response");
        Assert.Equal(
            status,
            failure
                .GetProperty("status")
                .GetString());

        Assert.False(failure.TryGetProperty("scimType", out _));
        Assert.Equal(
            detail,
            failure
                .GetProperty("detail")
                .GetString());
    }

    private static string? Text(
        JsonElement element,
        string name
    ) => element
        .GetProperty(name)
        .GetString();

    private static JsonElement Completion(
        JsonElement claims
    ) => claims
        .GetProperty("events")
        .GetProperty(ScimEventUris.AsyncResponse);
}
