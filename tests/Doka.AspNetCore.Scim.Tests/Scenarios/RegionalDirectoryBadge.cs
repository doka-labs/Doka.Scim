namespace Doka.AspNetCore.Scim.Tests.Scenarios;

internal sealed class RegionalDirectoryBadge
{
    private readonly ScimRegionalPeer _directory;
    private readonly TimeSpan _maximumAge;
    private readonly string _resource;

    private bool _requiresRefresh;
    private DateTimeOffset _validUntil;

    public RegionalDirectoryBadge(
        ScimRegionalPeer directory,
        string resource,
        TimeSpan maximumAge
    )
    {
        _directory = directory;
        _resource = resource;
        _maximumAge = maximumAge;
    }

    internal string? StoredDisplayName { get; private set; }

    internal void Invalidate() => _requiresRefresh = true;

    internal async Task<string?> ReadAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (!_requiresRefresh
            && now < _validUntil)
        {
            return StoredDisplayName;
        }

        using var refreshed = await _directory.GetAsync("region-a", _resource, cancellationToken);
        if (refreshed.StatusCode != HttpStatusCode.OK)
        {
            return null;
        }

        using var current = JsonDocument.Parse(await refreshed.Content.ReadAsByteArrayAsync(cancellationToken));

        StoredDisplayName = current
            .RootElement
            .GetProperty("displayName")
            .GetString();

        _validUntil = now + _maximumAge;
        _requiresRefresh = false;

        return StoredDisplayName;
    }
}
