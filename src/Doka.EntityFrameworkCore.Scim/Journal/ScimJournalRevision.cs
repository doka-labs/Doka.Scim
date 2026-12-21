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
);
