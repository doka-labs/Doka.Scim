namespace Doka.Scim.Protocol.Channels;

/// <summary>Checks the configured channels against the resource catalog and compiles their field tables.</summary>
internal static class ScimChannelCompiler
{
    /// <summary>
    ///     Compiles every channel and adds one message per violated start rule to the error list. A channel declared
    ///     with the same id for several catalogs is one channel with the grants of each catalog.
    /// </summary>
    internal static List<(ScimChannel Channel, ScimChannelPolicy Policy)> Compile(
        IEnumerable<(ScimResourceCatalog Catalog, ScimChannel Channel)> entries,
        List<string> errors
    )
    {
        var declared =
            new Dictionary<string, (ScimChannel Channel, ScimChannelPolicy Policy, List<ScimResourceCatalog> Catalogs)>(
                StringComparer.Ordinal);

        Dictionary<ScimChannelCallerMatch, string> callers = [];
        List<(ScimChannel Channel, ScimChannelPolicy Policy)> compiled = [];
        foreach (var (catalog, channel) in entries)
        {
            if (declared.TryGetValue(channel.Id, out var first))
            {
                if (first.Catalogs.Contains(catalog))
                {
                    errors.Add($"Channel id '{channel.Id}' is declared more than once.");
                    continue;
                }

                if (!SameSettings(first.Channel, channel))
                {
                    errors.Add($"Channel '{channel.Id}' is declared for two catalogs with different settings.");
                    continue;
                }

                first.Catalogs.Add(catalog);
                CompileGrants(catalog, channel, first.Policy, errors);
                continue;
            }

            // WHY: The store keeps the channel as the origin of each field it writes, in a column of this length.
            if (channel.Id.Length > ScimProvisioningScope.MaximumChannelIdLength)
            {
                errors.Add(
                    $"Channel id '{channel.Id}' is longer than "
                    + $"{ScimProvisioningScope.MaximumChannelIdLength} characters.");
            }

            // WHY: RFC 7644 section 2 asks to combine HTTP Basic authentication with other factors, so the provider
            // refuses it; D-058 allows a compatibility only for a named client, and Okta is the client that offers it.
            // https://www.rfc-editor.org/rfc/rfc7644#section-2
            if (channel.AcceptBasicAuthentication
                && channel.CompatibilityProfile != ScimCompatibilityProfile.Okta)
            {
                errors.Add($"Channel '{channel.Id}' accepts Basic authentication without the Okta profile.");
            }

            CheckValues(channel, errors);

            foreach (var match in channel.CallerMatches.Distinct())
            {
                if (!callers.TryAdd(match, channel.Id))
                {
                    errors.Add($"Channels '{callers[match]}' and '{channel.Id}' declare the same caller match.");
                }
            }

            var policy = new ScimChannelPolicy();
            CompileGrants(catalog, channel, policy, errors);
            declared.Add(channel.Id, (channel, policy, [catalog]));
            compiled.Add((channel, policy));
        }

        ScimChannelRankRule.Check(compiled, errors);
        ScimChannelCreateRule.Check(compiled, errors);

        return compiled;
    }

