namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    private const string OutOfBand = "urn:ietf:params:scim:schemas:extension:pairingOOB:2.0:Device";

    [Fact]
    public async Task CreateAsync_OutOfBandPairingWithThreeSecrets_SealsEachSecretInItsOwnRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await using var device = await PairedDevice.CreateAsync(OutOfBand, OutOfBandSecrets(), cancellationToken);
        var sealedRows = await device.CiphertextsAsync(cancellationToken);

        // Assert
        Assert.Equal(3, sealedRows.Count);
    }

    [Fact]
    public async Task PatchAsync_WriterGrantedOnlyTheKeyRotatesIt_ChangesOnlyTheCiphertextOfTheKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await RotationJourney.ArrangeAsync(RotationStep.Rotate, cancellationToken);

        // Act
        var updated = await journey.RotateAsync(cancellationToken);
        var after = await journey.Device.CiphertextsAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Device.Created.Revision + 1, updated.Revision);
        Assert.NotEqual(journey.Before["key"], after["key"]);
        Assert.Equal(journey.Before["randomNumber"], after["randomNumber"]);
        Assert.Equal(journey.Before["confirmationNumber"], after["confirmationNumber"]);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("randomNumber")]
    public async Task PatchAsync_RequiredOutOfBandSecretRemoved_Returns400Mutability(
        string required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await RotationJourney.ArrangeAsync(RotationStep.RemoveRequired, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.RemoveAsync(s_scope, required, cancellationToken));

        // Assert
        var requiredField = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, requiredField.Status);
        Assert.Equal("mutability", requiredField.ScimType);
    }

    [Fact]
    public async Task GetAsync_ReaderGrantedOnlyTheConfirmationNumber_ReturnsOnlyThatSecret()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await RotationJourney.ArrangeAsync(RotationStep.ReadLimited, cancellationToken);

        // Act
        var limited = await journey.ReadLimitedAsync(cancellationToken);

        // Assert
        var visible = Assert
            .IsType<ScimResourceSnapshot>(limited, exactMatch: false)
            .Resource
            .GetProperty(Ble)
            .GetProperty(OutOfBand);

        Assert.False(visible.TryGetProperty("key", out _));
        Assert.False(visible.TryGetProperty("randomNumber", out _));
        Assert.Equal(
            0,
            visible
                .GetProperty("confirmationNumber")
                .GetInt32());
    }

    [Fact]
    public async Task PatchAsync_WriterGrantedOnlyTheKeyRemovesAnotherSecret_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await RotationJourney.ArrangeAsync(
            RotationStep.RemoveWithoutGrant,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.RemoveAsync(
            RotationJourney.KeyOnly(),
            "confirmationNumber",
            cancellationToken));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, denied.Status);
    }

    [Fact]
    public async Task PatchAsync_OptionalOutOfBandSecretRemoved_DeletesOnlyItsSealedRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await RotationJourney.ArrangeAsync(RotationStep.Remove, cancellationToken);

        // Act
        var removed = await journey.RemoveAsync(s_scope, "confirmationNumber", cancellationToken);
        var remaining = await journey.Device.CiphertextsAsync(cancellationToken);
        journey.Device.Db.ChangeTracker.Clear();
        var current = await journey.Device.GetAsync(s_scope, cancellationToken);

        // Assert
        Assert.Equal(journey.Updated.Revision + 1, removed.Revision);
        Assert.Equal(2, remaining.Count);
        Assert.Equal(journey.After["key"], remaining["key"]);
        Assert.Equal(journey.Before["randomNumber"], remaining["randomNumber"]);
        var oob = Assert
            .IsType<ScimResourceSnapshot>(current, exactMatch: false)
            .Resource
            .GetProperty(Ble)
            .GetProperty(OutOfBand);

        Assert.Equal(
            "sample",
            oob
                .GetProperty("key")
                .GetString());

        Assert.Equal(
            7,
            oob
                .GetProperty("randomNumber")
                .GetInt32());

        Assert.False(oob.TryGetProperty("confirmationNumber", out _));
    }

    private static object OutOfBandSecrets() => new
    {
        key = "Sample",
        randomNumber = 7,
        confirmationNumber = 0,
    };

    private enum RotationStep
    {
        Rotate,
        RemoveRequired,
        ReadLimited,
        RemoveWithoutGrant,
        Remove,
    }

    private sealed class RotationJourney : IAsyncDisposable
    {
        private RotationJourney(
            PairedDevice device
        )
        {
            Device = device;
        }

        internal PairedDevice Device { get; }
        internal Dictionary<string, byte[]> Before { get; private set; } = [];
        internal Dictionary<string, byte[]> After { get; private set; } = [];

        internal ScimResourceSnapshot Updated
        {
            get => field ?? throw new InvalidOperationException("Updated is read before the scenario sets it.");
            private set;
        }

        public ValueTask DisposeAsync() => Device.DisposeAsync();

        internal static ScimProvisioningScope KeyOnly()
            => s_scope.WithWritePolicy((schema, field) => schema == OutOfBand && field == "key");

        internal static async Task<RotationJourney> ArrangeAsync(
            RotationStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new RotationJourney(
                await PairedDevice.CreateAsync(OutOfBand, OutOfBandSecrets(), cancellationToken));

            journey.Before = await journey.Device.CiphertextsAsync(cancellationToken);
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal async Task<ScimResourceSnapshot> RotateAsync(
            CancellationToken cancellationToken
        )
        {
            Updated = await Device.PatchAsync(
                KeyOnly(),
                $$"""{"op":"replace","path":"{{OutOfBand}}:key","value":"sample"}""",
                cancellationToken);

            After = await Device.CiphertextsAsync(cancellationToken);

            return Updated;
        }

        internal Task<ScimResourceSnapshot> RemoveAsync(
            ScimProvisioningScope grant,
            string attribute,
            CancellationToken cancellationToken
        ) => Device.PatchAsync(grant, $$"""{"op":"remove","path":"{{OutOfBand}}:{{attribute}}"}""", cancellationToken);

        internal Task<ScimResourceSnapshot?> ReadLimitedAsync(
            CancellationToken cancellationToken
        ) => Device.GetAsync(
            s_scope.WithReadPolicy((schema, field) => schema != OutOfBand || field == "confirmationNumber"),
            cancellationToken);

        private async Task ReplayAsync(
            RotationStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == RotationStep.Rotate)
            {
                return;
            }

            await RotateAsync(cancellationToken);
            if (before == RotationStep.RemoveRequired)
            {
                return;
            }

            foreach (var required in new[] { "key", "randomNumber" })
            {
                await ScimSqliteInventory.ArrangeRefusalAsync(() => RemoveAsync(s_scope, required, cancellationToken));
            }

            if (before == RotationStep.ReadLimited)
            {
                return;
            }

            await ReadLimitedAsync(cancellationToken);
            if (before == RotationStep.RemoveWithoutGrant)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => RemoveAsync(
                KeyOnly(),
                "confirmationNumber",
                cancellationToken));
        }
    }
}
