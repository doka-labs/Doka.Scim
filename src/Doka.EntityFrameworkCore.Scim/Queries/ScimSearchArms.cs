namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSearchArms
{
    internal static Expression<Func<ScimSearchRow, bool>> Create(
        IEnumerable<ScimSearchBranch> branches,
        IScimUserNamePreparation names,
        string collation,
        DbContext context,
        bool multiple,
        ScimDeviceCredentialStore? devices,
        ICollection<ScimSearchVersionCandidates> versionFilters
    )
    {
        var row = Expression.Parameter(typeof(ScimSearchRow), "row");
        Expression any = Expression.Constant(false);
        foreach (var arm in branches)
        {
            var request = arm.Request;
            var schema = request.ResourceType.BaseSchema.Id;
            if (!(request.CanReadSchema?.Invoke(schema) ?? true)
                || !request.CanReadField(schema, ScimAttributeNames.Id)
                || !request.CanReadField(schema, ScimAttributeNames.Schemas))
            {
                continue;
            }

            var branch = Restrict(arm, row, context, collation);
            if (request.Filter is not null)
            {
                var validator = new ScimFilterEvaluator(
                    names,
                    request.Scope.ServiceBase,
                    ScimTypedScalarPredicate.ReferenceTypes(
                        request.ResourceType,
                        request.Scope.EffectiveReferenceTypes),
                    ScimTextOrderOptions.Of(context));

                var sql = new ScimSearchPredicate(
                    request,
                    names,
                    collation,
                    context,
                    devices,
                    multiple,
                    validator);

                try
                {
                    var filter = new ArmFilter(
                        request,
                        sql,
                        validator,
                        multiple,
                        row,
                        context,
                        collation,
                        new ScimSearchVersionCandidates(arm));

                    var condition = Compile(filter);
                    if (filter.VersionCandidates.HasCandidates
                        || filter.VersionCandidates.UsesWireVersion)
                    {
                        versionFilters.Add(filter.VersionCandidates);
                    }

                    branch = Expression.AndAlso(branch, condition);
                }
                catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.Forbidden
                    && arm.Variant is not null)
                {
                    continue;
                }
            }

            any = Expression.OrElse(any, branch);
        }

        return Expression.Lambda<Func<ScimSearchRow, bool>>(any, row);
    }

    /// <summary>Restricts the rows of a branch to its type, its delegated device grants and its allowed ids.</summary>
    private static Expression Restrict(
        ScimSearchBranch arm,
        ParameterExpression row,
        DbContext context,
        string collation
    )
    {
        var request = arm.Request;
        var name = arm.Key;
        Expression<Func<ScimSearchRow, bool>> kind = item => item.Branch == name;
        Expression branch = Expression.Invoke(kind, row);
        if (ScimDeviceGrants.Applies(request.ResourceType))
        {
            var authorized = ScimDeviceGrants.Allowed(context, request.Scope, ScimDeviceAccessMode.Read);
            Expression<Func<ScimSearchRow, bool>> delegated = item => authorized.Contains(item.Resource.StorageKey);
            branch = Expression.AndAlso(branch, Expression.Invoke(delegated, row));
        }

        if (request.AllowedIds is null)
        {
            return branch;
        }

        if (context.Database.ProviderName == "Doka.EntityFrameworkCore.MySql"
            && request.AllowedIds.Count <= ScimDenseIdPage.MaximumPointKeys)
        {
            var keys = request
                .AllowedIds
                .Select(id => ScimIdentityReservation.KeyFor(request.Scope.TenantId, request.Scope.SourceId, id))
                .ToArray();

            Expression<Func<ScimSearchRow, bool>> candidate = item => keys.Contains(item.Resource.StorageKey);
            branch = Expression.AndAlso(branch, Expression.Invoke(candidate, row));
        }

        var ids = request
            .AllowedIds
            .Select(id => ScimIdentitySearchKeys.Match(id))
            .ToArray();

        Expression<Func<ScimSearchRow, bool>> permitted = item
            => ids.Contains(EF.Functions.Collate(item.Resource.IdMatch, collation));

        return Expression.AndAlso(branch, Expression.Invoke(permitted, row));
    }

    private static Expression Compile(
        ArmFilter filter
    )
    {
        var work = new Stack<(ScimFilter Node, bool Exit, ScimAttributeDefinition? MetaScope)>();
        var results = new Stack<Expression>();
        var root = filter.Request.Filter
            ?? throw new InvalidOperationException("A filtered search arm carries its filter.");

        work.Push((ScimPrimaryFilter.Rewrite(root, filter.Request.ResourceType), false, null));

        var type = filter.Request.ResourceType;
        while (work.TryPop(out var entry))
        {
            if (entry.MetaScope is { } metaScope)
            {
                if (filter.Multiple
                    && ScimFilterBinder.IsUndefinedChild(entry.Node, metaScope, type.BaseSchema.Id))
                {
                    results.Push(Expression.Constant(false));
                    continue;
                }

                if (entry.Node is ScimAttributeFilter child)
                {
                    entry.Node = new ScimAttributeFilter(
                        new ScimFilterPath(type.BaseSchema.Id, ScimAttributeNames.Meta, child.Path.Attribute),
                        child.Operation,
                        child.Literal);
                }
            }

            switch (entry.Node)
            {
                case ScimValuePathFilter { Path.SubAttribute: null } meta
                    when meta.Path.Attribute.Equals(ScimAttributeNames.Meta, StringComparison.OrdinalIgnoreCase)
                    && (meta.Path.Schema is null
                        || meta.Path.Schema.Equals(type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)):
                    if (entry.Exit)
                    {
                        var selectedItem = results.Pop();
                        var parentPresent = results.Pop();
                        results.Push(Expression.AndAlso(parentPresent, selectedItem));
                        break;
                    }

                    _ = filter.Validator.Bind(meta, type, filter.Multiple);
                    type.TryResolveAttribute(type.BaseSchema.Id, ScimAttributeNames.Meta, null, out var metaField);
                    work.Push((meta, true, null));
                    work.Push((meta.Predicate, false, metaField));
                    work.Push((new ScimAttributeFilter(meta.Path, ScimFilterOperator.Present, default), false, null));
                    break;
                case ScimLogicalFilter logic when !entry.Exit:
                    work.Push((logic, true, entry.MetaScope));
                    work.Push((logic.Right, false, entry.MetaScope));
                    work.Push((logic.Left, false, entry.MetaScope));
                    break;
                case ScimLogicalFilter logic:
                    var right = results.Pop();
                    var left = results.Pop();
                    results.Push(
                        logic.IsConjunction
                            ? Expression.AndAlso(left, right)
                            : Expression.OrElse(left, right));

                    break;
                case ScimNegatedFilter negated when !entry.Exit:
                    work.Push((negated, true, entry.MetaScope));
                    work.Push((negated.Operand, false, entry.MetaScope));
                    break;
                case ScimNegatedFilter:
                    results.Push(Expression.Not(results.Pop()));
                    break;
                default:
                    results.Push(Leaf(filter, entry.Node));
                    break;
            }
        }

        return results.Pop();
    }

    /// <summary>Binds one comparison, answering the metadata and schema comparisons without stored values.</summary>
    private static Expression Leaf(
        ArmFilter filter,
        ScimFilter node
    )
    {
        var type = filter.Request.ResourceType;
        var path = node is ScimAttributeFilter atom
            ? atom.Path
            : ((ScimValuePathFilter)node).Path;

        var schema = path.Schema ?? type.BaseSchema.Id;
        var baseSchema = string.Equals(schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase);
        var meta = baseSchema
            && string.Equals(path.Attribute, ScimAttributeNames.Meta, StringComparison.OrdinalIgnoreCase);

        if (filter.Multiple
            && !type.TryResolveAttribute(schema, path.Attribute, path.SubAttribute, out _)
            && !(ScimDeviceSchemas.TryGetPairingSchema(type, schema, out _, out var pairing)
                && pairing.TryGetAttribute(path.Attribute, out _)))
        {
            return Expression.Constant(false);
        }

        if (node is ScimAttributeFilter container
            && path.SubAttribute is null
            && meta)
        {
            return MetaPresence(filter, container);
        }

        if (node is ScimAttributeFilter location
            && meta
            && (string.Equals(path.SubAttribute, ScimAttributeNames.Location, StringComparison.OrdinalIgnoreCase)
                || string.Equals(path.SubAttribute, ScimAttributeNames.Version, StringComparison.OrdinalIgnoreCase)))
        {
            return ScimSearchMetadata.Bind(
                filter.Request,
                filter.Validator,
                location,
                filter.Collation,
                filter.Row,
                filter.VersionCandidates,
                ScimTextOrderOptions.Of(filter.Context));
        }

        if (node is ScimAttributeFilter schemas
            && path.SubAttribute is null
            && baseSchema
            && string.Equals(path.Attribute, ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase))
        {
            return Schemas(filter.Request, filter.Validator, schemas, filter.Row, filter.Context);
        }

        if (node is ScimAttributeFilter
            && meta
            && string.Equals(path.SubAttribute, ScimAttributeNames.ResourceType, StringComparison.OrdinalIgnoreCase))
        {
            return ResourceTypeMatch(filter, node);
        }

        return Expression.Invoke(filter.Sql.Bind(node), filter.Row);
    }

    private static ConstantExpression MetaPresence(
        ArmFilter filter,
        ScimAttributeFilter container
    )
    {
        var request = filter.Request;
        var type = request.ResourceType;
        if (!request.CanReadField(type.BaseSchema.Id, ScimAttributeNames.Meta))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The search is outside the authorized field scope.");
        }

        _ = filter.Validator.Bind(container, type);
        if (!type.TryResolveAttribute(type.BaseSchema.Id, ScimAttributeNames.Meta, null, out var fields))
        {
            throw new InvalidOperationException("Every resource type declares the meta attribute.");
        }

        var present = fields.SubAttributes.Any(field
            => (field.Name != ScimAttributeNames.Location || request.Scope.ServiceBase is not null)
            && request.CanReadField(type.BaseSchema.Id, ScimAttributeNames.Meta + "." + field.Name));

        return Expression.Constant(
            container.Operation == ScimFilterOperator.Equal
                ? !present
                : present);
    }

    private static ConstantExpression ResourceTypeMatch(
        ArmFilter filter,
        ScimFilter node
    )
    {
        var request = filter.Request;
        var type = request.ResourceType;
        if (!request.CanReadField(type.BaseSchema.Id, ScimAttributeNames.Meta)
            || !request.CanReadField(type.BaseSchema.Id, ScimAttributePaths.MetaResourceType))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The search is outside the authorized field scope.");
        }

        var metadata = JsonSerializer.SerializeToElement(new { meta = new { resourceType = type.Name } });

        return Expression.Constant(
            filter
                .Validator
                .Bind(node, type)(metadata));
    }

    private static Expression Schemas(
        ScimIdentitySearchRequest request,
        ScimFilterEvaluator validator,
        ScimAttributeFilter atom,
        ParameterExpression row,
        DbContext context
    )
    {
        var type = request.ResourceType;
        var matches = validator.Bind(atom, type);

        bool Test(
            string id
        ) => matches(JsonSerializer.SerializeToElement(new { schemas = new[] { id } }));

        if (Test(type.BaseSchema.Id))
        {
            return Expression.Constant(true);
        }

        var fields = type
            .Extensions
            .Select(item => item.Schema.Id)
            .Where(id => request.CanReadSchema?.Invoke(id) == true && Test(id))
            .Select(id => ScimIdentityReservation.KeyFor(type.Name, id, string.Empty))
            .ToArray();

        if (fields.Length == 0)
        {
            return Expression.Constant(false);
        }

        Expression<Func<ScimSearchRow, bool>> active = item => context
            .Set<ScimAttributeRecord>()
            .Any(value => value.StorageKey == item.Resource.StorageKey
                && value.ParentNumber == null
                && fields.Contains(value.FieldKey));

        return Expression.Invoke(active, row);
    }

    /// <summary>The inputs of one branch filter translation.</summary>
    private readonly record struct ArmFilter(
        ScimIdentitySearchRequest Request,
        ScimSearchPredicate Sql,
        ScimFilterEvaluator Validator,
        bool Multiple,
        ParameterExpression Row,
        DbContext Context,
        string Collation,
        ScimSearchVersionCandidates VersionCandidates
    );
}
