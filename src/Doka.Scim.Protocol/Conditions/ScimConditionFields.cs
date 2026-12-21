namespace Doka.Scim.Protocol.Conditions;

/// <summary>The raw field lines of the request conditions, as the transport received them.</summary>
/// <param name="IfMatch">The If-Match field lines, or null when the field is absent.</param>
/// <param name="IfNoneMatch">The If-None-Match field lines, or null when the field is absent.</param>
/// <param name="IfUnmodifiedSince">The If-Unmodified-Since field lines, or null when the field is absent.</param>
/// <param name="IfModifiedSince">The If-Modified-Since field lines, or null when the field is absent.</param>
[PublicAPI]
public sealed record ScimConditionFields(
    IReadOnlyList<string?>? IfMatch,
    IReadOnlyList<string?>? IfNoneMatch,
    IReadOnlyList<string?>? IfUnmodifiedSince,
    IReadOnlyList<string?>? IfModifiedSince
)
{
    /// <summary>Gets the fields of a request without conditions.</summary>
    public static ScimConditionFields None { get; } = new(null, null, null, null);

    /// <summary>Gets the stable text of all condition lines that binds the evidence of a conditional write.</summary>
    internal string Identity() => JsonSerializer.Serialize(
        new[]
        {
            Lines(IfMatch), Lines(IfNoneMatch), Lines(IfUnmodifiedSince), Lines(IfModifiedSince),
        });

    private static string?[] Lines(
        IReadOnlyList<string?>? lines
    ) => lines?.ToArray() ?? [];
}
