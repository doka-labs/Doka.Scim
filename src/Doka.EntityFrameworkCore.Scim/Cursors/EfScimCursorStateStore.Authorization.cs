namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimCursorStateStore<TContext>
{
    private const string ActorFence = "cursor-auth:actor";
    private const int UpdateAttempts = 10;

    public async Task InvalidateAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    ) => await UpdateAsync(scope, ActorFence, _ => new PolicyState(NewEpoch(), string.Empty), cancellationToken)
        .ConfigureAwait(false);

    public async Task<ScimCursorAuthorizationStamp> ObserveAsync(
        ScimProvisioningScope scope,
        string audience,
        string revision,
        Func<string, bool> mayContinuePrior,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(mayContinuePrior);
        var actor = await UpdateAsync(
                scope,
                ActorFence,
                prior => prior ?? new PolicyState(NewEpoch(), string.Empty),
                cancellationToken)
            .ConfigureAwait(false);

        var state = await UpdateAsync(
                scope,
                "cursor-auth:audience:" + audience,
                prior => prior?.Revision == revision
                    ? prior
                    : new PolicyState(
                        prior is not null && mayContinuePrior(prior.Revision)
                            ? prior.Epoch
                            : NewEpoch(),
                        revision),
                cancellationToken)
            .ConfigureAwait(false);

        return new ScimCursorAuthorizationStamp(actor.Epoch, state.Epoch, state.Revision);
    }

    public async Task<bool> IsCurrentAsync(
        ScimProvisioningScope scope,
        string audience,
        ScimCursorAuthorizationStamp expected,
        CancellationToken cancellationToken
    )
    {
        var actor = Decode(
            await ReadAsync(scope, ActorFence, cancellationToken)
                .ConfigureAwait(false));

        var state = Decode(
            await ReadAsync(scope, "cursor-auth:audience:" + audience, cancellationToken)
                .ConfigureAwait(false));

        return actor?.Epoch == expected.Actor
            && state?.Epoch == expected.Audience
            && state.Revision == expected.Revision;
    }

    private async Task<PolicyState> UpdateAsync(
        ScimProvisioningScope scope,
        string key,
        Func<PolicyState?, PolicyState> update,
        CancellationToken cancellationToken
    )
    {
        EnsureIndependentCommit();
        var storage = StorageKey(scope, key);
        for (var attempt = 0; attempt < UpdateAttempts; attempt++)
        {
            if (attempt > 0)
            {
                await ScimConflictBackoff
                    .DelaySharedRowAsync(attempt - 1, cancellationToken)
                    .ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var bytes = await ReadAsync(scope, key, cancellationToken)
                .ConfigureAwait(false);

            var prior = Decode(bytes);
            var next = update(prior);
            if (next == prior)
            {
                return next;
            }

            var replacement = JsonSerializer.SerializeToUtf8Bytes(next);
            if (bytes is null)
            {
                try
                {
                    await SaveAsync(scope, key, replacement, DateTimeOffset.MaxValue, cancellationToken)
                        .ConfigureAwait(false);

                    return next;
                }
                catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.ServiceUnavailable)
                {
                    if (await ReadAsync(scope, key, cancellationToken)
                        .ConfigureAwait(false) is null)
                    {
                        throw;
                    }
                }
            }
            else
            {
                try
                {
                    var written = await _context
                        .Set<ScimCursorReference>()
                        .Where(row => row.StorageKey == storage && row.ProtectedState == bytes)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(row => row.ProtectedState, replacement),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (written == 1)
                    {
                        return next;
                    }
                }
                catch (DbException)
                {
                    throw Unavailable();
                }
            }
        }

        throw Unavailable();
    }

    private static string NewEpoch() => Guid
        .NewGuid()
        .ToString("N");

    private static PolicyState? Decode(
        byte[]? bytes
    )
    {
        if (bytes is null)
        {
            return null;
        }

        try
        {
            var data = JsonSerializer.Deserialize<PolicyState>(bytes);

            // WHY: Deserialized JSON can omit the revision despite the record's non-nullable annotation.
            // ReSharper disable once RedundantAlwaysMatchSubpattern
            return data is { Epoch.Length: 32, Revision: not null } && Guid.TryParseExact(data.Epoch, "N", out _)
                ? data
                : throw Unavailable();
        }
        catch (JsonException)
        {
            throw Unavailable();
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record PolicyState(
        string Epoch,
        string Revision
    );
}
