using System.Collections.Immutable;

namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

/// <summary>What the stored verifier proves about the exact password, with the shipped Argon2id.</summary>
public sealed class ScimPasswordVerificationTests
{
    private const string Password = "violet anchors drift past noon";
    private static readonly ScimResourceTypeDefinition s_user = ScimIdentityResourceTypes.User;
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Derive_HighCostProfile_MatchesTheIndependentOpenSslResult()
    {
        // Arrange
        var tag = new byte[32];
        var salt = Enumerable
            .Repeat((byte)2, 16)
            .ToArray();

        // Act
        new ScimArgon2id().Derive(Encoding.UTF8.GetBytes(Password), salt, 65536, 3, 4, tag);

        // Assert
        Assert.Equal(Convert.FromHexString("25C5D0EF6927C4194C02ED9896D488C0ADC27371486997BB0601D66925A5BC25"), tag);
    }

    [Fact]
    public async Task VerifyAsync_VerifierOfTheHighCostProfile_AcceptsThePassword()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(capacity, null, new ScimPasswordProfile(65536, 3, 4));
        var verifier = await PrepareAsync(processor, Password);

        // Act
        var verified = await processor.VerifyAsync(s_scope, verifier, Password.AsMemory(), TestCancellationToken);

        // Assert
        Assert.Equal((65536, 3, 4), (verifier.MemoryKiB, verifier.Iterations, verifier.Lanes));
        Assert.True(verified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifyAsync_LastOf1024CodePointsDiffers_RejectsThePassword(
        bool peppered
    )
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var pepper = new ScimTestPepper { Keys = { ["v1"] = [1, 2, 3, 4] } };
        var processor = Processor(
            capacity,
            peppered
                ? pepper
                : null);

        var common = new string('q', 1023);
        var verifier = await PrepareAsync(processor, common + "a");

        // Act
        var changed = await processor.VerifyAsync(s_scope, verifier, (common + "b").AsMemory(), TestCancellationToken);

        var same = await processor.VerifyAsync(s_scope, verifier, (common + "a").AsMemory(), TestCancellationToken);

        // Assert
        Assert.False(changed);
        Assert.True(same);
    }

    [Theory]
    [InlineData("caf\u00e9 at the harbor", true)]
    [InlineData("cafe\u0301 at the harbor", true)]
    [InlineData("caf\u00e9 at the h\uff41rbor", false)]
    [InlineData("CAF\u00c9 at the harbor", false)]
    public async Task VerifyAsync_PasswordStoredDecomposed_ComparesByTheOpaqueStringProfile(
        string candidate,
        bool expected
    )
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var processor = Processor(capacity);
        var verifier = await PrepareAsync(processor, "cafe\u0301 at the harbor");

        // Act
        var verified = await processor.VerifyAsync(s_scope, verifier, candidate.AsMemory(), TestCancellationToken);

        // Assert
        Assert.Equal(expected, verified);
    }

    private static ScimCredentialProcessor Processor(
        ScimKdfCapacity capacity,
        IScimPasswordPepper? pepper = null,
        ScimPasswordProfile? profile = null
    ) => new(new ScimPasswordPreparation(), new ScimRecordingPolicy(), new ScimArgon2id(), capacity, pepper, profile);

    private static async Task<ScimPasswordVerifier> PrepareAsync(
        ScimCredentialProcessor processor,
        string password
    ) => Assert.IsType<ScimPasswordVerifier>(
        (await processor.PrepareAsync(s_scope, s_user, Inputs(password), TestCancellationToken))?.Verifier);

    private static ImmutableArray<ScimWriteOnlyInput> Inputs(
        string password
    ) => ScimResourceInputValidator
        .Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { s_user.BaseSchema.Id },
                    ["userName"] = "login",
                    ["password"] = password,
                }),
            s_user)
        .GetWriteOnlyValues();
}
