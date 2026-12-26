namespace Doka.Scim.Protocol.Provisioning;

/// <summary>One checked member of a <see cref="ScimMemberAgreement" />, resolved against its resource type.</summary>
internal sealed class ScimMemberRule
{
    private ScimMemberRule(
        ScimResourceTypeDefinition type,
        string schema,
        ScimAttributeDefinition? parent,
        string member,
        ScimMemberTarget target,
        ScimFilterPath targetPath,
        ScimMemberElement? element
    )
    {
        Schema = schema;
        SchemaIsBase = string.Equals(schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase);
        Parent = parent;
        Member = member;
        Target = target;
        TargetPath = targetPath;
        Element = element;
        TargetText = targetPath.Schema is { } targetSchema
            ? targetSchema + ":" + Local(targetPath)
            : Local(targetPath);

        ElementSelector = TargetText
            + "["
            + string.Join(
                " and ",
                target
                    .FixedValues
                    .OrderBy(item => item.Key, StringComparer.Ordinal)
                    .Select(item => item.Key + " eq " + JsonSerializer.Serialize(item.Value)))
            + "]";
    }

    /// <summary>Gets the schema whose objects carry the member: the base schema or an extension.</summary>
    internal string Schema { get; }

    internal bool SchemaIsBase { get; }

    /// <summary>Gets the complex attribute whose objects carry the member, or null for a schema member.</summary>
    internal ScimAttributeDefinition? Parent { get; }

    internal string Member { get; }

    internal ScimMemberTarget Target { get; }

    /// <summary>Gets the receiving path, or the multi-valued attribute of an element target.</summary>
    internal ScimFilterPath TargetPath { get; }

    /// <summary>Gets the element target, or null for an attribute target.</summary>
    internal ScimMemberElement? Element { get; }

    /// <summary>Gets the member as event 4030 logs it, qualified by its schema URN for an extension.</summary>
    internal string Key => (SchemaIsBase
            ? string.Empty
            : Schema + ":")
        + (Parent is null
            ? Member
            : Parent.Name + "." + Member);

    /// <summary>Gets the target in attribute notation, as a PATCH path or an attribute list entry names it.</summary>
    internal string TargetText { get; }

    /// <summary>Gets the PATCH path that selects the agreed element.</summary>
    internal string ElementSelector { get; }

    internal static ScimMemberRule Create(
        ScimResourceTypeDefinition type,
        string key,
        ScimMemberTarget target
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!ScimFilterParser.TryParsePath(key, out var source)
            || SchemaOf(type, source.Schema) is not { } schema)
        {
            throw new ArgumentException(
                $"The agreed member '{key}' is no attribute path of the base schema or an extension.",
                nameof(key));
        }

        ScimAttributeDefinition? parent = null;
        string member;
        if (source.SubAttribute is null)
        {
            member = source.Attribute;
            if (schema.TryGetAttribute(member, out _)
                || (ReferenceEquals(schema, type.BaseSchema)
                    && (type.TryResolveAttribute(null, member, null, out _) || Extension(type, member) is not null)))
            {
                throw new ArgumentException($"The agreed member '{key}' is defined by the schema.", nameof(key));
            }
        }
        else
        {
            if (!schema.TryGetAttribute(source.Attribute, out parent)
                || parent.Type != ScimAttributeType.Complex)
            {
                throw new ArgumentException(
                    $"The agreed member '{key}' needs a complex attribute of its schema.",
                    nameof(key));
            }

            member = source.SubAttribute;
            if (parent.TryGetSubAttribute(member, out _))
            {
                throw new ArgumentException($"The agreed member '{key}' is defined by the schema.", nameof(key));
            }
        }

