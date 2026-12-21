namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Assigns registered custom read-only attributes inside the host's SCIM transaction on creation and for new
/// owners of server-generated fields during an update.</summary>
/// <typeparam name="TContext">The application's registered relational context.</typeparam>
[PublicAPI]
public interface IScimReadOnlyAttributeGenerator<in TContext>
    where TContext : DbContext
{
    /// <summary>Returns authoritative values keyed by canonical JSON Pointer, or an empty dictionary for an unrelated
    /// resource.
    /// The document is the validated ordinary resource draft, with credentials redacted. On update,
    /// the provider retains existing assignments even when a generator supplies them again.</summary>
    /// <remarks>The provider owns commit and rollback. Generators must tolerate a retried transaction and must not
    /// perform
    /// irreversible external actions. Duplicate assignments fail the write.</remarks>
    Task<IReadOnlyDictionary<string, JsonElement>> GenerateAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        JsonElement submitted,
        CancellationToken cancellationToken
    );

    /// <summary>Assigns read-only children of writable confidential objects. Targets are canonical JSON Pointers
    /// resolved against the final object and list positions. The ordinary draft excludes confidential values.</summary>
    /// <remarks>Called once per applicable write when eligible targets exist. A generator may omit optional targets.
    /// Returned keys must belong to this batch and may have only one supplier across both generator methods.</remarks>
    Task<IReadOnlyDictionary<string, JsonElement>> GeneratePrivateChildrenAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        JsonElement submitted,
        IReadOnlyList<string> targets,
        CancellationToken cancellationToken
    ) => Task.FromResult<IReadOnlyDictionary<string, JsonElement>>(ImmutableDictionary<string, JsonElement>.Empty);
}
