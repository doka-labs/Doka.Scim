namespace Doka.Scim.Protocol.Resources;

/// <summary>Canonicalizes phone number values to the RFC 3966 form where that form is unambiguous.</summary>
internal static class ScimPhoneNumber
{
    internal static bool IsPhoneNumbers(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field
    ) => schema.Id == ScimIdentitySchemas.User.Id
        && schema.TryGetAttribute(ScimAttributeNames.PhoneNumbers, out var phones)
        && phones == field;

    // WHY: RFC 7643 section 4.1.2 asks the provider to canonicalize the phone number value to the RFC 3966 format
    // when appropriate, as in 'tel:+1-201-555-0123'. Only a global number has one canonical form without knowing
    // the country: RFC 3966 sections 3 and 4 make the digits after "+" the number and the visual separators
    // insignificant. A local number needs a phone context the provider would have to guess, so it stays as sent.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2
    // https://www.rfc-editor.org/rfc/rfc3966#section-3
    // https://www.rfc-editor.org/rfc/rfc3966#section-4
    internal static void Canonicalize(
        JsonObject element
    )
    {
        if (element[ScimAttributeNames.Value] is JsonValue value
            && value.TryGetValue<string>(out var text)
            && Canonical(text) is { } canonical)
        {
            element[ScimAttributeNames.Value] = canonical;
        }
    }

    /// <summary>Returns the tel URI of a global number, or null when the value has no unambiguous form.</summary>
    private static string? Canonical(
        string text
    )
    {
        var number = text.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
            ? text[4..]
            : text;

        var split = number.IndexOf(';', StringComparison.Ordinal);
        var parameters = split < 0
            ? string.Empty
            : number[split..];

        var global = split < 0
            ? number
            : number[..split];

        if (global.Length < 2
            || global[0] != '+'
            || !global[1..]
                .All(IsPhoneCharacter)
            || !global.Any(char.IsAsciiDigit)
            || parameters.Any(char.IsWhiteSpace))
        {
            return null;
        }

        return "tel:+" + string.Concat(global.Where(char.IsAsciiDigit)) + parameters;
    }

    private static bool IsPhoneCharacter(
        char character
    ) => char.IsAsciiDigit(character) || character is '-' or '.' or '(' or ')' or ' ';
}
