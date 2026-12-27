namespace Doka.Scim.Protocol.Filters;

/// <summary>Evaluates bound filters on a canonical resource or PATCH element already available to the caller.</summary>
/// <remarks>
///     Database searches translate the filter to the relational provider. Authorization precedes binding.
/// </remarks>
[PublicAPI]
public sealed class ScimFilterEvaluator
{
    private readonly ScimReferenceComparison _references;
    private readonly ScimScalarComparison _scalars;

    /// <summary>
    ///     Creates the evaluator with shared identifier preparation, the trusted SCIM URI resolution base and the
    ///     order of case-exact strings.
    /// </summary>
    public ScimFilterEvaluator(
        IScimUserNamePreparation? userNames = null,
        Uri? serviceBase = null,
        IEnumerable<ScimResourceTypeDefinition>? referenceTypes = null,
        ScimTextOrder textOrder = ScimTextOrder.CodePoint
    )
    {
        _references = new ScimReferenceComparison(serviceBase, referenceTypes);
        _scalars = new ScimScalarComparison(userNames ?? new ScimUserNamePreparation(), _references, textOrder);
    }

    internal ScimReferenceComparison References => _references;

    /// <summary>Validates and binds a parsed filter once for a given resource type.</summary>
    /// <param name="predicate">The parsed filter.</param>
    /// <param name="type">The participating resource type.</param>
    /// <param name="multiResourceSearch">
    ///     Treat attributes outside this type as undefined when searching multiple types.
    /// </param>
    public Func<JsonElement, bool> Bind(
        ScimFilter predicate,
        ScimResourceTypeDefinition type,
        bool multiResourceSearch = false
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(type);

        return Compile(
            ScimPrimaryFilter.Rewrite(predicate, type),
            type,
            new Scope(null, type.BaseSchema.Id, true),
            multiResourceSearch);
    }

    /// <summary>Validates and binds a PATCH element filter for evaluation against each same-list element.</summary>
    public Func<JsonElement, bool> BindSelector(
        ScimFilter predicate,
        ScimAttributeDefinition target,
        string? schemaId = null
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(target);
        ScimFilterBinder.ValidateSelector(predicate, target, schemaId);

        return Compile(
            ScimPrimaryFilter.RewriteSelector(predicate, target),
            null,
            new Scope(target, schemaId, true),
            false);
    }

    /// <summary>Compares assigned or unassigned scalar occurrences using the declared attribute semantics.</summary>
    public bool AreEqual(
        ScimAttributeDefinition target,
        JsonElement left,
        JsonElement right
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        var standardUserName = ScimIdentitySchemas.User.TryGetAttribute(ScimAttributeNames.UserName, out var userName)
            && ReferenceEquals(target, userName);

        return AreEqual(target, left, right, standardUserName);
    }

