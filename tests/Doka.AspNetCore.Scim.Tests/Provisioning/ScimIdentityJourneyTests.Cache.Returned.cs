using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string BadgeCollection = "/cache-proof/Badges";

    private const string PrivateNoteSelection = "?attributes=id,privateNote";

    [Theory]
    [InlineData("", "single", true, false)]
    [InlineData("", "index", true, false)]
    [InlineData("", "cursor", true, false)]
    [InlineData("attributes=issuer,privateNote", "single", false, true)]
    [InlineData("attributes=issuer,privateNote", "index", false, true)]
    [InlineData("attributes=issuer,privateNote", "cursor", false, true)]
    [InlineData("excludedAttributes=id,label", "single", false, false)]
    [InlineData("excludedAttributes=id,label", "index", false, false)]
    [InlineData("excludedAttributes=id,label", "cursor", false, false)]
    public async Task GetBadge_ProjectionOnSingleOrCollectionRead_AppliesAllFourReturnedRules(
        string projection,
        string read,
        bool label,
        bool issuer
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateBadgeAsync(
            "cache",
            """{"schemas":["urn:example:badge"],"label":"staff","issuer":"office","privateNote":"hidden-note"}""",
            cancellationToken);

        var single = read == "single";
        var suffix = read switch
        {
            "single" => "/" + id,
            "index" => "?startIndex=1",
            _ => "?cursor=",
        };

        var selection = projection.Length == 0
            ? ""
            : (single
                ? "?"
                : "&")
            + projection;

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            BadgeCollection + suffix + selection,
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadAsync(response, cancellationToken);
        var item = single
            ? body.RootElement
            : Assert.Single(
                body
                    .RootElement
                    .GetProperty("Resources")
                    .EnumerateArray());

        Assert.Equal(
            id,
            item
                .GetProperty("id")
                .GetString());

        Assert.Equal(label, item.TryGetProperty("label", out var returnedLabel));
        Assert.True(!label || returnedLabel.GetString() == "staff");
        Assert.Equal(issuer, item.TryGetProperty("issuer", out var returnedIssuer));
        Assert.True(!issuer || returnedIssuer.GetString() == "office");
        Assert.False(item.TryGetProperty("privateNote", out _));
    }

    [Fact]
    public async Task PostBadge_SelectingANeverReturnedField_OmitsTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string first = """{"schemas":["urn:example:badge"],"privateNote":"fixture-note-first"}""";

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            BadgeCollection + PrivateNoteSelection,
            "cache",
            first,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);
        AssertPrivateNoteHidden(receipt.RootElement);
    }

    [Fact]
    public async Task PutBadge_SelectingANeverReturnedField_OmitsTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreatePrivateNoteBadgeAsync(cancellationToken);

        // Act
        using var put = await SendAsync(
            HttpMethod.Put,
            target,
            "cache",
            """{"schemas":["urn:example:badge"],"privateNote":"fixture-note-second"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        using var replacement = await ReadAsync(put, cancellationToken);
        AssertPrivateNoteHidden(replacement.RootElement);
    }

    [Fact]
    public async Task PatchBadge_SelectingANeverReturnedField_OmitsTheValueAndStoresItProtected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreatePrivateNoteBadgeAsync(cancellationToken);

        // Act
        using var patch = await PatchPrivateNoteAsync(target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        using var change = await ReadAsync(patch, cancellationToken);
        AssertPrivateNoteHidden(change.RootElement);
        await AssertStoredPrivateNoteAsync(id, "fixture-note-last", cancellationToken);
    }

    [Fact]
    public async Task GetBadge_SelectingANeverReturnedField_OmitsTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreatePrivateNoteBadgeAsync(cancellationToken);

        // Act
        using var get = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        AssertPrivateNoteHidden(stored.RootElement);
    }

    [Fact]
    public async Task SearchBadges_SelectingANeverReturnedField_OmitsTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreatePrivateNoteBadgeAsync(cancellationToken);

        // Act
        using var search = await SendAsync(
            HttpMethod.Get,
            BadgeCollection + PrivateNoteSelection + "&startIndex=1",
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var page = await ReadAsync(search, cancellationToken);
        var hit = Assert.Single(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            id,
            hit
                .GetProperty("id")
                .GetString());

        AssertPrivateNoteHidden(hit);
    }

    [Theory]
    [InlineData("fixture-note-last")]
    [InlineData("fixture-note-absent")]
    public async Task PostSearch_FilterOnANeverReturnedField_Returns403WithoutCountOrValue(
        string candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreatePrivateNoteBadgeAsync(cancellationToken);
        using var patch = await PatchPrivateNoteAsync(target, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, patch.StatusCode);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],
            "filter":"privateNote eq \"{{candidate}}\"","startIndex":1,"count":0}
            """;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            BadgeCollection + "/.search",
            "cache",
            body,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.False(error.RootElement.TryGetProperty("totalResults", out _));
        AssertPrivateNoteHidden(error.RootElement);
    }

    private async Task<string> CreateBadgeAsync(
        string actor,
        string payload,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, BadgeCollection, actor, payload, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private async Task<(string Id, string Target)> CreatePrivateNoteBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        var id = await CreateBadgeAsync(
            "cache",
            """{"schemas":["urn:example:badge"],"privateNote":"fixture-note-first"}""",
            cancellationToken);

        return (id, BadgeCollection + "/" + id + PrivateNoteSelection);
    }

    private Task<HttpResponseMessage> PatchPrivateNoteAsync(
        string target,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        target,
        "cache",
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"privateNote",
        "value":"fixture-note-last"}]}
        """,
        cancellationToken);

    private async Task AssertStoredPrivateNoteAsync(
        string id,
        string expected,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var row = await di
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var protection = di.ServiceProvider.GetRequiredService<IScimCustomAttributeProtection>();
        using var fields = JsonDocument.Parse(
            protection.Unprotect(
                new ScimCustomAttributeBinding("a", "a", id, s_privateType.BaseSchema.Id),
                row.Envelope));

        Assert.Equal(
            expected,
            fields
                .RootElement
                .GetProperty("/privateNote")
                .GetString());
    }

    private static void AssertPrivateNoteHidden(
        JsonElement resource
    )
    {
        Assert.False(resource.TryGetProperty("privateNote", out _));
        Assert.DoesNotContain("fixture-note-", resource.GetRawText(), StringComparison.Ordinal);
    }
}
