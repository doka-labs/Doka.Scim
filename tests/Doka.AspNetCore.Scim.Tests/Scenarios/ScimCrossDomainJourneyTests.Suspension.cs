namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimCrossDomainJourneyTests
{
    [Fact]
    public async Task PatchUser_SuspendedBeforeItsRemoval_Returns200AndKeepsTheUserReadableAsInactive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var peer = await StartPeerAsync(cancellationToken);
        var path = await CreateUserPathAsync(peer, cancellationToken);

        // Act
        using var suspended = await SuspendAsync(peer, path, cancellationToken);
        using var read = await peer.GetAsync("owner", path, cancellationToken);
        var stored = await BodyAsync(read, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.False(
            Assert
                .IsType<JsonNode>(stored["active"], exactMatch: false)
                .GetValue<bool>());

        Assert.Equal(
            "person-37",
            Assert
                .IsType<JsonNode>(stored["userName"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(1, await peer.StoredUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task DeleteUser_SuspendedUserRemovedLater_Returns204AndThenReturns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var peer = await StartPeerAsync(cancellationToken);
        var path = await CreateUserPathAsync(peer, cancellationToken);
        using (var suspended = await SuspendAsync(peer, path, cancellationToken))
        {
            suspended.EnsureSuccessStatusCode();
        }

        // Act
        using var removed = await peer.SendAsync("owner", HttpMethod.Delete, path, null, cancellationToken);
        using var missing = await peer.GetAsync("owner", path, cancellationToken);
        var error = await BodyAsync(missing, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(
            "404",
            Assert
                .IsType<JsonNode>(error["status"], exactMatch: false)
                .GetValue<string>());

        Assert.False(error.ContainsKey("scimType"));
        Assert.Equal(
            "Resource not found.",
            Assert
                .IsType<JsonNode>(error["detail"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(0, await peer.StoredUsersAsync(cancellationToken));
    }

    private static Task<HttpResponseMessage> SuspendAsync(
        ScimRegionalPeer peer,
        string resource,
        CancellationToken cancellationToken
    )
    {
        var patch = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
            ["Operations"] = new JsonArray(
                new JsonObject
                {
                    ["op"] = "replace",
                    ["path"] = "active",
                    ["value"] = false,
                }),
        };

        return peer.SendAsync("owner", HttpMethod.Patch, resource, patch, cancellationToken);
    }
}
