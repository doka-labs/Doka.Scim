namespace Doka.Scim;

/// <summary>Reads JSON string elements whose kind the caller has already established.</summary>
internal static class ScimJsonElementExtensions
{
    /// <summary>Extends a JSON element known to be a string.</summary>
    /// <param name="value">The element to read.</param>
    extension(
        JsonElement value
    )
    {
        /// <summary>Returns the string value; a JSON null breaks the caller's contract like a wrong kind.</summary>
        internal string GetRequiredString() => value.GetString()
            ?? throw new InvalidOperationException("The JSON element is null where the caller established a string.");
    }
}
