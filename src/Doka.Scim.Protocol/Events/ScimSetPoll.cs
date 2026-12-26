namespace Doka.Scim.Protocol.Events;

/// <summary>A validated RFC 8936 poll with independent acknowledgments and receiver errors.</summary>
[PublicAPI]
public sealed record ScimSetPoll(
    int? MaximumEvents,
    bool ReturnImmediately,
    ImmutableArray<string> Acknowledged,
    ImmutableDictionary<string, string> Errors
)
{
    /// <summary>Reads exact case-sensitive SET parameter names and rejects contradictory acknowledgments.</summary>
    public static ScimSetPoll Read(
        ReadOnlyMemory<byte> utf8
    )
    {
        try
        {
            using var document = ScimJsonInput.Read(utf8, 64);
            var root = document.RootElement;
            int? maximum = root.TryGetProperty(ScimSetDeliveryMembers.MaxEvents, out var count)
                ? ScimJsonInput.NonnegativeLimit(count) ?? throw Invalid()
                : null;

            var immediate = root.TryGetProperty(ScimSetDeliveryMembers.ReturnImmediately, out var flag)
                && flag.GetBoolean();

            var acknowledgments = root.TryGetProperty(ScimSetDeliveryMembers.Acknowledgments, out var ids)
                ? ids
                    .EnumerateArray()
                    .Select(id => id.GetString() ?? throw Invalid())
                    .Distinct(StringComparer.Ordinal)
                    .ToImmutableArray()
                : [];

            var errors = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
            if (root.TryGetProperty(ScimSetDeliveryMembers.SetErrors, out var failures))
            {
                foreach (var item in failures.EnumerateObject())
                {
                    var error = item
                        .Value
                        .GetProperty(ScimSetDeliveryMembers.Error)
                        .GetString();

                    var id = item.Name;
                    if (string.IsNullOrEmpty(id)
                        || !IsErrorCode(error)
                        || item
                            .Value
                            .GetProperty(ScimSetDeliveryMembers.Description)
                            .GetString() is null)
                    {
                        throw Invalid();
                    }

                    errors.Add(id, error);
                }
            }

            if (acknowledgments.Any(id => string.IsNullOrEmpty(id) || errors.ContainsKey(id)))
            {
                throw Invalid();
            }

            return new ScimSetPoll(maximum, immediate, acknowledgments, errors.ToImmutable());
        }
        catch (Exception error) when (error is JsonException
            or InvalidOperationException
            or FormatException
            or KeyNotFoundException
            or ScimProtocolException)
        {
            throw Invalid();
        }
    }

    /// <summary>Writes the RFC polling document. Error descriptions remain generic and omit token material.</summary>
    public JsonObject ToDocument()
    {
        var document = new JsonObject { [ScimSetDeliveryMembers.ReturnImmediately] = ReturnImmediately };
        if (MaximumEvents is { } maximum)
        {
            document[ScimSetDeliveryMembers.MaxEvents] = maximum;
        }

        if (!Acknowledged.IsDefaultOrEmpty)
        {
            document[ScimSetDeliveryMembers.Acknowledgments] = JsonSerializer.SerializeToNode(Acknowledged);
        }

        if (!Errors.IsEmpty)
        {
            var errors = new JsonObject();
            foreach (var item in Errors)
            {
                if (!IsErrorCode(item.Value))
                {
                    throw Invalid();
                }

                errors.Add(
                    item.Key,
                    new JsonObject
                    {
                        [ScimSetDeliveryMembers.Error] = item.Value,
                        [ScimSetDeliveryMembers.Description] = ScimSetErrorCodes.Describe(item.Value),
                    });
            }

            document[ScimSetDeliveryMembers.SetErrors] = errors;
        }

        return document;
    }

    private static bool IsErrorCode(
        [NotNullWhen(true)] string? value
    )
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character)
                && character != '_')
            {
                return false;
            }
        }

        return true;
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        null,
        "The SET polling request is invalid.");
}
