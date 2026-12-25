using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

/// <summary>How a host key enters the stored verifier, and what a lost or foreign key does.</summary>
public sealed class ScimPasswordPepperTests
{
    private const string Password = "violet anchors drift past noon";
    private static readonly ScimResourceTypeDefinition s_user = ScimIdentityResourceTypes.User;
    private static readonly ScimProvisioningScope s_scope = new("tenant", "first", "actor");
    private static readonly ScimProvisioningScope s_other = new("tenant", "second", "actor");

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    // RFC 4231 sections 4.2, 4.3 and 4.7: a short key, a key shorter than the output and one longer than a block.
    [Theory]
    [InlineData("0b", 20, "Hi There", "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7")]
    [InlineData(
        "4a656665",
        1,
        "what do ya want for nothing?",
        "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843")]
    [InlineData(
        "aa",
        131,
        "Test Using Larger Than Block-Size Key - Hash Key First",
        "60e431591ee0b67f0d8a26aacbf5b77f8e0bc6213728c5140546040f0ee37f54")]
    public void ComputeMac_Rfc4231Vector_ProducesTheRfcValue(
        string key,
        int repeated,
        string data,
        string expected
    )
    {
        // Arrange
        var material = Convert.FromHexString(string.Concat(Enumerable.Repeat(key, repeated)));
        ScimPasswordPepperKey pepper = ScimTestPepperKey.Create(null, "v1", material);
        var mac = new byte[32];

        // Act
        pepper.ComputeMac(Encoding.ASCII.GetBytes(data), mac);

        // Assert
        Assert.Equal(expected, Convert.ToHexStringLower(mac));
    }

    // The tags were computed with OpenSSL 3.5 from the message format of the pepper: HMAC-SHA256, then Argon2id.
    [Theory]
    [InlineData(32, "A4A0E72531FA778E03A3FDFE664FA4D32FC286B634FD4CA1AFABA2A691F31086")]
    [InlineData(131, "45465A839EC0D7C9D2847EEA1CD675BEF4B8B10BC8420EAADA1433365A279CEE")]
    public async Task VerifyAsync_IndependentlyComputedPepperedTag_IsAccepted(
        int keyBytes,
        string tag
    )
    {
        // Arrange
        var pepper = new ScimTestPepper("installation") { Keys = { ["v1"] = Material(keyBytes) } };
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(pepper, new ScimArgon2id(), capacity);
        var verifier = Verifier(tag);

        // Act
        var verified = await processor.VerifyAsync(s_scope, verifier, Password.AsMemory(), TestCancellationToken);

        // Assert
        Assert.True(verified);
    }

    [Fact]
    public async Task PrepareAsync_Pepper_DerivesFromTheFullMacIncludingZeroBytes()
    {
        // Arrange
        var pepper = new ScimTestPepper("installation");
        using var capacity = new ScimKdfCapacity();
        var cryptography = new ScimRecordingCryptography();
        var processor = Processor(pepper, cryptography, capacity);
        var (material, expected) = KeyWithAZeroByteInTheMac();
        pepper.Keys["v1"] = material;

        // Act
        await processor.PrepareAsync(s_scope, s_user, Inputs(), TestCancellationToken);

        // Assert
        Assert.Equal(expected, Assert.Single(cryptography.Inputs));
    }

    [Fact]
    public async Task VerifyAsync_AnotherKeyUnderTheSameReference_RejectsThePassword()
    {
        // Arrange
        var pepper = new ScimTestPepper { Keys = { ["v1"] = Material(32) } };
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(pepper, new ScimRecordingCryptography(), capacity);
        var verifier = await PrepareAsync(processor, s_scope);
        pepper.Keys["v1"] = Material(64);

        // Act
        var verified = await processor.VerifyAsync(s_scope, verifier, Password.AsMemory(), TestCancellationToken);

        // Assert
        Assert.False(verified);
    }

    [Fact]
    public async Task PrepareAsync_UnavailableKey_Returns503WithoutDerivationOrTheKeyMessage()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var cryptography = new ScimRecordingCryptography();
        var processor = Processor(new ScimTestPepper(), cryptography, capacity);

        // Act
        var error = await Record.ExceptionAsync(() => PrepareAsync(processor, s_scope));

