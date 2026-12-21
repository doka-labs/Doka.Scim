namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Identifies the directed graph of stored group memberships in one SCIM inventory.</summary>
/// <remarks>
///     Database access through this graph uses the host's privileges. SCIM client reads use the authorized resource
///     service.
/// </remarks>
[PublicAPI]
public sealed class ScimMembershipGraph : GraphAccess<string, string>
{
    private const int EffectBatch = 256;

    /// <summary>
    ///     Saves the staged changes of one membership write as one graph mutation group and returns its net change,
    ///     including cyclic self memberships.
    /// </summary>
    internal static async Task<ScimMembershipTopologyChange> SaveAsync(
        DbContext db,
        string inventory,
        Func<CancellationToken, Task<int>> save,
        CancellationToken cancellationToken
    )
    {
        var writer = db
            .Graph<ScimMembershipGraph>()
            .InGraph(inventory)
            .Structural()
            .Mutations();

        var change = new ScimMembershipTopologyChange();
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural()
                    .IncludingCyclicSelfPairs())
            .WithDirectChanges()
            .SaveChangesAsync(save, (effects, token) => ReadAsync(effects, change, token), cancellationToken)
            .ConfigureAwait(false);

        return change;
    }

    private static async Task ReadAsync(
        GraphMutationEffects<string, string, SimpleEdgeKey<string>> effects,
        ScimMembershipTopologyChange change,
        CancellationToken cancellationToken
    )
    {
        var reachability = effects.Reachability
            ?? throw new InvalidOperationException("The membership save reported no reachability change.");

        var edges = effects.DirectEdges
            ?? throw new InvalidOperationException("The membership save reported no direct edge change.");

        await foreach (var batch in reachability
            .Added
            .ReadBatchesAsync(EffectBatch, cancellationToken)
            .ConfigureAwait(false))
        {
            foreach (var pair in batch)
            {
                change.Gained.Add((pair.Source.Key, pair.Target.Key));
            }
        }

        await foreach (var batch in reachability
            .Removed
            .ReadBatchesAsync(EffectBatch, cancellationToken)
            .ConfigureAwait(false))
        {
            foreach (var pair in batch)
            {
                change.Lost.Add((pair.Source.Key, pair.Target.Key));
            }
        }

        await foreach (var batch in edges
            .ReadBatchesAsync(EffectBatch, cancellationToken)
            .ConfigureAwait(false))
        {
            foreach (var edge in batch)
            {
                if (edge.Kind == GraphDirectEdgeChangeKind.Added)
                {
                    change.AddedEdges.Add((edge.Edge.Source, edge.Edge.Target));
                }
                else if (edge.Kind == GraphDirectEdgeChangeKind.Removed)
                {
                    change.RemovedEdges.Add((edge.Edge.Source, edge.Edge.Target));
                }
            }
        }
    }

    internal static void Configure(
        ModelBuilder model
    )
    {
        model.HasGraph<ScimMembershipGraph>(graph =>
        {
            graph
                .HasIdentity("scim.membership")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<ScimJournalInventory>(instance
                => instance.HasGraphKey<string>(nameof(ScimJournalInventory.Id)));

            graph.HostNodes<ScimResourceRecord>(nodes => nodes
                .HasGraphKey<string>(nameof(ScimResourceRecord.InventoryDigest))
                .HasNodeKey(resource => resource.StorageKey)
                .HasEntity(resource => resource));

            graph.Edges<ScimGroupMemberRecord>(edges => edges
                .HasGraphKey<string>(nameof(ScimGroupMemberRecord.InventoryDigest))
                .HasSource<string>(nameof(ScimGroupMemberRecord.GroupKey))
                .HasTarget<string>(nameof(ScimGroupMemberRecord.MemberKey)));
        });
    }
}
