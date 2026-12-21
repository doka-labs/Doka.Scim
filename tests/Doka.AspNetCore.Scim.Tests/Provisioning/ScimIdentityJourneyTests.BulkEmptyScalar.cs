namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EmptyScalarMount = "/lifecycle/";
    private const string EmptyScalarActor = "cache-no-store";

    [Fact]
    public async Task PostBulk_PatchWithAnEmptyScalarValue_RejectsThatOperationWithInvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _, _) = await CreateAddressOwnerAsync(cancellationToken);

        // Act
        using var response = await PostEmptyScalarBulkAsync(id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var receipt = await ReadAsync(response, cancellationToken);
        var parts = receipt.RootElement.GetProperty("Operations");
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal(
            "400",
            parts[0]
                .GetProperty("status")
                .GetString());

        var error = parts[0]
            .GetProperty("response");

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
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
    }

    [Fact]
    public async Task PostBulk_PatchWithAnEmptyScalarValue_CommitsTheIndependentCreate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _, _) = await CreateAddressOwnerAsync(cancellationToken);

        // Act
        using var response = await PostEmptyScalarBulkAsync(id, cancellationToken);

        // Assert
        using var receipt = await ReadAsync(response, cancellationToken);
        var created = receipt
            .RootElement
            .GetProperty("Operations")[1];

        Assert.Equal(
            "201",
            created
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "independent",
            created
                .GetProperty("bulkId")
                .GetString());

        var secondId = created
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        using var second = await SendAsync(
            HttpMethod.Get,
            EmptyScalarMount + "Users/" + secondId,
            EmptyScalarActor,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var independent = await ReadAsync(second, cancellationToken);
        Assert.Equal(
            "independent-user",
            independent
                .RootElement
                .GetProperty("userName")
                .GetString());
    }

    // WHY: Rollback contract: the failed patch operation must leave its target user exactly as created, while the
    // journal records only the original create and the independent create.
    [Fact]
    public async Task PostBulk_PatchWithAnEmptyScalarValue_KeepsTheTargetUserAndJournalsOnlyTheCreates()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, tag, baseline) = await CreateAddressOwnerAsync(cancellationToken);

        // Act
        using var response = await PostEmptyScalarBulkAsync(id, cancellationToken);

        // Assert
        using var receipt = await ReadAsync(response, cancellationToken);
        var secondId = Assert.IsType<string>(
            receipt
                .RootElement
                .GetProperty("Operations")[1]
                .GetProperty("response")
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        using var first = await SendAsync(
            HttpMethod.Get,
            EmptyScalarMount + "Users/" + id,
            EmptyScalarActor,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(tag, first.Headers.ETag);
        using var unchanged = await ReadAsync(first, cancellationToken);
        Assert.True(JsonElement.DeepEquals(baseline, unchanged.RootElement));
        await using var lifetime = App.Services.CreateAsyncScope();
        var entries = await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .Where(entry => entry.ResourceId == id || entry.ResourceId == secondId)
            .Select(entry => entry.ResourceId)
            .ToArrayAsync(cancellationToken);

        Assert.Equal(2, entries.Length);
        Assert.Contains(id, entries);
        Assert.Contains(secondId, entries);
    }

    private async Task<(string Id, EntityTagHeaderValue Tag, JsonElement Baseline)> CreateAddressOwnerAsync(
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<Access>()
            .ServiceBase = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), EmptyScalarMount);

        using var created = await SendAsync(
            HttpMethod.Post,
            EmptyScalarMount + "Users",
            EmptyScalarActor,
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"address-owner","title":"original",
             "addresses":[{"type":"work","locality":"north"},{"type":"work","locality":"south"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        if (created.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value created.Headers.ETag is missing.");
        }

        using var baseline = await ReadAsync(created, cancellationToken);

        return (Assert.IsType<string>(
            baseline
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false), created.Headers.ETag, baseline.RootElement.Clone());
    }

    private Task<HttpResponseMessage> PostEmptyScalarBulkAsync(
        string id,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        EmptyScalarMount + "Bulk",
        EmptyScalarActor,
        $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
         {"method":"PATCH","path":"/Users/{{{id}}}","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
           "Operations":[{"op":"replace","path":"title","value":"uncommitted"},
                         {"op":"replace","path":"addresses[type eq \"work\"].locality","value":[]}]}},
         {"method":"POST","path":"/Users","bulkId":"independent","data":{
           "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"independent-user"}}]}
        """,
        cancellationToken);
}
