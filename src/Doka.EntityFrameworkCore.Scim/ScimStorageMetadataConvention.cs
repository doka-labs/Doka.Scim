namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimStorageMetadataConvention : IEntityTypeAddedConvention
{
    internal static BindingFlags Members => BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public void ProcessEntityTypeAdded(
        IConventionEntityTypeBuilder entityTypeBuilder,
        IConventionContext<IConventionEntityTypeBuilder> context
    )
    {
        var type = entityTypeBuilder.Metadata.ClrType;
        if (!typeof(IScimStorageMetadata).IsAssignableFrom(type))
        {
            return;
        }

        foreach (var member in type.GetProperties(Members | BindingFlags.DeclaredOnly))
        {
            if (member.GetMethod?.IsAssembly == true
                && member.SetMethod is not null)
            {
                entityTypeBuilder.Property(member, fromDataAnnotation: true);
            }
        }
    }
}
