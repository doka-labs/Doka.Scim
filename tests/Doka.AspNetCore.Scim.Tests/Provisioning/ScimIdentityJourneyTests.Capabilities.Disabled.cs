using System.Globalization;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string FeaturesPrefix = "/features/";
    private const string ItemPlaceholder = "{item}";

    private const string CapabilityUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"capability"}""";

    private const string CapabilityPassword =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"capability","password":"synthetic"}""";

    private const string CapabilityPatch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"active","value":false}]}""";

    private const string CapabilityPatchPassword =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","value":"""
        + """{"password":"synthetic"}}]}""";

    private static readonly (string Method, string Target, string? Content, int Status, string Principal)[]
        s_disabledCapabilityRequests =
        [
            ("PATCH", ItemPlaceholder, CapabilityPatch, 501, "features"),
            ("POST", "Bulk", "{}", 501, "features"),
            ("GET", "Users?filter=userName%20pr", null, 501, "features"),
            ("GET", "Users?sortBy=userName", null, 501, "features"),
            ("GET", "Users?sortOrder=descending", null, 501, "features"),
            ("POST", "Users", CapabilityPassword, 501, "features"),
            ("PUT", ItemPlaceholder, CapabilityPassword, 501, "features"),
            ("PATCH", ItemPlaceholder, CapabilityPatchPassword, 501, "password-off"),
            ("GET", "Me", null, 501, "features"),
            ("GET", "Users?cursor=", null, 400, "features"),
            ("POST", "Bulk", "{}", 404, "no-discovery"),
            ("PATCH", ItemPlaceholder, CapabilityPatch, 404, "no-discovery"),
        ];

    public static TheoryData<string, string, string?, int, string> DisabledCapabilityRequests

        // WHY: The theory rows keep their explicit projection instead of a spread.
        // ReSharper disable once UseCollectionExpression
        => new(s_disabledCapabilityRequests);

    [Theory]
    [InlineData("patch")]
    [InlineData("bulk")]
    [InlineData("filter")]
    [InlineData("sort")]
    [InlineData("changePassword")]
    public async Task GetServiceProviderConfig_ScopedDiscovery_ReportsTheDisabledFeatureUnsupported(
        string feature
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var configuration = await SendAsync(
            HttpMethod.Get,
            FeaturesPrefix + "ServiceProviderConfig",
            "features",
            cancellationToken);

        // Assert
        using var document = await ReadAsync(configuration, cancellationToken);
        Assert.False(
            document
                .RootElement
                .GetProperty(feature)
                .GetProperty("supported")
                .GetBoolean());
    }

    [Fact]
    public async Task PostUser_RespondAsyncWithoutAsyncCapability_CreatesSynchronouslyWithoutPreferenceApplied()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(FeaturesPrefix + "Users", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "features");
        request.Headers.Add("Prefer", "respond-async");
        request.Content = new StringContent(CapabilityUser, Encoding.UTF8, "application/scim+json");

        // Act
        using var created = await Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False(created.Headers.Contains("Preference-Applied"));
    }

    [Theory]
    [MemberData(nameof(DisabledCapabilityRequests))]
    public async Task SendToFeatures_DisabledOrUndiscoveredCapability_RefusesWithScimErrorBeforeAnyEffect(
        string method,
        string target,
        string? content,
        int status,
        string principal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var item = await CreateCapabilityUserAsync(cancellationToken);
        var address = FeaturesPrefix
            + (target == ItemPlaceholder
                ? item
                : target);

        // Act
        using var response = await SendAsync(new HttpMethod(method), address, principal, content, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            status.ToString(CultureInfo.InvariantCulture),
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        await AssertOnlyTheCapabilityUserCommittedAsync(cancellationToken);
    }

    [Theory]
    [InlineData("Devices")]
    [InlineData("EndpointApps")]
    [InlineData("AsyncResults/absent")]
    [InlineData("Events/example/Push")]
    public async Task GetFeaturesEndpoint_UndiscoveredFeature_Returns404(
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var missing = await SendAsync(HttpMethod.Get, FeaturesPrefix + endpoint, "features", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private async Task<string> CreateCapabilityUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            FeaturesPrefix + "Users",
            "features",
            CapabilityUser,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var result = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            result
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        App.Services.GetRequiredService<SubjectBinding>()
            .Id = id;

        return "Users/" + id;
    }

    private async Task AssertOnlyTheCapabilityUserCommittedAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostContext>();
        Assert.Single(
            await db
                .Set<ScimUser>()
                .ToListAsync(cancellationToken));

        Assert.Single(
            await db
                .Set<ScimJournalEntry>()
                .ToListAsync(cancellationToken));

        Assert.Empty(
            await db
                .Set<ScimDeliveryMessage>()
                .ToListAsync(cancellationToken));
    }
}
