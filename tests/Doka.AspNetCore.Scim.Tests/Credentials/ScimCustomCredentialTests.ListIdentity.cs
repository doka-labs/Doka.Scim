using System.Collections.Immutable;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Theory]
    [InlineData("create")]
    [InlineData("replace")]
    [InlineData("default")]
    [InlineData("patch")]
    public async Task Write_PrivateLinksIdenticalUnderTheInventoryBase_ThrowsInvalidValueAndStoresNothing(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await LinkJourney.ArrangeAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => journey.WriteAsync(
            operation,
            journey.Scope,
            journey.Id,
            cancellationToken));

        var resources = await journey
            .Db
            .Set<ScimResourceRecord>()
            .CountAsync(cancellationToken);

        var journal = await journey
            .Db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        var sealedRows = await journey
            .Db
            .Set<ScimPrivateAttributeRecord>()
            .AnyAsync(cancellationToken);

        var current = await journey.GetAsync(cancellationToken);

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidValue", error.ScimType);
        Assert.Equal(1, resources);
        Assert.Equal(1, journal);
        Assert.False(sealedRows);
        Assert.Equal(
            journey.Baseline.Revision,
            Assert.IsType<ScimResourceSnapshot>(current, exactMatch: false)
                .Revision);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("replace")]
    [InlineData("default")]
    [InlineData("patch")]
    public async Task Write_PrivateLinksDistinctUnderTheInventoryBase_SealsTheLinksWithoutReturningThem(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await LinkJourney.ArrangeAsync(cancellationToken);
        await ScimSqliteInventory.ArrangeRefusalAsync(() => journey.WriteAsync(
            operation,
            journey.Scope,
            journey.Id,
            cancellationToken));

        var other = journey.OtherInventory();
        var otherAsset = await journey.CreateWithoutLinksAsync(other, cancellationToken);

        // Act
        var allowed = await journey.WriteAsync(
            operation,
            other,
            ScimSqliteInventory.IdOf(otherAsset),
            cancellationToken);

        var contents = await journey.StoredAsync(other, ScimSqliteInventory.IdOf(allowed), cancellationToken);

        // Assert
        Assert.False(allowed.Resource.TryGetProperty("links", out _));
        Assert.True(JsonElement.DeepEquals(journey.Links, contents["/links"]));
    }

    private sealed class LinkJourney : IAsyncDisposable
    {
        private readonly ScimResourceInput _omitted;
        private readonly ImmutableArray<ScimPatchOperation> _patch;
        private readonly ScimPutPolicy _policy;
        private readonly ScimResourceTypeDefinition _staff = new("User", "/Staff", ScimIdentitySchemas.User);
        private readonly ScimResourceInput _supplied;

        private readonly ScimResourceTypeDefinition _type = new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "links",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        returned: ScimReturned.Never,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("type", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "value",
                                ScimAttributeType.Reference,
                                referenceTypes: ["User", "external"]),
                        ]),
                ]));

        private readonly ScimPrivateVault _vault;

        private LinkJourney(
            ScimPrivateVault vault
        )
        {
            _vault = vault;
            Links = JsonSerializer.SerializeToElement(
                new[]
                {
                    new
                    {
                        type = "work",
                        value = "Staff/A",
                    },
                    new
                    {
                        type = "WORK",
                        value = "https://one.example/scim/Staff/A",
                    },
                });

            _policy = new ScimPutPolicy(_type, "links-v1", [new ScimPutRule(_type.BaseSchema.Id, "links", Links)]);
            Scope = new ScimProvisioningScope(
                "tenant",
                "source",
                "client",
                serviceBase: new Uri("https://one.example/scim/"),
                putPolicy: _policy,
                referenceTypes: [_type, _staff]);

            var document = new JsonObject { ["schemas"] = new JsonArray(_type.BaseSchema.Id) };
            _omitted = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(document), _type);
            document["links"] = JsonArray.Create(Links);
            _supplied = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(document), _type);
            _patch = ScimPatchParser.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = s_patchSchemas,
                        Operations = new[]
                        {
                            new
                            {
                                op = "replace",
                                path = "links",
                                value = Links,
                            },
                        },
                    }),
                _type);
        }

        internal JsonElement Links { get; }
        internal ScimProvisioningScope Scope { get; }

        internal ScimResourceSnapshot Baseline
        {
            get => field ?? throw new InvalidOperationException("Baseline is read before the scenario sets it.");
            private set;
        }

        internal string Id { get; private set; } = string.Empty;
        internal DbContext Db => _vault.Db;

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<LinkJourney> ArrangeAsync(
            CancellationToken cancellationToken
        )
        {
            var journey = new LinkJourney(await ScimPrivateVault.OpenAsync(cancellationToken));
            journey.Baseline = await journey.CreateWithoutLinksAsync(journey.Scope, cancellationToken);
            journey.Id = ScimSqliteInventory.IdOf(journey.Baseline);

            return journey;
        }

        internal ScimProvisioningScope OtherInventory() => new(
            "tenant",
            "second-source",
            "client",
            serviceBase: new Uri("https://two.example/scim/"),
            putPolicy: _policy,
            referenceTypes: [_type, _staff]);

        internal Task<ScimResourceSnapshot> CreateWithoutLinksAsync(
            ScimProvisioningScope inventory,
            CancellationToken cancellationToken
        ) => _vault.Writer.CreateAsync(inventory, _type, _omitted, cancellationToken);

        internal Task<ScimResourceSnapshot> WriteAsync(
            string operation,
            ScimProvisioningScope inventory,
            string target,
            CancellationToken cancellationToken
        ) => operation switch
        {
            "create" => _vault.Writer.CreateAsync(inventory, _type, _supplied, cancellationToken),
            "replace" => _vault.Writer.ReplaceAsync(inventory, _type, target, _supplied, null, cancellationToken),
            "default" => _vault.Writer.ReplaceAsync(inventory, _type, target, _omitted, null, cancellationToken),
            "patch" => _vault.Writer.PatchAsync(inventory, _type, target, _patch, null, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        internal Task<ScimResourceSnapshot?> GetAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.GetAsync(Scope, _type, Id, cancellationToken);

        internal Task<Dictionary<string, JsonElement>> StoredAsync(
            ScimProvisioningScope inventory,
            string id,
            CancellationToken cancellationToken
        ) => _vault.StoredAsync(
            new ScimCustomAttributeBinding(inventory.TenantId, inventory.SourceId, id, _type.BaseSchema.Id),
            cancellationToken);
    }
}
