using System.IO;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>A key ring in a directory of the test, which several host instances load as in production.</summary>
internal sealed class ScimTestKeyRing : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("doka-scim-keys-");

    public void Dispose() => _directory.Delete(true);

    /// <summary>Replaces the protection of the test host by the shared key ring.</summary>
    internal void Configure(
        IServiceCollection services
    )
    {
        services.RemoveAll<IDataProtectionProvider>();
        services
            .AddDataProtection()
            .SetApplicationName("doka-scim-tests")
            .PersistKeysToFileSystem(_directory);
    }

    /// <summary>Adds a key that every instance started afterwards protects with.</summary>
    internal async Task RotateAsync()
    {
        var services = new ServiceCollection();
        Configure(services);
        await using var provider = services.BuildServiceProvider();
        var now = DateTimeOffset.UtcNow;
        provider
            .GetRequiredService<IKeyManager>()
            .CreateNewKey(now, now.AddDays(90));
    }
}
