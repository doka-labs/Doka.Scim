using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed class ScimProtectedObjectPutTests
{
    private const string Schema = "urn:example:asset";
    private static readonly ScimProvisioningScope s_scope = new("tenant", "inventory", "operator");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_ImmutableChildGivenAnotherValue_ThrowsMutabilityError(
        bool list
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PutJourney.ArrangeAsync(list, PutStep.ChangeIssuer, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ChangeIssuerAsync(cancellationToken));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (denied.Status, denied.ScimType));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_ImmutableChildCleared_ThrowsMutabilityError(
        bool list
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PutJourney.ArrangeAsync(list, PutStep.ClearIssuer, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ClearIssuerAsync(cancellationToken));

        // Assert
        var cleared = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (cleared.Status, cleared.ScimType));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_ImmutableChildRepeatedInAnotherCase_KeepsTheRevision(
        bool list
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PutJourney.ArrangeAsync(list, PutStep.RepeatIssuer, cancellationToken);

        // Act
        var similar = await journey.RepeatIssuerAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Assigned.Revision, similar.Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_WriterWithoutIssuerGrantOmitsTheIssuer_ChangesTheLabelInANewHiddenRevision(
        bool list
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PutJourney.ArrangeAsync(list, PutStep.ChangeLabel, cancellationToken);

        // Act
        var kept = await journey.ChangeLabelAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Assigned.Revision + 1, kept.Revision);
        Assert.False(kept.Resource.TryGetProperty("material", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_WriterWithoutIssuerGrantSubmitsTheIssuer_Returns403AndKeepsTheStoredOwner(
        bool list
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PutJourney.ArrangeAsync(
            list,
            PutStep.SubmitIssuerWithoutGrant,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.SubmitIssuerWithoutGrantAsync(cancellationToken));
        var owner = await journey.StoredOwnerAsync(cancellationToken);
        var journal = await journey.JournalCountAsync(cancellationToken);

        // Assert
        var forbidden = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, forbidden.Status);
        Assert.Equal(
            "Fixture-Initial",
            owner
                .GetProperty("issuer")
                .GetString());

        Assert.Equal(
            "changed",
            owner
                .GetProperty("label")
                .GetString());

        Assert.Equal(3, journal);
    }

    private enum PutStep
    {
        ChangeIssuer,
        ClearIssuer,
        RepeatIssuer,
        ChangeLabel,
        SubmitIssuerWithoutGrant,
    }

    private sealed class PutJourney : IAsyncDisposable
    {
        private readonly ScimProvisioningScope _limited =
            s_scope.WithWritePolicy((_, path) => path != "material.issuer");

        private readonly bool _list;
        private readonly ScimResourceTypeDefinition _type;
        private readonly ScimPrivateVault _vault;
        private string _id = string.Empty;

        private PutJourney(
            bool list,
            ScimPrivateVault vault
        )
        {
            _list = list;
            _vault = vault;
            _type = new ScimResourceTypeDefinition(
                "Asset",
                "/Assets",
                new ScimSchemaDefinition(
                    Schema,
                    "Asset",
                    [
                        new ScimAttributeDefinition(
                            "material",
                            ScimAttributeType.Complex,
                            multiValued: list,
                            mutability: ScimMutability.WriteOnly,
                            returned: ScimReturned.Never,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("value", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "issuer",
                                    ScimAttributeType.Text,
                                    caseExact: false,
                                    mutability: ScimMutability.Immutable),
                                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            ]),
                    ]));
        }

        internal ScimResourceSnapshot Assigned
        {
            get => field ?? throw new InvalidOperationException("Assigned is read before the scenario sets it.");
            private set;
        }

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<PutJourney> ArrangeAsync(
            bool list,
            PutStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new PutJourney(list, await ScimPrivateVault.OpenAsync(cancellationToken));
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal Task<ScimResourceSnapshot> ChangeIssuerAsync(
            CancellationToken cancellationToken
        ) => PutAsync(s_scope, ""","issuer":"another" """, "old", cancellationToken);

        internal Task<ScimResourceSnapshot> ClearIssuerAsync(
            CancellationToken cancellationToken
        ) => PutAsync(s_scope, ""","issuer":null """, "old", cancellationToken);

        internal Task<ScimResourceSnapshot> RepeatIssuerAsync(
            CancellationToken cancellationToken
        ) => PutAsync(s_scope, ""","issuer":"FIXTURE-INITIAL" """, "old", cancellationToken);

        internal Task<ScimResourceSnapshot> ChangeLabelAsync(
            CancellationToken cancellationToken
        ) => PutAsync(_limited, "", "changed", cancellationToken);

        internal Task<ScimResourceSnapshot> SubmitIssuerWithoutGrantAsync(
            CancellationToken cancellationToken
        ) => PutAsync(_limited, ""","issuer":"Fixture-Initial" """, "changed", cancellationToken);

        internal async Task<JsonElement> StoredOwnerAsync(
            CancellationToken cancellationToken
        )
        {
            var contents = await _vault.StoredAsync(
                new ScimCustomAttributeBinding(s_scope.TenantId, s_scope.SourceId, _id, Schema),
                cancellationToken);

            var field = contents["/material"];

            return _list
                ? field[0]
                : field;
        }

        internal Task<int> JournalCountAsync(
            CancellationToken cancellationToken
        ) => _vault.JournalCountAsync(cancellationToken);

        private async Task ReplayAsync(
            PutStep before,
            CancellationToken cancellationToken
        )
        {
            var original = await _vault.Writer.CreateAsync(s_scope, _type, Input("", "old"), cancellationToken);
            _id = ScimSqliteInventory.IdOf(original);
            Assigned = await PutAsync(s_scope, ""","issuer":"Fixture-Initial" """, "old", cancellationToken);
            if (before == PutStep.ChangeIssuer)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => ChangeIssuerAsync(cancellationToken));
            if (before == PutStep.ClearIssuer)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => ClearIssuerAsync(cancellationToken));
            if (before == PutStep.RepeatIssuer)
            {
                return;
            }

            await RepeatIssuerAsync(cancellationToken);
            if (before == PutStep.ChangeLabel)
            {
                return;
            }

            await ChangeLabelAsync(cancellationToken);
        }

        private Task<ScimResourceSnapshot> PutAsync(
            ScimProvisioningScope grant,
            string issuer,
            string label,
            CancellationToken cancellationToken
        ) => _vault.Writer.ReplaceAsync(grant, _type, _id, Input(issuer, label), null, cancellationToken);

        private ScimResourceInput Input(
            string issuer,
            string label
        )
        {
            var owner = $$$"""{"value":"key","label":"{{{label}}}"{{{issuer}}}}""";
            var value = _list
                ? "[" + owner + "]"
                : owner;

            return ScimResourceInputValidator.Parse(
                Encoding.UTF8.GetBytes("""{"schemas":["urn:example:asset"],"material":""" + value + "}"),
                _type);
        }
    }
}
