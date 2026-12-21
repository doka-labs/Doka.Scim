namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const string ScopePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"displayName","value":"Authorized update"}]}
        """;

    public static TheoryData<string, string?> RefusedScopeClaims
    {
        get
        {
            var data = new TheoryData<string, string?>();
            foreach (var store in new[] { "migrated", "current" })
            {
                foreach (var claim in new[]
                    {
                        null,
                        "scim.read",
                        "scim.write.extra",
                        "SCIM.WRITE",
                        "scim.write  other",
                    })
                {
                    data.Add(store, claim);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RefusedScopeClaims))]
    public async Task PatchUser_ScopedWriterWithoutTheExactWriteScope_Returns404(
        string store,
        string? scopeClaim
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            users.Resource,
            "scoped-writer",
            new ReferenceHost.SignedRequest
            {
                Json = ScopePatch,
                ScopeClaim = scopeClaim,
            },
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated", "scim.read", false)]
    [InlineData("migrated", "scim.write", true)]
    [InlineData("current", "scim.read", false)]
    [InlineData("current", "scim.write", true)]
    public async Task GetServiceProviderConfig_ScopedWriter_AdvertisesPasswordChangeOnlyWithTheWriteScope(
        string store,
        string scopeClaim,
        bool supported
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "ServiceProviderConfig",
            "scoped-writer",
            new ReferenceHost.SignedRequest { ScopeClaim = scopeClaim },
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            supported,
            document
                .RootElement
                .GetProperty("changePassword")
                .GetProperty("supported")
                .GetBoolean());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_ScopedWriterWithTheReadScope_ReadsTheUser(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            users.Resource,
            "scoped-writer",
            new ReferenceHost.SignedRequest { ScopeClaim = "scim.read" },
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            "Private",
            document
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PatchUser_ScopedWriterWithReadAndWriteScopes_UpdatesTheUser(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            users.Resource,
            "scoped-writer",
            new ReferenceHost.SignedRequest
            {
                Json = ScopePatch,
                ScopeClaim = "scim.read scim.write",
            },
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            "Authorized update",
            document
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }
}
