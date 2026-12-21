namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Fact]
    public async Task CreateAsync_UniquePrivateValueWithoutAUniquenessAuthority_Returns503AndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyJourney.ArrangeAsync(
            PolicyStep.CreateUniqueWithoutAuthority,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.CreateUniqueAsync(cancellationToken));
        var resources = await journey
            .Db
            .Set<ScimResourceRecord>()
            .ToListAsync(cancellationToken);

        // Assert
        var unavailable = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, unavailable.Status);
        Assert.Empty(resources);
    }

    [Fact]
    public async Task CreateAsync_NeverReturnedFields_OmitsThemFromTheRepresentation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyJourney.ArrangeAsync(PolicyStep.Create, cancellationToken);

        // Act
        var first = await journey.CreateAsync(cancellationToken);

        // Assert
        Assert.False(first.Resource.TryGetProperty("privateNote", out _));
    }

    [Fact]
    public async Task ReplaceAsync_PutPolicyPreservesTheOmittedPrivateField_KeepsTheStoredValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyJourney.ArrangeAsync(
            PolicyStep.OmitUnderPreservingPolicy,
            cancellationToken);

        // Act
        await journey.OmitUnderPreservingPolicyAsync(cancellationToken);
        var stored = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "internal",
            stored["/privateNote"]
                .GetString());
    }

    [Fact]
    public async Task ReplaceAsync_ImmutablePrivateFieldGivenAnotherValue_ThrowsMutabilityError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyJourney.ArrangeAsync(PolicyStep.ChangeIdentity, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ChangeIdentityAsync(cancellationToken));

        // Assert
        var invalid = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", invalid.ScimType);
    }

    [Fact]
    public async Task ReplaceAsync_ImmutablePrivateFieldRepeatedInAnotherCase_KeepsTheIdentityAndRemovesTheOmittedNote()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyJourney.ArrangeAsync(PolicyStep.RepeatIdentity, cancellationToken);

        // Act
        await journey.RepeatIdentityAsync(cancellationToken);
        var retained = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.False(retained.ContainsKey("/privateNote"));
        Assert.Equal(
            "owner",
            retained["/privateIdentity"]
                .GetString());
    }

    [Fact]
    public async Task ReplaceAsync_PutPolicySuppliesAValueForTheOmittedPrivateField_StoresTheSuppliedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyJourney.ArrangeAsync(PolicyStep.OmitUnderPresetPolicy, cancellationToken);

        // Act
        await journey.OmitUnderPresetPolicyAsync(cancellationToken);
        var stored = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "supplied",
            stored["/privateNote"]
                .GetString());
    }

    [Fact]
    public async Task ReplaceAsync_PrivateFieldExplicitlyClearedUnderAPresetPolicy_RemovesTheStoredValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyJourney.ArrangeAsync(
            PolicyStep.ClearUnderPresetPolicy,
            cancellationToken);

        // Act
        await journey.ClearUnderPresetPolicyAsync(cancellationToken);
        var stored = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.False(stored.ContainsKey("/privateNote"));
    }

    private enum PolicyStep
    {
        CreateUniqueWithoutAuthority,
        Create,
        OmitUnderPreservingPolicy,
        ChangeIdentity,
        RepeatIdentity,
        OmitUnderPresetPolicy,
        ClearUnderPresetPolicy,
    }

    private sealed class PolicyJourney : IAsyncDisposable
    {
        private readonly ScimProvisioningScope _preserve = new(
            s_scope.TenantId,
            s_scope.SourceId,
            s_scope.ActorId,
            putPolicy: new ScimPutPolicy(s_type, "policy-1", [new ScimPutRule(s_type.BaseSchema.Id, "privateNote")]));

        private readonly ScimProvisioningScope _preset = new(
            s_scope.TenantId,
            s_scope.SourceId,
            s_scope.ActorId,
            putPolicy: new ScimPutPolicy(
                s_type,
                "policy-2",
                [new ScimPutRule(s_type.BaseSchema.Id, "privateNote", JsonSerializer.SerializeToElement("supplied"))]));

        private readonly ScimPrivateVault _vault;
        private string _id = string.Empty;

        private PolicyJourney(
            ScimPrivateVault vault
        )
        {
            _vault = vault;
        }

        internal DbContext Db => _vault.Db;

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<PolicyJourney> ArrangeAsync(
            PolicyStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new PolicyJourney(await ScimPrivateVault.OpenAsync(cancellationToken));
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal Task<ScimResourceSnapshot> CreateUniqueAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.CreateAsync(s_scope, s_type, Input(",\"privateUnique\":\"sensitive\""), cancellationToken);

        internal async Task<ScimResourceSnapshot> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var first = await _vault.Writer.CreateAsync(
                s_scope,
                s_type,
                Input(",\"privateNote\":\"internal\",\"privateIdentity\":\"owner\""),
                cancellationToken);

            _id = ScimSqliteInventory.IdOf(first);

            return first;
        }

        internal Task<ScimResourceSnapshot> OmitUnderPreservingPolicyAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(_preserve, "", cancellationToken);

        internal Task<ScimResourceSnapshot> ChangeIdentityAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(s_scope, ",\"privateIdentity\":\"changed\"", cancellationToken);

        internal Task<ScimResourceSnapshot> RepeatIdentityAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(s_scope, ",\"privateIdentity\":\"OWNER\"", cancellationToken);

        internal Task<ScimResourceSnapshot> OmitUnderPresetPolicyAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(_preset, "", cancellationToken);

        internal Task<ScimResourceSnapshot> ClearUnderPresetPolicyAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(_preset, ",\"privateNote\":null", cancellationToken);

        internal Task<Dictionary<string, JsonElement>> StoredAsync(
            CancellationToken cancellationToken
        ) => _vault.StoredAsync(Binding(_id, s_type), cancellationToken);

        private static ScimResourceInput Input(
            string fields
        ) => ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes("{\"schemas\":[\"urn:example:warehouse\"]" + fields + "}"),
            s_type);

        private async Task ReplayAsync(
            PolicyStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == PolicyStep.CreateUniqueWithoutAuthority)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateUniqueAsync(cancellationToken));
            if (before == PolicyStep.Create)
            {
                return;
            }

            await CreateAsync(cancellationToken);
            if (before == PolicyStep.OmitUnderPreservingPolicy)
            {
                return;
            }

            await OmitUnderPreservingPolicyAsync(cancellationToken);
            if (before == PolicyStep.ChangeIdentity)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => ChangeIdentityAsync(cancellationToken));
            if (before == PolicyStep.RepeatIdentity)
            {
                return;
            }

            await RepeatIdentityAsync(cancellationToken);
            if (before == PolicyStep.OmitUnderPresetPolicy)
            {
                return;
            }

            await OmitUnderPresetPolicyAsync(cancellationToken);
        }

        private Task<ScimResourceSnapshot> ReplaceAsync(
            ScimProvisioningScope grant,
            string fields,
            CancellationToken cancellationToken
        ) => _vault.Writer.ReplaceAsync(grant, s_type, _id, Input(fields), null, cancellationToken);
    }
}
