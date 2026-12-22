namespace Doka.Scim.Protocol.Filters;

/// <summary>Parses SCIM filter syntax without consulting resource data or authorization state.</summary>
[PublicAPI]
public static partial class ScimFilterParser
{
    private static readonly ScimFilterLimits s_defaults = new();

    /// <summary>Parses a complete decoded filter. Error codes contain no supplied path or literal.</summary>
    public static bool TryParse(
        string text,
        [NotNullWhen(true)] out ScimFilter? filter,
        out ScimFilterError error,
        ScimFilterLimits? limits = null
    )
    {
        ArgumentNullException.ThrowIfNull(text);

        return TryParse(text, limits ?? s_defaults, false, out filter, out error);
    }

    /// <summary>
    ///     Parses a complete decoded filter. With <paramref name="elementComparison" /> it also accepts
    ///     <c>emails[type eq "work"].value eq "x"</c> and returns the filter of
    ///     <c>emails[type eq "work" and value eq "x"]</c>.
    /// </summary>
    internal static bool TryParse(
        string text,
        ScimFilterLimits limits,
        bool elementComparison,
        [NotNullWhen(true)] out ScimFilter? filter,
        out ScimFilterError error
    )
    {
        filter = null;
        error = CheckTextBudget(text, limits);

        return error == ScimFilterError.None
            && new Reader(text, limits, elementComparison).Parse(out filter, out error);
    }

    /// <summary>Checks UTF-8 bytes before applying grammar or decoding inner JSON literals.</summary>
    public static ScimFilterError CheckTextBudget(
        string text,
        ScimFilterLimits limits
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(limits);
        var remaining = text.AsSpan();
        var budget = limits.MaximumUtf8Bytes;
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out var rune, out var consumed) != OperationStatus.Done)
            {
                return ScimFilterError.InvalidFilter;
            }

            budget -= rune.Utf8SequenceLength;
            if (budget < 0)
            {
                return ScimFilterError.TextLimit;
            }

            remaining = remaining[consumed..];
        }

        return ScimFilterError.None;
    }

    /// <summary>Parses one full attribute path. The schema binder determines whether the name is registered.</summary>
    public static bool TryParsePath(
        string text,
        [NotNullWhen(true)] out ScimFilterPath? path
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        path = null;
        var colon = text.LastIndexOf(':');
        var schema = colon >= 0
            ? text[..colon]
            : null;

        if (schema is not null
            && (!Ascii.IsValid(schema) || !Uri.IsWellFormedUriString(schema, UriKind.Absolute)))
        {
            return false;
        }

        var local = text[(colon + 1)..];
        var dot = local.IndexOf('.', StringComparison.Ordinal);
        var attribute = dot >= 0
            ? local[..dot]
            : local;

        var child = dot >= 0
            ? local[(dot + 1)..]
            : null;

        if (!IsLocalName(attribute)
            || (child is not null && !IsLocalName(child)))
        {
            return false;
        }

        path = new ScimFilterPath(schema, attribute, child);

        return true;
    }

    private static bool IsLocalName(
        string name
    ) => ScimAttributeName.IsValid(name) || name.Equals(ScimAttributeNames.Ref, StringComparison.OrdinalIgnoreCase);
}