    /// <summary>Reports a channel setting that names no defined value and a tenant id without text.</summary>
    /// <remarks>
    ///     WHY: Configuration binding converts any number to an enumeration value, and every later comparison would
    ///     treat an unknown profile like the default one. It also turns an unset variable into an empty tenant id,
    ///     which no operation could run with.
    /// </remarks>
    private static void CheckValues(
        ScimChannel channel,
        List<string> errors
    )
    {
        const ScimChannelOperations defined = ScimChannelOperations.Read
            | ScimChannelOperations.Create
            | ScimChannelOperations.Replace
            | ScimChannelOperations.Patch
            | ScimChannelOperations.Delete
            | ScimChannelOperations.Bulk;

        if (channel.Operations == ScimChannelOperations.None)
        {
            errors.Add($"Channel '{channel.Id}' allows no operation.");
        }

        if ((channel.Operations & ~defined) != 0)
        {
            errors.Add($"Channel '{channel.Id}' names an unknown operation: {channel.Operations}.");
        }

        if (!Enum.IsDefined(channel.CompatibilityProfile))
        {
            errors.Add($"Channel '{channel.Id}' names an unknown profile: {channel.CompatibilityProfile}.");
        }

        if (!Enum.IsDefined(channel.Kind))
        {
            errors.Add($"Channel '{channel.Id}' names an unknown kind: {channel.Kind}.");
        }

        if (channel.TenantId is { } tenant
            && string.IsNullOrWhiteSpace(tenant))
        {
            errors.Add($"Channel '{channel.Id}' has a blank TenantId; leave it null for the default tenant.");
        }
    }

    private static bool SameSettings(
        ScimChannel first,
        ScimChannel second
    ) => first.Kind == second.Kind
        && first.Operations == second.Operations
        && first.TenantId == second.TenantId
        && first.RequireIfMatch == second.RequireIfMatch
        && first.AcceptBasicAuthentication == second.AcceptBasicAuthentication
        && first.RejectUnknownMembers == second.RejectUnknownMembers
        && first.CompatibilityProfile == second.CompatibilityProfile
        && first.CallerMatches.SequenceEqual(second.CallerMatches);

    private static void CompileGrants(
        ScimResourceCatalog catalog,
        ScimChannel channel,
        ScimChannelPolicy policy,
        List<string> errors
    )
    {
        policy.AddCatalog(catalog);
        foreach (var grant in channel.Grants)
        {
            var type = catalog.ResourceTypes.FirstOrDefault(type => type.Name == grant.ResourceType);
            if (type is null)
            {
                errors.Add($"Channel '{channel.Id}': resource type '{grant.ResourceType}' is not in the catalog.");
                continue;
            }

            policy.AddGrant(grant);
            var resource = policy.Resource(type);
            foreach (var path in grant.Read)
            {
                Grant(channel, resource, path, ScimChannelFieldAccess.Read, null, errors);
            }

            foreach (var path in grant.Write)
            {
                Grant(channel, resource, path, ScimChannelFieldAccess.Write, RankOf(grant, path), errors);
            }
        }

        policy.Seal();
    }

    /// <summary>
    ///     Compiles the grants of a resource type name for another definition of that name, keeping only the paths
    ///     that resolve on it.
    /// </summary>
    internal static ScimChannelResourcePolicy CompileOther(
        ScimResourceTypeDefinition type,
        List<ScimChannelResourceGrant> grants
    )
    {
        var policy = new ScimChannelResourcePolicy(type);
        foreach (var grant in grants)
        {
            foreach (var path in grant.Read)
            {
                if (TryResolve(type, path, out var field)
                    && (field.TypeValue is null || HasTypeValues(field)))
                {
                    policy.Grant(
                        field.Schema,
                        field.Path,
                        field.Attribute,
                        field.Parent,
                        ScimChannelFieldAccess.Read,
                        field.TypeValue);
                }
            }

            foreach (var path in grant.Write)
            {
                if (TryResolve(type, path, out var field)
                    && !field.ReadOnly
                    && (field.TypeValue is null || HasTypeValues(field)))
                {
                    policy.Grant(
                        field.Schema,
                        field.Path,
                        field.Attribute,
                        field.Parent,
                        ScimChannelFieldAccess.Write,
                        field.TypeValue,
                        RankOf(grant, path));
                }
            }
        }

        return policy;
    }

    private static bool HasTypeValues(
        ScimChannelGrantedField field
    ) => field.Attribute is { Type: ScimAttributeType.Complex, MultiValued: true }
        && field.Attribute.TryGetSubAttribute(ScimAttributeNames.Type, out _);

