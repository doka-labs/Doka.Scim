namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimMySqlCharacterSet
{
    // WHY: This package does not reference the MySQL provider. The name is the table character set annotation of
    // Doka.EntityFrameworkCore.MySql, which its HasCharSet and SetMySqlCharSet members write.
    private const string Annotation = "Doka:MySql:CharSet";

    // WHY: The binary comparisons of the store name utf8mb4_bin, which is valid for utf8mb4 columns only, and
    // identity text is not limited to one legacy character set. A table without a declared character set takes
    // the default of its database, which the store does not control.
    private const string Name = "utf8mb4";

    internal static void Apply(
        IConventionModel model
    )
    {
        foreach (var entity in model.GetEntityTypes())
        {
            if (entity.ClrType.Assembly == typeof(ScimModelBinding).Assembly
                && entity.GetTableName() is not null)
            {
                Apply((IMutableEntityType)entity);
            }
        }
    }

    internal static void Apply(
        IMutableEntityType entity
    ) => entity.SetAnnotation(Annotation, Name);
}
