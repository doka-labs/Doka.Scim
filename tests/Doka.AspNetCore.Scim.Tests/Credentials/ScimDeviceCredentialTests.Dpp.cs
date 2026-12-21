using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    private const string OffCurve = "MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgADAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAE=";

    [Fact]
    public async Task CreateAsync_DppBootstrapKeyOffTheCurve_ThrowsInvalidValueAndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var protection = Protection();

        // Act
        var error = await Record.ExceptionAsync(() => Store(inventory.Db, protection)
            .CreateAsync(s_scope, s_type, DppBody(OffCurve), cancellationToken));

        await using var db = new DbContext(inventory.Options);
        var resources = await db
            .Set<ScimResourceRecord>()
            .ToListAsync(cancellationToken);

        var credentials = await db
            .Set<ScimDeviceCredentialRecord>()
            .ToListAsync(cancellationToken);

        var journal = await db
            .Set<ScimJournalEntry>()
            .ToListAsync(cancellationToken);

        // Assert
        var invalid = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, invalid.Status);
        Assert.Equal("invalidValue", invalid.ScimType);
        Assert.Empty(resources);
        Assert.Empty(credentials);
        Assert.Empty(journal);
    }

    [Fact]
    public async Task PatchAsync_DppBootstrapKeyOffTheCurveAfterAnOrdinaryEdit_ThrowsInvalidValueAndRollsBackBothEdits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var protection = Protection();
        await ScimSqliteInventory.ArrangeRefusalAsync(() => Store(inventory.Db, protection)
            .CreateAsync(s_scope, s_type, DppBody(OffCurve), cancellationToken));

        string id;
        byte[] ciphertext;
        await using (var creating = new DbContext(inventory.Options))
        {
            var added = await Store(creating, protection)
                .CreateAsync(s_scope, s_type, DppBody(Bootstrap), cancellationToken);

            id = ScimSqliteInventory.IdOf(added);
            ciphertext = await CiphertextAsync(creating, cancellationToken);
        }

        var patch = Operations(
            $$"""
            {"op":"replace","path":"displayName","value":"uncommitted"},
            {"op":"replace","path":"{{Dpp}}:bootstrapKey","value":"{{OffCurve}}"}
            """,
            s_type);

        await using var patching = new DbContext(inventory.Options);
        await using var reading = new DbContext(inventory.Options);

        // Act
        var failure = await Record.ExceptionAsync(() => Store(patching, protection)
            .PatchAsync(s_scope, s_type, id, patch, null, cancellationToken));

        var restored = await Store(reading, protection)
            .GetAsync(s_scope, s_type, id, cancellationToken);

        var journal = await reading
            .Set<ScimJournalEntry>()
            .ToListAsync(cancellationToken);

        var kept = await CiphertextAsync(reading, cancellationToken);

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidValue", error.ScimType);
        Assert.NotNull(restored);
        Assert.Equal(1, restored.Revision);
        Assert.DoesNotContain("uncommitted", restored.Resource.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("bootstrapKey", restored.Resource.GetRawText(), StringComparison.Ordinal);
        Assert.Single(journal);
        Assert.Equal(ciphertext, kept);
    }

    [Fact]
    public async Task CreateAsync_WriterWithoutTheBootstrapKeyGrant_Returns403AndSealsNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var service = Store(inventory.Db, Protection());

        // Act
        var error = await Record.ExceptionAsync(() => CreateWithoutKeyGrantAsync(service, cancellationToken));
        var rows = await SealedRowsAsync(inventory.Db, cancellationToken);

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, denied.Status);
        Assert.Empty(rows);
    }

    [Fact]
    public async Task CreateAsync_DppBootstrapKey_SealsTheKeyForItsFieldWithoutReturningIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var protection = Protection();
        var service = Store(inventory.Db, protection);
        await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateWithoutKeyGrantAsync(service, cancellationToken));

        // Act
        var resource = await service.CreateAsync(s_scope, s_type, DppBody(Bootstrap), cancellationToken);
        var ciphertext = await CiphertextAsync(inventory.Db, cancellationToken);

        // Assert
        Assert.DoesNotContain(Bootstrap, resource.Resource.GetRawText(), StringComparison.Ordinal);
        var binding = new ScimDeviceCredentialBinding(
            "tenant",
            "network",
            ScimSqliteInventory.IdOf(resource),
            Dpp,
            "bootstrapKey");

        Assert.Equal(Bootstrap, JsonSerializer.Deserialize<string>(protection.Unprotect(binding, ciphertext)));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("resource")]
    [InlineData("attribute")]
    public async Task Unprotect_BindingDiffersFromTheSealedField_ThrowsCryptographicException(
        string component
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var protection = Protection();
        var service = Store(inventory.Db, protection);
        await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateWithoutKeyGrantAsync(service, cancellationToken));
        var resource = await service.CreateAsync(s_scope, s_type, DppBody(Bootstrap), cancellationToken);
        var ciphertext = await CiphertextAsync(inventory.Db, cancellationToken);
        var binding = new ScimDeviceCredentialBinding(
            "tenant",
            "network",
            ScimSqliteInventory.IdOf(resource),
            Dpp,
            "bootstrapKey");

        var other = component switch
        {
            "source" => binding with { SourceId = "other" },
            "resource" => binding with { ResourceId = "other" },
            "attribute" => binding with { Attribute = "irk" },
            _ => throw new ArgumentOutOfRangeException(nameof(component)),
        };

        // Act
        var error = Record.Exception(() => protection.Unprotect(other, ciphertext));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public async Task PatchAsync_UnrelatedFieldOfADeviceWithASealedKey_KeepsTheCiphertextInANewRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var service = Store(inventory.Db, Protection());
        await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateWithoutKeyGrantAsync(service, cancellationToken));
        var resource = await service.CreateAsync(s_scope, s_type, DppBody(Bootstrap), cancellationToken);
        var ciphertext = await CiphertextAsync(inventory.Db, cancellationToken);

        // Act
        var changed = await RenameAsync(service, ScimSqliteInventory.IdOf(resource), cancellationToken);
        var kept = await CiphertextAsync(inventory.Db, cancellationToken);

        // Assert
        Assert.Equal(2, changed.Revision);
        Assert.False(
            changed
                .Resource
                .GetProperty(Dpp)
                .TryGetProperty("bootstrapKey", out _));

        Assert.Equal(ciphertext, kept);
    }

    [Fact]
    public async Task DeleteAsync_DeviceWithASealedKey_RemovesTheSealedRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var service = Store(inventory.Db, Protection());
        await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateWithoutKeyGrantAsync(service, cancellationToken));
        var resource = await service.CreateAsync(s_scope, s_type, DppBody(Bootstrap), cancellationToken);
        var id = ScimSqliteInventory.IdOf(resource);
        await RenameAsync(service, id, cancellationToken);

        // Act
        await service.DeleteAsync(s_scope, s_type, id, null, cancellationToken);
        var rows = await SealedRowsAsync(inventory.Db, cancellationToken);

        // Assert
        Assert.Empty(rows);
    }

    private static ScimResourceInput DppBody(
        string bootstrapKey
    ) => Body(
        Dpp,
        new
        {
            dppVersion = 2,
            bootstrapKey,
        });

    private static Task<ScimResourceSnapshot> CreateWithoutKeyGrantAsync(
        EfScimStore<DbContext> service,
        CancellationToken cancellationToken
    ) => service.CreateAsync(
        s_scope.WithWritePolicy((_, field) => field != "bootstrapKey"),
        s_type,
        DppBody(Bootstrap),
        cancellationToken);

    private static Task<ScimResourceSnapshot> RenameAsync(
        EfScimStore<DbContext> service,
        string id,
        CancellationToken cancellationToken
    ) => service.PatchAsync(
        s_scope,
        s_type,
        id,
        Operations("""{"op":"replace","path":"displayName","value":"renamed"}""", s_type),
        null,
        cancellationToken);
}
