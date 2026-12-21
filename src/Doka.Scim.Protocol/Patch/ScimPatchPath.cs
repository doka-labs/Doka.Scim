namespace Doka.Scim.Protocol.Patch;

/// <summary>A schema-bound PATCH target. A selector applies to the parent before an optional child.</summary>
[PublicAPI]
public sealed class ScimPatchPath
{
    internal ScimPatchPath(
        string expression,
        string schemaId,
        ScimAttributeDefinition parent,
        ScimFilter? selector,
        ScimAttributeDefinition? child,
        bool selectsChildElements
    )
    {
        Expression = expression;
        SchemaId = schemaId;
        Parent = parent;
        Selector = selector;
        Child = child;
        SelectsChildElements = selectsChildElements;
        SelectedList = selectsChildElements
            ? child ?? throw new ArgumentNullException(nameof(child))
            : parent;
    }

    /// <summary>Gets the list a selector filters: the child when it selects child elements, else the parent.</summary>
    internal ScimAttributeDefinition SelectedList { get; }

    internal string Expression { get; }

    /// <summary>Gets the schema containing the selected parent.</summary>
    public string SchemaId { get; }

    /// <summary>Gets the selected top-level attribute.</summary>
    public ScimAttributeDefinition Parent { get; }

    /// <summary>Gets the predicate evaluated against the current members of the selected list.</summary>
    [JsonIgnore]
    public ScimFilter? Selector { get; }

    /// <summary>Gets whether the selector applies to the child list itself.</summary>
    public bool SelectsChildElements { get; }

    /// <summary>Gets the optional sub-attribute to modify.</summary>
    public ScimAttributeDefinition? Child { get; }

    /// <summary>
    ///     Gets the element that the selector's equality comparisons with strings describe, or null when the
    ///     selector is anything else.
    /// </summary>
    internal JsonObject? AgreedSeed()
    {
        if (Selector is null)
        {
            return null;
        }

        var seed = new JsonObject();

        return Collect(Selector)
            ? seed
            : null;

        bool Collect(
            ScimFilter node
        )
        {
            switch (node)
            {
                case ScimLogicalFilter { IsConjunction: true } logical:
                    return Collect(logical.Left) && Collect(logical.Right);
                case ScimAttributeFilter
                {
                    Operation: ScimFilterOperator.Equal,
                    Path.SubAttribute: null,
                    Literal.ValueKind: JsonValueKind.String,
                } atom when Parent.TryGetSubAttribute(atom.Path.Attribute, out var field):
                    seed[field.Name] = atom.Literal.GetString();

                    return true;
                default:
                    return false;
            }
        }
    }
}
