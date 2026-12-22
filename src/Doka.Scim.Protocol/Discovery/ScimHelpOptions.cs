namespace Doka.Scim.Protocol.Discovery;

/// <summary>Host settings of the help page that discovery generates for the people who connect a client.</summary>
/// <remarks>
///     Without a registered instance the page is served and linked as <c>documentationUri</c> of the service
///     configuration wherever the host sets no documentation reference of its own.
/// </remarks>
[PublicAPI]
public sealed class ScimHelpOptions
{
    /// <summary>
    ///     Whether discovery maps the generated help page and links it. Pass <see langword="false" /> to switch the
    ///     page off; a documentation reference the host sets is published either way.
    /// </summary>
    public bool Enabled { get; init; } = true;
}
