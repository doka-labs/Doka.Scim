namespace Doka.Scim.Protocol.Resources;

internal static partial class ScimIdentityLocale
{
    private static readonly Lazy<FrozenDictionary<string, FrozenSet<string>>> s_registry = new(LoadRegistry);
    private static readonly char[] s_whitespace = [' ', '\t'];

    internal static string Validate(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field,
        string text
    )
    {
        if (schema.Id != ScimIdentitySchemas.User.Id)
        {
            return text;
        }

        switch (field.Name)
        {
            case ScimAttributeNames.PreferredLanguage when !IsLanguageList(text):
            case ScimAttributeNames.Locale when !IsLanguageTag(text.Replace('_', '-')):
                throw ScimJsonInput.Invalid();
            case ScimAttributeNames.Timezone:
                if (text.All(char.IsAscii)
                    && s_registry
                        .Value[ScimAttributeNames.Timezone]
                        .TryGetValue(text, out var zone))
                {
                    return zone;
                }

                return IsTimeZoneName(text)
                    ? text
                    : throw ScimJsonInput.Invalid();
            case ScimAttributeNames.Country when schema.TryGetAttribute(ScimAttributeNames.Addresses, out var addresses)
                && addresses.TryGetSubAttribute(ScimAttributeNames.Country, out var country)
                && country == field:
                if (text.Length != 2
                    || !char.IsAsciiLetter(text[0])
                    || !char.IsAsciiLetter(text[1]))
                {
                    throw ScimJsonInput.Invalid();
                }

                return text.ToUpperInvariant();
            default:
                return text;
        }
    }

    // WHY: RFC 7643 section 4.1.2 asks the provider to canonicalize email values according to RFC 5321, whose
    // domain part is case-insensitive while the local part is not. Only an ASCII domain has one defined lowercase
    // form here; everything else stays as submitted.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2
    // https://www.rfc-editor.org/rfc/rfc5321.html#section-2.4
    internal static bool IsEmailValue(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field
    ) => schema.Id == ScimIdentitySchemas.User.Id
        && schema.TryGetAttribute(ScimAttributeNames.Emails, out var emails)
        && emails.TryGetSubAttribute(ScimAttributeNames.Value, out var address)
        && address == field;

    // WHY: RFC 7643 section 4.1.2 asks the provider to remove all whitespace from an instant messaging address and
    // convert it to lowercase, since no other canonicalization rule exists for all services.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2
    internal static bool IsInstantMessagingValue(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field
    ) => schema.Id == ScimIdentitySchemas.User.Id
        && schema.TryGetAttribute(ScimAttributeNames.Ims, out var ims)
        && ims.TryGetSubAttribute(ScimAttributeNames.Value, out var address)
        && address == field;

    internal static string CanonicalInstantMessaging(
        string text
    ) => string
        .Concat(text.Where(character => !char.IsWhiteSpace(character)))
        .ToLowerInvariant();

    internal static bool IsPhoneNumbers(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field
    ) => schema.Id == ScimIdentitySchemas.User.Id
        && schema.TryGetAttribute(ScimAttributeNames.PhoneNumbers, out var phones)
        && phones == field;

    // WHY: RFC 7643 section 4.1.2 asks the provider to canonicalize phone numbers to the RFC 3966 format when
    // appropriate and lets "display" return that canonical form, so the value stays as sent. Only a global number
    // has one canonical form: RFC 3966 section 4 compares the digits after removing the visual separators.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2
    // https://www.rfc-editor.org/rfc/rfc3966#section-4
    internal static void AddCanonicalPhoneDisplay(
        JsonObject element
    )
    {
        if (element.ContainsKey(ScimAttributeNames.Display)
            || element[ScimAttributeNames.Value] is not JsonValue value
            || !value.TryGetValue<string>(out var text))
        {
            return;
        }

        var number = text.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
            ? text[4..]
            : text;

        if (number.Length < 2
            || number[0] != '+'
            || !number[1..]
                .All(IsPhoneCharacter)
            || !number.Any(char.IsAsciiDigit))
        {
            return;
        }

        element[ScimAttributeNames.Display] = "tel:+" + string.Concat(number.Where(char.IsAsciiDigit));
    }

    private static bool IsPhoneCharacter(
        char character
    ) => char.IsAsciiDigit(character) || character is '-' or '.' or '(' or ')' or ' ';

    internal static string CanonicalEmail(
        string text
    )
    {
        var at = text.LastIndexOf('@');
        if (at < 0
            || at == text.Length - 1
            || !Ascii.IsValid(text.AsSpan(at + 1)))
        {
            return text;
        }

        return string.Concat(
            text.AsSpan(0, at + 1),
            text[(at + 1)..]
                .ToLowerInvariant());
    }

    private static bool IsLanguageList(
        ReadOnlySpan<char> text
    )
    {
        var found = false;
        foreach (var range in text.Split(','))
        {
            var entry = text[range]
                .Trim(s_whitespace);

            if (entry.IsEmpty)
            {
                continue;
            }

            found = true;
            var separator = entry.IndexOf(';');
            if (separator >= 0)
            {
                if (!IsWeight(
                    entry[(separator + 1)..]
                        .TrimStart(s_whitespace)))
                {
                    return false;
                }

                entry = entry[..separator]
                    .TrimEnd(s_whitespace);
            }

            if (entry is "*")
            {
                continue;
            }

            var first = true;
            foreach (var part in entry.Split('-'))
            {
                var token = entry[part];
                if (token.Length is < 1 or > 8)
                {
                    return false;
                }

                foreach (var ch in token)
                {
                    if (!(first
                        ? char.IsAsciiLetter(ch)
                        : char.IsAsciiLetterOrDigit(ch)))
                    {
                        return false;
                    }
                }

                first = false;
            }
        }

        return found;
    }

