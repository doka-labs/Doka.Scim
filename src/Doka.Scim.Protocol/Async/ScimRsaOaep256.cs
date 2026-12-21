namespace Doka.Scim.Protocol.Async;

internal sealed class ScimRsaOaep256 : ICryptoProvider
{
    public bool IsSupportedAlgorithm(
        string algorithm,
        params object[] args
    ) => algorithm == ScimJoseValues.RsaOaep256
        && (args.Length == 0 || (args[0] is RsaSecurityKey { Rsa: not null } && args is [_] or [_, bool]));

    public object Create(
        string algorithm,
        params object[] args
    )
    {
        if (!IsSupportedAlgorithm(algorithm, args)
            || args.Length != 2)
        {
            throw new NotSupportedException("Unsupported custom key-wrap invocation.");
        }

        return new FrameworkRsaWrap((RsaSecurityKey)args[0], (bool)args[1]);
    }

    public void Release(
        object cryptoInstance
    ) => ((KeyWrapProvider)cryptoInstance).Dispose();

    private sealed class FrameworkRsaWrap : KeyWrapProvider
    {
        private readonly RsaSecurityKey _key;
        private readonly bool _unwrap;
        private bool _disposed;

        internal FrameworkRsaWrap(
            RsaSecurityKey key,
            bool unwrap
        )
        {
            _key = key;
            _unwrap = unwrap;
        }

        public override string Context { get; set; } = string.Empty;
        public override string Algorithm => ScimJoseValues.RsaOaep256;
        public override SecurityKey Key => _key;

        public override byte[] WrapKey(
            byte[] keyBytes
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_unwrap)
            {
                throw new InvalidOperationException("Unwrap-only instance.");
            }

            return _key.Rsa.Encrypt(keyBytes, RSAEncryptionPadding.OaepSHA256);
        }

        public override byte[] UnwrapKey(
            byte[] keyBytes
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_unwrap)
            {
                throw new InvalidOperationException("Wrap-only instance.");
            }

            return _key.Rsa.Decrypt(keyBytes, RSAEncryptionPadding.OaepSHA256);
        }

        protected override void Dispose(
            bool disposing
        ) => _disposed = true;
    }
}
