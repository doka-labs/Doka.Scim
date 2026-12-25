using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;

namespace Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;

/// <summary>A key ring in a directory that several hosts share and that outlives each of them.</summary>
internal sealed class ScimPersistentKeyRing : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("scim-shared-ring-");
    private readonly List<ServiceProvider> _hosts = [];

    public void Dispose()
    {
        foreach (var host in _hosts)
        {
            host.Dispose();
        }

        _directory.Delete(recursive: true);
    }

    /// <summary>Opens the ring as another instance or a restarted host does.</summary>
    internal IDataProtectionProvider Open() => Start()
        .GetRequiredService<IDataProtectionProvider>();

    /// <summary>Adds a key that new hosts use from now on; the earlier keys stay readable.</summary>
    internal void Rotate()
    {
        // WHY: Data Protection judges the validity of keys against the system clock.
        var now = DateTimeOffset.UtcNow;
        Start()
            .GetRequiredService<IKeyManager>()
            .CreateNewKey(now, now.AddDays(90));
    }

    internal void RevokeAll() => Start()
        .GetRequiredService<IKeyManager>()
        .RevokeAllKeys(DateTimeOffset.UtcNow, "The test retires the ring.");

    private ServiceProvider Start()
    {
        var services = new ServiceCollection();
        services
            .AddDataProtection()
            .SetApplicationName("scim-shared-ring")
            .PersistKeysToFileSystem(_directory);

        var host = services.BuildServiceProvider();
        _hosts.Add(host);

        return host;
    }
}
