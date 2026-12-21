using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string OriginalPrivateNote = "Fixture-Note";

    [Theory]
    [InlineData("add", "Fixture-Note")]
    [InlineData("add", "fixture-note")]
    [InlineData("replace", "fixture-note")]
    public async Task PatchBadge_PrivateNote_NeverDisclosesTheNote(
        string verb,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreateOriginalPrivateNoteBadgeAsync(cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            target,
            "cache",
            PrivateNotePatch(verb, value),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var updated = await ReadAsync(response, cancellationToken);
        AssertOriginalPrivateNoteHidden(updated.RootElement);
        using var read = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var result = await ReadAsync(read, cancellationToken);
        AssertOriginalPrivateNoteHidden(result.RootElement);
        Assert.Equal(response.Headers.ETag, read.Headers.ETag);
    }

    [Theory]
    [InlineData("add", "Fixture-Note", OriginalPrivateNote)]
    [InlineData("add", "fixture-note", OriginalPrivateNote)]
    [InlineData("replace", "fixture-note", "fixture-note")]
    public async Task PatchBadge_PrivateNote_StoresANewSpellingOnlyOnReplace(
        string verb,
        string value,
        string stored
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreateOriginalPrivateNoteBadgeAsync(cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            target,
            "cache",
            PrivateNotePatch(verb, value),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(stored, await ReadStoredPrivateNoteAsync(id, cancellationToken));
    }

    [Theory]
    [InlineData("Fixture-Note")]
    [InlineData("fixture-note")]
    public async Task PatchBadge_AddOfAnEquivalentPrivateNote_KeepsVersionRevisionAndJournal(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreateOriginalPrivateNoteBadgeAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        var (first, entries) = await ReadRevisionAndJournalAsync(id, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            target,
            "cache",
            PrivateNotePatch("add", value),
            cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        Assert.Equal(before.Headers.ETag, read.Headers.ETag);
        Assert.Equal((first, entries), await ReadRevisionAndJournalAsync(id, cancellationToken));
    }

    [Fact]
    public async Task PatchBadge_ReplaceOfThePrivateNoteSpelling_AdvancesVersionRevisionAndJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreateOriginalPrivateNoteBadgeAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        var (first, entries) = await ReadRevisionAndJournalAsync(id, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            target,
            "cache",
            PrivateNotePatch("replace", "fixture-note"),
            cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        Assert.NotEqual(before.Headers.ETag, read.Headers.ETag);
        var (final, finalEntries) = await ReadRevisionAndJournalAsync(id, cancellationToken);
        Assert.Equal(first.Revision + 1, final.Revision);
        Assert.Equal(entries + 1, finalEntries);
    }

    private static string PrivateNotePatch(
        string verb,
        string value
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"{{verb}}",
        "path":"privateNote","value":"{{value}}"}]}
        """;

    private static void AssertOriginalPrivateNoteHidden(
        JsonElement item
    )
    {
        Assert.False(item.TryGetProperty("privateNote", out _));
        Assert.DoesNotContain(OriginalPrivateNote, item.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    private async Task<(string Id, string Target)> CreateOriginalPrivateNoteBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            PrivateBadges,
            """{"schemas":["urn:example:badge"],"privateNote":"Fixture-Note"}""",
            "cache",
            cancellationToken);

        var target = PrivateBadges + "/" + id + "?attributes=id,meta.version,privateNote";
        using var baseline = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        using var body = await ReadAsync(baseline, cancellationToken);
        AssertOriginalPrivateNoteHidden(body.RootElement);

        return (id, target);
    }

    private async Task<string?> ReadStoredPrivateNoteAsync(
        string id,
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

        using var fields = JsonDocument.Parse(
            di
                .ServiceProvider
                .GetRequiredService<IScimCustomAttributeProtection>()
                .Unprotect(new ScimCustomAttributeBinding("a", "a", id, s_privateType.BaseSchema.Id), row.Envelope));

        return fields
            .RootElement
            .GetProperty("/privateNote")
            .GetString();
    }
}
