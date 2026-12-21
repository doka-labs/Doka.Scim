using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed class ScimProtectedPrimaryReplacementTests
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "inventory", "operator");

    [Fact]
    public async Task ReplaceAsync_ReadWritePrimaryMovedToAnotherOwner_StoresThePrimaryAtTheNewPosition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PrimaryJourney.ArrangeAsync(ScimMutability.ReadWrite, cancellationToken);

        // Act
        var switched = await journey.SwitchAsync(cancellationToken);
        var contents = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "b",
            switched
                .Resource
                .GetProperty("routes")[0]
                .GetProperty("value")
                .GetString());

        AssertPrimaryAt("/routes/0/primary", contents);
    }

    [Theory]
    [InlineData(ScimMutability.WriteOnly)]
    [InlineData(ScimMutability.Immutable)]
    public async Task ReplaceAsync_ProtectedPrimaryMovedToAnotherOwner_ThrowsInvalidValueAndKeepsTheStoredState(
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PrimaryJourney.ArrangeAsync(mutability, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.SwitchAsync(cancellationToken));
        var unchanged = await journey.GetAsync(cancellationToken);
        var envelope = await journey.EnvelopeAsync(cancellationToken);
        var journal = await journey.JournalCountAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, failure.Status);
        Assert.Equal("invalidValue", failure.ScimType);
        Assert.Equal(
            journey.Original.Revision,
            Assert.IsType<ScimResourceSnapshot>(unchanged, exactMatch: false)
                .Revision);

        Assert.Equal(
            "a",
            unchanged
                .Resource
                .GetProperty("routes")[0]
                .GetProperty("value")
                .GetString());

        Assert.Equal(journey.OriginalEnvelope, envelope);
        Assert.Equal(1, journal);
    }

    [Theory]
    [InlineData(ScimMutability.WriteOnly)]
    [InlineData(ScimMutability.Immutable)]
    public async Task ReplaceAsync_ProtectedPrimaryKeptOnItsReorderedOwner_StoresThePrimaryAtTheNewPosition(
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PrimaryJourney.ArrangeAsync(mutability, cancellationToken);
        await ScimSqliteInventory.ArrangeRefusalAsync(() => journey.SwitchAsync(cancellationToken));

        // Act
        var reordered = await journey.ReorderAsync(cancellationToken);
        var contents = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "b",
            reordered
                .Resource
                .GetProperty("routes")[0]
                .GetProperty("value")
                .GetString());

        AssertPrimaryAt("/routes/1/primary", contents);
    }

    private static void AssertPrimaryAt(
        string expected,
        Dictionary<string, JsonElement> contents
    )
    {
        var selected = Assert.Single(
            contents,
            field => field.Key.StartsWith("/routes/", StringComparison.Ordinal)
                && field.Value.ValueKind == JsonValueKind.True);

        Assert.Equal(expected, selected.Key);
        Assert.True(
            contents["/primary"]
                .GetBoolean());

        Assert.True(
            contents["/contacts/0/primary"]
                .GetBoolean());
    }

    private sealed class PrimaryJourney : IAsyncDisposable
    {
        private readonly ScimResourceTypeDefinition _type;
        private readonly ScimPrivateVault _vault;
        private string _id = string.Empty;

        private PrimaryJourney(
            ScimMutability mutability,
            ScimPrivateVault vault
        )
        {
            _vault = vault;
            _type = new ScimResourceTypeDefinition(
                "Asset",
                "/Assets",
                new ScimSchemaDefinition(
                    "urn:example:asset",
                    "Asset",
                    [
                        List("routes", mutability), List("contacts", mutability),
                        new ScimAttributeDefinition(
                            "primary",
                            ScimAttributeType.Boolean,
                            mutability: ScimMutability.WriteOnly,
                            returned: ScimReturned.Never),
                    ]));
        }

        internal ScimResourceSnapshot Original
        {
            get => field ?? throw new InvalidOperationException("Original is read before the scenario sets it.");
            private set;
        }

        internal byte[] OriginalEnvelope { get; private set; } = [];

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<PrimaryJourney> ArrangeAsync(
            ScimMutability mutability,
            CancellationToken cancellationToken
        )
        {
            var journey = new PrimaryJourney(mutability, await ScimPrivateVault.OpenAsync(cancellationToken));
            journey.Original = await journey._vault.Writer.CreateAsync(
                s_scope,
                journey._type,
                journey.Input("""[{"value":"a","primary":true},{"value":"b"}]"""),
                cancellationToken);

            journey._id = ScimSqliteInventory.IdOf(journey.Original);
            journey.OriginalEnvelope = await journey._vault.EnvelopeAsync(cancellationToken);

            return journey;
        }

        internal Task<ScimResourceSnapshot> SwitchAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync("""[{"value":"b","primary":true},{"value":"a"}]""", cancellationToken);

        internal Task<ScimResourceSnapshot> ReorderAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync("""[{"value":"b"},{"value":"a","primary":true}]""", cancellationToken);

        internal Task<ScimResourceSnapshot?> GetAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.GetAsync(s_scope, _type, _id, cancellationToken);

        internal Task<byte[]> EnvelopeAsync(
            CancellationToken cancellationToken
        ) => _vault.EnvelopeAsync(cancellationToken);

        internal Task<int> JournalCountAsync(
            CancellationToken cancellationToken
        ) => _vault.JournalCountAsync(cancellationToken);

        internal Task<Dictionary<string, JsonElement>> StoredAsync(
            CancellationToken cancellationToken
        ) => _vault.StoredAsync(
            new ScimCustomAttributeBinding(s_scope.TenantId, s_scope.SourceId, _id, _type.BaseSchema.Id),
            cancellationToken);

        private static ScimAttributeDefinition List(
            string name,
            ScimMutability mutability
        ) => new(
            name,
            ScimAttributeType.Complex,
            multiValued: true,
            subAttributes:
            [
                new ScimAttributeDefinition("value", ScimAttributeType.Text),
                new ScimAttributeDefinition(
                    "primary",
                    ScimAttributeType.Boolean,
                    mutability: mutability,
                    returned: ScimReturned.Never),
            ]);

        private Task<ScimResourceSnapshot> ReplaceAsync(
            string routes,
            CancellationToken cancellationToken
        ) => _vault.Writer.ReplaceAsync(s_scope, _type, _id, Input(routes), null, cancellationToken);

        private ScimResourceInput Input(
            string routes
        ) => ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes(
                $$"""
                {"schemas":["urn:example:asset"],"routes":{{routes}},"primary":true,"contacts":[{"value":"c",
                "primary":true}]}
                """),
            _type);
    }
}
