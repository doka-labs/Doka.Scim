namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The SCIM rules of the database engine, registered by the adapter's <c>UseScim()</c>.</summary>
internal sealed class ScimEngineOptions : IDbContextOptionsExtension
{
    public ScimEngineOptions(
        Type? rowLocks,
        ScimServerCheck? serverCheck
    )
    {
        RowLocks = rowLocks;
        ServerCheck = serverCheck;
    }

    /// <summary>Gets the locking read implementation of the engine, or nothing when its isolation suffices.</summary>
    internal Type? RowLocks { get; }

    /// <summary>Gets the comparison of the connected server with the configuration, or nothing.</summary>
    internal ScimServerCheck? ServerCheck { get; }

    public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);

    public void ApplyServices(
        IServiceCollection services
    )
    {
        if (RowLocks is not null)
        {
            services.AddSingleton(typeof(IScimRowLocks), RowLocks);
        }
    }

    public void Validate(
        IDbContextOptions options
    ) { }

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        public ExtensionInfo(
            ScimEngineOptions extension
        ) : base(extension) { }

        private ScimEngineOptions Options => (ScimEngineOptions)Extension;

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "SCIM engine ";

        public override int GetServiceProviderHashCode() => Options.RowLocks?.GetHashCode() ?? 0;

        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ExtensionInfo engine && engine.Options.RowLocks == Options.RowLocks;

        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        ) => debugInfo["Scim:Engine:RowLocks"] = Options.RowLocks?.FullName ?? "none";
    }
}
