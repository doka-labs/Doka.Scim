namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSearchMetadata
{
    private static readonly SearchValues<char> s_tokenAlphabet = SearchValues.Create("0123456789abcdef");

    internal static bool IsVersionTag(
        string value
    ) => value.Length == 131
        && value[0] == '"'
        && value[65] == '.'
        && value[^1] == '"'
        && !value
            .AsSpan(1, 64)
            .ContainsAnyExcept(s_tokenAlphabet)
        && !value
            .AsSpan(66, 64)
            .ContainsAnyExcept(s_tokenAlphabet);

    /// <summary>
    ///     Returns the text before a version token or location. The result is null when the request may not read it.
    /// </summary>
    internal static string? Prefix(
        ScimIdentitySearchRequest request,
        bool version
    )
    {
        var type = request.ResourceType;
        var schema = type.BaseSchema.Id;
        if (!request.CanReadField(schema, ScimAttributeNames.Meta)
            || !request.CanReadField(
                schema,
                version
                    ? ScimAttributePaths.MetaVersion
                    : ScimAttributePaths.MetaLocation))
        {
            return null;
        }

        if (version)
        {
            return "\"" + RequireVersionVariant(request) + ".";
        }

        if (request.Scope.ServiceBase is not { } address)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The source has no authorized service address.");
        }

        return address.AbsoluteUri.TrimEnd('/') + "/";
    }

    internal static string RequireVersionVariant(
        ScimIdentitySearchRequest request
    )
    {
        if (request.VersionVariant is not { Length: 64 } variant
            || variant
                .AsSpan()
                .ContainsAnyExcept(s_tokenAlphabet))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The selected representation version discriminator is unavailable.");
        }

        return variant;
    }

    private static Expression<Func<ScimSearchRow, string>> OrderKey(
        string prefix,
        ScimTextOrder order
    )
    {
        // WHY: The URI slash has no DUCET contraction with the following ASCII suffix.
        // Joining corresponding levels preserves primary-before-secondary order across resource types.
        var parts = ScimUriSortParts.FromText(prefix);
        if (order == ScimTextOrder.CodePoint)
        {
            return row => parts.Original + row.Resource.MembershipPathScalars + ScimUriSortParts.Terminator;
        }

        return row => parts.Primary
            + row.Resource.MembershipPathPrimary
            + "0000"
            + parts.Secondary
            + row.Resource.MembershipPathSecondary
            + "0000"
            + parts.Tertiary
            + row.Resource.MembershipPathTertiary
            + "0000"
            + parts.Normalized
            + row.Resource.MembershipPathScalars
            + ScimUriSortParts.Terminator
            + parts.Original
            + row.Resource.MembershipPathScalars;
    }

    /// <summary>
    ///     Builds the predicate of a metadata comparison. The result is null when the request may not read the
    ///     attribute.
    /// </summary>
    internal static Expression? Bind(
        ScimIdentitySearchRequest request,
        ScimFilterEvaluator validator,
        ScimAttributeFilter atom,
        string collation,
        ParameterExpression row,
        ScimSearchVersionCandidates versionCandidates,
        ScimTextOrder order
    )
    {
        var version = string.Equals(
            atom.Path.SubAttribute,
            ScimAttributeNames.Version,
            StringComparison.OrdinalIgnoreCase);

        if (Prefix(request, version) is not { } prefix)
        {
            return null;
        }

        _ = validator.Bind(atom, request.ResourceType);
        if (atom.Operation == ScimFilterOperator.Present
            || atom.Literal.ValueKind == JsonValueKind.Null)
        {
            return Expression.Constant(atom.Operation != ScimFilterOperator.Equal);
        }

        var fragment = atom.Operation is ScimFilterOperator.Contains
            or ScimFilterOperator.StartsWith
            or ScimFilterOperator.EndsWith;

        var ordered = atom.Operation is ScimFilterOperator.LessThan
            or ScimFilterOperator.LessThanOrEqual
            or ScimFilterOperator.GreaterThan
            or ScimFilterOperator.GreaterThanOrEqual;

        var expected = atom.Literal.GetRequiredString();
        if (version && atom.Operation is ScimFilterOperator.Equal or ScimFilterOperator.NotEqual)
        {
            if (!IsVersionTag(expected))
            {
                return Expression.Constant(atom.Operation == ScimFilterOperator.NotEqual);
            }

            var token = expected[66..130];
            Expression equal;
            if (request.CanReadSchema?.Invoke(ScimIdentitySchemas.EnterpriseUser.Id) == true
                && ScimManagerDisplayReader.Target(
                    request.Scope,
                    request.ResourceType,
                    request.CanReturnField) is not null)
            {
                equal = versionCandidates.Match(expected, token, row);
            }
            else if (!expected.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Expression.Constant(atom.Operation == ScimFilterOperator.NotEqual);
            }
            else
            {
                var columnToken = Expression.Property(row, nameof(ScimSearchRow.VersionToken));

                equal = Expression.Equal(columnToken, Expression.Constant(token));
            }

            return atom.Operation == ScimFilterOperator.Equal
                ? equal
                : Expression.Not(equal);
        }

        if (version)
        {
            var predicate = ScimVersionOrder.Bind(atom, expected, collation, row, order);
            if (predicate is not ConstantExpression)
            {
                versionCandidates.UsesWireVersion = true;
            }

            return predicate;
        }

        if (!fragment)
        {
            if (!request.ResourceType.TryResolveAttribute(
                null,
                ScimAttributeNames.Meta,
                ScimAttributeNames.Location,
                out var attribute))
            {
                throw new InvalidOperationException("Every resource type declares the meta location.");
            }

            // WHY: The rows build a location from the service address and the endpoint in the spelling the host
            // registered, which may differ from the normal form, for example in the case of an escape. The identifier
            // after them is always in the normal form.
            var stored = prefix
                + new Uri("https://scim.invalid/" + request.ResourceType.Endpoint.Trim('/') + "/").AbsolutePath
                    .TrimStart('/');

            var normalized = validator.References.GetKey(stored, attribute);
            expected = validator.References.GetKey(expected, attribute);
            if (expected.StartsWith(normalized, StringComparison.Ordinal))
            {
                expected = string.Concat(stored, expected.AsSpan(normalized.Length));
            }
        }

        var key = ordered
            ? ScimIdentitySearchKeys.Sort(expected, true, order)
            : ScimIdentitySearchKeys.Match(expected);

        var start = ScimIdentitySearchKeys.Match(prefix);
        var column = ordered
            ? OrderKey(prefix, order)
            : item => start + item.Resource.MembershipPathMatch;

        return Expression.Invoke(
            ScimSqlStringComparison.Bind(atom.Operation, key, collation),
            Expression.Invoke(column, row));
    }

    internal static IQueryable<ScimSearchRow> WithKeys(
        IQueryable<ScimSearchRow> rows,
        IReadOnlyDictionary<string, string> prefixes,
        bool version,
        ScimTextOrder order
    )
    {
        var row = Expression.Parameter(typeof(ScimSearchRow), "row");
        if (version)
        {
            return ScimTypedSort.Project(
                rows,
                row,
                Expression.Property(row, nameof(ScimSearchRow.WireVersion)),
                Expression.Constant(0L));
        }

        var type = Expression.Property(row, nameof(ScimSearchRow.Branch));
        Expression key = Expression.Constant(null, typeof(string));
        Expression bucket = Expression.Constant(0L);
        foreach (var pair in prefixes)
        {
            var match = Expression.Equal(type, Expression.Constant(pair.Key));
            key = Expression.Condition(match, Expression.Invoke(OrderKey(pair.Value, order), row), key);
            bucket = Expression.Condition(
                match,
                Expression.Constant(
                    ScimIdentitySearchKeys.Bucket(
                        ScimUriSortParts
                            .FromText(pair.Value)
                            .Leading(order))),
                bucket);
        }

        return ScimTypedSort.Project(rows, row, key, bucket);
    }
}
