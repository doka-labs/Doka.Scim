namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimCredentialProcessor
{
    /// <summary>Compares a candidate with one authorized, source-owned verifier under its recorded
    /// parameters.</summary>
    /// <remarks>The caller establishes object and credential-comparison authority before supplying the stored verifier.
    /// This operation shares the assignment KDF capacity and leaves the verifier and assignment policy
    /// untouched.</remarks>
    public async Task<bool> VerifyAsync(
        ScimProvisioningScope scope,
        ScimPasswordVerifier verifier,
        ReadOnlyMemory<char> candidate,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(verifier);
        cancellationToken.ThrowIfCancellationRequested();
        if (_capacity is null
            || _cryptography is null
            || verifier.RecordVersion != 1
            || verifier.Preparation != "OpaqueString-Unicode18-UTF8"
            || verifier.Algorithm != "argon2id"
            || verifier.AlgorithmVersion != 19
            || verifier.PepperContext is null != verifier.PepperReference is null
            || !(_profile.Matches(verifier)
                || s_baseline.Matches(verifier)
                || s_highCost.Matches(verifier)
                || _profile.HistoricalProfiles.Any(profile => profile.Matches(verifier))))
        {
            throw Unavailable();
        }

        ScimPreparedPassword prepared;
        try
        {
            prepared = _preparation.PrepareForComparison(candidate.Span);
        }
        catch (ArgumentException)
        {
            return false;
        }

        using (prepared)
        {
            await _capacity
                .EnterAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                return await Task
                    .Run(() => Compare(scope, prepared, verifier, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _capacity.Exit();
            }
        }
    }

    private bool Compare(
        ScimProvisioningScope scope,
        ScimPreparedPassword prepared,
        ScimPasswordVerifier verifier,
        CancellationToken cancellationToken
    )
    {
        var tag = new byte[verifier.Tag.Length];
        Span<byte> mac = stackalloc byte[32];
        try
        {
            if (verifier is { PepperReference: { } reference, PepperContext: { } context })
            {
                var key = _pepper?.ResolveVersion(scope, context, reference) ?? throw Unavailable();
                if (key.ContextId != context
                    || key.VersionedKeyReference != reference)
                {
                    throw Unavailable();
                }

                ScimPepperMessage.Compute(key, prepared.GetUtf8Bytes(), mac);
                Cryptography.Derive(mac, verifier.Salt, verifier.MemoryKiB, verifier.Iterations, verifier.Lanes, tag);
            }
            else
            {
                Cryptography.Derive(
                    prepared.GetUtf8Bytes(),
                    verifier.Salt,
                    verifier.MemoryKiB,
                    verifier.Iterations,
                    verifier.Lanes,
                    tag);
            }

            cancellationToken.ThrowIfCancellationRequested();

            return CryptographicOperations.FixedTimeEquals(tag, verifier.Tag);
        }

        // WHY: Pepper and cryptography exceptions can carry credential material in their messages or inner exceptions,
        // so they are replaced rather than wrapped; after cancellation any failure reports the cancellation.
        catch when (!cancellationToken.IsCancellationRequested)
        {
            throw Unavailable();
        }
        catch
        {
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tag);
            CryptographicOperations.ZeroMemory(mac);
        }
    }
}
