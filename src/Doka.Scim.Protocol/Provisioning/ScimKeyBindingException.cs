namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Refuses a channel write whose customer key no longer selects what the channel resolved.</summary>
/// <remarks>
///     The message names neither the key nor a resource, because the caller may not be allowed to see it.
/// </remarks>
internal sealed class ScimKeyBindingException : ScimProtocolException
{
    private ScimKeyBindingException(
        string? scimType,
        string detail,
        bool ambiguous
    ) : base(ScimHttpStatusCodes.Conflict, scimType, detail)
    {
        Ambiguous = ambiguous;
    }

    /// <summary>Gets whether the key selects several resources now.</summary>
    internal bool Ambiguous { get; }

    /// <summary>The key selects another resource or none.</summary>
    internal static ScimKeyBindingException Moved() => new(
        null,
        "The key no longer selects the resource it was resolved to.",
        false);

    /// <summary>The resource changed after a complete run planned its removal.</summary>
    internal static ScimKeyBindingException Changed() => new(
        null,
        "The resource changed since its removal was planned.",
        false);

    /// <summary>The key selects several resources.</summary>
    internal static ScimKeyBindingException Several() => new(null, "The key matches several resources.", true);

    /// <summary>The key of a creation selects a resource already.</summary>
    internal static ScimKeyBindingException Exists() => new(
        ScimErrorKeywords.Uniqueness,
        "A resource with this key exists.",
        false);
}
