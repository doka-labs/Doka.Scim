namespace Doka.Scim.Protocol.Filters;

/// <summary>Controls independent budgets for each complete decoded filter.</summary>
[PublicAPI]
public sealed class ScimFilterLimits
{
    /// <summary>Creates filter limits, using the provider defaults for omitted arguments.</summary>
    public ScimFilterLimits(
        int maximumDepth = 32,
        int maximumConditions = 100,
        int maximumUtf8Bytes = 65536
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumConditions);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumUtf8Bytes);
        MaximumDepth = maximumDepth;
        MaximumConditions = maximumConditions;
        MaximumUtf8Bytes = maximumUtf8Bytes;
    }

    /// <summary>Maximum simultaneously open groups and value paths.</summary>
    public int MaximumDepth { get; }

    /// <summary>Maximum number of comparison and presence predicates.</summary>
    public int MaximumConditions { get; }

    /// <summary>Maximum UTF-8 bytes after outer protocol decoding.</summary>
    public int MaximumUtf8Bytes { get; }

    internal void ThrowIfExceeded(
        ScimFilterError error
    )
    {
        FormattableString? detail = error switch
        {
            ScimFilterError.DepthLimit => $"Too many open groups or value paths (maximum {MaximumDepth}).",
            ScimFilterError.ConditionLimit => $"Too many atomic conditions (maximum {MaximumConditions}).",
            ScimFilterError.TextLimit => $"Too many decoded UTF-8 bytes (maximum {MaximumUtf8Bytes}).",
            _ => null,
        };

        if (detail is not null)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.BadRequest, null, FormattableString.Invariant(detail));
        }
    }
}
