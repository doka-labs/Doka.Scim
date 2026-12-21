namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Trusted evidence for an exact logical conditional write and its authorized response.</summary>
[PublicAPI]
public interface IScimWriteConfirmation
{
    /// <summary>
    ///     True only for a currently failed If-Match, Bulk version, or If-Unmodified-Since condition eligible for
    ///     confirmation.
    /// </summary>
    bool Eligible { get; }

    /// <summary>
    ///     Seals the authenticated request and selected outcome inside the transaction establishing this journal entry.
    /// </summary>
    /// <returns>Opaque authenticated evidence, or null when the operation has no authorized evidence binding.</returns>
    string? Seal(
        string journalOperationId,
        ScimResourceSnapshot current
    );

    /// <summary>
    ///     Recognizes the same request and currently authorized representation at the immediately preceding committed
    ///     revision.
    /// </summary>
    bool Matches(
        string journalOperationId,
        ScimResourceSnapshot current,
        string evidence
    );
}
