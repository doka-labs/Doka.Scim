namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimScopedKey
{
    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    internal static string ForCollection(
        ScimResourceTypeDefinition type
    ) => Compute(type.Name, type.Endpoint, type.BaseSchema.Id);

    internal static string ForCatalog(
        ImmutableArray<ScimResourceTypeDefinition> types
    )
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> encoded = stackalloc byte[64];
        foreach (var type in types.OrderBy(type => type.Name, StringComparer.Ordinal))
        {
            // WHY: Existing EF source bindings hash the ordered uppercase hexadecimal collection keys as ASCII.
            Encoding.ASCII.GetBytes(ForCollection(type), encoded);
            hash.AppendData(encoded);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static string Compute(
        string first,
        string second,
        string third
    )
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, first);
        Append(hash, second);
        Append(hash, third);

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Append(
        IncrementalHash hash,
        string value
    )
    {
        var bytes = s_strictUtf8.GetBytes(value);
        Span<byte> length = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }
}
