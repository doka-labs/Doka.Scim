namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimModelCache : IModelCacheKeyFactory
{
    private readonly IModelCacheKeyFactory _inner;

    public ScimModelCache(
        IModelCacheKeyFactory inner
    )
    {
        _inner = inner;
    }

    public object Create(
        DbContext context,
        bool designTime
    )
    {
        var binding = context
            .GetService<IDbContextOptions>()
            .FindExtension<ScimStoreOptions>()
            ?.Binding;

        return (_inner.Create(context, designTime), binding?.Prefix, designTime);
    }

    internal static void Configure(
        IServiceCollection services
    )
    {
        var source =
            services.LastOrDefault(entry => !entry.IsKeyedService && entry.ServiceType == typeof(IModelSource));

        if (source is not null
            && source.ImplementationType != typeof(ModelSource)
            && source.ImplementationType != typeof(ScimModelSource))
        {
            throw new InvalidOperationException("The SCIM model source cannot replace a custom host model source.");
        }

        services.Replace(ServiceDescriptor.Singleton<IModelSource, ScimModelSource>());
        var initializer = services.LastOrDefault(entry
            => !entry.IsKeyedService && entry.ServiceType == typeof(IModelRuntimeInitializer));

        if (initializer is not null)
        {
            services.Remove(initializer);
        }

        services.AddSingleton<IModelRuntimeInitializer>(provider
            => new ScimModelInitializer(CreateInitializer(provider, initializer)));

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IInterceptor, ScimModelVerification>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IInterceptorAggregator, ScimModelVerificationAggregator>());
    }

    private static IModelRuntimeInitializer CreateInitializer(
        IServiceProvider provider,
        ServiceDescriptor? descriptor
    )
    {
        if (descriptor?.ImplementationInstance is IModelRuntimeInitializer instance)
        {
            return instance;
        }

        if (descriptor?.ImplementationFactory is { } factory)
        {
            return (IModelRuntimeInitializer)factory(provider);
        }

        var type = descriptor?.ImplementationType ?? typeof(RelationalModelRuntimeInitializer);

        return (IModelRuntimeInitializer)ActivatorUtilities.CreateInstance(provider, type);
    }
}
