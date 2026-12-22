namespace Doka.Scim.ReferenceHost;

/// <summary>
///     The Bulk and page limits of the reference host, read from <c>Scim:Limits</c>. The same values are published in
///     the service provider configuration and enforced, so a client never sees a limit the host does not apply.
/// </summary>
internal sealed record ReferenceLimits(
    int BulkMaxOperations,
    int BulkMaxPayloadBytes,
    int DefaultPageSize,
    int MaxPageSize
)
{
    /// <summary>
    ///     Reads <c>BulkMaxOperations</c>, <c>BulkMaxPayloadBytes</c>, <c>DefaultPageSize</c> and <c>MaxPageSize</c>;
    ///     an omitted value keeps the provider default.
    /// </summary>
    internal static ReferenceLimits Read(
        IConfiguration configuration
    )
    {
        var section = configuration.GetSection("Scim:Limits");
        var limits = new ReferenceLimits(
            Positive(section, nameof(BulkMaxOperations), 1000),
            Positive(section, nameof(BulkMaxPayloadBytes), 10 * 1024 * 1024),
            Positive(section, nameof(DefaultPageSize), 100),
            Positive(section, nameof(MaxPageSize), 1000));

        if (limits.DefaultPageSize > limits.MaxPageSize)
        {
            throw new InvalidOperationException("Scim:Limits:DefaultPageSize must not exceed MaxPageSize.");
        }

        return limits;
    }

    private static int Positive(
        IConfigurationSection section,
        string key,
        int fallback
    )
    {
        if (section[key] is not { } text)
        {
            return fallback;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : throw new InvalidOperationException(section.Path + ":" + key + " must be a positive whole number.");
    }
}
