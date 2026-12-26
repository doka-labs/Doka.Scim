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

    // WHY: A host builder takes its environment from the machine, and Rider runs tests as Development. There
    // ASP.NET Core validates every registration and answers with its own error pages, which breaks tests that
    // register only part of the services or expect the bare server response. A test that needs another
    // environment names it in the options of its builder, which take precedence.
    [ModuleInitializer]
    internal static void UseTestingEnvironment()
    {
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Testing");
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");
    }
}
