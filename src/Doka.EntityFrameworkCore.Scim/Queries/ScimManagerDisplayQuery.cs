namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimManagerDisplayQuery
{
    internal static bool Applies(
        string schema,
        string path
    ) => schema == ScimIdentitySchemas.EnterpriseUser.Id && path == ScimAttributePaths.ManagerDisplayName;

    private static string Field(
        ScimIdentitySearchRequest request,
        string path
    ) => ScimIdentityReservation.KeyFor(request.ResourceType.Name, ScimIdentitySchemas.EnterpriseUser.Id, path);

    internal static IQueryable<ScimManagerDisplayRow> Rows(
        DbContext context,
        ScimIdentitySearchRequest request
    )
    {
        var scope = request.Scope;
        var grants = request.ManagerDisplayTargets
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The manager target read grant is unavailable.");

        var user = scope.MembershipTypes.FirstOrDefault(type
            => type.Name == ScimResourceTypeNames.User && type.BaseSchema.Id == ScimIdentitySchemas.User.Id);

        var endpoint = user is null
            ? null
            : ScimIdentityReservation.KeyFor(user.Name, user.BaseSchema.Id, user.Endpoint);

        var typeKey = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, ScimResourceTypeNames.User);
        var targets = context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.ScopeTypeKey == typeKey
                && row.EndpointKey == endpoint
                && row.DisplayMatch != null
                && row.DisplayMatch != "");

        if (grants.AllowedIds is { } ids)
        {
            var keys = ids
                .Select(id => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id))
                .ToArray();

            targets = targets.Where(target => keys.Contains(target.StorageKey));
        }

        var idField = Field(request, ScimAttributePaths.ManagerValue);
        var refField = Field(request, ScimAttributePaths.ManagerRef);
        var values = context
            .Set<ScimAttributeRecord>()
            .Where(field => field.FieldKey == idField && field.HasAssignedValue);

        var byKey = from field in context.Set<ScimAttributeRecord>()
            join target in targets on field.ManagerTargetKey equals target.StorageKey
            where field.ManagerTargetKey != null
                && field.HasAssignedValue
                && (field.FieldKey == idField
                    || (field.FieldKey == refField && !values.Any(value => value.StorageKey == field.StorageKey)))
            select new ScimManagerDisplayRow
            {
                OwnerKey = field.StorageKey,
                DisplayMatch = target.DisplayMatch,
                DisplaySort = target.DisplaySort,
                DisplayBucket = target.DisplayBucket,
                DisplayJsonSuffix = target.ManagerDisplayJsonSuffix,
            };

        return byKey;
    }

    internal static IQueryable<ScimResourceRecord> Owners(
        DbContext context,
        ScimSearchBranch branch
    )
    {
        var request = branch.Request;
        var scope = request.Scope;
        var ownerType = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, request.ResourceType.Name);
        var owners = context
            .Set<ScimResourceRecord>()
            .Where(owner => owner.ScopeTypeKey == ownerType);

        if (request.AllowedIds is { } ids)
        {
            var keys = ids
                .Select(id => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id))
                .ToArray();

            owners = owners.Where(owner => keys.Contains(owner.StorageKey));
        }

        if (branch.Variant is { } variant)
        {
            var keys = variant
                .Ids
                .Select(id => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id))
                .ToArray();

            owners = owners.Where(owner => keys.Contains(owner.StorageKey));
        }
        else if (request.FieldVariants is { Count: > 0 } variants)
        {
            var keys = variants
                .SelectMany(profile => profile.Ids)
                .Select(id => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id))
                .ToArray();

            owners = owners.Where(owner => !keys.Contains(owner.StorageKey));
        }

        return owners;
    }

    internal static Expression Bind(
        DbContext context,
        ScimIdentitySearchRequest request,
        string collation,
        ScimAttributeFilter atom,
        ParameterExpression owner
    )
    {
        var rows = Rows(context, request);
        if (atom.Operation != ScimFilterOperator.Present
            && atom.Literal.ValueKind != JsonValueKind.Null)
        {
            var ordered = atom.Operation is ScimFilterOperator.GreaterThan
                or ScimFilterOperator.GreaterThanOrEqual
                or ScimFilterOperator.LessThan
                or ScimFilterOperator.LessThanOrEqual;

            var text = ScimStringComparison.GetKey(atom.Literal.GetRequiredString(), false);
            var expected = ordered
                ? ScimIdentitySearchKeys.Sort(text)
                : ScimIdentitySearchKeys.Match(text);

            var predicate = ScimSqlStringComparison.Bind(atom.Operation, expected, collation);
            var target = Expression.Parameter(typeof(ScimManagerDisplayRow), "manager");
            var column = Expression.Property(
                target,
                ordered
                    ? nameof(ScimManagerDisplayRow.DisplaySort)
                    : nameof(ScimManagerDisplayRow.DisplayMatch));

            rows = rows.Where(
                Expression.Lambda<Func<ScimManagerDisplayRow, bool>>(Expression.Invoke(predicate, column), target));
        }

        var keys = rows.Select(row => row.OwnerKey);
        Expression<Func<ScimSearchRow, bool>> matches = item => keys.Contains(item.Resource.StorageKey);
        var result = Expression.Invoke(matches, owner);

        return atom is { Operation: ScimFilterOperator.Equal, Literal.ValueKind: JsonValueKind.Null }
            ? Expression.Not(result)
            : result;
    }
}
