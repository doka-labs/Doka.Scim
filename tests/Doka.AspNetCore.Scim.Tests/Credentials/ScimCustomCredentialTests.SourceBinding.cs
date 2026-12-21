using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Fact]
    public async Task CreateAsync_WriterWithoutTheGrantForASubmittedPrivateChild_Returns403AndSealsNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BindingJourney.ArrangeAsync(
            BindingStep.CreateWithoutSecretGrant,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => journey.CreateWithoutSecretGrantAsync(cancellationToken));
        var rows = await journey.PrivateRowsAsync(cancellationToken);

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(403, error.Status);
        Assert.Empty(rows);
    }

    [Fact]
    public async Task CreateAsync_PrivateAssignmentsInAPrefixedStore_SealsThemBoundToTheirSourceWithoutReturningThem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BindingJourney.ArrangeAsync(BindingStep.Create, cancellationToken);

        // Act
        var created = await journey.CreateAsync(cancellationToken);
        var record = (await journey.PrivateRowsAsync(cancellationToken)).Single();
        var protection = journey.Protection;
        var foreignBinding = journey.SealedBinding() with { Source = "other" };
        var foreign = Record.Exception(() => protection.Unprotect(foreignBinding, record.Envelope));

        var initial = await journey.StoredAsync(cancellationToken);

        // Assert
        Assert.DoesNotContain("fake-", created.Resource.GetRawText(), StringComparison.Ordinal);
        Assert.False(created.Resource.TryGetProperty("secrets", out _));
        Assert.IsType<CryptographicException>(foreign);
        Assert.Equal(
            "fake-second",
            initial["/routes/1/pin"]
                .GetString());

        Assert.Equal(
            24,
            initial["/secrets"][0]
                .GetProperty("count")
                .GetInt32());
    }

    [Fact]
    public async Task PatchAsync_OwnerRemovedAndAnotherPinReplaced_KeepsEachPrivateValueWithItsSurvivingOwner()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BindingJourney.ArrangeAsync(BindingStep.Patch, cancellationToken);

        // Act
        var updated = await journey.PatchAsync(cancellationToken);
        var final = await journey.StoredAsync(cancellationToken);
        var attributes = await journey
            .Db
            .Set<ScimAttributeRecord>()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "second",
            updated
                .Resource
                .GetProperty("routes")[0]
                .GetProperty("name")
                .GetString());

        Assert.DoesNotContain("fake-", updated.Resource.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(
            "fake-updated",
            final["/routes/0/pin"]
                .GetString());

        Assert.False(final.ContainsKey("/routes/1/pin"));
        Assert.Equal(
            24,
            final["/secrets"][0]
                .GetProperty("count")
                .GetInt32());

        Assert.DoesNotContain(attributes, item => item.AttributePath.EndsWith("pin", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PatchAsync_WriterWithoutThePinGrantRemovesTheOwners_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BindingJourney.ArrangeAsync(
            BindingStep.RemoveRoutesWithoutPinGrant,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.RemoveRoutesWithoutPinGrantAsync(cancellationToken));

        // Assert
        var removed = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, removed.Status);
    }

    [Fact]
    public async Task DeleteAsync_ResourceWithPrivateAssignments_RemovesTheSealedRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BindingJourney.ArrangeAsync(BindingStep.Delete, cancellationToken);

        // Act
        await journey.DeleteAsync(cancellationToken);
        var rows = await journey.PrivateRowsAsync(cancellationToken);

        // Assert
        Assert.Empty(rows);
    }

    private enum BindingStep
    {
        CreateWithoutSecretGrant,
        Create,
        Patch,
        RemoveRoutesWithoutPinGrant,
        Delete,
    }

    private sealed class BindingJourney : IAsyncDisposable
    {
        private readonly ScimResourceInput _input = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:example:warehouse"],"routes":[{"name":"first","pin":"fake-first"},{"name":"second",
                "pin":"fake-second"}],"secrets":[{"count":24}]}
                """u8.ToArray(),
            s_type);

        private readonly ScimPrivateVault _vault;
        private string _id = string.Empty;

        private BindingJourney(
            ScimPrivateVault vault
        )
        {
            _vault = vault;
        }

        internal DbContext Db => _vault.Db;
        internal ScimCustomAttributeProtection Protection => _vault.Protection;

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<BindingJourney> ArrangeAsync(
            BindingStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new BindingJourney(await ScimPrivateVault.OpenAsync("Host_", null, cancellationToken));
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal ScimCustomAttributeBinding SealedBinding() => Binding(_id, s_type);

        internal Task<ScimResourceSnapshot> CreateWithoutSecretGrantAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.CreateAsync(
            s_scope.WithWritePolicy((_, field) => field != "secrets.count"),
            s_type,
            _input,
            cancellationToken);

        internal async Task<ScimResourceSnapshot> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var created = await _vault.Writer.CreateAsync(s_scope, s_type, _input, cancellationToken);
            _id = ScimSqliteInventory.IdOf(created);

            return created;
        }

        internal Task<ScimResourceSnapshot> PatchAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.PatchAsync(
            s_scope,
            s_type,
            _id,
            Operations(
                """
                {"op":"replace","path":"routes[name eq \"second\"].pin","value":"fake-updated"},
                {"op":"remove","path":"routes[name eq \"first\"]"}
                """,
                s_type),
            null,
            cancellationToken);

        internal Task<ScimResourceSnapshot> RemoveRoutesWithoutPinGrantAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.PatchAsync(
            s_scope.WithWritePolicy((_, field) => field != "routes.pin"),
            s_type,
            _id,
            Operations("""{"op":"remove","path":"routes"}""", s_type),
            null,
            cancellationToken);

        internal Task DeleteAsync(
            CancellationToken cancellationToken
        ) => _vault.Writer.DeleteAsync(s_scope, s_type, _id, null, cancellationToken);

        internal Task<List<ScimPrivateAttributeRecord>> PrivateRowsAsync(
            CancellationToken cancellationToken
        ) => _vault
            .Db
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        internal Task<Dictionary<string, JsonElement>> StoredAsync(
            CancellationToken cancellationToken
        ) => _vault.StoredAsync(SealedBinding(), cancellationToken);

        private async Task ReplayAsync(
            BindingStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == BindingStep.CreateWithoutSecretGrant)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateWithoutSecretGrantAsync(cancellationToken));
            if (before == BindingStep.Create)
            {
                return;
            }

            await CreateAsync(cancellationToken);
            if (before == BindingStep.Patch)
            {
                return;
            }

            await PatchAsync(cancellationToken);
            if (before == BindingStep.RemoveRoutesWithoutPinGrant)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => RemoveRoutesWithoutPinGrantAsync(cancellationToken));
        }
    }
}
