namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
///     Scim:ConformanceTypes mounts TestResource and requires a conformance extension on Group; without it the host
///     mounts neither.
/// </summary>
public sealed partial class ReferenceHostTests
{
    private const string TestResourceSchema = "urn:ietf:params:scim:schemas:test:2.0:TestResource";
    private const string TestExtension = "urn:ietf:params:scim:schemas:extension:test:2.0:TestResource";
    private const string GroupExtension = "urn:example:scim:schemas:extension:conformance:2.0:Group";

    private const string TestResourceWithExtension = $$$"""
        {"schemas":["{{{TestResourceSchema}}}","{{{TestExtension}}}"],"identifier":"with-extension",
         "{{{TestExtension}}}":{"extRequired":"present"}}
        """;

    private const string TestResourceWithoutExtension = $$$"""
        {"schemas":["{{{TestResourceSchema}}}"],"identifier":"without-extension"}
        """;

    private const string GroupWithExtension = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group","{{{GroupExtension}}}"],"displayName":"with",
         "{{{GroupExtension}}}":{"costCenter":"4711"}}
        """;

    private const string GroupWithoutExtension = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"without"}
        """;

    [Fact]
    public async Task GetResourceType_WithoutConformanceTypes_KnowsNoTestResourceAndNoGroupExtension()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(this, "migrated");

        // Act
        using var test = await host.SendAsync(
            HttpMethod.Get,
            "ResourceTypes/TestResource",
            "bulk-writer",
            cancellationToken);

        using var group = await host.SendAsync(HttpMethod.Get, "ResourceTypes/Group", "bulk-writer", cancellationToken);
        using var document = await ReferenceHost.ParseAsync(group, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.OK), (test.StatusCode, group.StatusCode));
        Assert.False(document.RootElement.TryGetProperty("schemaExtensions", out _));
    }

    [Theory]
    [InlineData("TestResources", TestResourceWithExtension)]
    [InlineData("Groups", GroupWithExtension)]
    public async Task Post_ConformanceTypesWithTheRequiredExtension_Creates(
        string collection,
        string json
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, "migrated", ConformanceSettings());

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            collection,
            "bulk-writer",
            json,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("TestResources", TestResourceWithoutExtension)]
    [InlineData("Groups", GroupWithoutExtension)]
    public async Task Post_ConformanceTypesWithoutTheRequiredExtension_Returns400(
        string collection,
        string json
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, "migrated", ConformanceSettings());

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            collection,
            "bulk-writer",
            json,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_TestResourceTypeOnly_CreatesTheTestResourceAndAGroupWithoutTheExtension()
    {
        // Arrange
        var settings = ConformanceSettings("TestResource");
        await using var host = await ReferenceHost.StartAsync(this, "migrated", settings);

        // Act
        using var test = await host.SendAsync(
            HttpMethod.Post,
            "TestResources",
            "bulk-writer",
            TestResourceWithExtension,
            TestCancellationToken);

        using var group = await host.SendAsync(
            HttpMethod.Post,
            "Groups",
            "bulk-writer",
            GroupWithoutExtension,
            TestCancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (test.StatusCode, group.StatusCode));
    }

    /// <summary>Mounts the conformance types and grants their required fields to the clients that create them.</summary>
    private static Dictionary<string, string?> ConformanceSettings(
        string types = "true"
    ) => new()
    {
        ["Scim:ConformanceTypes"] = types,
        ["Scim:Clients:10:Write:6"] = GroupExtension + ":costCenter",
        ["Scim:Clients:10:Read:11"] = GroupExtension + ":costCenter",
        ["Scim:Clients:10:Write:7"] = TestResourceSchema + ":identifier",
        ["Scim:Clients:10:Read:12"] = TestResourceSchema + ":identifier",
        ["Scim:Clients:10:Write:8"] = TestExtension + ":extRequired",
        ["Scim:Clients:10:Read:13"] = TestExtension + ":extRequired",

        // WHY: A client that may create Groups needs a write grant for every required attribute, or the start fails.
        ["Scim:Clients:11:Write:4"] = GroupExtension + ":costCenter",
    };
}
