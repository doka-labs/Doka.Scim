namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string ContactSchema = "urn:example:params:scim:schemas:extension:contact:2.0:User";

    private const string ContactUsers = "/contact/Users";
    private const string ContactActor = "source-a";

    private static readonly ScimResourceTypeDefinition s_contactUser = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    ContactSchema,
                    "Contact",
                    [Channels("channels", ScimMutability.Immutable), Channels("choices", ScimMutability.ReadWrite)]),
                false),
        ]);

    private static ScimAttributeDefinition Channels(
        string name,
        ScimMutability primaryMutability
    ) => new(
        name,
        ScimAttributeType.Complex,
        multiValued: true,
        subAttributes:
        [
            new ScimAttributeDefinition("value", ScimAttributeType.Text),
            new ScimAttributeDefinition("primary", ScimAttributeType.Boolean, mutability: primaryMutability),
        ]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceChannels_ImmutablePrimaryMovedToAnotherValue_Returns400Mutability(
        bool usePut
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateChannelUserAsync(cancellationToken);

        // Act
        using var rejected = await ReplaceChannelsAsync(
            path,
            usePut,
            """[{"value":"east","primary":true},""" + """{"value":"west"}]""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: the refused move of the immutable primary must leave the stored user and its version
    // exactly as they were.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceChannels_ImmutablePrimaryMovedToAnotherValue_KeepsTheStoredUser(
        bool usePut
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateChannelUserAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, ContactActor, cancellationToken);
        using var old = await ReadAsync(before, cancellationToken);

        // Act
        using var rejected = await ReplaceChannelsAsync(
            path,
            usePut,
            """[{"value":"east","primary":true},""" + """{"value":"west"}]""",
            cancellationToken);

        // Assert
        using var after = await SendAsync(HttpMethod.Get, path, ContactActor, cancellationToken);
        using var persisted = await ReadAsync(after, cancellationToken);
        Assert.True(JsonElement.DeepEquals(old.RootElement, persisted.RootElement));
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceChannels_ReorderedWithoutAPrimary_KeepsThePrimaryOnItsValue(
        bool usePut
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateChannelUserAsync(cancellationToken);

        // Act
        using var accepted = await ReplaceChannelsAsync(
            path,
            usePut,
            """[{"value":"east"},""" + """{"value":"west"}]""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var read = await SendAsync(HttpMethod.Get, path, ContactActor, cancellationToken);
        using var updated = await ReadAsync(read, cancellationToken);
        var entries = updated
            .RootElement
            .GetProperty(ContactSchema)
            .GetProperty("channels");

        Assert.Equal(
            "east",
            entries[0]
                .GetProperty("value")
                .GetString());

        Assert.False(
            entries[0]
                .TryGetProperty("primary", out _));

        Assert.Equal(
            "west",
            entries[1]
                .GetProperty("value")
                .GetString());

        Assert.True(
            entries[1]
                .GetProperty("primary")
                .GetBoolean());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchUser_NewPrimaryInAnImmutablePrimaryList_Returns400Mutability(
        bool append
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path) = await CreatePrimaryListUserAsync("channels", cancellationToken);

        // Act
        using var patch = await PatchNewPrimaryAsync(path, "channels", append, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, patch.StatusCode);
        using var error = await ReadAsync(patch, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: the refused primary change must not commit the preceding displayName change, so the
    // version, the stored representation, the revision and the journal stay as they were.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchUser_NewPrimaryInAnImmutablePrimaryList_KeepsVersionRevisionAndJournal(
        bool append
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path) = await CreatePrimaryListUserAsync("channels", cancellationToken);
        using var baseline = await SendAsync(HttpMethod.Get, path, ContactActor, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, baseline.StatusCode);
        if (baseline.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value baseline.Headers.ETag is missing.");
        }

        using var before = await ReadAsync(baseline, cancellationToken);
        var (version, entries) = await ReadRevisionAndJournalAsync(id, cancellationToken);

        // Act
        using var patch = await PatchNewPrimaryAsync(path, "channels", append, cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, path, ContactActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.Equal(baseline.Headers.ETag, read.Headers.ETag);
        Assert.True(JsonElement.DeepEquals(before.RootElement, stored.RootElement));
        Assert.Equal((version, entries), await ReadRevisionAndJournalAsync(id, cancellationToken));
    }

    [Theory]
    [InlineData(false, 2, "b")]
    [InlineData(true, 3, "c")]
    public async Task PatchUser_NewPrimaryInAWritablePrimaryList_DemotesThePriorPrimary(
        bool append,
        int count,
        string primary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path) = await CreatePrimaryListUserAsync("choices", cancellationToken);
        using var baseline = await SendAsync(HttpMethod.Get, path, ContactActor, cancellationToken);
        if (baseline.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value baseline.Headers.ETag is missing.");
        }

        var (version, entries) = await ReadRevisionAndJournalAsync(id, cancellationToken);

        // Act
        using var patch = await PatchNewPrimaryAsync(path, "choices", append, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        using var read = await SendAsync(HttpMethod.Get, path, ContactActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.NotEqual(baseline.Headers.ETag, read.Headers.ETag);
        var (current, currentEntries) = await ReadRevisionAndJournalAsync(id, cancellationToken);
        Assert.Equal(version.Revision + 1, current.Revision);
        Assert.Equal(entries + 1, currentEntries);
        Assert.Equal(
            "after",
            stored
                .RootElement
                .GetProperty("displayName")
                .GetString());

        var channels = stored
            .RootElement
            .GetProperty(ContactSchema)
            .GetProperty("choices")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(count, channels.Length);
        Assert.False(
            channels[0]
                .GetProperty("primary")
                .GetBoolean());

        Assert.Equal(
            primary,
            Assert
                .Single(channels, channel => channel.TryGetProperty("primary", out var flag) && flag.GetBoolean())
                .GetProperty("value")
                .GetString());
    }

    private static string ChannelUser(
        string channels
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{ContactSchema}}}"],"userName":"test",
         "{{{ContactSchema}}}":{"channels":{{{channels}}}}}
        """;

    private async Task<string> CreateChannelUserAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            ContactUsers,
            ChannelUser("""[{"value":"west","primary":true},{"value":"east"}]"""),
            ContactActor,
            cancellationToken);

        return ContactUsers + "/" + id;
    }

    private Task<HttpResponseMessage> ReplaceChannelsAsync(
        string path,
        bool usePut,
        string list,
        CancellationToken cancellationToken
    ) => usePut
        ? SendAsync(HttpMethod.Put, path, ContactActor, ChannelUser(list), cancellationToken)
        : SendAsync(
            HttpMethod.Patch,
            path,
            ContactActor,
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"{{{ContactSchema}}}:channels","value":{{{list}}}}]}
            """,
            cancellationToken);

    private async Task<(string Id, string Path)> CreatePrimaryListUserAsync(
        string field,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            ContactUsers,
            $$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{ContactSchema}}}"],"userName":"test",
             "displayName":"before","{{{ContactSchema}}}":{"{{{field}}}":[{"value":"a","primary":true},{"value":"b"}]}}
            """,
            ContactActor,
            cancellationToken);

        return (id, ContactUsers + "/" + id);
    }

    private Task<HttpResponseMessage> PatchNewPrimaryAsync(
        string path,
        string field,
        bool append,
        CancellationToken cancellationToken
    )
    {
        var target = ContactSchema + ":" + field;
        var operation = append
            ? $$"""{"op":"add","path":"{{target}}","value":[{"value":"c","primary":true}]}"""
            : $$"""{"op":"replace","path":"{{target}}[value eq \"b\"].primary","value":true}""";

        return SendAsync(
            HttpMethod.Patch,
            path,
            ContactActor,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
              {"op":"replace","path":"displayName","value":"after"},{{operation}}]}
            """,
            cancellationToken);
    }

    private async Task<(ResourceVersion Version, int Entries)> ReadRevisionAndJournalAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        var version = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.Id == id)
            .Select(row => new ResourceVersion(row.Revision, row.ModifiedUtcTicks))
            .SingleAsync(cancellationToken);

        var entries = await db
            .Set<ScimJournalEntry>()
            .CountAsync(entry => entry.ResourceId == id, cancellationToken);

        return (version, entries);
    }

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ResourceVersion(
        long Revision,
        long ModifiedUtcTicks
    );
}
