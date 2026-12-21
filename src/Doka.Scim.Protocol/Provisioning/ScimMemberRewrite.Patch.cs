namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimMemberRewrite
{
    /// <summary>Rewrites a PATCH request and returns the number of mapped members.</summary>
    internal static ReadOnlyMemory<byte> Patch(
        ScimMemberAgreement agreement,
        ReadOnlyMemory<byte> body,
        int maximumDepth,
        ScimMemberCarrierCollector? carriers,
        out int mapped
    )
    {
        mapped = 0;
        if (!Mentions(agreement, body)
            || Parse(body, maximumDepth) is not JsonObject request
            || Member(request, ScimMessageMembers.Operations) is not JsonArray operations)
        {
            return body;
        }

        var rewritten = new JsonArray();
        foreach (var node in operations.ToArray())
        {
            operations.Remove(node);
            if (node is not JsonObject operation)
            {
                rewritten.Add(node);

                continue;
            }

            mapped += Operation(agreement, operation, rewritten, carriers);
        }

        if (mapped == 0)
        {
            return body;
        }

        request[Key(request, ScimMessageMembers.Operations)] = rewritten;

        return Serialize(request, maximumDepth);
    }

    private static int Operation(
        ScimMemberAgreement agreement,
        JsonObject operation,
        JsonArray rewritten,
        ScimMemberCarrierCollector? carriers
    )
    {
        // WHY: Only the rewrite marks an operation on an agreed element; a mark the client sent is not its to set.
        if (KeyOrNull(operation, ScimPatchParser.AgreedElementMember) is { } mark)
        {
            operation.Remove(mark);
        }

        var name = (Member(operation, ScimMessageMembers.Op) as JsonValue)?.TryGetValue<string>(out var text) == true
            ? text.ToLowerInvariant()
            : null;

        var value = Member(operation, ScimMessageMembers.Value);
        if (Member(operation, ScimMessageMembers.Path) is JsonValue pathNode
            && pathNode.TryGetValue<string>(out var pathText))
        {
            return PathOperation(
                agreement,
                operation,
                name,
                pathText,
                value,
                rewritten,
                carriers);
        }

        rewritten.Add(operation);
        if (name is not (ScimPatchOperations.Add or ScimPatchOperations.Replace)
            || value is not JsonObject root)
        {
            return 0;
        }

        var mapped = 0;
        foreach (var rule in agreement.Rules)
        {
            if (Extract(rule, root, carriers) is not { } extracted)
            {
                continue;
            }

            mapped++;

            // WHY: A replace without a path replaces each attribute its value names. The element of an element
            // target joins that value only when the value replaces the whole multi-valued attribute anyway;
            // otherwise it would replace the other elements too, so it is replaced on its own.
            if (name == ScimPatchOperations.Replace
                && (rule.Element is not { } element || Carries(rule, element, root)))
            {
                Place(rule, root, extracted);
            }
            else
            {
                Assign(rule, extracted, rewritten);
            }
        }

        // WHY: An operation whose value carried only agreed members has nothing left to assign; an empty value
        // would be an invalid operation of its own.
        if (mapped > 0
            && root.Count == 0)
        {
            rewritten.Remove(operation);
        }

        return mapped;
    }

    private static int PathOperation(
        ScimMemberAgreement agreement,
        JsonObject operation,
        string? name,
        string path,
        JsonNode? value,
        JsonArray rewritten,
        ScimMemberCarrierCollector? carriers
    )
    {
        var (attribute, member) = Split(path);
        foreach (var rule in agreement.Rules)
        {
            if (!Matches(rule, attribute, member))
            {
                continue;
            }

            if (carriers is not null
                && Selector(path) is { } selector)
            {
                carriers.Selected(rule, selector);
            }

            if (rule.Element is not { } element)
            {
                operation[Key(operation, ScimMessageMembers.Path)] = rule.TargetText;
                rewritten.Add(operation);

                return 1;
            }

            rewritten.Add(
                name is ScimPatchOperations.Add or ScimPatchOperations.Replace
                && value is not null
                && value.GetValueKind() != JsonValueKind.Null
                    ? AgreedReplace(rule, element, value.DeepClone())
                    : new JsonObject
                    {
                        [ScimMessageMembers.Op] = ScimPatchOperations.Remove,
                        [ScimMessageMembers.Path] = rule.ElementSelector + "." + element.Value,
                        [ScimPatchParser.AgreedElementMember] = true,
                    });

            return 1;
        }

        rewritten.Add(operation);
        var mapped = 0;
        if (name is not (ScimPatchOperations.Add or ScimPatchOperations.Replace)
            || member is not null
            || value is null)
        {
            return 0;
        }

        foreach (var rule in agreement.Rules)
        {
            if (rule.Parent is null
                || !string.Equals(Local(rule, attribute), rule.Parent.Name, StringComparison.OrdinalIgnoreCase)
                || ExtractFrom(rule, value, carriers) is not { } extracted)
            {
                continue;
            }

            mapped++;
            Assign(rule, extracted, rewritten);
        }

        return mapped;
    }

    /// <summary>Appends the operation that sets the target of a member from the value of an add or replace.</summary>
    private static void Assign(
        ScimMemberRule rule,
        JsonNode value,
        JsonArray rewritten
    )
    {
        if (rule.Element is not { } element)
        {
            rewritten.Add(
                new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
                    [ScimMessageMembers.Path] = rule.TargetText,
                    [ScimMessageMembers.Value] = value,
                });

            return;
        }

        rewritten.Add(AgreedReplace(rule, element, value));
    }

    /// <summary>
    ///     Sets the receiving sub-attribute of the agreed element, which the PATCH engine creates when it is
    ///     missing; the other sub-attributes of an existing element stay as they are.
    /// </summary>
    private static JsonObject AgreedReplace(
        ScimMemberRule rule,
        ScimMemberElement element,
        JsonNode value
    ) => new()
    {
        [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
        [ScimMessageMembers.Path] = rule.ElementSelector + "." + element.Value,
        [ScimMessageMembers.Value] = value,
        [ScimPatchParser.AgreedElementMember] = true,
    };

    /// <summary>Gets whether the value of a replace without a path replaces the whole multi-valued target.</summary>
    private static bool Carries(
        ScimMemberRule rule,
        ScimMemberElement element,
        JsonObject root
    ) => (rule.TargetPath.Schema is { } schema
            ? Member(root, schema) as JsonObject
            : root) is { } owner
        && KeyOrNull(owner, element.Name) is not null;

    /// <summary>
    ///     Gets the string values an element filter of a PATCH path compares, or null when the path has no filter
    ///     or one that is more than a conjunction of such comparisons.
    /// </summary>
    private static ImmutableDictionary<string, string>? Selector(
        string path
    )
    {
        var open = path.IndexOf('[', StringComparison.Ordinal);
        var close = path.LastIndexOf(']');
        if (open < 0
            || close <= open
            || !ScimFilterParser.TryParse(path[(open + 1)..close], out var filter, out _))
        {
            return null;
        }

        var values = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);

        return Collect(filter)
            ? values.ToImmutable()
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
                } atom when !values.ContainsKey(atom.Path.Attribute):
                    values[atom.Path.Attribute] = atom.Literal.GetRequiredString();

                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>Gets whether a PATCH request replaces a whole list that holds an agreed element.</summary>
    internal static bool ReplacesAgreedList(
        ScimMemberAgreement agreement,
        ReadOnlyMemory<byte> body,
        int maximumDepth
    )
    {
        if (Parse(body, maximumDepth) is not JsonObject request
            || Member(request, ScimMessageMembers.Operations) is not JsonArray operations)
        {
            return false;
        }

        var elements = agreement
            .Rules
            .SelectMany(rule => rule.Element is { } element
                ? new[] { (Rule: rule, Element: element) }
                : [])
            .ToArray();

        return operations
            .OfType<JsonObject>()
            .Where(operation
                => (Member(operation, ScimMessageMembers.Op) as JsonValue)?.TryGetValue<string>(out var name) == true
                && string.Equals(name, ScimPatchOperations.Replace, StringComparison.OrdinalIgnoreCase))
            .Any(operation => elements.Any(item => Member(operation, ScimMessageMembers.Path) is JsonValue path
                && path.TryGetValue<string>(out var text)
                    ? ScimFilterParser.TryParsePath(text, out var parsed)
                    && parsed.SubAttribute is null
                    && string.Equals(parsed.Attribute, item.Element.Name, StringComparison.OrdinalIgnoreCase)
                    && (parsed.Schema ?? item.Rule.TargetPath.Schema) == item.Rule.TargetPath.Schema
                    : Member(operation, ScimMessageMembers.Value) is JsonObject value
                    && Carries(item.Rule, item.Element, value)));
    }

    /// <summary>Splits a PATCH path into its attribute and the member after an optional element filter.</summary>
    private static (string Attribute, string? Member) Split(
        string path
    )
    {
        var close = path.LastIndexOf(']');
        var dot = path.LastIndexOf('.');
        var open = path.IndexOf('[', StringComparison.Ordinal);
        if (open >= 0
            && close > open)
        {
            return (path[..open], dot > close
                ? path[(dot + 1)..]
                : null);
        }

        // WHY: A schema URN contains dots in its version; only a dot after the last colon separates a member.
        var colon = path.LastIndexOf(':');

        return dot > colon
            ? (path[..dot], path[(dot + 1)..])
            : (path, null);
    }

    private static bool Matches(
        ScimMemberRule rule,
        string attribute,
        string? member
    )
    {
        var local = Local(rule, attribute);
        if (local is null)
        {
            return false;
        }

        return rule.Parent is null
            ? member is null && string.Equals(local, rule.Member, StringComparison.OrdinalIgnoreCase)
            : string.Equals(local, rule.Parent.Name, StringComparison.OrdinalIgnoreCase)
            && string.Equals(member, rule.Member, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Strips the URN of the member's schema from a PATCH path attribute; null for another schema.</summary>
    private static string? Local(
        ScimMemberRule rule,
        string attribute
    )
    {
        if (!attribute.Contains(':', StringComparison.Ordinal))
        {
            return rule.InSchema(null)
                ? attribute
                : null;
        }

        return attribute.StartsWith(rule.Schema + ":", StringComparison.OrdinalIgnoreCase)
            ? attribute[(rule.Schema.Length + 1)..]
            : null;
    }
}
