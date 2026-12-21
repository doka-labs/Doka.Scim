namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimFinalModelConvention : IConventionSetPlugin, IModelFinalizingConvention
{
    private readonly ScimModelBinding _binding;
    private readonly IDbContextOptions _options;

    public ScimFinalModelConvention(
        ScimModelBinding binding,
        IDbContextOptions options
    )
    {
        _binding = binding;
        _options = options;
    }

    public ConventionSet ModifyConventions(
        ConventionSet conventions
    )
    {
        conventions.EntityTypeAddedConventions.Add(new ScimStorageMetadataConvention());
        conventions.ModelFinalizingConventions.Add(this);

        return conventions;
    }

    public void ProcessModelFinalizing(
        IConventionModelBuilder modelBuilder,
        IConventionContext<IConventionModelBuilder> context
    )
    {
        var model = modelBuilder.Metadata;
        if (model.FindEntityType(typeof(ScimIdentityReservation)) is null)
        {
            return;
        }

        var provider = _options
            .Extensions
            .Single(extension => extension.Info.IsDatabaseProvider)
            .GetType()
            .Assembly
            .GetName()
            .Name;

        if (provider == "Doka.EntityFrameworkCore.MySql")
        {
            ScimIdOrderPrefix.BindFinalColumn(model);
        }

        ScimAccessPathIndexes.Configure(model, provider);
        ScimPhysicalIdentifiers.Apply(model, provider);

        _binding.Validate(model);
    }
}
