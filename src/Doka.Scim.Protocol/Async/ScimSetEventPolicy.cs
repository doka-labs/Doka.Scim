namespace Doka.Scim.Protocol.Async;

/// <summary>
///     Receiver feed agreement restricting known events and explicitly dispensable supplemental descriptions.
/// </summary>
[PublicAPI]
public sealed class ScimSetEventPolicy
{
    /// <summary>Maximum operations in one Full PATCH for this feed.</summary>
    public int MaximumPatchOperations
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = ScimPatchParser.DefaultMaximumOperations;

    /// <summary>Bounds each decoded Full PATCH or Notice path and its selector for this feed.</summary>
    public ScimFilterLimits PatchPathLimits
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = new();

    /// <summary>
    ///     Exact additional unqualified Notice names agreed with this peer. Entries are literal labels, compared
    ///     ordinally.
    /// </summary>
    public ImmutableArray<string> AdditionalNoticeNames
    {
        get;
        init
        {
            if (value.IsDefault
                || value.Any(name => string.IsNullOrEmpty(name)
                    || name.All(character => !char.IsAsciiLetterOrDigit(character))
                    || name.Any(character
                        => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '$'))))
            {
                throw new ArgumentException("Expected literal additional Notice names.", nameof(value));
            }

            field = value;
        }
    } = [];

    /// <summary>Supplies the trusted receiver clock used for SET lifetime validation.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Permits the configured clock difference at expiration and not-before boundaries.</summary>
    public TimeSpan ClockSkew { get; init; } = TokenValidationParameters.DefaultClockSkew;

    /// <summary>
    ///     Requires transaction correlation for coordinated provisioning or replication feeds. Async completions always
    ///     require it.
    /// </summary>
    public bool RequiresTransaction { get; init; }

    /// <summary>
    ///     Confirms an additional SCIM subject identifier has server or global uniqueness in this feed's schema.
    /// </summary>
    public Func<string, JsonElement, bool>? AllowsSubjectIdentifier { get; init; }

    /// <summary>Returns only identifiers currently authorized for this receiver and exact relative resource URI.
    /// Additional attributes require server or global uniqueness confirmed by AllowsSubjectIdentifier.
    /// Omit this projection to issue only format and uri.</summary>
    public Func<string, JsonObject?>? SelectOutboundIdentifiers { get; init; }

    /// <summary>Permits SETs without an audience for a trusted, single-relying-party issuer.</summary>
    public bool SingleAudienceIssuer { get; init; }

    /// <summary>Forbids exp when the deployed ID-token profile could otherwise accept a SET.</summary>
    public bool ForbidExpiration { get; init; }

    /// <summary>Checks authorization of each known event URI in the trusted feed.</summary>
    public Func<string, bool> PermitsEvent { get; init; } = _ => true;

    /// <summary>
    ///     Permits ignoring this negotiated supplemental URI only after the known descriptions independently validate.
    /// </summary>
    public Func<string, JsonElement, bool>? CanIgnoreSupplement { get; init; }

    internal void Validate(
        JsonElement events,
        string? subjectId
    )
    {
        var count = 0;
        List<string> unknown = [];
        foreach (var item in events.EnumerateObject())
        {
            var valid = KnownPayloadMatches(item.Name, item.Value, this, subjectId);
            if (valid is null)
            {
                unknown.Add(item.Name);
                continue;
            }

            if (valid == false
                || !PermitsEvent(item.Name))
            {
                throw Invalid();
            }

            count++;
        }

        if (count == 0
            || unknown.Any(name => CanIgnoreSupplement?.Invoke(name, events) != true))
        {
            throw Invalid();
        }
    }

    // WHY: A null result leaves a supplemental event's syntax to its separately negotiated profile.
    internal static bool? KnownPayloadMatches(
        string uri,
        JsonElement payload,
        ScimSetEventPolicy? policy,
        string? subjectId
    )
    {
        bool? valid = uri switch
        {
            ScimEventUris.FeedAdd or ScimEventUris.FeedRemove or ScimEventUris.Activate or ScimEventUris.Deactivate =>
                !payload.TryGetProperty(ScimEventMembers.Data, out _)
                && !payload.TryGetProperty(ScimEventMembers.Attributes, out _),
            ScimEventUris.Delete => !payload
                .EnumerateObject()
                .Any(),
            ScimEventUris.CreateNotice or ScimEventUris.PutNotice or ScimEventUris.PatchNotice =>
                !payload.TryGetProperty(ScimEventMembers.Data, out _)
                && payload.TryGetProperty(ScimEventMembers.Attributes, out var attributes)
                && ScimNoticeAttributes.Valid(attributes, policy),
            ScimEventUris.CreateFull => !payload.TryGetProperty(ScimEventMembers.Attributes, out _)
                && payload.TryGetProperty(ScimEventMembers.Data, out var created)
                && ScimCreatedResourceIdentity.Matches(created, subjectId),
            ScimEventUris.PutFull or ScimEventUris.PatchFull =>
                !payload.TryGetProperty(ScimEventMembers.Attributes, out _)
                && payload.TryGetProperty(ScimEventMembers.Data, out var change)
                && ScimFullChangeData.Matches(change, uri == ScimEventUris.PatchFull, policy, subjectId),
            ScimEventUris.AsyncResponse => IsCompletion(payload, subjectId),
            _ => null,
        };

        return valid == true
            ? !payload.TryGetProperty(ScimEventMembers.Version, out var version)
            || version.ValueKind == JsonValueKind.String
            : valid;
    }

    private static bool IsCompletion(
        JsonElement item,
        string? subjectId
    )
    {
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty(ScimMessageMembers.Method, out var method)
            || method.ValueKind != JsonValueKind.String
            || !item.TryGetProperty(ScimMessageMembers.Status, out var status)
            || status.ValueKind != JsonValueKind.String
            || status.GetString() is not { Length: 3 } text
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var code)
            || !OptionalString(item, ScimMessageMembers.BulkId)
            || !OptionalString(item, ScimMessageMembers.Location)
            || !OptionalString(item, ScimMessageMembers.Version))
        {
            return false;
        }

        var supplied = item.TryGetProperty(ScimMessageMembers.Response, out var response);

        return ValidTerminalStatus(method.GetString(), code, supplied)
            && (!supplied || ValidCompletionResponse(response, code, subjectId));
    }

    internal static bool ValidCompletionResponse(
        JsonElement response,
        int status,
        string? subjectId
    ) => status >= ScimHttpStatusCodes.BadRequest
        ? ValidError(response, status.ToString(CultureInfo.InvariantCulture))
        : ScimCreatedResourceIdentity.Matches(response, subjectId);

    internal static bool ValidTerminalStatus(
        string? method,
        int status,
        bool hasResponse
    ) => method is ScimHttpMethods.Post or ScimHttpMethods.Put or ScimHttpMethods.Patch or ScimHttpMethods.Delete
        && status is >= ScimHttpStatusCodes.Ok
            and <= 599
            and not ScimHttpStatusCodes.Accepted
            and not (>= ScimHttpStatusCodes.MultipleChoices and < ScimHttpStatusCodes.BadRequest)
        && (status != ScimHttpStatusCodes.NoContent || !hasResponse)
        && (status < ScimHttpStatusCodes.BadRequest || hasResponse);

    private static bool ValidError(
        JsonElement error,
        string status
    ) => error.ValueKind == JsonValueKind.Object
        && error.TryGetProperty(ScimMessageMembers.Status, out var code)
        && code.ValueKind == JsonValueKind.String
        && code.ValueEquals(status)
        && error.TryGetProperty(ScimAttributeNames.Schemas, out var schemas)
        && schemas.ValueKind == JsonValueKind.Array
        && schemas
            .EnumerateArray()
            .All(id => id.ValueKind == JsonValueKind.String)
        && schemas
            .EnumerateArray()
            .Any(id => id.ValueEquals(ScimMessageUris.Error))
        && OptionalString(error, ScimMessageMembers.Detail)
        && OptionalString(error, ScimMessageMembers.ScimType);

    private static bool OptionalString(
        JsonElement container,
        string name
    )
    {
        var seen = false;
        foreach (var member in container.EnumerateObject())
        {
            if (!member.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (seen || member.Value.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            seen = true;
        }

        return true;
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        null,
        "The security event does not match the agreed feed profile.");
}
