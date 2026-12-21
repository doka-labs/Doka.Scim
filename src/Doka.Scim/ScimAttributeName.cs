namespace Doka.Scim;

/// <summary>Validates decoded local SCIM attribute names.</summary>
[PublicAPI]
public static class ScimAttributeName
{
    /// <summary>Checks the ordinary attribute name grammar in RFC 7643 section 2.1.</summary>
    /// <param name="name">The decoded local name within its schema.</param>
    /// <returns>True when the name starts with an ASCII letter and contains only allowed characters.</returns>
    public static bool IsValid(
        string? name
    )
    {
        if (string.IsNullOrEmpty(name)
            || !char.IsAsciiLetter(name[0]))
        {
            return false;
        }

        for (var index = 1; index < name.Length; index++)
        {
            var character = name[index];
            if (!char.IsAsciiLetterOrDigit(character)
                && character is not ('$' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
