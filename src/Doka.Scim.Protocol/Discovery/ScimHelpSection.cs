namespace Doka.Scim.Protocol.Discovery;

/// <summary>One section the host adds to the generated help page.</summary>
[PublicAPI]
public sealed class ScimHelpSection
{
    /// <summary>Creates a section from its heading and its plain text.</summary>
    /// <param name="title">The heading of the section.</param>
    /// <param name="text">The plain text of the section; a blank line starts a new paragraph.</param>
    /// <exception cref="ArgumentException">The title is empty or white space.</exception>
    public ScimHelpSection(
        string title,
        string text
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(text);
        Title = title;
        Text = text;
    }

    /// <summary>Gets the heading of the section.</summary>
    public string Title { get; }

    /// <summary>Gets the plain text of the section.</summary>
    public string Text { get; }
}
