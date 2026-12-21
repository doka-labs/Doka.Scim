namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// The REST channel of the reference host: a client declared with kind Rest writes users in the customer record
/// format below the configured prefix, and a SCIM client cannot use those routes.
/// </summary>
public sealed partial class ReferenceHostTests
{
    private const string RestRecord = """{"personnelNumber":"4711","login":"rest.user","displayName":"Rest User"}""";

    [Fact]
    public async Task PutRecord_RestClient_Returns201AndServesTheRecord()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(this, "migrated");

        // Act
        using var created = await host.SendAsync(
            HttpMethod.Put,
            "hr/users/4711",
            "rest-writer",
            new ReferenceHost.SignedRequest
            {
                Json = RestRecord,
                MediaType = "application/json",
            },
            cancellationToken);

        using var read = await host.SendAsync(HttpMethod.Get, "hr/users/4711", "rest-writer", cancellationToken);
        using var record = await ReferenceHost.ParseAsync(read, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (created.StatusCode, read.StatusCode));
        Assert.Equal(
            """{"personnelNumber":"4711","login":"rest.user","displayName":"Rest User"}""",
            record.RootElement.GetRawText());
    }

    [Fact]
    public async Task PutRecord_ScimClient_Returns403()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(this, "migrated");

        // Act
        using var refused = await host.SendAsync(
            HttpMethod.Put,
            "hr/users/4711",
            "writer",
            new ReferenceHost.SignedRequest
            {
                Json = RestRecord,
                MediaType = "application/json",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    /// <summary>Declares the REST client of tenant-a and the prefix of the REST channel.</summary>
    private static void ConfigureRestClient(
        Dictionary<string, string?> settings
    )
    {
        settings["Scim:Rest:Prefix"] = "hr";
        ConfigureClient(settings, 14, "rest-writer", "tenant-a", true);
        settings["Scim:Clients:14:Kind"] = "Rest";
        settings["Scim:Clients:14:Operations:4"] = "Replace";
        settings["Scim:Clients:14:Operations:5"] = "Search";
        settings["Scim:Clients:14:Read:4"] = ScimIdentitySchemas.User.Id + ":externalId";
        settings["Scim:Clients:14:Write:3"] = ScimIdentitySchemas.User.Id + ":externalId";
    }
}
