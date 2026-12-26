namespace Doka.Scim.Protocol.Importing;

/// <summary>One record of a source file its reader could not read, with no value of the record.</summary>
/// <param name="Position">
///     The one-based position of the record in the file, or null when the reader cannot name it, for example for the
///     records behind the point where it stopped.
/// </param>
/// <param name="Code">The stable code of the first error of the record; it must contain no value of the file.</param>
[PublicAPI]
public sealed record ScimUnreadRecord(
    long? Position,
    string Code
)
{
    /// <summary>The code of a record the host could not turn into a field object.</summary>
    public const string SelectionFailed = "selectionFailed";

    /// <summary>The code of the records a strict reader withholds because another record failed.</summary>
    public const string Withheld = "withheld";

    /// <summary>The code of a record whose reader names no error.</summary>
    public const string Rejected = "rejected";
}
