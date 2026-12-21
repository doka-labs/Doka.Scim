using Microsoft.EntityFrameworkCore.Metadata;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Services of a provider registered once, optionally followed by the SCIM store, before the provider registers its
/// services a second time; needs no server, so each adapter project runs it with its provider.
/// </summary>
internal sealed class ScimRepeatedProviderRegistration
{
    /// <summary>The table prefix the SCIM store registers.</summary>
    internal const string Prefix = "Combined_";

    private readonly DbContextOptionsBuilder _options = new();
    private readonly IDbContextOptionsExtension _provider;
    private readonly ServiceCollection _services = new();

    internal ScimRepeatedProviderRegistration(
        Action<DbContextOptionsBuilder> useProvider,
        bool withScim
    )
    {
        useProvider(_options);
        _provider = _options.Options.Extensions.Single(extension => extension.Info.IsDatabaseProvider);
        _services.AddConfiguredProvider(_options.Options);
        if (withScim)
        {
            _services.AddScimStoreServices(Prefix);
            _options.UseScimStore(Prefix);
        }
    }

    /// <summary>Registers the provider services again and opens a context on the resulting service provider.</summary>
    internal RegisteredModels RegisterAgain()
    {
        _provider.ApplyServices(_services);
        var root = _services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _options.UseInternalServiceProvider(root);

        return new RegisteredModels(root, new DbContext(_options.Options));
    }

    /// <summary>The runtime and design-time models of a context opened after the repeated registration.</summary>
    internal sealed class RegisteredModels : IDisposable
    {
        private readonly DbContext _db;
        private readonly ServiceProvider _root;

        internal RegisteredModels(
            ServiceProvider root,
            DbContext db
        )
        {
            _root = root;
            _db = db;
        }

        internal string? RuntimeUserTable => _db
            .Model
            .FindEntityType(typeof(ScimUser))
            ?.GetTableName();

        internal string? DesignTimeUserTable => _db
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(ScimUser))
            ?.GetTableName();

        public void Dispose()
        {
            _db.Dispose();
            _root.Dispose();
        }
    }
}
