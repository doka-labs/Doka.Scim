namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimSubjectRegistrationSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimSubjectRegistrationValues
{
    internal static class SubjectRegistrations
    {
        /// <summary>Gets the inventory of the waves, another source and another tenant.</summary>
        internal static ScimProvisioningScope[] Owners { get; } =
        [
            new("tenant", "source", "reader"),
            new("tenant", "other", "reader"),
            new("other", "source", "reader"),
        ];
    }
}
