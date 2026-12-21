using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimResourceSchemasHttpTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string EnterpriseSchema = ScimProviderTestHost.EnterpriseSchema;
    private const string LowercaseEnterpriseSchema = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:user";

    [Fact]
    public async Task PostUser_MemberNamesInAnotherCase_ReturnsTheDeclaredSpellings()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (createdStatus, created) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""
            {"SCHEMAS":["{{UserSchema}}","{{EnterpriseSchema}}"],"USERNAME":"cased","DisplayName":"Cased",
             "NAME":{"GIVENNAME":"Ada"},"{{EnterpriseSchema}}":{"DEPARTMENT":"Research"} }
            """);

        var (storedStatus, stored) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/"
            + created
                .GetProperty("id")
                .GetString(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, createdStatus);
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal(
            "cased",
            stored
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "Cased",
            stored
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            "Ada",
            stored
                .GetProperty("name")
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "Research",
            stored
                .GetProperty(EnterpriseSchema)
                .GetProperty("department")
                .GetString());

        Assert.Equal(
            [UserSchema, EnterpriseSchema],
            stored
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString())
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("""{"userName":"without"}""")]
    [InlineData("""{"schemas":null,"userName":"null"}""")]
    [InlineData("""{"schemas":[],"userName":"empty"}""")]
    [InlineData("""{"schemas":"{0}","userName":"text"}""")]
    [InlineData("""{"schemas":["{0}","{0}"],"userName":"repeated"}""")]
    [InlineData("""{"schemas":["{0}","urn:example:unknown"],"userName":"unknown"}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"userName":"other"}""")]
    [InlineData("""{"schemas":["{1}"],"userName":"extension-only"}""")]
    [InlineData("""{"schemas":["{0}","{2}"],"userName":"cased"}""")]
    public async Task PostUser_SchemasNotListingExactlyTheTypesSchemas_Returns400InvalidValueWithoutEffect(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Post, "/Users", cancellationToken, Fill(body));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        AssertSchemaError(error);
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PostUser_ExtensionAttributesInTheirSchemaContainer_StoresThemInThatContainer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (createdStatus, created) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}","{{EnterpriseSchema}}"],"userName":"employee",
             "{{EnterpriseSchema}}":{"employeeNumber":"701","department":"Research"} }
            """);

        // Assert
        Assert.Equal(HttpStatusCode.Created, createdStatus);
        var extension = created.GetProperty(EnterpriseSchema);
        Assert.Equal(
            "701",
            extension
                .GetProperty("employeeNumber")
                .GetString());

        Assert.Equal(
            "Research",
            extension
                .GetProperty("department")
                .GetString());

        Assert.False(created.TryGetProperty("employeeNumber", out _));
        Assert.False(created.TryGetProperty("department", out _));
    }

    [Theory]
    [InlineData("""{"schemas":["{0}"],"userName":"undeclared","{1}":{"department":"Research"}}""")]
    [InlineData("""{"schemas":["{0}","{1}"],"userName":"scalar","{1}":"Research"}""")]
    public async Task PostUser_ExtensionContainerNotDeclaredOrNoObject_Returns400InvalidValueWithoutEffect(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Post, "/Users", cancellationToken, Fill(body));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        AssertSchemaError(error);
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
    }

    private static string Fill(
        string body
    ) => body
        .Replace("{0}", UserSchema, StringComparison.Ordinal)
        .Replace("{1}", EnterpriseSchema, StringComparison.Ordinal)
        .Replace("{2}", LowercaseEnterpriseSchema, StringComparison.Ordinal);

    private static void AssertSchemaError(
        JsonElement error
    )
    {
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "400",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            "The resource does not satisfy its schema.",
            error
                .GetProperty("detail")
                .GetString());
    }
}
