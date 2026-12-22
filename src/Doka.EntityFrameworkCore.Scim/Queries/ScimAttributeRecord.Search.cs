namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAttributeRecord
{
    /// <summary>Identifies the primary or first occurrence at each containing multi-valued path.</summary>
    public bool IsSortOccurrence { get; internal set; }

    /// <summary>Signed prefix of the full sort key for indexed candidate ordering.</summary>
    public long ScalarSortBucket { get; internal set; }

    /// <summary>Normalized scalar or octet sequence with explicit element boundaries.</summary>
    public string? ScalarMatchKey { get; internal set; }

    /// <summary>Canonical URI resolved against the trusted service base on acceptance, in scalar key form.</summary>
    public string? ReferenceMatchKey { get; internal set; }

    /// <summary>Unsigned ordinal encoding of the typed ordering key.</summary>
    public string? ScalarSortKey { get; internal set; }

    /// <summary>Indicates that at least one assigned nonempty primitive descends from this element.</summary>
    public bool HasPresentValue { get; internal set; }

    /// <summary>Indicates that this element carries an assigned SCIM value.</summary>
    public bool HasAssignedValue { get; internal set; }

    internal void PrepareSearch(
        ScimAttributeDefinition field,
        JsonElement value
    )
    {
        HasAssignedValue = value.ValueKind != JsonValueKind.Null;
        HasPresentValue = ScimFilterEvaluator.IsPresent(value);
        switch (field.Type)
        {
            case ScimAttributeType.Text:
                var prepared = ScimStringComparison.GetKey(
                    TextValue ?? value.GetRequiredString(),
                    field.CaseExact == true);

                ScalarMatchKey = ScimIdentitySearchKeys.Match(prepared);

                // WHY: The repository adds the order key of a case-exact value in the configured order.
                ScalarSortKey = field.CaseExact == true
                    ? null
                    : ScimIdentitySearchKeys.Sort(prepared);

                break;
            case ScimAttributeType.Reference:
                ScalarMatchKey = ScimIdentitySearchKeys.Match(ReferenceValue);
                break;
            case ScimAttributeType.Binary when BinaryValue is { } bytes:
                ScalarMatchKey = MatchOctets(bytes);
                ScalarSortKey = Convert.ToHexString(bytes);
                break;
            case ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber when NumberOrder is { } number:
                ScalarSortKey = Convert.ToHexString(number);
                break;
            case ScimAttributeType.DateTime when DateTimeOrder is { } time:
                ScalarSortKey = Convert.ToHexString(time);
                break;
        }
    }

    internal static string MatchOctets(
        byte[] bytes
    )
    {
        var encoded = new StringBuilder(bytes.Length * 3);
        foreach (var b in bytes)
        {
            encoded
                .Append('X')
                .Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }

        return encoded.ToString();
    }
}
