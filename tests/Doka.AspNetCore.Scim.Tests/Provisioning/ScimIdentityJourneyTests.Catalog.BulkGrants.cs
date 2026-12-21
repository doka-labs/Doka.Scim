namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData(false, "400")]
    [InlineData(true, "403")]
    public async Task PostBulkPatch_CallerWithoutEveryFieldGrant_IsRefusedWithoutCommitting(
        bool extension,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var asset = await GuardedAsset.CreateAsync(this, cancellationToken);
        var caller = extension
            ? "field-reader"
            : "restricted";

        // Act
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "/custom/Bulk",
            caller,
            asset.Packet(extension),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        await AssertSingleBulkStatusAsync(bulk, status, cancellationToken);
        await asset.AssertStoredAsync("original", "internal", "red", cancellationToken);
        await asset.AssertVersionAsync(0, cancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulkPatch_CallerWithEveryFieldGrant_CommitsEveryOperation(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var asset = await GuardedAsset.CreateAsync(this, cancellationToken);

        // Act
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "/custom/Bulk",
            "source-a",
            asset.Packet(extension),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        await AssertSingleBulkStatusAsync(bulk, "200", cancellationToken);
        await asset.AssertStoredAsync(
            "updated",
            extension
                ? "internal"
                : "private",
            extension
                ? "private"
                : "red",
            cancellationToken);

        await asset.AssertVersionAsync(1, cancellationToken);
    }

    private static async Task AssertSingleBulkStatusAsync(
        HttpResponseMessage bulk,
        string status,
        CancellationToken cancellationToken
    )
    {
        using var body = await ReadAsync(bulk, cancellationToken);
        var result = Assert.Single(
            body
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            status,
            result
                .GetProperty("status")
                .GetString());
    }

    // WHY: The asset carries a request-returned field and an extension field, so a Bulk PATCH can touch one field
    // the caller may write together with one it may not.
    private sealed class GuardedAsset : IDisposable
    {
        private readonly HostContext _db;
        private readonly string _id;
        private readonly ScimIdentityJourneyTests _journey;
        private readonly IServiceScope _lifetime;
        private int _entries;
        private long _revision;

        private GuardedAsset(
            ScimIdentityJourneyTests journey,
            string id
        )
        {
            _journey = journey;
            _lifetime = journey.App.Services.CreateScope();
            _db = _lifetime.ServiceProvider.GetRequiredService<HostContext>();
            _id = id;
        }

        public void Dispose() => _lifetime.Dispose();

        internal static async Task<GuardedAsset> CreateAsync(
            ScimIdentityJourneyTests journey,
            CancellationToken cancellationToken
        )
        {
            using var created = await journey.SendAsync(
                HttpMethod.Post,
                "/custom/Assets",
                "source-a",
                """
                {"schemas":["urn:example:asset","urn:example:asset:details"],"label":"original",
                "displayName":"internal",
                 "urn:example:asset:details":{"colour":"red"}}
                """,
                cancellationToken);

            RequireOutcome(HttpStatusCode.Created, created.StatusCode);
            using var original = await ReadAsync(created, cancellationToken);
            var asset = new GuardedAsset(
                journey,
                Assert.IsType<string>(
                    original
                        .RootElement
                        .GetProperty("id")
                        .GetString(),
                    exactMatch: false));

            asset._revision = await asset.ReadRevisionAsync(cancellationToken);
            asset._entries = await asset.CountJournalAsync(cancellationToken);

            return asset;
        }

        internal string Packet(
            bool extension
        )
        {
            var protectedPath = extension
                ? s_details.Id + ":colour"
                : "displayName";

            return $$$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                  {"method":"PATCH","path":"/Assets/{{{_id}}}","data":{
                    "schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                      {"op":"replace","path":"label","value":"updated"},
                      {"op":"replace","path":"{{{protectedPath}}}","value":"private"}]}}]}
                """;
        }

        internal async Task AssertStoredAsync(
            string label,
            string displayName,
            string colour,
            CancellationToken cancellationToken
        )
        {
            using var read = await _journey.SendAsync(
                HttpMethod.Get,
                "/custom/Assets/" + _id + "?attributes=label,displayName," + s_details.Id + ":colour",
                "source-a",
                cancellationToken);

            using var stored = await ReadAsync(read, cancellationToken);
            Assert.Equal(
                label,
                stored
                    .RootElement
                    .GetProperty("label")
                    .GetString());

            Assert.Equal(
                displayName,
                stored
                    .RootElement
                    .GetProperty("displayName")
                    .GetString());

            Assert.Equal(
                colour,
                stored
                    .RootElement
                    .GetProperty(s_details.Id)
                    .GetProperty("colour")
                    .GetString());
        }

        internal async Task AssertVersionAsync(
            int committedChanges,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal(_revision + committedChanges, await ReadRevisionAsync(cancellationToken));
            Assert.Equal(_entries + committedChanges, await CountJournalAsync(cancellationToken));
        }

        private Task<long> ReadRevisionAsync(
            CancellationToken cancellationToken
        ) => _db
            .Set<ScimResourceRecord>()
            .Where(row => row.Id == _id)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        private Task<int> CountJournalAsync(
            CancellationToken cancellationToken
        ) => _db
            .Set<ScimJournalEntry>()
            .CountAsync(row => row.ResourceId == _id, cancellationToken);
    }
}
