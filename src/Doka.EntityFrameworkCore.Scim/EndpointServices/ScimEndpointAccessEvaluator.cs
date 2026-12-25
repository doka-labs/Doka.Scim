namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Per-access RFC 9944 checks for a consuming control or telemetry service. Only a current fenced service
///     decision can admit an operation.
/// </summary>
[PublicAPI]
public sealed partial class ScimEndpointAccessEvaluator
{
    private readonly TimeProvider _clock;
    private readonly IScimEndpointCredentials _credentials;
    private readonly IScimEndpointAccessPolicy _policy;
    private readonly IScimPtrDiagnostics? _ptrDiagnostics;
    private readonly IScimEndpointReverseDns? _reverseDns;

    /// <summary>Creates the evaluator for one consuming service.</summary>
    /// <param name="policy">Selects the bindings of a connection and consumes the decision.</param>
    /// <param name="credentials">Verifies tokens and external authentication.</param>
    /// <param name="reverseDns">
    ///     Answers the reverse lookup for a SAN dNSName. Without it such a certificate is never accepted.
    /// </param>
    /// <param name="clock">Checks validity periods; the system clock when omitted.</param>
    /// <param name="ptrDiagnostics">
    ///     Receives the outcome of each reverse lookup. Without it the outcome is not reported.
    /// </param>
    public ScimEndpointAccessEvaluator(
        IScimEndpointAccessPolicy policy,
        IScimEndpointCredentials credentials,
        IScimEndpointReverseDns? reverseDns = null,
        TimeProvider? clock = null,
        IScimPtrDiagnostics? ptrDiagnostics = null
    )
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(credentials);
        _policy = policy;
        _credentials = credentials;
        _reverseDns = reverseDns;
        _ptrDiagnostics = ptrDiagnostics;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Authenticates every selected binding and applies the current permission at the host's decision
    /// boundary.</summary>
    public async Task<bool> TryUseAsync(
        ScimEndpointAccess access,
        ScimEndpointPeer peer,
        ReadOnlyMemory<byte> token,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(peer);
        if (!IsUsable(access, peer))
        {
            return false;
        }

        var selection = await _policy
            .SelectAsync(access, peer, cancellationToken)
            .ConfigureAwait(false);

        if (selection is null
            || string.IsNullOrEmpty(selection.Revision)
            || selection.MaximumPtrStaleness <= TimeSpan.Zero)
        {
            return false;
        }

        var members = selection.Members.ToArray();
        if (members.Length == 0
            || (!selection.Aggregate && members.Length != 1))
        {
            return false;
        }

        HashSet<(string Source, string App)> ids = [];
        var permissions = new HashSet<string>(StringComparer.Ordinal);
        var until = peer.ValidUntil;
        foreach (var member in members)
        {
            if (!IsDistinctBinding(access, member, ids))
            {
                return false;
            }

            if (await AuthenticateMemberAsync(member, peer, token, selection, until, cancellationToken)
                    .ConfigureAwait(false) is not { } memberUntil)
            {
                return false;
            }

            until = memberUntil;
            permissions.UnionWith(member.AuthorizedPermissions);
        }

        if (!permissions.Contains(access.Permission)
            || !peer.IsActive
            || until <= _clock.GetUtcNow())
        {
            return false;
        }

        var decision = new ScimEndpointDecision(
            selection.Revision,
            peer,
            members
                .Select(member => member.Binding)
                .ToImmutableArray(),
            permissions
                .Order(StringComparer.Ordinal)
                .ToImmutableArray(),
            until);

        try
        {
            return await _policy
                .UseIfCurrentAsync(access, decision, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            decision.EndAdmission();
        }
    }

    /// <summary>Authenticates one selected binding by its mode and returns the access limit narrowed by its
    /// evidence, or null when the binding does not authenticate.</summary>
    private async Task<DateTimeOffset?> AuthenticateMemberAsync(
        ScimEndpointGrant member,
        ScimEndpointPeer peer,
        ReadOnlyMemory<byte> token,
        ScimEndpointSelection selection,
        DateTimeOffset until,
        CancellationToken cancellationToken
    )
    {
        var id = member.Binding;
        var certificateRequired =
            member.Mode is ScimEndpointAuthentication.Certificate or ScimEndpointAuthentication.Both;

        if (certificateRequired != member.Certificate is not null)
        {
            return null;
        }

        if (certificateRequired)
        {
            var expires = await CheckCertificateAsync(member, peer, selection, cancellationToken)
                .ConfigureAwait(false);

            if (expires is null)
            {
                return null;
            }

            until = Earlier(until, expires.Value);
        }

        if (member.Mode is ScimEndpointAuthentication.Token or ScimEndpointAuthentication.Both)
        {
            if (token.IsEmpty
                || token.Length > 2000
                || !peer.MatchesToken(token.Span)
                || !await _credentials
                    .VerifyTokenAsync(id, peer, token, cancellationToken)
                    .ConfigureAwait(false))
            {
                return null;
            }
        }

        if (member.Mode == ScimEndpointAuthentication.Prearranged)
        {
            var expires = await _credentials
                .VerifyExternalAsync(id, peer, cancellationToken)
                .ConfigureAwait(false);

            if (expires is null)
            {
                return null;
            }

            until = Earlier(until, expires.Value);
        }

        return until;
    }

    private bool IsUsable(
        ScimEndpointAccess access,
        ScimEndpointPeer peer
    ) => !string.IsNullOrEmpty(access.Tenant)
        && !string.IsNullOrEmpty(access.Service)
        && !string.IsNullOrEmpty(access.Device)
        && !string.IsNullOrEmpty(access.Permission)
        && Role(access.ApplicationType)
        && peer.IsActive
        && peer.ValidUntil > _clock.GetUtcNow()
        && (peer.AttestedTenant is null
            || (peer.AttestedTenant == access.Tenant && peer.AttestedService == access.Service));

    /// <summary>Checks that a selected binding belongs to this access and was not selected before.</summary>
    private static bool IsDistinctBinding(
        ScimEndpointAccess access,
        ScimEndpointGrant member,
        HashSet<(string Source, string App)> ids
    )
    {
        var id = member.Binding;

        return id.Tenant == access.Tenant
            && id.Service == access.Service
            && Role(id.ApplicationType)
            && id.ApplicationType.Equals(access.ApplicationType, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(id.Source)
            && !string.IsNullOrEmpty(id.EndpointApp)
            && !string.IsNullOrEmpty(id.CredentialRevision)
            && id.ResourceRevision > 0
            && ids.Add((id.Source, id.EndpointApp))
            && Enum.IsDefined(member.Mode);
    }

    private static bool SameDns(
        string actual,
        string expected
    ) => ScimCertificateSubjectName.IsValid(actual)
        && !actual.Contains('=', StringComparison.Ordinal)
        && actual
            .AsSpan()
            .TrimEnd('.')
            .Equals(
                expected
                    .AsSpan()
                    .TrimEnd('.'),
                StringComparison.OrdinalIgnoreCase);

    private static bool Role(
        string value
    ) => string.Equals(value, ScimCanonicalValues.DeviceControl, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, ScimCanonicalValues.Telemetry, StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset Earlier(
        DateTimeOffset first,
        DateTimeOffset second
    ) => first < second
        ? first
        : second;
}
