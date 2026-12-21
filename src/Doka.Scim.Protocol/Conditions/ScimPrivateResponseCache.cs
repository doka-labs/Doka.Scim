namespace Doka.Scim.Protocol.Conditions;

/// <summary>
///     A trusted client-specific agreement permitting private, revalidated storage of explicitly approved resource
///     fields.
/// </summary>
[PublicAPI]
public sealed class ScimPrivateResponseCache
{
    private readonly Func<string, string, bool> _approve;

    /// <summary>
    ///     Defines the authorization and disclosure revision, eligible schema paths and request headers that affect
    ///     selection.
    /// </summary>
    /// <remarks>
    ///     Change the revision whenever disclosure independent of the resource changes. The host resolves this
    ///     agreement after authentication.
    /// </remarks>
    public ScimPrivateResponseCache(
        string revision,
        Func<string, string, bool> approveField,
        params string[] varyByHeaders
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        ArgumentNullException.ThrowIfNull(approveField);
        ArgumentNullException.ThrowIfNull(varyByHeaders);
        if (varyByHeaders.Any(header => string.IsNullOrEmpty(header) || header == "*" || !header.All(IsToken)))
        {
            throw new ArgumentException(
                "Expected literal HTTP field names that participate in representation selection.",
                nameof(varyByHeaders));
        }

        Revision = revision;
        _approve = approveField;
        Vary =
        [
            ScimHttpHeaders.Authorization, ScimHttpHeaders.Cookie,
            .. varyByHeaders.Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    internal ImmutableArray<string> Vary { get; }
    internal string Revision { get; }

    private static bool IsToken(
        char value
    ) => char.IsAsciiLetterOrDigit(value) || "!#$%&'*+-.^_`|~".Contains(value, StringComparison.Ordinal);

    internal bool Approves(
        ScimResourceTypeDefinition type,
        JsonObject document
    ) => OnlyOrdinaryFields(type, document, _approve);

    internal static bool OnlyOrdinaryFields(
        ScimResourceTypeDefinition type,
        JsonObject document,
        Func<string, string, bool>? approve = null
    )
    {
        var pending =
            new Stack<(JsonObject Body, ScimSchemaDefinition Schema, ScimAttributeDefinition? Parent, string Path)>();

        pending.Push((document, type.BaseSchema, null, string.Empty));
        while (pending.TryPop(out var item))
        {
            foreach (var (name, value) in item.Body)
            {
                if (item.Parent is null)
                {
                    var container = item.Schema == type.BaseSchema
                        ? type.Extensions.FirstOrDefault(e => e.Schema.Id == name)
                            ?.Schema
                        : null;

                    if (container is not null
                        || ScimDeviceSchemas.TryGetBlePairingMethod(item.Schema, name, out container))
                    {
                        if (value is not JsonObject nested)
                        {
                            return false;
                        }

                        pending.Push((nested, container, null, string.Empty));
                        continue;
                    }
                }

                var known = item.Parent is null
                    ? item.Schema.TryGetAttribute(name, out var field)
                    || type.TryResolveAttribute(item.Schema.Id, name, null, out field)
                    : item.Parent.TryGetSubAttribute(name, out field);

                var path = item.Parent is null
                    ? name
                    : item.Path + "." + name;

                if (!known
                    || field is null
                    || field.RequiresProtectedStorage
                    || field.Mutability == ScimMutability.WriteOnly
                    || field.Returned == ScimReturned.Never
                    || approve?.Invoke(item.Schema.Id, path) == false)
                {
                    return false;
                }

                if (field.Type == ScimAttributeType.Complex
                    && value is not null)
                {
                    if (value is JsonObject child)
                    {
                        pending.Push((child, item.Schema, field, path));
                    }
                    else if (value is JsonArray values)
                    {
                        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
                        // ReSharper disable once ForCanBeConvertedToForeach
                        for (var i = 0; i < values.Count; i++)
                        {
                            var element = values[i];
                            if (element is not JsonObject next)
                            {
                                return false;
                            }

                            pending.Push((next, item.Schema, field, path));
                        }
                    }
                    else
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }
}