        // Assert
        var unavailable = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, unavailable.Status);
        Assert.DoesNotContain("key service", unavailable.ToString(), StringComparison.Ordinal);
        Assert.Empty(cryptography.Inputs);
    }

    [Fact]
    public async Task PrepareAsync_CanceledWhileTheKeyIsResolved_IsCanceledWithoutDerivation()
    {
        // Arrange
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        using var capacity = new ScimKdfCapacity();
        var cryptography = new ScimRecordingCryptography();
        var processor = Processor(new CancelingPepper(budget), cryptography, capacity);

        // Act
        var error = await Record.ExceptionAsync(() => processor.PrepareAsync(s_scope, s_user, Inputs(), budget.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Empty(cryptography.Inputs);
    }

    [Fact]
    public async Task VerifyAsync_KeyRemovedAndRestored_IsUnavailableOnlyInBetween()
    {
        // Arrange
        var pepper = new ScimTestPepper { Keys = { ["v1"] = Material(64) } };
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(pepper, new ScimRecordingCryptography(), capacity);
        var verifier = await PrepareAsync(processor, s_scope);
        pepper.Keys.Remove("v1");

        // Act
        var lost = await Record.ExceptionAsync(() => processor.VerifyAsync(
            s_scope,
            verifier,
            Password.AsMemory(),
            TestCancellationToken));

        pepper.Keys["v1"] = Material(64);
        var restored = await processor.VerifyAsync(s_scope, verifier, Password.AsMemory(), TestCancellationToken);

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(lost)
                .Status);

        Assert.True(restored);
    }

    [Fact]
    public async Task PrepareAsync_KeyWithoutAContext_RecordsTheTenantAndSourceContext()
    {
        // Arrange
        var pepper = new ScimTestPepper { Keys = { ["v1"] = Material(32) } };
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(pepper, new ScimRecordingCryptography(), capacity);

        // Act
        var verifier = await PrepareAsync(processor, s_scope);

        // Assert
        Assert.Equal(ScimPasswordPepperKey.SourceContext(s_scope), verifier.PepperContext);
        Assert.Equal("v1", verifier.PepperReference);
    }

    [Fact]
    public async Task VerifyAsync_KeyWithoutAContextInAnotherSource_IsUnavailable()
    {
        // Arrange
        var pepper = new ScimTestPepper { Keys = { ["v1"] = Material(32) } };
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(pepper, new ScimRecordingCryptography(), capacity);
        var verifier = await PrepareAsync(processor, s_scope);

        // Act
        var error = await Record.ExceptionAsync(() => processor.VerifyAsync(
            s_other,
            verifier,
            Password.AsMemory(),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("installation")]
    public async Task VerifyAsync_KeyWithANamedContextInAnotherSource_AcceptsThePassword(
        string context
    )
    {
        // Arrange
        var pepper = new ScimTestPepper(context) { Keys = { ["v1"] = Material(32) } };
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(pepper, new ScimRecordingCryptography(), capacity);
        var verifier = await PrepareAsync(processor, s_scope);

        // Act
        var verified = await processor.VerifyAsync(s_other, verifier, Password.AsMemory(), TestCancellationToken);

        // Assert
        Assert.Equal(context, verifier.PepperContext);
        Assert.True(verified);
    }

    [Fact]
    public async Task VerifyAsync_HostChangedTheContext_MakesOlderVerifiersUnavailable()
    {
        // Arrange
        var pepper = new ScimTestPepper { Keys = { ["v1"] = Material(32) } };
        using var capacity = new ScimKdfCapacity();
        var verifier = await PrepareAsync(Processor(pepper, new ScimRecordingCryptography(), capacity), s_scope);
        var changed = new ScimTestPepper("installation") { Keys = { ["v1"] = Material(32) } };
        var processor = Processor(changed, new ScimRecordingCryptography(), capacity);

        // Act
        var error = await Record.ExceptionAsync(() => processor.VerifyAsync(
            s_scope,
            verifier,
            Password.AsMemory(),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    private static byte[] Material(
        int length
    ) => length == 131
        ? Enumerable
            .Repeat((byte)0xAA, length)
            .ToArray()
        : Enumerable
            .Range(0, length)
            .Select(index => (byte)index)
            .ToArray();

    private static (byte[] Material, byte[] Mac) KeyWithAZeroByteInTheMac()
    {
        for (var candidate = 1; candidate < 100_000; candidate++)
        {
            var material = BitConverter.GetBytes(candidate);
            var mac = new byte[32];
            ScimPepperMessage.Compute(
                ScimTestPepperKey.Create("installation", "v1", material),
                "installation",
                Encoding.UTF8.GetBytes(Password),
                mac);

            if (Array.IndexOf(mac, (byte)0) is >= 0 and < 31)
            {
                return (material, mac);
            }
        }

        throw new InvalidOperationException("No key produced a zero byte.");
    }

    private static ScimPasswordVerifier Verifier(
        string tag
    ) => new()
    {
        RecordVersion = 1,
        Preparation = "OpaqueString-Unicode18-UTF8",
        Algorithm = "argon2id",
        AlgorithmVersion = 19,
        MemoryKiB = 19456,
        Iterations = 2,
        Lanes = 1,
        Salt = Enumerable
            .Repeat((byte)2, 16)
            .ToArray(),
        Tag = Convert.FromHexString(tag),
        PepperContext = "installation",
        PepperReference = "v1",
    };

    private static ScimCredentialProcessor Processor(
        IScimPasswordPepper pepper,
        IScimPasswordCryptography cryptography,
        ScimKdfCapacity capacity
    ) => new(new ScimPasswordPreparation(), new ScimRecordingPolicy(), cryptography, capacity, pepper);

    private static async Task<ScimPasswordVerifier> PrepareAsync(
        ScimCredentialProcessor processor,
        ScimProvisioningScope scope
    ) => Assert.IsType<ScimPasswordVerifier>(
        (await processor.PrepareAsync(scope, s_user, Inputs(), TestCancellationToken))?.Verifier);

    private static ImmutableArray<ScimWriteOnlyInput> Inputs() => ScimResourceInputValidator
        .Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { s_user.BaseSchema.Id },
                    ["userName"] = "login",
                    ["password"] = Password,
                }),
            s_user)
        .GetWriteOnlyValues();

    private sealed class CancelingPepper : IScimPasswordPepper
    {
        private readonly CancellationTokenSource _budget;

        public CancelingPepper(
            CancellationTokenSource budget
        )
        {
            _budget = budget;
        }

        public ScimPasswordPepperKey Resolve(
            ScimProvisioningScope scope
        )
        {
            _budget.Cancel();

            throw new CryptographicException("The key service call was canceled.");
        }
    }
}
