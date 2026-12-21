namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimAsyncExecution(
    ScimAsyncIntent Intent,
    Func<ScimProvisioningScope, CancellationToken, Task<ScimAsyncOperation>> Begin,
    Func<ScimAsyncOperation, ScimResourceSnapshot?, ScimResourceTypeDefinition, CancellationToken, Task> Complete
)
{
    internal Func<bool>? AgreedEnrollmentRetrieval { get; set; }

    internal bool Committed { get; set; }

    internal Task CompleteAsync(
        ScimAsyncOperation operation,
        ScimResourceSnapshot? snapshot,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        if (AgreedEnrollmentRetrieval is { } alternative
            && (snapshot is null
                || !snapshot.Resource.TryGetProperty(ScimAttributeNames.ClientToken, out var value)
                || value.ValueKind != JsonValueKind.String)
            && !alternative())
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "An authorized endpoint credential delivery route is required.");
        }

        return Complete(operation, snapshot, type, cancellationToken);
    }

    public override string ToString() => nameof(ScimAsyncExecution);
}
