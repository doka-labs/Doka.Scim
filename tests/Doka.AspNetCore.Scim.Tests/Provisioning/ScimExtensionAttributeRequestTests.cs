using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimExtensionAttributeRequestTests
{
    private const string Enterprise = ScimProviderTestHost.EnterpriseSchema;

    private const string User = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"alice",
        "emails":[{"value":"alice@example.com","type":"work"}],
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"employeeNumber":"E-1","department":"Sales"}}
        """;

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchUser_PathlessValueKeyIsSchemaUrnPlusAttribute_WritesTheExtensionAttribute(
        string op
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateUserAsync(host, cancellationToken);
        var patch = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"{{{op}}}","value":{"{{{Enterprise}}}:employeeNumber":"Aklq"}}]}
            """;

        // Act
        var (patchedStatus, patched) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            patch);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchedStatus);
        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal(
            "Aklq",
            patched
                .GetProperty(Enterprise)
                .GetProperty("employeeNumber")
                .GetString());

        Assert.Equal(
            "Aklq",
            stored
                .GetProperty(Enterprise)
                .GetProperty("employeeNumber")
                .GetString());

        Assert.Equal(
            "Sales",
            stored
                .GetProperty(Enterprise)
                .GetProperty("department")
                .GetString());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchUser_PathIsOnlyTheExtensionSchemaUrn_RejectsWithInvalidPathAndKeepsTheUser(
        string op
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateUserAsync(host, cancellationToken);
        var patch = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"{{{op}}}","path":"{{{Enterprise}}}","value":{"employeeNumber":"Aklq"}}]}
            """;

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Patch, "/Users/" + id, cancellationToken, patch);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal(
            "invalidPath",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            "E-1",
            stored
                .GetProperty(Enterprise)
                .GetProperty("employeeNumber")
                .GetString());
    }

    [Theory]
    [InlineData("emails")]
    [InlineData("emails," + Enterprise)]
    [InlineData(Enterprise + ",emails")]
    [InlineData("emails%2C" + Enterprise)]
    public async Task GetUser_ExcludedAttributesNameEmails_OmitsEmails(
        string excludedAttributes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateUserAsync(host, cancellationToken);

        // Act
        var (userStatus, user) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/" + id + "?excludedAttributes=" + excludedAttributes,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, userStatus);
        Assert.False(user.TryGetProperty("emails", out _));
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "E-1",
            user
                .GetProperty(Enterprise)
                .GetProperty("employeeNumber")
                .GetString());
    }

    [Theory]
    [InlineData("userName," + Enterprise)]
    [InlineData(Enterprise + ",userName")]
    public async Task GetUser_AttributesNameTheExtensionSchemaUrnBesideUserName_ReturnsOnlyUserNameOfTheTwo(
        string attributes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateUserAsync(host, cancellationToken);

        // Act
        var (userStatus, user) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/" + id + "?attributes=" + attributes,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, userStatus);
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());

        Assert.False(user.TryGetProperty(Enterprise, out _));
        Assert.False(user.TryGetProperty("emails", out _));
    }

    private static async Task<string> CreateUserAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.ReadAsync(HttpMethod.Post, "/Users", HttpStatusCode.Created, cancellationToken, User);

        if (!created.TryGetProperty("emails", out _))
        {
            throw new InvalidOperationException("The arranged user was created without its emails.");
        }

        return Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }
}