        return target.IsElement
            ? CreateElement(type, key, schema.Id, parent, member, target)
            : CreateAttribute(type, key, schema.Id, parent, member, target);
    }

    /// <summary>Describes the rule for the fingerprint of its agreement.</summary>
    internal string Describe() => Key
        + "->"
        + (Element is { } element
            ? ElementSelector + "." + element.Value
            : TargetText);

    /// <summary>Gets whether a PATCH or filter path names this member.</summary>
    internal bool Names(
        ScimFilterPath path
    )
    {
        if (!InSchema(path.Schema))
        {
            return false;
        }

        return Parent is null
            ? path.SubAttribute is null && string.Equals(path.Attribute, Member, StringComparison.OrdinalIgnoreCase)
            : string.Equals(path.Attribute, Parent.Name, StringComparison.OrdinalIgnoreCase)
            && string.Equals(path.SubAttribute, Member, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets whether the schema URN of a path, or its absence, selects the schema of the member.</summary>
    /// <remarks>WHY: RFC 7644 section 3.10 resolves an unqualified name in the base schema only.</remarks>
    internal bool InSchema(
        string? schema
    ) => schema is null
        ? SchemaIsBase
        : string.Equals(schema, Schema, StringComparison.OrdinalIgnoreCase);

    private static ScimSchemaDefinition? SchemaOf(
        ScimResourceTypeDefinition type,
        string? schema
    ) => schema is null || string.Equals(schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
        ? type.BaseSchema
        : Extension(type, schema)
            ?.Schema;

    private static ScimSchemaExtension? Extension(
        ScimResourceTypeDefinition type,
        string schema
    ) => type.Extensions.FirstOrDefault(extension => string.Equals(
        extension.Schema.Id,
        schema,
        StringComparison.OrdinalIgnoreCase));

    private static ScimMemberRule CreateAttribute(
        ScimResourceTypeDefinition type,
        string key,
        string schema,
        ScimAttributeDefinition? parent,
        string member,
        ScimMemberTarget target
    )
    {
        if (!ScimFilterParser.TryParsePath(target.Attribute, out var path)
            || !type.TryResolveAttribute(path.Schema, path.Attribute, path.SubAttribute, out var field)
            || field.Type == ScimAttributeType.Complex
            || field.MultiValued
            || field.Mutability == ScimMutability.ReadOnly)
        {
            throw new ArgumentException(
                $"The target of '{key}' must be a writable single-valued simple attribute.",
                nameof(target));
        }

        var targetPath = path with { Schema = Qualifier(type, path) };

        return new ScimMemberRule(
            type,
            schema,
            parent,
            member,
            target,
            targetPath,
            null);
    }

    private static ScimMemberRule CreateElement(
        ScimResourceTypeDefinition type,
        string key,
        string schema,
        ScimAttributeDefinition? parent,
        string member,
        ScimMemberTarget target
    )
    {
        if (!ScimFilterParser.TryParsePath(target.Attribute, out var path)
            || path.SubAttribute is not null
            || SchemaOf(type, path.Schema) is not { } owner
            || !owner.TryGetAttribute(path.Attribute, out var element)
            || element.Type != ScimAttributeType.Complex
            || !element.MultiValued
            || element.Mutability == ScimMutability.ReadOnly
            || target.ValueAttribute is not { } valueAttribute
            || !element.TryGetSubAttribute(valueAttribute, out var receiver)
            || receiver.Mutability == ScimMutability.ReadOnly
            || !Identifying(element, receiver.Name, target.FixedValues.Keys))
        {
            throw new ArgumentException(
                $"The target of '{key}' must be a writable multi-valued attribute with a writable receiving "
                + "sub-attribute and other writable text sub-attributes that identify the element.",
                nameof(target));
        }

        return new ScimMemberRule(
            type,
            schema,
            parent,
            member,
            target,
            new ScimFilterPath(Qualifier(type, path), element.Name, null),
            new ScimMemberElement(element.Name, receiver.Name));
    }

    private static bool Identifying(
        ScimAttributeDefinition element,
        string receiver,
        IEnumerable<string> names
    ) => names.All(name => !string.Equals(name, receiver, StringComparison.OrdinalIgnoreCase)
        && element.TryGetSubAttribute(name, out var field)
        && field.Type == ScimAttributeType.Text
        && field.Mutability != ScimMutability.ReadOnly);

    /// <summary>Gets the extension URN that qualifies a target, or null for the base schema.</summary>
    private static string? Qualifier(
        ScimResourceTypeDefinition type,
        ScimFilterPath path
    ) => path.Schema is { } named && !string.Equals(named, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
        ? type.Extensions.First(extension => string.Equals(
                extension.Schema.Id,
                named,
                StringComparison.OrdinalIgnoreCase))
            .Schema.Id
        : null;

    private static string Local(
        ScimFilterPath path
    ) => path.SubAttribute is null
        ? path.Attribute
        : path.Attribute + "." + path.SubAttribute;
}
