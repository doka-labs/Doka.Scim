namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Fact]
    public async Task CreateAsync_ServerUniquePrivateValueRepeatedInAnotherCase_Returns409Uniqueness()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = UniqueType();
        await using var vault = await ScimPrivateVault.OpenAsync(string.Empty, new ClaimAuthority(), cancellationToken);
        await vault.Writer.CreateAsync(s_scope, type, UniqueInput(type, "Account-A", 24), cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => vault.Writer.CreateAsync(
            s_scope,
            type,
            UniqueInput(type, "ACCOUNT-a", 25),
            cancellationToken));

        // Assert
        var duplicate = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, duplicate.Status);
        Assert.Equal("uniqueness", duplicate.ScimType);
    }

    [Fact]
    public async Task CreateAsync_GloballyUniquePrivateValueRepeatedInAnotherSource_ThrowsUniquenessError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = UniqueType();
        await using var vault = await ScimPrivateVault.OpenAsync(string.Empty, new ClaimAuthority(), cancellationToken);
        await vault.Writer.CreateAsync(s_scope, type, UniqueInput(type, "Account-A", 24), cancellationToken);
        await ScimSqliteInventory.ArrangeRefusalAsync(() => vault.Writer.CreateAsync(
            s_scope,
            type,
            UniqueInput(type, "ACCOUNT-a", 25),
            cancellationToken));

        // Act
        var error = await Record.ExceptionAsync(() => vault.Writer.CreateAsync(
            AlternateSource(),
            type,
            UniqueInput(type, "different", 24),
            cancellationToken));

        // Assert
        var global = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("uniqueness", global.ScimType);
    }

    [Fact]
    public async Task CreateAsync_PrivateValuesReleasedByDeletingTheirResource_AcceptsTheClaimsWithoutPlainIndexRows()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = UniqueType();
        await using var vault = await ScimPrivateVault.OpenAsync(string.Empty, new ClaimAuthority(), cancellationToken);
        var first = await vault.Writer.CreateAsync(
            s_scope,
            type,
            UniqueInput(type, "Account-A", 24),
            cancellationToken);

        await ScimSqliteInventory.ArrangeRefusalAsync(() => vault.Writer.CreateAsync(
            s_scope,
            type,
            UniqueInput(type, "ACCOUNT-a", 25),
            cancellationToken));

        await ScimSqliteInventory.ArrangeRefusalAsync(() => vault.Writer.CreateAsync(
            AlternateSource(),
            type,
            UniqueInput(type, "different", 24),
            cancellationToken));

        await vault.Writer.CreateAsync(AlternateSource(), type, UniqueInput(type, "ACCOUNT-A", 25), cancellationToken);

        await vault.Writer.DeleteAsync(s_scope, type, ScimSqliteInventory.IdOf(first), null, cancellationToken);

        // Act
        await vault.Writer.CreateAsync(s_scope, type, UniqueInput(type, "account-a", 24), cancellationToken);
        var resources = await vault
            .Db
            .Set<ScimResourceRecord>()
            .CountAsync(cancellationToken);

        var attributes = await vault
            .Db
            .Set<ScimAttributeRecord>()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(2, resources);
        Assert.DoesNotContain(attributes, x => x.AttributePath is "serial" or "tracking.number");
    }

    private static ScimProvisioningScope AlternateSource() => new(s_scope.TenantId, "alternate", s_scope.ActorId);

    private static ScimResourceTypeDefinition UniqueType() => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "serial",
                    ScimAttributeType.Text,
                    caseExact: false,
                    returned: ScimReturned.Never,
                    uniqueness: ScimUniqueness.Server),
                new ScimAttributeDefinition(
                    "tracking",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "number",
                            ScimAttributeType.WholeNumber,
                            mutability: ScimMutability.WriteOnly,
                            returned: ScimReturned.Never,
                            uniqueness: ScimUniqueness.Global),
                    ]),
            ]));

    private static ScimResourceInput UniqueInput(
        ScimResourceTypeDefinition type,
        string serial,
        int number
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                serial,
                tracking = new
                {
                    label = "case",
                    number,
                },
            }),
        type);
}
