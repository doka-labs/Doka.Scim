namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string FilteredAddressPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","value":{"title":"new","nickName":"added"}},
         {"op":"replace","path":"addresses[type eq \"work\"].locality","value":"Central"},
         {"op":"replace","path":"addresses[type eq \"work\"].postalCode","value":"12345"}]}
        """;

    private const string AddressListPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"addresses","value":[{"type":"other","streetAddress":"New office"}]}]}
        """;

    private static readonly string[] s_addressSearchSchemas = ["urn:ietf:params:scim:api:messages:2.0:SearchRequest"];

    [Fact]
    public async Task PatchUser_FilteredReplaceOfAddressChildren_ReturnsTheStoredRepresentation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path, _) = await CreateAddressReplaceUserAsync(cancellationToken);

        // Act
        using var patched = await SendAsync(HttpMethod.Patch, path, "cache", FilteredAddressPatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        using var result = await ReadAsync(patched, cancellationToken);
        using var get = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var read = await ReadAsync(get, cancellationToken);
        Assert.True(JsonElement.DeepEquals(result.RootElement, read.RootElement));
        Assert.Equal(
            "new",
            read
                .RootElement
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            "added",
            read
                .RootElement
                .GetProperty("nickName")
                .GetString());
    }

    [Fact]
    public async Task PatchUser_FilteredReplaceOfAddressChildren_UpdatesEveryMatchAndKeepsTheOtherAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path, home) = await CreateAddressReplaceUserAsync(cancellationToken);

        // Act
        using var patched = await SendAsync(HttpMethod.Patch, path, "cache", FilteredAddressPatch, cancellationToken);

        // Assert
        using var get = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        using var read = await ReadAsync(get, cancellationToken);
        var addresses = read
            .RootElement
            .GetProperty("addresses")
            .EnumerateArray()
            .ToDictionary(item => Assert.IsType<string>(
                item
                    .GetProperty("streetAddress")
                    .GetString(),
                exactMatch: false));

        Assert.Equal(3, addresses.Count);
        Assert.All(
            new[] { addresses["Office A"], addresses["Office B"] },
            work =>
            {
                Assert.Equal(
                    "work",
                    work
                        .GetProperty("type")
                        .GetString());

                Assert.Equal(
                    "Central",
                    work
                        .GetProperty("locality")
                        .GetString());

                Assert.Equal(
                    "12345",
                    work
                        .GetProperty("postalCode")
                        .GetString());
            });

        Assert.True(JsonElement.DeepEquals(home, addresses["House"]));
    }

    [Fact]
    public async Task PatchUser_ReplaceTheWholeAddressList_KeepsOnlyTheNewAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path, _) = await CreateAddressReplaceUserAsync(cancellationToken);
        using var patched = await SendAsync(HttpMethod.Patch, path, "cache", FilteredAddressPatch, cancellationToken);

        // Act
        using var replaced = await SendAsync(HttpMethod.Patch, path, "cache", AddressListPatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        using var latest = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, latest.StatusCode);
        using var committed = await ReadAsync(latest, cancellationToken);
        var only = Assert.Single(
            committed
                .RootElement
                .GetProperty("addresses")
                .EnumerateArray());

        Assert.Equal(
            "New office",
            only
                .GetProperty("streetAddress")
                .GetString());

        Assert.False(only.TryGetProperty("postalCode", out _));
    }

    [Theory]
    [InlineData("""addresses[type eq "work" and postalCode eq "12345"]""", 0)]
    [InlineData("""addresses[type eq "other" and streetAddress eq "New office"]""", 1)]
    public async Task PostUserSearch_AddressFilterAfterTheListReplacement_MatchesOnlyTheNewAddress(
        string filter,
        int matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path, _) = await CreateAddressReplaceUserAsync(cancellationToken);
        using var patched = await SendAsync(HttpMethod.Patch, path, "cache", FilteredAddressPatch, cancellationToken);
        using var replaced = await SendAsync(HttpMethod.Patch, path, "cache", AddressListPatch, cancellationToken);

        // Act
        using var search = await SendAsync(
            HttpMethod.Post,
            "Users/.search",
            "cache",
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_addressSearchSchemas,
                    filter,
                }),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var page = await ReadAsync(search, cancellationToken);
        Assert.Equal(
            Enumerable
                .Repeat(id, matches)
                .ToArray(),
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(hit => hit
                    .GetProperty("id")
                    .GetString())
                .ToArray());
    }

    private async Task<(string Id, string Path, JsonElement Home)> CreateAddressReplaceUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"address-replace","title":"old",
             "addresses":[{"type":"work","streetAddress":"Office A","locality":"first"},
                          {"type":"home","streetAddress":"House","locality":"home"},
                          {"type":"work","streetAddress":"Office B","locality":"second"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var resource = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            resource
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var home = resource
            .RootElement
            .GetProperty("addresses")
            .EnumerateArray()
            .Single(item => item
                .GetProperty("type")
                .ValueEquals("home"))
            .Clone();

        return (id, "Users/" + id, home);
    }
}
