namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimIdentitySearchKeys
{
    /// <summary>The bucket of a missing or empty value, which precedes every other bucket.</summary>
    internal const long EmptyBucket = long.MinValue;

    internal static void Apply(
        ScimResourceRecord row,
        ScimProvisioningScope scope,
        ScimTextOrder order
    )
    {
        row.InventoryKey = Inventory(scope);
        row.InventoryDigest = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        row.PrepareMembershipKeys();
        row.IdMatch = Match(row.Id);
        row.ExternalMatch = Match(row.ExternalId);
        row.ExternalKey = Exact(scope, row.ExternalId);
        row.PrepareTextOrder(order);
        row.PrepareManagerDisplayJsonSuffix();
        var display = row.DisplayName is null
            ? null
            : ScimStringComparison.GetKey(row.DisplayName, false);

        row.DisplayMatch = Match(display);
        row.DisplayKey = Exact(scope, display);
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

    /// <summary>
    ///     Builds the fixed-length key that finds a value inside one inventory. The caller still compares the match
    ///     key.
    /// </summary>
    [return: NotNullIfNotNull(nameof(value))]
    internal static string? Exact(
        ScimProvisioningScope scope,
        string? value
    ) => value is null
        ? null
        : ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, value);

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

    /// <summary>Builds the order key of a value whose declared case rule decides whether the order applies.</summary>
    [return: NotNullIfNotNull(nameof(value))]
    internal static string? Sort(
        string? value,
        bool caseExact,
        ScimTextOrder order
    ) => value is null
        ? null
        : Convert.ToHexString(
            ScimStringComparison.GetSortKey(
                value,
                caseExact
                    ? order
                    : ScimTextOrder.UnicodeCollation));

    /// <summary>Builds the order key of a case-exact value from its scalar match key.</summary>
    [return: NotNullIfNotNull(nameof(match))]
    internal static string? SortMatched(
        string? match,
        ScimTextOrder order
    )
    {
        if (match is null)
        {
            return null;
        }

        const int width = 7;
        var text = new StringBuilder(match.Length / width);
        for (var start = 0; start < match.Length; start += width)
        {
            var scalar = int.Parse(
                match.AsSpan(start + 1, width - 1),
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture);

            text.Append(new Rune(scalar).ToString());
        }

        return Sort(text.ToString(), true, order);
    }

    internal static long Bucket(
        string? sort
    )
    {
        if (string.IsNullOrEmpty(sort))
        {
            return EmptyBucket;
        }

        Span<byte> start = stackalloc byte[8];
        start.Clear();
        var prefix = sort.AsSpan(0, Math.Min(16, sort.Length));
        Convert.FromHexString(prefix, start, out _, out _);

        return BinaryPrimitives.ReadInt64BigEndian(start) ^ long.MinValue;
    }
}
