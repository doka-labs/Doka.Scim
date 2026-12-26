using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimIndexKeyProtectionTests
{
    private static readonly ScimIndexKeyBinding s_binding = new(
        "install",
        "tenant",
        "source",
        "users",
        "v1",
        "index",
        "key1");

    [Fact]
    public void Unprotect_HostWithAnotherApplicationName_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new KeyRing();
        var original = ring.SealWithFirstKey();
        using var otherApplication = ring.Host(ring.Shared, "other");
        var protection = otherApplication.GetRequiredService<IScimIndexKeyProtection>();

        // Act
        var error = Record.Exception(() => protection.Unprotect(s_binding, original));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_HostWithAnEmptyKeyRing_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new KeyRing();
        var original = ring.SealWithFirstKey();
        using var empty = ring.Host(ring.Subdirectory("empty"), "fixture");
        var protection = empty.GetRequiredService<IScimIndexKeyProtection>();

        // Act
        var error = Record.Exception(() => protection.Unprotect(s_binding, original));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_ReplicaSharingTheKeyRing_ReturnsTheOperationalKey()
    {
        // Arrange
        using var ring = new KeyRing();
        var original = ring.SealWithFirstKey();
        using var replica = ring.Host(ring.Shared, "fixture");

        // Act
        var recovered = Unprotect(replica, s_binding, original);

        // Assert
        Assert.True(CryptographicOperations.FixedTimeEquals(ring.Operational, recovered));
    }

    [Fact]
    public void Unprotect_OriginalEnvelopeRestoredAfterItsKeyWasRevoked_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new KeyRing();
        var original = ring.SealWithFirstKey();
        ring.RewrapAndRevokeFirstKey(original);
        using var recovered = ring.RestoredHost();
        var protection = recovered.GetRequiredService<IScimIndexKeyProtection>();

        // Act
        var error = Record.Exception(() => protection.Unprotect(s_binding, original));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_RewrappedEnvelopeRestoredAfterTheOldKeyWasRevoked_ReturnsTheOperationalKey()
    {
        // Arrange
        using var ring = new KeyRing();
        var original = ring.SealWithFirstKey();
        var updated = ring.RewrapAndRevokeFirstKey(original);
        using var recovered = ring.RestoredHost();

        // Act
        var key = Unprotect(recovered, s_binding, updated);

        // Assert
        Assert.True(CryptographicOperations.FixedTimeEquals(ring.Operational, key));
    }

    [Theory]
    [InlineData("installation")]
    [InlineData("tenant")]
    [InlineData("source")]
    [InlineData("index")]
    [InlineData("constructionVersion")]
    [InlineData("keyPurpose")]
    [InlineData("keyId")]
    public void Unprotect_BindingDiffersInOneComponent_ThrowsCryptographicException(
        string component
    )
    {
        // Arrange
        using var ring = new PlainKeyRing();
        var protection = ring.Host.GetRequiredService<IScimIndexKeyProtection>();
        var envelope = protection.Protect(s_binding, ring.Key);
        var other = component switch
        {
            "installation" => s_binding with { Installation = "other" },
            "tenant" => s_binding with { Tenant = "other" },
            "source" => s_binding with { Source = "other" },
            "index" => s_binding with { Index = "other" },
            "constructionVersion" => s_binding with { ConstructionVersion = "v2" },
            "keyPurpose" => s_binding with { KeyPurpose = "state" },
            "keyId" => s_binding with { KeyId = "key2" },
            _ => throw new ArgumentOutOfRangeException(nameof(component)),
        };

        // Act
        var error = Record.Exception(() => protection.Unprotect(other, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_ProtectorOfAnotherLongTermPurpose_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new PlainKeyRing();
        var envelope = Seal(ring.Host, ring.Key);
        var provisioner = ring
            .Host
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Doka.Scim.Async.v1", s_binding.Tenant, s_binding.Source, "actor", "txn", "request");

        // Act
        var error = Record.Exception(() => provisioner.Unprotect(envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_EnvelopeWithAFlippedLastBit_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new PlainKeyRing();
        var protection = ring.Host.GetRequiredService<IScimIndexKeyProtection>();
        var envelope = protection.Protect(s_binding, ring.Key);
        envelope[^1] ^= 1;

        // Act
        var error = Record.Exception(() => protection.Unprotect(s_binding, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Protect_BindingWithABlankKeyId_ThrowsArgumentException()
    {
        // Arrange
        using var ring = new PlainKeyRing();
        var protection = ring.Host.GetRequiredService<IScimIndexKeyProtection>();
        var key = ring.Key;

        // Act
        var error = Record.Exception(() => protection.Protect(s_binding with { KeyId = " " }, key));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Protect_ExplicitlyEphemeralProvider_ThrowsInvalidOperationException()
    {
        // Arrange
        using var host = EphemeralHost();
        var protection = host.GetRequiredService<IScimIndexKeyProtection>();

        // Act
        var error = Record.Exception(() => protection.Protect(s_binding, [1]));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Unprotect_ExplicitlyEphemeralProvider_ThrowsInvalidOperationException()
    {
        // Arrange
        using var host = EphemeralHost();
        var protection = host.GetRequiredService<IScimIndexKeyProtection>();

        // Act
        var error = Record.Exception(() => protection.Unprotect(s_binding, [1]));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void AddScimProvider_HostRegisteredItsOwnProtection_KeepsOnlyTheHostProtection()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        var custom = new HostProtection();
        services.AddSingleton<IScimIndexKeyProtection>(custom);

        // Act
        services.AddScimProvider();
        using var host = services.BuildServiceProvider();
        var registered = host
            .GetServices<IScimIndexKeyProtection>()
            .ToArray();

        // Assert
        Assert.Same(custom, Assert.Single(registered));
    }

    [Fact]
    public void Rewrap_HostCannotProtect_ThrowsAndClearsTheTemporaryMaterial()
    {
        // Arrange
        var custom = new HostProtection();
        IScimIndexKeyProtection protection = custom;

        // Act
        var error = Record.Exception(() => protection.Rewrap(s_binding, [1]));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.All(custom.TemporaryMaterial, value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rewrap_HostWorksOnItsBuffersInPlace_PreservesTheCiphertextAndClearsTheHostBuffers(
        bool returnInput
    )
    {
        // Arrange
        byte[] ciphertext = [1, 2, 3];
        var host = new InPlaceFixture(returnInput);
        IScimIndexKeyProtection protection = host;

        // Act
        var wrapped = protection.Rewrap(s_binding, ciphertext);

        // Assert
        Assert.Equal(new byte[] { 1, 2, 3 }, ciphertext);
        Assert.Equal(new byte[] { 4, 5, 6 }, wrapped);
        Assert.All(host.ReceivedKey, value => Assert.Equal(42, value));
        Assert.All(host.Input, value => Assert.Equal(0, value));
        Assert.All(host.Key, value => Assert.Equal(0, value));
    }

    private static ServiceProvider EphemeralHost()
    {
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddScimProvider();

        return services.BuildServiceProvider();
    }

    private static byte[] Seal(
        IServiceProvider services,
        byte[] key
    ) => services
        .GetRequiredService<IScimIndexKeyProtection>()
        .Protect(s_binding, key);

    private static byte[] Unprotect(
        IServiceProvider services,
        ScimIndexKeyBinding binding,
        byte[] envelope
    ) => services
        .GetRequiredService<IScimIndexKeyProtection>()
        .Unprotect(binding, envelope);
}
