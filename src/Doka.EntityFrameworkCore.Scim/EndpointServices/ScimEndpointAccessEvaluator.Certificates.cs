namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimEndpointAccessEvaluator
{
    private async Task<DateTimeOffset?> CheckCertificateAsync(
        ScimEndpointGrant member,
        ScimEndpointPeer peer,
        ScimEndpointSelection selection,
        CancellationToken cancellationToken
    )
    {
        var config = RequiredCertificate(member);
        var leaf = peer.Certificate;
        if (leaf is null
            || config.Anchors.Count == 0
            || !ScimCertificateSubjectName.IsValid(config.SubjectName))
        {
            return null;
        }

        try
        {
            using var chain = new X509Chain();
            var now = _clock.GetUtcNow();
            if (!BuildsToAnchor(chain, config, leaf, now))
            {
                return null;
            }

            if (await ChainUntilAsync(member, chain, now, cancellationToken)
                    .ConfigureAwait(false) is not { } until)
            {
                return null;
            }

            var name = config.SubjectName;
            if (name.Contains('=', StringComparison.Ordinal))
            {
                var match = config.DistinguishedNames?.Matches(name, leaf.SubjectName)
                    ?? ScimCertificateSubjectName.MatchesDistinguishedName(name, leaf.SubjectName);

                return match
                    ? until
                    : null;
            }

            return await CheckDnsNameAsync(member, peer, selection, leaf, until, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Returns the earliest expiry of the built chain's non-anchor certificates and their revocation
    /// statements, or null when a configured revocation check does not vouch for a certificate.</summary>
    private static async Task<DateTimeOffset?> ChainUntilAsync(
        ScimEndpointGrant member,
        X509Chain chain,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var revocation = RequiredCertificate(member)
            .Revocation;

        var until = DateTimeOffset.MaxValue;
        for (var i = 0; i < chain.ChainElements.Count - 1; i++)
        {
            var certificate = chain.ChainElements[i].Certificate;
            until = Earlier(until, certificate.NotAfter.ToUniversalTime());
            if (revocation is not null)
            {
                var status = await revocation
                    .CheckAsync(member.Binding, certificate, chain.ChainElements[i + 1].Certificate, cancellationToken)
                    .ConfigureAwait(false);

                if (status is null
                    || status <= now)
                {
                    return null;
                }

                until = Earlier(until, status.Value);
            }
        }

        return until;
    }

    /// <summary>Requires a DNS subject alternative name for the configured name and qualified reverse DNS evidence
    /// for the connected address.</summary>
    private async Task<DateTimeOffset?> CheckDnsNameAsync(
        ScimEndpointGrant member,
        ScimEndpointPeer peer,
        ScimEndpointSelection selection,
        X509Certificate2 leaf,
        DateTimeOffset until,
        CancellationToken cancellationToken
    )
    {
        var name = RequiredCertificate(member)
            .SubjectName;

        var san = leaf.Extensions["2.5.29.17"];
        if (san is null
            || _reverseDns is null)
        {
            return null;
        }

        var names = new X509SubjectAlternativeNameExtension(san.RawData, san.Critical).EnumerateDnsNames();
        if (names.All(dns => !SameDns(dns, name)))
        {
            return null;
        }

        var probe = Guid.NewGuid();
        var started = _clock.GetUtcNow();
        var evidence = await _reverseDns
            .ResolveAsync(probe, peer.Address, member.Binding, selection.Revision, cancellationToken)
            .ConfigureAwait(false);

        var (use, expiry) = AssessPtr(
            evidence,
            probe,
            peer.Address,
            member.Binding,
            selection,
            name,
            started,
            _clock.GetUtcNow());

        _ptrDiagnostics?.Observe(member.Binding, selection.Revision, evidence?.Result, use);

        return expiry is { } usableUntil
            ? Earlier(until, usableUntil)
            : null;
    }

    /// <summary>Builds the client chain against the configured anchors only and requires it to end at one of
    /// them.</summary>
    private static bool BuildsToAnchor(
        X509Chain chain,
        ScimEndpointCertificate config,
        X509Certificate2 leaf,
        DateTimeOffset now
    )
    {
        var validation = chain.ChainPolicy;
        validation.TrustMode = X509ChainTrustMode.CustomRootTrust;
        validation.RevocationMode = config.Revocation is null
            ? X509RevocationMode.Online
            : X509RevocationMode.NoCheck;

        validation.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        validation.VerificationTime = now.UtcDateTime;
        validation.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.2"));
        validation.DisableCertificateDownloads = true;
        foreach (var anchor in config.Anchors)
        {
            validation.CustomTrustStore.Add(anchor);
        }

        foreach (var intermediate in config.Intermediates)
        {
            validation.ExtraStore.Add(intermediate);
        }

        if (!chain.Build(leaf)
            || chain.ChainElements.Count < 2)
        {
            return false;
        }

        var root = chain.ChainElements[^1].Certificate;

        return config.Anchors.Any(anchor => anchor.RawDataMemory.Span.SequenceEqual(root.RawDataMemory.Span));
    }

    private static (ScimPtrUse Use, DateTimeOffset? Expiry) AssessPtr(
        ScimPtrEvidence? evidence,
        Guid probe,
        IPAddress address,
        ScimEndpointBindingId binding,
        ScimEndpointSelection selection,
        string name,
        DateTimeOffset started,
        DateTimeOffset now
    )
    {
        if (evidence is null
            || evidence.Probe != probe
            || !evidence.Peer.Equals(address)
            || evidence.Binding != binding
            || evidence.PolicyRevision != selection.Revision
            || !evidence.QualifiedOrigin
            || evidence.ObtainedAt > now
            || evidence.OriginalExpiry < evidence.ObtainedAt)
        {
            return (ScimPtrUse.Unqualified, null);
        }

        if (evidence.Result is not (ScimPtrResult.Positive or ScimPtrResult.TemporaryFailure)
            || evidence.Names.All(ptr => !SameDns(ptr, name)))
        {
            return (ScimPtrUse.Denied, null);
        }

        if (evidence.OriginalExpiry == evidence.ObtainedAt)
        {
            return evidence.Result == ScimPtrResult.Positive && evidence.ObtainedAt >= started
                ? (ScimPtrUse.CurrentProbeOnly, DateTimeOffset.MaxValue)
                : (ScimPtrUse.Denied, null);
        }

        if (now < evidence.OriginalExpiry)
        {
            return (ScimPtrUse.Fresh, evidence.OriginalExpiry);
        }

        if (evidence.Result != ScimPtrResult.TemporaryFailure
            || selection.MaximumPtrStaleness is not { } maximum
            || now - evidence.OriginalExpiry >= maximum)
        {
            return (ScimPtrUse.Denied, null);
        }

        var limitTicks = evidence.OriginalExpiry.UtcTicks
            + Math.Min(maximum.Ticks, DateTimeOffset.MaxValue.UtcTicks - evidence.OriginalExpiry.UtcTicks);

        return (ScimPtrUse.ServeStale, new DateTimeOffset(limitTicks, TimeSpan.Zero));
    }

    // WHY: Certificate checks run only for a member whose mode requires a configured certificate.
    private static ScimEndpointCertificate RequiredCertificate(
        ScimEndpointGrant member
    ) => member.Certificate
        ?? throw new InvalidOperationException("A certificate-checked endpoint member configures a certificate.");
}