    private static bool IsWeight(
        ReadOnlySpan<char> token
    )
    {
        if (token.Length is < 3 or > 7
            || token[0] is not ('q' or 'Q')
            || token[1] != '='
            || token[2] is not ('0' or '1'))
        {
            return false;
        }

        if (token.Length == 3)
        {
            return true;
        }

        if (token[3] != '.')
        {
            return false;
        }

        foreach (var ch in token[4..])
        {
            if (!char.IsAsciiDigit(ch)
                || (token[2] == '1' && ch != '0'))
            {
                return false;
            }
        }

        return true;
    }

    // WHY: Names newer than the embedded registry must stay usable, so an unregistered name is only held to the
    // naming rules of the time zone database: components separated by "/", each of 1 to 14 ASCII letters, ".",
    // "-" or "_", not starting with "-" and not "." or ".."; no digits; never "Etc/Unknown". Registered legacy
    // names that predate these rules are matched through the registry before this check.
    // https://data.iana.org/time-zones/theory.html#naming
    private static bool IsTimeZoneName(
        ReadOnlySpan<char> name
    )
    {
        if (name.Equals("Etc/Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var range in name.Split('/'))
        {
            var component = name[range];
            if (component.Length is < 1 or > 14
                || component[0] == '-'
                || component is "." or "..")
            {
                return false;
            }

            foreach (var ch in component)
            {
                if (!char.IsAsciiLetter(ch)
                    && ch is not ('.' or '-' or '_'))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // WHY: A language tag is held to the syntax of RFC 5646 section 2.1 and to its rules against repeated
    // variants and singletons. Its subtags need not be registered, because the registry keeps growing after a
    // release. The grandfathered tags are a closed list of that syntax.
    internal static bool IsLanguageTag(
        string tag
    )
    {
        if (!tag.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-')
            || tag.Length == 0
            || tag[0] == '-'
            || tag[^1] == '-'
            || tag.Contains("--", StringComparison.Ordinal))
        {
            return false;
        }

        if (s_registry
            .Value["grandfathered"]
            .Contains(tag))
        {
            return true;
        }

        var tokens = new TagReader(tag);
        var language = tokens.Take();
        if (language.Equals("x", StringComparison.OrdinalIgnoreCase))
        {
            return tokens.PrivateTail();
        }

        if (language.Length is < 2 or > 8
            || !language.All(char.IsAsciiLetter))
        {
            return false;
        }

        return TakeLanguageSubtags(ref tokens, language) && TakeVariantsAndExtensions(ref tokens);
    }

    /// <summary>Consumes the optional extended language, script and region subtags.</summary>
    private static bool TakeLanguageSubtags(
        ref TagReader tokens,
        string language
    )
    {
        for (var index = 0;
            language.Length <= 3 && index < 3 && tokens.Current.Length == 3 && char.IsAsciiLetter(tokens.Current[0]);
            index++)
        {
            if (!tokens
                .Take()
                .All(char.IsAsciiLetter))
            {
                return false;
            }
        }

        if (tokens.Current.Length == 4
            && char.IsAsciiLetter(tokens.Current[0]))
        {
            if (!tokens
                .Take()
                .All(char.IsAsciiLetter))
            {
                return false;
            }
        }

        if (tokens.Current.Length == 2
            || (tokens.Current.Length == 3 && char.IsAsciiDigit(tokens.Current[0])))
        {
            var region = tokens.Take();
            if (!(region.Length == 2
                ? region.All(char.IsAsciiLetter)
                : region.All(char.IsAsciiDigit)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Consumes the variant, extension and private-use subtags, rejecting repeated ones.</summary>
    private static bool TakeVariantsAndExtensions(
        ref TagReader tokens
    )
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (tokens.Current.Length >= 4)
        {
            var variant = tokens.Take();
            if (variant.Length > 8
                || (variant.Length == 4 && !char.IsAsciiDigit(variant[0]))
                || !seen.Add(variant))
            {
                return false;
            }
        }

        while (!tokens.Current.IsEmpty)
        {
            if (tokens.Current.Length != 1
                || !char.IsAsciiLetterOrDigit(tokens.Current[0]))
            {
                return false;
            }

            var singleton = tokens.Take();
            if (singleton.Equals("x", StringComparison.OrdinalIgnoreCase))
            {
                return tokens.PrivateTail();
            }

            if (!seen.Add(singleton)
                || tokens.Current.Length < 2)
            {
                return false;
            }

            while (tokens.Current.Length >= 2)
            {
                if (!tokens.ConsumeAlphanumeric())
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static FrozenDictionary<string, FrozenSet<string>> LoadRegistry()
    {
        using var resource =
            typeof(ScimIdentityLocale).Assembly.GetManifestResourceStream("Doka.Scim.Protocol.IanaLocales")
            ?? throw new InvalidOperationException("The SCIM locale registry is unavailable.");

        using var reader = new StreamReader(resource, Encoding.ASCII);
        var result = new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            var split = line.IndexOf(' ');
            result.Add(
                line[..split],
                line[(split + 1)..]
                    .Split(' ')
                    .ToFrozenSet(StringComparer.OrdinalIgnoreCase));
        }

        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