    internal bool AreEqual(
        ScimAttributeDefinition target,
        JsonElement left,
        JsonElement right,
        bool standardUserName
    )
    {
        if (ScimScalarComparison.IsUnassigned(left)
            || ScimScalarComparison.IsUnassigned(right))
        {
            return ScimScalarComparison.IsUnassigned(left) && ScimScalarComparison.IsUnassigned(right);
        }

        try
        {
            return _scalars
                .Bind(
                    target,
                    ScimFilterOperator.Equal,
                    right,
                    _references.IsVersionComparable(target),
                    standardUserName)(left);
        }
        catch (ScimProtocolException error) when (error.ScimType == ScimErrorKeywords.InvalidFilter)
        {
            // WHY: Both values belong to a resource here, so the client sent an invalid value and no filter.
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "A value of the resource is invalid for its attribute.");
        }
    }

    internal bool SameInputElement(
        ScimAttributeDefinition field,
        JsonElement left,
        JsonElement right
    )
    {
        if (field.MultiValued)
        {
            return Equals(
                ScimMultiValueIdentity.ComponentKey(field, left, this),
                ScimMultiValueIdentity.ComponentKey(field, right, this));
        }

        return SameScalar(field, left, right);
    }

    /// <summary>
    ///     Compares two scalar values like <see cref="AreEqual(ScimAttributeDefinition,JsonElement,JsonElement)" />,
    ///     and compares references that need a missing service base by their text.
    /// </summary>
    internal bool SameScalar(
        ScimAttributeDefinition field,
        JsonElement left,
        JsonElement right
    )
    {
        if (field.Type == ScimAttributeType.Reference
            && left.ValueKind == JsonValueKind.String
            && right.ValueKind == JsonValueKind.String)
        {
            return _references.InputKey(left.GetRequiredString(), field)
                == _references.InputKey(right.GetRequiredString(), field);
        }

        return AreEqual(field, left, right);
    }

    /// <summary>
    ///     Gets a hash that two values share whenever <see cref="SameScalar" /> accepts them; a protected value and
    ///     an identifier with its own preparation share one hash, so that no key is formed from them.
    /// </summary>
    internal int ScalarHash(
        ScimAttributeDefinition field,
        JsonElement value
    ) => field.IsPrivateInput
        || field.RequiresProtectedStorage
        || field.Name == ScimAttributeNames.Password
        || ScimScalarComparison.IsUserName(field)
            ? 0
            : ListComponentKey(field, value)
                ?.GetHashCode()
            ?? 0;

    internal object? ListComponentKey(
        ScimAttributeDefinition field,
        JsonElement value
    )
    {
        if (value.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        return field.Type switch
        {
            ScimAttributeType.Text => ScimStringComparison.GetKey(value.GetRequiredString(), field.CaseExact == true),
            ScimAttributeType.Reference => _references.InputKey(value.GetRequiredString(), field),
            ScimAttributeType.Boolean => value.GetBoolean(),
            ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber => new ScimNumericComparison(
                value.GetRawText()),
            ScimAttributeType.DateTime => new ScimTemporalComparison(value.GetRequiredString()),
            ScimAttributeType.Binary when ScimBinaryValue.TryDecode(field, value.GetString(), out var bytes) => Convert
                .ToBase64String(bytes),
            _ => throw ScimJsonInput.Invalid(),
        };
    }

    /// <summary>
    ///     Evaluates presence over a scalar value or the elements and descendants of an assigned attribute.
    /// </summary>
    public static bool IsPresent(
        JsonElement value
    ) => ScimScalarComparison.IsPresent(value);

    /// <summary>Binds a valid XSD dateTime once. Compares a UTC instant in .NET ticks against that value.</summary>
    /// <remarks>A null comparison indicates overlapping possible instants for an operand without an offset.</remarks>
    public static Func<long, int?> BindUtcInstantComparison(
        JsonElement dateTime
    )
    {
        if (!ScimPrimitiveValue.IsValid(ScimAttributeType.DateTime, dateTime))
        {
            throw InvalidFilter();
        }

        var operand = new ScimTemporalComparison(dateTime.GetRequiredString());

        return ticks => ScimTemporalComparison
            .FromUtcTicks(ticks)
            .CompareTo(operand);
    }

    private Func<JsonElement, bool> Compile(
        ScimFilter root,
        ScimResourceTypeDefinition? type,
        Scope scope,
        bool allowUndefined
    )
    {
        ArgumentNullException.ThrowIfNull(root);
        List<ScimFilterInstruction> code = [];
        var pending = new Stack<(ScimFilter Node, Scope Scope, int? Opening)>();
        pending.Push((root, scope, null));
        while (pending.TryPop(out var task))
        {
            switch (task.Node)
            {
                case ScimLogicalFilter logical when task.Opening is null:
                    pending.Push((logical, task.Scope, 0));
                    pending.Push((logical.Right, task.Scope, null));
                    pending.Push((logical.Left, task.Scope, null));
                    break;
                case ScimLogicalFilter logical:
                    code.Add(
                        new ScimFilterInstruction(
                            logical.IsConjunction
                                ? ScimFilterCode.And
                                : ScimFilterCode.Or));

                    break;
                case ScimNegatedFilter negated when task.Opening is null:
                    pending.Push((negated, task.Scope, 0));
                    pending.Push((negated.Operand, task.Scope, null));
                    break;
                case ScimNegatedFilter:
                    code.Add(new ScimFilterInstruction(ScimFilterCode.Not));
                    break;
                case ScimValuePathFilter valuePath when task.Opening is null:
                    OpenElements(valuePath, task.Scope, type, allowUndefined, code, pending);
                    break;
                case ScimValuePathFilter when task.Opening is { } opening:
                    {
                        code[opening] = code[opening] with { Jump = code.Count + 1 };
                        code.Add(new ScimFilterInstruction(ScimFilterCode.EndElements, Jump: opening + 1));
                        break;
                    }
                case ScimAttributeFilter atom:
                    code.Add(CompileTest(atom, task.Scope, type, allowUndefined));
                    break;
            }
        }

        return new ScimFilterProgram([.. code]).Evaluate;
    }

    private static void OpenElements(
        ScimValuePathFilter valuePath,
        Scope scope,
        ScimResourceTypeDefinition? type,
        bool allowUndefined,
        List<ScimFilterInstruction> code,
        Stack<(ScimFilter Node, Scope Scope, int? Opening)> pending
    )
    {
        var path = Resolve(valuePath.Path, scope, type, allowUndefined);
        var target = path?.Attribute;
        if (target is not null
            && target.Type != ScimAttributeType.Complex)
        {
            throw InvalidFilter();
        }

        var opening = code.Count;
        code.Add(new ScimFilterInstruction(ScimFilterCode.BeginElements, path));
        pending.Push((valuePath, scope, opening));
        pending.Push((valuePath.Predicate, new Scope(target, path?.SchemaId, target is not null), null));
    }

    private ScimFilterInstruction CompileTest(
        ScimAttributeFilter atom,
        Scope scope,
        ScimResourceTypeDefinition? type,
        bool allowUndefined
    )
    {
        var path = Resolve(atom.Path, scope, type, allowUndefined);
        if (path is null)
        {
            return new ScimFilterInstruction(ScimFilterCode.Undefined);
        }

        // WHY: RFC 7644 Figure 2 also uses "emails co ...", which compares each significant value.
        if (atom.ImplicitValue(path.Attribute) is { } value)
        {
            path = path.WithChild(value);
        }

        ScimFilterBinder.ValidatePredicate(atom, path.Attribute);
        var standardUserName = scope.Element is null
            && path.SchemaId == ScimIdentitySchemas.User.Id
            && path.Components is [ScimAttributeNames.UserName];

        var match = _scalars.Bind(
            path.Attribute,
            atom.Operation,
            atom.Literal,
            path.VersionComparable,
            standardUserName);

        var unassignedMatches = atom is
        {
            Operation: ScimFilterOperator.Equal,
            Literal.ValueKind: JsonValueKind.Null,
        };

        return new ScimFilterInstruction(ScimFilterCode.Test, path, match, UnassignedMatches: unassignedMatches);
    }

    private static ScimBoundFilterPath? Resolve(
        ScimFilterPath path,
        Scope scope,
        ScimResourceTypeDefinition? type,
        bool allowUndefined
    )
    {
        if (!scope.Known)
        {
            return null;
        }

        if (scope.Element is { } element)
        {
            if (allowUndefined && ScimFilterBinder.IsUndefinedChild(path, element, scope.SchemaId))
            {
                return null;
            }

            if (element.Type != ScimAttributeType.Complex)
            {
                if (path.Schema is not null
                    || path.SubAttribute is not null
                    || !path.Attribute.Equals(ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase))
                {
                    throw InvalidFilter();
                }

                return new ScimBoundFilterPath(scope.SchemaId, null, [], element, false);
            }

            if ((path.Schema is not null
                    && !string.Equals(path.Schema, scope.SchemaId, StringComparison.OrdinalIgnoreCase))
                || !element.TryGetSubAttribute(path.Attribute, out var direct))
            {
                throw InvalidFilter();
            }

            return ResolveChild(
                new ScimBoundFilterPath(
                    scope.SchemaId,
                    null,
                    [direct.Name],
                    direct,
                    element.MultiValued && direct.Name == ScimAttributeNames.Ref),
                path.SubAttribute);
        }

        if (type is null)
        {
            throw new InvalidOperationException("A filter path outside an element scope requires a resource type.");
        }

        if (ScimDeviceSchemas.TryGetPairingSchema(type, path.Schema, out var ble, out var pairing))
        {
            if (!pairing.TryGetAttribute(path.Attribute, out var member))
            {
                return allowUndefined
                    ? null
                    : throw InvalidFilter();
            }

            return ResolveChild(
                new ScimBoundFilterPath(pairing.Id, ble.Id, [pairing.Id, member.Name], member, false),
                path.SubAttribute);
        }

        var schema = path.ResolveSchema(type);
        if (schema is null
            || !type.TryResolveAttribute(schema.Id, path.Attribute, null, out var parent))
        {
            return allowUndefined
                ? null
                : throw InvalidFilter();
        }

        var container = schema == type.BaseSchema
            ? null
            : schema.Id;

        if (allowUndefined
            && path.SubAttribute is not null
            && !parent.TryGetSubAttribute(path.SubAttribute, out _))
        {
            return null;
        }

        return ResolveChild(
            new ScimBoundFilterPath(schema.Id, container, [parent.Name], parent, false),
            path.SubAttribute);
    }

    private static ScimBoundFilterPath ResolveChild(
        ScimBoundFilterPath path,
        string? child
    )
    {
        if (child is null)
        {
            return path;
        }

        return path.Attribute.TryGetSubAttribute(child, out var descriptor)
            ? path.WithChild(descriptor)
            : throw InvalidFilter();
    }

    private static ScimProtocolException InvalidFilter() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidFilter,
        "The filter cannot be applied to this schema path.");

    private readonly record struct Scope(
        ScimAttributeDefinition? Element,
        string? SchemaId,
        bool Known
    );
}
