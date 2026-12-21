namespace Doka.Scim.Protocol.Accounts;

/// <summary>
///     Links a new user to the account of a user with the same key in a listed inventory and ends that user's link in
///     the same operation.
/// </summary>
/// <remarks>
///     The key resolves through the normal search with <c>eq</c> on the key attribute in each listed inventory, the
///     writing user excluded. One match with a live link hands the account over; no match leaves the user to the
///     host binding; several matches are an error.
/// </remarks>
[PublicAPI]
public sealed class ScimAccountTakeover
{
    /// <summary>Configures the key attribute and the inventories whose users can hand over their account.</summary>
    public ScimAccountTakeover(
        ScimFilterPath key,
        IEnumerable<ScimAccountInventory> inventories
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(inventories);
        Key = key;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        Inventories = inventories.ToImmutableArray();
        if (Inventories.IsEmpty
            || Inventories.Any(inventory => string.IsNullOrWhiteSpace(inventory.Tenant)
                || string.IsNullOrWhiteSpace(inventory.Source))
            || Inventories
                .Distinct()
                .Count()
            != Inventories.Length)
        {
            throw new ArgumentException("Expected distinct nonempty inventories.", nameof(inventories));
        }
    }

    /// <summary>Gets the SCIM attribute whose value names the same person in every listed inventory.</summary>
    public ScimFilterPath Key { get; }

    /// <summary>Gets the inventories whose users can hand over their account.</summary>
    public ImmutableArray<ScimAccountInventory> Inventories { get; }
}
