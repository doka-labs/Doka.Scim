using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Projection;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    private const string PairingPassKey = "urn:ietf:params:scim:schemas:extension:pairingPassKey:2.0:Device";

    [Fact]
    public async Task Apply_ProjectionSelectingThePassKey_ReturnsTheKeyUnderItsPairingNamespace()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await PairedDevice.CreateAsync(
            PairingPassKey,
            new { key = 123456 },
            cancellationToken);

        var stored = await device.GetAsync(s_scope, cancellationToken);
        var selected = new ScimResourceProjection(s_type, _ => true, (_, _) => true, [PairingPassKey + ":key"]);

        // Act
        var projected = selected.Apply(
            Assert.IsType<ScimResourceSnapshot>(stored, exactMatch: false)
                .Resource);

        // Assert
        Assert.Equal(
            123456,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(projected[Ble], exactMatch: false)[PairingPassKey],
                            exactMatch: false)["key"],
                    exactMatch: false)
                .GetValue<int>());
    }

    [Fact]
    public async Task SearchAsync_CallerMayReadThePassKey_ReturnsTheKeyUnderItsPairingNamespace()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await PairedDevice.CreateAsync(
            PairingPassKey,
            new { key = 123456 },
            cancellationToken);

        var search = device.Search();

        // Act
        var page = await search.SearchAsync(PassKeyRequest(device.Id), cancellationToken);

        // Assert
        var allowed = Assert.Single(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false));

        Assert.Equal(
            123456,
            allowed
                .Resource
                .GetProperty(Ble)
                .GetProperty(PairingPassKey)
                .GetProperty("key")
                .GetInt32());
    }

    [Fact]
    public async Task SearchAsync_CallerMayNotReadTheKeyField_OmitsTheKeyAndItsPairingNamespace()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await PairedDevice.CreateAsync(
            PairingPassKey,
            new { key = 123456 },
            cancellationToken);

        var search = device.Search();
        var request = PassKeyRequest(device.Id);
        await search.SearchAsync(request, cancellationToken);

        // Act
        var page = await search.SearchAsync(
            request with { CanReadField = (_, field) => field != "key" },
            cancellationToken);

        // Assert
        var hidden = Assert.Single(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false));

        var bluetooth = hidden.Resource.GetProperty(Ble);
        Assert.Equal(
            PairingPassKey,
            Assert
                .Single(
                    bluetooth
                        .GetProperty("pairingMethods")
                        .EnumerateArray())
                .GetString());

        Assert.False(bluetooth.TryGetProperty(PairingPassKey, out _));
        Assert.False(bluetooth.TryGetProperty("key", out _));
        Assert.False(hidden.Resource.TryGetProperty(PairingPassKey, out _));
        Assert.False(hidden.Resource.TryGetProperty("key", out _));
    }

    [Fact]
    public async Task PatchAsync_WriterWithoutThePassKeyGrant_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PassKeyJourney.ArrangeAsync(PassKeyStep.PatchWithoutGrant, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.PatchWithoutGrantAsync(cancellationToken));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, denied.Status);
    }

    [Fact]
    public async Task PatchAsync_PassKeyReplacedByZero_SealsTheNewKeyInANewRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PassKeyJourney.ArrangeAsync(PassKeyStep.Patch, cancellationToken);

        // Act
        var changed = await journey.PatchAsync(cancellationToken);
        var cipher = await CiphertextAsync(journey.Device.Db, cancellationToken);

        // Assert
        Assert.Equal(journey.Device.Created.Revision + 1, changed.Revision);
        var binding = new ScimDeviceCredentialBinding(
            s_scope.TenantId,
            s_scope.SourceId,
            journey.Device.Id,
            PassKey,
            "key");

        Assert.Equal(0, JsonSerializer.Deserialize<int>(journey.Device.Sealing.Unprotect(binding, cipher)));
    }

    [Fact]
    public async Task PatchAsync_PassKeyReplacementRepeated_KeepsRevisionAndCiphertext()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PassKeyJourney.ArrangeAsync(PassKeyStep.Repeat, cancellationToken);

        // Act
        var repeated = await journey.PatchAsync(cancellationToken);
        var cipher = await CiphertextAsync(journey.Device.Db, cancellationToken);

        // Assert
        Assert.Equal(journey.Changed.Revision, repeated.Revision);
        Assert.Equal(journey.Cipher, cipher);
    }

    [Fact]
    public async Task PatchAsync_PassKeyZeroReplacedByNegativeZero_KeepsTheRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PassKeyJourney.ArrangeAsync(PassKeyStep.PatchNegativeZero, cancellationToken);

        // Act
        var negativeZero = await journey.PatchNegativeZeroAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Changed.Revision, negativeZero.Revision);
    }

    [Theory]
    [InlineData("replace", "null", "mutability")]
    [InlineData("remove", "", "mutability")]
    [InlineData("replace", "1000000", "invalidValue")]
    [InlineData("replace", "\"000042\"", "invalidValue")]
    public async Task PatchAsync_PassKeyClearedRemovedOrOutOfRangeAfterAValidEdit_Returns400AndKeepsTheSealedKey(
        string operation,
        string value,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PassKeyJourney.ArrangeAsync(PassKeyStep.Reject, cancellationToken);
        var second = operation == "remove"
            ? $$"""{"op":"remove","path":"{{PassKey}}:key"}"""
            : PassKeyJourney.Replace(value);

        // Act
        var error = await Record.ExceptionAsync(() => journey.Device.PatchAsync(
            s_scope,
            PassKeyJourney.Replace("42") + "," + second,
            cancellationToken));

        var cipher = await CiphertextAsync(journey.Device.Db, cancellationToken);
        var journal = await journey
            .Device
            .Db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        journey.Device.Db.ChangeTracker.Clear();
        var current = await journey.Device.GetAsync(s_scope, cancellationToken);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejected.Status);
        Assert.Equal(expected, rejected.ScimType);
        Assert.Equal(journey.Cipher, cipher);
        Assert.Equal(2, journal);
        Assert.Equal(
            0,
            Assert
                .IsType<ScimResourceSnapshot>(current, exactMatch: false)
                .Resource
                .GetProperty(Ble)
                .GetProperty(PassKey)
                .GetProperty("key")
                .GetInt32());
    }

    [Theory]
    [InlineData("replace", "null")]
    [InlineData("remove", "")]
    public async Task PatchAsync_PassKeyRemovedOrClearedBeforeAValidEdit_Returns400MutabilityAndKeepsTheSealedKey(
        string operation,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PassKeyJourney.ArrangeAsync(PassKeyStep.Reject, cancellationToken);
        var first = operation == "remove"
            ? $$"""{"op":"remove","path":"{{PassKey}}:key"}"""
            : PassKeyJourney.Replace(value);

        // Act
        var error = await Record.ExceptionAsync(() => journey.Device.PatchAsync(
            s_scope,
            first + "," + $$"""{"op":"add","path":"{{PassKey}}:key","value":42}""",
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (rejected.Status, rejected.ScimType));
        Assert.Equal(journey.Cipher, await CiphertextAsync(journey.Device.Db, cancellationToken));
        Assert.Equal(
            2,
            await journey
                .Device
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private static ScimIdentitySearchRequest PassKeyRequest(
        string id
    ) => new(
        s_scope,
        s_type,
        null,
        null,
        false,
        1,
        100,
        true,
        null,
        (_, _) => true,
        [id],
        CanReadSchema: _ => true);

    private enum PassKeyStep
    {
        PatchWithoutGrant,
        Patch,
        Repeat,
        PatchNegativeZero,
        Reject,
    }

    private sealed class PairedDevice : IAsyncDisposable
    {
        private readonly ScimDeviceCredentialStore _credentials;
        private readonly ScimSqliteInventory _inventory;
        private readonly EfScimStore<DbContext> _writer;

        private PairedDevice(
            ScimSqliteInventory inventory
        )
        {
            _inventory = inventory;
            _credentials = new ScimDeviceCredentialStore(Sealing, disclosure: new CredentialReader());
            _writer = Store(inventory.Db, _credentials);
        }

        internal ScimDeviceCredentialProtection Sealing { get; } = Protection();
        internal DbContext Db => _inventory.Db;

        internal ScimResourceSnapshot Created
        {
            get => field ?? throw new InvalidOperationException("Created is read before the scenario sets it.");
            private set;
        }

        internal string Id { get; private set; } = string.Empty;

        public ValueTask DisposeAsync() => _inventory.DisposeAsync();

        internal static async Task<PairedDevice> CreateAsync(
            string method,
            object pairing,
            CancellationToken cancellationToken
        )
        {
            var device = new PairedDevice(await ScimSqliteInventory.OpenAsync(cancellationToken));
            device.Created = await device._writer.CreateAsync(
                s_scope,
                s_type,
                BluetoothDevice("02:00:00:00:00:01", method, pairing),
                cancellationToken);

            device.Id = ScimSqliteInventory.IdOf(device.Created);

            return device;
        }

        internal EfScimIdentitySearch<DbContext> Search() => new(
            _inventory.Db,
            new ScimUserNamePreparation(),
            _credentials);

        internal Task<ScimResourceSnapshot?> GetAsync(
            ScimProvisioningScope grant,
            CancellationToken cancellationToken
        ) => _writer.GetAsync(grant, s_type, Id, cancellationToken);

        internal Task<ScimResourceSnapshot> PatchAsync(
            ScimProvisioningScope grant,
            string operations,
            CancellationToken cancellationToken
        ) => _writer.PatchAsync(grant, s_type, Id, Operations(operations, s_type), null, cancellationToken);

        internal Task<Dictionary<string, byte[]>> CiphertextsAsync(
            CancellationToken cancellationToken
        ) => _inventory
            .Db
            .Set<ScimDeviceCredentialRecord>()
            .AsNoTracking()
            .ToDictionaryAsync(row => row.Attribute, row => row.Ciphertext, cancellationToken);
    }

    private sealed class PassKeyJourney : IAsyncDisposable
    {
        private PassKeyJourney(
            PairedDevice device
        )
        {
            Device = device;
        }

        internal PairedDevice Device { get; }

        internal ScimResourceSnapshot Changed
        {
            get => field ?? throw new InvalidOperationException("Changed is read before the scenario sets it.");
            private set;
        }

        internal byte[] Cipher { get; private set; } = [];

        public ValueTask DisposeAsync() => Device.DisposeAsync();

        internal static async Task<PassKeyJourney> ArrangeAsync(
            PassKeyStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new PassKeyJourney(
                await PairedDevice.CreateAsync(PassKey, new { key = 123456 }, cancellationToken));

            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal static string Replace(
            string value
        ) => $$"""{"op":"replace","path":"{{PassKey}}:key","value":{{value}}}""";

        internal Task<ScimResourceSnapshot> PatchWithoutGrantAsync(
            CancellationToken cancellationToken
        ) => Device.PatchAsync(
            s_scope.WithWritePolicy((schema, field) => schema != PassKey || field != "key"),
            Replace("0"),
            cancellationToken);

        internal Task<ScimResourceSnapshot> PatchAsync(
            CancellationToken cancellationToken
        ) => Device.PatchAsync(s_scope, Replace("0"), cancellationToken);

        internal Task<ScimResourceSnapshot> PatchNegativeZeroAsync(
            CancellationToken cancellationToken
        ) => Device.PatchAsync(s_scope, Replace("-0"), cancellationToken);

        private async Task ReplayAsync(
            PassKeyStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == PassKeyStep.PatchWithoutGrant)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => PatchWithoutGrantAsync(cancellationToken));
            if (before == PassKeyStep.Patch)
            {
                return;
            }

            Changed = await PatchAsync(cancellationToken);
            Cipher = await CiphertextAsync(Device.Db, cancellationToken);
            if (before == PassKeyStep.Repeat)
            {
                return;
            }

            await PatchAsync(cancellationToken);
            if (before == PassKeyStep.PatchNegativeZero)
            {
                return;
            }

            await PatchNegativeZeroAsync(cancellationToken);
        }
    }
}
