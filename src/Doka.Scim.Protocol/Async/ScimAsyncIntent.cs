namespace Doka.Scim.Protocol.Async;

/// <summary>Uniquely attributed single request held for asynchronous completion.</summary>
/// <remarks>
///     Supplying a protected sensitive body requires its original expiry in <see cref="SensitiveBodyExpires" />.
/// </remarks>
[PublicAPI]
public sealed record ScimAsyncIntent(
    string TransactionId,
    ScimProvisioningScope Scope,
    string ResourceType,
    string Method,
    string SubjectId,
    byte[] ProtectedRequest,
    byte[]? ProtectedSensitiveBody = null,
    DateTimeOffset? SensitiveBodyExpires = null,
    ScimAsyncBatchSlot? BatchSlot = null
)
{
    /// <summary>Original collection identity established at acceptance.</summary>
    public required string CollectionKey { get; init; }

    /// <summary>The W3C trace context of the request that was accepted, if one was active.</summary>
    public string? TraceParent { get; init; }

    /// <summary>Computes the collection identity a provider stores for a request to the given resource type.</summary>
    /// <remarks>Stores compare it with the resource type when they execute or complete the operation.</remarks>
    public static string CollectionKeyFor(
        ScimResourceTypeDefinition type
    )
    {
        ArgumentNullException.ThrowIfNull(type);

        return ScimScopedKey.ForCollection(type);
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAsyncIntent);
}
