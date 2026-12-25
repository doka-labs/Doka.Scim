namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Evaluates whether the processed method has a complete, authorized Full representation for this recipient.
/// </summary>
[PublicAPI]
public sealed partial class ScimPublicationState
{
    private readonly ScimResourceSnapshot? _after;
    private readonly ScimResourceSnapshot? _before;
    private readonly ImmutableArray<ScimPatchOperation> _patch;
    private readonly IReadOnlyList<string> _protectedChanges;
    private readonly ScimTextOrder _textOrder;

    /// <summary>Creates the state from one committed change.</summary>
    /// <param name="before">The resource before the change; null for a creation.</param>
    /// <param name="after">The resource after the change; null for a deletion.</param>
    /// <param name="patch">The operations of a PATCH; empty for other methods.</param>
    /// <param name="protectedChanges">The changed paths whose values an event must not contain.</param>
    /// <param name="textOrder">The order in which case-exact strings compare.</param>
    public ScimPublicationState(
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after,
        ImmutableArray<ScimPatchOperation> patch,
        IReadOnlyList<string> protectedChanges,
        ScimTextOrder textOrder = ScimTextOrder.CodePoint
    )
    {
        ArgumentNullException.ThrowIfNull(protectedChanges);
        _before = before;
        _after = after;
        _patch = patch;
        _protectedChanges = protectedChanges;
        _textOrder = textOrder;
    }

    /// <summary>
    ///     Identifies an explicit change of the SCIM active field for a host that has agreed to attribute-coupled
    ///     lifecycle events.
    /// </summary>
    public bool? ChangedActive()
    {
        return TryReadActive(_after, out var next)
            && next.HasValue
            && TryReadActive(_before, out var previous)
            && previous != next
                ? next
                : null;
    }

    /// <summary>
    ///     Returns the state a reader sees: the patch keeps only the assignments to fields the reader may read, and an
    ///     operation left without one is dropped.
    /// </summary>
    /// <remarks>
    ///     WHY: A field the configuration does not list does not exist for a channel, so an operation on it is no part
    ///     of the change the channel's feed receives and must not make the Full event unrepresentable.
    /// </remarks>
    internal ScimPublicationState ForReader(
        Func<string, string, bool> canRead
    )
    {
        if (_patch.IsDefaultOrEmpty)
        {
            return this;
        }

        var kept = ImmutableArray.CreateBuilder<ScimPatchOperation>(_patch.Length);
        foreach (var operation in _patch)
        {
            if (operation.Action == ScimPatchAction.RemoveMembersById)
            {
                kept.Add(operation);
                continue;
            }

            var assignments = operation
                .Assignments
                .Where(assignment => Readable(assignment.Path, canRead))
                .ToArray();

            if (assignments.Length == operation.Assignments.Length)
            {
                kept.Add(operation);
            }
            else if (assignments.Length > 0)
            {
                kept.Add(
                    new ScimPatchOperation(
                        operation.Action,

                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        assignments.ToImmutableArray(),
                        operation.PathLimits,
                        operation.MemberIds,
                        operation.AgreedElement));
            }
        }

        return new ScimPublicationState(_before, _after, kept.ToImmutable(), _protectedChanges, _textOrder);
    }

    private static bool Readable(
        ScimPatchPath path,
        Func<string, string, bool> canRead
    ) => canRead(path.SchemaId, path.Parent.Name)
        && (path.Child is null || canRead(path.SchemaId, path.Parent.Name + "." + path.Child.Name));

