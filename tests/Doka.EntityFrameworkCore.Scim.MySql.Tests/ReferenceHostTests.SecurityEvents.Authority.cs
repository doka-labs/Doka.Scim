using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>The asynchronous authority of the reference host follows the configured client bindings.</summary>
public sealed partial class ReferenceHostTests
{
    [Fact]
    public async Task AsyncAuthority_ClientWithTheOperation_GrantsItsOwnInventory()
    {
        // Arrange
        using var material = new EventMaterial();
        await using var app = BuildAsyncHost(material);
        var authority = app.Services.GetRequiredService<IScimAsyncAuthority>();

        // Act
        var grant = await authority.ResolveAsync(
            ConfiguredCaller("writer"),
            "User",
            ScimHttpMethods.Post,
            null,
            false,
            TestCancellationToken);

        // Assert
        Assert.NotNull(grant);
        Assert.Equal(
            ("tenant-a", "directory", "writer", "User"),
            (grant.Scope.TenantId, grant.Scope.SourceId, grant.Scope.ActorId, grant.ResourceType.Name));
    }

    [Theory]
    [InlineData("reader", "POST")]
    [InlineData("writer", "PUT")]
    public async Task AsyncAuthority_ClientWithoutTheOperation_GrantsNothing(
        string subject,
        string method
    )
    {
        // Arrange
        using var material = new EventMaterial();
        await using var app = BuildAsyncHost(material);
        var authority = app.Services.GetRequiredService<IScimAsyncAuthority>();

        // Act
        var grant = await authority.ResolveAsync(
            ConfiguredCaller(subject),
            "User",
            method,
            null,
            false,
            TestCancellationToken);

        // Assert
        Assert.Null(grant);
    }

    [Fact]
    public async Task RestoreAsync_ConfiguredBinding_RestoresItsSubject()
    {
        // Arrange
        using var material = new EventMaterial();
        await using var app = BuildAsyncHost(material);
        var authority = app.Services.GetRequiredService<IScimAsyncAuthority>();

        // Act
        var restored = await authority.RestoreAsync(
            new ScimProvisioningScope("tenant-a", "directory", "writer"),
            TestCancellationToken);

        // Assert
        Assert.NotNull(restored);
        Assert.Equal(
            "writer",
            restored.FindFirst("sub")
                ?.Value);
    }

    [Fact]
    public async Task RestoreAsync_BindingOfAnotherInventory_RestoresNobody()
    {
        // Arrange
        using var material = new EventMaterial();
        await using var app = BuildAsyncHost(material);
        var authority = app.Services.GetRequiredService<IScimAsyncAuthority>();

        // Act
        var restored = await authority.RestoreAsync(
            new ScimProvisioningScope("tenant-b", "directory", "writer"),
            TestCancellationToken);

        // Assert
        Assert.Null(restored);
    }

    /// <summary>Builds a host with asynchronous requests and the clients writer and reader of tenant-a.</summary>
    private static WebApplication BuildAsyncHost(
        EventMaterial material
    )
    {
        var settings = BaseSettings(Issuer);
        settings["ConnectionStrings:Scim"] = "Server=127.0.0.1;Port=1;Database=unused";
        ConfigureClient(settings, 0, "writer", "tenant-a", true);
        ConfigureClient(settings, 1, "reader", "tenant-a", false);
        foreach (var (key, value) in material.Async())
        {
            settings[key] = value;
        }

        return BuildWith(settings);
    }

    private static ClaimsPrincipal ConfiguredCaller(
        string subject
    ) => new(new ClaimsIdentity([new Claim("sub", subject, ClaimValueTypes.String, Issuer)], "host"));
}
