using System.Net.Http.Headers;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    [Theory]
    [InlineData("migrated", "audience")]
    [InlineData("migrated", "issuer")]
    [InlineData("current", "audience")]
    [InlineData("current", "issuer")]
    public async Task GetUser_TokenForAnotherAudienceOrIssuer_Returns401(
        string store,
        string mismatch
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();
        var signed = mismatch == "audience"
            ? new ReferenceHost.SignedRequest { TokenAudience = "another-api" }
            : new ReferenceHost.SignedRequest { TokenIssuer = "https://other.example" };

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            users.Resource,
            "writer",
            signed,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated", -2)]
    [InlineData("migrated", 2)]
    [InlineData("current", -2)]
    [InlineData("current", 2)]
    public async Task GetUser_TokenOutsideItsLifetime_Returns401WithoutETag(
        string store,
        int hours
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // WHY: The bearer handler judges token lifetimes against the system clock, so the window is placed around now.
        var signed = new ReferenceHost.SignedRequest { ValidFrom = DateTime.UtcNow.AddHours(hours) };

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            users.Resource,
            "writer",
            signed,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.ETag);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_TokenWithoutExpiry_Returns401WithoutETag(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();
        var signer = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };

        // WHY: The bearer handler judges token lifetimes against the system clock, so the token starts now.
        var withoutExpiry = signer.CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = Audience,
                NotBefore = DateTime.UtcNow.AddMinutes(-1),
                IssuedAt = DateTime.UtcNow,
                Claims = new Dictionary<string, object> { ["sub"] = "writer" },
                SigningCredentials = new SigningCredentials(host.Key, SecurityAlgorithms.EcdsaSha256),
            });

        if (signer
            .ReadJsonWebToken(withoutExpiry)
            .TryGetPayloadValue<long>("exp", out _))
        {
            throw new InvalidOperationException("The token handler added an expiry.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(users.Resource, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", withoutExpiry);

        // Act
        using var response = await host.Client.SendAsync(request, TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.ETag);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_ReaderAskingForTheDisplayName_ReturnsOnlyTheUserName(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            users.Resource + "?attributes=userName,displayName",
            "reader",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var projection = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.False(projection.RootElement.TryGetProperty("displayName", out _));
        Assert.Equal(
            "alice",
            projection
                .RootElement
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData("migrated", "foreign", "?tenant=tenant-a")]
    [InlineData("migrated", "importer", "?source=directory&probe=" + ReferenceLogProbe.Marker)]
    [InlineData("current", "foreign", "?tenant=tenant-a")]
    [InlineData("current", "importer", "?source=directory&probe=" + ReferenceLogProbe.Marker)]
    public async Task GetUser_ClientOfAnotherInventorySelectingTheOwnersInventory_Returns404(
        string store,
        string subject,
        string selectors
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            users.Resource + selectors,
            subject,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
