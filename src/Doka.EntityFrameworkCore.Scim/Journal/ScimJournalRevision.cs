namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One authorized entry in resource history.</summary>
[PublicAPI]
public sealed record ScimJournalRevision(
    string ResourceId,
    string ResourceType,
    string SourceId,
    string ActorId,
    string Operation,
    string OperationId,
    long? PreviousRevision,
    long Revision,
    DateTimeOffset Changed,
    int FormatVersion,
    string SchemaId,
    IReadOnlyList<string> ChangedPaths,
    IReadOnlyDictionary<string, ScimJournalValues> Values,
    IReadOnlyList<ScimJournalMappingLink> Mappings
)
{
    /// <summary>Gets the id of the file run that caused the change, or null for any other write.</summary>
    public string? RunId { get; init; }

    /// <summary>
    ///     Gets the position of the record in the file of the run, or null for any other write and for a resource the
    ///     file no longer lists.
    /// </summary>
    public long? RunPosition { get; init; }
}
