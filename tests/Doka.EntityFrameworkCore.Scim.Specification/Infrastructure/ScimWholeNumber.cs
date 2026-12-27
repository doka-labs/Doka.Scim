using System.Text.RegularExpressions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Looks for a secret number in a text that also carries timestamps, ids and digests.</summary>
/// <remarks>
/// A few digits also occur by chance within the fraction of a second or a hexadecimal value. A disclosed number stands
/// on its own, so only digits that no letter, digit or base64 character continues count.
/// </remarks>
internal static class ScimWholeNumber
{
    /// <summary>Fails when the text holds the number as a value of its own.</summary>
    /// <param name="digits">The digits of the number.</param>
    /// <param name="text">The text, which may hold JSON inside a JSON string.</param>
    internal static void AssertAbsent(
        string digits,
        string text
    ) => Assert.DoesNotMatch(
        @"(?:(?<=\\(?:u0022|[nrt]))|(?<![0-9A-Za-z+/._-]))" + Regex.Escape(digits) + "(?![0-9A-Za-z+/=_-])",
        text);
}
