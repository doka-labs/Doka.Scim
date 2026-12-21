namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    [Theory]
    [InlineData(
        "userName",
        "string",
        false,
        true,
        false,
        "readWrite",
        "default",
        "server")]
    [InlineData(
        "displayName",
        "string",
        false,
        false,
        false,
        "readWrite",
        "default",
        "none")]
    [InlineData(
        "groups",
        "complex",
        true,
        false,
        null,
        "readOnly",
        "default",
        null)]
    public async Task GetSchema_UserAttribute_DescribesItsCharacteristics(
        string name,
        string type,
        bool multiValued,
        bool required,
        bool? caseExact,
        string mutability,
        string returned,
        string? uniqueness
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + ScimIdentitySchemas.User.Id, "enterprise", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var descriptor = AssertSingleNamed(body.RootElement.GetProperty("attributes"), name);
        Assert.Equal(type, Text(descriptor, "type"));
        Assert.Equal(
            multiValued,
            descriptor
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            required,
            descriptor
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(caseExact, OptionalBoolean(descriptor, "caseExact"));

        Assert.Equal(mutability, Text(descriptor, "mutability"));
        Assert.Equal(returned, Text(descriptor, "returned"));
        Assert.Equal(uniqueness, OptionalText(descriptor, "uniqueness"));
    }
}
