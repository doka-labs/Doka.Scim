using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Search_ComparisonOrActorRevokedAfterTheQuotaCommitted_Returns403(
        bool revokeComparison
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var revocation = await StartRevocationHostAsync(revokeComparison, cancellationToken);

        // Act
        var reply = await PostAsync(revocation.Client, "Users/.search", "one", RawSampleSearch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdmitLocalAsync_ComparisonRevokedAfterTheQuotaCommitted_Throws403AndLogsOnlyDenials(
        bool revokeComparison
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var revocation = await StartRevocationHostAsync(revokeComparison, cancellationToken);
        await PostAsync(revocation.Client, "Users/.search", "one", RawSampleSearch, cancellationToken);
        _access.Revoked.TryRemove("one", out _);
        revocation.Faults.AfterExchange = () => revocation.Permitted.Value = false;
        revocation.Permitted.Value = true;

        // Act
        var error = await AdmitLocallyAsync(cancellationToken);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(2, revocation.Evidence.Entries.Count);
        Assert.All(
            revocation.Evidence.Entries,
            entry => Assert.Contains("status 403", entry, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Search_PermissionRestoredAfterTwoRevokedAdmissions_Returns429BecauseBothChargesStand(
        bool revokeComparison
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var revocation = await StartRevocationHostAsync(revokeComparison, cancellationToken);
        await PostAsync(revocation.Client, "Users/.search", "one", RawSampleSearch, cancellationToken);
        _access.Revoked.TryRemove("one", out _);
        revocation.Faults.AfterExchange = () => revocation.Permitted.Value = false;
        revocation.Permitted.Value = true;
        await AdmitLocallyAsync(cancellationToken);
        revocation.Permitted.Value = true;
        revocation.Faults.AfterExchange = null;

        // Act
        var reply = await PostAsync(revocation.Client, "Users/.search", "one", RawSampleSearch, cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    private async Task<ScimProtocolException?> AdmitLocallyAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = _apps[0]
            .Services
            .CreateAsyncScope();

        var admission = di.ServiceProvider.GetRequiredService<IScimPasswordCandidateAdmission>();
        var scope = new ScimProvisioningScope("tenant", "source", "one");
        try
        {
            await admission.AdmitLocalAsync(scope, 1, cancellationToken);
            return null;
        }
        catch (ScimProtocolException refused)
        {
            return refused;
        }
    }

    private async Task<Revocation> StartRevocationHostAsync(
        bool revokeComparison,
        CancellationToken cancellationToken
    )
    {
        var permitted = new Flag { Value = true };
        var faults = new FaultSwitch
        {
            AfterExchange = () =>
            {
                if (revokeComparison)
                {
                    permitted.Value = false;
                }
                else
                {
                    _access.Revoked.TryAdd("one", true);
                }
            },
        };

        var evidence = new AdmissionLog();
        var client = await StartAsync(
            new ScimSearchRateOptions
            {
                CanComparePassword = _ => permitted.Value,
                CandidateAggregate = new ScimSearchRateBudget(2, 1, TimeSpan.FromDays(1)),
            },
            services =>
            {
                ReplaceStore(services, faults);
                services.AddSingleton<ILoggerProvider>(evidence);
            },
            cancellationToken);

        return new Revocation(client, faults, permitted, evidence);
    }

    private sealed record Revocation(
        HttpClient Client,
        FaultSwitch Faults,
        Flag Permitted,
        AdmissionLog Evidence
    );
}
