namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string SupervisorBody = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"supervisor"}""";

    // WHY: Deleting the supervisor and creating a new one under the same login is one sequence; the contract is that
    // the new supervisor gets a new identity and the employee keeps its reference to the original one.
    [Fact]
    public async Task PostUser_LoginOfADeletedSupervisor_CreatesANewIdentityAndKeepsTheEmployeeReference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (originalId, originalUri, employeePath) = await CreateSupervisedEmployeeAsync(cancellationToken);

        // Act
        using var deleted = await SendAsync(HttpMethod.Delete, "Users/" + originalId, "cache", cancellationToken);
        using var replacement = await SendAsync(HttpMethod.Post, "Users", "cache", SupervisorBody, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await deleted.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);
        using var successor = await ReadAsync(replacement, cancellationToken);
        var newId = successor
            .RootElement
            .GetProperty("id")
            .GetString();

        Assert.NotEqual(originalId, newId);
        using var page = await SendAsync(
            HttpMethod.Get,
            "Users?startIndex=1&filter=" + Uri.EscapeDataString("userName eq \"supervisor\""),
            "cache",
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        using var found = await ReadAsync(page, cancellationToken);
        Assert.Equal(
            1,
            found
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            newId,
            Assert
                .Single(
                    found
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());

        using var loaded = await SendAsync(HttpMethod.Get, employeePath, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        using var current = await ReadAsync(loaded, cancellationToken);
        var reference = ReadManager(current.RootElement);
        Assert.Equal(
            originalId,
            reference
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            originalUri,
            reference
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("PUT", true)]
    [InlineData("PATCH", true)]
    [InlineData("DELETE", false)]
    public async Task SendToUser_IdOfADeletedSupervisorAfterLoginReuse_Returns404(
        string method,
        bool withBody
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (originalId, _, _) = await CreateSupervisedEmployeeAsync(cancellationToken);
        using var deleted = await SendAsync(HttpMethod.Delete, "Users/" + originalId, "cache", cancellationToken);
        using var replacement = await SendAsync(HttpMethod.Post, "Users", "cache", SupervisorBody, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, replacement.StatusCode);
        var body = withBody
            ? method == "PUT"
                ? SupervisorBody
                : DeactivatePatchBody
            : null;

        // Act
        using var missing = await SendAsync(
            new HttpMethod(method),
            "Users/" + originalId,
            "cache",
            body,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private async Task<(string OriginalId, string OriginalUri, string EmployeePath)> CreateSupervisedEmployeeAsync(
        CancellationToken cancellationToken
    )
    {
        using var first = await SendAsync(HttpMethod.Post, "Users", "cache", SupervisorBody, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, first.StatusCode);
        using var original = await ReadAsync(first, cancellationToken);
        var originalId = Assert.IsType<string>(
            original
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var originalUri = Assert.IsType<Uri>(first.Headers.Location, exactMatch: false)
            .AbsoluteUri;

        var employeeInput = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id, EnterpriseExtension },
            ["userName"] = "employee",
            [EnterpriseExtension] = new
            {
                manager = new Dictionary<string, string>
                {
                    ["value"] = originalId,
                    ["$ref"] = originalUri,
                },
            },
        };

        using var staff = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            JsonSerializer.Serialize(employeeInput),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, staff.StatusCode);
        using var employee = await ReadAsync(staff, cancellationToken);

        return (originalId, originalUri, "Users/"
            + employee
                .RootElement
                .GetProperty("id")
                .GetString());
    }
}
