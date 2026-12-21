namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Collects what an operation learned about its scope and effect for the access audit of the host.</summary>
internal sealed class ScimAccessEvidence
{
    internal string? Actor { get; private set; }

    internal string? Effect { get; private set; }

    internal string? Source { get; private set; }

    internal string? Tenant { get; private set; }

    internal ScimTransactionEvidence Transaction { get; } = new();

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
                ? "NoChange"
                : "Committed";
        }
    }
}
