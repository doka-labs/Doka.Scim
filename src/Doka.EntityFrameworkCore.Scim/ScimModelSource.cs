namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimModelSource : ModelSource
{
    // WHY: The internal EF cache is size limited and stops storing models once about forty table prefixes exist
    // in one process; every context of a further prefix would then rebuild its model. The number of entries here
    // equals the number of configured prefixes, which come from host configuration and never from a request.
    // A Lazy value builds each model once even when several contexts ask for it at the same time.
    private readonly ConcurrentDictionary<object, Lazy<IModel>> _models = new();

    public ScimModelSource(
        ModelSourceDependencies dependencies
    ) : base(
        dependencies with
        {
            ModelCacheKeyFactory = new ScimModelCache(dependencies.ModelCacheKeyFactory),
            ModelCustomizer = new ScimModelCustomizer(dependencies.ModelCustomizer),
        }) { }

    public override IModel GetModel(
        DbContext context,
        ModelCreationDependencies modelCreationDependencies,
        bool designTime
    )
    {
        if (context
            .GetService<IDbContextOptions>()
            .FindExtension<ScimStoreOptions>() is null)
        {
            return base.GetModel(context, modelCreationDependencies, designTime);
        }

        var key = Dependencies.ModelCacheKeyFactory.Create(context, designTime);
        if (!_models.TryGetValue(key, out var entry))
        {
            entry = _models.GetOrAdd(
                key,
                static (_, request) => new Lazy<IModel>(() => request.Source.BuildModel(
                    request.Context,
                    request.Dependencies,
                    request.DesignTime)),
                (Source: this, Context: context, Dependencies: modelCreationDependencies, DesignTime: designTime));
        }

        try
        {
            return entry.Value;
        }
        catch
        {
            // WHY: A Lazy value keeps a failed build and the context it captured; removing the entry lets the next
            // context report its own failure and releases this one.
            _models.TryRemove(new KeyValuePair<object, Lazy<IModel>>(key, entry));

            throw;
        }
    }

    private IModel BuildModel(
        DbContext context,
        ModelCreationDependencies modelCreationDependencies,
        bool designTime
    ) => base.GetModel(context, modelCreationDependencies, designTime);
}
