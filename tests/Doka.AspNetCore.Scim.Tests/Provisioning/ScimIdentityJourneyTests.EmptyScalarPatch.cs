namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("""{"op":"replace","path":"displayName","value":[]}""")]
    [InlineData("""{"op":"replace","value":{"displayName":[]}}""")]
    [InlineData("""{"op":"replace","path":"addresses[type eq \"work\"].locality","value":[]}""")]
    [InlineData("""{"op":"replace","path":"addresses[type eq \"work\"]","value":{"locality":[]}}""")]
    public async Task PatchUser_EmptyArrayForAScalar_Returns400InvalidValue(
        string invalid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path) = await CreateScalarCardinalityUserAsync(cancellationToken);

        // Act
        using var patch = await SendAsync(
            HttpMethod.Patch,
            path,
            "cache",
            ScalarCardinalityPatch(invalid),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, patch.StatusCode);
        using var error = await ReadAsync(patch, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: the empty array must reject the whole patch, so the earlier title change is not
    // committed and both work addresses, the version and the journal stay unchanged.
    [Theory]
    [InlineData("""{"op":"replace","path":"displayName","value":[]}""")]
    [InlineData("""{"op":"replace","value":{"displayName":[]}}""")]
    [InlineData("""{"op":"replace","path":"addresses[type eq \"work\"].locality","value":[]}""")]
    [InlineData("""{"op":"replace","path":"addresses[type eq \"work\"]","value":{"locality":[]}}""")]
    public async Task PatchUser_EmptyArrayForAScalar_KeepsBothWorkAddressesVersionAndJournal(
        string invalid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path) = await CreateScalarCardinalityUserAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, before.StatusCode);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        using var baseline = await ReadAsync(before, cancellationToken);
        RequireOutcome(
            2,
            baseline
                .RootElement
                .GetProperty("addresses")
                .GetArrayLength());

        var previousJournal = await ReadJournalOperationsAsync(id, cancellationToken);
        RequireOutcome(1, previousJournal.Length);

        // Act
        using var patch = await SendAsync(
            HttpMethod.Patch,
            path,
            "cache",
            ScalarCardinalityPatch(invalid),
            cancellationToken);

        // Assert
        using var after = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
        using var unchanged = await ReadAsync(after, cancellationToken);
        Assert.True(JsonElement.DeepEquals(baseline.RootElement, unchanged.RootElement));
        Assert.Equal(previousJournal, await ReadJournalOperationsAsync(id, cancellationToken));
    }

    private static string ScalarCardinalityPatch(
        string invalid
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"title","value":"uncommitted"},{{invalid}}]}
        """;

    private async Task<(string Id, string Path)> CreateScalarCardinalityUserAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"scalar-cardinality",
            "title":"original",
             "displayName":"Original Name","addresses":[{"type":"work","streetAddress":"Office A","locality":"first"},
              {"type":"work","streetAddress":"Office B","locality":"second"}]}
            """,
            "cache",
            cancellationToken);

        return (id, "Users/" + id);
    }

    private async Task<string[]> ReadJournalOperationsAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();

        return await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .Where(entry => entry.ResourceId == id)
            .OrderBy(entry => entry.Revision)
            .Select(entry => entry.OperationId)
            .ToArrayAsync(cancellationToken);
    }
}
