namespace Doka.AspNetCore.Scim.Conditions;

/// <summary>Reads the request conditions of an HTTP request.</summary>
[PublicAPI]
public static class ScimRequestConditions
{
    /// <summary>
    ///     Captures the fields for a representation-selecting target after the host's normal request checks.
    /// </summary>
    /// <param name="headers">The request headers that carry the conditions.</param>
    /// <param name="clock">The clock that dates two-digit years and the current time of date conditions.</param>
    public static ScimHttpPreconditions Parse(
        IHeaderDictionary headers,
        TimeProvider clock
    )
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(clock);

        return ScimHttpPreconditions.Parse(Fields(headers), clock);
    }

    /// <summary>Copies the condition field lines of the headers; an absent field stays null.</summary>
    internal static ScimConditionFields Fields(
        IHeaderDictionary headers
    ) => new(
        Lines(headers, ScimHttpHeaders.IfMatch),
        Lines(headers, ScimHttpHeaders.IfNoneMatch),
        Lines(headers, ScimHttpHeaders.IfUnmodifiedSince),
        Lines(headers, ScimHttpHeaders.IfModifiedSince));

    internal static string Identity(
        IHeaderDictionary headers
    ) => Fields(headers)
        .Identity();

    private static string?[]? Lines(
        IHeaderDictionary headers,
        string name
    ) => headers.TryGetValue(name, out var values)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        ? values.ToArray()
        : null;
}
