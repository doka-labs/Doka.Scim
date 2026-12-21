namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimMessageSchemaTests
{
    private const string ListResponseSchema = "urn:ietf:params:scim:api:messages:2.0:ListResponse";
    private const string BulkResponseSchema = "urn:ietf:params:scim:api:messages:2.0:BulkResponse";
    private const string InvalidPatch = "The PATCH document has invalid operation syntax.";
    private const string InvalidBulk = "The Bulk request or operation is invalid.";
    private const string InvalidSearch = "Invalid SearchRequest schema.";

    private const string Operations =
        "\"Operations\":[{\"op\":\"replace\",\"path\":\"displayName\",\"value\":\"Changed\"}]";

    private const string Creation =
        "\"Operations\":[{\"method\":\"POST\",\"path\":\"/Users\",\"bulkId\":\"one\",\"data\":"
        + "{\"schemas\":[\""
        + ScimTestExchange.UserSchema
        + "\"],\"userName\":\"created\"}}]";

    [Theory]
    [InlineData("PATCH", "/Users/{id}", ScimTestExchange.SearchSchema, Operations, "invalidSyntax", InvalidPatch)]
    [InlineData("PATCH", "/Users/{id}", ScimTestExchange.BulkSchema, Operations, "invalidSyntax", InvalidPatch)]
    [InlineData("POST", "/Bulk", ScimTestExchange.PatchSchema, Creation, "invalidSyntax", InvalidBulk)]
    [InlineData("POST", "/Bulk", BulkResponseSchema, Creation, "invalidSyntax", InvalidBulk)]
    [InlineData("POST", "/Users/.search", ScimTestExchange.PatchSchema, "\"count\":1", "invalidSyntax", InvalidSearch)]
    [InlineData("POST", "/.search", ListResponseSchema, "\"count\":1", "invalidSyntax", InvalidSearch)]
    public async Task Send_EnvelopeNamingAnotherMessageSchema_Returns400WithoutEffect(
        string method,
        string target,
        string schema,
        string members,
        string? scimType,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();
        var before = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            target.Replace("{id}", id, StringComparison.Ordinal),
            cancellationToken,
            $$"""{"schemas":["{{schema}}"],{{members}}}""");

        var error = await response.ReadJsonAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", scimType, detail);
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(1, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("PATCH", "/Users/{id}", ScimTestExchange.PatchSchema, Operations, ScimTestExchange.UserSchema)]
    [InlineData("POST", "/Bulk", ScimTestExchange.BulkSchema, Creation, BulkResponseSchema)]
    [InlineData("POST", "/Users/.search", ScimTestExchange.SearchSchema, "\"count\":1", ListResponseSchema)]
    [InlineData("POST", "/.search", ScimTestExchange.SearchSchema, "\"count\":1", ListResponseSchema)]
    public async Task Send_EnvelopeNamingItsMessageSchema_AnswersWithTheMatchingResponseSchema(
        string method,
        string target,
        string schema,
        string members,
        string responseSchema
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();

        // Act
        var (answerStatus, answer) = await host.AnswerAsync(
            new HttpMethod(method),
            target.Replace("{id}", id, StringComparison.Ordinal),
            cancellationToken,
            $$"""{"schemas":["{{schema}}"],{{members}}}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answerStatus);
        Assert.Equal(
            responseSchema,
            Assert
                .Single(
                    answer
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());
    }
}
