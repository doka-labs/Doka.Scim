namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly (string Target, bool HasPost)[] s_capabilityTargets =
    [
        ("/features/Users/unassigned", false),
        ("/lifecycle/Groups/unassigned", false),
        ("/custom/Assets/unassigned", false),
        ("/features/Me", true),
    ];

    private static readonly string[] s_capabilityActors = ["features", "password-off", "source-a"];

    private static readonly string[] s_searchTargets =
    [
        "/features/Users/.search",
        "/features/Users/.SEARCH",
        "/lifecycle/Groups/.search",
        "/custom/Assets/.search",
    ];

    private static readonly string[] s_searchRefusedMethods = ["GET", "PUT", "PATCH", "DELETE"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, bool, string> CapabilityItemCallers => new(
        s_capabilityTargets.SelectMany(item => s_capabilityActors.Select(actor => (item.Target, item.HasPost, actor))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> CapabilityItemActors => new(
        s_capabilityTargets.SelectMany(item => s_capabilityActors.Select(actor => (item.Target, actor))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> SearchRefusals => new(
        s_searchTargets.SelectMany(target => s_searchRefusedMethods.Select(method => (target, method))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> SearchTargets => new(s_searchTargets);

    [Theory]
    [MemberData(nameof(CapabilityItemCallers))]
    public async Task OptionsItem_CallerCapabilities_AllowsOnlyTheMethodsTheCallerMayUse(
        string target,
        bool hasPost,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var disabledAlias = actor != "source-a" && target.EndsWith("/Me", StringComparison.Ordinal);

        // Act
        using var options = await SendAsync(HttpMethod.Options, target, actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, options.StatusCode);
        Assert.Empty(await options.Content.ReadAsByteArrayAsync(cancellationToken));
        var allow = options.Content.Headers.Allow;
        Assert.Contains("OPTIONS", allow);
        Assert.Equal(!disabledAlias, allow.Contains("HEAD"));
        Assert.Equal(!disabledAlias, allow.Contains("PUT"));
        Assert.Equal(!disabledAlias, allow.Contains("DELETE"));
        Assert.Equal(!disabledAlias, allow.Contains("GET"));
        Assert.Equal(!disabledAlias && hasPost, allow.Contains("POST"));
        Assert.Equal(!disabledAlias && actor != "features", allow.Contains("PATCH"));
        Assert.Equal(allow.Contains("PATCH"), options.Headers.TryGetValues("Accept-Patch", out var mediaTypes));
        Assert.True(mediaTypes is null || string.Join(", ", mediaTypes) == "application/scim+json, application/json");
    }

    [Theory]
    [MemberData(nameof(CapabilityItemActors))]
    public async Task TraceItem_AnyCaller_Returns405WithTheSameAllowAsOptions(
        string target,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var options = await SendAsync(HttpMethod.Options, target, actor, cancellationToken);

        // Act
        using var wrong = await SendAsync(HttpMethod.Trace, target, actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrong.StatusCode);
        Assert.Equal(options.Content.Headers.Allow, wrong.Content.Headers.Allow);
    }

    [Theory]
    [MemberData(nameof(CapabilityItemActors))]
    public async Task TraceItem_AnyCaller_Returns405WithoutAcceptPatch(
        string target,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var wrong = await SendAsync(HttpMethod.Trace, target, actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrong.StatusCode);
        Assert.False(wrong.Headers.Contains("Accept-Patch"));
    }

    [Theory]
    [MemberData(nameof(SearchTargets))]
    public async Task OptionsSearch_UnderACollection_AllowsOnlyPostAndOptions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var options = await SendAsync(HttpMethod.Options, target, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, options.StatusCode);
        Assert.Equal(["POST", "OPTIONS"], options.Content.Headers.Allow);
    }

    [Theory]
    [MemberData(nameof(SearchRefusals))]
    public async Task SendSearch_MethodOtherThanPost_Returns405ScimErrorAllowingPostAndOptions(
        string target,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(new HttpMethod(method), target, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, refused.StatusCode);
        Assert.Equal(["POST", "OPTIONS"], refused.Content.Headers.Allow);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "405",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [MemberData(nameof(SearchTargets))]
    public async Task HeadSearch_UnderACollection_Returns405AllowingPostAndOptions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var head = await SendAsync(HttpMethod.Head, target, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, head.StatusCode);
        Assert.Equal(["POST", "OPTIONS"], head.Content.Headers.Allow);
    }
}
