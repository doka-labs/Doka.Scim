namespace Doka.Scim.Protocol.Search;

/// <summary>Protects keyset positions and falls back to durable references when the wire budget is exceeded.</summary>
[PublicAPI]
public sealed partial class ScimSearchCursors
{
    private const string WirePrefix = "dsc2.";
    private readonly TimeProvider _clock;
    private readonly Func<Guid, bool>? _isRevoked;
    private readonly IDataProtector _protector;
    private readonly IScimCursorStateStore _store;

    /// <summary>Requires a shared durable key ring, durable cursor store and trusted clock.</summary>
    /// <param name="provider">The data protection of the shared durable key ring.</param>
    /// <param name="store">The durable cursor state store.</param>
    /// <param name="clock">The trusted clock.</param>
    /// <param name="isRevoked">
    ///     Gets whether the key ring revoked the key with the given id; null when revocations cannot be read.
    /// </param>
    public ScimSearchCursors(
        IDataProtectionProvider provider,
        IScimCursorStateStore store,
        TimeProvider clock,
        Func<Guid, bool>? isRevoked = null
    )
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        _protector = provider.CreateProtector("Doka.Scim.Search.Cursor.v1");
        _store = store;
        _clock = clock;
        _isRevoked = isRevoked;
    }

    /// <summary>Issues a bound position. The wire budget measures the actual encoded token in ASCII bytes.</summary>
    public async Task<string> IssueAsync(
        ScimProvisioningScope scope,
        string binding,
        string revision,
        ScimSearchPosition position,
        bool backward,
        TimeSpan lifetime,
        int maxEncodedBytes,
        bool referenceOnly,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(position);

        var prepared = Prepare(
            scope,
            binding,
            revision,
            position,
            backward,
            lifetime,
            maxEncodedBytes,
            referenceOnly);

        await PublishAsync(scope, prepared, cancellationToken)
            .ConfigureAwait(false);

        return prepared.Token;
    }

    /// <summary>
    ///     Prepares a token for the position; a null position starts at the first match. The index is the 1-based
    ///     position of the boundary row in the result set, or 0 when the cursor starts at the first match.
    /// </summary>
    internal Prepared Prepare(
        ScimProvisioningScope scope,
        string binding,
        string revision,
        ScimSearchPosition? position,
        bool backward,
        TimeSpan lifetime,
        int maxEncodedBytes,
        bool referenceOnly,
        ScimSearchRequest? request = null,
        int index = 0
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEncodedBytes);
        var issued = _clock
            .GetUtcNow()
            .ToUniversalTime();

        if (!CanIssueAt(issued, lifetime))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The configured cursor lifetime exceeds the available UTC timestamp range.");
        }

        var expires = issued + lifetime;
        var state = new Envelope(
            Context(scope, binding),
            revision,
            expires,
            position,
            backward,
            null,
            request?.CountBinding,
            request?.CountFromBody,
            index);

        var protectedState = Protect(state);
        if (!referenceOnly
            && FitsWireBudget(protectedState.Length, maxEncodedBytes))
        {
            var inline = WirePrefix + Base64Url.EncodeToString(protectedState);
            return PreparedToken(inline, protectedState, null, expires);
        }

        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var referenceBytes = Protect(
            state with
            {
                Position = null,
                Reference = key,
                Revision = RevisionKey(state.Revision),
            });

        if (!FitsWireBudget(referenceBytes.Length, maxEncodedBytes))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The continuation exceeds the available transport budget.");
        }

        return PreparedToken(
            WirePrefix + Base64Url.EncodeToString(referenceBytes),
            referenceBytes,
            (key, protectedState),
            expires);
    }

    internal static bool CanIssueAt(
        DateTimeOffset issued,
        TimeSpan lifetime
    ) => lifetime <= DateTimeOffset.MaxValue - issued;

    // WHY: Unpadded Base64url uses one ASCII character per six bits, rounded up.
    private static bool FitsWireBudget(
        int bytes,
        int limit
    ) => WirePrefix.Length + (bytes * 8L + 5) / 6 <= limit;

    private Prepared PreparedToken(
        string token,
        byte[] wire,
        (string Key, byte[] Bytes)? reference,
        DateTimeOffset expires
    )
    {
        byte[] proof;
        try
        {
            proof = _protector.Protect([]);
        }
        catch (CryptographicException)
        {
            throw Unavailable();
        }

        var proofKey = TryKeyId(wire, out var keyId) && TryKeyId(proof, out var proofId) && keyId == proofId
            ? FormatProofKey(keyId)
            : WireProofKey(wire);

        return new Prepared(token, reference, expires, proofKey, proof);
    }

    internal async Task PublishAsync(
        ScimProvisioningScope scope,
        Prepared prepared,
        CancellationToken cancellationToken
    )
    {
        if (prepared.Reference is { } reference)
        {
            await _store
                .SaveAsync(scope, reference.Key, reference.Bytes, prepared.Expires, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Microsoft keys share a probe. For opaque providers an exact wire receipt proves prior issuance.
        await _store
            .RetainIssuerProofAsync(scope, prepared.ProofKey, prepared.Proof, prepared.Expires, cancellationToken)
            .ConfigureAwait(false);
    }

    private static string WireProofKey(
        byte[] bytes
    ) => "wire-proof:" + Convert.ToHexString(SHA256.HashData(bytes));

    private static string FormatProofKey(
        Guid keyId
    ) => "key-proof:" + keyId.ToString("N");

    private static bool TryKeyId(
        byte[] bytes,
        out Guid keyId
    )
    {
        keyId = Guid.Empty;
        if (bytes.Length < 20
            || !bytes
                .AsSpan(0, 4)
                .SequenceEqual((ReadOnlySpan<byte>)[0x09, 0xf0, 0xc9, 0xf0]))
        {
            return false;
        }

        keyId = new Guid(bytes.AsSpan(4, 16));

        return true;
    }

    private static string RevisionKey(
        string revision
    ) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revision)));

    private static string Context(
        ScimProvisioningScope scope,
        string binding
    ) => Convert.ToHexString(
        SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    scope.TenantId,
                    scope.SourceId,
                    scope.ActorId,
                    binding,
                })));

    private byte[] Protect(
        Envelope state
    )
    {
        var clear = JsonSerializer.SerializeToUtf8Bytes(state);
        try
        {
            var ciphertext = _protector.Protect(clear);

            return ReferenceEquals(ciphertext, clear)
                ? (byte[])ciphertext.Clone()
                : ciphertext;
        }
        catch (CryptographicException)
        {
            throw Unavailable();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    private async Task<Envelope> UnprotectAsync(
        byte[] bytes,
        ScimProvisioningScope scope,
        bool trustedStore,
        CancellationToken cancellationToken
    )
    {
        byte[] clear;
        try
        {
            clear = _protector.Unprotect(bytes);
        }
        catch (CryptographicException)
        {
            if (trustedStore)
            {
                throw Unavailable();
            }

            var known = TryKeyId(bytes, out var keyId);
            var proof = known
                ? await _store
                    .ReadAsync(scope, FormatProofKey(keyId), cancellationToken)
                    .ConfigureAwait(false)
                : null;

            if (proof is null
                && await _store
                    .ReadAsync(scope, WireProofKey(bytes), cancellationToken)
                    .ConfigureAwait(false) is not null)
            {
                throw Unavailable();
            }

            if (proof is not null)
            {
                try
                {
                    if (_isRevoked?.Invoke(keyId) == true)
                    {
                        throw Invalid();
                    }

                    _ = _protector.Unprotect(proof);
                }
                catch (CryptographicException)
                {
                    throw Unavailable();
                }
            }

            throw Invalid();
        }

        try
        {
            return JsonSerializer.Deserialize<Envelope>(clear) ?? throw Unavailable();
        }
        catch (JsonException)
        {
            throw Unavailable();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    private static ScimProtocolException Expired() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.ExpiredCursor,
        "The continuation expired.");

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidCursor,
        "The continuation is invalid.");

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The continuation state is unavailable.");

    internal sealed record Prepared(
        string Token,
        (string Key, byte[] Bytes)? Reference,
        DateTimeOffset Expires,
        string ProofKey,
        byte[] Proof
    )
    {
        public override string ToString() => nameof(Prepared);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Envelope(
        string Binding,
        string Revision,
        DateTimeOffset Expires,
        ScimSearchPosition? Position,
        bool Backward,
        string? Reference,
        string? CountBinding,
        bool? CountFromBody,
        int Index
    );
}
