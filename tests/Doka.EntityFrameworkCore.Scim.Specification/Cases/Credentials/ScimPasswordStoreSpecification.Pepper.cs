namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPasswordStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_Pepper_StoresItsReferenceAndNeitherKeyNorMac(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var pepper = new Pepper();
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel, pepper: pepper);

        // Act
        await rig.CreateAsync(Accepted);

        // Assert
        var verifier = await rig.VerifierAsync();
        Assert.Equal("v1", verifier.PepperReference);
        Assert.Equal(ScimPasswordPepperKey.SourceContext(rig.Scope), verifier.PepperContext);
        Assert.NotEmpty(pepper.Macs);
        Assert.DoesNotContain(
            pepper.Macs,
            mac => mac
                .AsSpan()
                .SequenceEqual(verifier.Tag));

        Assert.True(await rig.VerifiesAsync(Accepted));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_AfterPepperRotation_RecordsTheNewKeyAndReadsTheOldRowBefore(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var pepper = new Pepper();
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel, pepper: pepper);
        await rig.CreateAsync(Accepted);
        pepper.Keys["v2"] = RandomNumberGenerator.GetBytes(64);
        pepper.Current = "v2";
        var verifiedBefore = await rig.VerifiesAsync(Accepted);

        // Act
        await rig.UpdateAsync("another accepted passphrase", false);

        // Assert
        Assert.True(verifiedBefore);
        Assert.Equal("v2", (await rig.VerifierAsync()).PepperReference);
        Assert.True(await rig.VerifiesAsync("another accepted passphrase"));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_PepperKeyUnavailable_Returns503AndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var pepper = new Pepper();
        pepper.Keys.Clear();
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel, pepper: pepper);

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync(Accepted));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        await using var read = new DbContext(rig.Options);
        Assert.False(
            await read
                .Set<ScimUser>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task VerifyAsync_StoredVerifierWhoseKeyIsRestored_AcceptsThePasswordAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var pepper = new Pepper();
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel, pepper: pepper);
        await rig.CreateAsync(Accepted);
        var key = pepper.Keys["v1"];
        pepper.Keys.Clear();

        // Act
        var lost = await Record.ExceptionAsync(() => rig.VerifiesAsync(Accepted));
        pepper.Keys["v1"] = key;
        var restored = await rig.VerifiesAsync(Accepted);

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(lost)
                .Status);

        Assert.True(restored);
    }

    [Theory]
    [DatabaseLines]
    public async Task VerifyAsync_StoredVerifierWithAMissingColumn_IsNeverAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel, pepper: new Pepper());
        await rig.CreateAsync(Accepted);
        await rig.ClearColumnAsync(nameof(ScimPasswordVerifier.PepperContext));

        // Act
        var error = await Record.ExceptionAsync(() => rig.VerifiesAsync(Accepted));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task VerifyAsync_StoredVerifierWithoutItsTag_IsNeverAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Accepted);
        await rig.ClearColumnAsync(nameof(ScimPasswordVerifier.Tag));

        // Act
        var error = await Record.ExceptionAsync(() => rig.VerifiesAsync(Accepted));

        // Assert
        Assert.NotNull(error);
    }

    /// <summary>A host key service that can rotate and lose its keys and keeps the MACs it returned.</summary>
    private sealed class Pepper : IScimPasswordPepper
    {
        internal Dictionary<string, byte[]> Keys { get; } = new(StringComparer.Ordinal)
        {
            ["v1"] = RandomNumberGenerator.GetBytes(32),
        };

        internal ConcurrentQueue<byte[]> Macs { get; } = new();

        internal string Current { get; set; } = "v1";

        public ScimPasswordPepperKey Resolve(
            ScimProvisioningScope scope
        ) => new PepperKey(Current, Keys[Current], Macs);

        public ScimPasswordPepperKey ResolveVersion(
            ScimProvisioningScope scope,
            string contextId,
            string versionedKeyReference
        ) => new PepperKey(versionedKeyReference, Keys[versionedKeyReference], Macs);
    }

    private sealed class PepperKey : ScimPasswordPepperKey
    {
        private readonly ConcurrentQueue<byte[]> _macs;
        private readonly byte[] _material;

        public PepperKey(
            string reference,
            byte[] material,
            ConcurrentQueue<byte[]> macs
        ) : base(reference)
        {
            _material = material;
            _macs = macs;
        }

        public override void ComputeMac(
            ReadOnlySpan<byte> message,
            Span<byte> mac
        )
        {
            HMACSHA256.HashData(_material, message, mac);
            _macs.Enqueue(mac.ToArray());
        }
    }
}
