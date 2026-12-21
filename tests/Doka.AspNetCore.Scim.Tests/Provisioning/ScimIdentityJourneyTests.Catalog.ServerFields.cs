namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Fact]
    public async Task PatchCustomList_AddingAnEqualEntry_KeepsTheStoredServerFieldVersionAndJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var asset = await StampedAsset.CreateAsync(this, cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"labels",
            "value":[{"label":"alpha"}]}]}
            """;

        // Act
        using var patch = await SendAsync(HttpMethod.Patch, asset.Path, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        using var result = await ReadAsync(patch, cancellationToken);
        Assert.True(JsonElement.DeepEquals(asset.Original.RootElement, result.RootElement));
        Assert.Equal(asset.ETag, patch.Headers.ETag);
        await asset.AssertUnchangedAsync(cancellationToken);
    }

    [Fact]
    public async Task PatchCustomList_ReplacingAReadOnlyStamp_ReturnsMutabilityWithoutChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var asset = await StampedAsset.CreateAsync(this, cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
            "path":"labels[label eq \"Alpha\"].stamp","value":"client"}]}
            """;

        // Act
        using var rejected = await SendAsync(HttpMethod.Patch, asset.Path, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        await asset.AssertUnchangedAsync(cancellationToken);
    }

    [Fact]
    public async Task PatchCustomResource_ChangingAnotherField_KeepsTheStoredServerFieldAndAdvancesVersionAndJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var asset = await StampedAsset.CreateAsync(this, cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"label",
            "value":"updated"}]}
            """;

        // Act
        using var changed = await SendAsync(HttpMethod.Patch, asset.Path, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var updated = await ReadAsync(changed, cancellationToken);
        Assert.Equal(
            "updated",
            updated
                .RootElement
                .GetProperty("label")
                .GetString());

        Assert.True(
            JsonElement.DeepEquals(
                asset.Original.RootElement.GetProperty("labels"),
                updated.RootElement.GetProperty("labels")));

        Assert.Equal(asset.Revision + 1, await asset.ReadRevisionAsync(cancellationToken));
        Assert.Equal(asset.JournalCount + 1, await asset.CountJournalAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceKeylessList_ReorderedDistinctEntries_KeepsEachStoredServerField(
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, _) = await CreateTwoLabelAssetAsync("Beta", cancellationToken);
        var replacement = ReorderedLabels(patch, "Beta");

        // Act
        using var response = await SendAsync(
            patch
                ? HttpMethod.Patch
                : HttpMethod.Put,
            path,
            "cache",
            replacement,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var get = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        var labels = stored.RootElement.GetProperty("labels");
        Assert.Equal(3, labels.GetArrayLength());
        Assert.Equal(
            "Beta",
            labels[0]
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            "second",
            labels[0]
                .GetProperty("stamp")
                .GetString());

        Assert.Equal(
            "Alpha",
            labels[1]
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            "first",
            labels[1]
                .GetProperty("stamp")
                .GetString());

        Assert.False(
            labels[2]
                .TryGetProperty("stamp", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceKeylessList_AmbiguousEqualEntries_ReturnsMutabilityWithoutChange(
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, etag) = await CreateTwoLabelAssetAsync("Alpha", cancellationToken);
        var replacement = ReorderedLabels(patch, "Alpha");

        // Act
        using var response = await SendAsync(
            patch
                ? HttpMethod.Patch
                : HttpMethod.Put,
            path,
            "cache",
            replacement,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var unchanged = await RevalidateAsync(path, "cache", etag, cancellationToken);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
    }

    private async Task<(string Path, EntityTagHeaderValue ETag)> CreateTwoLabelAssetAsync(
        string second,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var store = lifetime.ServiceProvider.GetRequiredService<EfScimStore<HostContext>>();
        var previousType = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(s_assetFields.Id, "Asset", [Labels(ScimMutability.ReadWrite)]));

        var input = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { s_assetFields.Id },
                labels = new[]
                {
                    new
                    {
                        label = "Alpha",
                        stamp = "first",
                    },
                    new
                    {
                        label = second,
                        stamp = "second",
                    },
                },
            });

        var created = await store.CreateAsync(
            new ScimProvisioningScope("a", "a", "seed"),
            previousType,
            ScimResourceInputValidator.Parse(input, previousType),
            cancellationToken);

        var path = "/custom/Assets/"
            + created
                .Resource
                .GetProperty("id")
                .GetString();

        using var before = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, before.StatusCode);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        return (path, before.Headers.ETag);
    }

    private static string ReorderedLabels(
        bool patch,
        string second
    ) => patch
        ? JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "labels",
                        value = new[] { new { label = second }, new { label = "Alpha" }, new { label = "New" } },
                    },
                },
            })
        : JsonSerializer.Serialize(
            new
            {
                schemas = new[] { s_assetFields.Id },
                labels = new[]
                {
                    new
                    {
                        label = second,
                        stamp = "client",
                    },
                    new
                    {
                        label = "Alpha",
                        stamp = "client",
                    },
                    new
                    {
                        label = "New",
                        stamp = "client",
                    },
                },
            });

    // WHY: The asset is created under an earlier type whose stamp was writable, so the stored list entry carries a
    // server value that the current type declares read-only.
    private sealed class StampedAsset : IAsyncDisposable
    {
        private readonly HostContext _db;
        private readonly string _id;
        private readonly AsyncServiceScope _lifetime;

        private StampedAsset(
            AsyncServiceScope lifetime,
            string id
        )
        {
            _lifetime = lifetime;
            _db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
            _id = id;
            Path = "/custom/Assets/" + id;
        }

        internal string Path { get; }

        internal JsonDocument Original
        {
            get => field ?? throw new InvalidOperationException("Original is read before the scenario sets it.");
            private set;
        }

        internal EntityTagHeaderValue? ETag { get; private set; }
        internal long Revision { get; private set; }
        private long ModifiedUtcTicks { get; set; }
        internal int JournalCount { get; private set; }

        public async ValueTask DisposeAsync()
        {
            Original.Dispose();
            await _lifetime.DisposeAsync();
        }

        internal static async Task<StampedAsset> CreateAsync(
            ScimIdentityJourneyTests journey,
            CancellationToken cancellationToken
        )
        {
            var lifetime = journey.App.Services.CreateAsyncScope();
            var store = lifetime.ServiceProvider.GetRequiredService<EfScimStore<HostContext>>();
            var previousType = new ScimResourceTypeDefinition(
                "Asset",
                "/Assets",
                new ScimSchemaDefinition(s_assetFields.Id, "Asset", [Labels(ScimMutability.ReadWrite)]));

            var input = ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:example:asset"],"labels":[{"label":"Alpha","stamp":"server"}]}
                    """u8.ToArray(),
                previousType);

            var created = await store.CreateAsync(
                new ScimProvisioningScope("a", "a", "seed"),
                previousType,
                input,
                cancellationToken);

            var asset = new StampedAsset(
                lifetime,
                Assert.IsType<string>(
                    created
                        .Resource
                        .GetProperty("id")
                        .GetString(),
                    exactMatch: false));

            await asset.ReadInitialStateAsync(journey, cancellationToken);

            return asset;
        }

        internal async Task<long> ReadRevisionAsync(
            CancellationToken cancellationToken
        ) => (await ReadRowAsync(cancellationToken)).Revision;

        internal Task<int> CountJournalAsync(
            CancellationToken cancellationToken
        ) => _db
            .Set<ScimJournalEntry>()
            .CountAsync(entry => entry.ResourceId == _id, cancellationToken);

        internal async Task AssertUnchangedAsync(
            CancellationToken cancellationToken
        )
        {
            var row = await ReadRowAsync(cancellationToken);
            Assert.Equal((Revision, ModifiedUtcTicks), (row.Revision, row.ModifiedUtcTicks));
            Assert.Equal(JournalCount, await CountJournalAsync(cancellationToken));
        }

        private async Task ReadInitialStateAsync(
            ScimIdentityJourneyTests journey,
            CancellationToken cancellationToken
        )
        {
            var row = await ReadRowAsync(cancellationToken);
            (Revision, ModifiedUtcTicks) = (row.Revision, row.ModifiedUtcTicks);
            JournalCount = await CountJournalAsync(cancellationToken);
            using var get = await journey.SendAsync(HttpMethod.Get, Path, "cache", cancellationToken);
            RequireOutcome(HttpStatusCode.OK, get.StatusCode);
            ETag = get.Headers.ETag
                ?? throw new InvalidOperationException("The arranged value get.Headers.ETag is missing.");

            Original = await ReadAsync(get, cancellationToken);
            RequireOutcome(
                "server",
                Original
                    .RootElement
                    .GetProperty("labels")[0]
                    .GetProperty("stamp")
                    .GetString());
        }

        private Task<ScimResourceRecord> ReadRowAsync(
            CancellationToken cancellationToken
        ) => _db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == _id, cancellationToken);
    }
}
