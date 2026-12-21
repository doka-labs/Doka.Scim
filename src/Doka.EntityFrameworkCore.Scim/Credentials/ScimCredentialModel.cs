namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimCredentialModel
{
    internal static void Configure(
        IConventionEntityTypeBuilder user
    )
    {
        var property = user.ComplexProperty(
                typeof(ScimUser).GetStorageProperty(nameof(ScimUser.PasswordVerifier)),
                typeof(ScimPasswordVerifier),
                fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The SCIM password verifier cannot be registered.");

        property.IsRequired(false, fromDataAnnotation: true);
        var complex = property.Metadata.ComplexType.Builder;
        foreach (var member in typeof(ScimPasswordVerifier).GetProperties())
        {
            var field = complex.RequiredProperty(member, fromDataAnnotation: true);
            field.IsRequired(
                member.Name is not (nameof(ScimPasswordVerifier.PepperReference)
                    or nameof(ScimPasswordVerifier.PepperContext)),
                fromDataAnnotation: true);
        }
    }

    internal static void Validate(
        IReadOnlyModel model
    )
    {
        if (model
                .FindEntityType(typeof(ScimUser))
                ?.FindComplexProperty(nameof(ScimUser.PasswordVerifier)) is not { IsNullable: true } property
            || property.ComplexType.ClrType != typeof(ScimPasswordVerifier)
            || property.ComplexType.FindProperty(nameof(ScimPasswordVerifier.Tag))
                ?.IsNullable
            != false)
        {
            throw new InvalidOperationException("The SCIM password verifier mapping is incomplete.");
        }
    }
}
