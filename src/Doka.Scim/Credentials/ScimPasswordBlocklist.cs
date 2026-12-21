namespace Doka.Scim;

/// <summary>
///     Checks new credential assignments against the selected local corpus and authorized contextual values.
/// </summary>
[PublicAPI]
public sealed class ScimPasswordBlocklist
{
    private static readonly ScimPasswordPreparation s_preparation = new();
    private readonly Lazy<Task<ScimPasswordBlocklistIndex>> _loader;

    internal ScimPasswordBlocklist(
        Func<ScimPasswordBlocklistIndex> load
    )
    {
        // WHY: The corpus is decoded once on the thread pool so that every activating caller can stop its own wait on
        // cancellation while the shared load continues; a synchronous Lazy would block the first caller until done.
        _loader = new Lazy<Task<ScimPasswordBlocklistIndex>>(
            () => Task.Run(load),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Gets the offline policy backed by the pinned assembly resource.</summary>
    public static ScimPasswordBlocklist Default { get; } = new(ScimPasswordBlocklistIndex.LoadEmbedded);

    /// <summary>
    ///     Starts coordinated initialization when this policy is selected. Caller cancellation ends only its own wait.
    /// </summary>
    public Task ActivateAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return WaitAsync(_loader.Value, cancellationToken);
    }

    /// <summary>Waits within the caller's existing budget for an already activated policy.</summary>
    public Task WaitUntilReadyAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_loader.IsValueCreated)
        {
            throw new InvalidOperationException("The selected SCIM password policy has not been activated.");
        }

        return WaitAsync(_loader.Value, cancellationToken);
    }

    private static async Task WaitAsync(
        Task<ScimPasswordBlocklistIndex> loading,
        CancellationToken cancellationToken
    )
    {
        await loading
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    ///     Checks the full prepared UTF-8 candidate. Supply only context values authorized for observable policy use.
    /// </summary>
    public bool Allows(
        ReadOnlySpan<byte> prepared,
        IEnumerable<string> authorizedContext
    )
    {
        ArgumentNullException.ThrowIfNull(authorizedContext);
        if (!_loader.IsValueCreated
            || !_loader.Value.IsCompletedSuccessfully)
        {
            throw new InvalidOperationException("The selected SCIM password policy is unavailable.");
        }

        var key = CaselessKey(prepared);
        try
        {
            if (_loader
                .Value
                .GetAwaiter()
                .GetResult()
                .Contains(key))
            {
                return false;
            }

            foreach (var value in authorizedContext)
            {
                ScimPreparedPassword context;
                try
                {
                    context = s_preparation.PrepareForComparison(value);
                }
                catch (ArgumentException)
                {
                    // WHY: A context that cannot be an OpaqueString cannot equal an accepted candidate.
                    continue;
                }

                using (context)
                {
                    var prefix = CaselessKey(context.GetUtf8Bytes());
                    try
                    {
                        if (key
                                .AsSpan()
                                .StartsWith(prefix)
                            && ValidSuffix(key.AsSpan(prefix.Length)))
                        {
                            return false;
                        }
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(prefix);
                    }
                }
            }

            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static bool ValidSuffix(
        ReadOnlySpan<byte> suffix
    )
    {
        if (!suffix.IsEmpty
            && suffix[^1] is >= 0x21 and <= 0x2F or >= 0x3A and <= 0x40 or >= 0x5B and <= 0x60 or >= 0x7B and <= 0x7E)
        {
            suffix = suffix[..^1];
        }

        return suffix.Length <= 4 && !suffix.ContainsAnyExceptInRange((byte)'0', (byte)'9');
    }

    private static byte[] CaselessKey(
        ReadOnlySpan<byte> prepared
    )
    {
        if (prepared.IsEmpty)
        {
            throw new ArgumentException("Expected a complete prepared password.", nameof(prepared));
        }

        var scalars = new List<int>(prepared.Length);
        List<int>? folded = null;
        try
        {
            while (!prepared.IsEmpty)
            {
                if (Rune.DecodeFromUtf8(prepared, out var rune, out var consumed) != OperationStatus.Done)
                {
                    throw new ArgumentException("Expected a complete prepared password.", nameof(prepared));
                }

                scalars.Add(rune.Value);
                prepared = prepared[consumed..];
            }

            folded = ScimStringComparison.GetCaselessScalars(scalars);
            var result = new byte[folded.Sum(scalar => new Rune(scalar).Utf8SequenceLength)];
            var offset = 0;

            // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
            // arrays or spans.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < folded.Count; i++)
            {
                var scalar = folded[i];
                offset += new Rune(scalar).EncodeToUtf8(result.AsSpan(offset));
            }

            return result;
        }
        finally
        {
            CollectionsMarshal
                .AsSpan(scalars)
                .Clear();

            if (folded is not null)
            {
                CollectionsMarshal
                    .AsSpan(folded)
                    .Clear();
            }
        }
    }
}
