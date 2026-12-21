using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private sealed class StagedEffects : IScimResourceMapping<HostContext>, IScimMembershipMapping<HostContext>,
        IScimCreateMapping<HostContext>
    {
        internal ConcurrentQueue<string> Staged { get; } = new();

        public Task StageAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimStoredResource resource,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task StageAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimMembershipChangeSet changes,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task StageAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            // WHY: The staged effect belongs to the write of the provider only when this context is the one that
            // holds the open write transaction.
            if (before is not null
                && after is not null
                && context.Database.CurrentTransaction is not null)
            {
                Staged.Enqueue(
                    Assert.IsType<string>(
                        after
                            .Resource
                            .GetProperty("id")
                            .GetString(),
                        exactMatch: false));
            }

            return Task.CompletedTask;
        }
    }

    private sealed class HostNames : IScimUserNamePreparation
    {
        private readonly ScimUserNamePreparation _inner = new();

        public string GetComparisonKey(
            string value
        ) => _inner.GetComparisonKey(value);

        public string GetFragmentComparisonKey(
            string value
        ) => _inner.GetFragmentComparisonKey(value);
    }

    private class PlainWriter : IScimResourceService
    {
        private readonly EfScimStore<HostContext> _inner;

        public PlainWriter(
            EfScimStore<HostContext> inner
        )
        {
            _inner = inner;
        }

        public Task<ScimResourceSnapshot> CreateAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceInput input,
            CancellationToken cancellationToken
        ) => _inner.CreateAsync(scope, type, input, cancellationToken);

        public Task<ScimResourceSnapshot?> GetAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            CancellationToken cancellationToken
        ) => _inner.GetAsync(scope, type, id, cancellationToken);

        public Task<ScimResourceSnapshot> ReplaceAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            ScimResourceInput input,
            ScimWriteGuard? guard,
            CancellationToken cancellationToken
        ) => _inner.ReplaceAsync(scope, type, id, input, guard, cancellationToken);

        public Task<ScimResourceSnapshot> PatchAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            ImmutableArray<ScimPatchOperation> operations,
            ScimWriteGuard? guard,
            CancellationToken cancellationToken
        ) => _inner.PatchAsync(scope, type, id, operations, guard, cancellationToken);

        public Task DeleteAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            ScimWriteGuard? guard,
            CancellationToken cancellationToken
        ) => _inner.DeleteAsync(scope, type, id, guard, cancellationToken);
    }

    // WHY: The host has read through the context of the request before the Bulk endpoint runs, so that context
    // tracks rows of a unit of work the provider does not own.
    private sealed class RequestReadFilter : IStartupFilter
    {
        internal bool Enabled { get; set; }

        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next
        ) => app =>
        {
            app.Use(InvokeAsync);
            next(app);
        };

        private async Task InvokeAsync(
            HttpContext http,
            RequestDelegate next
        )
        {
            if (Enabled)
            {
                await http
                    .RequestServices
                    .GetRequiredService<HostContext>()
                    .Set<ScimResourceRecord>()
                    .LoadAsync(http.RequestAborted);
            }

            await next(http);
        }
    }
}
