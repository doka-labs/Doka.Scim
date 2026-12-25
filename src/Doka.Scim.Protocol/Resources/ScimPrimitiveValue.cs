namespace Doka.Scim.Protocol.Resources;

internal static partial class ScimPrimitiveValue
{
    internal static bool IsCertificateAssignment(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field,
        string pointer
    )
    {
        const string prefix = "/x509Certificates/";
        if (schema.Id != ScimIdentitySchemas.User.Id
            || field.Type != ScimAttributeType.Binary
            || !field.Name.Equals(ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase)
            || !pointer.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = pointer.AsSpan(prefix.Length);
        var slash = path.IndexOf('/');
        if (slash < 0)
        {
            return path.Equals(ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase);
        }

        return slash > 0
            && !path[..slash]
                .ContainsAnyExceptInRange('0', '9')
            && path[(slash + 1)..]
                .Equals(ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsValidAssignment(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field,
        JsonElement value,
        string pointer
    ) => IsValid(field, value, IsCertificateAssignment(schema, field, pointer));

    internal static bool IsValid(
        ScimAttributeDefinition field,
        JsonElement value,
        bool certificate = false
    ) => field.Type switch
    {
        ScimAttributeType.Reference => value.ValueKind == JsonValueKind.String
            && ScimReferenceUri.Accepts(field, value.GetRequiredString()),
        ScimAttributeType.Binary when certificate => value.ValueKind == JsonValueKind.String
            && ScimBinaryValue.TryDecode(field, value.GetString(), out var bytes)
            && ScimDerCertificate.IsValid(bytes),
        ScimAttributeType.Binary => value.ValueKind == JsonValueKind.String
            && ScimBinaryValue.IsValid(field, value.GetString()),
        _ => IsValid(field.Type, value),
    };

    internal static bool IsValid(
        ScimAttributeType type,
        JsonElement value
    ) => type switch
    {
        ScimAttributeType.Text => value.ValueKind == JsonValueKind.String,
        ScimAttributeType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        ScimAttributeType.WholeNumber => value.ValueKind == JsonValueKind.Number
            && JsonMarshal
                .GetRawUtf8Value(value)
                .IndexOfAny((byte)'.', (byte)'e', (byte)'E')
            < 0,
        ScimAttributeType.FractionalNumber => value.ValueKind == JsonValueKind.Number
            && JsonMarshal
                .GetRawUtf8Value(value)
                .Contains((byte)'.'),
        ScimAttributeType.DateTime => value.ValueKind == JsonValueKind.String && IsDateTime(value.GetRequiredString()),
        _ => false,
    };

    private static bool IsDateTime(
        string text
    )
    {
        var match = DateTimePattern()
            .Match(text);

        if (!match.Success)
        {
            return false;
        }

        var year = match.Groups["year"].ValueSpan;
        var yearMod400 = 0;
        foreach (var digit in year)
        {
            yearMod400 = (yearMod400 * 10 + digit - '0') % 400;
        }

        var month = int.Parse(match.Groups["month"].ValueSpan, CultureInfo.InvariantCulture);
        var day = int.Parse(match.Groups["day"].ValueSpan, CultureInfo.InvariantCulture);

        return day >= 1 && day <= DateTime.DaysInMonth(2000 + yearMod400, month);
    }

    [GeneratedRegex(
        @"\A-?(?<year>[0-9]{4}|[1-9][0-9]{4,})-(?<month>0[1-9]|1[0-2])-(?<day>[0-3][0-9])"
        + @"T(?:(?:[01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9](?:\.[0-9]+)?|24:00:00(?:\.0+)?)"
        + @"(?:Z|[+-](?:(?:0[0-9]|1[0-3]):[0-5][0-9]|14:00))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DateTimePattern();
}
