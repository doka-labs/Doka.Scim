namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimVersionValueQuery
{
    private static bool MayShowManager(
        ScimIdentitySearchRequest request
    ) => request.CanReadSchema?.Invoke(ScimIdentitySchemas.EnterpriseUser.Id) == true
        && ScimManagerDisplayReader.Target(request.Scope, request.ResourceType, request.CanReturnField) is not null;

    internal static IQueryable<ScimSearchRow> Attach(
        DbContext context,
        IQueryable<ScimSearchRow> rows,
        ScimSearchBranch branch
    )
    {
        var request = branch.Request;
        var variant = ScimSearchMetadata.RequireVersionVariant(request);
        var key = branch.Key;
        var prefix = "\"" + variant + ".";
        if (!MayShowManager(request)
            || request.ManagerDisplayTargets?.AllowedIds is { Count: 0 }
            || request.ManagerDisplayTargets is null)
        {
            var row = Expression.Parameter(typeof(ScimSearchRow), "row");
            Expression<Func<ScimSearchRow, string?>> wire = owner => owner.Branch == key
                ? prefix + owner.VersionToken + "\""
                : owner.WireVersion;

            var bindings = typeof(ScimSearchRow)
                .GetProperties()
                .Select(property => Expression.Bind(
                    property,
                    property.Name == nameof(ScimSearchRow.WireVersion)
                        ? Expression.Invoke(wire, row)
                        : Expression.Property(row, property)));

            return rows.Select(
                Expression.Lambda<Func<ScimSearchRow, ScimSearchRow>>(
                    Expression.MemberInit(Expression.New(typeof(ScimSearchRow)), bindings),
                    row));
        }

        var json = ScimResourceVersion.ManagerDisplayJsonPrefix(variant);
        var visible = ScimManagerDisplayQuery.Rows(context, request);

        // WHY: Scalar subqueries instead of a left join to the derived manager rows: MariaDB 12.3 drops the joined
        // row for some outer rows when the same join is repeated inside the correlated rank of a bounded filesort.
        return rows.Select(owner => new ScimSearchRow
        {
            Branch = owner.Branch,
            Resource = owner.Resource,
            Revision = owner.Revision,
            ModifiedUtcTicks = owner.ModifiedUtcTicks,
            VersionToken = owner.VersionToken,
            UserName = owner.UserName,
            Active = owner.Active,
            UserNameMatch = owner.UserNameMatch,
            UserNameSort = owner.UserNameSort,
            UserNameBucket = owner.UserNameBucket,
            UsesTypedSort = owner.UsesTypedSort,
            TypedSort = owner.TypedSort,
            TypedBucket = owner.TypedBucket,
            WireVersion = owner.Branch != key
                ? owner.WireVersion
                : visible.Any(manager => manager.OwnerKey == owner.Resource.StorageKey)
                    ? "\""
                    + ScimRelationalHash.Sha256Ascii(
                        json
                        + visible
                            .Where(manager => manager.OwnerKey == owner.Resource.StorageKey)
                            .Select(manager => manager.DisplayJsonSuffix)
                            .FirstOrDefault())
                    + "."
                    + owner.VersionToken
                    + "\""
                    : prefix + owner.VersionToken + "\"",
        });
    }

    internal static void EnsureReady(
        ScimSearchBranch branch
    )
    {
        var request = branch.Request;
        if (!MayShowManager(request)
            || request.ManagerDisplayTargets?.AllowedIds is { Count: 0 }
            || request.AllowedIds is { Count: 0 })
        {
            return;
        }

        if (request.ManagerDisplayTargets is null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The manager target read grant is unavailable.");
        }
    }
}
