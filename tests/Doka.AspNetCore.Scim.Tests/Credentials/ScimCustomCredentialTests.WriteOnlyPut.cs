namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Fact]
    public async Task CreateAsync_WriteOnlyChildAndWriteOnlyList_ReturnsTheRouteWithoutPinOrSecrets()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var vault = await ScimPrivateVault.OpenAsync(cancellationToken);

        // Act
        var created = await vault.Writer.CreateAsync(
            s_scope,
            s_type,
            RouteInput("fixture-old", 1, 2),
            cancellationToken);

        // Assert
        AssertRouteWithoutPinOrSecrets(created.Resource);
    }

    [Fact]
    public async Task ReplaceAsync_WriteOnlyChildAndWriteOnlyList_StoresTheNewValuesWithoutReturningThem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var vault = await ScimPrivateVault.OpenAsync(cancellationToken);
        var created = await vault.Writer.CreateAsync(
            s_scope,
            s_type,
            RouteInput("fixture-old", 1, 2),
            cancellationToken);

        var id = ScimSqliteInventory.IdOf(created);

        // Act
        var replaced = await vault.Writer.ReplaceAsync(
            s_scope,
            s_type,
            id,
            RouteInput("fixture-new", 3),
            null,
            cancellationToken);

        var stored = await vault.StoredAsync(Binding(id, s_type), cancellationToken);

        // Assert
        Assert.NotEqual(created.Revision, replaced.Revision);
        AssertRouteWithoutPinOrSecrets(replaced.Resource);
        Assert.Equal(2, stored.Count);
        Assert.Equal(
            "fixture-new",
            stored["/routes/0/pin"]
                .GetString());

        Assert.Equal(
            3,
            Assert
                .Single(
                    stored["/secrets"]
                        .EnumerateArray())
                .GetProperty("count")
                .GetInt32());
    }

    [Fact]
    public async Task GetAsync_ResourceWithReplacedWriteOnlyValues_ReturnsTheRouteWithoutPinOrSecrets()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var vault = await ScimPrivateVault.OpenAsync(cancellationToken);
        var created = await vault.Writer.CreateAsync(
            s_scope,
            s_type,
            RouteInput("fixture-old", 1, 2),
            cancellationToken);

        var id = ScimSqliteInventory.IdOf(created);
        await vault.Writer.ReplaceAsync(s_scope, s_type, id, RouteInput("fixture-new", 3), null, cancellationToken);

        // Act
        var fetched = await vault.Writer.GetAsync(s_scope, s_type, id, cancellationToken);

        // Assert
        Assert.NotNull(fetched);
        AssertRouteWithoutPinOrSecrets(fetched.Resource);
    }

    private static void AssertRouteWithoutPinOrSecrets(
        JsonElement resource
    )
    {
        var route = Assert.Single(
            resource
                .GetProperty("routes")
                .EnumerateArray());

        Assert.Equal(
            "route",
            route
                .GetProperty("name")
                .GetString());

        Assert.False(route.TryGetProperty("pin", out _));
        Assert.False(resource.TryGetProperty("secrets", out _));
    }

    private static ScimResourceInput RouteInput(
        string pin,
        params int[] counts
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { s_type.BaseSchema.Id },
                routes = new[]
                {
                    new
                    {
                        name = "route",
                        pin,
                    },
                },
                secrets = counts.Select(count => new { count }),
            }),
        s_type);
}
