using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed class ScimReplacementCredentialTests
{
    private const string AmbiguousRoutes =
        """[{"value":"A","type":"work","label":"left"},{"value":"A","type":"WORK","label":"right"}]""";

    private const string SurvivorRoutes =
        """[{"value":"a","type":"home","label":"Changed"},{"value":"A","type":"work","label":"Renamed"}]""";

    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    private static readonly ScimProvisioningScope s_withoutToken =
        s_scope.WithWritePolicy((_, field) => field != "routes.token");

    private static readonly ScimResourceTypeDefinition s_ambiguousType = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "token",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.WriteOnly,
                            returned: ScimReturned.Never),
                    ]),
            ]));

    private static readonly ScimSchemaDefinition s_routes = new(
        "urn:example:routes",
        "Routes",
        [
            new ScimAttributeDefinition(
                "routes",
                ScimAttributeType.Complex,
                multiValued: true,
                subAttributes:
                [
                    new ScimAttributeDefinition("value", ScimAttributeType.Text, caseExact: true),
                    new ScimAttributeDefinition("type", ScimAttributeType.Text),
                    new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    new ScimAttributeDefinition(
                        "token",
                        ScimAttributeType.Text,
                        mutability: ScimMutability.WriteOnly,
                        returned: ScimReturned.Never),
                ]),
        ]);

    [Fact]
    public async Task ReplaceAsync_AmbiguousOwnersWithoutPrivateValues_ReplacesAndKeepsTheRetainedToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var vault = await ScimPrivateVault.OpenAsync(cancellationToken);
        var created = await vault.Writer.CreateAsync(
            s_scope,
            s_ambiguousType,
            AmbiguousInput(
                """[{"value":"unique","token":"retained"},{"value":"A","label":"first"},"""
                + """{"value":"a","label":"second"}]"""),
            cancellationToken);

        var id = ScimSqliteInventory.IdOf(created);

        // Act
        var updated = await vault.Writer.ReplaceAsync(
            s_withoutToken,
            s_ambiguousType,
            id,
            Incoming("second"),
            null,
            cancellationToken);

        var stored = await vault.StoredAsync(
            new ScimCustomAttributeBinding(s_scope.TenantId, s_scope.SourceId, id, s_ambiguousType.BaseSchema.Id),
            cancellationToken);

        // Assert
        Assert.NotEqual(created.Revision, updated.Revision);
        var retained = Assert.Single(stored);
        Assert.Equal("/routes/1/token", retained.Key);
        Assert.Equal("retained", retained.Value.GetString());
    }

    [Theory]
    [InlineData("renamed")]
    [InlineData("second")]
    public async Task ReplaceAsync_AmbiguousOwnersHoldingPrivateValues_Returns400AndKeepsRevisionAndEnvelope(
        string survivingLabel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var vault = await ScimPrivateVault.OpenAsync(cancellationToken);
        var created = await vault.Writer.CreateAsync(
            s_scope,
            s_ambiguousType,
            AmbiguousInput(
                """[{"value":"unique","token":"retained"},{"value":"A","label":"first","token":"one"},"""
                + """{"value":"a","label":"second","token":"two"}]"""),
            cancellationToken);

        var id = ScimSqliteInventory.IdOf(created);
        var envelope = await vault.EnvelopeAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => vault.Writer.ReplaceAsync(
            s_withoutToken,
            s_ambiguousType,
            id,
            Incoming(survivingLabel),
            null,
            cancellationToken));

        var current = await vault.Writer.GetAsync(s_scope, s_ambiguousType, id, cancellationToken);
        var kept = await vault.EnvelopeAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, failure.Status);
        Assert.Equal(
            created.Revision,
            Assert.IsType<ScimResourceSnapshot>(current, exactMatch: false)
                .Revision);

        Assert.Equal(envelope, kept);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_OwnersReorderedWithoutTokenGrant_MovesEachTokenWithItsOwner(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await OwnerJourney.ArrangeAsync(extension, OwnerStep.Reorder, cancellationToken);

        // Act
        var modified = await journey.ReorderAsync(cancellationToken);
        var stored = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.DoesNotContain("token", modified.Resource.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(
            "two",
            stored[journey.Prefix + "0/token"]
                .GetString());

        Assert.Equal(
            "one",
            stored[journey.Prefix + "1/token"]
                .GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_OwnersIndistinguishableByTheirIdentity_Returns400AndKeepsRevisionAndTokens(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await OwnerJourney.ArrangeAsync(
            extension,
            OwnerStep.SubmitAmbiguousOwners,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.SubmitAmbiguousOwnersAsync(cancellationToken));
        var current = await journey.GetAsync(cancellationToken);
        var stored = await journey.StoredAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, failure.Status);
        Assert.Equal(
            journey.Modified.Revision,
            Assert.IsType<ScimResourceSnapshot>(current, exactMatch: false)
                .Revision);

        Assert.Equal(
            "two",
            stored[journey.Prefix + "0/token"]
                .GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_OwnerRemovedWithoutTokenGrant_Returns403AndKeepsTheRevision(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await OwnerJourney.ArrangeAsync(
            extension,
            OwnerStep.RemoveOwnerWithoutGrant,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.RemoveOwnerAsync(s_withoutToken, cancellationToken));
        var current = await journey.GetAsync(cancellationToken);

        // Assert
        var removalDenied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, removalDenied.Status);
        Assert.Equal(
            journey.Modified.Revision,
            Assert.IsType<ScimResourceSnapshot>(current, exactMatch: false)
                .Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_OwnerRemovedWithTokenGrant_KeepsOnlyTheTokenOfTheSurvivingOwner(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await OwnerJourney.ArrangeAsync(extension, OwnerStep.RemoveOwner, cancellationToken);

        // Act
        await journey.RemoveOwnerAsync(s_scope, cancellationToken);
        var stored = await journey.StoredAsync(cancellationToken);

        // Assert
        var survivor = Assert.Single(stored);
        Assert.Equal(journey.Prefix + "1/token", survivor.Key);
        Assert.Equal("one", survivor.Value.GetString());
    }

    private static ScimResourceInput AmbiguousInput(
        string routes
    ) => ScimResourceInputValidator.Parse(
        Encoding.UTF8.GetBytes($$"""{"schemas":["{{s_ambiguousType.BaseSchema.Id}}"],"routes":{{routes}}}"""),
        s_ambiguousType);

    private static ScimResourceInput Incoming(
        string survivingLabel
    ) => AmbiguousInput(
        JsonSerializer.Serialize(
            new[]
            {
                new
                {
                    value = "a",
                    label = survivingLabel,
                },
                new
                {
                    value = "UNIQUE",
                    label = "updated",
                },
            }));

    private enum OwnerStep
    {
        Reorder,
        SubmitAmbiguousOwners,
        RemoveOwnerWithoutGrant,
        RemoveOwner,
    }

    private sealed class OwnerJourney : IAsyncDisposable
    {
        private readonly bool _extension;
        private readonly ScimResourceTypeDefinition _type;
        private readonly ScimPrivateVault _vault;
        private string _id = string.Empty;

        private OwnerJourney(
            bool extension,
            ScimPrivateVault vault
        )
        {
            _extension = extension;
            _vault = vault;
            _type = extension
                ? new ScimResourceTypeDefinition(
                    "Asset",
                    "/Assets",
                    ScimIdentitySchemas.Group,
                    [new ScimSchemaExtension(s_routes, false)])
                : new ScimResourceTypeDefinition("Asset", "/Assets", s_routes);

            Prefix = (extension
                    ? "/" + s_routes.Id
                    : "")
                + "/routes/";
        }

        internal string Prefix { get; }

        internal ScimResourceSnapshot Modified
        {
            get => field ?? throw new InvalidOperationException("Modified is read before the scenario sets it.");
            private set;
        }

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<OwnerJourney> ArrangeAsync(
            bool extension,
            OwnerStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new OwnerJourney(extension, await ScimPrivateVault.OpenAsync(cancellationToken));
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal async Task<ScimResourceSnapshot> ReorderAsync(
            CancellationToken cancellationToken
        )
        {
            Modified = await _vault.Writer.ReplaceAsync(
                s_withoutToken,
                _type,
                _id,
                Input(
                    """[{"value":"A","type":"HOME","label":"Changed"},"""
                    + """{"value":"A","type":"work","label":"Renamed"}]"""),
                null,
                cancellationToken);

            return Modified;
        }

        internal Task<ScimResourceSnapshot> SubmitAmbiguousOwnersAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.ReplaceAsync(s_scope, _type, _id, Input(AmbiguousRoutes), null, cancellationToken);

        internal Task<ScimResourceSnapshot> RemoveOwnerAsync(
            ScimProvisioningScope grant,
            CancellationToken cancellationToken
        ) => _vault.Writer.ReplaceAsync(grant, _type, _id, Input(SurvivorRoutes), null, cancellationToken);

        internal Task<ScimResourceSnapshot?> GetAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.GetAsync(s_scope, _type, _id, cancellationToken);

        internal Task<Dictionary<string, JsonElement>> StoredAsync(
            CancellationToken cancellationToken
        ) => _vault.StoredAsync(
            new ScimCustomAttributeBinding(s_scope.TenantId, s_scope.SourceId, _id, _type.BaseSchema.Id),
            cancellationToken);

        private async Task ReplayAsync(
            OwnerStep before,
            CancellationToken cancellationToken
        )
        {
            var created = await _vault.Writer.CreateAsync(
                s_scope,
                _type,
                Input(
                    """[{"value":"A","type":"work","label":"First","token":"one"},"""
                    + """{"value":"A","type":"home","label":"Second","token":"two"}]"""),
                cancellationToken);

            _id = ScimSqliteInventory.IdOf(created);
            if (before == OwnerStep.Reorder)
            {
                return;
            }

            await ReorderAsync(cancellationToken);
            if (before == OwnerStep.SubmitAmbiguousOwners)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => SubmitAmbiguousOwnersAsync(cancellationToken));
            if (before == OwnerStep.RemoveOwnerWithoutGrant)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => RemoveOwnerAsync(s_withoutToken, cancellationToken));
        }

        private ScimResourceInput Input(
            string routes
        ) => ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes(
                _extension
                    ? $$"""{"schemas":"""
                    + $$"""["{{_type.BaseSchema.Id}}","{{s_routes.Id}}"],"displayName":"Test","{{s_routes.Id}}":"""
                    + $$"""{"routes":{{routes}}} }"""
                    : $$"""{"schemas":["{{s_routes.Id}}"],"routes":{{routes}}}"""),
            _type);
    }
}
