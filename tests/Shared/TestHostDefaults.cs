using System.Runtime.CompilerServices;

namespace Doka.Scim.Tests.Shared;

/// <summary>Process-wide defaults for the hosts the tests start.</summary>
internal static class TestHostDefaults
{
    // WHY: Every host builder otherwise watches its configuration files for changes. Creating that watcher
    // costs about a second per host on macOS, no test changes a configuration file, and thousands of tests
    // start their own host.
    [ModuleInitializer]
    internal static void DisableConfigurationReload() => Environment.SetEnvironmentVariable(
        "DOTNET_hostBuilder__reloadConfigOnChange",
        "false");
}
