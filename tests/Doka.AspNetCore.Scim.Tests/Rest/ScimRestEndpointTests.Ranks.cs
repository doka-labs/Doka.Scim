using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

/// <summary>
/// A REST channel of a lower rank cannot change a field whose value the SCIM channel of a higher rank wrote; REST
/// answers the refusal with 409 while SCIM keeps 403 (D-055).
/// </summary>
public sealed partial class ScimRestEndpointTests
{
    private const string LowerScimChannel = "scim-low";

    [Fact]
    public async Task Patch_FieldOfAHigherRankChannel_Returns409AndKeepsTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = RankedPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"display":"Changed"}""");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Patch_FieldOfAHigherRankChannelOverScim_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = RankedPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        policy.ChannelOf = _ => LowerScimChannel;

        // Act
        var (status, _) = await host.Scim.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"replace","path":"displayName","value":"Changed"}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    /// <summary>
    /// The SCIM channel of the tenant writes at rank 1; the REST channel and a second SCIM channel write at rank 0.
    /// </summary>
    private static ScimProviderTestPolicy RankedPolicy() => new()
    {
        ChannelGrant = type => Ranked(type, 1),
        ExtraChannels = catalog =>
        [
            Lower(ScimRestTestHost.RestChannel, ScimChannelKind.Rest, catalog),
            Lower(LowerScimChannel, ScimChannelKind.Scim, catalog),
        ],
    };

    private static ScimChannel Lower(
        string id,
        ScimChannelKind kind,
        ScimResourceCatalog catalog
    ) => new(
        id,
        kind,
        ScimTestChannels.All,
        [],
        catalog
            .ResourceTypes
            .Select(type => Ranked(type, 0))
            .ToList())
    {
        TenantId = ScimProviderTestPolicy.TenantId,
    };

    private static ScimChannelResourceGrant Ranked(
        ScimResourceTypeDefinition type,
        int rank
    )
    {
        var full = ScimTestChannels.Full(type);

        return new ScimChannelResourceGrant(
            type.Name,
            full.Read,
            full.Write,
            full.Write.ToDictionary(path => path, _ => rank, StringComparer.Ordinal));
    }
}
