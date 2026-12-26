using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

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
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            // WHY: The staged effect belongs to the write of the provider only when this context is the one that
            // holds the open write transaction.
            if (change.Before is not null
                && change.After is not null
                && context.Database.CurrentTransaction is not null)
            {
                Staged.Enqueue(
                    Assert.IsType<string>(
                        change
                            .After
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

        public bool TryGetComparisonKey(
            string value,
            [NotNullWhen(true)] out string? key
        ) => _inner.TryGetComparisonKey(value, out key);

        public bool TryGetFragmentComparisonKey(
            string value,
            [NotNullWhen(true)] out string? key
        ) => _inner.TryGetFragmentComparisonKey(value, out key);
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
