using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimPatchOperationNameTests
{
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string Invalid = "The PATCH document has invalid operation syntax.";

    [Theory]
    [InlineData("\"add\"", "added")]
    [InlineData("\"ADD\"", "added")]
    [InlineData("\"Add\"", "added")]
    [InlineData("\"aDd\"", "added")]
    [InlineData("\"\\u0061dd\"", "added")]
    [InlineData("\"\\u0041DD\"", "added")]
    [InlineData("\"replace\"", "added")]
    [InlineData("\"REPLACE\"", "added")]
    [InlineData("\"Replace\"", "added")]
    [InlineData("\"rEpLaCe\"", "added")]
    [InlineData("\"remove\"", null)]
    [InlineData("\"REMOVE\"", null)]
    [InlineData("\"Remove\"", null)]
    [InlineData("\"rEmOvE\"", null)]
    [InlineData("\"remov\\u0065\"", null)]
    public async Task Patch_KnownOperationInAnyAsciiCase_IsApplied(
        string op,
        string? displayName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        var (patchedStatus, patched) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            Patch(op));

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchedStatus);
        Assert.Equal(displayName, DisplayName(patched));
    }

    [Theory]
    [InlineData("\"move\"")]
    [InlineData("\"adds\"")]
    [InlineData("\"ad\"")]
    [InlineData("\"\"")]
    [InlineData("\" add\"")]
    [InlineData("\"add \"")]
    [InlineData("\"a dd\"")]
    [InlineData("\"add\\t\"")]
    [InlineData("\"add\\u0000\"")]
    [InlineData("\"\\u0430dd\"")]
    [InlineData("\"\\uFF41dd\"")]
    [InlineData("\"r\\u0435place\"")]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("[\"add\"]")]
    [InlineData("{\"op\":\"add\"}")]
    [InlineData(null)]
    public async Task Patch_InvalidOperationName_Returns400InvalidSyntaxWithoutEffect(
        string? op
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Patch, "/Users/" + id, cancellationToken, Patch(op));
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertInvalidSyntax(text);
        Assert.Equal(Version(before), Version(after));
        Assert.Equal("original", DisplayName(after));
    }

    [Fact]
    public async Task PostBulk_MixedCaseOperationName_IsApplied()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        var operation = await BulkPatchAsync(host, id, "\"Replace\"", cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            "200",
            operation
                .GetProperty("status")
                .GetString());

        Assert.Equal("added", DisplayName(after));
    }

    [Fact]
    public async Task PostBulk_LookalikeOperationName_Returns400InvalidSyntaxWithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        var operation = await BulkPatchAsync(host, id, "\"r\\u0435place\"", cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            "400",
            operation
                .GetProperty("status")
                .GetString());

        AssertInvalidSyntax(
            operation
                .GetProperty("response")
                .GetRawText());

        Assert.Equal("original", DisplayName(after));
    }

    private static async Task<JsonElement> BulkPatchAsync(
        ScimProviderTestHost host,
        string id,
        string op,
        CancellationToken cancellationToken
    )
    {
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"PATCH",
            "path":"/Users/{{id}}","data":{{Patch(op)}}}]}
            """;

        var reply = await host.ReadAsync(HttpMethod.Post, "/Bulk", HttpStatusCode.OK, cancellationToken, body);

        return reply
            .GetProperty("Operations")[0];
    }

    private static string Patch(
        string? op
    ) => op is null
        ? $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"path":"displayName","value":"added"}]}"""
        : $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"op":{{op}},"path":"displayName","value":"added"}]}""";

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.CreateUserAsync("existing", cancellationToken, ""","displayName":"original" """.TrimEnd()))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);

    private static string? DisplayName(
        JsonElement resource
    ) => resource.TryGetProperty("displayName", out var value)
        ? value.GetString()
        : null;

    private static string Version(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("meta")
            .GetProperty("version")
            .GetString(),
        exactMatch: false);

    private static void AssertInvalidSyntax(
        string text
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "invalidSyntax",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            Invalid,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }
}
