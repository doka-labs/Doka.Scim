namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimStoreOptions : IDbContextOptionsExtension
{
    public ScimStoreOptions(
        string prefix
    )
    {
        Binding = new ScimModelBinding(prefix);
    }

    internal ScimModelBinding Binding { get; }

    public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);

    public void ApplyServices(
        IServiceCollection services
    ) => ScimStoreExtensions.AddInternalServices(services);

    public void Validate(
        IDbContextOptions options
    )
    {
        var core = options.FindExtension<CoreOptionsExtension>();
        var replacements = core?.ReplacedServices;
        if (replacements is not null
            && (replacements.ContainsKey((typeof(IModelRuntimeInitializer), null))
                || replacements.ContainsKey((typeof(IModelSource), null))
                || replacements.ContainsKey((typeof(IModelSource), typeof(ScimModelSource)))))
        {
            throw new InvalidOperationException(
                "The EF replacement removes the required SCIM model binding or verification service.");
        }

        var engine = options.FindExtension<ScimEngineOptions>()
            ?? throw new InvalidOperationException(
                "Call UseScim() inside the callback of the database provider, for example "
                + "UseMySql(connectionString, serverVersion, mysql => mysql.UseScim()).");

        if (core?.InternalServiceProvider is { } provider)
        {
            if (engine.Services is { AreRequired: true } required
                && provider.GetService<ScimEngineServices>() != required)
            {
                throw new InvalidOperationException(
                    "Register the SCIM services with AddScimStoreServicesFromOptions on the internal EF service "
                    + "provider.");
            }

            if (provider.GetService<IModelSource>() is not ScimModelSource
                || provider.GetService<IModelRuntimeInitializer>() is not ScimModelInitializer)
            {
                throw new InvalidOperationException(
                    "The internal EF provider is missing the required SCIM model binding or verification service.");
            }

            var bindings = provider
                .GetServices<ScimFixedServicePrefix>()
                .ToArray();

            if (bindings.Length != 1
                || bindings[0].Prefix != Binding.Prefix)
            {
                throw new InvalidOperationException(
                    "Register AddScimStoreServices with the matching fixed prefix on "
                    + "the internal EF service provider.");
            }
        }

        if (core?.MemoryCache is not null
            && core.Model is null)
        {
            throw new InvalidOperationException(
                "A shared external EF model cache requires an explicitly supplied SCIM model for this prefix.");
        }

        if (core?.Model is { } model)
        {
            Binding.Validate(model);
        }
    }

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        public ExtensionInfo(
            ScimStoreOptions options
        ) : base(options) { }

        public override bool IsDatabaseProvider => false;
        public override string LogFragment => "using ScimStore ";
        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ExtensionInfo;

        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        ) => debugInfo["Doka.Scim:StoreServices"] = "1";
    }
}
