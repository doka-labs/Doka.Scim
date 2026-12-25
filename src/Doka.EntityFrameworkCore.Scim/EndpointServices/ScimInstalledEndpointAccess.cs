namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Single-service installed permissions. Installation, revocation and synchronous admission of a service
/// effect share one revision fence.</summary>
[PublicAPI]
public sealed class ScimInstalledEndpointAccess : IScimEndpointAccessPolicy
{
    private readonly Action<ScimEndpointAccess, ScimEndpointDecision> _admit;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<ScimEndpointAccess, ScimEndpointSelection> _installed = [];

    /// <summary>Creates an empty set of installed permissions.</summary>
    /// <param name="admit">
    ///     Performs the effect of an admitted access. It runs inside the lock that installation and withdrawal take.
    /// </param>
    /// <param name="clock">Checks the validity of a decision; the system clock when omitted.</param>
    public ScimInstalledEndpointAccess(
        Action<ScimEndpointAccess, ScimEndpointDecision> admit,
        TimeProvider? clock = null
    )
    {
        ArgumentNullException.ThrowIfNull(admit);
        _admit = admit;
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<ScimEndpointSelection?> SelectAsync(
        ScimEndpointAccess access,
        ScimEndpointPeer peer,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(peer);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_installed.GetValueOrDefault(Route(access)));
        }
    }

    /// <inheritdoc />
    public Task<bool> UseIfCurrentAsync(
        ScimEndpointAccess access,
        ScimEndpointDecision decision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(decision);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_installed.TryGetValue(Route(access), out var current)
                || decision.PolicyRevision != current.Revision
                || decision.ValidUntil <= _clock.GetUtcNow()
                || !current
                    .Members
                    .Select(item => item.Binding)
                    .SequenceEqual(decision.Members)
                || !decision.Permissions.Contains(access.Permission, StringComparer.Ordinal)
                || !decision.TryConsume())
            {
                return Task.FromResult(false);
            }

            _admit(access, decision);

            return Task.FromResult(true);
        }
    }

    /// <summary>Installs the authorized selection for an exact route after qualified provisioning/delivery
    /// completes.</summary>
    public string Install(
        ScimEndpointAccess access,
        IReadOnlyList<ScimEndpointGrant> members,
        bool aggregate = false,
        TimeSpan? maximumPtrStaleness = null
    )
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(members);
        if (maximumPtrStaleness <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumPtrStaleness));
        }

        var copy = members
            .Select(item => item with
            {
                AuthorizedPermissions = item.AuthorizedPermissions.ToImmutableArray(),
                Certificate = item.Certificate is null
                    ? null
                    : item.Certificate with
                    {
                        Anchors = item.Certificate.Anchors.ToImmutableArray(),
                        Intermediates = item.Certificate.Intermediates.ToImmutableArray(),
                    },
            })
            .ToImmutableArray();

        var selection = new ScimEndpointSelection(
            Guid
                .NewGuid()
                .ToString("N"),
            copy)
        {
            Aggregate = aggregate,
            MaximumPtrStaleness = maximumPtrStaleness,
        };

        lock (_gate)
        {
            _installed[Route(access)] = selection;
        }

        return selection.Revision;
    }

    /// <summary>Withdraws this route immediately, including all pending access checks at earlier revisions.</summary>
    public bool Withdraw(
        ScimEndpointAccess access
    )
    {
        ArgumentNullException.ThrowIfNull(access);
        lock (_gate)
        {
            return _installed.Remove(Route(access));
        }
    }

    private static ScimEndpointAccess Route(
        ScimEndpointAccess access
    ) => access.ApplicationType switch
    {
        var role when string.Equals(role, ScimCanonicalValues.DeviceControl, StringComparison.OrdinalIgnoreCase) =>
            access with
            {
                ApplicationType = ScimCanonicalValues.DeviceControl,
            },
        var role when string.Equals(role, ScimCanonicalValues.Telemetry, StringComparison.OrdinalIgnoreCase) =>
            access with
            {
                ApplicationType = ScimCanonicalValues.Telemetry,
            },
        _ => throw new ArgumentException("The selected endpoint service role is invalid.", nameof(access)),
    };
}
