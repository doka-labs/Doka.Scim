namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private static readonly ScimResourceTypeDefinition s_employee = new(
        "Employee",
        "/Employees",
        ScimIdentityResourceTypes.User.BaseSchema,
        ScimIdentityResourceTypes.User.Extensions);

    [Theory]
    [InlineData("/Groups", "/Groups")]
    [InlineData("/Users", "/Groups")]
    [InlineData("/Groups", "/Users")]
    [InlineData("/Employees", "/Employees")]
    [InlineData("/Users", "/Employees")]
    [InlineData("/Employees", "/Users")]
    public async Task PostBulk_DisplayNamePatchesOutsideTheUserCollection_AppliesBothInRequestOrder(
        string firstCollection,
        string secondCollection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(
            "/scim",
            [.. ScimResourceCatalog.Standard.ResourceTypes, s_employee],
            cancellationToken);

        host.Isolation.AllowGroup = true;
        string[] paths =
        [
            await ArrangeNamedResourceAsync(host, firstCollection, "first", cancellationToken),
            await ArrangeNamedResourceAsync(host, secondCollection, "second", cancellationToken),
        ];

        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(
            DisplayNamePatchAt(paths[0], "renamed0") + "," + DisplayNamePatchAt(paths[1], "renamed1"),
            cancellationToken);

        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.Equal(
            "renamed0",
            stored[paths[0][(paths[0]
                    .LastIndexOf('/')
                + 1)..]].DisplayName);

        Assert.Equal(
            "renamed1",
            stored[paths[1][(paths[1]
                    .LastIndexOf('/')
                + 1)..]].DisplayName);

        Assert.All(stored.Values, row => Assert.Equal(2, row.Revision));
        Assert.Equal(4, journal);
    }

    private static async Task<string> ArrangeNamedResourceAsync(
        BulkHost host,
        string collection,
        string name,
        CancellationToken cancellationToken
    )
    {
        var data = collection == "/Groups"
            ? "{\"schemas\":[\"urn:ietf:params:scim:schemas:core:2.0:Group\"],\"displayName\":\"" + name + "\"}"
            : "{\"schemas\":[\"urn:ietf:params:scim:schemas:core:2.0:User\"],\"userName\":\"" + name + "\"}";

        using var created = await host.ArrangeStatusesAsync(
            "{\"method\":\"POST\",\"path\":\"" + collection + "\",\"bulkId\":\"n\",\"data\":" + data + "}",
            s_createdOnce,
            cancellationToken);

        return collection
            + "/"
            + ResourceId(
                created
                    .RootElement
                    .GetProperty("Operations")[0]);
    }

    private static string DisplayNamePatchAt(
        string path,
        string value
    ) => "{\"method\":\"PATCH\",\"path\":\""
        + path
        + "\",\"data\":{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],"
        + "\"Operations\":[{\"op\":\"replace\",\"path\":\"displayName\",\"value\":\""
        + value
        + "\"}]}}";
}
