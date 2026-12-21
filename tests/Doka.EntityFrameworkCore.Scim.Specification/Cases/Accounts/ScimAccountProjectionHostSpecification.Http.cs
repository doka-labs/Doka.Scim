namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    private protected sealed class SourceAccess : IScimProvisioningAccessResolver
    {
        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(
            caller.Identity?.Name is { } source
                ? new ScimProvisioningAccess(
                    new ScimProvisioningScope(
                        source == "csv"
                            ? "partner"
                            : "tenant",
                        source,
                        source),
                    new Uri("https://accounts.example/scim"),
                    _ => true,
                    (_, _) => true,
                    (_, _) => true)
                : null);
    }
}
