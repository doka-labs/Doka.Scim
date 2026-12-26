using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>Resources belong to the tenant and source, not to the credential or registration of a client.</summary>
public sealed class ScimConnectionChangeTests
{
    private const string FindByClientKey = "/Users?filter=externalId%20eq%20%22P-1%22";

    [Fact]
    public async Task GetUsers_ClientWithARotatedCredential_FindsTheResourceUnderTheSameId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = new Registration();
        await using var host = await ScimProviderTestHost.StartAsync(Policy(client), cancellationToken);
        var created = await host.CreateUserAsync("alice", cancellationToken, ""","externalId":"P-1" """);
        client.Id = "client-rotated";

        // Act
        var found = await host.ReadAsync(HttpMethod.Get, FindByClientKey, HttpStatusCode.OK, cancellationToken);

        // Assert
        var user = Assert.Single(
            found
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(IdOf(created), IdOf(user));
    }

    [Fact]
    public async Task PatchUser_ClientWithARotatedCredential_ContinuesTheHistoryAndKeepsThePendingMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = new Registration();
        await using var host = await ScimProviderTestHost.StartAsync(Policy(client), cancellationToken);
        var created = await host.CreateUserAsync("alice", cancellationToken);
        var id = IdOf(created);
        client.Id = "client-rotated";

        // Act
        await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"displayName","value":"Alice"}]}
            """);

        // Assert
        Assert.Equal(2, await host.CountAsync<ScimJournalEntry>(entry => entry.ResourceId == id, cancellationToken));

        Assert.Equal(
            2,
            await host.CountAsync<ScimDeliveryMessage>(
                message => EF.Property<ScimDeliveryState>(message, "State") == ScimDeliveryState.Pending,
                cancellationToken));
    }

    [Fact]
    public async Task DeleteUser_ClientRegistrationRemoved_IsRefusedAndChangesNoStoredRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = new Registration();
        await using var host = await ScimProviderTestHost.StartAsync(Policy(client), cancellationToken);
        var created = await host.CreateUserAsync("alice", cancellationToken);
        client.Registered = false;

        // Act
        var (status, _) = await host.AnswerAsync(HttpMethod.Delete, "/Users/" + IdOf(created), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(1, await host.CountAsync<ScimResourceRecord>(cancellationToken));
        Assert.Equal(1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(1, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Fact]
    public async Task GetUser_ClientRegisteredAgainAfterItsRemoval_ReturnsTheUnchangedResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = new Registration();
        await using var host = await ScimProviderTestHost.StartAsync(Policy(client), cancellationToken);
        var created = await host.CreateUserAsync("alice", cancellationToken);
        var path = "/Users/" + IdOf(created);
        client.Registered = false;
        await host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.Forbidden, cancellationToken);
        client.Registered = true;
        client.Id = "client-new";

        // Act
        var user = await host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(created.GetRawText(), user.GetRawText());
    }

    private static string IdOf(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("id")
            .GetString());

    private static ScimProviderTestPolicy Policy(
        Registration client
    ) => new()
    {
        Connection = _ => (ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId, client.Id),
        ChannelOf = _ => client.Registered
            ? ScimProviderTestPolicy.TenantId
            : null,
        DeliveryProfile = new ScimDeliveryProfile(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "downstream",
            "identity",
            1,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "userName", null), new ScimFilterPath(null, "displayName", null)]),
    };

    private sealed class Registration
    {
        internal string Id { get; set; } = "client";
        internal bool Registered { get; set; } = true;
    }
}
