namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private ScimAccessTrail? _trail;

    /// <summary>
    ///     Runs a call of the host and records it for the access audit. A call that serves a request, a file run or an
    ///     accepted operation belongs to that access and is not recorded again.
    /// </summary>
    private Task<TResult> ObserveAsync<TResult>(
        ScimProvisioningScope scope,
        string method,
        Func<ScimProvisioningScope, Task<TResult>> run,
        CancellationToken cancellationToken
    )
    {
        if (_trail is not { IsActive: true } trail)
        {
            return run(scope);
        }

        var evidence = ScimAccessEvidence.Of(scope);
        var call = new ScimAccessCall(ScimAccessOrigin.Local, Guid.NewGuid(), ScimAccessOperations.Of(method), false);

        return trail.ObserveAsync(
            call,
            evidence,
            () => run(scope.WithTransactionEvidence(evidence.Transaction)),
            cancellationToken);
    }
}
