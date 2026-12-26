namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     Translates the query of a list request into the parameters of a SCIM search: an equality per named customer
///     field and <c>modifiedSince</c>, joined with <c>and</c>, a sort by a customer field and the cursor of the page.
/// </summary>
/// <remarks>
///     Only equality is offered; comparisons, <c>contains</c> and <c>or</c> stay with the SCIM search. A parameter
///     that names no field the channel may read, or a parameter given twice, receives 400 here; the SCIM search
///     refuses a value, field or order it cannot compare or sort with 400 as well.
/// </remarks>
internal static class ScimRestListQuery
{
    /// <summary>The parameter that selects the records changed after a time.</summary>
    private const string ModifiedSince = "modifiedSince";

    /// <summary>Builds the SCIM query of a list request.</summary>
    /// <param name="resource">The listed collection.</param>
    /// <param name="parameters">The decoded query parameters, by exact name.</param>
    /// <param name="canReadField">The fields the channel may read, by schema and attribute path.</param>
    /// <exception cref="ScimProtocolException">A parameter is unknown, not granted or repeated.</exception>
    internal static KeyValuePair<string, string>[] Build(
        ScimRestResource resource,
        IReadOnlyList<KeyValuePair<string, string>> parameters,
        Func<string, string, bool> canReadField
    )
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        List<string> filters = [];
        var cursor = string.Empty;
        string? count = null;
        string? sortBy = null;
        string? sortOrder = null;
        foreach (var (name, value) in parameters)
        {
            if (!names.Add(name))
            {
                throw Invalid("A list parameter occurs more than once.");
            }

            switch (name)
            {
                case ScimMessageMembers.Cursor:
                    cursor = value;

                    break;
                case ScimMessageMembers.Count:
                    count = value;

                    break;
                case ScimMessageMembers.SortBy:
                    sortBy = value;

                    break;
                case ScimMessageMembers.SortOrder:
                    sortOrder = value;

                    break;
                case ModifiedSince:
                    filters.Add(Since(value));

                    break;
                default:
                    var field = Field(resource, name, canReadField);
                    filters.Add(resource.Map.FilterPath(field) + " eq " + ScimImportMap.FilterLiteral(field, value));

                    break;
            }
        }

        // WHY: An empty cursor asks for the first page of a cursor walk.
        // https://www.rfc-editor.org/rfc/rfc9865#section-2.1
        List<KeyValuePair<string, string>> query = [KeyValuePair.Create(ScimMessageMembers.Cursor, cursor)];
        if (count is not null)
        {
            query.Add(KeyValuePair.Create(ScimMessageMembers.Count, count));
        }

        if (filters.Count > 0)
        {
            query.Add(KeyValuePair.Create(ScimMessageMembers.Filter, string.Join(" and ", filters)));
        }

        query.AddRange(Sort(resource, sortBy, sortOrder, canReadField));

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return query.ToArray();
    }

    /// <summary>Builds the sort parameters, which name the SCIM attribute of a customer field.</summary>
    private static KeyValuePair<string, string>[] Sort(
        ScimRestResource resource,
        string? sortBy,
        string? sortOrder,
        Func<string, string, bool> canReadField
    )
    {
        if (sortBy is null)
        {
            return sortOrder is null
                ? []
                : throw Invalid("The sortOrder parameter needs a sortBy parameter.");
        }

        var sort = KeyValuePair.Create(
            ScimMessageMembers.SortBy,
            resource.Map.FilterPath(Field(resource, sortBy, canReadField)));

        return sortOrder is null
            ? [sort]
            : [sort, KeyValuePair.Create(ScimMessageMembers.SortOrder, sortOrder)];
    }

    /// <summary>Finds the mapped field a parameter names, which the channel must be able to read.</summary>
    /// <remarks>
    ///     WHY: An unknown field and a field the channel may not read answer alike, so the answer does not disclose
    ///     the mapping of fields the channel cannot see.
    /// </remarks>
    private static ScimImportMap.Binding Field(
        ScimRestResource resource,
        string name,
        Func<string, string, bool> canReadField
    ) => resource.Map.FindField(name) is { } field && ScimImportMap.CanRead(field, canReadField)
        ? field
        : throw Invalid("A list parameter names no field the channel may read.");

    /// <summary>Builds the filter that selects the resources modified after a time.</summary>
    private static string Since(
        string value
    ) => ScimAttributePaths.MetaLastModified + " gt " + JsonSerializer.Serialize(value);

    private static ScimProtocolException Invalid(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, null, detail);
}
