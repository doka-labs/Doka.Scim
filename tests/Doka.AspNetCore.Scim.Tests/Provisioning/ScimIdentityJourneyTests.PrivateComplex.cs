using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PrivateBadges = "/cache-proof/Badges";
    private const string PrivateBadgeActor = "cache";

    [Fact]
    public async Task PutBadge_ChangedImmutablePrivateChild_Returns400Mutability()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreateStampedContactBadgeAsync(cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Put,
            target,
            PrivateBadgeActor,
            StampedContactInput("uncommitted", "different"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: the refused replacement must leave the version, the journal and the protected contact
    // exactly as they were.
    [Fact]
    public async Task PutBadge_ChangedImmutablePrivateChild_KeepsVersionJournalAndStoredContact()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreateStampedContactBadgeAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, before.StatusCode);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        var count = await CountResourceJournalAsync(id, cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Put,
            target,
            PrivateBadgeActor,
            StampedContactInput("uncommitted", "different"),
            cancellationToken);

        // Assert
        using var unchanged = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        Assert.Equal(before.Headers.ETag, unchanged.Headers.ETag);
        Assert.Equal(count, await CountResourceJournalAsync(id, cancellationToken));
        await AssertStampedContactAsync(id, "first", cancellationToken);
    }

    [Theory]
    [InlineData("second", "fixed")]
    [InlineData("third", null)]
    public async Task PutBadge_SameOrOmittedImmutablePrivateChild_ReplacesTheNoteAndKeepsTheStamp(
        string note,
        string? stamp
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreateStampedContactBadgeAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        var count = await CountResourceJournalAsync(id, cancellationToken);

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Put,
            target,
            PrivateBadgeActor,
            StampedContactInput(note, stamp),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var read = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.NotEqual(before.Headers.ETag, read.Headers.ETag);
        using var document = await ReadAsync(read, cancellationToken);
        Assert.False(document.RootElement.TryGetProperty("privateContact", out _));
        await AssertStampedContactAsync(id, note, cancellationToken);
        Assert.Equal(count + 1, await CountResourceJournalAsync(id, cancellationToken));
    }

    [Theory]
    [InlineData("add", "privateContact")]
    [InlineData("replace", "privateContact")]
    [InlineData("remove", "privateContact")]
    [InlineData("add", "privateContact.note")]
    [InlineData("replace", "privateContact.note")]
    [InlineData("remove", "privateContact.note")]
    public async Task PatchBadge_PrivateContactParentOrChild_CommitsWithoutDisclosingPrivateValues(
        string verb,
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreatePrivateContactBadgeAsync(verb, cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        var count = await CountResourceJournalAsync(id, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            target,
            PrivateBadgeActor,
            PrivateContactPatch(verb, field),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadAsync(response, cancellationToken);
        AssertPrivateContactHidden(body.RootElement);
        using var read = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var document = await ReadAsync(read, cancellationToken);
        AssertPrivateContactHidden(document.RootElement);
        Assert.NotEqual(before.Headers.ETag, read.Headers.ETag);
        Assert.Equal(
            "after",
            document
                .RootElement
                .GetProperty("label")
                .GetString());

        Assert.Equal(count + 1, await CountResourceJournalAsync(id, cancellationToken));
    }

    [Theory]
    [InlineData("add", "privateContact", "fixture-required", "fixture-updated")]
    [InlineData("replace", "privateContact", "fixture-required", "fixture-updated")]
    [InlineData("remove", "privateContact", null, null)]
    [InlineData("add", "privateContact.note", "fixture-required", "fixture-updated")]
    [InlineData("replace", "privateContact.note", "fixture-required", "fixture-updated")]
    [InlineData("remove", "privateContact.note", "fixture-required", null)]
    public async Task PatchBadge_PrivateContactParentOrChild_AppliesTheChangeToTheStoredObject(
        string verb,
        string field,
        string? code,
        string? storedNote
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreatePrivateContactBadgeAsync(verb, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            target,
            PrivateBadgeActor,
            PrivateContactPatch(verb, field),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var contact = await ReadStoredPrivateContactAsync(id, cancellationToken);
        Assert.Equal(
            code,
            contact
                ?.GetProperty("code")
                .GetString());

        Assert.Equal(
            storedNote,
            contact?.TryGetProperty("note", out var stored) == true
                ? stored.GetString()
                : null);
    }

    // WHY: Rollback contract: removing the required private child must fail as a whole, so the preceding label change
    // is not committed and the version, the representation, the journal and the protected contact stay unchanged.
    [Fact]
    public async Task PatchBadge_RemoveRequiredPrivateChild_Returns400MutabilityWithoutChanges()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreatePrivateContactBadgeAsync("remove", cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        using var original = await ReadAsync(before, cancellationToken);
        AssertPrivateContactHidden(original.RootElement);
        var count = await CountResourceJournalAsync(id, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            target,
            PrivateBadgeActor,
            PrivateContactPatch("remove", "privateContact.code"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadAsync(response, cancellationToken);
        AssertPrivateContactHidden(body.RootElement);
        Assert.Equal(
            "mutability",
            body
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var read = await SendAsync(HttpMethod.Get, target, PrivateBadgeActor, cancellationToken);
        using var document = await ReadAsync(read, cancellationToken);
        AssertPrivateContactHidden(document.RootElement);
        Assert.Equal(before.Headers.ETag, read.Headers.ETag);
        Assert.True(JsonElement.DeepEquals(original.RootElement, document.RootElement));
        Assert.Equal(count, await CountResourceJournalAsync(id, cancellationToken));
        var contact = await ReadStoredPrivateContactAsync(id, cancellationToken);
        Assert.Equal(
            "fixture-required",
            contact
                ?.GetProperty("code")
                .GetString());

        Assert.Equal(
            "fixture-original",
            contact
                ?.GetProperty("note")
                .GetString());
    }

    private static string StampedContactInput(
        string note,
        string? stamp
    )
    {
        var contact = new Dictionary<string, string>
        {
            ["code"] = "fixture-required",
            ["note"] = note,
        };

        if (stamp is not null)
        {
            contact["stamp"] = stamp;
        }

        return JsonSerializer.Serialize(
            new
            {
                schemas = new[] { s_privateType.BaseSchema.Id },
                privateContact = contact,
            });
    }

    private async Task<(string Id, string Target)> CreateStampedContactBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            PrivateBadges,
            StampedContactInput("first", "fixed"),
            PrivateBadgeActor,
            cancellationToken);

        return (id, PrivateBadges + "/" + id + "?attributes=id,meta.version,privateContact.stamp,privateContact.note");
    }

    private async Task<(string Id, string Target)> CreatePrivateContactBadgeAsync(
        string verb,
        CancellationToken cancellationToken
    )
    {
        var initialContact = new Dictionary<string, string> { ["code"] = "fixture-required" };
        if (verb != "add")
        {
            initialContact["note"] = "fixture-original";
        }

        var input = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { s_privateType.BaseSchema.Id },
                label = "before",
                privateContact = initialContact,
            });

        var (id, _) = await CreateResourceAsync(PrivateBadges, input, PrivateBadgeActor, cancellationToken);

        return (id, PrivateBadges + "/" + id + "?attributes=id,label,privateContact.code,privateContact.note");
    }

    private static string PrivateContactPatch(
        string verb,
        string field
    )
    {
        var edit = new Dictionary<string, object>
        {
            ["op"] = verb,
            ["path"] = field,
        };

        if (verb != "remove")
        {
            edit["value"] = field == "privateContact"
                ? new { note = "fixture-updated" }
                : "fixture-updated";
        }

        return JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new object[]
                {
                    new
                    {
                        op = "replace",
                        path = "label",
                        value = "after",
                    },
                    edit,
                },
            });
    }

    private static void AssertPrivateContactHidden(
        JsonElement item
    )
    {
        Assert.False(item.TryGetProperty("privateContact", out _));
        Assert.DoesNotContain("fixture-", item.GetRawText(), StringComparison.Ordinal);
    }

    private async Task<int> CountResourceJournalAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();

        return await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .CountAsync(record => record.ResourceId == id, cancellationToken);
    }

    private async Task<JsonElement?> ReadStoredPrivateContactAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var row = await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        using var stored = JsonDocument.Parse(
            lifetime
                .ServiceProvider
                .GetRequiredService<IScimCustomAttributeProtection>()
                .Unprotect(new ScimCustomAttributeBinding("a", "a", id, s_privateType.BaseSchema.Id), row.Envelope));

        return stored.RootElement.TryGetProperty("/privateContact", out var contact)
            ? contact.Clone()
            : null;
    }

    private async Task AssertStampedContactAsync(
        string id,
        string note,
        CancellationToken cancellationToken
    )
    {
        var contact = await ReadStoredPrivateContactAsync(id, cancellationToken);
        Assert.NotNull(contact);
        Assert.Equal(
            "fixed",
            contact
                .Value
                .GetProperty("stamp")
                .GetString());

        Assert.Equal(
            note,
            contact
                .Value
                .GetProperty("note")
                .GetString());
    }
}
