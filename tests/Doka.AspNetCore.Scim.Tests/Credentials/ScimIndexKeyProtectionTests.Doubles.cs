using System.IO;
using System.Security.Cryptography.X509Certificates;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimIndexKeyProtectionTests
{
    private sealed class PlainKeyRing : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("scim-index-binding-");

        internal PlainKeyRing()
        {
            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services
                .AddDataProtection()
                .PersistKeysToFileSystem(_directory);

            services.AddScimProvider();
            Host = services.BuildServiceProvider();
        }

        internal ServiceProvider Host { get; }
        internal byte[] Key { get; } = RandomNumberGenerator.GetBytes(32);

        public void Dispose()
        {
            Host.Dispose();
            CryptographicOperations.ZeroMemory(Key);
            _directory.Delete(recursive: true);
        }
    }

    private sealed class KeyRing : IDisposable
    {
        private readonly X509Certificate2 _certificate;
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("scim-operative-key-");
        private readonly ServiceProvider _first;
        private readonly IKey _firstKey;

        // WHY: Data protection judges the validity of keys and certificates against the system clock.
        private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
        private readonly RSA _rsa = RSA.Create(2048);

        internal KeyRing()
        {
            var request = new CertificateRequest(
                "CN=Index test",
                _rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            _certificate = request.CreateSelfSigned(_now.AddDays(-1), _now.AddDays(10));
            Shared = _directory.CreateSubdirectory("ring");
            _first = Host(Shared, "fixture");
            _firstKey = _first
                .GetRequiredService<IKeyManager>()
                .CreateNewKey(_now.AddDays(-1), _now.AddDays(2));
        }

        internal DirectoryInfo Shared { get; }
        internal byte[] Operational { get; } = RandomNumberGenerator.GetBytes(32);

        public void Dispose()
        {
            _first.Dispose();
            CryptographicOperations.ZeroMemory(Operational);
            _certificate.Dispose();
            _rsa.Dispose();
            _directory.Delete(recursive: true);
        }

        internal DirectoryInfo Subdirectory(
            string name
        ) => _directory.CreateSubdirectory(name);

        internal ServiceProvider Host(
            DirectoryInfo ring,
            string application
        )
        {
            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services
                .AddDataProtection()
                .SetApplicationName(application)
                .PersistKeysToFileSystem(ring)
                .ProtectKeysWithCertificate(_certificate)
                .UnprotectKeysWithAnyCertificate(_certificate)
                .DisableAutomaticKeyGeneration();

            services.AddScimProvider();

            return services.BuildServiceProvider();
        }

        internal byte[] SealWithFirstKey() => Seal(_first, Operational);

        internal byte[] RewrapAndRevokeFirstKey(
            byte[] original
        )
        {
            var manager = _first.GetRequiredService<IKeyManager>();
            manager.CreateNewKey(_now, _now.AddDays(4));
            using var rotated = Host(Shared, "fixture");
            var updated = rotated
                .GetRequiredService<IScimIndexKeyProtection>()
                .Rewrap(s_binding, original);

            manager.RevokeKey(_firstKey.KeyId, "fixture retirement");

            return updated;
        }

        internal ServiceProvider RestoredHost()
        {
            var restored = Subdirectory("restore");
            foreach (var file in Shared.EnumerateFiles())
            {
                file.CopyTo(Path.Combine(restored.FullName, file.Name));
            }

            return Host(restored, "fixture");
        }
    }

    private sealed class InPlaceFixture : IScimIndexKeyProtection
    {
        private readonly bool _returnInput;

        public InPlaceFixture(
            bool returnInput
        )
        {
            _returnInput = returnInput;
        }

        internal byte[] Input { get; private set; } = [];
        internal byte[] Key { get; private set; } = [];
        internal byte[] ReceivedKey { get; private set; } = [];

        public byte[] Unprotect(
            ScimIndexKeyBinding binding,
            byte[] envelope
        )
        {
            Input = envelope;
            envelope
                .AsSpan()
                .Fill(42);

            return _returnInput
                ? envelope

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                : envelope.ToArray();
        }

        public byte[] Protect(
            ScimIndexKeyBinding binding,
            byte[] operationalKey
        )
        {
            Key = operationalKey;

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            ReceivedKey = operationalKey.ToArray();
            byte[] expected = [4, 5, 6];
            if (!_returnInput)
            {
                return expected;
            }

            expected.CopyTo(operationalKey, 0);

            return operationalKey;
        }
    }

    private sealed class HostProtection : IScimIndexKeyProtection
    {
        public byte[] TemporaryMaterial { get; } = [1, 2, 3];

        public byte[] Protect(
            ScimIndexKeyBinding binding,
            byte[] operationalKey
        ) => throw new InvalidOperationException();

        public byte[] Unprotect(
            ScimIndexKeyBinding binding,
            byte[] envelope
        ) => TemporaryMaterial;
    }
}
