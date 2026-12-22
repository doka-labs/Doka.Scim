namespace Doka.Scim.Protocol.Async;

/// <summary>SCIM event URI and payload constructors for authorized, committed event data.</summary>
[PublicAPI]
public static class ScimSecurityEvents
{
    /// <summary>Builds a single-event payload for a feed or lifecycle transition confirmed by the publisher.</summary>
    /// <param name="eventUri">
    ///     <see cref="ScimEventUris.FeedAdd" />, <see cref="ScimEventUris.FeedRemove" />,
    /// <see cref="ScimEventUris.Delete" />, <see cref="ScimEventUris.Activate" /> or
    /// <see cref="ScimEventUris.Deactivate" />.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The URI names another event.</exception>
    public static JsonObject Transition(
        string eventUri
    )
    {
        ArgumentNullException.ThrowIfNull(eventUri);
        if (eventUri is not (ScimEventUris.FeedAdd
            or ScimEventUris.FeedRemove
            or ScimEventUris.Delete
            or ScimEventUris.Activate
            or ScimEventUris.Deactivate))
        {
            throw new ArgumentOutOfRangeException(nameof(eventUri));
        }

        return new JsonObject { [eventUri] = new JsonObject() };
    }

    /// <summary>Builds the agreed notice, full or combined publication for one committed write.</summary>
    public static JsonObject Provisioning(
        string method,
        IReadOnlyList<string>? authorizedChangedPaths,
        JsonObject? authorizedProcessedData,
        string? version = null
    )
    {
        ArgumentNullException.ThrowIfNull(method);

        return ProvisioningForFeed(method, authorizedChangedPaths, authorizedProcessedData, version, null);
    }

    /// <summary>
    ///     Builds a committed provisioning description under the recipient's effective path and operation limits.
    /// </summary>
    public static JsonObject ProvisioningForFeed(
        string method,
        IReadOnlyList<string>? authorizedChangedPaths,
        JsonObject? authorizedProcessedData,
        string? version,
        ScimSetEventPolicy? eventPolicy
    )
    {
        ArgumentNullException.ThrowIfNull(method);

        return TryProvisioning(method, authorizedChangedPaths, authorizedProcessedData, version, eventPolicy)
            ?? throw new ArgumentException(
                "Expected the operation-specific processed SCIM representation.",
                nameof(authorizedProcessedData));
    }

    // WHY: RFC 9967 section 2.4.1 shares the id the service provider assigned with every create event, and figure 5
    // lists it in the notice. The id is no requested change, so no changed path names it.
    // https://www.rfc-editor.org/rfc/rfc9967.html#section-2.4.1
    private static IReadOnlyList<string> NoticePaths(
        string method,
        IReadOnlyList<string> changedPaths
    ) => method != ScimHttpMethods.Post
        || changedPaths.Contains(ScimAttributeNames.Id, StringComparer.OrdinalIgnoreCase)
            ? changedPaths
            : [ScimAttributeNames.Id, .. changedPaths];

    internal static JsonObject? TryProvisioning(
        string method,
        IReadOnlyList<string>? authorizedChangedPaths,
        JsonObject? authorizedProcessedData,
        string? version,
        ScimSetEventPolicy? eventPolicy
    )
    {
        var (noticeUri, fullUri) = method switch
        {
            ScimHttpMethods.Post => (ScimEventUris.CreateNotice, ScimEventUris.CreateFull),
            ScimHttpMethods.Put => (ScimEventUris.PutNotice, ScimEventUris.PutFull),
            ScimHttpMethods.Patch => (ScimEventUris.PatchNotice, ScimEventUris.PatchFull),
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };

        var events = new JsonObject();
        if (authorizedChangedPaths is not null)
        {
            var attributes = JsonSerializer.SerializeToElement(NoticePaths(method, authorizedChangedPaths));
            if (!ScimNoticeAttributes.Valid(attributes, eventPolicy))
            {
                return null;
            }

            var notice = new JsonObject { [ScimEventMembers.Attributes] = JsonArray.Create(attributes) };
            if (version is not null)
            {
                notice[ScimEventMembers.Version] = version;
            }

            events[noticeUri] = notice;
        }

        if (authorizedProcessedData is not null)
        {
            if (method == ScimHttpMethods.Post
                ? !ScimCreatedResourceIdentity.Matches(authorizedProcessedData, null)
                : !ScimFullChangeData.Matches(
                    JsonSerializer.SerializeToElement(authorizedProcessedData),
                    method == ScimHttpMethods.Patch,
                    eventPolicy))
            {
                return null;
            }

            var full = new JsonObject { [ScimEventMembers.Data] = authorizedProcessedData.DeepClone() };
            if (version is not null)
            {
                full[ScimEventMembers.Version] = version;
            }

            events[fullUri] = full;
        }

        return events.Count > 0
            ? events
            : throw new ArgumentException("An agreed event representation is required.");
    }

    /// <summary>Builds one BulkResponse-style operation for an asynchronous result.</summary>
    public static JsonObject Completed(
        string method,
        int status,
        string? location,
        JsonObject? response,
        string? version = null,
        string? bulkId = null
    )
    {
        ArgumentNullException.ThrowIfNull(method);
        var code = status.ToString(CultureInfo.InvariantCulture);
        if (!ScimSetEventPolicy.ValidTerminalStatus(method, status, response is not null)
            || (response is not null
                && !ScimSetEventPolicy.ValidCompletionResponse(
                    JsonSerializer.SerializeToElement(response),
                    status,
                    null)))
        {
            throw new ArgumentException("Expected a terminal SCIM operation status and matching response.");
        }

        var operation = new JsonObject
        {
            [ScimMessageMembers.Method] = method,
            [ScimMessageMembers.Status] = code,
        };

        if (location is not null)
        {
            operation[ScimMessageMembers.Location] = location;
        }

        if (response is not null)
        {
            operation[ScimMessageMembers.Response] = response.DeepClone();
        }

        if (version is not null)
        {
            operation[ScimMessageMembers.Version] = version;
        }

        if (bulkId is not null)
        {
            operation[ScimMessageMembers.BulkId] = bulkId;
        }

        return new JsonObject { [ScimEventUris.AsyncResponse] = operation };
    }

    /// <summary>Derives the correlation of an original zero-based Bulk operation.</summary>
    public static string BulkTransaction(
        string transactionId,
        int originalIndex
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(transactionId);
        ArgumentOutOfRangeException.ThrowIfNegative(originalIndex);

        return transactionId + ":" + originalIndex.ToString(CultureInfo.InvariantCulture);
    }
}
