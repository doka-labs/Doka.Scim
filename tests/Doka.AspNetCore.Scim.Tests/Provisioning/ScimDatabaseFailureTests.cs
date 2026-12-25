using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimDatabaseFailureTests
{
    private const string ResourceInsert = "INSERT INTO \"Host_ScimResources\"";
    private const string ResourceTable = "\"Host_ScimResources\"";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    [Fact]
    public async Task Create_DatabaseFailure_Returns500ScimErrorWithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new ScimDatabaseFailure();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { Interceptors = [failure] },
            cancellationToken);

        const string body = $$"""{"schemas":["{{UserSchema}}"],"userName":"failed"}""";
        failure.Arm((command, _) => command.CommandText.StartsWith(ResourceInsert, StringComparison.Ordinal));

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, body);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        failure.Disarm();
        var (retriedStatus, retried) = await host.AnswerAsync(HttpMethod.Post, "/Users", cancellationToken, body);
        var (foundStatus, found) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22failed%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, retriedStatus);
        Assert.Equal(HttpStatusCode.OK, foundStatus);
        Assert.True(failure.Fired);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        ScimTestExchange.AssertFailureDetail(
            "The resource operation could not be confirmed.",
            AssertUnnamedFailure(text));

        Assert.False(response.Headers.Contains("Location"));
        Assert.Equal(
            1,
            found
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            retried
                .GetProperty("id")
                .GetString(),
            found
                .GetProperty("Resources")[0]
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task PostBulk_DatabaseFailureInOneOperation_AttributesItAndAppliesTheOthers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new ScimDatabaseFailure();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { Interceptors = [failure] },
            cancellationToken);

        const string body = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST",
            "path":"/Users","bulkId":"failed","data":{"schemas":["{{{UserSchema}}}"],"userName":"failed"}},
            {"method":"POST","path":"/Users","bulkId":"applied","data":{"schemas":["{{{UserSchema}}}"],
            "userName":"applied"}}]}
            """;

        failure.Arm((command, _) => command.CommandText.StartsWith(ResourceInsert, StringComparison.Ordinal));

        // Act
        var (replyStatus, reply) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, body);
        failure.Disarm();
        var (failedStatus, failed) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22failed%22",
            cancellationToken);

        var (appliedStatus, applied) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22applied%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        Assert.Equal(HttpStatusCode.OK, failedStatus);
        Assert.Equal(HttpStatusCode.OK, appliedStatus);
        Assert.True(failure.Fired);
        var operations = reply
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            ["failed", "applied"],
            operations.Select(operation => operation
                .GetProperty("bulkId")
                .GetString()));

        Assert.Equal(
            ["500", "201"],
            operations.Select(operation => operation
                .GetProperty("status")
                .GetString()));

        Assert.Equal(
            "The bulk resource operation could not be confirmed. Its outcome may be unknown: read the resource before "
            + "repeating the operation.",
            AssertUnnamedFailure(
                operations[0]
                    .GetProperty("response")
                    .GetRawText()));

        Assert.False(
            operations[0]
                .TryGetProperty("location", out _));

        Assert.Equal(
            0,
            failed
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            1,
            applied
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Search_DatabaseFailureWhileReadingThePage_Returns500ScimError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new ScimDatabaseFailure();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { Interceptors = [failure] },
            cancellationToken);

        failure.Arm((command, _) => command.CommandText.StartsWith("SELECT", StringComparison.Ordinal)
            && command.CommandText.Contains(ResourceTable, StringComparison.Ordinal));

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users?count=1", cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.True(failure.Fired);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        ScimTestExchange.AssertFailureDetail("The search could not be completed.", AssertUnnamedFailure(text));
    }

    /// <summary>Checks a 500 error without a SCIM type or database text and returns its detail.</summary>
    private static string? AssertUnnamedFailure(
        string text
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "500",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.DoesNotContain("Injected", text, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT", text, StringComparison.Ordinal);

        return error
            .RootElement
            .GetProperty("detail")
            .GetString();
    }
}
