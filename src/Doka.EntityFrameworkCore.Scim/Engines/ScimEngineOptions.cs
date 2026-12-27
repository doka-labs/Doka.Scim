namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The SCIM rules of the database engine, registered by the adapter's <c>UseScim()</c>.</summary>
internal sealed class ScimEngineOptions : IDbContextOptionsExtension
{
    /// <summary>Gets the locking read implementation of the engine, or nothing when its isolation suffices.</summary>
    internal Type? RowLocks { get; init; }

    /// <summary>
    ///     Gets the <see cref="IInterceptor" /> that prepares the connections of the engine, or nothing.
    /// </summary>
    internal Type? Interceptor { get; init; }

    /// <summary>Gets the comparison of the connected server with the configuration, or nothing.</summary>
    internal ScimServerCheck? ServerCheck { get; init; }

    /// <summary>
    ///     Gets the SQL Server compatibility level the host passed to the adapter, or nothing when only the native
    ///     provider options decide it.
    /// </summary>
    internal int? SqlServerLevel { get; init; }

    /// <summary>Gets the internal EF services of the engine.</summary>
    internal ScimEngineServices Services => new(RowLocks, Interceptor);

    public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);

    public void ApplyServices(
        IServiceCollection services
    )
    {
        if (RowLocks is not null)
        {
            services.AddSingleton(typeof(IScimRowLocks), RowLocks);
        }

        if (Interceptor is not null)
        {
            services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IInterceptor), Interceptor));
        }

        services.AddSingleton(Services);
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

        public override int GetServiceProviderHashCode() => HashCode.Combine(Options.RowLocks, Options.Interceptor);

        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ExtensionInfo engine
            && engine.Options.RowLocks == Options.RowLocks
            && engine.Options.Interceptor == Options.Interceptor;

        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        )
        {
            debugInfo["Scim:Engine:RowLocks"] = Options.RowLocks?.FullName ?? "none";
            debugInfo["Scim:Engine:Interceptor"] = Options.Interceptor?.FullName ?? "none";
        }
    }
}
