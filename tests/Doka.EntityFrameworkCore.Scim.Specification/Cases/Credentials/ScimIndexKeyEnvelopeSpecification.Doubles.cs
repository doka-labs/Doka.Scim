using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The key protections the envelope cases wrap around the data protection custody.</summary>
public abstract partial class ScimIndexKeyEnvelopeSpecification<TServer>
{
    private sealed class ConcurrentProtection : IScimIndexKeyProtection
    {
        private readonly Barrier _barrier;
        private readonly IScimIndexKeyProtection _inner;
        private readonly CancellationToken _token;

        public ConcurrentProtection(
            IScimIndexKeyProtection inner,
            Barrier barrier,
            CancellationToken cancellationToken
        )
        {
            _inner = inner;
            _barrier = barrier;
            _token = cancellationToken;
        }

        public byte[] Protect(
            ScimIndexKeyBinding binding,
            byte[] operationalKey
        ) => _inner.Protect(binding, operationalKey);

        public byte[] Unprotect(
            ScimIndexKeyBinding binding,
            byte[] envelope
        )
        {
            _barrier.SignalAndWait(_token);

            return _inner.Unprotect(binding, envelope);
        }
    }

    private sealed class InvalidRewrap : IScimIndexKeyProtection
    {
        private readonly bool _exposeKey;
        private readonly IScimIndexKeyProtection _inner;

        public InvalidRewrap(
            IScimIndexKeyProtection inner,
            bool exposeKey
        )
        {
            _inner = inner;
            _exposeKey = exposeKey;
        }

        public byte[] Protect(
            ScimIndexKeyBinding binding,
            byte[] operationalKey
        ) => _inner.Protect(binding, operationalKey);

        public byte[] Unprotect(
            ScimIndexKeyBinding binding,
            byte[] envelope
        ) => _inner.Unprotect(binding, envelope);

        public byte[] Rewrap(
            ScimIndexKeyBinding binding,
            byte[] envelope
        ) => _exposeKey
            ? Unprotect(binding, envelope)
            : Protect(binding, new byte[32]);
    }

    private sealed class ObservedProtection : IScimIndexKeyProtection
    {
        private readonly IScimIndexKeyProtection _inner;
        private readonly string _mode;

        private byte[] _borrowed = [];

        public ObservedProtection(
            IScimIndexKeyProtection inner,
            string mode = "wrap"
        )
        {
            _inner = inner;
            _mode = mode;
        }

        internal byte[] Fingerprint { get; private set; } = [];

        internal bool InputCleared => _borrowed.Length == 32
            && !_borrowed
                .AsSpan()
                .ContainsAnyExcept((byte)0);

        public byte[] Protect(
            ScimIndexKeyBinding binding,
            byte[] operationalKey
        )
        {
            _borrowed = operationalKey;
            Fingerprint = SHA256.HashData(operationalKey);

            return _mode switch
            {
                "wrap" => _inner.Protect(binding, operationalKey),
                "wrong-key" => _inner.Protect(binding, new byte[operationalKey.Length]),
                "alias" => operationalKey,

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                "copy" => operationalKey.ToArray(),
                _ => throw new CryptographicException("Synthetic protection failure."),
            };
        }

        public byte[] Unprotect(
            ScimIndexKeyBinding binding,
            byte[] envelope
        ) => _mode switch
        {
            "empty-open" => [],
            "echo-envelope" => envelope,

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            "copy-envelope" => envelope.ToArray(),
            _ => _inner.Unprotect(binding, envelope),
        };
    }
}
