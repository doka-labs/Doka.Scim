using System.IO;

namespace Doka.Scim.ReferenceHost;

// WHY: The Entity Framework tools create the factory at design time.
[UsedImplicitly]
internal sealed class DesignTimeContext : IDesignTimeDbContextFactory<ReferenceContext>
{
    public ReferenceContext CreateDbContext(
        string[] args
    )
    {
        var builder = new DbContextOptionsBuilder<ReferenceContext>();
        using var configuration = new ConfigurationManager();
        configuration.SetBasePath(Directory.GetCurrentDirectory());
        configuration.AddJsonFile("appsettings.json", optional: true);
        var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";

        configuration.AddJsonFile($"appsettings.{environment}.json", optional: true);
        configuration.AddEnvironmentVariables();
        configuration.AddCommandLine(args);
        ReferenceContext.Configure(builder, configuration, "Server=localhost;Database=scim_design");

        return new ReferenceContext(builder.Options);
    }
}