    private static void Grant(
        ScimChannel channel,
        ScimChannelResourcePolicy policy,
        string text,
        ScimChannelFieldAccess access,
        int? rank,
        List<string> errors
    )
    {
        var at = $"Channel '{channel.Id}', resource type '{policy.Type.Name}', field path '{text}'";
        if (!TryResolve(policy.Type, text, out var field))
        {
            errors.Add($"{at}: no attribute of the resource type has this path.");
            return;
        }

        if (field.TypeValue is not null
            && !(field.Attribute is { Type: ScimAttributeType.Complex, MultiValued: true }
                && field.Attribute.TryGetSubAttribute(ScimAttributeNames.Type, out _)))
        {
            errors.Add($"{at}: a grant per type value needs a multi-valued attribute with a 'type' sub-attribute.");
            return;
        }

        if ((access & ScimChannelFieldAccess.Write) != 0
            && field.ReadOnly)
        {
            errors.Add($"{at}: the attribute is readOnly and cannot be granted for writing.");
            return;
        }

        policy.Grant(
            field.Schema,
            field.Path,
            field.Attribute,
            field.Parent,
            access,
            field.TypeValue,
            rank);
    }

    private static int? RankOf(
        ScimChannelResourceGrant grant,
        string path
    ) => grant.Ranks.TryGetValue(path, out var rank)
        ? rank
        : null;

    private static bool TryResolve(
        ScimResourceTypeDefinition type,
        string text,
        out ScimChannelGrantedField field
    )
    {
        field = default;
        string? typeValue = null;
        ScimFilterPath? path;
        if (text.Contains('[', StringComparison.Ordinal))
        {
            if (!ScimFilterParser.TryParse(text, out var filter, out _)
                || filter is not ScimValuePathFilter
                {
                    Path.SubAttribute: null,
                    Predicate: ScimAttributeFilter
                    {
                        Operation: ScimFilterOperator.Equal,
                        Path: { Schema: null, SubAttribute: null } selector,
                        Literal.ValueKind: JsonValueKind.String,
                    } predicate,
                } element
                || !string.Equals(selector.Attribute, ScimAttributeNames.Type, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            path = element.Path;
            typeValue = predicate.Literal.GetString();
        }
        else if (!ScimFilterParser.TryParsePath(text, out path))
        {
            return false;
        }

        if (!TryResolveTop(type, path, out var schema, out var top))
        {
            return false;
        }

        if (path.SubAttribute is null)
        {
            field = new ScimChannelGrantedField(schema, top.Name, top, null, top.Mutability, typeValue);

            return true;
        }

        if (!top.TryGetSubAttribute(path.SubAttribute, out var child))
        {
            return false;
        }

        var readOnly = top.Mutability == ScimMutability.ReadOnly
            ? ScimMutability.ReadOnly
            : child.Mutability;

        field = new ScimChannelGrantedField(schema, top.Name + "." + child.Name, child, top.Name, readOnly, null);

        return true;
    }

    // WHY: A Bluetooth pairing method is a schema nested in the BLE extension object; its fields are checked under
    // the pairing method's schema URI, so a grant names them with that URI as well.
    private static bool TryResolveTop(
        ScimResourceTypeDefinition type,
        ScimFilterPath path,
        [NotNullWhen(true)] out string? schema,
        [NotNullWhen(true)] out ScimAttributeDefinition? top
    )
    {
        if (path.ResolveSchema(type) is { } resolved
            && type.TryResolveAttribute(path.Schema, path.Attribute, null, out top))
        {
            schema = resolved.Id;

            return true;
        }

        schema = null;
        top = null;
        if (path.Schema is not { } id)
        {
            return false;
        }

        foreach (var extension in type.Extensions)
        {
            if (ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, id, out var pairing)
                && pairing.TryGetAttribute(path.Attribute, out top))
            {
                schema = pairing.Id;

                return true;
            }
        }

        return false;
    }
}
