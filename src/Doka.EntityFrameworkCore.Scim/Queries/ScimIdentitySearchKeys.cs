namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimIdentitySearchKeys
{
    internal static void Apply(
        ScimResourceRecord row,
        ScimProvisioningScope scope
    )
    {
        row.InventoryKey = Inventory(scope);
        row.InventoryDigest = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        row.PrepareMembershipKeys();
        row.IdMatch = Match(row.Id);
        row.IdSort = Sort(row.Id);
        row.IdBucket = Bucket(row.IdSort);
        row.ExternalMatch = Match(row.ExternalId);
        row.ExternalSort = Sort(row.ExternalId);
        row.ExternalBucket = Bucket(row.ExternalSort);
        row.PrepareManagerDisplayJsonSuffix();
        var display = row.DisplayName is null
            ? null
            : ScimStringComparison.GetKey(row.DisplayName, false);

        row.DisplayMatch = Match(display);
        row.DisplaySort = Sort(display);
        row.DisplayBucket = Bucket(row.DisplaySort);
    }

    internal static void Apply(
        ScimUser row
    )
    {
        row.UserNameMatch = Match(row.ComparisonKey);
        row.UserNameSort = Sort(row.ComparisonKey);
        row.UserNameBucket = Bucket(row.UserNameSort);
    }

    internal static string Inventory(
        ScimProvisioningScope scope
    ) => Convert.ToHexString(Encoding.UTF8.GetBytes(scope.TenantId))
        + "X"
        + Convert.ToHexString(Encoding.UTF8.GetBytes(scope.SourceId));

    [return: NotNullIfNotNull(nameof(value))]
    internal static string? Match(
        string? value
    )
    {
        if (value is null)
        {
            return null;
        }

        // WHY: X delimits each scalar so a partial hexadecimal digit sequence cannot match between two characters.
        var text = new StringBuilder();
        foreach (var rune in value.EnumerateRunes())
        {
            text
                .Append('X')
                .Append(rune.Value.ToString("X6", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    [return: NotNullIfNotNull(nameof(value))]
    internal static string? Sort(
        string? value
    ) => value is null
        ? null
        : Convert.ToHexString(ScimStringComparison.GetSortKey(value));

    internal static long Bucket(
        string? sort
    )
    {
        if (string.IsNullOrEmpty(sort))
        {
            return long.MinValue;
        }

        Span<byte> start = stackalloc byte[8];
        start.Clear();
        var prefix = sort.AsSpan(0, Math.Min(16, sort.Length));
        Convert.FromHexString(prefix, start, out _, out _);

        return BinaryPrimitives.ReadInt64BigEndian(start) ^ long.MinValue;
    }
}