    private static bool TryReadActive(
        ScimResourceSnapshot? snapshot,
        out bool? value
    )
    {
        value = null;
        if (snapshot is null)
        {
            return true;
        }

        if (snapshot.Resource.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var found = false;
        foreach (var attribute in snapshot.Resource.EnumerateObject())
        {
            if (!attribute.Name.Equals(ScimAttributeNames.Active, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found)
            {
                return false;
            }

            found = true;
            switch (attribute.Value.ValueKind)
            {
                case JsonValueKind.True:
                case JsonValueKind.False:
                    value = attribute.Value.GetBoolean();
                    break;
                case JsonValueKind.Null:
                    break;
                case JsonValueKind.Undefined:
                case JsonValueKind.Object:
                case JsonValueKind.Array:
                case JsonValueKind.String:
                case JsonValueKind.Number:
                default:
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Returns the entire approved method-specific payload, or null when the historical effects cannot be proven.
    /// </summary>
    public JsonObject? Full(
        ScimPublicationChange change,
        ScimProvisioningScope recipient,
        ScimResourceProjection projection,
        Func<string, bool> allowsPath
    )
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(recipient);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(allowsPath);
        if (_after is null
            || !change.SharesInventoryWith(recipient)
            || !Identifies(_after.Resource, change.Id))
        {
            return null;
        }

        projection = projection.RestrictTo(recipient);
        if (!projection.AllowsSchema(change.Type.BaseSchema.Id)
            || !projection.AllowsField(change.Type.BaseSchema.Id, ScimAttributeNames.Id)
            || !projection.AllowsField(change.Type.BaseSchema.Id, ScimAttributeNames.Schemas))
        {
            return null;
        }

        var publication = new Publication(this, change, recipient, projection, allowsPath);
        var visible = publication.Authorized(_after.Resource);
        if (change.Method == ScimHttpMethods.Post)
        {
            return visible;
        }

        if (change.Method == ScimHttpMethods.Put)
        {
            return publication.Put(visible);
        }

        if (change.Method != ScimHttpMethods.Patch
            || _before is null
            || !Identifies(_before.Resource, change.Id)
            || _patch.IsDefaultOrEmpty
            || !change.ChangedPaths.All(allowsPath))
        {
            return null;
        }

        return publication.Patch(_before, visible);
    }

    /// <summary>Gets whether a failed replay means that the recipient cannot apply the change itself.</summary>
    /// <remarks>
    ///     WHY: The replay runs the ordinary PATCH and PUT rules on the recipient's view. They refuse a value or path
    ///     with 400, an attribute the replay has no grant for with 403, and a change that depends on a stored private
    ///     value with 503. All three are expected and lead to another event form. Any other status is a defect of the
    ///     publisher and surfaces instead of silently changing the published events.
    /// </remarks>
    internal static bool IsReplayRefusal(
        ScimProtocolException error
    ) => error.Status is ScimHttpStatusCodes.BadRequest
        or ScimHttpStatusCodes.Forbidden
        or ScimHttpStatusCodes.ServiceUnavailable;

    private static bool Identifies(
        JsonElement resource,
        string subjectId
    )
    {
        if (resource.ValueKind != JsonValueKind.Object
            || string.IsNullOrEmpty(subjectId))
        {
            return false;
        }

        var found = false;
        foreach (var field in resource.EnumerateObject())
        {
            if (!field.NameEquals(ScimAttributeNames.Id)
                && !field.NameEquals("ID")
                && !field.NameEquals("Id")
                && !field.NameEquals("iD"))
            {
                continue;
            }

            if (found
                || field.Value.ValueKind != JsonValueKind.String
                || !field.Value.ValueEquals(subjectId))
            {
                return false;
            }

            found = true;
        }

        return found;
    }

    internal static bool CanDisclose(
        ScimAttributeDefinition field
    ) => !field.RequiresProtectedStorage
        && field.Returned != ScimReturned.Never
        && field.Mutability != ScimMutability.WriteOnly;

    private static bool SafeValue(
        JsonElement value,
        ScimAttributeDefinition field,
        string schemaId,
        string path,
        ScimResourceProjection projection,
        Func<string, bool> allowsPath
    )
    {
        if (value.ValueKind is JsonValueKind.Null
            || field.Type != ScimAttributeType.Complex)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            return value
                .EnumerateArray()
                .All(item => SafeValue(item, field, schemaId, path, projection, allowsPath));
        }

        return value.ValueKind == JsonValueKind.Object
            && value
                .EnumerateObject()
                .All(member => field.TryGetSubAttribute(member.Name, out var child)
                    && CanDisclose(child)
                    && projection.AllowsField(schemaId, path + "." + child.Name)
                    && allowsPath(path + "." + child.Name)
                    && SafeValue(member.Value, child, schemaId, path + "." + child.Name, projection, allowsPath));
    }

    private static bool SafeSelector(
        ScimPatchPath path,
        ScimResourceProjection projection,
        Func<string, bool> allowsPath
    )
    {
        if (path.Selector is null)
        {
            return true;
        }

        if (!CanDisclose(path.Parent))
        {
            return false;
        }

        var pending = new Stack<ScimFilter>();
        pending.Push(path.Selector);
        while (pending.TryPop(out var part))
        {
            switch (part)
            {
                case ScimAttributeFilter atom when path.SelectedList is var simple
                    && simple.Type != ScimAttributeType.Complex
                    && string.Equals(atom.Path.Attribute, ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase)
                    && CanDisclose(simple)
                    && allowsPath(
                        path.SelectsChildElements
                            ? path.Parent.Name + "." + simple.Name
                            : simple.Name):
                    break;
                case ScimAttributeFilter atom when path.Parent.TryGetSubAttribute(atom.Path.Attribute, out var child)
                    && CanDisclose(child)
                    && projection.AllowsField(path.SchemaId, path.Parent.Name + "." + child.Name)
                    && allowsPath(path.Parent.Name + "." + child.Name):
                    break;
                case ScimLogicalFilter logic:
                    pending.Push(logic.Left);
                    pending.Push(logic.Right);
                    break;
                case ScimNegatedFilter negation: pending.Push(negation.Operand); break;
                default: return false;
            }
        }

        return true;
    }
}
