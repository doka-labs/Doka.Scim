namespace Doka.Scim.Protocol.Search;

/// <summary>Checks the search options of a grant the host resolver returned for the current request.</summary>
internal static partial class ScimSearchGrantOptions
{
    // WHY: The grant arrives with each request, so its options cannot be checked while the host starts. Options
    // outside their ranges are a fault of the host binding, not of the request: the caller gets the same answer
    // as for any other unavailable search binding, and the operator gets the affected resource type.
    internal static void Require(
        Func<ILogger> logger,
        ScimResourceTypeDefinition type,
        ScimSearchGrant grant
    )
    {
        try
        {
            ScimSearchRequest.ValidateOptions(grant.Options);
        }
        catch (ArgumentException)
        {
            OutsideRange(logger(), type.Name);

            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The configured search operation is unavailable.");
        }
    }

    [LoggerMessage(
        4014,
        LogLevel.Error,
        "The search grant resolved for resource type {ResourceType} carries options outside their ranges. Review its "
        + "page sizes, default sort path and enabled pagination methods; ScimSearchHosting.InspectAsync reports the "
        + "binding before requests arrive.")]
    private static partial void OutsideRange(
        ILogger logger,
        string resourceType
    );
}
