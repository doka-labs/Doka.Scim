namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData(ScimCompatibilityProfile.Default)]
    [InlineData(ScimCompatibilityProfile.Entra)]
    [InlineData(ScimCompatibilityProfile.Okta)]
    public async Task PostAsset_ChunkedBodyAtTheNestingLimit_CreatesTheAsset(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ActivateProfileAsync(profile, cancellationToken);

        // Act
        using var response = await PostChunkedNestedAssetAsync(64, cancellationToken);

        // Assert
        using var result = await ReadAsync(response, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(
            "blue",
            result
                .RootElement
                .GetProperty(s_details.Id)
                .GetProperty("colour")
                .GetString());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default)]
    [InlineData(ScimCompatibilityProfile.Entra)]
    [InlineData(ScimCompatibilityProfile.Okta)]
    public async Task PostAsset_ChunkedBodyBeyondTheNestingLimit_Returns400WithoutScimType(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ActivateProfileAsync(profile, cancellationToken);

        // Act
        using var response = await PostChunkedNestedAssetAsync(65, cancellationToken);

        // Assert
        using var result = await ReadAsync(response, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(result.RootElement.TryGetProperty("scimType", out _));
    }

    private async Task ActivateProfileAsync(
        ScimCompatibilityProfile profile,
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<Access>()
            .Profile = profile;

        if (profile != ScimCompatibilityProfile.Entra)
        {
            return;
        }

        await using var di = App.Services.CreateAsyncScope();
        var authority = di.ServiceProvider.GetRequiredService<EfScimEntraProfiles<HostContext>>();
        var change = await authority.ChangeAsync(
            new ScimProvisioningScope("a", "a", "administrator"),
            "source-a",
            0,
            true,
            cancellationToken);

        if (!change.Accepted)
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }
    }

    private async Task<HttpResponseMessage> PostChunkedNestedAssetAsync(
        int depth,
        CancellationToken cancellationToken
    )
    {
        // WHY: The unknown string spans the body's receive buffer. Brackets inside strings and sequential siblings
        // add no depth.
        var text = new string('[', 20000) + """[]{}""";
        var siblings = string.Join(',', Enumerable.Repeat("{}", 128));
        const string prefix = """{"schemas":["urn:example:asset","urn:example:"""
            + """asset:details"],"label":"qualified","urn:example:asset:details":{"colour":"blue","text":""";

        var json = prefix
            + '"'
            + text
            + '"'
            + ""","siblings":["""
            + siblings
            + """],"ignored":"""
            + new string('[', depth - 2)
            + new string(']', depth - 2)
            + "}}";

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/custom/Assets", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        request.Headers.TransferEncodingChunked = true;
        request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");

        return await Client.SendAsync(request, cancellationToken);
    }
}
