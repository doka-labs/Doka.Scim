using System.IO;
using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed class ScimFdoTransferProtectionTests
{
    private static readonly byte[] s_voucher = "ownership voucher"u8.ToArray();

    [Theory]
    [InlineData("tenant")]
    [InlineData("source")]
    [InlineData("actor")]
    [InlineData("resource")]
    [InlineData("operation")]
    [InlineData("owner")]
    [InlineData("mapping")]
    [InlineData("generation")]
    [InlineData("deadline")]
    public void Unprotect_BindingDiffersInOneComponent_ThrowsCryptographicException(
        string component
    )
    {
        // Arrange
        using var ring = new Ring();
        var protection = ring.Protection();
        var binding = ring.Binding;
        var envelope = protection.Protect(binding, s_voucher);
        var other = component switch
        {
            "tenant" => binding with { Tenant = "other" },
            "source" => binding with { Source = "other" },
            "actor" => binding with { Actor = "other" },
            "resource" => binding with { ResourceId = "other" },
            "operation" => binding with { OperationId = "other" },
            "owner" => binding with { Owner = "other" },
            "mapping" => binding with { Mapping = "other" },
            "generation" => binding with { Generation = binding.Generation + 1 },
            "deadline" => binding with { Expires = binding.Expires.AddTicks(1) },
            _ => throw new ArgumentOutOfRangeException(nameof(component)),
        };

        // Act
        var error = Record.Exception(() => protection.Unprotect(other, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_EnvelopeWithAFlippedLastBit_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new Ring();
        var binding = ring.Binding;
        var protection = ring.Protection();
        var envelope = protection.Protect(binding, s_voucher);
        envelope[^1] ^= 1;

        // Act
        var error = Record.Exception(() => protection.Unprotect(binding, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Unprotect_AtOrAfterTheDeadline_ThrowsCryptographicException(
        int ticksAfter
    )
    {
        // Arrange
        using var ring = new Ring();
        var protection = ring.Protection();
        var expired = ring.Binding with { Expires = DateTimeOffset.UtcNow.AddTicks(-ticksAfter) };
        var envelope = protection.Protect(expired, s_voucher);

        // Act
        var error = Record.Exception(() => protection.Unprotect(expired, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_ResealedAfterAKeyRotation_KeepsTheOriginalDeadline()
    {
        // Arrange
        using var ring = new Ring();
        var opened = ring
            .Protection()
            .Unprotect(
                ring.Binding,
                ring
                    .Protection()
                    .Protect(ring.Binding, s_voucher));

        ring.Rotate();
        var protection = ring.Protection();
        var resealed = protection.Protect(ring.Binding, opened);
        var later = ring.Binding with { Expires = ring.Binding.Expires.AddTicks(1) };

        // Act
        var error = Record.Exception(() => protection.Unprotect(later, resealed));

        // Assert
        Assert.IsType<CryptographicException>(error);
        Assert.Equal(s_voucher, protection.Unprotect(ring.Binding, resealed));
    }

    [Fact]
    public void Unprotect_InnerDeadlineDiffersFromTheBinding_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new Ring();
        var binding = ring.Binding;
        var protection = ring.Protection();
        var envelope = ring
            .ShippedPurpose()
            .ToTimeLimitedDataProtector()
            .Protect(s_voucher, binding.Expires.AddHours(1));

        // Act
        var error = Record.Exception(() => protection.Unprotect(binding, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_AnotherInstanceAfterAKeyRotation_ReturnsTheVoucher()
    {
        // Arrange
        using var ring = new Ring();
        var protection = ring.Protection();
        var envelope = protection.Protect(ring.Binding, s_voucher);
        ring.Rotate();

        // Act
        var voucher = ring
            .Protection()
            .Unprotect(ring.Binding, envelope);

        // Assert
        Assert.Equal(s_voucher, voucher);
    }

    [Fact]
    public void Unprotect_KeyRevoked_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new Ring();
        var binding = ring.Binding;
        var protection = ring.Protection();
        var envelope = protection.Protect(binding, s_voucher);
        ring.RevokeAll();
        var restarted = ring.Protection();

        // Act
        var error = Record.Exception(() => restarted.Unprotect(binding, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_RestoredKeyRing_ReturnsTheVoucher()
    {
        // Arrange
        using var ring = new Ring();
        var protection = ring.Protection();
        var envelope = protection.Protect(ring.Binding, s_voucher);
        using var restored = ring.Restore();

        // Act
        var voucher = restored
            .Protection()
            .Unprotect(ring.Binding, envelope);

        // Assert
        Assert.Equal(s_voucher, voucher);
    }

    [Theory]
    [InlineData("credential")]
    [InlineData("index")]
    [InlineData("attribute")]
    public void Unprotect_EnvelopeOfAnotherPurpose_ThrowsCryptographicException(
        string purpose
    )
    {
        // Arrange
        using var ring = new Ring();
        var protection = ring.Protection();
        var envelope = purpose switch
        {
            "credential" => new ScimDeviceCredentialProtection(ring.Provider()).Protect(
                new ScimDeviceCredentialBinding("tenant", "source", "device", "schema", "fdoVoucher"),
                s_voucher),
            "index" => ring
                .IndexKeys()
                .Protect(
                    new ScimIndexKeyBinding(
                        "install",
                        "tenant",
                        "source",
                        "index",
                        "v1",
                        "purpose",
                        "key"),
                    s_voucher),
            "attribute" => new ScimCustomAttributeProtection(ring.Provider()).Protect(
                new ScimCustomAttributeBinding("tenant", "source", "device", "schema"),
                s_voucher),
            _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
        };

        var binding = ring.Binding;

        // Act
        var error = Record.Exception(() => protection.Unprotect(binding, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void Unprotect_TransferEnvelopeAsADeviceCredential_ThrowsCryptographicException()
    {
        // Arrange
        using var ring = new Ring();
        var protection = ring.Protection();
        var envelope = protection.Protect(ring.Binding, s_voucher);
        var credentials = new ScimDeviceCredentialProtection(ring.Provider());
        var binding = new ScimDeviceCredentialBinding("tenant", "source", "device", "schema", "fdoVoucher");

        // Act
        var error = Record.Exception(() => credentials.Unprotect(binding, envelope));

        // Assert
        Assert.IsType<CryptographicException>(error);
    }

    [Fact]
    public void AddScimProvider_HostRegisteredItsOwnTransferProtection_KeepsOnlyTheHostProtection()
    {
        // Arrange
        using var ring = new Ring();
        var custom = ring.Protection();
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        services.AddSingleton<IScimFdoTransferProtection>(custom);

        // Act
        services.AddScimProvider();
        using var host = services.BuildServiceProvider();

        // Assert
        Assert.Same(custom, Assert.Single(host.GetServices<IScimFdoTransferProtection>()));
    }

    [Theory]
    [InlineData("transfer")]
    [InlineData("credential")]
    [InlineData("attribute")]
    public void Protect_EphemeralKeyRing_ThrowsInvalidOperationException(
        string value
    )
    {
        // Arrange
        using var ring = new Ring();
        var binding = ring.Binding;
        var keys = new EphemeralDataProtectionProvider();
        Action protect = value switch
        {
            "transfer" => () => new ScimFdoTransferProtection(keys).Protect(binding, s_voucher),
            "credential" => () => new ScimDeviceCredentialProtection(keys).Protect(
                new ScimDeviceCredentialBinding("tenant", "source", "device", "schema", "fdoVoucher"),
                s_voucher),
            "attribute" => () => new ScimCustomAttributeProtection(keys).Protect(
                new ScimCustomAttributeBinding("tenant", "source", "device", "schema"),
                s_voucher),
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        };

        // Act
        var error = Record.Exception(protect);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    /// <summary>A key ring in a directory; each provider opens it as another instance of the host does.</summary>
    private sealed class Ring : IDisposable
    {
        private readonly DirectoryInfo _directory;
        private readonly List<ServiceProvider> _hosts = [];

        internal Ring() : this(Directory.CreateTempSubdirectory("scim-transfer-ring-")) { }

        private Ring(
            DirectoryInfo directory
        )
        {
            _directory = directory;
        }

        // WHY: Data Protection judges the deadline against the system clock.
        internal ScimFdoTransferBinding Binding { get; } = new(
            "tenant",
            "source",
            "actor",
            "device",
            "operation",
            "owner",
            "mapping",
            2,
            DateTimeOffset.UtcNow.AddHours(24));

        public void Dispose()
        {
            foreach (var host in _hosts)
            {
                host.Dispose();
            }

            _directory.Delete(recursive: true);
        }

        internal ScimFdoTransferProtection Protection() => new(Provider());

        internal IDataProtectionProvider Provider() => Start()
            .GetRequiredService<IDataProtectionProvider>();

        internal IScimIndexKeyProtection IndexKeys() => Start()
            .GetRequiredService<IScimIndexKeyProtection>();

        /// <summary>The protector of the shipped adapter for <see cref="Binding" />, without its time limit.</summary>
        internal IDataProtector ShippedPurpose() => Provider()
            .CreateProtector(
                "Doka.Scim.FdoOwnerTransfer.v1",
                Binding.Tenant,
                Binding.Source,
                Binding.Actor,
                Binding.ResourceId,
                Binding.OperationId,
                Binding.Owner,
                Binding.Mapping,
                Binding.Generation.ToString(CultureInfo.InvariantCulture),
                Binding.Expires.UtcTicks.ToString(CultureInfo.InvariantCulture));

        internal void Rotate()
        {
            var now = DateTimeOffset.UtcNow;
            Start()
                .GetRequiredService<IKeyManager>()
                .CreateNewKey(now, now.AddDays(90));
        }

        internal void RevokeAll() => Start()
            .GetRequiredService<IKeyManager>()
            .RevokeAllKeys(DateTimeOffset.UtcNow, "The test retires the ring.");

        internal Ring Restore()
        {
            var copy = Directory.CreateTempSubdirectory("scim-restored-ring-");
            foreach (var file in _directory.EnumerateFiles())
            {
                file.CopyTo(Path.Combine(copy.FullName, file.Name));
            }

            return new Ring(copy);
        }

        private ServiceProvider Start()
        {
            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services
                .AddDataProtection()
                .SetApplicationName("scim-transfer")
                .PersistKeysToFileSystem(_directory);

            services.AddScimProvider();
            var host = services.BuildServiceProvider();
            _hosts.Add(host);

            return host;
        }
    }
}
