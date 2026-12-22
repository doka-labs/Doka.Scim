namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The configured order of case-exact strings in the SCIM store of a context.</summary>
internal sealed class ScimTextOrderOptions : IDbContextOptionsExtension
{
    public ScimTextOrderOptions(
        ScimTextOrder order
    )
    {
        Order = order;
    }

    internal ScimTextOrder Order { get; }

    public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);

    /// <summary>Gets the order the context is configured for; code point order when the host names none.</summary>
    internal static ScimTextOrder Of(
        DbContext context
    ) => context
            .GetService<IDbContextOptions>()
            .FindExtension<ScimTextOrderOptions>()
            ?.Order
        ?? ScimTextOrder.CodePoint;

    public void ApplyServices(
        IServiceCollection services
    ) { }

    public void Validate(
        IDbContextOptions options
    ) { }

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        public ExtensionInfo(
            ScimTextOrderOptions extension
        ) : base(extension) { }

        private ScimTextOrderOptions Options => (ScimTextOrderOptions)Extension;

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => $"SCIM text order {Options.Order} ";

        // WHY: The order is read from the options of each context, so contexts of either order share their services.
        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ExtensionInfo;

        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        ) => debugInfo["Doka.Scim:TextOrder"] = Options.Order.ToString();
    }
}
