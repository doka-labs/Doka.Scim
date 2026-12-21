namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Data-minimal host diagnostics for the current lookup outcome and the evidence actually used.</summary>
[PublicAPI]
public interface IScimPtrDiagnostics
{
    /// <summary>Observes the scoped decision without revealing names, token, certificate, or peer address.</summary>
    void Observe(
        ScimEndpointBindingId binding,
        string policyRevision,
        ScimPtrResult? lookup,
        ScimPtrUse use
    );
}
