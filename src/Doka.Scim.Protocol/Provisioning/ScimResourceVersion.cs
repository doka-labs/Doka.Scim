namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Builds the resource-specific component of a strong SCIM representation validator.</summary>
[PublicAPI]
public static class ScimResourceVersion
{
    /// <summary>
    ///     Hashes the exact resource identity, inventory and committed revision using length-delimited UTF-8.
    /// </summary>
    public static string Token(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        long revision
    )
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(resourceId);
        ArgumentNullException.ThrowIfNull(scope);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> size = stackalloc byte[4];
        foreach (var value in new[]
            {
                "Doka.Scim resource revision 1",
                scope.TenantId,
                scope.SourceId,
                resourceType,
                resourceId,
            })
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            BinaryPrimitives.WriteInt32BigEndian(size, bytes.Length);
            hash.AppendData(size);
            hash.AppendData(bytes);
        }

        Span<byte> version = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(version, revision);
        hash.AppendData(version);

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    internal static string WithManagerDisplay(
        string variant,
        JsonObject selected
    )
    {
        if (selected[ScimIdentitySchemas.EnterpriseUser.Id] is JsonObject enterprise
            && enterprise[ScimAttributeNames.Manager] is JsonObject manager
            && manager[ScimAttributeNames.DisplayName] is JsonValue display)
        {
            return WithManagerDisplay(variant, display.GetValue<string>());
        }

        return variant;
    }

    internal static string ManagerDisplayJsonPrefix(
        string variant
    ) => "[\"manager-display-v1\"," + JsonSerializer.Serialize(variant) + ",";

    internal static string ManagerDisplayJsonSuffix(
        string displayName
    ) => JsonSerializer.Serialize(displayName) + "]";

    internal static string WithManagerDisplay(
        string variant,
        string name
    )
    {
        var prefix = ManagerDisplayJsonPrefix(variant);
        var suffix = ManagerDisplayJsonSuffix(name);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> buffer = stackalloc byte[512];
        AppendAscii(hash, prefix, buffer);
        AppendAscii(hash, suffix, buffer);

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void AppendAscii(
        IncrementalHash hash,
        ReadOnlySpan<char> text,
        Span<byte> buffer
    )
    {
        while (!text.IsEmpty)
        {
            var length = Math.Min(text.Length, buffer.Length);
            var written = Encoding.ASCII.GetBytes(text[..length], buffer);
            hash.AppendData(buffer[..written]);
            text = text[length..];
        }
    }

    /// <summary>
    ///     Combines the lowercase hexadecimal projection discriminator and revision token as a quoted strong entity
    ///     tag.
    /// </summary>
    public static string Tag(
        string variant,
        string token
    )
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(token);

        return string.Concat("\"", variant, ".", token, "\"");
    }
}
