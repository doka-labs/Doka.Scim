namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string RequestReturnedInput =
        """{"schemas":["urn:example:asset"],"label":"device","displayName":"issued"}""";

    [Fact]
    public async Task PostCustomResource_SubmittedRequestReturnedField_ReturnsIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            RequestReturnedInput,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);
        Assert.Equal(
            "issued",
            original
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task PutCustomResource_SubmittedRequestReturnedField_ReturnsTheReplacedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateRequestReturnedAssetAsync(cancellationToken);
        var replacement = RequestReturnedInput.Replace("issued", "updated", StringComparison.Ordinal);

        // Act
        using var replaced = await SendAsync(HttpMethod.Put, path, "source-a", replacement, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        using var updated = await ReadAsync(replaced, cancellationToken);
        Assert.Equal(
            "updated",
            updated
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task PatchCustomResource_UnrelatedField_OmitsTheRequestReturnedField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateRequestReturnedAssetAsync(cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"label",
            "value":"new label"}]}
            """;

        // Act
        using var unrelated = await SendAsync(HttpMethod.Patch, path, "source-a", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, unrelated.StatusCode);
        using var changed = await ReadAsync(unrelated, cancellationToken);
        Assert.False(changed.RootElement.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task PatchCustomResource_RequestReturnedField_ReturnsTheSubmittedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateRequestReturnedAssetAsync(cancellationToken);

        // Act
        using var patched = await PatchDisplayNameAsync(path, "source-a", "final", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        using var submitted = await ReadAsync(patched, cancellationToken);
        Assert.Equal(
            "final",
            submitted
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [InlineData("", "source-a", false)]
    [InlineData("?attributes=displayName", "source-a", true)]
    [InlineData("?attributes=displayName", "restricted", false)]
    public async Task GetCustomResource_RequestReturnedField_IsReturnedOnlyWhenSelectedAndReadable(
        string query,
        string caller,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateRequestReturnedAssetAsync(cancellationToken);

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, path + query, caller, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var document = await ReadAsync(fetched, cancellationToken);
        Assert.Equal(expected, document.RootElement.TryGetProperty("displayName", out var value));
        Assert.True(!expected || value.GetString() == "issued");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchCustomResources_RequestReturnedField_IsReturnedOnlyWhenSelected(
        bool explicitSelection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateRequestReturnedAssetAsync(cancellationToken);
        var selection = explicitSelection
            ? "?attributes=displayName"
            : "";

        // Act
        using var search = await SendAsync(HttpMethod.Get, "/custom/Assets" + selection, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var list = await ReadAsync(search, cancellationToken);
        var asset = Assert.Single(
            list
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(explicitSelection, asset.TryGetProperty("displayName", out var value));
        Assert.True(!explicitSelection || value.GetString() == "issued");
    }

    [Fact]
    public async Task PatchCustomResource_RequestReturnedFieldWithoutReadGrant_StoresButMasksTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateRequestReturnedAssetAsync(cancellationToken);
        App.Services.GetRequiredService<Access>()
            .AllowDisplayName = false;

        // Act
        using var writeWithoutRead = await PatchDisplayNameAsync(
            path + "?attributes=displayName",
            "cache",
            "restricted update",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, writeWithoutRead.StatusCode);
        using var masked = await ReadAsync(writeWithoutRead, cancellationToken);
        Assert.False(masked.RootElement.TryGetProperty("displayName", out _));
        using var verified = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=displayName",
            "source-a",
            cancellationToken);

        using var permitted = await ReadAsync(verified, cancellationToken);
        Assert.Equal(
            "restricted update",
            permitted
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    private async Task<string> CreateRequestReturnedAssetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            RequestReturnedInput,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);

        return "/custom/Assets/"
            + original
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private Task<HttpResponseMessage> PatchDisplayNameAsync(
        string path,
        string caller,
        string value,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        path,
        caller,
        JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "displayName",
                        value,
                    },
                },
            }),
        cancellationToken);
}
