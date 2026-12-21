namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Collects, while a write of a mirroring client is rewritten, where the client sent its members.</summary>
internal sealed class ScimMemberCarrierCollector
{
    private readonly List<(ScimMemberRule Rule, string Parent, JsonObject Element)> _elements = [];
    private readonly List<ScimMemberCarrierLocator> _selected = [];

    /// <summary>Gets or sets whether the write replaces a list that holds an agreed element.</summary>
    internal bool ReplacesList { get; init; }

    /// <summary>Records the element in which a member of a multi-valued parent arrived.</summary>
    internal void Found(
        ScimMemberRule rule,
        JsonObject element
    )
    {
        if (rule.Parent is { MultiValued: true } parent)
        {
            _elements.Add((rule, parent.Name, element));
        }
    }

    /// <summary>Records the string comparisons of a PATCH path that named a member of a multi-valued parent.</summary>
    internal void Selected(
        ScimMemberRule rule,
        ImmutableDictionary<string, string> selector
    )
    {
        if (rule.Parent is { MultiValued: true } parent)
        {
            _selected.Add(new ScimMemberCarrierLocator(rule.Key, SchemaOf(rule), parent.Name, null, selector));
        }
    }

    /// <summary>Gets the locators; an element is read only now, after every agreed member left it.</summary>
    internal ScimMemberCarrierLocator[] Locators() => _elements
        .GroupBy(item => item.Rule.Key, StringComparer.Ordinal)
        .Select(group => group.First())
        .Select(item => new ScimMemberCarrierLocator(
            item.Rule.Key,
            SchemaOf(item.Rule),
            item.Parent,
            (JsonObject)item.Element.DeepClone(),
            null))
        .Concat(_selected)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string? SchemaOf(
        ScimMemberRule rule
    ) => rule.SchemaIsBase
        ? null
        : rule.Schema;
}
