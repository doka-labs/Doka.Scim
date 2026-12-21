using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Theory]
    [InlineData(false, "EQ")]
    [InlineData(true, "eq")]
    public async Task PatchAsync_AddOfAPrivateValueEqualUnderItsSchema_KeepsRevisionJournalAndEnvelope(
        bool caseExact,
        string supplied
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = CodeType(caseExact);
        await using var vault = await ScimPrivateVault.OpenAsync(cancellationToken);
        var created = await vault.Writer.CreateAsync(s_scope, type, CodeInput(type), cancellationToken);
        var id = ScimSqliteInventory.IdOf(created);
        await using var observer = new DbContext(vault.Options);
        var original = await EnvelopeAsync(observer, cancellationToken);

        // Act
        var result = await vault.Writer.PatchAsync(s_scope, type, id, AddCode(supplied, type), null, cancellationToken);
        var journal = await observer
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        var envelope = await EnvelopeAsync(observer, cancellationToken);

        // Assert
        Assert.Equal(created.Revision, result.Revision);
        Assert.Equal(1, journal);
        Assert.True(original.SequenceEqual(envelope));
        using var stored = JsonDocument.Parse(vault.Protection.Unprotect(Binding(id, type), envelope));
        Assert.Equal(
            "eq",
            stored
                .RootElement
                .GetProperty("/code")
                .GetString());

        Assert.False(result.Resource.TryGetProperty("code", out _));
    }

    [Fact]
    public async Task PatchAsync_AddOfAPrivateValueDifferingUnderItsSchema_StoresTheValueInANewRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = CodeType(true);
        await using var vault = await ScimPrivateVault.OpenAsync(cancellationToken);
        var created = await vault.Writer.CreateAsync(s_scope, type, CodeInput(type), cancellationToken);
        var id = ScimSqliteInventory.IdOf(created);
        await using var observer = new DbContext(vault.Options);
        var original = await EnvelopeAsync(observer, cancellationToken);

        // Act
        var result = await vault.Writer.PatchAsync(s_scope, type, id, AddCode("EQ", type), null, cancellationToken);
        var journal = await observer
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        var envelope = await EnvelopeAsync(observer, cancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, result.Revision);
        Assert.Equal(2, journal);
        Assert.False(original.SequenceEqual(envelope));
        using var stored = JsonDocument.Parse(vault.Protection.Unprotect(Binding(id, type), envelope));
        Assert.Equal(
            "EQ",
            stored
                .RootElement
                .GetProperty("/code")
                .GetString());

        Assert.False(result.Resource.TryGetProperty("code", out _));
    }

    private static ScimResourceTypeDefinition CodeType(
        bool caseExact
    ) => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "code",
                    ScimAttributeType.Text,
                    caseExact: caseExact,
                    returned: ScimReturned.Never),
            ]));

    private static ScimResourceInput CodeInput(
        ScimResourceTypeDefinition type
    ) => ScimResourceInputValidator.Parse("""{"schemas":["urn:example:asset"],"code":"eq"}"""u8.ToArray(), type);

    private static ImmutableArray<ScimPatchOperation> AddCode(
        string supplied,
        ScimResourceTypeDefinition type
    ) => ScimPatchParser.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "add",
                        path = "code",
                        value = supplied,
                    },
                },
            }),
        type);

    private static async Task<byte[]> EnvelopeAsync(
        DbContext observer,
        CancellationToken cancellationToken
    ) => (await observer
        .Set<ScimPrivateAttributeRecord>()
        .AsNoTracking()
        .SingleAsync(cancellationToken)).Envelope;
}
