namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A context with only the SCIM model, for search cases.</summary>
internal sealed class ScimSearchContext : DbContext
{
    public ScimSearchContext(
        DbContextOptions<ScimSearchContext> options
    ) : base(options) { }
}
