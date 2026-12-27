namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Collects what an operation learned about its scope and effect for the access audit of the host.</summary>
internal sealed class ScimAccessEvidence
{
    private const string NoChange = "NoChange";

    internal string? Actor { get; private set; }

    private string? Effect { get; set; }

    /// <summary>Gets the confirmed effect of a write, or null for a read and for an unconfirmed transaction.</summary>
    internal string? ResourceEffect => Effect
        ?? Transaction.Outcome switch
        {
            ScimTransactionOutcome.Unknown => null,
            ScimTransactionOutcome.Committed when Transaction.Changed == false => NoChange,
            _ => Transaction.Outcome.ToString(),
        };

    internal string? Source { get; private set; }

    internal string? Tenant { get; private set; }

    internal ScimTransactionEvidence Transaction { get; private init; } = new();

    /// <summary>Collects the evidence of a call that names its scope itself.</summary>
    internal static ScimAccessEvidence Of(
        ScimProvisioningScope scope
    ) => new()
    {
        Tenant = scope.TenantId,
        Source = scope.SourceId,
        Actor = scope.ActorId,
        Transaction = scope.TransactionEvidence ?? new ScimTransactionEvidence(),
    };

    /// <summary>Records the scope that a grant established.</summary>
    internal void Bind(
        ScimProvisioningScope scope
    )
    {
        Tenant = scope.TenantId;
        Source = scope.SourceId;
        Actor = scope.ActorId;
    }

    internal static void Bind(
        ScimOperationContext context,
        ScimProvisioningScope scope
    ) => Bind(context, scope.TenantId, scope.SourceId, scope.ActorId);

    internal static void Bind(
        ScimOperationContext context,
        string tenant,
        string source,
        string? actor = null
    )
    {
        if (context.Get<ScimAccessEvidence>() is { } evidence)
        {
            evidence.Tenant = tenant;
            evidence.Source = source;
            evidence.Actor = actor;
        }
    }

    internal static void ObserveWrite(
        ScimOperationContext context,
        bool unchanged
    )
    {
        if (context.Get<ScimAccessEvidence>() is { } evidence)
        {
            evidence.Effect = unchanged
                ? NoChange
                : nameof(ScimTransactionOutcome.Committed);
        }
    }
}
