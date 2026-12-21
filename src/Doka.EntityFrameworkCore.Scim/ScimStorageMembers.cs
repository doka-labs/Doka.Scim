namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimStorageMembers
{
    extension(
        Type type
    )
    {
        /// <summary>Returns a storage member that the SCIM row type declares.</summary>
        internal PropertyInfo GetStorageProperty(
            string name
        ) => type.GetProperty(name, ScimStorageMetadataConvention.Members)
            ?? throw new InvalidOperationException($"The storage type {type.Name} declares no member {name}.");
    }
}
