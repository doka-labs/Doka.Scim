namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     The customer paths a REST collection maps, as a tree of members and list positions, which refuses a body that
///     carries a value no mapped field can hold.
/// </summary>
/// <remarks>
///     A merge patch adds every member the target lacks and replaces a target by any value that is no object (RFC
///     7396 section 2); a replacement record holds every member it carries. The record keeps only mapped fields, so a
///     value outside them would be dropped. A segment that reads as a list position names a list, as the rendering of
///     the record does.
/// </remarks>
internal sealed class ScimRestRecordShape
{
    private readonly Dictionary<string, ScimRestRecordShape> _children = new(StringComparer.Ordinal);
    private bool _field;

    /// <summary>Builds the shape of the records of a collection from its mapped fields and key paths.</summary>
    internal static ScimRestRecordShape For(
        ScimRestResource resource
    )
    {
        var root = new ScimRestRecordShape();
        foreach (var path in resource.Map.SourcePaths)
        {
            root.Add(path);
        }

        root.Add(resource.KeyField);
        if (!resource.MemberKeysField.IsEmpty)
        {
            root.Add(resource.MemberKeysField);
        }

        return root;
    }

    /// <summary>Refuses the body when a member or list item that is not null has no mapped field to hold it.</summary>
    /// <remarks>
    ///     A value that is no object, or a list, where the record keeps members below it is left to
    /// <see cref="ScimMergePatch.Read" />, which refuses it on the path of the field it would replace.
    /// </remarks>
    /// <exception cref="ScimProtocolException">Status 400 for a value the record cannot hold.</exception>
    internal void Require(
        JsonElement value
    )
    {
        if (_field)
        {
            return;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var member in value
                .EnumerateObject()
                .Where(member => member.Value.ValueKind != JsonValueKind.Null))
            {
                // WHY: An object where the record keeps a list would replace the list by an object.
                if (ScimJsonInput.TryParseArrayIndex(member.Name, out _))
                {
                    throw Unheld();
                }

                Child(member.Name)
                    .Require(member.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array
            && _children.Keys.Any(segment => ScimJsonInput.TryParseArrayIndex(segment, out _)))
        {
            var position = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Null)
                {
                    Child(position.ToString(CultureInfo.InvariantCulture))
                        .Require(item);
                }

                position++;
            }
        }
    }

    /// <summary>Creates the error for a body value the record has no field for.</summary>
    internal static ScimProtocolException Unheld() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The body carries a value the record has no field for.");

    private void Add(
        ImmutableArray<string> path
    )
    {
        var node = this;
        foreach (var segment in path)
        {
            if (!node._children.TryGetValue(segment, out var child))
            {
                child = new ScimRestRecordShape();
                node._children.Add(segment, child);
            }

            node = child;
        }

        node._field = true;
    }

    private ScimRestRecordShape Child(
        string segment
    ) => _children.TryGetValue(segment, out var child)
        ? child
        : throw Unheld();
}
