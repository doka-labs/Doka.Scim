namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly string[] s_primaryLists = ["choices", "privateChoices"];
    private static readonly string[] s_primaryWrites = ["POST", "PUT", "PATCH"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> PrimaryLists => new(s_primaryLists);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> PrimaryListWrites => new(
        s_primaryLists.SelectMany(list => s_primaryWrites.Select(method => (list, method))));

    [Theory]
    [MemberData(nameof(PrimaryLists))]
    public async Task GetBadge_ProtectedPrimaryList_ReturnsTheValuesWithoutThePrimaryFlags(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePrimaryBadgeAsync(field, cancellationToken);

        // Act
        using var first = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var before = await ReadAsync(first, cancellationToken);
        Assert.Equal(
            "before",
            before
                .RootElement
                .GetProperty("label")
                .GetString());

        var choices = before.RootElement.GetProperty(field);
        Assert.Equal(
            ["entry-a", "entry-b"],
            choices
                .EnumerateArray()
                .Select(choice => choice
                    .GetProperty("value")
                    .GetString()));

        Assert.All(choices.EnumerateArray(), choice => Assert.False(choice.TryGetProperty("primary", out _)));
    }

    [Fact]
    public async Task GetBadge_PrivilegedReadOfAProtectedPrimary_ReturnsThePrimaryFlags()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePrimaryBadgeAsync("choices", cancellationToken);

        // Act
        using var privileged = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=choices.value,choices.primary",
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, privileged.StatusCode);
        using var privilegedDocument = await ReadAsync(privileged, cancellationToken);
        var storedChoices = privilegedDocument.RootElement.GetProperty("choices");
        Assert.True(
            storedChoices[0]
                .GetProperty("primary")
                .GetBoolean());

        Assert.False(
            storedChoices[1]
                .GetProperty("primary")
                .GetBoolean());
    }

    [Fact]
    public async Task GetBadge_PrivilegedReadOfANeverReturnedPrimary_ReturnsOnlyTheValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePrimaryBadgeAsync("privateChoices", cancellationToken);
        using var first = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        using var before = await ReadAsync(first, cancellationToken);

        // Act
        using var privileged = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=privateChoices.value,privateChoices.primary",
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, privileged.StatusCode);
        using var privilegedDocument = await ReadAsync(privileged, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                before.RootElement.GetProperty("privateChoices"),
                privilegedDocument.RootElement.GetProperty("privateChoices")));
    }

    [Fact]
    public async Task GetBadge_ExplicitRequestForANeverReturnedPrimaryOnly_OmitsTheList()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePrimaryBadgeAsync("privateChoices", cancellationToken);

        // Act
        using var primaryOnly = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=privateChoices.primary",
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, primaryOnly.StatusCode);
        using var explicitlyRequested = await ReadAsync(primaryOnly, cancellationToken);
        Assert.False(explicitlyRequested.RootElement.TryGetProperty("privateChoices", out _));
    }

    [Theory]
    [MemberData(nameof(PrimaryListWrites))]
    public async Task WriteBadge_TwoPrimaryValues_Returns400InvalidValue(
        string field,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePrimaryBadgeAsync(field, cancellationToken);

        // Act
        using var rejected = await SendTwoPrimaryWriteAsync(field, method, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: a write that would select two primary values must leave the badge, its version, the
    // number of stored resources and the journal unchanged.
    [Theory]
    [MemberData(nameof(PrimaryListWrites))]
    public async Task WriteBadge_TwoPrimaryValues_KeepsTheBadgeResourcesAndJournal(
        string field,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePrimaryBadgeAsync(field, cancellationToken);
        using var first = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        if (first.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value first.Headers.ETag is missing.");
        }

        using var before = await ReadAsync(first, cancellationToken);
        var (count, journal) = await CountResourcesAndJournalAsync(cancellationToken);

        // Act
        using var rejected = await SendTwoPrimaryWriteAsync(field, method, path, cancellationToken);

        // Assert
        using var get = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(first.Headers.ETag, get.Headers.ETag);
        using var after = await ReadAsync(get, cancellationToken);
        Assert.True(JsonElement.DeepEquals(before.RootElement, after.RootElement));
        Assert.Equal((count, journal), await CountResourcesAndJournalAsync(cancellationToken));
    }

    private async Task<string> CreatePrimaryBadgeAsync(
        string field,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            PrivateBadges,
            $$"""
            {"schemas":["urn:example:badge"],"label":"before","{{field}}":[{"value":"entry-a","primary":true},
            {"value":"entry-b","primary":false}]}
            """,
            "source-a",
            cancellationToken);

        return PrivateBadges + "/" + id;
    }

    private Task<HttpResponseMessage> SendTwoPrimaryWriteAsync(
        string field,
        string method,
        string path,
        CancellationToken cancellationToken
    ) => SendAsync(
        new HttpMethod(method),
        method == "POST"
            ? PrivateBadges
            : path,
        "source-a",
        method == "PATCH"
            ? $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"label",
            "value":"after"},
             {"op":"replace","path":"{{field}}[value sw \"entry-\"].primary","value":true}]}
            """
            : $$"""
            {"schemas":["urn:example:badge"],"label":"after","{{field}}":[{"value":"entry-a","primary":true},
            {"value":"entry-b","primary":true}]}
            """,
        cancellationToken);

    private async Task<(int Resources, int Journal)> CountResourcesAndJournalAsync(
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();

        return (await db
            .Set<ScimResourceRecord>()
            .CountAsync(cancellationToken), await db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken));
    }
}
