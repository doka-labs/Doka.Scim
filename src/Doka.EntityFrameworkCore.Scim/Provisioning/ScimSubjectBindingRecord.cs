namespace Doka.EntityFrameworkCore.Scim;

/// <summary>EF metadata for a unique source-scoped /Me registration in host migrations.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
[PrimaryKey(nameof(SubjectDigest))]
public sealed class ScimSubjectBindingRecord : IScimStorageMetadata
{
    internal ScimSubjectBindingRecord(
        string subjectDigest,
        string storageKey
    )
    {
        SubjectDigest = subjectDigest;
        StorageKey = storageKey;
    }

    internal string SubjectDigest { get; }
    internal string StorageKey { get; }
}
