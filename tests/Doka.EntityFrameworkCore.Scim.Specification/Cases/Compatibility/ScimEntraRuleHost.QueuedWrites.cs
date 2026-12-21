using Doka.AspNetCore.Scim;
using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimEntraRuleHost
{
    private const string Issuer = "issuer";
    private const string Recipient = "recipient";

    private static void AddQueuedWrites(
        IServiceCollection services
    )
    {
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton<Completions>();
        services.AddSingleton<IScimAsyncAuthority>(provider => provider.GetRequiredService<Completions>());
        services.AddScimProvider();
        services.AddSingleton(new ScimAsyncOptions { WorkerInterval = TimeSpan.FromMilliseconds(20) });
    }

    /// <summary>Submits a write for later execution and returns the transaction it was accepted under.</summary>
    internal async Task<string> QueueAsync(
        HttpMethod method,
        string path,
        string json,
        string actor,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Test-Principal", actor);
        request.Headers.Add("Prefer", "respond-async");
        request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");
        using var queued = await _client.SendAsync(request, cancellationToken);
        if (queued.StatusCode != HttpStatusCode.Accepted)
        {
            throw new InvalidOperationException("The write was not queued: " + queued.StatusCode + ".");
        }

        return queued
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }

    /// <summary>Reads the verified completion event of a queued write once the worker has executed it.</summary>
    internal async Task<JsonElement> CompletionAsync(
        string transaction,
        string actor,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "AsyncResults/" + transaction);
            request.Headers.Add("X-Test-Principal", actor);
            using var result = await _client.SendAsync(request, cancellationToken);
            if (result.StatusCode == HttpStatusCode.Accepted)
            {
                await Task.Delay(20, cancellationToken);
                continue;
            }

            if (result.StatusCode != HttpStatusCode.OK)
            {
                throw new InvalidOperationException("The completion answered " + result.StatusCode + ".");
            }

            var claims = await ScimSetCodec.VerifyAsync(
                await result.Content.ReadAsStringAsync(cancellationToken),
                Issuer,
                Recipient,
                _app.Services.GetRequiredService<Completions>()
                    .Key);

            return claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse);
        }
    }

    private sealed class Completions : IScimAsyncAuthority, IDisposable
    {
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public Completions()
        {
            Key = new ECDsaSecurityKey(_signer);
        }

        internal ECDsaSecurityKey Key { get; }

        public void Dispose() => _signer.Dispose();

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimProvisioningScope?>(Access.Scope(caller));

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        ) => Task.FromResult<ClaimsPrincipal?>(Principal(original.SourceId));

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAsyncGrant?>(
            new ScimAsyncGrant(
                Access.Scope(caller),
                resourceType == ScimIdentityResourceTypes.Group.Name
                    ? ScimIdentityResourceTypes.Group
                    : ScimIdentityResourceTypes.User,
                "revision",
                Issuer,
                Recipient,
                new SigningCredentials(Key, SecurityAlgorithms.EcdsaSha256)));
    }
}
